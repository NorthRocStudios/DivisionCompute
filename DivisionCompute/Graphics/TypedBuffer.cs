//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// CPU-side owner of a read-only typed Direct3D 12 buffer. Translates to HLSL
    /// <c>Buffer&lt;T&gt;</c>.
    /// </summary>
    public sealed partial class Buffer<T> : DivisionBufferBase where T : unmanaged
    {
        /// <summary>Creates a typed buffer and uploads <paramref name="data"/>.</summary>
        public Buffer(DivisionComputeContext context, ReadOnlySpan<T> data)
            : base(
                context,
                CreateResource(context, data),
                data.Length,
                GpuBufferHelpers.GetTypedElementSize<T>(),
                DXGIFormatMapper.GetFormat<T>(),
                structured: false,
                writable: false)
        {
            GpuBufferHelpers.UploadInitialData(context, this, MemoryMarshal.AsBytes(data));
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, ReadOnlySpan<T> data)
        {
            if (data.IsEmpty)
                throw new ArgumentException("A GPU buffer must contain at least one element.", nameof(data));

            int elementSize = GpuBufferHelpers.GetTypedElementSize<T>();
            GpuBufferHelpers.ValidateCount(data.Length, elementSize);
            return GpuBufferHelpers.CreateDefaultBuffer(
                context,
                data.Length,
                elementSize,
                ResourceFlags.None,
                $"Buffer<{typeof(T).Name}>");
        }

        /// <summary>Copies the current GPU contents into a new CPU array.</summary>
        public T[] GetData(DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Read<T>(Context, this, Count, Stride, queue);

        /// <summary>Copies the current GPU contents into an existing CPU array.</summary>
        public void GetData(Span<T> destination, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Read(Context, this, Count, Stride, destination, queue);

        /// <summary>Uploads new contents into the buffer.</summary>
        public void SetData(ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Write(Context, this, data, Count, queue);

        /// <summary>Uploads new contents into the buffer starting at <paramref name="elementOffset"/>.</summary>
        public void SetData(int elementOffset, ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Write(Context, this, data, Count, queue, elementOffset);
    }

    /// <summary>
    /// CPU-side owner of a read-write typed Direct3D 12 buffer. Translates to HLSL
    /// <c>RWBuffer&lt;T&gt;</c>.
    /// </summary>
    public sealed partial class RWBuffer<T> : DivisionBufferBase where T : unmanaged
    {
        /// <summary>Creates a zero-initialized read-write typed buffer.</summary>
        public RWBuffer(DivisionComputeContext context, int count)
            : base(
                context,
                CreateResource(context, count, GpuBufferHelpers.GetTypedElementSize<T>()),
                count,
                GpuBufferHelpers.GetTypedElementSize<T>(),
                DXGIFormatMapper.GetFormat<T>(),
                structured: false,
                writable: true)
        {
            byte[] zeros = new byte[checked(count * Stride)];
            GpuBufferHelpers.UploadInitialData(context, this, zeros);
        }

        /// <summary>Creates a read-write typed buffer and uploads <paramref name="data"/>.</summary>
        public RWBuffer(DivisionComputeContext context, ReadOnlySpan<T> data)
            : base(
                context,
                CreateResource(context, data),
                data.Length,
                GpuBufferHelpers.GetTypedElementSize<T>(),
                DXGIFormatMapper.GetFormat<T>(),
                structured: false,
                writable: true)
        {
            GpuBufferHelpers.UploadInitialData(context, this, MemoryMarshal.AsBytes(data));
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, int count, int elementSize)
        {
            GpuBufferHelpers.ValidateCount(count, elementSize);
            return GpuBufferHelpers.CreateDefaultBuffer(
                context,
                count,
                elementSize,
                ResourceFlags.AllowUnorderedAccess,
                $"RWBuffer<{typeof(T).Name}>");
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, ReadOnlySpan<T> data)
        {
            if (data.IsEmpty)
                throw new ArgumentException("A GPU buffer must contain at least one element.", nameof(data));

            int elementSize = GpuBufferHelpers.GetTypedElementSize<T>();
            GpuBufferHelpers.ValidateCount(data.Length, elementSize);
            return GpuBufferHelpers.CreateDefaultBuffer(
                context,
                data.Length,
                elementSize,
                ResourceFlags.AllowUnorderedAccess,
                $"RWBuffer<{typeof(T).Name}>");
        }

        /// <summary>Copies the current GPU contents into a new CPU array.</summary>
        public T[] GetData(DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Read<T>(Context, this, Count, Stride, queue);

        /// <summary>Copies the current GPU contents into an existing CPU array.</summary>
        public void GetData(Span<T> destination, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Read(Context, this, Count, Stride, destination, queue);

        /// <summary>Uploads new contents into the buffer. A shorter span updates the leading elements.</summary>
        public void SetData(ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Write(Context, this, data, Count, queue);

        /// <summary>Uploads new contents into the buffer starting at <paramref name="elementOffset"/>.</summary>
        public void SetData(int elementOffset, ReadOnlySpan<T> data, DivisionCommandQueue? queue = null)
            => GpuBufferHelpers.Write(Context, this, data, Count, queue, elementOffset);
    }
}
