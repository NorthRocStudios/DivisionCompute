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
    /// CPU-side owner of a read-write Direct3D 12 3D texture.
    /// </summary>
    public sealed partial class RWTexture3D<T> : DivisionTextureBase where T : unmanaged
    {
        internal RWTexture3D(DivisionComputeContext context, int width, int height, int depth, Format format)
            : base(
                context,
                CreateResource(context, width, height, depth, format),
                ResourceStates.Common,
                width,
                height,
                depth,
                format,
                GpuTexture3DHelpers.GetElementSize<T>(),
                writable: true)
        {
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, int width, int height, int depth, Format format)
        {
            if (format == Format.Unknown)
                throw new ArgumentException("A texture format is required.", nameof(format));

            GpuTexture3DHelpers.ValidateSize(width, height, depth);
            return GpuTexture3DHelpers.CreateTexture(context, width, height, depth, format, writable: true, $"RWTexture3D<{typeof(T).Name}>");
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
    }
}
