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
    /// Reads a <c>Texture2D</c> and writes an <c>RWTexture2D</c> to exercise the
    /// unified CPU/GPU texture types.
    /// </summary>
    [Shader]
    public struct Texture2DTestShader
    {
        [ShaderResource]
        public Texture2D<float4> input;

        [ShaderResource]
        public RWTexture2D<float4> output;

        [Kernel(4, 4, 1)]
        public void Execute(uint3 id)
        {
            if (id.x >= 4u || id.y >= 4u)
                return;

            uint2 coord = new uint2(id.x, id.y);
            uint2 sourceCoord = new uint2(id.y, id.x);
            output[coord] = input[sourceCoord] + new float4(1.0f, 2.0f, 3.0f, 4.0f);
        }
    }
}
