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
    /// Allocation, upload and readback plumbing for 2D textures.
    /// </summary>
    internal static class GpuTexture2DHelpers
    {
        internal const int MaximumSize = 16384;

        internal static Format GetFormat<T>() where T : unmanaged => DXGIFormatMapper.GetFormat<T>();

        internal static int GetElementSize<T>() where T : unmanaged => Unsafe.SizeOf<T>();

        internal static void ValidateSize(int width, int height)
        {
            if (width <= 0 || width > MaximumSize)
                throw new ArgumentOutOfRangeException(
                    nameof(width), width, $"Texture width must be between 1 and {MaximumSize}.");

            if (height <= 0 || height > MaximumSize)
                throw new ArgumentOutOfRangeException(
                    nameof(height), height, $"Texture height must be between 1 and {MaximumSize}.");

            if ((long)width * height > int.MaxValue)
                throw new ArgumentOutOfRangeException(
                    nameof(width), width, "The texture has too many texels for a single CPU array.");
        }

        internal static void ValidateCopy(
            int sourceWidth,
            int sourceHeight,
            Format sourceFormat,
            int destinationWidth,
            int destinationHeight,
            Format destinationFormat)
        {
            if (sourceWidth != destinationWidth || sourceHeight != destinationHeight)
                throw new ArgumentException(
                    $"Cannot copy a {sourceWidth}x{sourceHeight} texture into a {destinationWidth}x{destinationHeight} texture.");

            if (sourceFormat != destinationFormat)
                throw new ArgumentException(
                    $"Cannot copy a {sourceFormat} texture into a {destinationFormat} texture.");
        }

        internal static ID3D12Resource CreateTexture(
            DivisionComputeContext context,
            int width,
            int height,
            Format format,
            bool writable,
            string name)
        {
            ResourceDescription description = DivisionD3D12Helpers.Texture2DDescription(
                width,
                height,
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
            Format format,
            DivisionCommandQueue? queue = null) where T : unmanaged
            => GpuTextureHelpers.Read<T>(context, texture, width, height, 1, format, Unsafe.SizeOf<T>(), queue);

        internal static void Read<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            Format format,
            Span<T> destination,
            DivisionCommandQueue? queue = null) where T : unmanaged
            => GpuTextureHelpers.Read<T>(context, texture, width, height, 1, format, Unsafe.SizeOf<T>(), destination, queue);

        internal static void Write<T>(
            DivisionComputeContext context,
            DivisionGpuResource texture,
            int width,
            int height,
            ReadOnlySpan<T> data,
            DivisionCommandQueue? queue = null) where T : unmanaged
        {
            ValidateSize(width, height);
            int expected = checked(width * height);
            if (data.Length != expected)
                throw new ArgumentException(
                    $"The source contains {data.Length} texels but the texture requires {expected}.",
                    nameof(data));

            GpuTextureHelpers.Upload(
                context,
                texture,
                width,
                height,
                1,
                format: texture is DivisionTextureBase typed ? typed.Format : throw new InvalidOperationException("Not a texture."),
                elementSize: Unsafe.SizeOf<T>(),
                MemoryMarshal.AsBytes(data),
                queue);
        }

        internal static void Copy(
            DivisionComputeContext context,
            DivisionGpuResource source,
            DivisionGpuResource destination,
            DivisionCommandQueue? queue = null)
            => GpuTextureHelpers.Copy(context, source, destination, queue);
    }
}
