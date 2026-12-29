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

namespace DivisionCompute.Tests.Shaders;

/// <summary>
/// Samples a read-only <c>Texture3D&lt;float4&gt;</c> through the new
/// <c>Texture3DExtensions.SampleLevel</c> extension. The shader is deliberately
/// 3D-only (there is no read-only Texture2D field) so it also proves the
/// translator emits the wrap sampler declaration without the old Texture2D gate.
/// </summary>
[Shader]
public struct Texture3DSampleLevelShader
{
    [ShaderResource] public Texture3D<float4> volume;

    [ShaderResource] public RWStructuredBuffer<float4> output;

    public float3 sampleUvw;
    public float sampleLod;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        if (id.x != 0u || id.y != 0u || id.z != 0u)
            return;

        output[0] = volume.SampleLevel(sampleUvw, sampleLod);
    }
}

/// <summary>
/// SDFShader3D-shaped: declares a read-only Texture3D field it never samples and
/// only uses the 2D SampleLevel path. The Wrap sampler (s1) must NOT be emitted
/// for this shader: its HLSL has to stay identical to before the 3D sampler gate.
/// </summary>
[Shader]
public struct Texture2DSampleWithTexture3DFieldShader
{
    [ShaderResource] public Texture3D<float4> unusedVolume;

    [ShaderResource] public Texture2D<float4> input;

    [ShaderResource] public RWStructuredBuffer<float4> output;

    public float2 sampleUv;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        if (id.x != 0u || id.y != 0u || id.z != 0u)
            return;

        output[0] = input.SampleLevel(sampleUv, 0f);
    }
}
