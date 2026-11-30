//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.MathLib;

namespace DivisionEngine.TestShaders
{
    /// <summary>
    /// Nested material payload used to verify recursive struct emission and layout.
    /// </summary>
    public struct SDFMaterialDTO
    {
        /// <summary>Base material color.</summary>
        public float4 albedo;

        /// <summary>Surface roughness in the range 0..1.</summary>
        public float roughness;
    }

    /// <summary>
    /// A deliberately separate source-file DTO used to verify that structured
    /// buffers can reference element structs declared outside the shader file.
    /// </summary>
    public struct SDFObjectDTO
    {
        /// <summary>World-space center of the object.</summary>
        public float3 position;

        /// <summary>Bounding radius.</summary>
        public float radius;

        /// <summary>Material index used by the engine's SDF scene.</summary>
        public int materialId;

        /// <summary>Nested material data.</summary>
        public SDFMaterialDTO material;
    }
}
