//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
namespace DivisionEngine
{
    /// <summary>
    /// Options for creating a <see cref="DivisionComputeContext"/>.
    /// </summary>
    public sealed class DivisionComputeContextOptions
    {
        /// <summary>
        /// Enables the Direct3D 12 debug layer before the device is created. Test runs
        /// should enable this; production hosts usually leave it off for speed.
        /// </summary>
        public bool EnableDebugLayer { get; set; }

        /// <summary>
        /// Enables GPU-based validation when the debug layer is enabled. This requires
        /// the Graphics Tools optional feature and Developer Mode, and makes execution
        /// very slow; use it selectively when hunting synchronization bugs.
        /// </summary>
        public bool EnableGpuBasedValidation { get; set; }

        /// <summary>
        /// Uses the WARP software adapter instead of a hardware adapter.
        /// </summary>
        public bool UseWarp { get; set; }

        /// <summary>
        /// Falls back to WARP when no hardware adapter can create a device.
        /// </summary>
        public bool AllowSoftwareAdapter { get; set; }

        /// <summary>
        /// Index of the hardware adapter to use, in DXGI enumeration order. Ignored
        /// when <see cref="UseWarp"/> is set.
        /// </summary>
        public int AdapterIndex { get; set; }

        /// <summary>
        /// When true (the default), the library inserts GPU waits when a resource is
        /// used on a different queue than the one that last used it. Set to false to
        /// manage every cross-queue dependency yourself.
        /// </summary>
        public bool AutoSynchronizeQueues { get; set; } = true;

        /// <summary>
        /// Number of command lists kept per queue. When every list in the pool is still
        /// in flight, acquiring another one waits for the oldest to finish.
        /// </summary>
        public int CommandListPoolSize { get; set; } = 8;

        /// <summary>
        /// Descriptors reserved for one recorded command list. A long batch with many
        /// dispatches fails with a clear error instead of corrupting memory if it runs out.
        /// </summary>
        public int DescriptorsPerCommandList { get; set; } = 8192;

        /// <summary>
        /// Size of the upload ring used for buffer/texture uploads and uniform data.
        /// When the ring is full the library waits for the GPU and reuses it from the start.
        /// Buffer and texture uploads larger than the ring are split into chunks that
        /// are copied through it one at a time; the ring size only bounds a single chunk
        /// (and the staging capacity reused before the queue is drained).
        /// </summary>
        public int UploadRingSizeInBytes { get; set; } = 64 * 1024 * 1024;

        /// <summary>
        /// Default shader model for compute kernels compiled by this context.
        /// </summary>
        public DivisionShaderModel ShaderModel { get; set; } = DivisionShaderModel.Model6_0;

        internal void Validate()
        {
            if (AdapterIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(AdapterIndex), "Adapter index cannot be negative.");
            if (CommandListPoolSize is < 1 or > 64)
                throw new ArgumentOutOfRangeException(nameof(CommandListPoolSize), "Command list pool size must be between 1 and 64.");
            if (DescriptorsPerCommandList is < 64 or > 1_000_000)
                throw new ArgumentOutOfRangeException(nameof(DescriptorsPerCommandList), "Descriptors per command list must be between 64 and 1,000,000.");
            if (UploadRingSizeInBytes < 1024 * 1024)
                throw new ArgumentOutOfRangeException(nameof(UploadRingSizeInBytes), "Upload ring must be at least 1 MiB.");
        }
    }
}
