//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// A compiled Direct3D 12 work graph: the state object, backing memory, resource
    /// bindings and uniforms. Dispatch launches an entry node from the CPU or feeds
    /// it an array of input records.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Work graphs need shader model 6.8 and Work Graphs Tier 1.0; check
    /// <see cref="DivisionDeviceFeatures.SupportsWorkGraphs"/> before creating one.
    /// This first slice supports broadcasting and thread launch nodes, coalescing
    /// nodes, and CPU-supplied input records for entry nodes.
    /// </para>
    /// <para>
    /// Completion: a UAV barrier is recorded after each dispatch so readbacks and
    /// later dispatches on the same queue observe completed graph work. Cross-queue
    /// hazards are resolved by the normal queue synchronization.
    /// </para>
    /// </remarks>
    public sealed class DivisionWorkGraph : IDisposable
    {
        private const int EmptyInputRecordSize = 0;

        private readonly DivisionComputeContext _context;
        private readonly ID3D12StateObject _stateObject;
        private readonly ProgramIdentifier _programIdentifier;
        private readonly uint _workGraphIndex;
        private readonly DivisionOpaqueResource? _backingResource;
        private readonly bool _hasBackingResource;
        private readonly List<string> _entrypointNames = [];
        private readonly Dictionary<string, uint> _entrypoints = new(StringComparer.Ordinal);
        private readonly Dictionary<uint, uint> _entrypointRecordSizes = [];
        private readonly List<(string name, uint slot, string kind)> _layout;
        private readonly DivisionBindingLayout _bindingLayout;
        private readonly Dictionary<string, DivisionGpuResource> _bindings = new(StringComparer.Ordinal);

        private ShaderUniformLayout? _uniformLayout;
        private byte[]? _uniformBytes;
        private ulong _uniformGpuAddress;
        private bool _hasUniformAddress;
        private bool _uniformsDirty;
        private bool _backingInitialized;
        private bool _disposed;

        internal DivisionWorkGraph(
            DivisionComputeContext context,
            HLSLCompilationResult compilation,
            Type shaderType,
            (string name, uint slot, string kind)[] layout,
            ShaderUniformLayout? uniforms)
        {
            _context = context;
            ShaderName = compilation.ShaderTypeName;

            if (!compilation.IsWorkGraph)
                throw new InvalidOperationException($"Compilation '{ShaderName}' is not a work graph library.");

            if (compilation.KernelBytecodes.Count == 0)
                throw new InvalidOperationException($"Work graph '{ShaderName}' has no bytecode.");

            byte[] library = compilation.KernelBytecodes[0];
            if (library.Length == 0)
                throw new InvalidOperationException($"Work graph '{ShaderName}' has an empty bytecode blob.");

            _layout = [.. layout];
            _bindingLayout = DivisionBindingLayout.Create(context, _layout);

            if (uniforms is not null && uniforms.Fields.Count > 0)
            {
                _uniformLayout = uniforms;
                _uniformBytes = new byte[uniforms.ByteSize];
            }

            ProgramName = shaderType.Name;
            ID3D12StateObject? stateObject = null;
            DivisionOpaqueResource? backing = null;

            try
            {
                stateObject = DivisionWorkGraphNative.Create(
                    context,
                    library,
                    _bindingLayout.RootSignature,
                    ProgramName);

                using ID3D12StateObjectProperties1 properties =
                    stateObject.QueryInterface<ID3D12StateObjectProperties1>();
                _programIdentifier = properties.GetProgramIdentifier(ProgramName);

                using ID3D12WorkGraphProperties workGraphProperties =
                    stateObject.QueryInterface<ID3D12WorkGraphProperties>();

                _workGraphIndex = workGraphProperties.GetWorkGraphIndex(ProgramName);

                WorkGraphMemoryRequirements requirements =
                    workGraphProperties.GetWorkGraphMemoryRequirements(_workGraphIndex);

                ulong backingSize = requirements.MaxSizeInBytes > 0
                    ? requirements.MaxSizeInBytes
                    : requirements.MinSizeInBytes;

                if (backingSize > 0 && requirements.SizeGranularityInBytes > 0)
                {
                    ulong granularity = requirements.SizeGranularityInBytes;
                    backingSize = (backingSize + granularity - 1) / granularity * granularity;
                }

                if (backingSize > 0)
                {
                    ResourceDescription description = DivisionD3D12Helpers.BufferDescription(
                        backingSize,
                        ResourceFlags.AllowUnorderedAccess);

                    ID3D12Resource backingMemory = context.Device.CreateCommittedResource(
                        new HeapProperties(HeapType.Default),
                        HeapFlags.None,
                        description,
                        ResourceStates.UnorderedAccess,
                        null);

                    backingMemory.Name = "DivisionWorkGraph.BackingMemory";
                    backing = new DivisionOpaqueResource(context, backingMemory, ResourceStates.UnorderedAccess);
                    _backingResource = backing;
                    _hasBackingResource = true;
                }

                uint entrypointCount = workGraphProperties.GetNumEntrypoints(_workGraphIndex);
                if (entrypointCount == 0)
                {
                    throw new InvalidOperationException(
                        $"Work graph '{ShaderName}' has no entrypoints. Mark at least one [Node] method with " +
                        "IsProgramEntry = true.");
                }

                for (uint index = 0; index < entrypointCount; index++)
                {
                    NodeId nodeId = workGraphProperties.GetEntrypointID(_workGraphIndex, index);
                    string name = nodeId.ArrayIndex == 0 ? nodeId.Name : $"{nodeId.Name}[{nodeId.ArrayIndex}]";

                    _entrypoints[name] = index;
                    _entrypointRecordSizes[index] = workGraphProperties.GetEntrypointRecordSizeInBytes(_workGraphIndex, index);
                    _entrypointNames.Add(name);
                }

                _stateObject = stateObject;
                stateObject = null;
                backing = null;
            }
            catch
            {
                stateObject?.Dispose();
                backing?.Dispose();
                _bindingLayout.Dispose();
                throw;
            }
        }

        /// <summary>Name of the originating C# work graph struct.</summary>
        public string ShaderName { get; }

        /// <summary>The work graph program name inside the state object.</summary>
        public string ProgramName { get; }

        /// <summary>True when the work graph has uniforms.</summary>
        public bool HasUniforms => _uniformLayout is { Fields.Count: > 0 };

        /// <summary>The uniform names of this work graph, in declaration order.</summary>
        public IReadOnlyList<string> UniformNames
            => _uniformLayout is null ? [] : [.. _uniformLayout.Names];

        /// <summary>The resource bindings of this work graph, in declaration order.</summary>
        public IReadOnlyList<(string name, uint slot, string kind)> ResourceLayout => _layout;

        /// <summary>The entrypoint names usable with <see cref="Dispatch(string)"/>.</summary>
        public IReadOnlyList<string> EntrypointNames => _entrypointNames;

        #region uniforms

        /// <summary>Sets a <c>float</c> uniform by name.</summary>
        public void SetFloat(string name, float value) => WriteUniform(name, UniformKind.Float, value);
        /// <summary>Sets an <c>int</c> uniform by name.</summary>
        public void SetInt(string name, int value) => WriteUniform(name, UniformKind.Int, value);
        /// <summary>Sets a <c>uint</c> uniform by name.</summary>
        public void SetUInt(string name, uint value) => WriteUniform(name, UniformKind.UInt, value);
        /// <summary>Sets a <c>bool</c> uniform by name.</summary>
        public void SetBool(string name, bool value) => WriteUniform(name, UniformKind.Bool, value);
        /// <summary>Sets a <c>float2</c> uniform by name.</summary>
        public void SetVector(string name, float2 value) => WriteUniform(name, UniformKind.Float2, value);
        /// <summary>Sets a <c>float3</c> uniform by name.</summary>
        public void SetVector(string name, float3 value) => WriteUniform(name, UniformKind.Float3, value);
        /// <summary>Sets a <c>float4</c> uniform by name.</summary>
        public void SetVector(string name, float4 value) => WriteUniform(name, UniformKind.Float4, value);
        /// <summary>Sets an <c>int2</c> uniform by name.</summary>
        public void SetVector(string name, int2 value) => WriteUniform(name, UniformKind.Int2, value);
        /// <summary>Sets an <c>int3</c> uniform by name.</summary>
        public void SetVector(string name, int3 value) => WriteUniform(name, UniformKind.Int3, value);
        /// <summary>Sets an <c>int4</c> uniform by name.</summary>
        public void SetVector(string name, int4 value) => WriteUniform(name, UniformKind.Int4, value);
        /// <summary>Sets a <c>uint2</c> uniform by name.</summary>
        public void SetVector(string name, uint2 value) => WriteUniform(name, UniformKind.UInt2, value);
        /// <summary>Sets a <c>uint3</c> uniform by name.</summary>
        public void SetVector(string name, uint3 value) => WriteUniform(name, UniformKind.UInt3, value);
        /// <summary>Sets a <c>uint4</c> uniform by name.</summary>
        public void SetVector(string name, uint4 value) => WriteUniform(name, UniformKind.UInt4, value);

        /// <summary>Sets a uniform by name from any compatible value, such as an enum.</summary>
        public void Set<T>(string name, in T value) where T : unmanaged
        {
            UniformField field = RequireField(name);
            ShaderUniformLayout.Write(UniformSpan(), in field, in value);
            _uniformsDirty = true;
        }

        /// <summary>Returns a copy of the packed uniform bytes.</summary>
        public byte[] GetUniformData()
            => (byte[])(_uniformBytes
                ?? throw new InvalidOperationException($"Work graph '{ShaderName}' has no uniforms.")).Clone();

        private void WriteUniform<T>(string name, UniformKind kind, in T value) where T : unmanaged
        {
            UniformField field = RequireField(name);
            if (field.Kind != kind)
                throw new ArgumentException(
                    $"Uniform '{name}' on work graph '{ShaderName}' is {ShaderUniformLayout.GetHlslTypeName(field.Kind)}; " +
                    "the setter expects that type.",
                    nameof(name));

            ShaderUniformLayout.Write(UniformSpan(), in field, in value);
            _uniformsDirty = true;
        }

        private Span<byte> UniformSpan()
            => (_uniformBytes
                ?? throw new InvalidOperationException(
                    $"Work graph '{ShaderName}' has no uniforms. Add plain fields to declare them.")).AsSpan();

        private UniformField RequireField(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            ShaderUniformLayout layout = _uniformLayout
                ?? throw new InvalidOperationException(
                    $"Work graph '{ShaderName}' has no uniforms. Add plain fields to declare them.");

            if (!layout.TryGet(name, out UniformField field))
                throw new ArgumentException(
                    $"Work graph '{ShaderName}' has no uniform named '{name}'. Known uniforms: " +
                    string.Join(", ", layout.Fields.Select(f => $"{f.Name} ({ShaderUniformLayout.GetHlslTypeName(f.Kind)})")),
                    nameof(name));

            return field;
        }

        #endregion uniforms

        #region resource bindings

        /// <summary>Binds a structured buffer to a <c>StructuredBuffer&lt;T&gt;</c> field.</summary>
        public void SetStructuredBuffer<T>(string fieldName, StructuredBuffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetSrvBinding(fieldName, buffer);
        }

        /// <summary>Binds the read view of a read-write structured buffer to a <c>StructuredBuffer&lt;T&gt;</c> field.</summary>
        public void SetStructuredBuffer<T>(string fieldName, RWStructuredBuffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetSrvBinding(fieldName, buffer);
        }

        /// <summary>Binds a read-write structured buffer to an <c>RWStructuredBuffer&lt;T&gt;</c> field.</summary>
        public void SetRWStructuredBuffer<T>(string fieldName, RWStructuredBuffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetUavBinding(fieldName, buffer);
        }

        /// <summary>Binds a typed buffer to a <c>Buffer&lt;T&gt;</c> field.</summary>
        public void SetBuffer<T>(string fieldName, Buffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetSrvBinding(fieldName, buffer);
        }

        /// <summary>Binds the read view of a read-write typed buffer to a <c>Buffer&lt;T&gt;</c> field.</summary>
        public void SetBuffer<T>(string fieldName, RWBuffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetSrvBinding(fieldName, buffer);
        }

        /// <summary>Binds a read-write typed buffer to an <c>RWBuffer&lt;T&gt;</c> field.</summary>
        public void SetRWBuffer<T>(string fieldName, RWBuffer<T> buffer) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(buffer);
            SetUavBinding(fieldName, buffer);
        }

        /// <summary>Binds a read-only 2D texture to a <c>Texture2D&lt;T&gt;</c> field.</summary>
        public void SetTexture2D<T>(string fieldName, Texture2D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetSrvBinding(fieldName, texture);
        }

        /// <summary>Binds the read view of a read-write 2D texture to a <c>Texture2D&lt;T&gt;</c> field.</summary>
        public void SetTexture2D<T>(string fieldName, RWTexture2D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetSrvBinding(fieldName, texture);
        }

        /// <summary>Binds a read-write 2D texture to an <c>RWTexture2D&lt;T&gt;</c> field.</summary>
        public void SetRWTexture2D<T>(string fieldName, RWTexture2D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetUavBinding(fieldName, texture);
        }

        /// <summary>Binds a read-only 3D texture to a <c>Texture3D&lt;T&gt;</c> field.</summary>
        public void SetTexture3D<T>(string fieldName, Texture3D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetSrvBinding(fieldName, texture);
        }

        /// <summary>Binds the read view of a read-write 3D texture to a <c>Texture3D&lt;T&gt;</c> field.</summary>
        public void SetTexture3D<T>(string fieldName, RWTexture3D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetSrvBinding(fieldName, texture);
        }

        /// <summary>Binds a read-write 3D texture to an <c>RWTexture3D&lt;T&gt;</c> field.</summary>
        public void SetRWTexture3D<T>(string fieldName, RWTexture3D<T> texture) where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(texture);
            SetUavBinding(fieldName, texture);
        }

        private void SetSrvBinding(string fieldName, DivisionGpuResource resource)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ValidateBinding(fieldName, "SRV");
            ValidateResource(resource);
            if (!resource.SupportsSrv)
                throw new ArgumentException($"GPU resource '{resource.Name}' cannot be bound as a shader resource.", nameof(resource));
            _bindings[fieldName] = resource;
        }

        private void SetUavBinding(string fieldName, DivisionGpuResource resource)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ValidateBinding(fieldName, "UAV");
            ValidateResource(resource);
            if (!resource.SupportsUav)
                throw new ArgumentException($"GPU resource '{resource.Name}' cannot be bound as an unordered-access resource.", nameof(resource));
            _bindings[fieldName] = resource;
        }

        private void ValidateResource(DivisionGpuResource resource)
        {
            if (resource.IsDisposed)
                throw new ObjectDisposedException(resource.Name);
            if (!ReferenceEquals(resource.Context, _context))
                throw new ArgumentException("The resource belongs to a different DivisionComputeContext.", nameof(resource));
        }

        private void ValidateBinding(string fieldName, string expectedKind)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
                throw new ArgumentException("A resource field name is required.", nameof(fieldName));

            if (_layout.Count == 0)
                return;

            foreach ((string name, uint _, string kind) in _layout)
            {
                if (!string.Equals(name, fieldName, StringComparison.Ordinal))
                    continue;

                if (!string.Equals(kind, expectedKind, StringComparison.Ordinal))
                    throw new ArgumentException(
                        $"Work graph '{ShaderName}' field '{fieldName}' is a {kind} resource, not {expectedKind}.",
                        nameof(fieldName));

                return;
            }

            throw new ArgumentException(
                $"Work graph '{ShaderName}' has no resource field named '{fieldName}'.",
                nameof(fieldName));
        }

        #endregion resource bindings

        /// <summary>
        /// Dispatches one empty input record to the only entrypoint on the default queue.
        /// </summary>
        public void Dispatch() => Dispatch(_context.DirectQueue);

        /// <summary>
        /// Dispatches one empty input record to the only entrypoint on a queue.
        /// </summary>
        public void Dispatch(DivisionCommandQueue queue)
        {
            ArgumentNullException.ThrowIfNull(queue);
            if (_entrypointNames.Count != 1)
                throw new InvalidOperationException(
                    $"Work graph '{ShaderName}' has {_entrypointNames.Count} entrypoints; " +
                    "call Dispatch(entrypointName, ...) to choose one.");

            DispatchEntrypoint(_entrypointNames[0], ReadOnlySpan<byte>.Empty, 0, 0, hasRecords: false, queue);
        }

        /// <summary>Dispatches one empty input record to a named entrypoint.</summary>
        public void Dispatch(string entrypointName) => Dispatch(entrypointName, _context.DirectQueue);

        /// <summary>Dispatches one empty input record to a named entrypoint on a queue.</summary>
        public void Dispatch(string entrypointName, DivisionCommandQueue queue)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entrypointName);
            ArgumentNullException.ThrowIfNull(queue);
            DispatchEntrypoint(entrypointName, ReadOnlySpan<byte>.Empty, 0, 0, hasRecords: false, queue);
        }

        /// <summary>
        /// Dispatches an array of input records to a named entrypoint.
        /// </summary>
        /// <typeparam name="T">An unmanaged record struct whose layout matches the HLSL record.</typeparam>
        /// <param name="entrypointName">The entrypoint node name.</param>
        /// <param name="records">The records to launch.</param>
        /// <param name="queue">The queue to use, or the default queue when null.</param>
        public void Dispatch<T>(string entrypointName, ReadOnlySpan<T> records, DivisionCommandQueue? queue = null)
            where T : unmanaged
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entrypointName);
            if (records.IsEmpty)
                throw new ArgumentException("At least one input record is required.", nameof(records));

            int stride = Unsafe.SizeOf<T>();
            uint count = checked((uint)records.Length);
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(records);
            DispatchEntrypoint(
                entrypointName,
                bytes,
                (ulong)stride,
                count,
                hasRecords: true,
                queue ?? _context.DirectQueue);
        }

        private void DispatchEntrypoint(
            string entrypointName,
            ReadOnlySpan<byte> records,
            ulong recordStride,
            uint recordCount,
            bool hasRecords,
            DivisionCommandQueue queue)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (queue.Type == DivisionQueueType.Copy)
                throw new ArgumentException("Work graph dispatches require a Direct or Compute queue.", nameof(queue));

            if (!_entrypoints.TryGetValue(entrypointName, out uint entrypointIndex))
                throw new ArgumentException(
                    $"Work graph '{ShaderName}' has no entrypoint named '{entrypointName}'. " +
                    $"Available entrypoints: {string.Join(", ", _entrypointNames)}.",
                    nameof(entrypointName));

            uint expectedRecordSize = _entrypointRecordSizes[entrypointIndex];

            if (!hasRecords)
            {
                if (expectedRecordSize > EmptyInputRecordSize)
                    throw new InvalidOperationException(
                        $"Entrypoint '{entrypointName}' expects a {expectedRecordSize}-byte input record; " +
                        "call Dispatch<T>(entrypointName, records, ...) with matching records.");

                recordCount = 1;
                recordStride = 0;
            }
            else
            {
                if (recordStride < expectedRecordSize)
                    throw new ArgumentException(
                        $"The supplied records have a {recordStride}-byte stride but entrypoint '{entrypointName}' " +
                        $"expects a {expectedRecordSize}-byte record.");

                if (records.IsEmpty && expectedRecordSize > 0)
                    throw new ArgumentException("Entrypoint input records cannot be empty.", nameof(records));
            }

            lock (_context.SyncRoot)
            {
                ulong uniformAddress = EnsureUniformAddress();

                using DivisionCommandList list = queue.CreateCommandList();
                RecordDispatch(list, entrypointIndex, records, recordStride, recordCount, uniformAddress);
                list.Submit();
                _backingInitialized = true;
            }
        }

        private ulong EnsureUniformAddress()
        {
            if (_uniformLayout is null)
                return 0;

            if (_uniformsDirty || !_hasUniformAddress)
            {
                byte[] bytes = _uniformBytes
                    ?? throw new InvalidOperationException($"Work graph '{ShaderName}' has no uniform storage.");

                ulong offset = _context.UploadAllocator.Allocate(bytes.Length, 256);
                _context.UploadAllocator.Write(offset, bytes);
                _uniformGpuAddress = _context.UploadAllocator.GpuAddress(offset);
                _hasUniformAddress = true;
                _uniformsDirty = false;
            }

            return _uniformGpuAddress;
        }

        private unsafe void RecordDispatch(
            DivisionCommandList list,
            uint entrypointIndex,
            ReadOnlySpan<byte> records,
            ulong recordStride,
            uint recordCount,
            ulong uniformAddress)
        {
            var srvResources = new DivisionGpuResource?[_bindingLayout.SrvCount];
            var uavResources = new DivisionGpuResource?[_bindingLayout.UavCount];
            var usedSrvs = new HashSet<DivisionGpuResource>();
            var usedUavs = new HashSet<DivisionGpuResource>();

            foreach ((string name, uint slot, string kind) in _layout)
            {
                if (!_bindings.TryGetValue(name, out DivisionGpuResource? resource))
                    continue;

                if (kind == "SRV")
                {
                    srvResources[slot] = resource;
                    usedSrvs.Add(resource);
                }
                else if (kind == "UAV")
                {
                    uavResources[slot] = resource;
                    usedUavs.Add(resource);
                }
            }

            foreach (DivisionGpuResource resource in usedSrvs)
            {
                if (usedUavs.Contains(resource))
                    throw new InvalidOperationException(
                        $"Resource '{resource.Name}' is bound as both an SRV and a UAV in one work graph dispatch.");
            }

            foreach (DivisionGpuResource resource in usedSrvs)
                resource.Transition(list, ResourceStates.NonPixelShaderResource);

            foreach (DivisionGpuResource resource in usedUavs)
                resource.Transition(list, ResourceStates.UnorderedAccess);

            _backingResource?.Transition(list, ResourceStates.UnorderedAccess);

            uint descriptorBase = 0;
            if (_bindingLayout.HasSrv || _bindingLayout.HasUav)
            {
                descriptorBase = list.AllocateDescriptors(_bindingLayout.SrvCount + _bindingLayout.UavCount);

                for (uint i = 0; i < _bindingLayout.SrvCount; i++)
                {
                    CpuDescriptorHandle destination = list.GetCpuDescriptorHandle(descriptorBase + i);
                    DivisionGpuResource? resource = srvResources[i];
                    if (resource is null)
                        DivisionD3D12Helpers.WriteNullSrv(_context.Device, destination);
                    else
                        resource.WriteSrvDescriptor(_context.Device, destination);
                }

                for (uint i = 0; i < _bindingLayout.UavCount; i++)
                {
                    CpuDescriptorHandle destination = list.GetCpuDescriptorHandle(descriptorBase + _bindingLayout.SrvCount + i);
                    DivisionGpuResource? resource = uavResources[i];
                    if (resource is null)
                        DivisionD3D12Helpers.WriteNullUav(_context.Device, destination);
                    else
                        resource.WriteUavDescriptor(_context.Device, destination);
                }
            }

            ID3D12GraphicsCommandList native = list.Native;
            native.SetComputeRootSignature(_bindingLayout.RootSignature);
            native.SetDescriptorHeaps(_context.DescriptorHeap);

            if (_uniformLayout is not null)
                native.SetComputeRootConstantBufferView(0, uniformAddress);

            if (_bindingLayout.HasSrv)
                native.SetComputeRootDescriptorTable(_bindingLayout.SrvParamIndex, list.GetGpuDescriptorHandle(descriptorBase));

            if (_bindingLayout.HasUav)
                native.SetComputeRootDescriptorTable(
                    _bindingLayout.UavParamIndex,
                    list.GetGpuDescriptorHandle(descriptorBase + _bindingLayout.SrvCount));

            ID3D12GraphicsCommandList10 native10 = list.Native10;

            var setProgram = new SetProgramDescription
            {
                Type = ProgramType.WorkGraph,
                WorkGraph = new SetWorkGraphDescription
                {
                    ProgramIdentifier = _programIdentifier,
                    Flags = _hasBackingResource && !_backingInitialized
                        ? SetWorkGraphFlags.Initialize
                        : SetWorkGraphFlags.None,
                    BackingMemory = new GpuVirtualAddressRange
                    {
                        StartAddress = _backingResource is null ? 0 : _backingResource.Resource.GPUVirtualAddress,
                        SizeInBytes = _backingResource is null ? 0 : (ulong)_backingResource.SizeInBytes,
                    },
                    NodeLocalRootArgumentsTable = default,
                },
            };

            native10.SetProgram(ref setProgram);

            if (records.IsEmpty)
            {
                DivisionWorkGraphNative.DispatchGraph(
                    native10,
                    entrypointIndex,
                    recordCount,
                    recordStrideInBytes: 0,
                    records: IntPtr.Zero);
            }
            else
            {
                fixed (byte* recordsPointer = records)
                {
                    DivisionWorkGraphNative.DispatchGraph(
                        native10,
                        entrypointIndex,
                        recordCount,
                        recordStride,
                        (IntPtr)recordsPointer);
                }
            }

            foreach (DivisionGpuResource resource in usedUavs)
                resource.UnorderedAccessBarrier(list);

            _backingResource?.UnorderedAccessBarrier(list);

            if (Verbose)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Dispatching work graph '{ShaderName}' entrypoint {entrypointIndex} ({recordCount} records)");
            }
        }

        /// <summary>When true, work graph dispatches write diagnostics to Debug.</summary>
        public static bool Verbose { get; set; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            try
            {
                _context.WaitForIdle();
            }
            catch
            {
                // Shutdown still releases handles if the device was removed.
            }

            _stateObject.Dispose();
            _backingResource?.Dispose();
            _bindingLayout.Dispose();
            _bindings.Clear();
        }
    }
}
