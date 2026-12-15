//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Common base for GPU buffers: element count/stride, buffer descriptor creation
    /// and the SRV/UAV shapes shared by structured and typed buffers.
    /// </summary>
    public abstract class DivisionBufferBase : DivisionGpuResource
    {
        private const uint DefaultShader4ComponentMapping = 0x1688;

        internal DivisionBufferBase(
            DivisionComputeContext context,
            ID3D12Resource resource,
            int count,
            int stride,
            Format? format,
            bool structured,
            bool writable,
            ResourceStates initialState = ResourceStates.Common)
            : base(context, resource, initialState, (long)count * stride)
        {
            Count = count;
            Stride = stride;
            BufferFormat = format;
            IsStructured = structured;
            Writable = writable;
        }

        /// <summary>Number of elements in the buffer.</summary>
        public int Count { get; }

        /// <summary>Size of one element in bytes.</summary>
        public int Stride { get; }

        /// <summary>Alias for <see cref="Count"/>, matching shader-side <c>Length</c>.</summary>
        public int Length => Count;

        internal Format? BufferFormat { get; }
        internal bool IsStructured { get; }
        internal bool Writable { get; }

        internal override bool SupportsSrv => true;
        internal override bool SupportsUav => Writable;

        internal override void WriteSrvDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
        {
            var description = new ShaderResourceViewDescription
            {
                Format = IsStructured ? Format.Unknown : BufferFormat!.Value,
                ViewDimension = ShaderResourceViewDimension.Buffer,
                Shader4ComponentMapping = DefaultShader4ComponentMapping,
                Buffer = new BufferShaderResourceView
                {
                    FirstElement = 0,
                    NumElements = (uint)Count,
                    StructureByteStride = IsStructured ? (uint)Stride : 0,
                    Flags = BufferShaderResourceViewFlags.None,
                },
            };

            device.CreateShaderResourceView(Resource, description, destination);
        }

        internal override void WriteUavDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
        {
            if (!SupportsUav)
                throw new System.NotSupportedException($"GPU buffer '{Name}' is not writable.");

            var description = new UnorderedAccessViewDescription
            {
                Format = IsStructured ? Format.Unknown : BufferFormat!.Value,
                ViewDimension = UnorderedAccessViewDimension.Buffer,
                Buffer = new BufferUnorderedAccessView
                {
                    FirstElement = 0,
                    NumElements = (uint)Count,
                    StructureByteStride = IsStructured ? (uint)Stride : 0,
                    CounterOffsetInBytes = 0,
                    Flags = BufferUnorderedAccessViewFlags.None,
                },
            };

            device.CreateUnorderedAccessView(Resource, null, description, destination);
        }
    }
}
