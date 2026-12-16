//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Shared validation, upload and readback plumbing for GPU buffers.
    /// </summary>
    internal static class GpuBufferHelpers
    {
        internal static int GetStride<T>() where T : unmanaged
        {
            int stride = ShaderStructLayout.GetStride<T>();
            if (stride <= 0 || stride > 2048 || stride % 4 != 0)
                throw new NotSupportedException(
                    $"Type '{typeof(T).Name}' has a {stride}-byte stride. Structured-buffer strides must be a positive multiple of 4 and at most 2048 bytes.");
            return stride;
        }

        internal static int GetTypedElementSize<T>() where T : unmanaged
        {
            _ = DXGIFormatMapper.GetFormat<T>();
            return Unsafe.SizeOf<T>();
        }

        internal static void ValidateCount(int count, int stride)
        {
            if (count <= 0)
                throw new ArgumentOutOfRangeException(nameof(count), count, "A GPU buffer must contain at least one element.");

            long sizeInBytes = (long)count * stride;
            if (sizeInBytes > uint.MaxValue)
                throw new ArgumentOutOfRangeException(
                    nameof(count), count, $"The buffer would be {sizeInBytes} bytes, which exceeds the supported buffer size limit.");
        }

        internal static ID3D12Resource CreateDefaultBuffer(
            DivisionComputeContext context,
            int count,
            int stride,
            ResourceFlags flags,
            string name)
        {
            ulong sizeInBytes = (ulong)count * (ulong)stride;
            ResourceDescription description = DivisionD3D12Helpers.BufferDescription(sizeInBytes, flags);

            ID3D12Resource resource = context.Device.CreateCommittedResource(
                new HeapProperties(HeapType.Default),
                HeapFlags.None,
                description,
                ResourceStates.Common,
                null);

            resource.Name = name;
            return resource;
        }

        /// <summary>
        /// Uploads initial bytes into a newly created default-heap resource. The
        /// resource is left in the copy-destination state; the next shader use
        /// transitions it as needed.
        /// </summary>
        internal static void UploadInitialData(
            DivisionComputeContext context,
            DivisionGpuResource target,
            ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty)
                return;

            if ((ulong)data.Length > (ulong)target.SizeInBytes)
                throw new ArgumentException("The initial data is larger than the target resource.", nameof(data));

            lock (context.SyncRoot)
                UploadBytes(context, target, 0, data, context.DirectQueue);
        }

        /// <summary>
        /// Copies <paramref name="data"/> into <paramref name="target"/> at
        /// <paramref name="destinationByteOffset"/>. A payload larger than the upload
        /// ring is split into chunks: each chunk is staged in the ring and copied by its
        /// own command list, and the next chunk is allocated only after that list has
        /// been submitted, so a ring wrap can drain the queues safely.
        /// </summary>
        private static void UploadBytes(
            DivisionComputeContext context,
            DivisionGpuResource target,
            ulong destinationByteOffset,
            ReadOnlySpan<byte> data,
            DivisionCommandQueue uploadQueue)
        {
            int chunkSize = context.UploadAllocator.MaxUploadChunkSize;
            int offset = 0;
            while (offset < data.Length)
            {
                int count = Math.Min(chunkSize, data.Length - offset);
                ReadOnlySpan<byte> chunk = data.Slice(offset, count);

                // Allocate before opening the command list: a ring wrap waits for the
                // queues to drain and refuses to do so while a list is open.
                ulong uploadOffset = context.UploadAllocator.Allocate(count, 256);
                context.UploadAllocator.Write(uploadOffset, chunk);

                using DivisionCommandList list = uploadQueue.CreateCommandList();
                target.Transition(list, ResourceStates.CopyDest);
                list.Native.CopyBufferRegion(
                    target.Resource,
                    destinationByteOffset + (ulong)offset,
                    context.UploadAllocator.Resource,
                    uploadOffset,
                    (ulong)count);
                list.Submit();

                offset += count;
            }
        }

        internal static T[] Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource resource,
            int count,
            int stride,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            var result = new T[count];
            Read(context, resource, count, stride, result, queue);
            return result;
        }

        internal static void Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource resource,
            int count,
            int stride,
            Span<T> destination,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            ValidateCount(count, stride);
            if (destination.Length < count)
                throw new ArgumentException(
                    $"The destination has {destination.Length} elements but the buffer has {count}.",
                    nameof(destination));

            if (resource.ReservationOwner is not null)
                throw new InvalidOperationException(
                    $"Cannot read GPU buffer '{resource.Name}' while it is used by an open command list.");

            ulong sizeInBytes = (ulong)count * (ulong)stride;
            DivisionCommandQueue readbackQueue = queue ?? context.DirectQueue;

            lock (context.SyncRoot)
            {
                DivisionCommandQueue? producer = resource.ProducerQueue;
                if (producer is not null && resource.ProducerFenceValue > 0)
                    producer.WaitForFenceValue(resource.ProducerFenceValue);

                using ID3D12Resource readback = context.Device.CreateCommittedResource(
                    new HeapProperties(HeapType.Readback),
                    HeapFlags.None,
                    DivisionD3D12Helpers.BufferDescription(sizeInBytes, ResourceFlags.None),
                    ResourceStates.CopyDest,
                    null);
                readback.Name = "DivisionCompute.Readback";

                using (DivisionCommandList list = readbackQueue.CreateCommandList())
                {
                    resource.Transition(list, ResourceStates.CopySource);
                    list.Native.CopyBufferRegion(readback, 0, resource.Resource, 0, sizeInBytes);
                    list.Submit();
                }

                readbackQueue.WaitIdle();

                Span<byte> mapped = readback.Map<byte>(0, checked((int)sizeInBytes));
                try
                {
                    unsafe
                    {
                        fixed (T* destinationPointer = destination)
                        {
                            System.Buffer.MemoryCopy(
                                Unsafe.AsPointer(ref MemoryMarshal.GetReference(mapped)),
                                destinationPointer,
                                (long)destination.Length * Unsafe.SizeOf<T>(),
                                (long)sizeInBytes);
                        }
                    }
                }
                finally
                {
                    readback.Unmap(0, null);
                }
            }
        }

        internal static void Write<T>(
            DivisionComputeContext context,
            DivisionGpuResource resource,
            ReadOnlySpan<T> data,
            int count,
            DivisionCommandQueue? queue = null,
            int elementOffset = 0) where T : unmanaged
        {
            if (elementOffset < 0 || elementOffset > count)
                throw new ArgumentOutOfRangeException(nameof(elementOffset), "The element offset is outside the buffer.");

            if (data.Length > count - elementOffset)
                throw new ArgumentException(
                    $"The source contains {data.Length} elements but the buffer only has {count - elementOffset} " +
                    $"elements available from offset {elementOffset}.",
                    nameof(data));

            if (data.IsEmpty)
                return;

            if (resource.ReservationOwner is not null)
                throw new InvalidOperationException(
                    $"Cannot update GPU buffer '{resource.Name}' while it is used by an open command list.");

            int stride = (int)((long)resource.SizeInBytes / Math.Max(1, count));
            ulong destinationOffset = (ulong)elementOffset * (ulong)stride;
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(data);
            DivisionCommandQueue uploadQueue = queue ?? context.DirectQueue;

            lock (context.SyncRoot)
                UploadBytes(context, resource, destinationOffset, bytes, uploadQueue);
        }
    }
}
