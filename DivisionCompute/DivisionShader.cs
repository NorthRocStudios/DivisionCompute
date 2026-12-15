//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// A compiled compute shader for Direct3D 12: one pipeline state per kernel, one
    /// root signature derived from the resource layout, and the uniforms and resource
    /// bindings last set by the caller.
    /// </summary>
    public sealed class DivisionShader : IDisposable
    {
        /// <summary>The HLSL constant-buffer name used for shader uniforms.</summary>
        public const string UniformBufferName = "DivisionParams";

        private static readonly Regex NumThreadsRegex =
            new(@"\[numthreads\((\d+),\s*(\d+),\s*(\d+)\)\]", RegexOptions.Compiled);

        private readonly DivisionComputeContext _context;
        private readonly ID3D12PipelineState[] _pipelineStates;
        private readonly Dictionary<string, int> _kernelNameToIndex;
        private readonly Dictionary<int, (uint x, uint y, uint z)> _kernelThreadSizes;
        private readonly List<(string name, uint slot, string kind)> _layout;
        private readonly DivisionBindingLayout _bindingLayout;
        private readonly Dictionary<string, DivisionGpuResource> _bindings = new(StringComparer.Ordinal);

        private ShaderUniformLayout? _uniformLayout;
        private byte[]? _uniformBytes;
        private ulong _uniformGpuAddress;
        private bool _hasUniformAddress;
        private bool _uniformsDirty;
        private bool _disposed;

        internal DivisionShader(
            DivisionComputeContext context,
            HLSLCompilationResult compilation,
            Type shaderType,
            (string name, uint slot, string kind)[] layout,
            ShaderUniformLayout? uniforms)
        {
            _context = context;
            ShaderName = compilation.ShaderTypeName;

            if (compilation.KernelBytecodes.Count == 0)
                throw new InvalidOperationException($"Compilation result for '{ShaderName}' contains no kernel bytecode.");

            if (compilation.KernelBytecodes.Count != compilation.KernelNames.Count)
                throw new InvalidOperationException(
                    $"Compilation result for '{ShaderName}' has {compilation.KernelBytecodes.Count} bytecode blobs " +
                    $"but {compilation.KernelNames.Count} kernel names.");

            _layout = [.. layout];
            _bindingLayout = DivisionBindingLayout.Create(context, _layout);

            if (uniforms is not null && uniforms.Fields.Count > 0)
            {
                _uniformLayout = uniforms;
                _uniformBytes = new byte[uniforms.ByteSize];
            }

            _pipelineStates = new ID3D12PipelineState[compilation.KernelBytecodes.Count];

            try
            {
                for (int i = 0; i < compilation.KernelBytecodes.Count; i++)
                {
                    string kernelName = compilation.KernelNames[i];
                    byte[] bytecode = compilation.KernelBytecodes[i];
                    if (bytecode.Length == 0)
                        throw new InvalidOperationException($"Kernel '{kernelName}' has an empty bytecode blob.");

                    var description = new ComputePipelineStateDescription
                    {
                        RootSignature = _bindingLayout.RootSignature,
                        ComputeShader = bytecode,
                    };

                    try
                    {
                        _pipelineStates[i] = context.Device.CreateComputePipelineState(description);
                        _pipelineStates[i].Name = $"DivisionCompute.{shaderType.Name}.{kernelName}";
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            $"Failed to create the Direct3D 12 pipeline state for kernel '{kernelName}': {ex.Message}", ex);
                    }
                }
            }
            catch
            {
                foreach (ID3D12PipelineState? state in _pipelineStates)
                    state?.Dispose();
                _bindingLayout.Dispose();
                throw;
            }

            (_kernelNameToIndex, _kernelThreadSizes) = ParseKernels(compilation.HLSLCode, compilation.KernelNames);
        }

        /// <summary>
        /// When true, dispatches write geometry and binding details to <see cref="Debug"/>.
        /// </summary>
        public static bool Verbose { get; set; }

        /// <summary>Name of the originating C# shader struct.</summary>
        public string ShaderName { get; }

        /// <summary>True when the shader declares uniforms (plain, non-resource fields).</summary>
        public bool HasUniforms => _uniformLayout is { Fields.Count: > 0 };

        /// <summary>The uniform names of this shader, in declaration order.</summary>
        public IReadOnlyList<string> UniformNames
            => _uniformLayout is null ? [] : [.. _uniformLayout.Names];

        /// <summary>
        /// The resource bindings of this shader, in declaration order: field name,
        /// register slot, and kind (<c>"SRV"</c> or <c>"UAV"</c>).
        /// </summary>
        public IReadOnlyList<(string name, uint slot, string kind)> ResourceLayout => _layout;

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

        /// <summary>
        /// Sets a uniform by name from any compatible value, such as an enum.
        /// </summary>
        public void Set<T>(string name, in T value) where T : unmanaged
        {
            UniformField field = RequireField(name);
            ShaderUniformLayout.Write(UniformSpan(), in field, in value);
            _uniformsDirty = true;
        }

        /// <summary>
        /// Returns a copy of the packed uniform bytes in the HLSL layout. Intended for
        /// tests and diagnostics.
        /// </summary>
        public byte[] GetUniformData()
            => (byte[])(_uniformBytes
                ?? throw new InvalidOperationException($"Shader '{ShaderName}' has no uniforms.")).Clone();

        private void WriteUniform<T>(string name, UniformKind kind, in T value) where T : unmanaged
        {
            UniformField field = RequireField(name);
            if (field.Kind != kind)
                throw new ArgumentException(
                    $"Uniform '{name}' on shader '{ShaderName}' is {ShaderUniformLayout.GetHlslTypeName(field.Kind)}; " +
                    $"the setter expects that type.",
                    nameof(name));

            ShaderUniformLayout.Write(UniformSpan(), in field, in value);
            _uniformsDirty = true;
        }

        private Span<byte> UniformSpan()
            => (_uniformBytes
                ?? throw new InvalidOperationException(
                    $"Shader '{ShaderName}' has no uniforms. Add plain fields to the shader struct to declare them."))
                .AsSpan();

        private UniformField RequireField(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            ShaderUniformLayout layout = _uniformLayout
                ?? throw new InvalidOperationException(
                    $"Shader '{ShaderName}' has no uniforms. Add plain fields to the shader struct to declare them.");

            if (!layout.TryGet(name, out UniformField field))
                throw new ArgumentException(
                    $"Shader '{ShaderName}' has no uniform named '{name}'. Known uniforms: {DescribeUniforms(layout)}.",
                    nameof(name));

            return field;
        }

        private static string DescribeUniforms(ShaderUniformLayout layout)
            => layout.Fields.Count == 0
                ? "(none)"
                : string.Join(", ", layout.Fields.Select(f => $"{f.Name} ({ShaderUniformLayout.GetHlslTypeName(f.Kind)})"));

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
                        $"Shader '{ShaderName}' field '{fieldName}' is a {kind} resource, not {expectedKind}.",
                        nameof(fieldName));

                return;
            }

            throw new ArgumentException(
                $"Shader '{ShaderName}' has no resource field named '{fieldName}'.",
                nameof(fieldName));
        }

        #endregion resource bindings

        /// <summary>Returns the dispatch index for a kernel, or <c>-1</c> if no kernel by that name exists.</summary>
        public int FindKernel(string name)
            => _kernelNameToIndex.GetValueOrDefault(name, -1);

        /// <summary>
        /// Returns the thread-group size declared by the kernel's <c>[numthreads]</c> attribute.
        /// </summary>
        public (uint x, uint y, uint z) GetThreadGroupSize(int kernelIndex)
        {
            if (!_kernelThreadSizes.TryGetValue(kernelIndex, out (uint x, uint y, uint z) sizes))
                throw new ArgumentException($"Invalid kernel index: {kernelIndex}", nameof(kernelIndex));

            return sizes;
        }

        /// <summary>
        /// Dispatches a kernel on the context's default (direct) queue.
        /// </summary>
        public void Dispatch(int kernelIndex, uint threadGroupsX, uint threadGroupsY, uint threadGroupsZ)
            => Dispatch(_context.DirectQueue, kernelIndex, threadGroupsX, threadGroupsY, threadGroupsZ);

        /// <summary>
        /// Dispatches a kernel on <paramref name="queue"/> as its own submission.
        /// </summary>
        public void Dispatch(DivisionCommandQueue queue, int kernelIndex, uint threadGroupsX, uint threadGroupsY, uint threadGroupsZ)
        {
            ArgumentNullException.ThrowIfNull(queue);
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureComputeQueue(queue);
            ValidateKernel(kernelIndex);

            lock (_context.SyncRoot)
            {
                ulong uniformAddress = EnsureUniformAddress();
                using DivisionCommandList list = queue.CreateCommandList();
                RecordDispatch(list, kernelIndex, threadGroupsX, threadGroupsY, threadGroupsZ, uniformAddress);
                list.Submit();
            }
        }

        /// <summary>
        /// Records a kernel dispatch into an existing command list. The list must belong
        /// to the same context and still be recording.
        /// </summary>
        public void Dispatch(DivisionCommandList list, int kernelIndex, uint threadGroupsX, uint threadGroupsY, uint threadGroupsZ)
        {
            ArgumentNullException.ThrowIfNull(list);
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureComputeQueue(list.Queue);
            ValidateKernel(kernelIndex);

            if (!ReferenceEquals(list.Context, _context))
                throw new ArgumentException("The command list belongs to a different DivisionComputeContext.", nameof(list));

            lock (_context.SyncRoot)
            {
                if (!list.IsRecording)
                    throw new InvalidOperationException("The command list is no longer recording. Submit it and create a new one.");

                ulong uniformAddress = EnsureUniformAddress();
                RecordDispatch(list, kernelIndex, threadGroupsX, threadGroupsY, threadGroupsZ, uniformAddress);
            }
        }

        /// <summary>
        /// Dispatches a 2D kernel on the default queue, rounding thread-group counts up.
        /// </summary>
        public void Dispatch2D(int kernelIndex, int width, int height)
            => Dispatch2D(_context.DirectQueue, kernelIndex, width, height);

        /// <summary>Dispatches a 2D kernel on a queue.</summary>
        public void Dispatch2D(DivisionCommandQueue queue, int kernelIndex, int width, int height)
        {
            (uint x, uint y, uint z) = GetDispatchGroups(kernelIndex, width, height);
            Dispatch(queue, kernelIndex, x, y, z);
        }

        /// <summary>Records a 2D kernel dispatch into a command list.</summary>
        public void Dispatch2D(DivisionCommandList list, int kernelIndex, int width, int height)
        {
            (uint x, uint y, uint z) = GetDispatchGroups(kernelIndex, width, height);
            Dispatch(list, kernelIndex, x, y, z);
        }

        private (uint x, uint y, uint z) GetDispatchGroups(int kernelIndex, int width, int height)
        {
            if (width <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), width, "Dispatch width must be positive.");
            if (height <= 0)
                throw new ArgumentOutOfRangeException(nameof(height), height, "Dispatch height must be positive.");

            (uint tx, uint ty, uint tz) = GetThreadGroupSize(kernelIndex);
            uint groupsX = (uint)((width + (int)tx - 1) / (int)tx);
            uint groupsY = (uint)((height + (int)ty - 1) / (int)ty);
            return (Math.Max(1u, groupsX), Math.Max(1u, groupsY), Math.Max(1u, tz));
        }

        private void EnsureComputeQueue(DivisionCommandQueue queue)
        {
            if (queue.Type == DivisionQueueType.Copy)
                throw new ArgumentException("Compute dispatches require a Direct or Compute queue.", nameof(queue));
        }

        private void ValidateKernel(int kernelIndex)
        {
            if (!_kernelThreadSizes.ContainsKey(kernelIndex))
                throw new ArgumentException($"Invalid kernel index: {kernelIndex}", nameof(kernelIndex));
        }

        private ulong EnsureUniformAddress()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_uniformLayout is null)
                return 0;

            if (_uniformsDirty || !_hasUniformAddress)
            {
                byte[] bytes = _uniformBytes
                    ?? throw new InvalidOperationException($"Shader '{ShaderName}' has no uniform storage.");

                ulong offset = _context.UploadAllocator.Allocate(bytes.Length, 256);
                _context.UploadAllocator.Write(offset, bytes);
                _uniformGpuAddress = _context.UploadAllocator.GpuAddress(offset);
                _hasUniformAddress = true;
                _uniformsDirty = false;
            }

            return _uniformGpuAddress;
        }

        private void RecordDispatch(
            DivisionCommandList list,
            int kernelIndex,
            uint threadGroupsX,
            uint threadGroupsY,
            uint threadGroupsZ,
            ulong uniformAddress)
        {
            ID3D12PipelineState pipelineState = _pipelineStates[kernelIndex];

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
                        $"Resource '{resource.Name}' is bound as both an SRV and a UAV in one dispatch. " +
                        "Direct3D 12 cannot place a resource in both states at once; use separate dispatches.");
            }

            foreach (DivisionGpuResource resource in usedSrvs)
                resource.Transition(list, ResourceStates.NonPixelShaderResource);

            foreach (DivisionGpuResource resource in usedUavs)
                resource.Transition(list, ResourceStates.UnorderedAccess);

            uint descriptorBase = 0;
            if (_bindingLayout.HasSrv || _bindingLayout.HasUav)
            {
                uint totalDescriptors = _bindingLayout.SrvCount + _bindingLayout.UavCount;
                descriptorBase = list.AllocateDescriptors(totalDescriptors);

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
            native.SetPipelineState(pipelineState);
            native.SetDescriptorHeaps(_context.DescriptorHeap);

            if (_uniformLayout is not null)
                native.SetComputeRootConstantBufferView(0, uniformAddress);

            if (_bindingLayout.HasSrv)
                native.SetComputeRootDescriptorTable(
                    _bindingLayout.SrvParamIndex,
                    list.GetGpuDescriptorHandle(descriptorBase));

            if (_bindingLayout.HasUav)
                native.SetComputeRootDescriptorTable(
                    _bindingLayout.UavParamIndex,
                    list.GetGpuDescriptorHandle(descriptorBase + _bindingLayout.SrvCount));

            if (Verbose)
            {
                Debug.WriteLine($"Dispatching '{ShaderName}' kernel {kernelIndex} ({threadGroupsX}, {threadGroupsY}, {threadGroupsZ})");
            }

            native.Dispatch(threadGroupsX, threadGroupsY, threadGroupsZ);

            foreach (DivisionGpuResource resource in usedUavs)
                resource.UnorderedAccessBarrier(list);
        }

        private static (Dictionary<string, int> nameToIndex, Dictionary<int, (uint x, uint y, uint z)> threadSizes)
            ParseKernels(string hlslCode, List<string> kernelNames)
        {
            var nameToIndex = new Dictionary<string, int>();
            var threadSizes = new Dictionary<int, (uint, uint, uint)>();
            string[] lines = hlslCode.Split('\n');

            for (int idx = 0; idx < kernelNames.Count; idx++)
            {
                string kernelName = kernelNames[idx];
                uint x = 64, y = 1, z = 1;

                for (int i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].Contains($"void {kernelName}("))
                        continue;

                    for (int j = i - 1; j >= 0 && j >= i - 5; j--)
                    {
                        Match match = NumThreadsRegex.Match(lines[j]);
                        if (match.Success)
                        {
                            x = uint.Parse(match.Groups[1].Value);
                            y = uint.Parse(match.Groups[2].Value);
                            z = uint.Parse(match.Groups[3].Value);
                            break;
                        }
                    }

                    break;
                }

                nameToIndex[kernelName] = idx;
                threadSizes[idx] = (x, y, z);
            }

            return (nameToIndex, threadSizes);
        }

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

            foreach (ID3D12PipelineState pipelineState in _pipelineStates)
                pipelineState?.Dispose();

            _bindingLayout.Dispose();
            _bindings.Clear();
        }
    }
}
