//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionCompute.Tests.Shaders;
using DivisionEngine;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;

namespace DivisionCompute.Tests;

internal static class ExtraTests
{
    [Test("Compiler")]
    public static void Compiler_RuntimeAndGeneratedHlslMatch(TestEnv env)
    {
        Check.True(DivisionShaderDescriptors.TryGet(typeof(ScaleShader), out DivisionShaderDescriptor? descriptor));
        Check.False(descriptor!.IsWorkGraph);

        bool previous = DivisionShaderCompiler.PreferGeneratedDescriptors;
        try
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = false;
            var compiler = new DivisionShaderCompiler();
            HLSLTranslationResult translation = compiler.TranslateShader(typeof(ScaleShader));
            Check.True(translation.IsSuccess, translation.ErrorMessage);
            Check.False(translation.UsedGeneratedDescriptor);
            Check.Equal(descriptor.HlslCode, translation.HLSLCode);
            Check.SequenceEqual(descriptor.KernelNames, translation.KernelNames);
        }
        finally
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = previous;
        }
    }

    [Test("Compiler")]
    public static void Compiler_CacheWritesDxilAndReusesIt(TestEnv env)
    {
        string? previousDirectory = DivisionShaderCompiler.CacheDirectory;
        string directory = Path.Combine(
            AppContext.BaseDirectory,
            "cache-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            DivisionShaderCompiler.CacheDirectory = directory;
            var compiler = new DivisionShaderCompiler();
            HLSLTranslationResult translation = compiler.TranslateShader(typeof(AddShader));
            Check.True(translation.IsSuccess, translation.ErrorMessage);

            HLSLCompilationResult first = DivisionShaderCompiler.CompileHLSL(translation, ShaderFlags.None);
            Check.True(first.IsSuccess, first.DebugMessage);

            string[] files = Directory.GetFiles(directory, "*.dxil");
            Check.Equal(1, files.Length, "One kernel should produce one DXIL cache file.");

            HLSLCompilationResult second = DivisionShaderCompiler.CompileHLSL(translation, ShaderFlags.None);
            Check.True(second.IsSuccess, second.DebugMessage);
            Check.SequenceEqual(first.KernelBytecodes[0], second.KernelBytecodes[0]);
            Check.Equal(1, Directory.GetFiles(directory, "*.dxil").Length);

            HLSLCompilationResult differentFlags = DivisionShaderCompiler.CompileHLSL(
                translation, ShaderFlags.SkipOptimization);
            Check.True(differentFlags.IsSuccess, differentFlags.DebugMessage);
            Check.Equal(2, Directory.GetFiles(directory, "*.dxil").Length);
        }
        finally
        {
            DivisionShaderCompiler.CacheDirectory = previousDirectory;
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    [Test("Compiler")]
    public static void Compiler_InvalidShadersReportUsefulErrors(TestEnv env)
    {
        var compiler = new DivisionShaderCompiler();

        HLSLTranslationResult badGroupShared = compiler.TranslateShader(typeof(BadGroupSharedScalarShader));
        Check.False(badGroupShared.IsSuccess, "A non-array [GroupShared] field must fail translation.");
        Check.Contains(badGroupShared.ErrorMessage ?? string.Empty, "GroupShared");

        HLSLTranslationResult noKernel = compiler.TranslateShader(typeof(NoKernelShader));
        Check.False(noKernel.IsSuccess);
        Check.Contains(noKernel.ErrorMessage ?? string.Empty, "[Kernel]");

        HLSLTranslationResult emptyGraph = compiler.TranslateShader(typeof(EmptyWorkGraph));
        Check.False(emptyGraph.IsSuccess);
        Check.Contains(emptyGraph.ErrorMessage ?? string.Empty, "[Node]");

        HLSLTranslationResult badUniform = compiler.TranslateShader(typeof(InvalidUniformShader));
        Check.False(badUniform.IsSuccess);
        Check.True(!string.IsNullOrWhiteSpace(badUniform.ErrorMessage));
    }

    [Test("Compiler")]
    public static void Compiler_WorkGraphCompilesToLibrary(TestEnv env)
    {
        Check.True(DivisionShaderDescriptors.TryGet(typeof(SimpleWorkGraph), out DivisionShaderDescriptor? descriptor));
        Check.True(descriptor!.IsWorkGraph);
        Check.True(descriptor.KernelNames.Contains("Root"));
        Check.True(descriptor.KernelNames.Contains("Child"));

        var compiler = new DivisionShaderCompiler();
        HLSLTranslationResult translation = compiler.TranslateShader(typeof(SimpleWorkGraph));
        Check.True(translation.IsSuccess, translation.ErrorMessage);
        Check.True(translation.IsWorkGraph);
        Check.True(translation.KernelNames.Contains("Root"));
        Check.True(translation.KernelNames.Contains("Child"));
        Check.Contains(translation.HLSLCode!, "[Shader(\"node\")]");
        Check.Contains(translation.HLSLCode!, "[NodeLaunch(\"broadcasting\")]");
        Check.Contains(translation.HLSLCode!, "[NodeLaunch(\"thread\")]");
        Check.Contains(translation.HLSLCode!, "ThreadNodeOutputRecords<WorkGraphPayload>");

        HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(
            translation, ShaderFlags.SkipOptimization);
        Check.True(compilation.IsSuccess, compilation.DebugMessage);
        Check.True(compilation.IsWorkGraph);
        Check.Equal(1, compilation.KernelBytecodes.Count);
        Check.True(compilation.KernelBytecodes[0].Length > 0);
    }

    [Test("Compiler")]
    public static void Compiler_GeneratedResourceLayoutMatchesReflection(TestEnv env)
    {
        Check.True(DivisionShaderDescriptors.TryGet(typeof(AddShader), out DivisionShaderDescriptor? descriptor));

        (string name, uint slot, string kind)[] reflected =
            DivisionComputeContext.GetResourceLayout(typeof(AddShader)).ToArray();
        Check.Equal(reflected.Length, descriptor!.Resources.Count);

        for (int i = 0; i < reflected.Length; i++)
        {
            Check.Equal(reflected[i].name, descriptor.Resources[i].Name);
            Check.Equal(reflected[i].slot, descriptor.Resources[i].Slot);
            Check.Equal(
                reflected[i].kind,
                descriptor.Resources[i].Kind == DivisionResourceKind.Uav ? "UAV" : "SRV");
        }
    }

    [Test("Device", RequiresDebugLayer = true)]
    public static void Device_DebugLayerValidationIsActive(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        using Vortice.Direct3D12.Debug.ID3D12InfoQueue? infoQueue =
            scope.Context.Device.QueryInterface<Vortice.Direct3D12.Debug.ID3D12InfoQueue>();
        Check.True(infoQueue is not null);
    }

    [Test("Buffer")]
    public static void Buffer_RWTypedBufferRoundTrip(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        uint[] data = Enumerable.Range(1, 64).Select(i => (uint)i).ToArray();
        using RWBuffer<uint> buffer = context.CreateRWBuffer<uint>(data);
        using DivisionShader shader = context.CompileShader(typeof(RWTypedBufferShader));

        shader.SetUInt("add", 10u);
        shader.SetRWBuffer("data", buffer);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = buffer.GetData();
        for (int i = 0; i < data.Length; i++)
            Check.Equal(data[i] + 10u, actual[i]);
    }

    [Test("Buffer")]
    public static void Buffer_PartialTypedUpdate(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        uint[] initial = Enumerable.Range(0, 16).Select(i => (uint)i).ToArray();
        using Buffer<uint> buffer = context.CreateBuffer<uint>(initial);
        buffer.SetData(4, new uint[] { 100u, 101u, 102u });

        uint[] expected = (uint[])initial.Clone();
        expected[4] = 100u;
        expected[5] = 101u;
        expected[6] = 102u;
        Check.SequenceEqual(expected, buffer.GetData());

        buffer.SetData(new uint[] { 1u, 2u, 3u }, context.CopyQueue);
        uint[] reused = new uint[16];
        buffer.GetData(reused);
        Check.Equal(1u, reused[0]);
        Check.Equal(3u, reused[2]);

        Check.Throws<ArgumentOutOfRangeException>(() => buffer.SetData(-1, new uint[] { 1u }));
        Check.Throws<ArgumentException>(() => buffer.SetData(15, new uint[] { 1u, 2u }));
    }

    [Test("Buffer")]
    public static void Buffer_UploadAndReadbackOnCopyQueue(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> buffer = context.CreateRWStructuredBuffer<uint>(4);
        buffer.SetData(new uint[] { 1u, 2u, 3u, 4u }, context.CopyQueue);
        Check.SequenceEqual(new uint[] { 1u, 2u, 3u, 4u }, buffer.GetData(queue: context.CopyQueue));
    }

    [Test("Texture")]
    public static void Texture_CopyToAndCopyQueueReadback(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        var color = new float4(2f, 3f, 4f, 5f);
        using RWTexture2D<float4> source = context.CreateRWTexture2D<float4>(8, 8);
        using RWTexture2D<float4> destination = context.CreateRWTexture2D<float4>(8, 8);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));

        shader.SetVector("color", color);
        shader.SetRWTexture2D("output", source);
        shader.Dispatch2D(shader.FindKernel("Execute"), 8, 8);

        source.CopyTo(destination);
        float4[] actual = destination.GetData(queue: context.CopyQueue);
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                var expected = new float4(color.x + x, color.y + y, color.z, color.w + 1f);
                Check.VectorEqual(expected, actual[y * 8 + x]);
            }
        }
    }

    [Test("Texture")]
    public static void Texture_UploadOnCopyQueue(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        float4[] data = new float4[8 * 8];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                data[y * 8 + x] = new float4(x, y, x - y, 1f);

        using Texture2D<float4> source = context.CreateTexture2D<float4>(8, 8);
        source.SetData(data, context.CopyQueue);
        using RWTexture2D<float4> target = context.CreateRWTexture2D<float4>(8, 8);
        using DivisionShader shader = context.CompileShader(typeof(CopyTexture2DShader));

        shader.SetTexture2D("input", source);
        shader.SetRWTexture2D("output", target);
        shader.Dispatch2D(shader.FindKernel("Execute"), 8, 8);

        Check.SequenceEqual(data, target.GetData());
    }

    [Test("Binding")]
    public static void CommandList_PoolExhaustionAndRecovery(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.CommandListPoolSize = 1);
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));
        shader.SetRWStructuredBuffer("output", output);
        shader.SetUInt("bias", 1u);

        DivisionCommandList first = context.DirectQueue.CreateCommandList();
        Check.Throws<InvalidOperationException>(() => context.DirectQueue.CreateCommandList());
        first.Dispose();

        using (DivisionCommandList second = context.DirectQueue.CreateCommandList())
        {
            shader.Dispatch(second, shader.FindKernel("KernelA"), 1, 1, 1);
            second.Submit();
        }

        Check.Equal(12u, output.GetData()[0]);
    }

    [Test("Binding")]
    public static void CommandList_DescriptorBudgetEnforced(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.DescriptorsPerCommandList = 64);
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));
        shader.SetRWStructuredBuffer("output", output);
        shader.SetUInt("bias", 1u);
        int kernelA = shader.FindKernel("KernelA");

        using (DivisionCommandList list = context.DirectQueue.CreateCommandList())
        {
            for (int i = 0; i < 64; i++)
                shader.Dispatch(list, kernelA, 1, 1, 1);

            Check.Throws<InvalidOperationException>(() => shader.Dispatch(list, kernelA, 1, 1, 1));
        }

        // The abandoned list restored the resource state and returned to the pool.
        shader.Dispatch(kernelA, 1, 1, 1);
        Check.Equal(12u, output.GetData()[0]);
    }

    [Test("Stress")]
    public static void Resource_DisposeWhileGpuWorkInFlight(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader shader = context.CompileShader(typeof(SpinShader));

        shader.SetUInt("iterations", 500_000u);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(context.ComputeQueue, shader.FindKernel("Execute"), 1, 1, 1);

        output.Dispose();

        using RWStructuredBuffer<uint> fresh = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader freshShader = context.CompileShader(typeof(SpinShader));
        freshShader.SetUInt("iterations", 10u);
        freshShader.SetRWStructuredBuffer("output", fresh);
        freshShader.Dispatch(freshShader.FindKernel("Execute"), 1, 1, 1);

        uint expected = 1u;
        for (uint i = 0; i < 10u; i++)
            expected = unchecked(expected * 1664525u + 1013904223u);

        Check.Equal(expected, fresh.GetData()[0]);
    }

    [Test("Stress")]
    public static void Stress_ManyDispatchesAndReadbacks(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionShader shader = context.CompileShader(typeof(TwoKernelShader));
        shader.SetRWStructuredBuffer("output", output);
        int kernelA = shader.FindKernel("KernelA");

        for (uint i = 0; i < 150; i++)
        {
            shader.SetUInt("bias", i);
            shader.Dispatch(kernelA, 1, 1, 1);
            Check.Equal(11u + i, output.GetData()[0], $"iteration {i}");
        }
    }

    [Test("Async")]
    public static void Async_ExplicitFencesWithAutoSyncDisabled(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.AutoSynchronizeQueues = false);
        DivisionComputeContext context = scope.Context;

        const uint iterations = 10_000u;
        uint spin = 1u;
        for (uint i = 0; i < iterations; i++)
            spin = unchecked(spin * 1664525u + 1013904223u);

        using RWStructuredBuffer<uint> first = context.CreateRWStructuredBuffer<uint>(1);
        using RWStructuredBuffer<uint> second = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionShader writer = context.CompileShader(typeof(SpinShader));
        using DivisionShader copier = context.CompileShader(typeof(CopyBufferShader));

        writer.SetUInt("iterations", iterations);
        writer.SetRWStructuredBuffer("output", first);
        copier.SetStructuredBuffer("input", first);
        copier.SetRWStructuredBuffer("output", second);

        using DivisionFence fence = context.CreateFence();
        writer.Dispatch(context.ComputeQueue, writer.FindKernel("Execute"), 1, 1, 1);
        context.ComputeQueue.Signal(fence, 1);
        context.DirectQueue.Wait(fence, 1);
        copier.Dispatch(context.DirectQueue, copier.FindKernel("Execute"), 1, 1, 1);

        Check.Equal(spin + 1u, second.GetData()[0]);
    }

    [Test("Device")]
    public static void Device_WarpContextOption(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.UseWarp = true);
        Check.True(scope.Context.Features.IsWarp);
        Check.True(scope.Context.Features.SupportsWaveOps);
    }
}
