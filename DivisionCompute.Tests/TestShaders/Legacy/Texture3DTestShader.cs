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
    /// Reads a <c>Texture3D</c> and writes an <c>RWTexture3D</c> to exercise 3D
    /// upload, SRV/UAV binding, and readback.
    /// </summary>
    [Shader]
    public struct Texture3DTestShader
    {
        [ShaderResource]
        public Texture3D<float4> input;

        [ShaderResource]
        public RWTexture3D<float4> output;

        [Kernel(4, 4, 4)]
        public void Execute(uint3 id)
        {
            if (id.x >= 4u || id.y >= 4u || id.z >= 4u)
                return;

            uint3 coord = new uint3(id.x, id.y, id.z);
            uint3 sourceCoord = new uint3(id.z, id.y, id.x);
            output[coord] = input[sourceCoord] + new float4(1.0f, 2.0f, 3.0f, 4.0f);
        }
    }
}
