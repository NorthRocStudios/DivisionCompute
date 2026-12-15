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
    /// Common base for GPU 2D/3D textures: dimensions, format and SRV/UAV descriptor shapes.
    /// </summary>
    public abstract class DivisionTextureBase : DivisionGpuResource
    {
        private const uint DefaultShader4ComponentMapping = 0x1688;

        internal DivisionTextureBase(
            DivisionComputeContext context,
            ID3D12Resource resource,
            ResourceStates initialState,
            int width,
            int height,
            int depth,
            Format format,
            int elementSize,
            bool writable)
            : base(context, resource, initialState, (long)width * height * depth * elementSize)
        {
            Width = width;
            Height = height;
            Depth = depth;
            Format = format;
            ElementSize = elementSize;
            Writable = writable;
        }

        /// <summary>Width in texels.</summary>
        public int Width { get; }

        /// <summary>Height in texels.</summary>
        public int Height { get; }

        /// <summary>Depth for 3D textures; 1 for 2D textures.</summary>
        public int Depth { get; }

        /// <summary>The DXGI format of the texture.</summary>
        public Format Format { get; }

        /// <summary>Size of one texel in bytes.</summary>
        public int ElementSize { get; }

        internal bool Writable { get; }

        internal override bool SupportsSrv => true;
        internal override bool SupportsUav => Writable;

        internal override void WriteSrvDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
        {
            if (Depth > 1)
            {
                var description3D = new ShaderResourceViewDescription
                {
                    Format = Format,
                    ViewDimension = ShaderResourceViewDimension.Texture3D,
                    Shader4ComponentMapping = DefaultShader4ComponentMapping,
                    Texture3D = new Texture3DShaderResourceView
                    {
                        MostDetailedMip = 0,
                        MipLevels = 1,
                        ResourceMinLODClamp = 0,
                    },
                };

                device.CreateShaderResourceView(Resource, description3D, destination);
            }
            else
            {
                var description2D = new ShaderResourceViewDescription
                {
                    Format = Format,
                    ViewDimension = ShaderResourceViewDimension.Texture2D,
                    Shader4ComponentMapping = DefaultShader4ComponentMapping,
                    Texture2D = new Texture2DShaderResourceView
                    {
                        MostDetailedMip = 0,
                        MipLevels = 1,
                        PlaneSlice = 0,
                        ResourceMinLODClamp = 0,
                    },
                };

                device.CreateShaderResourceView(Resource, description2D, destination);
            }
        }

        internal override void WriteUavDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
        {
            if (!SupportsUav)
                throw new System.NotSupportedException($"GPU texture '{Name}' is not writable.");

            if (Depth > 1)
            {
                var description3D = new UnorderedAccessViewDescription
                {
                    Format = Format,
                    ViewDimension = UnorderedAccessViewDimension.Texture3D,
                    Texture3D = new Texture3DUnorderedAccessView
                    {
                        MipSlice = 0,
                        FirstWSlice = 0,
                        WSize = (uint)Depth,
                    },
                };

                device.CreateUnorderedAccessView(Resource, null, description3D, destination);
            }
            else
            {
                var description2D = new UnorderedAccessViewDescription
                {
                    Format = Format,
                    ViewDimension = UnorderedAccessViewDimension.Texture2D,
                    Texture2D = new Texture2DUnorderedAccessView
                    {
                        MipSlice = 0,
                        PlaneSlice = 0,
                    },
                };

                device.CreateUnorderedAccessView(Resource, null, description2D, destination);
            }
        }
    }
}
