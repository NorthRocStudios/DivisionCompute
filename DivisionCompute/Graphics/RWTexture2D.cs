//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// CPU-side owner of a read-write Direct3D 12 2D texture.
    /// </summary>
    public sealed partial class RWTexture2D<T> : DivisionTextureBase where T : unmanaged
    {
        internal RWTexture2D(DivisionComputeContext context, int width, int height, Format format)
            : base(
                context,
                CreateResource(context, width, height, format),
                ResourceStates.Common,
                width,
                height,
                1,
                format,
                GpuTexture2DHelpers.GetElementSize<T>(),
                writable: true)
        {
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, int width, int height, Format format)
        {
            if (format == Format.Unknown)
                throw new ArgumentException("A texture format is required.", nameof(format));

            GpuTexture2DHelpers.ValidateSize(width, height);
            return GpuTexture2DHelpers.CreateTexture(context, width, height, format, writable: true, $"RWTexture2D<{typeof(T).Name}>");
        }

        /// <summary>Copies the current GPU contents into a new CPU array in row-major order.</summary>
        public T[] GetData(DivisionCommandQueue? queue = null)
            => GpuTexture2DHelpers.Read<T>(Context, this, Width, Height, Format, queue);

        /// <summary>Copies the current GPU contents into an existing CPU array.</summary>
        public void GetData(Span<T> destination, DivisionCommandQueue? queue = null)
            => GpuTexture2DHelpers.Read<T>(Context, this, Width, Height, Format, destination, queue);

        /// <summary>Uploads a complete CPU image into the texture.</summary>
        public void SetData(ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuTexture2DHelpers.Write(Context, this, Width, Height, data, queue);

        /// <summary>Copies this texture into <paramref name="destination"/> on the GPU.</summary>
        public void CopyTo(RWTexture2D<T> destination, DivisionCommandQueue? queue = null)
        {
            ArgumentNullException.ThrowIfNull(destination);
            GpuTexture2DHelpers.ValidateCopy(Width, Height, Format, destination.Width, destination.Height, destination.Format);
            GpuTexture2DHelpers.Copy(Context, this, destination, queue);
        }
    }
}
