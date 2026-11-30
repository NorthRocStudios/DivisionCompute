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
    /// An int-backed enum used as a shader uniform, to prove enum uniforms are
    /// packed as their underlying type.
    /// </summary>
    public enum UniformMode
    {
        Zero = 0,
        Two = 2,
    }

    /// <summary>
    /// Exercises the Direct3D constant-buffer packing rules: values that would
    /// straddle a 16-byte register boundary are pushed to the next one, a bool is
    /// 32-bit in HLSL, and an enum is its underlying type. The kernel writes every
    /// value so the CPU can verify the exact offsets the descriptor baked in.
    /// </summary>
    /// <remarks>
    /// Expected packed layout (16-byte registers, no member may straddle one):
    /// <c>a</c> 0, <c>gap</c> 4, <c>b</c> 16 (4+12 would straddle), <c>c</c> 32
    /// (28+8 would straddle), <c>d</c> 40, <c>flag</c> 44, <c>mode</c> 48,
    /// <c>kind</c> 52, buffer size 64 bytes.
    /// </remarks>
    [Shader]
    public struct UniformLayoutTestShader
    {
        public float a;

        public float gap;

        public float3 b;

        public float2 c;

        public uint d;

        public bool flag;

        public int mode;

        public UniformMode kind;

        [ShaderResource]
        public RWStructuredBuffer<float4> output;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
            output[0] = new float4(a + b.x, b.y + b.z, c.x + c.y, (float)(d + (uint)mode) + gap);
            output[1] = new float4(flag ? 1.0f : 0.0f, (float)kind, 0.0f, 0.0f);
        }
    }
}
