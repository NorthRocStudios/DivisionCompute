//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Diagnostics;
using DivisionEngine;
using DivisionEngine.TestShaders;

namespace TranslatorConsole;

/// <summary>
/// Measures the stages that dominate "shader compilation": Roslyn setup and
/// translation, kernel compilation (D3DCompile), and the build-time descriptor
/// path that skips both.
/// </summary>
/// <remarks>
/// Run with <c>dotnet run --project TranslatorConsole -- --bench</c>. The numbers
/// are per machine; what matters is the ratio between the stages.
/// </remarks>
public static class Benchmark
{
    private static readonly Type[] ShaderTypes =
    [
        typeof(OrbitalShader),
        typeof(Texture2DTestShader),
        typeof(Texture3DTestShader),
        typeof(StructuredBufferTestShader),
        typeof(MultiKernelTestShader),
        typeof(UniformTestShader),
        typeof(StaleBindingShaderA),
        typeof(StaleBindingShaderB),
    ];

    public static void Run()
    {
        Banner("DivisionCompute - Compilation Benchmark");

        Section("Descriptor coverage (build-time translation)");
        Console.WriteLine($"  Registered descriptors : {DivisionShaderDescriptors.Count}");
        foreach (Type shaderType in ShaderTypes)
        {
            if (DivisionShaderDescriptors.TryGet(shaderType, out DivisionShaderDescriptor? descriptor))
            {
                Console.WriteLine(
                    $"  {shaderType.Name,-32} : generated ({descriptor!.HlslCode.Length:N0} HLSL chars, " +
                    $"{descriptor.KernelNames.Count} kernel(s))");
            }
            else
            {
                Console.WriteLine($"  {shaderType.Name,-32} : runtime only");
            }
        }

        Section("Cold translation: first Roslyn touch in this process");
        DivisionShaderCompiler.PreferGeneratedDescriptors = false;
        var compiler = new DivisionShaderCompiler();
        Stopwatch coldWatch = Stopwatch.StartNew();
        HLSLTranslationResult coldTranslation = compiler.TranslateShader(typeof(OrbitalShader));
        coldWatch.Stop();
        Console.WriteLine($"  OrbitalShader : {coldWatch.Elapsed.TotalMilliseconds:N0} ms " +
                          $"(Roslyn load + project parse + compilation + references + translation)");
        Console.WriteLine($"  HLSL          : {coldTranslation.HLSLCode?.Length ?? 0:N0} chars");

        Section("Generated HLSL vs runtime-translated HLSL");
        DivisionShaderCompiler.PreferGeneratedDescriptors = true;
        var generated = new Dictionary<Type, string?>();
        foreach (Type shaderType in ShaderTypes)
        {
            if (DivisionShaderDescriptors.TryGet(shaderType, out DivisionShaderDescriptor? descriptor))
                generated[shaderType] = descriptor.HlslCode;
        }

        DivisionShaderCompiler.PreferGeneratedDescriptors = false;
        foreach (Type shaderType in ShaderTypes)
        {
            if (!generated.TryGetValue(shaderType, out string? generatedHlsl))
                continue;

            string? runtimeHlsl = compiler.TranslateShader(shaderType).HLSLCode;
            bool identical = string.Equals(generatedHlsl, runtimeHlsl, StringComparison.Ordinal);
            Console.WriteLine($"  {shaderType.Name,-32} : {(identical ? "identical" : "differs")}");

            if (!identical && generatedHlsl is not null && runtimeHlsl is not null)
                PrintFirstDifference(generatedHlsl, runtimeHlsl);
        }

        Section("Steady-state translation, sequential vs parallel (shared compilation)");
        const int iterations = 5;
        double sequential = MeasureSequentialTranslation(compiler, iterations);
        double parallel = MeasureParallelTranslation(compiler, iterations);

        Console.WriteLine($"  sequential : {sequential,8:N1} ms for {ShaderTypes.Length * iterations} translations " +
                          $"({sequential / (ShaderTypes.Length * iterations):N1} ms each)");
        Console.WriteLine($"  parallel   : {parallel,8:N1} ms for {ShaderTypes.Length * iterations} translations " +
                          $"({parallel / (ShaderTypes.Length * iterations):N1} ms each)");
        Console.WriteLine($"  speedup    : {(parallel > 0 ? sequential / parallel : 0):N2}x on {Environment.ProcessorCount} logical cores");

        Section("Translation throughput at scale (400 translations)");
        Type[] many = [.. Enumerable.Range(0, 50).SelectMany(_ => ShaderTypes)];
        Stopwatch manySequential = Stopwatch.StartNew();
        foreach (Type shaderType in many)
            compiler.TranslateShader(shaderType);
        manySequential.Stop();

        Stopwatch manyParallel = Stopwatch.StartNew();
        compiler.TranslateShaders(many);
        manyParallel.Stop();

        Console.WriteLine($"  sequential : {manySequential.Elapsed.TotalMilliseconds,8:N0} ms ({many.Length} translations)");
        Console.WriteLine($"  parallel   : {manyParallel.Elapsed.TotalMilliseconds,8:N0} ms ({many.Length} translations)");
        Console.WriteLine($"  speedup    : {(manySequential.Elapsed.TotalMilliseconds / Math.Max(1, manyParallel.Elapsed.TotalMilliseconds)):N2}x on {Environment.ProcessorCount} logical cores");

        Section("Previous behaviour: a fresh compilation per shader");
        DivisionShaderCompiler.UseSharedCompilation = false;
        try
        {
            double perShader = MeasurePreviousBehaviour(compiler, iterations);
            Console.WriteLine($"  {perShader,8:N1} ms for {ShaderTypes.Length * iterations} translations " +
                              $"({perShader / (ShaderTypes.Length * iterations):N1} ms each, no shared compilation)");
            Console.WriteLine($"  shared compilation is {(perShader / Math.Max(1, sequential)):N1}x cheaper per translation");
        }
        finally
        {
            DivisionShaderCompiler.UseSharedCompilation = true;
        }

        Section("Generated-descriptor translation (no Roslyn)");
        DivisionShaderCompiler.PreferGeneratedDescriptors = true;

        // Warm the descriptor path (source-hash initialization) so the measurement is
        // steady state rather than first-call setup.
        compiler.TranslateShader(ShaderTypes[0]);

        Stopwatch descriptorWatch = Stopwatch.StartNew();
        for (int i = 0; i < ShaderTypes.Length * iterations; i++)
            compiler.TranslateShader(ShaderTypes[i % ShaderTypes.Length]);
        descriptorWatch.Stop();
        Console.WriteLine($"  {descriptorWatch.Elapsed.TotalMilliseconds,8:N1} ms for {ShaderTypes.Length * iterations} translations " +
                          $"({descriptorWatch.Elapsed.TotalMilliseconds / (ShaderTypes.Length * iterations):N3} ms each)");

        Section("Kernel compilation, sequential vs parallel (D3DCompile, cache disabled)");
        string? previousCache = DivisionShaderCompiler.CacheDirectory;
        DivisionShaderCompiler.CacheDirectory = null;
        try
        {
            double compileSequential = MeasureSequentialCompilation(compiler);
            Console.WriteLine($"  sequential : {compileSequential,8:N1} ms for {ShaderTypes.Length} shaders");

            double compileParallel = MeasureParallelCompilation(ShaderTypes);
            Console.WriteLine($"  parallel   : {compileParallel,8:N1} ms for {ShaderTypes.Length} shaders");
            Console.WriteLine($"  speedup    : {(compileParallel > 0 ? compileSequential / compileParallel : 0):N2}x on {Environment.ProcessorCount} logical cores");
        }
        finally
        {
            DivisionShaderCompiler.CacheDirectory = previousCache;
        }

        Section("End-to-end: TranslateShader + CompileHLSL per shader");
        DivisionShaderCompiler.CacheDirectory = null;
        try
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = true;
            var descriptorCompiler = new DivisionShaderCompiler();
            Stopwatch descriptorEndToEnd = Stopwatch.StartNew();
            foreach (Type shaderType in ShaderTypes)
                descriptorCompiler.CompileShader(shaderType);
            descriptorEndToEnd.Stop();

            DivisionShaderCompiler.PreferGeneratedDescriptors = false;
            var runtimeCompiler = new DivisionShaderCompiler();
            Stopwatch runtimeEndToEnd = Stopwatch.StartNew();
            foreach (Type shaderType in ShaderTypes)
                runtimeCompiler.CompileShader(shaderType);
            runtimeEndToEnd.Stop();

            Console.WriteLine($"  generated descriptors : {descriptorEndToEnd.Elapsed.TotalMilliseconds,8:N0} ms");
            Console.WriteLine($"  runtime translation   : {runtimeEndToEnd.Elapsed.TotalMilliseconds,8:N0} ms");
            Console.WriteLine($"  speedup               : {(runtimeEndToEnd.Elapsed.TotalMilliseconds / Math.Max(1, descriptorEndToEnd.Elapsed.TotalMilliseconds)):N1}x");
        }
        finally
        {
            DivisionShaderCompiler.CacheDirectory = previousCache;
            DivisionShaderCompiler.PreferGeneratedDescriptors = true;
        }

        Banner("Benchmark complete");
    }

    private static double MeasureSequentialTranslation(DivisionShaderCompiler compiler, int iterations)
    {
        // Warm every shader once so the measurement is steady state, not first-parse.
        foreach (Type shaderType in ShaderTypes)
            compiler.TranslateShader(shaderType);

        var watch = Stopwatch.StartNew();
        for (int iteration = 0; iteration < iterations; iteration++)
            foreach (Type shaderType in ShaderTypes)
                compiler.TranslateShader(shaderType);

        return watch.Elapsed.TotalMilliseconds;
    }

    private static double MeasureParallelTranslation(DivisionShaderCompiler compiler, int iterations)
    {
        var watch = Stopwatch.StartNew();
        for (int iteration = 0; iteration < iterations; iteration++)
            compiler.TranslateShaders(ShaderTypes);

        return watch.Elapsed.TotalMilliseconds;
    }

    private static double MeasurePreviousBehaviour(DivisionShaderCompiler compiler, int iterations)
    {
        // One warm-up pass so Roslyn is loaded and the syntax trees are parsed; the
        // remaining cost is the per-shader compilation and reference import.
        foreach (Type shaderType in ShaderTypes)
            compiler.TranslateShader(shaderType);

        var watch = Stopwatch.StartNew();
        for (int iteration = 0; iteration < iterations; iteration++)
            foreach (Type shaderType in ShaderTypes)
                compiler.TranslateShader(shaderType);

        return watch.Elapsed.TotalMilliseconds;
    }

    private static double MeasureSequentialCompilation(DivisionShaderCompiler compiler)
    {
        var watch = Stopwatch.StartNew();
        foreach (Type shaderType in ShaderTypes)
        {
            HLSLTranslationResult translation = compiler.TranslateShader(shaderType);
            DivisionShaderCompiler.CompileHLSL(translation);
        }

        return watch.Elapsed.TotalMilliseconds;
    }

    private static double MeasureParallelCompilation(Type[] shaderTypes)
    {
        var watch = Stopwatch.StartNew();
        IReadOnlyList<HLSLCompilationResult> results = new DivisionShaderCompiler().CompileShaders(shaderTypes);
        foreach (HLSLCompilationResult result in results)
        {
            if (!result.IsSuccess)
                Console.WriteLine($"    compile failed: {result.DebugMessage}");
        }

        return watch.Elapsed.TotalMilliseconds;
    }

    private static void PrintFirstDifference(string expected, string actual)
    {
        string[] expectedLines = expected.Split('\n');
        string[] actualLines = actual.Split('\n');
        int count = Math.Min(expectedLines.Length, actualLines.Length);

        for (int i = 0; i < count; i++)
        {
            if (!string.Equals(expectedLines[i], actualLines[i], StringComparison.Ordinal))
            {
                Console.WriteLine($"    first difference at line {i + 1}:");
                Console.WriteLine($"      generated: {expectedLines[i].TrimEnd()}");
                Console.WriteLine($"      runtime  : {actualLines[i].TrimEnd()}");
                return;
            }
        }

        Console.WriteLine($"    line counts differ: generated {expectedLines.Length}, runtime {actualLines.Length}");
    }

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"== {title} " + new string('-', Math.Max(0, 60 - title.Length)));
        Console.ResetColor();
    }

    private static void Banner(string text)
    {
        string bar = new('=', text.Length + 6);
        Console.WriteLine();
        Console.WriteLine(bar);
        Console.WriteLine($"   {text}");
        Console.WriteLine(bar);
    }
}
