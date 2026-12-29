//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Reflection;
using DivisionEngine.Graphics;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DXGI;

namespace DivisionEngine
{
    /// <summary>
    /// Owns a Direct3D 12 device, its default/compute/copy queues, and provides the
    /// compile-once, dispatch-many, readback API.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The context owns one device and three queues: <see cref="DirectQueue"/>
    /// (the default queue used by simple dispatch calls), <see cref="ComputeQueue"/>
    /// for async compute, and <see cref="CopyQueue"/> for copy-only work.
    /// </para>
    /// <para>
    /// Disposing the context waits for all queues to become idle, then releases the
    /// queues, upload memory, descriptor heap and device. Dispose your GPU resources
    /// before the context.
    /// </para>
    /// </remarks>
    public sealed class DivisionComputeContext : IDisposable
    {
        private readonly ID3D12DescriptorHeap _descriptorHeap;
        private readonly uint _descriptorIncrement;
        private readonly CpuDescriptorHandle _descriptorCpuStart;
        private readonly GpuDescriptorHandle _descriptorGpuStart;
        private readonly DivisionUploadAllocator _uploadAllocator;
        private readonly ulong _descriptorCount;
        private int _openCommandListCount;
        private bool _deviceLostRaised;
        private bool _disposed;

        /// <summary>
        /// Creates a context with default options.
        /// </summary>
        public DivisionComputeContext() : this(new DivisionComputeContextOptions())
        {
        }

        /// <summary>
        /// Creates a context with explicit options.
        /// </summary>
        public DivisionComputeContext(DivisionComputeContextOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            Options = options;
            SyncRoot = new object();

            if (options.EnableDebugLayer)
                EnableDebugLayer(options);

            using IDXGIFactory4 factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
            IDXGIAdapter1 adapter = SelectAdapter(factory, options, out bool isWarp);

            try
            {
                try
                {
                    Device = D3D12.D3D12CreateDevice<ID3D12Device>(adapter, FeatureLevel.Level_11_0);
                }
                catch (Exception ex) when (!isWarp && options.AllowSoftwareAdapter)
                {
                    _ = ex;
                    adapter.Dispose();
                    adapter = factory.EnumWarpAdapter<IDXGIAdapter1>();
                    isWarp = true;
                    Device = D3D12.D3D12CreateDevice<ID3D12Device>(adapter, FeatureLevel.Level_11_0);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Direct3D 12 device creation failed: {ex.Message}", ex);
                }

                Features = new DivisionDeviceFeatures(
                    Device,
                    adapter,
                    isWarp,
                    Device.CheckMaxSupportedFeatureLevel());
            }
            finally
            {
                adapter.Dispose();
            }

            int descriptorCount = checked(3 * options.CommandListPoolSize * options.DescriptorsPerCommandList);
            _descriptorCount = (ulong)descriptorCount;

            var heapDescription = new DescriptorHeapDescription(
                DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView,
                (uint)descriptorCount,
                DescriptorHeapFlags.ShaderVisible,
                0);

            _descriptorHeap = Device.CreateDescriptorHeap(heapDescription);
            _descriptorHeap.Name = "DivisionCompute.Descriptors";
            _descriptorIncrement = Device.GetDescriptorHandleIncrementSize(
                DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
            _descriptorCpuStart = _descriptorHeap.GetCPUDescriptorHandleForHeapStart();
            _descriptorGpuStart = _descriptorHeap.GetGPUDescriptorHandleForHeapStart();

            _uploadAllocator = new DivisionUploadAllocator(this, options.UploadRingSizeInBytes);

            DirectQueue = new DivisionCommandQueue(this, DivisionQueueType.Direct, 0);
            ComputeQueue = new DivisionCommandQueue(this, DivisionQueueType.Compute, 1);
            CopyQueue = new DivisionCommandQueue(this, DivisionQueueType.Copy, 2);
            Compiler = new DivisionShaderCompiler(this);
        }

        /// <summary>The options this context was created with.</summary>
        public DivisionComputeContextOptions Options { get; }

        /// <summary>The underlying Direct3D 12 device.</summary>
        public ID3D12Device Device { get; }

        /// <summary>Device capabilities and adapter identity.</summary>
        public DivisionDeviceFeatures Features { get; }

        /// <summary>The default queue used by the simple Dispatch/GetData overloads.</summary>
        public DivisionCommandQueue DirectQueue { get; }

        /// <summary>The async compute queue.</summary>
        public DivisionCommandQueue ComputeQueue { get; }

        /// <summary>The copy-only queue.</summary>
        public DivisionCommandQueue CopyQueue { get; }

        /// <summary>The shader compiler bound to this context.</summary>
        public DivisionShaderCompiler Compiler { get; }

        /// <summary>Lock guarding command-list and resource-state bookkeeping.</summary>
        internal object SyncRoot { get; }

        internal DivisionUploadAllocator UploadAllocator => _uploadAllocator;

        /// <summary>
        /// Bytes left in the upload ring before the next allocation would wrap (and drain all
        /// queues). Batched command-list recording polls this so it can submit its list before
        /// a uniform allocation forces a wrap while a command list is still open.
        /// </summary>
        public ulong UploadRingRemainingBytes => _uploadAllocator.RemainingBytes;
        internal bool HasOpenCommandLists => _openCommandListCount > 0;
        internal ID3D12DescriptorHeap DescriptorHeap => _descriptorHeap;

        private static void EnableDebugLayer(DivisionComputeContextOptions options)
        {
            lock (DebugLayerGate)
            {
                try
                {
                    using ID3D12Debug debug = D3D12.D3D12GetDebugInterface<ID3D12Debug>();
                    if (debug is null)
                        throw new InvalidOperationException("The Direct3D 12 debug layer is not installed.");

                    if (!s_debugLayerEnabled)
                    {
                        debug.EnableDebugLayer();
                        s_debugLayerEnabled = true;
                    }

                    if (options.EnableGpuBasedValidation)
                    {
                        using ID3D12Debug1 debug1 = debug.QueryInterface<ID3D12Debug1>();
                        debug1.SetEnableGPUBasedValidation(true);
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "Could not enable the Direct3D 12 debug layer. Install the Graphics Tools optional " +
                        "feature (and Developer Mode for GPU-based validation), or disable EnableDebugLayer.", ex);
                }
            }
        }

        private static readonly object DebugLayerGate = new();
        private static bool s_debugLayerEnabled = false;

        private static IDXGIAdapter1 SelectAdapter(IDXGIFactory4 factory, DivisionComputeContextOptions options, out bool isWarp)
        {
            if (options.UseWarp)
            {
                isWarp = true;
                return factory.EnumWarpAdapter<IDXGIAdapter1>();
            }

            isWarp = false;
            int hardwareIndex = 0;

            for (uint index = 0; ; index++)
            {
                Result result = factory.EnumAdapters1(index, out IDXGIAdapter1 candidate);
                if (result.Failure)
                    break;

                bool software = (candidate.Description1.Flags & AdapterFlags.Software) != 0;
                if (!software)
                {
                    if (hardwareIndex == options.AdapterIndex)
                        return candidate;

                    hardwareIndex++;
                }

                candidate.Dispose();
            }

            if (options.AllowSoftwareAdapter)
            {
                isWarp = true;
                return factory.EnumWarpAdapter<IDXGIAdapter1>();
            }

            throw new InvalidOperationException(
                "No Direct3D 12 hardware adapter was found. Set AllowSoftwareAdapter or UseWarp to use WARP.");
        }

        internal CpuDescriptorHandle GetCpuDescriptorHandle(ulong index)
        {
            CpuDescriptorHandle handle = _descriptorCpuStart;
            handle.Ptr = (nuint)((ulong)handle.Ptr + index * _descriptorIncrement);
            return handle;
        }

        internal GpuDescriptorHandle GetGpuDescriptorHandle(ulong index)
        {
            GpuDescriptorHandle handle = _descriptorGpuStart;
            handle.Ptr += index * _descriptorIncrement;
            return handle;
        }

        internal void RegisterOpenCommandList()
        {
            _openCommandListCount++;
        }

        internal void UnregisterOpenCommandList()
        {
            _openCommandListCount--;
        }

        /// <summary>
        /// Blocks until all three queues have completed their submitted work.
        /// </summary>
        public void WaitForIdle()
        {
            DirectQueue.WaitIdle();
            ComputeQueue.WaitIdle();
            CopyQueue.WaitIdle();
        }

        internal void WaitForAllQueuesIdle()
        {
            WaitForIdle();
        }

        internal void DisposeResource(DivisionGpuResource resource)
        {
            lock (SyncRoot)
            {
                if (resource.ReservationOwner is not null)
                    throw new InvalidOperationException(
                        $"Cannot dispose GPU resource '{resource.Name}' while it is used by an open command list.");

                DivisionCommandQueue? producer = resource.ProducerQueue;
                if (producer is not null && resource.ProducerFenceValue > 0)
                    producer.WaitForFenceValue(resource.ProducerFenceValue);

                resource.ProducerQueue = null;
                resource.ProducerFenceValue = 0;
                resource.Resource.Dispose();
            }
        }

        /// <summary>
        /// Reflects over a shader struct's <c>[ShaderResource]</c> fields and assigns
        /// register slots in declaration order: SRVs to <c>t0, t1, ...</c> and UAVs to
        /// <c>u0, u1, ...</c>.
        /// </summary>
        public static IEnumerable<(string name, uint slot, string kind)> GetResourceLayout(Type shaderType)
        {
            ArgumentNullException.ThrowIfNull(shaderType);

            uint srvSlot = 0, uavSlot = 0;

            foreach (FieldInfo field in shaderType.GetFields(
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.GetCustomAttribute<ShaderResourceAttribute>() is null)
                    continue;

                Type fieldType = field.FieldType;

                if (fieldType == typeof(Sampler))
                    continue;

                if (!fieldType.IsGenericType)
                    throw new NotSupportedException(
                        $"Shader resource field '{field.Name}' has unsupported type '{fieldType.Name}'. " +
                        "Use Buffer<T>, RWBuffer<T>, StructuredBuffer<T>, RWStructuredBuffer<T>, " +
                        "Texture2D<T>, RWTexture2D<T>, Texture3D<T>, or RWTexture3D<T>.");

                Type definition = fieldType.GetGenericTypeDefinition();

                if (definition == typeof(RWTexture2D<>) ||
                    definition == typeof(RWTexture3D<>) ||
                    definition == typeof(RWBuffer<>) ||
                    definition == typeof(RWStructuredBuffer<>))
                {
                    yield return (field.Name, uavSlot++, "UAV");
                }
                else if (definition == typeof(Texture2D<>) ||
                         definition == typeof(Texture3D<>) ||
                         definition == typeof(Buffer<>) ||
                         definition == typeof(StructuredBuffer<>))
                {
                    yield return (field.Name, srvSlot++, "SRV");
                }
                else
                {
                    throw new NotSupportedException(
                        $"Shader resource field '{field.Name}' has unsupported type '{fieldType.Name}'. " +
                        "Use Buffer<T>, RWBuffer<T>, StructuredBuffer<T>, RWStructuredBuffer<T>, " +
                        "Texture2D<T>, RWTexture2D<T>, Texture3D<T>, or RWTexture3D<T>.");
                }
            }
        }

        /// <summary>
        /// Wraps an already-compiled compute shader and installs its resource layout.
        /// </summary>
        public DivisionShader CreateShader(HLSLCompilationResult compilation, Type shaderType)
        {
            ArgumentNullException.ThrowIfNull(compilation);
            ArgumentNullException.ThrowIfNull(shaderType);

            if (!compilation.IsSuccess)
                throw new InvalidOperationException($"Cannot create shader: {compilation.DebugMessage}");

            if (compilation.IsWorkGraph)
                throw new InvalidOperationException(
                    "This compilation is a work graph library. Use CreateWorkGraph or CompileWorkGraph instead.");

            (string name, uint slot, string kind)[] reflectedLayout = GetResourceLayout(shaderType).ToArray();
            DivisionShaderDescriptor? descriptor = null;
            bool usesDescriptor = compilation.UsedGeneratedDescriptor &&
                DivisionShaderDescriptors.TryGet(shaderType, out descriptor);

            (string name, uint slot, string kind)[] layout;
            ShaderUniformLayout? uniforms;

            if (usesDescriptor)
            {
                layout = descriptor!.Resources
                    .Select(resource => (resource.Name, resource.Slot, resource.Kind == DivisionResourceKind.Uav ? "UAV" : "SRV"))
                    .ToArray();

                uniforms = descriptor.Uniforms.Count > 0
                    ? ShaderUniformLayout.FromBindings(descriptor.UniformByteSize, descriptor.Uniforms)
                    : null;
            }
            else
            {
                layout = reflectedLayout;
                ShaderUniformLayout reflectedUniforms = ShaderUniformLayout.For(shaderType);
                uniforms = reflectedUniforms.Fields.Count > 0 ? reflectedUniforms : null;
            }

            return new DivisionShader(this, compilation, shaderType, layout, uniforms);
        }

        /// <summary>
        /// Convenience: translates, compiles and wraps a compute shader type.
        /// </summary>
        public DivisionShader CompileShader(Type shaderType)
        {
            HLSLTranslationResult translation = Compiler.TranslateShader(shaderType);
            if (!translation.IsSuccess)
                throw new InvalidOperationException(translation.ErrorMessage);

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(
                translation, ShaderFlags.None, Options.ShaderModel);

            if (!compilation.IsSuccess)
                throw new InvalidOperationException(compilation.DebugMessage);

            return CreateShader(compilation, shaderType);
        }

        /// <summary>
        /// Wraps a compiled work graph library and creates its Direct3D 12 state object.
        /// </summary>
        public DivisionWorkGraph CreateWorkGraph(HLSLCompilationResult compilation, Type shaderType)
        {
            ArgumentNullException.ThrowIfNull(compilation);
            ArgumentNullException.ThrowIfNull(shaderType);

            if (!compilation.IsWorkGraph)
                throw new InvalidOperationException(
                    "This compilation is a compute shader. Use CreateShader or CompileShader instead.");

            if (!Features.SupportsWorkGraphs)
                throw new NotSupportedException(
                    "This device does not support work graphs. Work graphs need shader model 6.8 and " +
                    $"Work Graphs Tier 1.0; reported {Features.HighestShaderModel} / {Features.WorkGraphsTier}.");

            (string name, uint slot, string kind)[] reflectedLayout = GetResourceLayout(shaderType).ToArray();
            DivisionShaderDescriptor? descriptor = null;
            bool usesDescriptor = compilation.UsedGeneratedDescriptor &&
                DivisionShaderDescriptors.TryGet(shaderType, out descriptor);

            (string name, uint slot, string kind)[] layout;
            ShaderUniformLayout? uniforms;

            if (usesDescriptor)
            {
                layout = descriptor!.Resources
                    .Select(resource => (resource.Name, resource.Slot, resource.Kind == DivisionResourceKind.Uav ? "UAV" : "SRV"))
                    .ToArray();

                uniforms = descriptor.Uniforms.Count > 0
                    ? ShaderUniformLayout.FromBindings(descriptor.UniformByteSize, descriptor.Uniforms)
                    : null;
            }
            else
            {
                layout = reflectedLayout;
                ShaderUniformLayout reflectedUniforms = ShaderUniformLayout.For(shaderType);
                uniforms = reflectedUniforms.Fields.Count > 0 ? reflectedUniforms : null;
            }

            return new DivisionWorkGraph(this, compilation, shaderType, layout, uniforms);
        }

        /// <summary>
        /// Convenience: translates and compiles a work graph type.
        /// </summary>
        public DivisionWorkGraph CompileWorkGraph(Type shaderType)
        {
            HLSLTranslationResult translation = Compiler.TranslateShader(shaderType);
            if (!translation.IsSuccess)
                throw new InvalidOperationException(translation.ErrorMessage);

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(
                translation, ShaderFlags.None, Options.ShaderModel);

            if (!compilation.IsSuccess)
                throw new InvalidOperationException(compilation.DebugMessage);

            return CreateWorkGraph(compilation, shaderType);
        }

        /// <summary>Creates a read-only 2D texture using the DXGI format matching <typeparamref name="T"/>.</summary>
        public Texture2D<T> CreateTexture2D<T>(int width, int height) where T : unmanaged
            => new(this, width, height, GpuTexture2DHelpers.GetFormat<T>());

        /// <summary>Creates a read-only 2D texture with an explicit DXGI format.</summary>
        public Texture2D<T> CreateTexture2D<T>(int width, int height, Format format) where T : unmanaged
            => new(this, width, height, format);

        /// <summary>Creates a read-write 2D texture using the DXGI format matching <typeparamref name="T"/>.</summary>
        public RWTexture2D<T> CreateRWTexture2D<T>(int width, int height) where T : unmanaged
            => new(this, width, height, GpuTexture2DHelpers.GetFormat<T>());

        /// <summary>Creates a read-write 2D texture with an explicit DXGI format.</summary>
        public RWTexture2D<T> CreateRWTexture2D<T>(int width, int height, Format format) where T : unmanaged
            => new(this, width, height, format);

        /// <summary>Creates a read-only 3D texture using the DXGI format matching <typeparamref name="T"/>.</summary>
        public Texture3D<T> CreateTexture3D<T>(int width, int height, int depth) where T : unmanaged
            => new(this, width, height, depth, GpuTexture3DHelpers.GetFormat<T>());

        /// <summary>Creates a read-only 3D texture with an explicit DXGI format.</summary>
        public Texture3D<T> CreateTexture3D<T>(int width, int height, int depth, Format format) where T : unmanaged
            => new(this, width, height, depth, format);

        /// <summary>Creates a read-write 3D texture using the DXGI format matching <typeparamref name="T"/>.</summary>
        public RWTexture3D<T> CreateRWTexture3D<T>(int width, int height, int depth) where T : unmanaged
            => new(this, width, height, depth, GpuTexture3DHelpers.GetFormat<T>());

        /// <summary>Creates a read-write 3D texture with an explicit DXGI format.</summary>
        public RWTexture3D<T> CreateRWTexture3D<T>(int width, int height, int depth, Format format) where T : unmanaged
            => new(this, width, height, depth, format);

        /// <summary>Creates a read-only structured buffer and uploads <paramref name="data"/>.</summary>
        public StructuredBuffer<T> CreateStructuredBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged
            => new(this, data);

        /// <summary>Creates a zero-initialized read-write structured buffer.</summary>
        public RWStructuredBuffer<T> CreateRWStructuredBuffer<T>(int count) where T : unmanaged
            => new(this, count);

        /// <summary>Creates a read-write structured buffer and uploads <paramref name="data"/>.</summary>
        public RWStructuredBuffer<T> CreateRWStructuredBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged
            => new(this, data);

        /// <summary>Creates a typed buffer and uploads <paramref name="data"/>.</summary>
        public Buffer<T> CreateBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged
            => new(this, data);

        /// <summary>Creates a zero-initialized read-write typed buffer.</summary>
        public RWBuffer<T> CreateRWBuffer<T>(int count) where T : unmanaged
            => new(this, count);

        /// <summary>Creates a read-write typed buffer and uploads <paramref name="data"/>.</summary>
        public RWBuffer<T> CreateRWBuffer<T>(ReadOnlySpan<T> data) where T : unmanaged
            => new(this, data);

        /// <summary>Creates a fence with an initial value.</summary>
        public DivisionFence CreateFence(ulong initialValue = 0)
            => new(Device.CreateFence(initialValue, FenceFlags.None));

        /// <summary>Raised the first time <see cref="CheckDeviceLost"/> observes device removal.</summary>
        public event Action<string>? DeviceLost;

        /// <summary>True when Direct3D 12 reports the device as removed.</summary>
        public bool IsDeviceLost => Device.DeviceRemovedReason.Failure;

        /// <summary>
        /// Polls the device state and raises <see cref="DeviceLost"/> once when the
        /// device has been removed.
        /// </summary>
        public bool CheckDeviceLost()
        {
            Result reason = Device.DeviceRemovedReason;
            if (reason.Success)
                return false;

            if (!_deviceLostRaised)
            {
                _deviceLostRaised = true;
                DeviceLost?.Invoke(reason.Description ?? "Device removed");
            }

            return true;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
                return;

            try
            {
                WaitForIdle();
            }
            catch
            {
                // Device removal during shutdown must not prevent releasing handles.
            }

            _disposed = true;

            DirectQueue.Dispose();
            ComputeQueue.Dispose();
            CopyQueue.Dispose();
            _uploadAllocator.Dispose();
            _descriptorHeap.Dispose();
            Device.Dispose();
        }
    }
}
