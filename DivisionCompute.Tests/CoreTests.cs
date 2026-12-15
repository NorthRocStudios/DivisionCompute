//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Diagnostics;
using System.Text;
using DivisionCompute.Tests.Shaders;
using DivisionEngine;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DXGI;

namespace DivisionCompute.Tests;

internal static class CoreTests
{
    [Test("Device")]
    public static void Device_CreatesAndReportsFeatures(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        Check.True(context.Device is not null);
        Check.True(context.Features.FeatureLevel >= FeatureLevel.Level_11_0);
        Check.True(context.Features.HighestShaderModel >= ShaderModel.Model6_0);
        Check.False(string.IsNullOrWhiteSpace(context.Features.AdapterName));
        Check.Equal(env.UseWarp, context.Features.IsWarp);
        Check.False(context.IsDeviceLost);
        Check.False(context.CheckDeviceLost());
    }

    [Test("Device")]
    public static void Device_OptionsAreValidated(TestEnv env)
    {
        Check.Throws<ArgumentOutOfRangeException>(() =>
            new DivisionComputeContext(new DivisionComputeContextOptions { CommandListPoolSize = 0 }));
        Check.Throws<ArgumentOutOfRangeException>(() =>
            new DivisionComputeContext(new DivisionComputeContextOptions { DescriptorsPerCommandList = 1 }));
        Check.Throws<ArgumentOutOfRangeException>(() =>
            new DivisionComputeContext(new DivisionComputeContextOptions { AdapterIndex = -1 }));
    }

    [Test("Compiler")]
    public static void Compiler_TranslatesAndCompilesToDxil(TestEnv env)
    {
        var compiler = new DivisionShaderCompiler();
        HLSLTranslationResult translation = compiler.TranslateShader(typeof(ScaleShader));
        Check.True(translation.IsSuccess, translation.ErrorMessage);
        Check.SequenceEqual(new[] { "Execute" }, translation.KernelNames);
        Check.False(translation.IsWorkGraph);
        Check.Contains(translation.HLSLCode!, "cbuffer DivisionParams : register(b0)");
        Check.Contains(translation.HLSLCode!, "RWStructuredBuffer<float> data : register(u0);");
        Check.Contains(translation.HLSLCode!, "[numthreads(64, 1, 1)]");

        HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation, ShaderFlags.SkipOptimization);
        Check.True(compilation.IsSuccess, compilation.DebugMessage);
        Check.Equal(1, compilation.KernelBytecodes.Count);
        Check.True(HasChunk(compilation.KernelBytecodes[0], "DXIL"), "Compiled output should contain a DXIL chunk.");
        Check.False(compilation.IsWorkGraph);
    }

    [Test("Compiler")]
    public static void Compiler_GeneratedDescriptorIsUsed(TestEnv env)
    {
        Check.True(DivisionShaderDescriptors.TryGet(typeof(ScaleShader), out DivisionShaderDescriptor? descriptor));
        Check.False(descriptor!.IsWorkGraph);
        Check.Contains(descriptor.HlslCode, "cbuffer DivisionParams");
        Check.Equal("ScaleShader", descriptor.ShaderTypeName);
        Check.False(DivisionShaderDescriptors.TryGet(typeof(RuntimeOnlyShader), out _));
    }

    [Test("Compiler")]
    public static void Compiler_RuntimeOnlyShaderCompilesAndRuns(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using DivisionShader shader = context.CompileShader(typeof(RuntimeOnlyShader));
        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
        Check.Equal(77u, output.GetData()[0]);
    }

    [Test("Compiler")]
    public static void Compiler_DeterministicTranslationAndBytecode(TestEnv env)
    {
        var first = new DivisionShaderCompiler();
        var second = new DivisionShaderCompiler();
        HLSLTranslationResult a = first.TranslateShader(typeof(AddShader));
        HLSLTranslationResult b = second.TranslateShader(typeof(AddShader));
        Check.True(a.IsSuccess && b.IsSuccess);
        Check.Equal(a.HLSLCode, b.HLSLCode);

        HLSLCompilationResult ca = DivisionShaderCompiler.CompileHLSL(a, ShaderFlags.SkipOptimization);
        HLSLCompilationResult cb = DivisionShaderCompiler.CompileHLSL(b, ShaderFlags.SkipOptimization);
        Check.True(ca.IsSuccess, ca.DebugMessage);
        Check.True(cb.IsSuccess, cb.DebugMessage);
        Check.SequenceEqual(ca.KernelBytecodes[0], cb.KernelBytecodes[0]);
    }

    [Test("Compiler")]
    public static void Compiler_BatchApisMatchSingleApis(TestEnv env)
    {
        Type[] types = [typeof(ScaleShader), typeof(AddShader), typeof(FillTexture2DShader)];
        var compiler = new DivisionShaderCompiler();

        IReadOnlyList<HLSLTranslationResult> translations = compiler.TranslateShaders(types);
        for (int i = 0; i < types.Length; i++)
        {
            HLSLTranslationResult single = compiler.TranslateShader(types[i]);
            Check.True(translations[i].IsSuccess && single.IsSuccess);
            Check.Equal(single.HLSLCode, translations[i].HLSLCode);
        }

        IReadOnlyList<HLSLCompilationResult> compilations = compiler.CompileShaders(types);
        for (int i = 0; i < types.Length; i++)
        {
            Check.True(compilations[i].IsSuccess, compilations[i].DebugMessage);
            Check.True(compilations[i].KernelBytecodes.Count > 0);
        }
    }

    [Test("Compiler")]
    public static void Compiler_WaveMatchNeedsShaderModel65(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        HLSLTranslationResult translation = context.Compiler.TranslateShader(typeof(WaveMatchShader));
        Check.True(translation.IsSuccess, translation.ErrorMessage);

        HLSLCompilationResult at60 = DivisionShaderCompiler.CompileHLSL(
            translation, ShaderFlags.SkipOptimization, DivisionShaderModel.Model6_0);
        Check.False(at60.IsSuccess, "WaveMatch must not compile for shader model 6.0.");

        HLSLCompilationResult at65 = DivisionShaderCompiler.CompileHLSL(
            translation, ShaderFlags.SkipOptimization, DivisionShaderModel.Model6_5);
        Check.True(at65.IsSuccess, at65.DebugMessage);
    }

    [Test("Compiler")]
    public static void Compiler_WaveMultiPrefixNeedsShaderModel65(TestEnv env)
    {
        HLSLTranslationResult translation =
            new DivisionShaderCompiler().TranslateShader(typeof(WaveMultiPrefixShader));
        Check.True(translation.IsSuccess, translation.ErrorMessage);

        HLSLCompilationResult at60 = DivisionShaderCompiler.CompileHLSL(
            translation, ShaderFlags.SkipOptimization, DivisionShaderModel.Model6_0);
        Check.False(at60.IsSuccess, "WaveMultiPrefix must not compile for shader model 6.0.");

        HLSLCompilationResult at65 = DivisionShaderCompiler.CompileHLSL(
            translation, ShaderFlags.SkipOptimization, DivisionShaderModel.Model6_5);
        Check.True(at65.IsSuccess, at65.DebugMessage);
    }

    [Test("Buffer")]
    public static void Buffer_ScaleShaderRoundTrips(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        float[] input = Enumerable.Range(0, 64).Select(i => i * 0.5f).ToArray();
        float[] expected = input.Select(value => value * 2.5f).ToArray();

        using RWStructuredBuffer<float> buffer = context.CreateRWStructuredBuffer<float>(input);
        using DivisionShader shader = context.CompileShader(typeof(ScaleShader));

        shader.SetFloat("factor", 2.5f);
        shader.SetRWStructuredBuffer("data", buffer);
        int kernel = shader.FindKernel("Execute");
        Check.True(kernel >= 0);
        Check.Equal((64u, 1u, 1u), shader.GetThreadGroupSize(kernel));
        shader.Dispatch(kernel, 1, 1, 1);

        Check.SequenceEqual(expected, buffer.GetData());
    }

    [Test("Buffer")]
    public static void Buffer_StructuredInputAndOutput(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        float[] input = Enumerable.Range(0, 64).Select(i => i * 3f).ToArray();
        using StructuredBuffer<float> source = context.CreateStructuredBuffer<float>(input);
        using RWStructuredBuffer<float> target = context.CreateRWStructuredBuffer<float>(64);
        using DivisionShader shader = context.CompileShader(typeof(AddShader));

        shader.SetFloat("offset", 7f);
        shader.SetStructuredBuffer("input", source);
        shader.SetRWStructuredBuffer("output", target);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float[] actual = target.GetData();
        for (int i = 0; i < input.Length; i++)
            Check.NearlyEqual(input[i] + 7f, actual[i]);
    }

    [Test("Buffer")]
    public static void Buffer_TypedBufferLengthAndRoundTrip(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        uint[] input = Enumerable.Range(1, 64).Select(i => (uint)i).ToArray();
        using Buffer<uint> source = context.CreateBuffer<uint>(input);
        using RWStructuredBuffer<uint> target = context.CreateRWStructuredBuffer<uint>(64);
        using DivisionShader shader = context.CompileShader(typeof(TypedBufferReadShader));

        shader.SetBuffer("input", source);
        shader.SetRWStructuredBuffer("output", target);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = target.GetData();
        for (int i = 0; i < input.Length; i++)
            Check.Equal(input[i] * 2u + 1u, actual[i]);
    }

    [Test("Buffer")]
    public static void Buffer_ZeroInitializedAndPartialUpdate(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> buffer = context.CreateRWStructuredBuffer<uint>(16);
        Check.SequenceEqual(Enumerable.Repeat(0u, 16), buffer.GetData());

        buffer.SetData(new uint[] { 5u, 6u, 7u });
        uint[] after = buffer.GetData();
        Check.Equal(5u, after[0]);
        Check.Equal(6u, after[1]);
        Check.Equal(7u, after[2]);
        Check.Equal(0u, after[3]);

        uint[] reused = new uint[16];
        buffer.GetData(reused);
        Check.SequenceEqual(after, reused);

        Check.Throws<ArgumentException>(() => buffer.SetData(new uint[17]));
        Check.Throws<ArgumentException>(() =>
        {
            Span<uint> tooSmall = new uint[4];
            buffer.GetData(tooSmall);
        });
    }

    [Test("Texture")]
    public static void Texture_RWTexture2DFillAndReadback(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        var color = new float4(1f, 2f, 3f, 4f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(16, 16);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));

        shader.SetVector("color", color);
        shader.SetRWTexture2D("output", texture);
        int kernel = shader.FindKernel("Execute");
        shader.Dispatch2D(kernel, 16, 16);

        float4[] pixels = texture.GetData();
        Check.Equal(256, pixels.Length);
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                var expected = new float4(color.x + x, color.y + y, color.z, color.w + 1f);
                Check.VectorEqual(expected, pixels[y * 16 + x]);
            }
        }

        float4[] reused = new float4[256];
        texture.GetData(reused);
        Check.SequenceEqual(pixels, reused);
    }

    [Test("Texture")]
    public static void Texture_Texture2DInputCopyShader(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        float4[] data = new float4[16 * 16];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                data[y * 16 + x] = new float4(x, y, x + y, 1f);

        using Texture2D<float4> source = context.CreateTexture2D<float4>(16, 16);
        source.SetData(data);
        using RWTexture2D<float4> target = context.CreateRWTexture2D<float4>(16, 16);
        using DivisionShader shader = context.CompileShader(typeof(CopyTexture2DShader));

        shader.SetTexture2D("input", source);
        shader.SetRWTexture2D("output", target);
        shader.Dispatch2D(shader.FindKernel("Execute"), 16, 16);

        Check.SequenceEqual(data, target.GetData());
    }

    [Test("Texture")]
    public static void Texture_Texture3DFillAndReadback(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWTexture3D<float4> texture = context.CreateRWTexture3D<float4>(4, 4, 4);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture3DShader));

        shader.SetRWTexture3D("output", texture);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float4[] voxels = texture.GetData();
        Check.Equal(64, voxels.Length);
        for (int z = 0; z < 4; z++)
        {
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    int index = x + y * 4 + z * 16;
                    Check.VectorEqual(new float4(x, y, z, 1f), voxels[index]);
                }
            }
        }
    }

    [Test("Uniform")]
    public static void Uniform_AllSupportedTypes(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float> output = context.CreateRWStructuredBuffer<float>(9);
        using DivisionShader shader = context.CompileShader(typeof(UniformTypesShader));

        shader.SetFloat("f", 1.25f);
        shader.SetInt("i", -7);
        shader.SetUInt("u", 42u);
        shader.SetBool("b", true);
        shader.SetVector("v", new float3(3f, 4f, 5f));
        shader.SetVector("iv", new int2(-11, 12));
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        float[] actual = output.GetData();
        Check.NearlyEqual(1.25f, actual[0]);
        Check.NearlyEqual(-7f, actual[1]);
        Check.NearlyEqual(42f, actual[2]);
        Check.NearlyEqual(1f, actual[3]);
        Check.NearlyEqual(3f, actual[4]);
        Check.NearlyEqual(4f, actual[5]);
        Check.NearlyEqual(5f, actual[6]);
        Check.NearlyEqual(-11f, actual[7]);
        Check.NearlyEqual(12f, actual[8]);
    }

    [Test("Uniform")]
    public static void Uniform_PackingAndValidation(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float> output = context.CreateRWStructuredBuffer<float>(9);
        using DivisionShader shader = context.CompileShader(typeof(UniformPackingShader));

        shader.SetVector("a", new float3(1f, 2f, 3f));
        shader.SetFloat("b", 4f);
        shader.SetVector("c", new float4(5f, 6f, 7f, 8f));
        shader.SetFloat("d", 9f);

        Check.Equal(48, shader.GetUniformData().Length);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        Check.SequenceEqual(new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f }, output.GetData());

        Check.Throws<ArgumentException>(() => shader.SetFloat("missing", 1f));
        Check.Throws<ArgumentException>(() => shader.SetInt("d", 1));
    }

    [Test("Uniform")]
    public static void Uniform_ChangesBetweenDispatches(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));

        shader.SetRWStructuredBuffer("output", output);
        int kernelA = shader.FindKernel("KernelA");
        int kernelB = shader.FindKernel("KernelB");

        shader.SetUInt("bias", 1u);
        shader.Dispatch(kernelA, 1, 1, 1);
        shader.SetUInt("bias", 10u);
        shader.Dispatch(kernelB, 1, 1, 1);

        Check.SequenceEqual(new[] { 12u, 32u }, output.GetData());
    }

    [Test("Groupshared")]
    public static void Groupshared_ReductionAcrossGroups(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(GroupSharedSumShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 2, 1, 1);

        uint[] actual = output.GetData();
        Check.Equal(2080u, actual[0]);
        Check.Equal(2080u, actual[1]);
    }

    [Test("Wave", Requires = TestCapabilities.WaveOps)]
    public static void Wave_Basics(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64 * 6);
        using DivisionShader shader = context.CompileShader(typeof(WaveBasicsShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = output.GetData();
        uint laneCount = actual[5];
        Check.True(laneCount > 0 && laneCount <= 64, $"Unexpected wave lane count {laneCount}.");
        Check.Equal(0u, 64u % laneCount, "Test assumes the wave size divides the 64-thread group.");

        for (uint lane = 0; lane < 64; lane++)
        {
            uint laneIndex = actual[lane * 6u + 4u];
            Check.Equal(lane % laneCount, laneIndex);
            Check.Equal(laneCount, actual[lane * 6u + 5u]);

            uint waveStart = lane / laneCount * laneCount;
            ulong sum = (ulong)laneCount * ((ulong)waveStart * 2 + laneCount + 1) / 2;
            Check.Equal((uint)sum, actual[lane * 6u + 0u]);
            Check.Equal(waveStart + 1u, actual[lane * 6u + 1u]);
            Check.Equal(waveStart + laneCount, actual[lane * 6u + 2u]);
            Check.Equal(laneCount, actual[lane * 6u + 3u]);
        }
    }

    [Test("Async")]
    public static void Async_ComputeQueueAutoSynchronizes(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const uint iterations = 200_000;
        uint expected = ExpectedSpin(iterations);

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader shader = context.CompileShader(typeof(SpinShader));

        shader.SetUInt("iterations", iterations);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(context.ComputeQueue, shader.FindKernel("Execute"), 1, 1, 1);

        Check.Equal(expected, output.GetData()[0]);
    }

    [Test("Async")]
    public static void Async_FenceWaitAndSignal(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using DivisionFence fence = context.CreateFence();
        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader shader = context.CompileShader(typeof(SpinShader));

        shader.SetUInt("iterations", 10_000u);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(context.ComputeQueue, shader.FindKernel("Execute"), 1, 1, 1);
        context.ComputeQueue.Signal(fence, 1);

        fence.Wait(1, 30_000);
        Check.True(fence.CompletedValue >= 1);

        Check.Equal(ExpectedSpin(10_000u), output.GetData()[0]);

        Check.Throws<TimeoutException>(() => fence.Wait(2, 10));
        fence.Signal(2);
        fence.Wait(2, 1000);
    }

    [Test("Async")]
    public static void Async_TwoQueuesWithFences(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using DivisionFence fenceA = context.CreateFence();
        using DivisionFence fenceB = context.CreateFence();
        using RWStructuredBuffer<uint> outputA = context.CreateRWStructuredBuffer<uint>(1);
        using RWStructuredBuffer<uint> outputB = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader shaderA = context.CompileShader(typeof(SpinShader));
        using DivisionShader shaderB = context.CompileShader(typeof(SpinShader));

        shaderA.SetUInt("iterations", 50_000u);
        shaderA.SetRWStructuredBuffer("output", outputA);
        shaderB.SetUInt("iterations", 75_000u);
        shaderB.SetRWStructuredBuffer("output", outputB);

        shaderA.Dispatch(context.DirectQueue, shaderA.FindKernel("Execute"), 1, 1, 1);
        context.DirectQueue.Signal(fenceA, 1);
        shaderB.Dispatch(context.ComputeQueue, shaderB.FindKernel("Execute"), 1, 1, 1);
        context.ComputeQueue.Signal(fenceB, 1);

        fenceA.Wait(1, 30_000);
        fenceB.Wait(1, 30_000);
        context.DirectQueue.Wait(fenceB, 1);
        context.ComputeQueue.Wait(fenceA, 1);

        Check.Equal(ExpectedSpin(50_000u), outputA.GetData()[0]);
        Check.Equal(ExpectedSpin(75_000u), outputB.GetData()[0]);
    }

    [Test("Binding")]
    public static void Binding_InvalidBindingsThrow(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> buffer = context.CreateRWStructuredBuffer<uint>(4);
        using DivisionShader shader = context.CompileShader(typeof(TypedBufferReadShader));
        using DivisionShader other = context.CompileShader(typeof(ScaleShader));

        Check.Throws<ArgumentException>(() => other.SetStructuredBuffer("missing", buffer));
        Check.Throws<ArgumentException>(() => other.SetStructuredBuffer("data", buffer));

        using DivisionComputeContext otherContext = env.CreateContext();
        using RWStructuredBuffer<uint> foreign = otherContext.CreateRWStructuredBuffer<uint>(4);
        Check.Throws<ArgumentException>(() => other.SetRWStructuredBuffer("data", foreign));
    }

    [Test("Binding")]
    public static void Binding_SameResourceAsSrvAndUavThrows(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using var shader = context.CompileShader(typeof(SameResourceBindingShader));
        using RWStructuredBuffer<uint> buffer = context.CreateRWStructuredBuffer<uint>(4);

        shader.SetStructuredBuffer("readView", buffer);
        shader.SetRWStructuredBuffer("writeView", buffer);
        Check.Throws<InvalidOperationException>(() =>
            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1));
    }

    [Test("Async")]
    public static void CommandList_BatchesAndUniforms(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));
        shader.SetRWStructuredBuffer("output", output);

        using (DivisionCommandList list = context.DirectQueue.CreateCommandList())
        {
            shader.SetUInt("bias", 1u);
            shader.Dispatch(list, shader.FindKernel("KernelA"), 1, 1, 1);
            shader.SetUInt("bias", 10u);
            shader.Dispatch(list, shader.FindKernel("KernelB"), 1, 1, 1);
            list.Submit();
        }

        Check.SequenceEqual(new[] { 12u, 32u }, output.GetData());
    }

    [Test("Binding")]
    public static void CommandList_ReservationAndAbandon(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));
        shader.SetRWStructuredBuffer("output", output);

        using (DivisionCommandList list = context.DirectQueue.CreateCommandList())
        {
            shader.SetUInt("bias", 5u);
            shader.Dispatch(list, shader.FindKernel("KernelA"), 1, 1, 1);

            using (DivisionCommandList other = context.DirectQueue.CreateCommandList())
            {
                Check.Throws<InvalidOperationException>(() =>
                    shader.Dispatch(other, shader.FindKernel("KernelB"), 1, 1, 1));
            }
        }

        // The abandoned list rolled the resource state back, so a normal dispatch still works.
        shader.SetUInt("bias", 100u);
        shader.Dispatch(shader.FindKernel("KernelA"), 1, 1, 1);
        Check.Equal(111u, output.GetData()[0]);
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_SimpleBroadcastingToThread(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(SimpleWorkGraph));

        Check.True(graph.EntrypointNames.Contains("Root"), "Root should be an entrypoint.");
        graph.SetRWStructuredBuffer("output", output);
        graph.Dispatch("Root");

        uint[] actual = output.GetData();
        for (uint i = 0; i < 64; i++)
            Check.Equal((i + 1u) * 2u, actual[i]);
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_TypedEntryInput(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(InputWorkGraph));
        graph.SetRWStructuredBuffer("output", output);

        graph.Dispatch("Root", new[] { new WorkGraphPayload { value = 1234u } });
        Check.Equal(1234u, output.GetData()[0]);
    }

    private static uint ExpectedSpin(uint iterations)
    {
        uint acc = 1u;
        for (uint i = 0; i < iterations; i++)
            acc = unchecked(acc * 1664525u + 1013904223u);
        return acc;
    }

    private static bool HasChunk(byte[] blob, string chunk)
    {
        if (blob.Length < 32)
            return false;

        if (Encoding.ASCII.GetString(blob, 0, 4) != "DXBC")
            return false;

        uint chunkCount = BitConverter.ToUInt32(blob, 28);
        for (int i = 0; i < chunkCount; i++)
        {
            int offsetIndex = 32 + i * 4;
            if (offsetIndex + 4 > blob.Length)
                break;

            uint chunkOffset = BitConverter.ToUInt32(blob, offsetIndex);
            if (chunkOffset + 4 <= blob.Length &&
                Encoding.ASCII.GetString(blob, (int)chunkOffset, 4) == chunk)
            {
                return true;
            }
        }

        return false;
    }
}

[Shader]
public struct SameResourceBindingShader
{
    [ShaderResource] public StructuredBuffer<uint> readView;
    [ShaderResource] public RWStructuredBuffer<uint> writeView;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        writeView[0] = readView[0] + 1u;
    }
}
