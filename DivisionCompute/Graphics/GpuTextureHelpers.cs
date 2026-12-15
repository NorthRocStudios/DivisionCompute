//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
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
            ulong totalBytes = slicePitch * (ulong)depth;
            if (totalBytes > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(depth), "The texture is too large for the upload ring.");

            DivisionCommandQueue uploadQueue = queue ?? context.DirectQueue;

            lock (context.SyncRoot)
            {
                ulong uploadOffset = context.UploadAllocator.Allocate((int)totalBytes, 256);
                int rowBytes = width * elementSize;

                unsafe
                {
                    byte* destination = (byte*)context.UploadAllocator.PointerAt(uploadOffset);
                    fixed (byte* source = data)
                    {
                        for (int z = 0; z < depth; z++)
                        {
                            for (int y = 0; y < height; y++)
                            {
                                byte* src = source + ((long)z * height + y) * rowBytes;
                                byte* dst = destination + (long)z * (long)slicePitch + (long)y * rowPitch;
                                System.Buffer.MemoryCopy(src, dst, rowBytes, rowBytes);
                            }
                        }
                    }
                }

                using DivisionCommandList list = uploadQueue.CreateCommandList();
                texture.Transition(list, ResourceStates.CopyDest);

                var placed = new PlacedSubresourceFootPrint
                {
                    Offset = uploadOffset,
                    Footprint = new SubresourceFootPrint(format, (uint)width, (uint)height, (uint)depth, rowPitch),
                };

                var sourceLocation = new TextureCopyLocation(context.UploadAllocator.Resource, placed);
                var destinationLocation = new TextureCopyLocation(texture.Resource, 0);
                list.Native.CopyTextureRegion(destinationLocation, 0, 0, 0, sourceLocation, null);
                list.Submit();
            }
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
