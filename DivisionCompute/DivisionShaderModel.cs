//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
namespace DivisionEngine
{
    /// <summary>
    /// Shader model used when compiling compute kernels to DXIL.
    /// </summary>
    /// <remarks>
    /// The default is <see cref="Model6_0"/>, which every Direct3D 12 device supports.
    /// Higher models unlock newer instructions (for example <c>WaveMatch</c> needs
    /// 6.5 and resource-descriptor-heap indexing needs 6.6) and should only be selected
    /// after checking <see cref="DivisionDeviceFeatures.HighestShaderModel"/>.
    /// Work graphs always compile as shader model 6.8.
    /// </remarks>
    public enum DivisionShaderModel
    {
        /// <summary>Shader model 6.0 (baseline for all Direct3D 12 hardware).</summary>
        Model6_0 = 60,
        /// <summary>Shader model 6.1.</summary>
        Model6_1 = 61,
        /// <summary>Shader model 6.2.</summary>
        Model6_2 = 62,
        /// <summary>Shader model 6.3.</summary>
        Model6_3 = 63,
        /// <summary>Shader model 6.4.</summary>
        Model6_4 = 64,
        /// <summary>Shader model 6.5 (adds <c>WaveMatch</c> and 16-bit intrinsics).</summary>
        Model6_5 = 65,
        /// <summary>Shader model 6.6.</summary>
        Model6_6 = 66,
        /// <summary>Shader model 6.7.</summary>
        Model6_7 = 67,
        /// <summary>Shader model 6.8 (required for work graphs).</summary>
        Model6_8 = 68,
        /// <summary>Shader model 6.9.</summary>
        Model6_9 = 69,
    }
}
