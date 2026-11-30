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
using TranslatorConsole;
using Vortice.DXGI;

[Shader]
public struct OrbitalShader
{
    // Bound by the runtime through reflection, never assigned from C#.
#pragma warning disable CS0649
    [ShaderResource]
    RWTexture2D<float4> output;
#pragma warning restore CS0649

    // ─── Inline helpers (emitted as free HLSL functions) ──────

    /// <summary>Polynomial smooth-min: blends two SDFs with a soft seam.</summary>
    private float smin(float a, float b, float k)
    {
        float h = math.saturate(0.5f + 0.5f * (b - a) / k);
        return math.lerp(b, a, h) - k * h * (1.0f - h);
    }

    /// <summary>Signed distance to a 2D circle.</summary>
    private float sdfCircle(float px, float py, float cx, float cy, float r)
    {
        float dx = px - cx;
        float dy = py - cy;
        return math.sqrt(dx * dx + dy * dy) - r;
    }

    /// <summary>Full scene: a sun and a moon, smoothly blended.</summary>
    private float scene(float px, float py)
    {
        float sun = sdfCircle(px, py, 0.000f, 0.000f, 0.55f);
        float moon = sdfCircle(px, py, -0.617f, 0.848f, 0.25f);
        return smin(sun, moon, 0.25f);
    }

    // ─── Kernel ──────────────────────────────────────────────

    [Kernel(8, 8, 1)]
    public void Execute(uint3 id)
    {
        // Normalized coords in [-1, 1], y pointing UP
        float px = ((float)id.x - 512.0f) / 512.0f;
        float py = -((float)id.y - 512.0f) / 512.0f;

        // Scene distance field
        float d = scene(px, py);

        // Surface normal via finite differences of the SDF
        float eps = 0.0025f;
        float ndx = scene(px + eps, py) - scene(px - eps, py);
        float ndy = scene(px, py + eps) - scene(px, py - eps);
        float nlen = math.sqrt(ndx * ndx + ndy * ndy) + 0.0001f;
        float nx = ndx / nlen;
        float ny = ndy / nlen;

        // Lambert diffuse from a top-right key light
        float ndotl = math.max(nx * 0.7071f + ny * 0.7071f, 0.0f);

        // Albedo: warm near the sun, cool near the moon
        float sunT = math.saturate(1.0f - math.abs(d + 0.55f) * 3.0f);
        float r = math.lerp(0.35f, 1.00f, sunT);
        float g = math.lerp(0.55f, 0.60f, sunT);
        float b = math.lerp(1.00f, 0.25f, sunT);
        float3 albedo = new float3(r, g, b);

        // Diffuse + rim light
        float3 lit = albedo * (0.25f + 0.85f * ndotl);
        float rim = 1.0f - math.abs(ny);
        rim = rim * rim * rim;
        lit += new float3(1.0f, 0.9f, 0.75f) * rim * 0.6f;

        // Antialiased silhouette (1-pixel soft edge)
        float edgeT = math.saturate((d + 0.006f) / 0.012f);
        float edgeSmooth = edgeT * edgeT * (3.0f - 2.0f * edgeT);
        float inside = 1.0f - edgeSmooth;
        lit *= inside;

        // Outer pink glow halo
        float glowFalloff = math.exp(-math.abs(d) * 5.0f);
        float3 glow = new float3(1.0f, 0.55f, 0.75f) * glowFalloff * 0.35f;

        // Background: radial nebula gradient
        float r2 = px * px + py * py;
        float3 sky = new float3(0.02f, 0.03f, 0.07f);
        float3 nebula = new float3(0.09f, 0.04f, 0.16f);
        float nebulaW = math.saturate(1.0f - r2 * 0.6f) * 0.6f;
        float3 bg = math.lerp(sky, nebula, nebulaW);

        // Sparse starfield via a classic sin-hash
        float h = math.sin(px * 137.0f + py * 51.0f) * 43758.5453f;
        float starHash = h - math.floor(h);
        float star = math.pow(starHash, 40.0f);
        float3 stars = new float3(star, star, star) * 1.5f;

        // Composite
        float3 col = bg + glow + lit + stars;

        // Reinhard tonemap + gamma
        col /= (col + new float3(1.0f, 1.0f, 1.0f));
        col = math.pow(col, 0.85f);

        output[new int2((int)id.x, (int)id.y)] = new float4(col, 1.0f);
    }
}

public static class Program
{
    public static void Main(string[] args)
    {
        if (args.Contains("--bench"))
        {
            Benchmark.Run();
            return;
        }

        const int W = 1024;
        const int H = 1024;

        Banner("DivisionCompute - End-to-End Pipeline");

        // ── Stage 0: Device ────────────────────────────────────────────
        Header("STEP 0", "Create D3D11 Device");
        using var ctx = new DivisionComputeContext();
        Console.WriteLine($"  Device   : {ctx.Device.DebugName}");
        Console.WriteLine($"  Feature  : {ctx.Device.FeatureLevel}");
        Console.WriteLine();

        // ── Stage 1: Roslyn translate C# → HLSL ────────────────────────
        Header("STEP 1", "Translate C# shader → HLSL");
        var translationWatch = System.Diagnostics.Stopwatch.StartNew();
        HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(OrbitalShader));
        translationWatch.Stop();
        if (!translation.IsSuccess)
        {
            Console.WriteLine($"  FAILED: {translation.ErrorMessage}");
            return;
        }
        bool usedGeneratedDescriptor = DivisionShaderCompiler.PreferGeneratedDescriptors &&
                                       DivisionShaderDescriptors.TryGet(typeof(OrbitalShader), out _);
        string translationSource = usedGeneratedDescriptor
            ? "generated descriptor (build time)"
            : "Roslyn (runtime)";
        Console.WriteLine($"  Translation    : {translationWatch.Elapsed.TotalMilliseconds:N1} ms via {translationSource}");
        Console.WriteLine($"  Source struct  : {translation.ShaderTypeName}");
        Console.WriteLine($"  Kernels found  : {string.Join(", ", translation.KernelNames)}");
        Console.WriteLine($"  HLSL length    : {translation.HLSLCode!.Length} chars");
        Console.WriteLine();
        Console.WriteLine("  ┌── Generated HLSL ──────────────────────────────────────");
        foreach (string line in translation.HLSLCode.Split('\n'))
            Console.WriteLine($"  │ {line.TrimEnd()}");
        Console.WriteLine("  └────────────────────────────────────────────────────────");
        Console.WriteLine();

        // ── Stage 2: D3DCompile HLSL → DXBC bytecode ───────────────────
        Header("STEP 2", "D3DCompiler compiles HLSL → DXBC bytecode");
        var compileWatch = System.Diagnostics.Stopwatch.StartNew();
        HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation);
        compileWatch.Stop();
        if (!compilation.IsSuccess)
        {
            Console.WriteLine($"  FAILED: {compilation.DebugMessage}");
            return;
        }
        Console.WriteLine($"  Compile time : {compileWatch.Elapsed.TotalMilliseconds:N1} ms");
        Console.WriteLine($"  Entry point  : {translation.KernelNames[0]}");
        Console.WriteLine($"  Target       : cs_5_0 (Compute Shader Model 5.0)");
        Console.WriteLine($"  Bytecode     : {compilation.Bytecode!.Length} bytes");
        Console.WriteLine();
        Console.WriteLine("  First 32 bytes (DXBC container header):");
        Console.Write("    ");
        for (int i = 0; i < Math.Min(32, compilation.Bytecode.Length); i++)
        {
            Console.Write($"{compilation.Bytecode[i]:X2} ");
            if ((i + 1) % 16 == 0 && i != 31) Console.Write("\n    ");
        }
        Console.WriteLine();

        // Quick sanity - DXBC magic is "DXBC" (0x44 0x58 0x42 0x43)
        bool hasMagic = compilation.Bytecode.Length >= 4
            && compilation.Bytecode[0] == 0x44
            && compilation.Bytecode[1] == 0x58
            && compilation.Bytecode[2] == 0x42
            && compilation.Bytecode[3] == 0x43;
        Console.WriteLine($"  DXBC magic   : {(hasMagic ? "✓ found" : "✗ NOT FOUND")}");
        Console.WriteLine();

        // ── Stage 3: Create D3D11 compute shader object ────────────────
        Header("STEP 3", "Create ID3D11ComputeShader + resource layout");
        using var shader = ctx.CreateShader(compilation, typeof(OrbitalShader));
        Console.WriteLine($"  ID3D11ComputeShader created from {compilation.Bytecode.Length} bytes of DXBC");
        Console.WriteLine();
        Console.WriteLine("  Resource layout (field → register slot):");
        foreach (var (name, slot, kind) in DivisionComputeContext.GetResourceLayout(typeof(OrbitalShader)))
        {
            string prefix = kind switch { "UAV" => "u", "SRV" => "t", "CB" => "b", _ => "?" };
            Console.WriteLine($"    [{kind}] {name,-12} → {prefix}{slot}");
        }
        Console.WriteLine();

        // ── Stage 4: Allocate the output texture ───────────────────────
        Header("STEP 4", $"Allocate RWTexture2D<float4> {W}×{H}");
        using var output = ctx.CreateRWTexture2D<float4>(W, H);
        Console.WriteLine($"  Format       : {output.Format}");
        Console.WriteLine($"  Dimensions   : {output.Width} × {output.Height}");
        Console.WriteLine($"  UAV handle   : {output.Uav.NativePointer:X}");
        Console.WriteLine($"  SRV handle   : {output.Srv.NativePointer:X}");
        Console.WriteLine();

        // ── Stage 5: Bind + Dispatch ───────────────────────────────────
        Header("STEP 5", "Bind resources and dispatch");
        shader.SetRWTexture2D("output", output);
        Console.WriteLine("  Bound u0 ← output.Uav");
        Console.WriteLine();

        int kernel = shader.FindKernel("Execute");
        uint gx = (uint)((W + 7) / 8);
        uint gy = (uint)((H + 7) / 8);
        Console.WriteLine($"  Kernel index       : {kernel}");
        Console.WriteLine($"  Threads per group  : 8 × 8 × 1");
        Console.WriteLine($"  Group count        : {gx} × {gy} × 1");
        Console.WriteLine($"  Total threads      : {gx * 8} × {gy * 8} × 1 = {gx * 8 * gy * 8} pixels");
        Console.WriteLine();

        shader.Dispatch(kernel, gx, gy, 1);
        Console.WriteLine();

        // ── Stage 6: Read back ─────────────────────────────────────────
        Header("STEP 6", "Copy GPU texture → staging → CPU float4[]");
        float4[] pixels = output.GetData(ctx.Context);
        Console.WriteLine($"  Read {pixels.Length} pixels ({pixels.Length * 16} bytes)");
        Console.WriteLine();

        Console.WriteLine("  Sample pixels:");
        Console.WriteLine($"    [{0,3}, {0,3}]   = {pixels[0]}");
        Console.WriteLine($"    [{128,3}, {128,3}] = {pixels[128 * W + 128]}");
        Console.WriteLine($"    [{255,3}, {255,3}] = {pixels[255 * W + 255]}");
        Console.WriteLine();

        // ── Stage 7: Emit image ────────────────────────────────────────
        Header("STEP 7", "Write PPM for visual verification");
        string outputPath = Path.Combine(AppContext.BaseDirectory, "output.ppm");
        WritePpm(outputPath, pixels, W, H);
        Console.WriteLine($"  Wrote {outputPath} - open it to see the gradient.");
        Console.WriteLine();

        RunTexture2DTest(ctx);
        RunTexture3DTest(ctx);
        RunStructuredBufferTests(ctx);
        RunStructuredBufferValidationTests(ctx);
        RunStaleBindingTest(ctx);
        RunMultiKernelTest(ctx);
        RunGeneratedDescriptorTests(ctx);
        RunCompilerPipelineTests(ctx);

        Banner(_failed == 0 ? "Pipeline complete ✓" : "Pipeline complete - failures above");
        Console.WriteLine($"  {_passed} checks passed, {_failed} failed (exit code {Environment.ExitCode}).");
    }

    private static void RunTexture2DTest(DivisionComputeContext ctx)
    {
        Banner("Texture2D Round Trip");

        try
        {
            HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(Texture2DTestShader));
            if (!Check(translation.IsSuccess, translation.IsSuccess ? "translated HLSL" : $"translate: {translation.ErrorMessage ?? "unknown error"}"))
                return;

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation);
            if (!Check(compilation.IsSuccess, compilation.IsSuccess ? "compiled HLSL" : $"compile: {compilation.DebugMessage}"))
                return;

            using var shader = ctx.CreateShader(compilation, typeof(Texture2DTestShader));

            const int W = 4;
            const int H = 4;
            using var input = ctx.CreateTexture2D<float4>(W, H);
            using var output = ctx.CreateRWTexture2D<float4>(W, H);

            Check(input.Format == Format.R32G32B32A32_Float, $"input format is {input.Format}");
            Check(output.Format == Format.R32G32B32A32_Float, $"output format is {output.Format}");
            Check(input.Width == W && input.Height == H, "input dimensions match");
            Check(output.Uav is not null && output.Srv is not null, "RW texture has UAV and SRV views");

            var data = new float4[W * H];
            for (int i = 0; i < data.Length; i++)
                data[i] = new float4(i, i + 1, i + 2, i + 3);

            input.SetData(ctx.Context, data);
            Check(Float4ArraysEqual(input.GetData(ctx.Context), data), "Texture2D upload/readback round trip");

            shader.SetTexture2D("input", input);
            shader.SetRWTexture2D("output", output);

            int kernel = shader.FindKernel("Execute");
            if (!Check(kernel >= 0, "kernel 'Execute' found"))
                return;

            shader.Dispatch(kernel, 1, 1, 1);
            float4[] result = output.GetData(ctx.Context);

            bool mappingOk = result.Length == data.Length;
            for (int y = 0; y < H && mappingOk; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int sourceIndex = y + x * W;
                    int outputIndex = y * W + x;
                    float4 expected = new(
                        data[sourceIndex].x + 1.0f,
                        data[sourceIndex].y + 2.0f,
                        data[sourceIndex].z + 3.0f,
                        data[sourceIndex].w + 4.0f);

                    if (!Float4Equal(result[outputIndex], expected))
                    {
                        mappingOk = false;
                        break;
                    }
                }
            }

            Check(mappingOk, "Texture2D transpose read/write mapping");
        }
        catch (Exception ex)
        {
            Check(false, $"Texture2D test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunTexture3DTest(DivisionComputeContext ctx)
    {
        Banner("Texture3D Round Trip");

        try
        {
            HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(Texture3DTestShader));
            if (!Check(translation.IsSuccess, translation.IsSuccess ? "translated HLSL" : $"translate: {translation.ErrorMessage ?? "unknown error"}"))
                return;

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation);
            if (!Check(compilation.IsSuccess, compilation.IsSuccess ? "compiled HLSL" : $"compile: {compilation.DebugMessage}"))
                return;

            using var shader = ctx.CreateShader(compilation, typeof(Texture3DTestShader));

            const int W = 4;
            const int H = 4;
            const int D = 4;
            using var input = ctx.CreateTexture3D<float4>(W, H, D);
            using var output = ctx.CreateRWTexture3D<float4>(W, H, D);

            Check(input.Format == Format.R32G32B32A32_Float, $"input format is {input.Format}");
            Check(output.Format == Format.R32G32B32A32_Float, $"output format is {output.Format}");
            Check(input.Width == W && input.Height == H && input.Depth == D, "input dimensions match");
            Check(output.Uav is not null && output.Srv is not null, "RW 3D texture has UAV and SRV views");

            var data = new float4[W * H * D];
            for (int i = 0; i < data.Length; i++)
                data[i] = new float4(i, i + 1, i + 2, i + 3);

            input.SetData(ctx.Context, data);
            Check(Float4ArraysEqual(input.GetData(ctx.Context), data), "Texture3D upload/readback round trip");

            shader.SetTexture3D("input", input);
            shader.SetRWTexture3D("output", output);

            int kernel = shader.FindKernel("Execute");
            if (!Check(kernel >= 0, "kernel 'Execute' found"))
                return;

            shader.Dispatch(kernel, 1, 1, 1);
            float4[] result = output.GetData(ctx.Context);

            bool mappingOk = result.Length == data.Length;
            for (int z = 0; z < D && mappingOk; z++)
            {
                for (int y = 0; y < H && mappingOk; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        int sourceIndex = z + y * W + x * W * H;
                        int outputIndex = x + y * W + z * W * H;
                        float4 expected = new(
                            data[sourceIndex].x + 1.0f,
                            data[sourceIndex].y + 2.0f,
                            data[sourceIndex].z + 3.0f,
                            data[sourceIndex].w + 4.0f);

                        if (!Float4Equal(result[outputIndex], expected))
                        {
                            mappingOk = false;
                            break;
                        }
                    }
                }
            }

            Check(mappingOk, "Texture3D transpose read/write mapping");
        }
        catch (Exception ex)
        {
            Check(false, $"Texture3D test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool Float4ArraysEqual(float4[] a, float4[] b)
    {
        if (a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
            if (!Float4Equal(a[i], b[i]))
                return false;

        return true;
    }

    private static bool Float4Equal(float4 a, float4 b)
        => NearlyEqual(a.x, b.x) &&
           NearlyEqual(a.y, b.y) &&
           NearlyEqual(a.z, b.z) &&
           NearlyEqual(a.w, b.w);

    private static void RunStructuredBufferTests(DivisionComputeContext ctx)
    {
        Banner("Structured Buffer Round Trip");

        try
        {
            HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(StructuredBufferTestShader));
            if (!Check(translation.IsSuccess, translation.IsSuccess ? "translated HLSL" : $"translate: {translation.ErrorMessage ?? "unknown error"}"))
                return;

            Console.WriteLine("  Generated HLSL:");
            foreach (string line in translation.HLSLCode!.Split('\n'))
                Console.WriteLine($"  │ {line.TrimEnd()}");
            Console.WriteLine();

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation);
            if (!Check(compilation.IsSuccess, compilation.IsSuccess ? "compiled HLSL" : $"compile: {compilation.DebugMessage}"))
                return;

            Check(compilation.KernelBytecodes.Count == 1, "one kernel bytecode compiled");

            using var shader = ctx.CreateShader(compilation, typeof(StructuredBufferTestShader));

            var layout = DivisionComputeContext.GetResourceLayout(typeof(StructuredBufferTestShader)).ToArray();
            Check(layout.Length == 3, $"resource layout has 3 entries (actual {layout.Length})");
            Check(layout.Length > 0 && layout[0] == ("input", 0u, "SRV"), "input is bound as SRV t0");
            Check(layout.Length > 1 && layout[1] == ("output", 0u, "UAV"), "output is bound as UAV u0");
            Check(layout.Length > 2 && layout[2] == ("results", 1u, "UAV"), "results is bound as UAV u1");

            var objects = new[]
            {
                new SDFObjectDTO
                {
                    position = new float3(1.0f, 2.0f, 3.0f),
                    radius = 0.5f,
                    materialId = 2,
                    material = new SDFMaterialDTO
                    {
                        albedo = new float4(0.1f, 0.2f, 0.3f, 1.0f),
                        roughness = 0.8f,
                    },
                },
                new SDFObjectDTO
                {
                    position = new float3(-4.0f, 5.0f, 6.0f),
                    radius = 1.25f,
                    materialId = 7,
                    material = new SDFMaterialDTO
                    {
                        albedo = new float4(0.4f, 0.5f, 0.6f, 1.0f),
                        roughness = 0.6f,
                    },
                },
                new SDFObjectDTO
                {
                    position = new float3(7.0f, -8.0f, 9.0f),
                    radius = 3.0f,
                    materialId = 11,
                    material = new SDFMaterialDTO
                    {
                        albedo = new float4(0.7f, 0.8f, 0.9f, 1.0f),
                        roughness = 0.4f,
                    },
                },
            };

            using var input = ctx.CreateStructuredBuffer(objects);
            using var output = ctx.CreateRWStructuredBuffer(objects);
            using var results = ctx.CreateRWStructuredBuffer<float4>(objects.Length);

            Console.WriteLine($"  DTO stride: {input.Stride} bytes; count: {input.Count}");
            Console.WriteLine($"  Buffer bytes: {input.SizeInBytes}");

            try
            {
                shader.SetSrv("output", input.Srv);
                Check(false, "binding a UAV field through SetSrv is rejected");
            }
            catch (ArgumentException)
            {
                Check(true, "binding a UAV field through SetSrv is rejected");
            }

            try
            {
                shader.SetStructuredBuffer("missing", input);
                Check(false, "unknown field name is rejected");
            }
            catch (ArgumentException)
            {
                Check(true, "unknown field name is rejected");
            }

            shader.SetStructuredBuffer("input", input);
            shader.SetRWStructuredBuffer("output", output);
            shader.SetRWStructuredBuffer("results", results);

            int kernel = shader.FindKernel("Execute");
            if (!Check(kernel >= 0, "kernel 'Execute' found"))
                return;

            shader.Dispatch(kernel, 1, 1, 1);

            SDFObjectDTO[] outputData = output.GetData(ctx.Context);
            float4[] resultData = results.GetData(ctx.Context);

            Check(outputData.Length == objects.Length, "output element count matches input");
            Check(resultData.Length == objects.Length, "results element count matches input");

            bool allCorrect = true;
            for (int i = 0; i < objects.Length; i++)
            {
                float3 expectedPosition = objects[i].position + new float3(1.0f, 2.0f, 3.0f);
                float expectedRadius = objects[i].radius * 2.0f;
                int expectedMaterial = objects[i].materialId + 10;
                float expectedRoughness = objects[i].material.roughness * 0.5f;

                SDFObjectDTO actual = outputData[i];
                bool positionOk = NearlyEqual(actual.position.x, expectedPosition.x) &&
                                  NearlyEqual(actual.position.y, expectedPosition.y) &&
                                  NearlyEqual(actual.position.z, expectedPosition.z);
                bool radiusOk = NearlyEqual(actual.radius, expectedRadius);
                bool materialOk = actual.materialId == expectedMaterial;
                bool roughnessOk = NearlyEqual(actual.material.roughness, expectedRoughness);
                bool albedoOk = NearlyEqual(actual.material.albedo.x, 0.25f) &&
                                NearlyEqual(actual.material.albedo.y, 0.5f) &&
                                NearlyEqual(actual.material.albedo.z, 0.75f) &&
                                NearlyEqual(actual.material.albedo.w, 1.0f);

                bool resultOk = NearlyEqual(resultData[i].x, expectedPosition.x) &&
                                NearlyEqual(resultData[i].y, expectedPosition.y) &&
                                NearlyEqual(resultData[i].z, expectedPosition.z) &&
                                NearlyEqual(resultData[i].w, expectedRoughness);

                bool itemOk = positionOk && radiusOk && materialOk && roughnessOk && albedoOk && resultOk;
                allCorrect &= itemOk;

                Check(itemOk,
                    $"element {i}: pos=({actual.position.x}, {actual.position.y}, {actual.position.z}) " +
                    $"radius={actual.radius} material={actual.materialId} " +
                    $"roughness={actual.material.roughness} albedo={actual.material.albedo}; " +
                    $"result={resultData[i]}");
            }

            Check(allCorrect, "all structured-buffer elements round-tripped correctly");

            var updated = new SDFObjectDTO
            {
                position = new float3(10.0f, 20.0f, 30.0f),
                radius = 4.0f,
                materialId = 1,
                material = new SDFMaterialDTO
                {
                    albedo = new float4(0.0f, 0.0f, 0.0f, 1.0f),
                    roughness = 0.2f,
                },
            };

            input.SetData(ctx.Context, [updated]);
            shader.Dispatch(kernel, 1, 1, 1);

            SDFObjectDTO updatedActual = output.GetData(ctx.Context)[0];
            float3 updatedExpectedPosition = updated.position + new float3(1.0f, 2.0f, 3.0f);
            bool updateOk =
                NearlyEqual(updatedActual.position.x, updatedExpectedPosition.x) &&
                NearlyEqual(updatedActual.position.y, updatedExpectedPosition.y) &&
                NearlyEqual(updatedActual.position.z, updatedExpectedPosition.z) &&
                NearlyEqual(updatedActual.radius, updated.radius * 2.0f) &&
                updatedActual.materialId == updated.materialId + 10 &&
                NearlyEqual(updatedActual.material.roughness, updated.material.roughness * 0.5f);

            Check(updateOk, "StructuredBuffer.SetData is visible on the next dispatch");
        }
        catch (Exception ex)
        {
            Check(false, $"structured-buffer test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunStructuredBufferValidationTests(DivisionComputeContext ctx)
    {
        Banner("Structured Buffer Validation");

        try
        {
            HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(InvalidStructuredBufferShader));
            Check(!translation.IsSuccess, "bool element type is rejected during translation");
            Check(
                translation.ErrorMessage?.Contains("bool", StringComparison.OrdinalIgnoreCase) == true,
                $"diagnostic mentions the bool layout mismatch: {translation.ErrorMessage ?? "no message"}");
        }
        catch (Exception ex)
        {
            Check(false, $"validation test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunStaleBindingTest(DivisionComputeContext ctx)
    {
        Banner("Stale Binding Isolation");

        try
        {
            using var shaderA = ctx.CompileShader(typeof(StaleBindingShaderA));
            using var shaderB = ctx.CompileShader(typeof(StaleBindingShaderB));
            using var sourceA = ctx.CreateStructuredBuffer([42]);
            using var sourceB = ctx.CreateStructuredBuffer([7]);
            using var result = ctx.CreateRWStructuredBuffer<int>(1);

            shaderA.SetStructuredBuffer("source", sourceA);
            shaderA.SetRWStructuredBuffer("result", result);
            shaderA.Dispatch(shaderA.FindKernel("Execute"), 1, 1, 1);
            int first = result.GetData(ctx.Context)[0];
            Check(first == 42, $"shader A read {first}; expected 42");

            // B has never bound source. Its dispatch must clear t0 rather than
            // reuse the resource left behind by A.
            shaderB.SetRWStructuredBuffer("result", result);
            shaderB.Dispatch(shaderB.FindKernel("Execute"), 1, 1, 1);
            int second = result.GetData(ctx.Context)[0];
            Check(second == 0, $"shader B read {second} from an unbound source; expected 0");

            shaderB.SetStructuredBuffer("source", sourceB);
            shaderB.Dispatch(shaderB.FindKernel("Execute"), 1, 1, 1);
            int third = result.GetData(ctx.Context)[0];
            Check(third == 7, $"shader B read {third} after binding its source; expected 7");
        }
        catch (Exception ex)
        {
            Check(false, $"stale-binding test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunMultiKernelTest(DivisionComputeContext ctx)
    {
        Banner("Multi-Kernel Dispatch");

        try
        {
            HLSLTranslationResult translation = ctx.Compiler.TranslateShader(typeof(MultiKernelTestShader));
            if (!Check(translation.IsSuccess, translation.IsSuccess ? "translated HLSL" : $"translate: {translation.ErrorMessage ?? "unknown error"}"))
                return;

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation);
            if (!Check(compilation.IsSuccess, compilation.IsSuccess ? "compiled HLSL" : $"compile: {compilation.DebugMessage}"))
                return;

            Check(compilation.KernelBytecodes.Count == 2,
                $"two kernel bytecodes compiled (actual {compilation.KernelBytecodes.Count})");

            using var shader = ctx.CreateShader(compilation, typeof(MultiKernelTestShader));
            using var values = ctx.CreateRWStructuredBuffer<int>(1);

            shader.SetRWStructuredBuffer("values", values);

            int setKernel = shader.FindKernel("SetValue");
            int addKernel = shader.FindKernel("AddValue");
            if (!Check(setKernel >= 0 && addKernel >= 0, "both kernels found"))
                return;

            shader.Dispatch(setKernel, 1, 1, 1);
            int first = values.GetData(ctx.Context)[0];
            Check(first == 11, $"SetValue wrote {first}; expected 11");

            shader.Dispatch(addKernel, 1, 1, 1);
            int second = values.GetData(ctx.Context)[0];
            Check(second == 12, $"AddValue wrote {second}; expected 12");
        }
        catch (Exception ex)
        {
            Check(false, $"multi-kernel test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void RunGeneratedDescriptorTests(DivisionComputeContext ctx)
    {
        Banner("Build-time Shader Descriptors");

        // The generator is optional by design; a host that cannot load it (older
        // compiler service, analyzers disabled) falls back to runtime translation.
        if (DivisionShaderDescriptors.Count == 0)
        {
            Console.WriteLine("  (skipped: no generated descriptors - the source generator is not active in this build)");
            return;
        }

        Check(true, $"source generator registered {DivisionShaderDescriptors.Count} shader descriptor(s)");

        Type[] shaderTypes =
        [
            typeof(OrbitalShader),
            typeof(Texture2DTestShader),
            typeof(Texture3DTestShader),
            typeof(StructuredBufferTestShader),
            typeof(MultiKernelTestShader),
            typeof(UniformTestShader),
        ];

        foreach (Type shaderType in shaderTypes)
        {
            if (!DivisionShaderDescriptors.TryGet(shaderType, out DivisionShaderDescriptor? descriptor))
            {
                Check(false, $"{shaderType.Name}: descriptor was generated at build time");
                continue;
            }

            (string name, uint slot, string kind)[] expected =
                DivisionComputeContext.GetResourceLayout(shaderType).ToArray();

            (string name, uint slot, string kind)[] actual =
            [
                .. descriptor!.Resources.Select(resource => (
                    resource.Name,
                    resource.Slot,
                    resource.Kind == DivisionResourceKind.Uav ? "UAV" : "SRV"))
            ];

            Check(expected.SequenceEqual(actual),
                $"{shaderType.Name}: generated resource layout matches reflection ({actual.Length} binding(s))");
            Check(descriptor.KernelNames.Count > 0,
                $"{shaderType.Name}: {descriptor.KernelNames.Count} kernel(s) baked into the descriptor");

            // The symbol-based uniform layout baked by the generator must match the
            // reflection-based layout the runtime uses when it translates at runtime.
            ShaderUniformLayout runtimeLayout = ShaderUniformLayout.For(shaderType);
            (string name, UniformKind kind, int size, int offset)[] expectedUniforms =
                [.. runtimeLayout.Fields.Select(field => (field.Name, field.Kind, field.Size, field.Offset))];
            (string name, UniformKind kind, int size, int offset)[] actualUniforms =
                [.. descriptor.Uniforms.Select(uniform => (uniform.Name, uniform.Kind, uniform.Size, uniform.Offset))];

            Check(expectedUniforms.SequenceEqual(actualUniforms) &&
                  runtimeLayout.ByteSize == descriptor.UniformByteSize,
                $"{shaderType.Name}: generated uniform layout matches reflection ({actualUniforms.Length} field(s), " +
                $"{runtimeLayout.ByteSize} bytes)");
        }

        // End-to-end: compile from the descriptor, then drive the constant buffer it
        // described. This is the case where a wrong packed offset would be visible.
        try
        {
            using var shader = ctx.CompileShader(typeof(UniformTestShader));

            Check(DivisionShaderDescriptors.TryGet(typeof(UniformTestShader), out _),
                "UniformTestShader was compiled from the generated descriptor");
            Check(string.Join(",", shader.UniformNames) == "scale,tint,mode",
                $"uniform names come from the descriptor: {string.Join(",", shader.UniformNames)}");

            using var output = ctx.CreateRWStructuredBuffer<float4>(1);
            shader.SetRWStructuredBuffer("output", output);
            shader.SetFloat("scale", 2.0f);
            shader.SetVector("tint", new float3(0.5f, 1.0f, 2.0f));
            shader.SetInt("mode", 3);

            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
            float4 value = output.GetData(ctx.Context)[0];

            Check(NearlyEqual(value.x, 1.0f) &&
                  NearlyEqual(value.y, 2.0f) &&
                  NearlyEqual(value.z, 4.0f) &&
                  NearlyEqual(value.w, 3.0f),
                $"packed uniform buffer round trip: {value}");
        }
        catch (Exception ex)
        {
            Check(false, $"generated-descriptor test threw {ex.GetType().Name}: {ex.Message}");
        }

        // The runtime translator must still work end to end: force it, then drive the
        // same shader through the reflection-based layouts.
        try
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = false;

            using var shader = ctx.CompileShader(typeof(UniformTestShader));
            Check(true, "runtime translation fallback compiled UniformTestShader");

            using var output = ctx.CreateRWStructuredBuffer<float4>(1);
            shader.SetRWStructuredBuffer("output", output);
            shader.SetFloat("scale", 3.0f);
            shader.SetVector("tint", new float3(1.0f, 1.0f, 1.0f));
            shader.SetInt("mode", 5);

            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
            float4 value = output.GetData(ctx.Context)[0];

            Check(NearlyEqual(value.x, 3.0f) &&
                  NearlyEqual(value.y, 3.0f) &&
                  NearlyEqual(value.z, 3.0f) &&
                  NearlyEqual(value.w, 5.0f),
                $"runtime-translated shader dispatches with reflection layouts: {value}");
        }
        catch (Exception ex)
        {
            Check(false, $"runtime translation fallback threw {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = true;
        }
    }

    private static void RunCompilerPipelineTests(DivisionComputeContext ctx)
    {
        Banner("Compiler Pipeline Invariants");

        Type[] generatedTypes =
            [.. DivisionShaderDescriptors.RegisteredTypes.OrderBy(type => type.Name, StringComparer.Ordinal)];

        bool hasGeneratedShaders = generatedTypes.Length > 0;
        if (hasGeneratedShaders)
        {
            Check(generatedTypes.Length >= 16,
                $"registry exposes {generatedTypes.Length} generated shader types");
        }
        else
        {
            Console.WriteLine("  (skipped generated-descriptor checks: the source generator is not active in this build)");
        }

        // Every generated descriptor must agree with the reflection-based layouts the
        // runtime builds when no descriptor is used.
        int resourceMismatches = 0;
        int uniformMismatches = 0;

        foreach (Type shaderType in generatedTypes)
        {
            if (!DivisionShaderDescriptors.TryGet(shaderType, out DivisionShaderDescriptor? descriptor))
            {
                resourceMismatches++;
                continue;
            }

            (string name, uint slot, string kind)[] expectedResources =
                [.. DivisionComputeContext.GetResourceLayout(shaderType)];
            (string name, uint slot, string kind)[] actualResources =
            [
                .. descriptor!.Resources.Select(resource => (
                    resource.Name,
                    resource.Slot,
                    resource.Kind == DivisionResourceKind.Uav ? "UAV" : "SRV"))
            ];

            if (!expectedResources.SequenceEqual(actualResources))
            {
                resourceMismatches++;
                Console.WriteLine($"    resource layout mismatch: {shaderType.Name}");
            }

            ShaderUniformLayout runtimeLayout = ShaderUniformLayout.For(shaderType);
            (string name, UniformKind kind, int size, int offset)[] expectedUniforms =
                [.. runtimeLayout.Fields.Select(field => (field.Name, field.Kind, field.Size, field.Offset))];
            (string name, UniformKind kind, int size, int offset)[] actualUniforms =
                [.. descriptor.Uniforms.Select(uniform => (uniform.Name, uniform.Kind, uniform.Size, uniform.Offset))];

            if (!expectedUniforms.SequenceEqual(actualUniforms) ||
                runtimeLayout.ByteSize != descriptor.UniformByteSize)
            {
                uniformMismatches++;
                Console.WriteLine($"    uniform layout mismatch: {shaderType.Name}");
            }
        }

        if (hasGeneratedShaders)
        {
            Check(resourceMismatches == 0,
                $"all {generatedTypes.Length} generated resource layouts match reflection");
            Check(uniformMismatches == 0,
                $"all {generatedTypes.Length} generated uniform layouts match reflection");
        }

        // Generated HLSL must be identical to what the runtime translator produces,
        // and the kernel lists must agree, for every generated shader.
        int hlslMismatches = 0;
        int kernelMismatches = 0;
        int translated = 0;

        DivisionShaderCompiler.PreferGeneratedDescriptors = false;
        try
        {
            var compiler = new DivisionShaderCompiler();
            foreach (Type shaderType in generatedTypes)
            {
                if (!DivisionShaderDescriptors.TryGet(shaderType, out DivisionShaderDescriptor? descriptor))
                    continue;

                HLSLTranslationResult runtimeTranslation = compiler.TranslateShader(shaderType);
                if (!runtimeTranslation.IsSuccess)
                {
                    hlslMismatches++;
                    Console.WriteLine($"    runtime translation failed for {shaderType.Name}: {runtimeTranslation.ErrorMessage}");
                    continue;
                }

                translated++;
                if (!string.Equals(descriptor!.HlslCode, runtimeTranslation.HLSLCode, StringComparison.Ordinal))
                {
                    hlslMismatches++;
                    Console.WriteLine($"    HLSL mismatch: {shaderType.Name}");
                }

                if (!descriptor.KernelNames.SequenceEqual(runtimeTranslation.KernelNames))
                {
                    kernelMismatches++;
                    Console.WriteLine($"    kernel mismatch: {shaderType.Name}");
                }
            }
        }
        finally
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = true;
        }

        if (hasGeneratedShaders)
        {
            Check(translated == generatedTypes.Length,
                $"runtime-translated all {translated} generated shaders");
            Check(hlslMismatches == 0,
                "generated HLSL is byte-identical to runtime-translated HLSL");
            Check(kernelMismatches == 0,
                "generated kernel lists match runtime kernel discovery");
        }

        // Determinism, batch equivalence, and the shared-compilation switch. The
        // bytecode cache is disabled so every CompileHLSL call really compiles.
        string? previousCache = DivisionShaderCompiler.CacheDirectory;
        DivisionShaderCompiler.CacheDirectory = null;
        DivisionShaderCompiler.PreferGeneratedDescriptors = false;

        try
        {
            var compiler = new DivisionShaderCompiler();
            Type probe = typeof(OrbitalShader);

            HLSLTranslationResult first = compiler.TranslateShader(probe);
            HLSLTranslationResult second = compiler.TranslateShader(probe);
            Check(first.IsSuccess && second.IsSuccess &&
                  string.Equals(first.HLSLCode, second.HLSLCode, StringComparison.Ordinal),
                "runtime translation is deterministic");

            HLSLCompilationResult firstCompile = DivisionShaderCompiler.CompileHLSL(first);
            HLSLCompilationResult secondCompile = DivisionShaderCompiler.CompileHLSL(second);
            Check(firstCompile.IsSuccess && secondCompile.IsSuccess &&
                  firstCompile.Bytecode!.SequenceEqual(secondCompile.Bytecode!),
                "D3DCompile is deterministic for identical HLSL");

            // The batch path is exercised with real shaders whether or not the
            // generator ran.
            Type[] batchTypes = hasGeneratedShaders
                ? [.. generatedTypes.Take(8)]
                : [typeof(OrbitalShader), typeof(UniformTestShader), typeof(MultiKernelTestShader)];
            IReadOnlyList<HLSLTranslationResult> batchTranslations = compiler.TranslateShaders(batchTypes);

            bool translationsMatch = batchTranslations.Count == batchTypes.Length;
            for (int i = 0; i < batchTypes.Length && translationsMatch; i++)
            {
                HLSLTranslationResult single = compiler.TranslateShader(batchTypes[i]);
                translationsMatch = single.IsSuccess &&
                                    string.Equals(single.HLSLCode, batchTranslations[i].HLSLCode, StringComparison.Ordinal);
            }

            Check(translationsMatch,
                $"TranslateShaders matches TranslateShader for {batchTypes.Length} shaders");

            IReadOnlyList<HLSLCompilationResult> batchCompilations = compiler.CompileShaders(batchTypes);

            bool bytecodesMatch = batchCompilations.Count == batchTypes.Length;
            for (int i = 0; i < batchTypes.Length && bytecodesMatch; i++)
            {
                HLSLCompilationResult single = DivisionShaderCompiler.CompileHLSL(compiler.TranslateShader(batchTypes[i]));
                bytecodesMatch = single.IsSuccess &&
                                 batchCompilations[i].IsSuccess &&
                                 single.Bytecode!.SequenceEqual(batchCompilations[i].Bytecode!);
            }

            Check(bytecodesMatch,
                $"CompileShaders matches sequential CompileHLSL for {batchTypes.Length} shaders");

            // UseSharedCompilation=false is the documented escape hatch; it must not
            // change the generated HLSL.
            string? sharedHlsl = compiler.TranslateShader(probe).HLSLCode;
            DivisionShaderCompiler.UseSharedCompilation = false;
            try
            {
                string? perShaderHlsl = new DivisionShaderCompiler().TranslateShader(probe).HLSLCode;
                Check(string.Equals(sharedHlsl, perShaderHlsl, StringComparison.Ordinal),
                    "per-shader compilation produces identical HLSL");
            }
            finally
            {
                DivisionShaderCompiler.UseSharedCompilation = true;
            }
        }
        finally
        {
            DivisionShaderCompiler.CacheDirectory = previousCache;
            DivisionShaderCompiler.PreferGeneratedDescriptors = true;
        }

        // Constant-buffer packing: the documented D3D rule says a float3 followed by
        // a float2 stays inside its register, bool is 32-bit on the GPU, and an enum
        // is its underlying type. Verify the offsets the descriptor baked in, then
        // verify the values the GPU actually reads back.
        try
        {
            (string name, int offset, int size)[] expectedPacking =
            [
                ("a", 0, 4),
                ("gap", 4, 4),
                ("b", 16, 12),
                ("c", 32, 8),
                ("d", 40, 4),
                ("flag", 44, 4),
                ("mode", 48, 4),
                ("kind", 52, 4),
            ];

            if (DivisionShaderDescriptors.TryGet(typeof(UniformLayoutTestShader), out DivisionShaderDescriptor? packing))
            {
                (string name, int offset, int size)[] actualPacking =
                    [.. packing!.Uniforms.Select(uniform => (uniform.Name, uniform.Offset, uniform.Size))];

                Check(expectedPacking.SequenceEqual(actualPacking) && packing.UniformByteSize == 64,
                    $"descriptor constant-buffer layout is packed per D3D rules ({packing.UniformByteSize} bytes)");
            }
            else
            {
                Console.WriteLine("  (skipped descriptor packing check: the source generator is not active in this build)");
            }

            ShaderUniformLayout reflectionLayout = ShaderUniformLayout.For(typeof(UniformLayoutTestShader));
            Check(reflectionLayout.ByteSize == 64 &&
                  reflectionLayout.Fields.Select(field => (field.Name, field.Offset, field.Size)).SequenceEqual(expectedPacking),
                "reflection constant-buffer layout matches the D3D packing rules");

            using var shader = ctx.CompileShader(typeof(UniformLayoutTestShader));

            using var output = ctx.CreateRWStructuredBuffer<float4>(2);
            shader.SetRWStructuredBuffer("output", output);
            shader.SetFloat("a", 1.0f);
            shader.SetFloat("gap", 0.0f);
            shader.SetVector("b", new float3(2.0f, 3.0f, 4.0f));
            shader.SetVector("c", new float2(5.0f, 6.0f));
            shader.SetUInt("d", 7u);
            shader.SetBool("flag", true);
            shader.SetInt("mode", 8);
            shader.SetInt("kind", 2);

            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);
            float4[] values = output.GetData(ctx.Context);

            Check(NearlyEqual(values[0].x, 3.0f) &&
                  NearlyEqual(values[0].y, 7.0f) &&
                  NearlyEqual(values[0].z, 11.0f) &&
                  NearlyEqual(values[0].w, 15.0f),
                $"packed uniform values 0: {values[0]}");
            Check(NearlyEqual(values[1].x, 1.0f) &&
                  NearlyEqual(values[1].y, 2.0f),
                $"packed bool/enum uniforms: {values[1]}");
        }
        catch (Exception ex)
        {
            Check(false, $"uniform packing test threw {ex.GetType().Name}: {ex.Message}");
        }

        // A valid shader with no descriptor must still compile and run through the
        // runtime translator, with reflection-built layouts.
        try
        {
            Check(!DivisionShaderDescriptors.TryGet(typeof(RuntimeOnlyShader), out _),
                "RuntimeOnlyShader has no generated descriptor");

            using var shader = ctx.CompileShader(typeof(RuntimeOnlyShader));
            using var output = ctx.CreateRWStructuredBuffer<float>(1);
            shader.SetRWStructuredBuffer("output", output);
            shader.SetFloat("value", 21.0f);
            shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

            Check(NearlyEqual(output.GetData(ctx.Context)[0], 42.0f),
                "runtime-only shader compiles and dispatches through Roslyn");
        }
        catch (Exception ex)
        {
            Check(false, $"runtime-only shader test threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static int _passed;
    private static int _failed;

    private static bool Check(bool condition, string message)
    {
        Console.ForegroundColor = condition ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine($"  [{(condition ? "PASS" : "FAIL")}] {message}");
        Console.ResetColor();

        if (condition)
            _passed++;
        else
        {
            _failed++;
            Environment.ExitCode = 1;
        }

        return condition;
    }

    private static bool NearlyEqual(float a, float b) => MathF.Abs(a - b) <= 1e-5f;

    private static void Banner(string text)
    {
        string bar = new string('═', text.Length + 6);
        Console.WriteLine();
        Console.WriteLine($"╔{bar}╗");
        Console.WriteLine($"║   {text}   ║");
        Console.WriteLine($"╚{bar}╝");
        Console.WriteLine();
    }

    private static void Header(string step, string text)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"═══ {step}: {text} " + new string('═', Math.Max(0, 60 - text.Length)));
        Console.ResetColor();
    }

    private static void WritePpm(string path, float4[] pixels, int w, int h)
    {
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n"));
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var p = pixels[y * w + x];
                bw.Write((byte)Math.Clamp(p.x * 255f, 0, 255));
                bw.Write((byte)Math.Clamp(p.y * 255f, 0, 255));
                bw.Write((byte)Math.Clamp(p.z * 255f, 0, 255));
            }
    }
}
