//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine
{
    /// <summary>
    /// Capabilities and identity of the Direct3D 12 device behind a
    /// <see cref="DivisionComputeContext"/>.
    /// </summary>
    public sealed class DivisionDeviceFeatures
    {
        internal DivisionDeviceFeatures(ID3D12Device device, IDXGIAdapter1? adapter, bool isWarp, FeatureLevel featureLevel)
        {
            FeatureLevel = featureLevel;
            var shaderModelData = new FeatureDataShaderModel
            {
                HighestShaderModel = ShaderModel.HighestShaderModel,
            };
            device.CheckFeatureSupport(Vortice.Direct3D12.Feature.ShaderModel, ref shaderModelData);
            HighestShaderModel = shaderModelData.HighestShaderModel;
            SupportsWaveOps = device.Options1.WaveOps;
            WaveLaneCountMin = device.Options1.WaveLaneCountMin;
            WaveLaneCountMax = device.Options1.WaveLaneCountMax;
            WorkGraphsTier = device.Options21.WorkGraphsTier;
            SupportsWorkGraphs = WorkGraphsTier != default && HighestShaderModel >= ShaderModel.Model6_8;
            SupportsEnhancedBarriers = device.Options12.EnhancedBarriersSupported;
            SupportsTypedUavLoadAdditionalFormats = device.Options.TypedUAVLoadAdditionalFormats;
            ResourceBindingTier = device.Options.ResourceBindingTier;
            IsWarp = isWarp;

            if (adapter is not null)
            {
                AdapterDescription1 description = adapter.Description1;
                AdapterName = description.Description;
                DedicatedVideoMemory = description.DedicatedVideoMemory;
            }
            else
            {
                AdapterName = isWarp ? "Microsoft Basic Render Driver (WARP)" : "Unknown adapter";
                DedicatedVideoMemory = 0;
            }
        }

        /// <summary>Highest feature level supported by the device.</summary>
        public FeatureLevel FeatureLevel { get; }

        /// <summary>Highest shader model supported by the device.</summary>
        public ShaderModel HighestShaderModel { get; }

        /// <summary>True when the device supports wave intrinsics.</summary>
        public bool SupportsWaveOps { get; }

        /// <summary>Minimum wave lane count reported by the device.</summary>
        public uint WaveLaneCountMin { get; }

        /// <summary>Maximum wave lane count reported by the device.</summary>
        public uint WaveLaneCountMax { get; }

        /// <summary>True when shader model 6.8 and Work Graphs Tier 1.0 are both available.</summary>
        public bool SupportsWorkGraphs { get; }

        /// <summary>The reported work graph tier.</summary>
        public WorkGraphsTier WorkGraphsTier { get; }

        /// <summary>True when enhanced barriers are supported (not used by this backend).</summary>
        public bool SupportsEnhancedBarriers { get; }

        /// <summary>True when typed UAV loads support additional formats.</summary>
        public bool SupportsTypedUavLoadAdditionalFormats { get; }

        /// <summary>The resource binding tier.</summary>
        public ResourceBindingTier ResourceBindingTier { get; }

        /// <summary>The adapter name, or a WARP description.</summary>
        public string AdapterName { get; }

        /// <summary>Dedicated video memory reported by DXGI, in bytes (0 on WARP).</summary>
        public ulong DedicatedVideoMemory { get; }

        /// <summary>True when the device is the WARP software adapter.</summary>
        public bool IsWarp { get; }

        /// <inheritdoc/>
        public override string ToString()
            => $"{AdapterName}: FL {FeatureLevel}, SM {HighestShaderModel}, wave={SupportsWaveOps}, work graphs={SupportsWorkGraphs} ({WorkGraphsTier})";
    }
}
