//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine
{
    /// <summary>
    /// Persistently mapped upload ring. Every allocation stays valid until the ring
    /// wraps, at which point all queues are drained before memory is reused.
    /// </summary>
    /// <remarks>
    /// A single allocation cannot exceed the ring, so the buffer and texture helpers
    /// copy any larger upload through the ring in chunks. Chunked uploads allocate one
    /// chunk, submit it, and only then allocate the next; when the ring wraps it drains
    /// the queues safely while no command list is open.
    /// </remarks>
    internal sealed class DivisionUploadAllocator : IDisposable
    {
        private readonly DivisionComputeContext _context;
        private readonly ID3D12Resource _resource;
        private unsafe byte* _mapped;
        private ulong _offset;
        private bool _disposed;

        internal DivisionUploadAllocator(DivisionComputeContext context, int capacityInBytes)
        {
            _context = context;
            Capacity = (ulong)capacityInBytes;

            var description = new ResourceDescription
            {
                Dimension = ResourceDimension.Buffer,
                Alignment = 0,
                Width = Capacity,
                Height = 1,
                DepthOrArraySize = 1,
                MipLevels = 1,
                Format = Format.Unknown,
                SampleDescription = new SampleDescription(1, 0),
                Layout = TextureLayout.RowMajor,
                Flags = ResourceFlags.None,
            };

            _resource = context.Device.CreateCommittedResource(
                new HeapProperties(HeapType.Upload),
                HeapFlags.None,
                description,
                ResourceStates.GenericRead,
                null);

            _resource.Name = "DivisionCompute.UploadRing";
            unsafe
            {
                _mapped = _resource.Map<byte>(0);
            }
        }

        internal ulong Capacity { get; }

        /// <summary>
        /// Bytes that can still be allocated before the next allocation would wrap and drain
        /// the queues. Conservative: assumes the next allocation is 512-byte aligned.
        /// </summary>
        internal ulong RemainingBytes
        {
            get
            {
                ulong aligned = AlignUp(_offset, 512);
                return aligned >= Capacity ? 0 : Capacity - aligned;
            }
        }

        /// <summary>
        /// Largest single allocation the ring can serve. Buffer and texture uploads
        /// larger than this are split into chunks of at most this size.
        /// </summary>
        internal int MaxUploadChunkSize => (int)Math.Min(Capacity, (ulong)int.MaxValue);

        internal ID3D12Resource Resource => _resource;

        /// <summary>
        /// Reserves <paramref name="size"/> bytes aligned to <paramref name="alignment"/>.
        /// Returns the byte offset inside the ring.
        /// </summary>
        internal ulong Allocate(int size, int alignment = 256)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DivisionUploadAllocator));

            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(alignment);

            if ((ulong)size > Capacity)
                throw new ArgumentOutOfRangeException(
                    nameof(size),
                    $"The allocation of {size} bytes is larger than the upload ring ({Capacity} bytes).");

            ulong aligned = AlignUp(_offset, (ulong)alignment);
            if (aligned + (ulong)size > Capacity)
            {
                if (_context.HasOpenCommandLists)
                    throw new InvalidOperationException(
                        "The upload ring is full while a command list is still open. " +
                        "Submit the open command list or increase UploadRingSizeInBytes.");

                _context.WaitForAllQueuesIdle();
                _offset = 0;
                aligned = 0;
            }

            _offset = aligned + (ulong)size;
            return aligned;
        }

        internal unsafe void Write(ulong offset, ReadOnlySpan<byte> data)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DivisionUploadAllocator));
            if (offset + (ulong)data.Length > Capacity)
                throw new ArgumentOutOfRangeException(nameof(offset));

            data.CopyTo(new Span<byte>(_mapped + offset, data.Length));
        }

        internal unsafe void* PointerAt(ulong offset)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DivisionUploadAllocator));
            if (offset > Capacity)
                throw new ArgumentOutOfRangeException(nameof(offset));

            return _mapped + offset;
        }

        internal ulong GpuAddress(ulong offset) => _resource.GPUVirtualAddress + offset;

        private static ulong AlignUp(ulong value, ulong alignment)
            => (value + alignment - 1) / alignment * alignment;

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            unsafe
            {
                _resource.Unmap(0, null);
                _mapped = null;
            }

            _resource.Dispose();
        }
    }
}
