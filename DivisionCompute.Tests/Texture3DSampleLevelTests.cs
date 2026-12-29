//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Reflection;
using DivisionCompute.Tests.Shaders;
using DivisionEngine;
using DivisionEngine.TestShaders;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;

namespace DivisionCompute.Tests;

/// <summary>
/// Covers the Texture3DExtensions.SampleLevel addition: the translator's wrap
/// sampler emission at s1, and hardware trilinear values against the old manual
/// trilinear formula (texel centres, fractional coordinates, edge wrap).
/// </summary>
internal static class Texture3DSampleLevelTests
{
    private const int N = 4;

    private static float4 Voxel(int x, int y, int z)
        => new float4(x + 1f, y + 1f, z + 1f, x + 4f * y + 16f * z + 1f);

    private static float Frac(float value) => value - MathF.Floor(value);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float4 Lerp(float4 a, float4 b, float t)
        => new float4(Lerp(a.x, b.x, t), Lerp(a.y, b.y, t), Lerp(a.z, b.z, t), Lerp(a.w, b.w, t));

    /// <summary>
    /// The old manual trilinear sampler for a continuous voxel coordinate q in [0, N):
    /// floor/lerp between x0 and (x0 + 1) &amp; (N - 1). Hardware SampleLevel must
    /// reproduce it when given u = (q + 0.5) / N through the Wrap sampler.
    /// </summary>
    private static float4 ManualTrilinear(float4[] volume, float3 q)
    {
        int x0 = (int)MathF.Floor(q.x);
        int y0 = (int)MathF.Floor(q.y);
        int z0 = (int)MathF.Floor(q.z);
        float fx = q.x - x0;
        float fy = q.y - y0;
        float fz = q.z - z0;
        int x1 = (x0 + 1) & (N - 1);
        int y1 = (y0 + 1) & (N - 1);
        int z1 = (z0 + 1) & (N - 1);

        float4 c000 = volume[x0 + y0 * N + z0 * N * N];
        float4 c100 = volume[x1 + y0 * N + z0 * N * N];
        float4 c010 = volume[x0 + y1 * N + z0 * N * N];
        float4 c110 = volume[x1 + y1 * N + z0 * N * N];
        float4 c001 = volume[x0 + y0 * N + z1 * N * N];
        float4 c101 = volume[x1 + y0 * N + z1 * N * N];
        float4 c011 = volume[x0 + y1 * N + z1 * N * N];
        float4 c111 = volume[x1 + y1 * N + z1 * N * N];

        float4 c00 = Lerp(c000, c100, fx);
        float4 c10 = Lerp(c010, c110, fx);
        float4 c01 = Lerp(c001, c101, fx);
        float4 c11 = Lerp(c011, c111, fx);
        return Lerp(Lerp(c00, c10, fy), Lerp(c01, c11, fy), fz);
    }

    private static float4 Sample(DivisionShader shader, RWStructuredBuffer<float4> output, float3 u)
    {
        shader.SetVector("sampleUvw", u);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
        return output.GetData()[0];
    }

    private static bool RootSignatureHasWrapSampler(DivisionShader shader)
    {
        FieldInfo layoutField = typeof(DivisionShader).GetField("_bindingLayout",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        object layout = layoutField.GetValue(shader)!;
        PropertyInfo usesProperty = layout.GetType().GetProperty("UsesWrapSampler",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (bool)usesProperty.GetValue(layout)!;
    }

    [Test("Texture")]
    public static void Texture_SampleLevel3D_TranslatesWithWrapSampler(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        HLSLTranslationResult translation = context.Compiler.TranslateShader(typeof(Texture3DSampleLevelShader));
        Check.True(translation.IsSuccess, translation.ErrorMessage);
        Check.Contains(translation.HLSLCode!, "SamplerState DivisionWrapSampler : register(s1);");
        Check.Contains(translation.HLSLCode!, "volume.SampleLevel(DivisionWrapSampler, sampleUvw, sampleLod)");
        Check.DoesNotContain(translation.HLSLCode!, "DivisionDefaultSampler");
    }

    [Test("Texture")]
    public static void Texture_SampleLevel3D_CentresTrilinearAndWrap(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        float4[] volume = new float4[N * N * N];
        for (int z = 0; z < N; z++)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                    volume[x + y * N + z * N * N] = Voxel(x, y, z);

        using Texture3D<float4> source = context.CreateTexture3D<float4>(N, N, N);
        source.SetData(volume);
        using RWStructuredBuffer<float4> output = context.CreateRWStructuredBuffer<float4>(1);
        using DivisionShader shader = context.CompileShader(typeof(Texture3DSampleLevelShader));

        shader.SetTexture3D("volume", source);
        shader.SetRWStructuredBuffer("output", output);
        shader.SetFloat("sampleLod", 0f);

        // (a) texel centres (i + 0.5) / N must return voxel i exactly.
        for (int z = 0; z < N; z++)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float3 u = new float3((x + 0.5f) / N, (y + 0.5f) / N, (z + 0.5f) / N);
                    Check.VectorEqual(Voxel(x, y, z), Sample(shader, output, u));
                }

        // (b) a mid-cell coordinate q = (1.25, 2.5, 0.75) -> u = (q + 0.5) / N.
        float3 q = new float3(1.25f, 2.5f, 0.75f);
        float3 uq = new float3((q.x + 0.5f) / N, (q.y + 0.5f) / N, (q.z + 0.5f) / N);
        Check.VectorEqual(ManualTrilinear(volume, q), Sample(shader, output, uq), 2e-3f);

        // (c) wrap across the edge: q = 3.75 -> u = 1.0625. Hardware Wrap must blend
        //     voxel 3 with voxel 0; Clamp would return only voxel (3, 3, 3).
        float3 qEdge = new float3(3.75f, 3.75f, 3.75f);
        float3 uEdge = new float3((qEdge.x + 0.5f) / N, (qEdge.y + 0.5f) / N, (qEdge.z + 0.5f) / N);
        float4 expectedWrap = ManualTrilinear(volume, qEdge);
        float4 actualWrap = Sample(shader, output, uEdge);
        Check.VectorEqual(expectedWrap, actualWrap, 2e-3f);
        Check.True(MathF.Abs(actualWrap.w - Voxel(3, 3, 3).w) > 1f,
            $"edge sample must wrap (got w={actualWrap.w}, clamp-only would be {Voxel(3, 3, 3).w}).");

        // (c2) a non-dyadic edge weight: q = 3.92 -> u = 1.105. The hardware filter
        //      weight is quantised (8-bit observed: 0.92 -> 0.921875 on the RTX 3060),
        //      so allow that error here; Clamp would still be nowhere near the wrap value.
        float3 qNear = new float3(3.92f, 3.92f, 3.92f);
        float3 uNear = new float3((qNear.x + 0.5f) / N, (qNear.y + 0.5f) / N, (qNear.z + 0.5f) / N);
        float4 actualNear = Sample(shader, output, uNear);
        Check.VectorEqual(ManualTrilinear(volume, qNear), actualNear, 0.25f);
        Check.True(MathF.Abs(actualNear.w - Voxel(3, 3, 3).w) > 1f,
            $"near-edge sample must wrap (got w={actualNear.w}).");
    }

    [Test("Texture")]
    public static void Texture_SampleLevel3D_IndexerOnlyShadersHaveNoWrapSampler(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        // 3D-indexer-only (CloudWeatherShader shape): a read-only Texture3D used only
        // through the indexer must not gain the Wrap sampler declaration, otherwise
        // its HLSL changes and the shader cache entry misses.
        HLSLTranslationResult indexerOnly = context.Compiler.TranslateShader(typeof(Texture3DTestShader));
        Check.True(indexerOnly.IsSuccess, indexerOnly.ErrorMessage);
        Check.DoesNotContain(indexerOnly.HLSLCode!, "DivisionWrapSampler");
        Check.DoesNotContain(indexerOnly.HLSLCode!, "DivisionDefaultSampler");

        // SDFShader3D shape: an unused Texture3D field plus 2D SampleLevel calls.
        // Only the s0 default sampler may be emitted; the shader must still compile.
        HLSLTranslationResult mixed = context.Compiler.TranslateShader(typeof(Texture2DSampleWithTexture3DFieldShader));
        Check.True(mixed.IsSuccess, mixed.ErrorMessage);
        Check.Contains(mixed.HLSLCode!, "DivisionDefaultSampler");
        Check.DoesNotContain(mixed.HLSLCode!, "DivisionWrapSampler");

        using DivisionShader compiled = context.CompileShader(typeof(Texture2DSampleWithTexture3DFieldShader));
        Check.True(compiled is not null);
    }

    [Test("Texture")]
    public static void Texture_SampleLevel3D_RootSignatureWrapSamplerGating(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        // A shader that calls Texture3DExtensions.SampleLevel declares DivisionWrapSampler,
        // so its root signature gets the second (s1 Wrap) static sampler.
        using DivisionShader sample3D = context.CompileShader(typeof(Texture3DSampleLevelShader));
        Check.True(RootSignatureHasWrapSampler(sample3D));

        // Shaders whose HLSL has no DivisionWrapSampler keep the original single-sampler
        // root signature (byte-identical → the driver PSO cache still hits).
        using DivisionShader indexerOnly = context.CompileShader(typeof(Texture3DTestShader));
        Check.False(RootSignatureHasWrapSampler(indexerOnly));

        using DivisionShader sdfShaped = context.CompileShader(typeof(Texture2DSampleWithTexture3DFieldShader));
        Check.False(RootSignatureHasWrapSampler(sdfShaped));
    }
}
