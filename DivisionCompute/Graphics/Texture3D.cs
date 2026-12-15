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
    /// CPU-side owner of a read-only Direct3D 12 3D texture.
    /// </summary>
    public partial class Texture3D<T> : DivisionTextureBase where T : unmanaged
    {
        internal Texture3D(DivisionComputeContext context, int width, int height, int depth, Format format)
            : base(
                context,
                CreateResource(context, width, height, depth, format),
                ResourceStates.Common,
                width,
                height,
                depth,
                format,
                GpuTexture3DHelpers.GetElementSize<T>(),
                writable: false)
        {
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, int width, int height, int depth, Format format)
        {
            if (format == Format.Unknown)
                throw new ArgumentException("A texture format is required.", nameof(format));

            GpuTexture3DHelpers.ValidateSize(width, height, depth);
            return GpuTexture3DHelpers.CreateTexture(context, width, height, depth, format, writable: false, $"Texture3D<{typeof(T).Name}>");
        }

        /// <summary>Copies the current GPU contents into a new CPU array in x/y/z order.</summary>
        public T[] GetData(DivisionCommandQueue? queue = null)
            => GpuTexture3DHelpers.Read<T>(Context, this, Width, Height, Depth, Format, queue);

        /// <summary>Copies the current GPU contents into an existing CPU array.</summary>
        public void GetData(Span<T> destination, DivisionCommandQueue? queue = null)
            => GpuTexture3DHelpers.Read<T>(Context, this, Width, Height, Depth, Format, destination, queue);

        /// <summary>Uploads a complete CPU volume into the texture.</summary>
        public void SetData(ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuTexture3DHelpers.Write(Context, this, Width, Height, Depth, data, queue);

        /// <summary>Copies this texture into <paramref name="destination"/> on the GPU.</summary>
        public void CopyTo(Texture3D<T> destination, DivisionCommandQueue? queue = null)
        {
            ArgumentNullException.ThrowIfNull(destination);
            if (Width != destination.Width || Height != destination.Height || Depth != destination.Depth)
                throw new ArgumentException("The source and destination volumes must have the same dimensions.");
            if (Format != destination.Format)
                throw new ArgumentException("The source and destination volumes must have the same format.");

            GpuTextureHelpers.Copy(Context, this, destination, queue);
        }
    }
}
