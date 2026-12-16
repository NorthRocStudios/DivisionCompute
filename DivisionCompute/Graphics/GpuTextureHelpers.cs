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
using Vortice.DXGI;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Shared upload/readback/copy plumbing for 2D and 3D textures.
    /// </summary>
    internal static class GpuTextureHelpers
    {
        internal static void Upload(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            Format format,
            int elementSize,
            ReadOnlySpan<byte> data,
            DivisionCommandQueue? queue = null)
        {
            long expectedBytes = (long)width * height * depth * elementSize;
            if (data.Length != expectedBytes)
                throw new ArgumentException(
                    $"The source contains {data.Length} bytes but the texture requires {expectedBytes}.",
                    nameof(data));

            if (texture.ReservationOwner is not null)
                throw new InvalidOperationException(
                    $"Cannot upload into GPU texture '{texture.Name}' while it is used by an open command list.");

            uint rowPitch = DivisionD3D12Helpers.RowPitch(width, elementSize);
            ulong slicePitch = (ulong)rowPitch * (ulong)height;

            DivisionCommandQueue uploadQueue = queue ?? context.DirectQueue;
            int chunkBudget = context.UploadAllocator.MaxUploadChunkSize;

            // A texture that fits in the ring is copied in one go, as before. Larger
            // textures are staged in chunks: whole slices when a slice fits in the ring,
            // otherwise rows of one slice. Every chunk is allocated, written and
            // submitted before the next one is allocated, so a ring wrap can drain.
            bool chunkBySlice;
            int rowsPerChunk;
            int slicesPerChunk;
            if (slicePitch <= (ulong)chunkBudget)
            {
                chunkBySlice = true;
                rowsPerChunk = height;
                slicesPerChunk = (int)Math.Min((ulong)depth, (ulong)chunkBudget / slicePitch);
            }
            else
            {
                if (rowPitch > (ulong)chunkBudget)
                    throw new ArgumentOutOfRangeException(
                        nameof(width),
                        $"A texture row ({rowPitch} bytes) is larger than the upload ring ({chunkBudget} bytes), " +
                        "so the texture cannot be staged through it.");

                chunkBySlice = false;
                rowsPerChunk = (int)Math.Min((ulong)height, (ulong)chunkBudget / rowPitch);
                slicesPerChunk = 1;
            }

            lock (context.SyncRoot)
            {
                if (chunkBySlice)
                {
                    for (int z = 0; z < depth; z += slicesPerChunk)
                    {
                        int slices = Math.Min(slicesPerChunk, depth - z);
                        int chunkBytes = checked((int)(slicePitch * (ulong)slices));

                        ulong uploadOffset = context.UploadAllocator.Allocate(chunkBytes, 512);
                        CopyChunkToRing(context, data, uploadOffset, width, height, elementSize, z, slices, 0, height, rowPitch);
                        SubmitChunk(context, texture, uploadQueue, uploadOffset, format, width, height, slices, rowPitch, 0, 0, z);
                    }
                }
                else
                {
                    for (int z = 0; z < depth; z++)
                    {
                        for (int y = 0; y < height; y += rowsPerChunk)
                        {
                            int rows = Math.Min(rowsPerChunk, height - y);
                            int chunkBytes = checked((int)((long)rowPitch * rows));

                            ulong uploadOffset = context.UploadAllocator.Allocate(chunkBytes, 512);
                            CopyChunkToRing(context, data, uploadOffset, width, height, elementSize, z, 1, y, rows, rowPitch);
                            SubmitChunk(context, texture, uploadQueue, uploadOffset, format, width, rows, 1, rowPitch, 0, y, z);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Copies the rows of one chunk from the CPU image into the mapped upload ring.
        /// <paramref name="startSlice"/> and <paramref name="sliceCount"/> select whole
        /// slices when a slice chunk is used; <paramref name="startRow"/> and
        /// <paramref name="rowCount"/> select a band of rows otherwise.
        /// </summary>
        private static unsafe void CopyChunkToRing(
            DivisionComputeContext context,
            ReadOnlySpan<byte> data,
            ulong uploadOffset,
            int width,
            int height,
            int elementSize,
            int startSlice,
            int sliceCount,
            int startRow,
            int rowCount,
            uint rowPitch)
        {
            int rowBytes = width * elementSize;
            ulong ringSlicePitch = (ulong)rowPitch * (ulong)rowCount;
            byte* destination = (byte*)context.UploadAllocator.PointerAt(uploadOffset);
            fixed (byte* source = data)
            {
                for (int slice = 0; slice < sliceCount; slice++)
                {
                    int z = startSlice + slice;
                    for (int row = 0; row < rowCount; row++)
                    {
                        int y = startRow + row;
                        byte* src = source + ((long)z * height + y) * rowBytes;
                        byte* dst = destination + (long)slice * (long)ringSlicePitch + (long)row * rowPitch;
                        System.Buffer.MemoryCopy(src, dst, rowBytes, rowBytes);
                    }
                }
            }
        }

        /// <summary>
        /// Submits one placed-footprint copy from the ring into the texture. The placed
        /// footprint offset is 512-byte aligned and the rows are packed with
        /// <paramref name="rowPitch"/>; <paramref name="x"/><paramref name="y"/><paramref name="z"/>
        /// locate the destination chunk inside the subresource.
        /// </summary>
        private static void SubmitChunk(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            DivisionCommandQueue uploadQueue,
            ulong uploadOffset,
            Format format,
            int width,
            int height,
            int depth,
            uint rowPitch,
            int x,
            int y,
            int z)
        {
            using DivisionCommandList list = uploadQueue.CreateCommandList();
            texture.Transition(list, ResourceStates.CopyDest);

            var placed = new PlacedSubresourceFootPrint
            {
                Offset = uploadOffset,
                Footprint = new SubresourceFootPrint(format, (uint)width, (uint)height, (uint)depth, rowPitch),
            };

            var sourceLocation = new TextureCopyLocation(context.UploadAllocator.Resource, placed);
            var destinationLocation = new TextureCopyLocation(texture.Resource, 0);
            list.Native.CopyTextureRegion(destinationLocation, (uint)x, (uint)y, (uint)z, sourceLocation, null);
            list.Submit();
        }

        internal static T[] Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            Format format,
            int elementSize,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            var result = new T[checked(width * height * depth)];
            Read<T>(context, texture, width, height, depth, format, elementSize, result, queue);
            return result;
        }

        internal static void Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            Format format,
            int elementSize,
            Span<T> destination,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            int elementCount = checked(width * height * depth);
            if (destination.Length < elementCount)
                throw new ArgumentException(
                    $"The destination has {destination.Length} elements but the texture has {elementCount}.",
                    nameof(destination));

            if (texture.ReservationOwner is not null)
                throw new InvalidOperationException(
                    $"Cannot read GPU texture '{texture.Name}' while it is used by an open command list.");

            uint rowPitch = DivisionD3D12Helpers.RowPitch(width, elementSize);
            ulong slicePitch = (ulong)rowPitch * (ulong)height;
            ulong totalBytes = slicePitch * (ulong)depth;
            if (totalBytes > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(depth), "The texture is too large for a single readback allocation.");

            DivisionCommandQueue readbackQueue = queue ?? context.DirectQueue;

            lock (context.SyncRoot)
            {
                DivisionCommandQueue? producer = texture.ProducerQueue;
                if (producer is not null && texture.ProducerFenceValue > 0)
                    producer.WaitForFenceValue(texture.ProducerFenceValue);

                using ID3D12Resource readback = context.Device.CreateCommittedResource(
                    new HeapProperties(HeapType.Readback),
                    HeapFlags.None,
                    DivisionD3D12Helpers.BufferDescription(totalBytes, ResourceFlags.None),
                    ResourceStates.CopyDest,
                    null);
                readback.Name = "DivisionCompute.TextureReadback";

                using (DivisionCommandList list = readbackQueue.CreateCommandList())
                {
                    texture.Transition(list, ResourceStates.CopySource);

                    var placed = new PlacedSubresourceFootPrint
                    {
                        Offset = 0,
                        Footprint = new SubresourceFootPrint(format, (uint)width, (uint)height, (uint)depth, rowPitch),
                    };

                    var destinationLocation = new TextureCopyLocation(readback, placed);
                    var sourceLocation = new TextureCopyLocation(texture.Resource, 0);
                    list.Native.CopyTextureRegion(destinationLocation, 0, 0, 0, sourceLocation, null);
                    list.Submit();
                }

                readbackQueue.WaitIdle();

                Span<byte> mapped = readback.Map<byte>(0, checked((int)totalBytes));
                try
                {
                    unsafe
                    {
                        fixed (T* destinationPointer = destination)
                        {
                            byte* destinationBytes = (byte*)destinationPointer;
                            byte* sourceBytes = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(mapped));
                            int rowBytes = width * elementSize;

                            for (int z = 0; z < depth; z++)
                            {
                                for (int y = 0; y < height; y++)
                                {
                                    byte* src = sourceBytes + (long)z * (long)slicePitch + (long)y * rowPitch;
                                    byte* dst = destinationBytes + ((long)z * height + y) * rowBytes;
                                    System.Buffer.MemoryCopy(src, dst, rowBytes, rowBytes);
                                }
                            }
                        }
                    }
                }
                finally
                {
                    readback.Unmap(0, null);
                }
            }
        }

        internal static void Copy(
            DivisionComputeContext context,
            DivisionGpuResource source,
            DivisionGpuResource destination,
            DivisionCommandQueue? queue = null)
        {
            if (ReferenceEquals(source, destination))
                throw new ArgumentException("Cannot copy a texture into itself.", nameof(destination));

            if (source.ReservationOwner is not null || destination.ReservationOwner is not null)
                throw new InvalidOperationException("Cannot copy a texture while a command list using it is open.");

            lock (context.SyncRoot)
            {
                using DivisionCommandList list = (queue ?? context.DirectQueue).CreateCommandList();
                source.Transition(list, ResourceStates.CopySource);
                destination.Transition(list, ResourceStates.CopyDest);
                list.Native.CopyResource(destination.Resource, source.Resource);
                list.Submit();
            }
        }
    }
}
