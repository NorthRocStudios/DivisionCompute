//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;

namespace DivisionEngine.TestShaders
{
    /// <summary>
    /// Exercises the parameter constant buffer: three plain fields become uniforms
    /// packed into <c>cbuffer DivisionParams</c> at <c>b0</c>, and the kernel writes
    /// the results so the CPU can verify the packed layout.
    /// </summary>
    [Shader]
    public struct UniformTestShader
    {
        public float scale;

        public float3 tint;

        public int mode;

        [ShaderResource]
        public RWStructuredBuffer<float4> output;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
            output[0] = new float4(tint.x * scale, tint.y * scale, tint.z * scale, (float)mode);
        }
    }
}
