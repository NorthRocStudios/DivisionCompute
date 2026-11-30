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
    /// Exercises a read-only structured buffer, two read-write structured buffers,
    /// cross-file element structs, and the Length/Count translation path.
    /// </summary>
    [Shader]
    public struct StructuredBufferTestShader
    {
        [ShaderResource]
        public StructuredBuffer<SDFObjectDTO> input;

        [ShaderResource]
        public RWStructuredBuffer<SDFObjectDTO> output;

        [ShaderResource]
        public RWStructuredBuffer<float4> results;

        [Kernel(8, 1, 1)]
        public void Execute(uint3 id)
        {
            uint index = id.x;
            if (index >= (uint)input.Length)
                return;

            if (index >= (uint)output.Count)
                return;

            SDFObjectDTO item = input[index];
            item.position += new float3(1.0f, 2.0f, 3.0f);
            item.radius *= 2.0f;
            item.materialId += 10;
            item.material.roughness *= 0.5f;
            item.material.albedo = new float4(0.25f, 0.5f, 0.75f, 1.0f);

            output[index] = item;
            results[index] = new float4(item.position, item.material.roughness);
        }
    }
}
