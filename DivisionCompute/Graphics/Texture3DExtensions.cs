//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.MathLib;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Extension functions for Texture3D objects in HLSL only.
    /// </summary>
    public static class Texture3DExtensions
    {
        /// <summary>
        /// Trilinear sample at normalized xyz coordinates and an explicit mip.
        /// </summary>
        /// <remarks>
        /// <c>tex.SampleLevel(s, uvw, mip)</c>
        /// </remarks>
        public static T SampleLevel<T>(this Texture3D<T> texture, float3 uvw, float mipLevel)
            where T : unmanaged
            => throw new NotSupportedException();
    }
}
