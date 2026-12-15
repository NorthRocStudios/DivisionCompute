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
using DivisionEngine.TestShaders;

namespace DivisionCompute.Tests;

internal static class LegacyTests
{
    [Test("Compiler")]
    public static void Legacy_ShadersTranslateAndCompile(TestEnv env)
    {
        Type[] types =
        [
            typeof(BasicMathShader),
            typeof(AdvancedMathShader),
            typeof(ComplexControlFlowShader),
            typeof(DiagnosticTest1),
            typeof(MultiKernelTestShader),
            typeof(StaleBindingShaderA),
            typeof(StaleBindingShaderB),
            typeof(StructuredBufferTestShader),
            typeof(Texture2DTestShader),
            typeof(Texture3DTestShader),
            typeof(UniformTestShader),
            typeof(UniformLayoutTestShader),
        ];

        var compiler = new DivisionShaderCompiler();
        foreach (Type type in types)
        {
            HLSLTranslationResult translation = compiler.TranslateShader(type);
            Check.True(translation.IsSuccess, $"{type.Name}: {translation.ErrorMessage}");
            Check.True(translation.KernelNames.Count > 0, $"{type.Name} has no kernels.");

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(
                translation, ShaderFlags.SkipOptimization);
            Check.True(compilation.IsSuccess, $"{type.Name}: {compilation.DebugMessage}");
        }
    }

    [Test("Compiler")]
    public static void Legacy_InvalidStructuredBufferRejected(TestEnv env)
    {
        HLSLTranslationResult translation =
            new DivisionShaderCompiler().TranslateShader(typeof(InvalidStructuredBufferShader));
        Check.False(translation.IsSuccess, "StructuredBuffer<bool> must be rejected.");
        Check.True(!string.IsNullOrWhiteSpace(translation.ErrorMessage));
    }

    [Test("Compiler")]
    public static void Legacy_MathShadersDispatch(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        foreach (Type type in new[] { typeof(BasicMathShader), typeof(AdvancedMathShader), typeof(ComplexControlFlowShader) })
        {
            using DivisionShader shader = context.CompileShader(type);
            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
        }
    }

    [Test("Buffer")]
    public static void Legacy_StructuredBufferNestedStructs(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int count = 8;
        var input = new SDFObjectDTO[count];
        for (int i = 0; i < count; i++)
        {
            input[i] = new SDFObjectDTO
            {
                position = new float3(i, i + 1, i + 2),
                radius = i + 1f,
                materialId = i,
                material = new SDFMaterialDTO
                {
                    albedo = new float4(i * 0.1f, 0.2f, 0.3f, 1f),
                    roughness = 0.5f + i * 0.05f,
                },
            };
        }

        using StructuredBuffer<SDFObjectDTO> source = context.CreateStructuredBuffer<SDFObjectDTO>(input);
        using RWStructuredBuffer<SDFObjectDTO> output = context.CreateRWStructuredBuffer<SDFObjectDTO>(count);
        using RWStructuredBuffer<float4> results = context.CreateRWStructuredBuffer<float4>(count);
        using DivisionShader shader = context.CompileShader(typeof(StructuredBufferTestShader));

        shader.SetStructuredBuffer("input", source);
        shader.SetRWStructuredBuffer("output", output);
        shader.SetRWStructuredBuffer("results", results);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        SDFObjectDTO[] actual = output.GetData();
        float4[] actualResults = results.GetData();

        for (int i = 0; i < count; i++)
        {
            Check.VectorEqual(input[i].position + new float3(1f, 2f, 3f), actual[i].position);
            Check.NearlyEqual(input[i].radius * 2f, actual[i].radius);
            Check.Equal(input[i].materialId + 10, actual[i].materialId);
            Check.NearlyEqual(input[i].material.roughness * 0.5f, actual[i].material.roughness);
            Check.VectorEqual(new float4(0.25f, 0.5f, 0.75f, 1f), actual[i].material.albedo);
            Check.VectorEqual(
                new float4(actual[i].position.x, actual[i].position.y, actual[i].position.z, actual[i].material.roughness),
                actualResults[i]);
        }
    }

    [Test("Uniform")]
    public static void Legacy_UniformLayoutPackingAndEnum(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float4> output = context.CreateRWStructuredBuffer<float4>(2);
        using DivisionShader shader = context.CompileShader(typeof(UniformLayoutTestShader));

        shader.SetFloat("a", 1f);
        shader.SetFloat("gap", 2f);
        shader.SetVector("b", new float3(3f, 4f, 5f));
        shader.SetVector("c", new float2(6f, 7f));
        shader.SetUInt("d", 8u);
        shader.SetBool("flag", true);
        shader.SetInt("mode", 9);
        shader.Set("kind", UniformMode.Two);

        byte[] packed = shader.GetUniformData();
        Check.Equal(64, packed.Length);
        Check.NearlyEqual(1f, BitConverter.ToSingle(packed, 0));
        Check.NearlyEqual(2f, BitConverter.ToSingle(packed, 4));
        Check.NearlyEqual(3f, BitConverter.ToSingle(packed, 16));
        Check.NearlyEqual(4f, BitConverter.ToSingle(packed, 20));
        Check.NearlyEqual(5f, BitConverter.ToSingle(packed, 24));
        Check.NearlyEqual(6f, BitConverter.ToSingle(packed, 32));
        Check.NearlyEqual(7f, BitConverter.ToSingle(packed, 36));
        Check.Equal(8u, BitConverter.ToUInt32(packed, 40));
        Check.Equal(1u, BitConverter.ToUInt32(packed, 44));
        Check.Equal(9, BitConverter.ToInt32(packed, 48));
        Check.Equal(2, BitConverter.ToInt32(packed, 52));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float4[] result = output.GetData();
        Check.VectorEqual(new float4(4f, 9f, 13f, 19f), result[0]);
        Check.VectorEqual(new float4(1f, 2f, 0f, 0f), result[1]);
    }

    [Test("Uniform")]
    public static void Legacy_UniformTestShader(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float4> output = context.CreateRWStructuredBuffer<float4>(1);
        using DivisionShader shader = context.CompileShader(typeof(UniformTestShader));

        shader.SetFloat("scale", 2f);
        shader.SetVector("tint", new float3(1f, 2f, 3f));
        shader.SetInt("mode", 7);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        Check.VectorEqual(new float4(2f, 4f, 6f, 7f), output.GetData()[0]);
    }

    [Test("Binding")]
    public static void Legacy_StaleBindingIsolation(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using StructuredBuffer<int> input = context.CreateStructuredBuffer<int>(new[] { 42 });
        using RWStructuredBuffer<int> resultA = context.CreateRWStructuredBuffer<int>(1);
        using RWStructuredBuffer<int> resultB = context.CreateRWStructuredBuffer<int>(1);
        using DivisionShader shaderA = context.CompileShader(typeof(StaleBindingShaderA));
        using DivisionShader shaderB = context.CompileShader(typeof(StaleBindingShaderB));

        shaderA.SetStructuredBuffer("source", input);
        shaderA.SetRWStructuredBuffer("result", resultA);
        shaderA.Dispatch(shaderA.FindKernel("Execute"), 1, 1, 1);
        Check.Equal(42, resultA.GetData()[0]);

        // ShaderB leaves t0 unbound: it must read zero rather than inheriting shaderA's source.
        shaderB.SetRWStructuredBuffer("result", resultB);
        shaderB.Dispatch(shaderB.FindKernel("Execute"), 1, 1, 1);
        Check.Equal(0, resultB.GetData()[0]);
    }

    [Test("Texture")]
    public static void Legacy_Texture2DTestShader(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        var input = new float4[4 * 4];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
                input[y * 4 + x] = new float4(x, y, 0f, 1f);
        }

        using Texture2D<float4> source = context.CreateTexture2D<float4>(4, 4);
        source.SetData(input);
        using RWTexture2D<float4> output = context.CreateRWTexture2D<float4>(4, 4);
        using DivisionShader shader = context.CompileShader(typeof(Texture2DTestShader));

        shader.SetTexture2D("input", source);
        shader.SetRWTexture2D("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float4[] actual = output.GetData();
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                var expected = new float4(y + 1f, x + 2f, 3f, 5f);
                Check.VectorEqual(expected, actual[y * 4 + x]);
            }
        }
    }

    [Test("Texture")]
    public static void Legacy_Texture3DTestShader(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        var input = new float4[4 * 4 * 4];
        for (int z = 0; z < 4; z++)
        {
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                    input[x + y * 4 + z * 16] = new float4(x, y, z, 1f);
            }
        }

        using Texture3D<float4> source = context.CreateTexture3D<float4>(4, 4, 4);
        source.SetData(input);
        using RWTexture3D<float4> output = context.CreateRWTexture3D<float4>(4, 4, 4);
        using DivisionShader shader = context.CompileShader(typeof(Texture3DTestShader));

        shader.SetTexture3D("input", source);
        shader.SetRWTexture3D("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float4[] actual = output.GetData();
        for (int z = 0; z < 4; z++)
        {
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var expected = new float4(z + 1f, y + 2f, x + 3f, 5f);
                    Check.VectorEqual(expected, actual[x + y * 4 + z * 16]);
                }
            }
        }
    }
}
