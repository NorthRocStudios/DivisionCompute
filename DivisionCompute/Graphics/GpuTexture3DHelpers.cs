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
    /// Allocation, upload and readback plumbing for 3D textures.
    /// </summary>
    internal static class GpuTexture3DHelpers
    {
        internal const int MaximumSize = 2048;

        internal static Format GetFormat<T>() where T : unmanaged => DXGIFormatMapper.GetFormat<T>();

        internal static int GetElementSize<T>() where T : unmanaged => Unsafe.SizeOf<T>();

        internal static void ValidateSize(int width, int height, int depth)
        {
            if (width <= 0 || width > MaximumSize)
                throw new ArgumentOutOfRangeException(
                    nameof(width), width, $"Texture width must be between 1 and {MaximumSize}.");

            if (height <= 0 || height > MaximumSize)
                throw new ArgumentOutOfRangeException(
                    nameof(height), height, $"Texture height must be between 1 and {MaximumSize}.");

            if (depth <= 0 || depth > MaximumSize)
                throw new ArgumentOutOfRangeException(
                    nameof(depth), depth, $"Texture depth must be between 1 and {MaximumSize}.");

            if ((long)width * height * depth > int.MaxValue)
                throw new ArgumentOutOfRangeException(
                    nameof(width), width, "The texture has too many voxels for a single CPU array.");
        }

        internal static ID3D12Resource CreateTexture(
            DivisionComputeContext context,
            int width,
            int height,
            int depth,
            Format format,
            bool writable,
            string name)
        {
            ResourceDescription description = DivisionD3D12Helpers.Texture3DDescription(
                width,
                height,
                depth,
                format,
                writable ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None);

            ID3D12Resource resource = context.Device.CreateCommittedResource(
                new HeapProperties(HeapType.Default),
                HeapFlags.None,
                description,
                ResourceStates.Common,
                null);

            resource.Name = name;
            return resource;
        }

        internal static T[] Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            Format format,
            DivisionCommandQueue? queue = null) where T : unmanaged
            => GpuTextureHelpers.Read<T>(context, texture, width, height, depth, format, Unsafe.SizeOf<T>(), queue);

        internal static void Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            Format format,
            Span<T> destination,
            DivisionCommandQueue? queue = null) where T : unmanaged
            => GpuTextureHelpers.Read<T>(context, texture, width, height, depth, format, Unsafe.SizeOf<T>(), destination, queue);

        internal static void Write<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            int depth,
            ReadOnlySpan<T> data,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            ValidateSize(width, height, depth);
            int expected = checked(width * height * depth);
            if (data.Length != expected)
                throw new ArgumentException(
                    $"The source contains {data.Length} voxels but the texture requires {expected}.",
                    nameof(data));

            Format format = texture is DivisionTextureBase typed
                ? typed.Format
                : throw new InvalidOperationException("Not a texture.");

            GpuTextureHelpers.Upload(
                context,
                texture,
                width,
                height,
                depth,
                format,
                Unsafe.SizeOf<T>(),
                MemoryMarshal.AsBytes(data),
                queue);
        }
    }
}
