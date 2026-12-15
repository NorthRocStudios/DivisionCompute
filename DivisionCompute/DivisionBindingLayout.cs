//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Collections.Generic;
using System.Linq;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// The root signature and register mapping derived from a shader's resource layout.
    /// </summary>
    /// <remarks>
    /// Root parameter 0 is always a root CBV for the parameter buffer at <c>b0</c>.
    /// SRV and UAV expressions become descriptor tables whose registers start at
    /// <c>t0</c>/<c>u0</c> and cover every slot up to the highest one used.
    /// </remarks>
    internal sealed class DivisionBindingLayout : IDisposable
    {
        private DivisionBindingLayout(
            (string Name, uint Slot, string Kind)[] resources,
            uint srvCount,
            uint uavCount,
            uint srvParamIndex,
            uint uavParamIndex,
            ID3D12RootSignature rootSignature)
        {
            Resources = resources;
            SrvCount = srvCount;
            UavCount = uavCount;
            SrvParamIndex = srvParamIndex;
            UavParamIndex = uavParamIndex;
            RootSignature = rootSignature;
        }

        internal (string Name, uint Slot, string Kind)[] Resources { get; }
        internal uint SrvCount { get; }
        internal uint UavCount { get; }
        internal uint SrvParamIndex { get; }
        internal uint UavParamIndex { get; }
        internal ID3D12RootSignature RootSignature { get; }
        internal bool HasSrv => SrvCount > 0;
        internal bool HasUav => UavCount > 0;

        internal static DivisionBindingLayout Create(
            DivisionComputeContext context,
            IReadOnlyList<(string name, uint slot, string kind)> layout)
        {
            uint srvCount = 0;
            uint uavCount = 0;

            foreach ((string _, uint slot, string kind) in layout)
            {
                switch (kind)
                {
                    case "SRV":
                        srvCount = Math.Max(srvCount, slot + 1);
                        break;
                    case "UAV":
                        uavCount = Math.Max(uavCount, slot + 1);
                        break;
                    case "CB":
                        throw new NotSupportedException(
                            "Explicit constant buffers are not supported by the Direct3D 12 backend. " +
                            "Plain shader fields are packed into the automatic parameter buffer at b0.");
                    default:
                        throw new InvalidOperationException($"Unknown resource kind '{kind}'.");
                }
            }

            if ((ulong)srvCount + uavCount + 32 > (ulong)context.Options.DescriptorsPerCommandList)
            {
                throw new NotSupportedException(
                    $"The shader needs {srvCount} SRV and {uavCount} UAV descriptors, which does not fit " +
                    $"in the {context.Options.DescriptorsPerCommandList} descriptors reserved per command list.");
            }

            var parameters = new List<RootParameter>
            {
                new RootParameter(RootParameterType.ConstantBufferView, new RootDescriptor(0, 0), ShaderVisibility.All),
            };

            uint nextParameter = 1;
            uint srvParamIndex = uint.MaxValue;
            uint uavParamIndex = uint.MaxValue;

            if (srvCount > 0)
            {
                parameters.Add(new RootParameter(
                    new RootDescriptorTable(
                    [
                        new DescriptorRange(DescriptorRangeType.ShaderResourceView, srvCount, 0, 0, 0),
                    ]),
                    ShaderVisibility.All));
                srvParamIndex = nextParameter++;
            }

            if (uavCount > 0)
            {
                parameters.Add(new RootParameter(
                    new RootDescriptorTable(
                    [
                        new DescriptorRange(DescriptorRangeType.UnorderedAccessView, uavCount, 0, 0, 0),
                    ]),
                    ShaderVisibility.All));
                uavParamIndex = nextParameter++;
            }

            var sampler = new StaticSamplerDescription
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                MipLODBias = 0,
                MaxAnisotropy = 1,
                ComparisonFunction = ComparisonFunction.Never,
                BorderColor = StaticBorderColor.TransparentBlack,
                MinLOD = 0,
                MaxLOD = float.MaxValue,
                ShaderRegister = 0,
                RegisterSpace = 0,
                ShaderVisibility = ShaderVisibility.All,
            };

            var description = new RootSignatureDescription(
                RootSignatureFlags.None,
                parameters.ToArray(),
                [sampler]);

            ID3D12RootSignature rootSignature = context.Device.CreateRootSignature(
                description,
                RootSignatureVersion.Version10);

            return new DivisionBindingLayout(
                layout.ToArray(),
                srvCount,
                uavCount,
                srvParamIndex,
                uavParamIndex,
                rootSignature);
        }

        /// <inheritdoc/>
        public void Dispose() => RootSignature.Dispose();
    }
}
