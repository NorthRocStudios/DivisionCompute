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

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// CPU-side owner of a read-write Direct3D 12 structured buffer.
    /// </summary>
    public sealed partial class RWStructuredBuffer<T> : DivisionBufferBase where T : unmanaged
    {
        /// <summary>Creates a zero-initialized read-write structured buffer.</summary>
        public RWStructuredBuffer(DivisionComputeContext context, int count)
            : base(
                context,
                CreateResource(context, count, GpuBufferHelpers.GetStride<T>()),
                count,
                GpuBufferHelpers.GetStride<T>(),
                null,
                structured: true,
                writable: true)
        {
            byte[] zeros = new byte[checked(count * Stride)];
            GpuBufferHelpers.UploadInitialData(context, this, zeros);
        }

        /// <summary>Creates a read-write structured buffer and uploads <paramref name="data"/>.</summary>
        public RWStructuredBuffer(DivisionComputeContext context, ReadOnlySpan<T> data)
            : base(
                context,
                CreateResource(context, data),
                data.Length,
                GpuBufferHelpers.GetStride<T>(),
                null,
                structured: true,
                writable: true)
        {
            GpuBufferHelpers.UploadInitialData(context, this, MemoryMarshal.AsBytes(data));
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, int count, int stride)
        {
            GpuBufferHelpers.ValidateCount(count, stride);
            return GpuBufferHelpers.CreateDefaultBuffer(
                context,
                count,
                stride,
                ResourceFlags.AllowUnorderedAccess,
                $"RWStructuredBuffer<{typeof(T).Name}>");
        }

        private static ID3D12Resource CreateResource(DivisionComputeContext context, ReadOnlySpan<T> data)
        {
            if (data.IsEmpty)
                throw new ArgumentException("A GPU buffer must contain at least one element.", nameof(data));

            int stride = GpuBufferHelpers.GetStride<T>();
            GpuBufferHelpers.ValidateCount(data.Length, stride);
            return GpuBufferHelpers.CreateDefaultBuffer(
                context,
                data.Length,
                stride,
                ResourceFlags.AllowUnorderedAccess,
                $"RWStructuredBuffer<{typeof(T).Name}>");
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
