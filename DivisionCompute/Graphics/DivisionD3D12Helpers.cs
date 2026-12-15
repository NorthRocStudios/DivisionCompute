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
    /// Small shared helpers for creating Direct3D 12 buffers, textures and descriptors.
    /// </summary>
    internal static class DivisionD3D12Helpers
    {
        private const uint DefaultShader4ComponentMapping = 0x1688;

        private static readonly ShaderResourceViewDescription NullSrvDescription = new()
        {
            Format = Format.R32_UInt,
            ViewDimension = ShaderResourceViewDimension.Buffer,
            Shader4ComponentMapping = DefaultShader4ComponentMapping,
            Buffer = new BufferShaderResourceView
            {
                FirstElement = 0,
                NumElements = 1,
                StructureByteStride = 0,
                Flags = BufferShaderResourceViewFlags.None,
            },
        };

        private static readonly UnorderedAccessViewDescription NullUavDescription = new()
        {
            Format = Format.R32_UInt,
            ViewDimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new BufferUnorderedAccessView
            {
                FirstElement = 0,
                NumElements = 1,
                StructureByteStride = 0,
                CounterOffsetInBytes = 0,
                Flags = BufferUnorderedAccessViewFlags.None,
            },
        };

        internal static ResourceDescription BufferDescription(ulong sizeInBytes, ResourceFlags flags)
            => new()
            {
                Dimension = ResourceDimension.Buffer,
                Alignment = 0,
                Width = sizeInBytes,
                Height = 1,
                DepthOrArraySize = 1,
                MipLevels = 1,
                Format = Format.Unknown,
                SampleDescription = new SampleDescription(1, 0),
                Layout = TextureLayout.RowMajor,
                Flags = flags,
            };

        internal static ResourceDescription Texture2DDescription(int width, int height, Format format, ResourceFlags flags)
            => new()
            {
                Dimension = ResourceDimension.Texture2D,
                Alignment = 0,
                Width = (ulong)width,
                Height = (uint)height,
                DepthOrArraySize = 1,
                MipLevels = 1,
                Format = format,
                SampleDescription = new SampleDescription(1, 0),
                Layout = TextureLayout.Unknown,
                Flags = flags,
            };

        internal static ResourceDescription Texture3DDescription(int width, int height, int depth, Format format, ResourceFlags flags)
            => new()
            {
                Dimension = ResourceDimension.Texture3D,
                Alignment = 0,
                Width = (ulong)width,
                Height = (uint)height,
                DepthOrArraySize = (ushort)depth,
                MipLevels = 1,
                Format = format,
                SampleDescription = new SampleDescription(1, 0),
                Layout = TextureLayout.Unknown,
                Flags = flags,
            };

        internal static void WriteNullSrv(ID3D12Device device, CpuDescriptorHandle destination)
            => device.CreateShaderResourceView(null, NullSrvDescription, destination);

        internal static void WriteNullUav(ID3D12Device device, CpuDescriptorHandle destination)
            => device.CreateUnorderedAccessView(null, null, NullUavDescription, destination);

        internal static ulong AlignUp(ulong value, ulong alignment)
            => (value + alignment - 1) / alignment * alignment;

        internal static uint RowPitch(int width, int elementSize)
            => (uint)AlignUp((ulong)width * (ulong)elementSize, 256);
    }
}
