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
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DivisionCompute.Tests;

internal static class AtomicsTests
{
    [Test("Atomics")]
    public static void Atomics_IntAddContention(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 262144;
        const int groupSize = 256;
        using RWStructuredBuffer<int> counters = context.CreateRWStructuredBuffer<int>(2);
        using RWStructuredBuffer<int> returns = context.CreateRWStructuredBuffer<int>(threads);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsIntAddShader));

        shader.SetRWStructuredBuffer("counters", counters);
        shader.SetRWStructuredBuffer("returns", returns);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / groupSize), 1, 1);

        int[] counterData = counters.GetData();
        int[] returnData = returns.GetData();
        Check.Equal(threads, counterData[0], "AddReturn total");
        Check.Equal(threads, counterData[1], "Add total");
        CheckIntPermutation(returnData, 0, threads, "AddReturn history");
    }

    [Test("Atomics")]
    public static void Atomics_IntMinMaxContention(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 262144;
        const int groupSize = 256;
        int[] initial = [int.MaxValue, int.MinValue, 0, 0, 12345, -12345];
        using RWStructuredBuffer<int> state = context.CreateRWStructuredBuffer<int>(initial);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsIntMinMaxShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / groupSize), 1, 1);

        int expectedMin = int.MaxValue;
        int expectedMax = int.MinValue;
        for (int i = 0; i < threads; i++)
        {
            int value = (int)(unchecked((uint)i * 2654435761u) % 2000001u) - 1000000;
            expectedMin = Math.Min(expectedMin, value);
            expectedMax = Math.Max(expectedMax, value);
        }

        int[] actual = state.GetData();
        Check.Equal(expectedMin, actual[0], "Min accumulator");
        Check.Equal(expectedMax, actual[1], "Max accumulator");
        Check.Equal(int.MinValue, actual[2], "Min of int.MinValue");
        Check.Equal(int.MaxValue, actual[3], "Max of int.MaxValue");
        Check.Equal(12345, actual[4], "Min must not replace a smaller value with int.MaxValue");
        Check.Equal(-12345, actual[5], "Max must not replace a larger value with int.MinValue");
    }

    [Test("Atomics")]
    public static void Atomics_IntBitwise(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        int[] initial = [-1, 0, -1515870811]; // 0xFFFFFFFF, 0x00000000, 0xA5A5A5A5
        using RWStructuredBuffer<int> state = context.CreateRWStructuredBuffer<int>(initial);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsIntBitwiseShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        int[] actual = state.GetData();
        Check.Equal(0, actual[0], "And clears every bit");
        Check.Equal(-1, actual[1], "Or sets every bit");
        Check.Equal(-1515870811, actual[2], "Xor toggles every bit an even number of times");
    }

    [Test("Atomics")]
    public static void Atomics_IntExchangeRotatesValues(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 4096;
        using RWStructuredBuffer<int> state = context.CreateRWStructuredBuffer<int>(1);
        using RWStructuredBuffer<int> claims = context.CreateRWStructuredBuffer<int>(threads);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsIntExchangeShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.SetRWStructuredBuffer("claims", claims);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / 256), 1, 1);

        int[] claimData = claims.GetData();
        int[] stateData = state.GetData();
        bool[] seen = new bool[threads + 1];
        foreach (int value in claimData)
        {
            Check.True(value >= 0 && value <= threads, $"Exchange returned {value}, expected a value in 0..{threads}.");
            Check.False(seen[value], $"Exchange returned {value} more than once.");
            seen[value] = true;
        }

        int final = stateData[0];
        Check.True(final >= 1 && final <= threads, $"Final exchange slot {final} is out of range.");
        Check.False(seen[final], $"Final exchange slot value {final} was also returned as a previous value.");

        int missing = 0;
        for (int i = 0; i <= threads; i++)
        {
            if (!seen[i])
                missing++;
        }

        Check.Equal(1, missing, "Exactly one value from 0..N must remain in the exchange slot.");
    }

    [Test("Atomics")]
    public static void Atomics_IntCompareExchangeCounter(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 4096;
        using RWStructuredBuffer<int> state = context.CreateRWStructuredBuffer<int>(2);
        using RWStructuredBuffer<int> output = context.CreateRWStructuredBuffer<int>(threads * 2);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsIntCompareExchangeShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / 256), 1, 1);

        int[] stateData = state.GetData();
        int[] outputData = output.GetData();

        int successes = 0;
        for (int i = 0; i < threads; i++)
        {
            int previous = outputData[i];
            Check.True(previous is 0 or 1, $"CompareExchange lock returned {previous}, expected 0 or 1.");
            if (previous == 0)
                successes++;
        }

        Check.Equal(1, successes, "Exactly one thread must win the 0 -> 1 compare-exchange lock.");
        Check.Equal(1, stateData[0], "Lock value after dispatch");
        CheckIntPermutation(outputData, threads, threads, "CAS loop tickets");
        Check.Equal(threads, stateData[1], "CAS loop counter");
    }

    [Test("Atomics")]
    public static void Atomics_UIntAllOperations(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 4096;
        uint[] initial =
        [
            0u, 0u, 0xFFFFFFFFu, 0u, 0u, 0u, 0xFFFFFFFFu, 0u, 0x12345678u, 0u,
        ];
        using RWStructuredBuffer<uint> state = context.CreateRWStructuredBuffer<uint>(initial);
        using RWStructuredBuffer<uint> returns = context.CreateRWStructuredBuffer<uint>(threads * 4);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsUIntShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.SetRWStructuredBuffer("returns", returns);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / 256), 1, 1);

        uint[] stateData = state.GetData();
        uint[] returnData = returns.GetData();

        Check.Equal((uint)threads, stateData[0], "uint Add total");
        Check.Equal((uint)threads, stateData[1], "uint AddReturn total");
        CheckUIntPermutation(returnData, 0, threads, "uint AddReturn history");

        uint expectedMin = uint.MaxValue;
        uint expectedMax = 0u;
        for (int i = 0; i < threads; i++)
        {
            uint value = unchecked((uint)i * 2654435761u + 12345u);
            expectedMin = Math.Min(expectedMin, value);
            expectedMax = Math.Max(expectedMax, value);
        }

        Check.Equal(expectedMin, stateData[2], "uint Min accumulator");
        Check.Equal(expectedMax, stateData[3], "uint Max accumulator");

        bool[] seen = new bool[threads + 1];
        for (int i = 0; i < threads; i++)
        {
            uint value = returnData[threads + i];
            Check.True(value <= threads, $"uint Exchange returned {value}, expected a value in 0..{threads}.");
            Check.False(seen[(int)value], $"uint Exchange returned {value} more than once.");
            seen[(int)value] = true;
        }

        uint finalExchange = stateData[4];
        Check.True(finalExchange >= 1u && finalExchange <= threads, $"Final uint exchange slot {finalExchange} is out of range.");
        Check.False(seen[(int)finalExchange], $"Final uint exchange slot value {finalExchange} was also returned.");

        int missing = 0;
        for (int i = 0; i <= threads; i++)
        {
            if (!seen[i])
                missing++;
        }

        Check.Equal(1, missing, "Exactly one uint value from 0..N must remain in the exchange slot.");

        int successes = 0;
        for (int i = 0; i < threads; i++)
        {
            uint previous = returnData[2 * threads + i];
            Check.True(previous is 0u or 1u, $"uint CompareExchange lock returned {previous}, expected 0 or 1.");
            if (previous == 0u)
                successes++;
        }

        Check.Equal(1, successes, "Exactly one thread must win the uint compare-exchange lock.");
        Check.Equal(1u, stateData[5], "uint lock value after dispatch");

        Check.Equal(0u, stateData[6], "uint And clears every bit");
        Check.Equal(0xFFFFFFFFu, stateData[7], "uint Or sets every bit");
        Check.Equal(0x12345678u, stateData[8], "uint Xor toggles every bit an even number of times");

        CheckUIntPermutation(returnData, 3 * threads, threads, "uint CAS loop tickets");
        Check.Equal((uint)threads, stateData[9], "uint CAS loop counter");
    }

    [Test("Atomics")]
    public static void Atomics_FloatCasHelpers(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int threads = 65536;
        const int groupSize = 256;
        float[] initialValues = new float[threads];
        uint[] initialBits = new uint[threads];
        for (int i = 0; i < threads; i++)
        {
            float value = (float)(i % 1024) * 0.5f - 100.0f;
            initialValues[i] = value;
            initialBits[i] = BitConverter.SingleToUInt32Bits(value);
        }

        uint[] initial =
        [
            0u,
            0u,
            BitConverter.SingleToUInt32Bits(5000.0f),
            BitConverter.SingleToUInt32Bits(-5000.0f),
            0u,
            0u,
        ];
        using RWStructuredBuffer<uint> state = context.CreateRWStructuredBuffer<uint>(initial);
        using RWStructuredBuffer<uint> bits = context.CreateRWStructuredBuffer<uint>(initialBits);
        using RWStructuredBuffer<float> output = context.CreateRWStructuredBuffer<float>(threads * 4);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsFloatShader));

        shader.SetRWStructuredBuffer("state", state);
        shader.SetRWStructuredBuffer("bits", bits);
        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), (uint)(threads / groupSize), 1, 1);

        uint[] stateData = state.GetData();
        uint[] bitData = bits.GetData();
        float[] outputData = output.GetData();

        const uint totalBits = 0x47800000u; // 65536.0f
        Check.Equal(totalBits, stateData[0], "AddFloat total");
        Check.Equal(totalBits, stateData[1], "AddFloatReturn total");
        CheckFloatPermutation(outputData, 0, threads, "AddFloatReturn history");

        float expectedMin = float.PositiveInfinity;
        float expectedMax = float.NegativeInfinity;
        for (int i = 0; i < threads; i++)
        {
            float value = (float)(i % 2001) - 1000.0f;
            expectedMin = MathF.Min(expectedMin, value);
            expectedMax = MathF.Max(expectedMax, value);
        }

        Check.Equal(BitConverter.SingleToUInt32Bits(expectedMin), stateData[2], "MinFloat accumulator");
        Check.Equal(BitConverter.SingleToUInt32Bits(expectedMax), stateData[3], "MaxFloat accumulator");

        bool[] seen = new bool[threads + 1];
        for (int i = 0; i < threads; i++)
        {
            float value = outputData[threads + i];
            int asInt = (int)value;
            Check.True(value >= 0.0f && value <= threads && (float)asInt == value,
                $"ExchangeFloat returned {value}, expected an integer in 0..{threads}.");
            Check.False(seen[asInt], $"ExchangeFloat returned {asInt} more than once.");
            seen[asInt] = true;
        }

        float finalExchange = BitConverter.UInt32BitsToSingle(stateData[4]);
        int finalExchangeInt = (int)finalExchange;
        Check.True(finalExchangeInt >= 1 && finalExchangeInt <= threads && (float)finalExchangeInt == finalExchange,
            $"Final float exchange slot {finalExchange} is out of range.");
        Check.False(seen[finalExchangeInt], $"Final float exchange slot value {finalExchange} was also returned.");

        int missing = 0;
        for (int i = 0; i <= threads; i++)
        {
            if (!seen[i])
                missing++;
        }

        Check.Equal(1, missing, "Exactly one float value from 0..N must remain in the exchange slot.");

        int successes = 0;
        for (int i = 0; i < threads; i++)
        {
            float previous = outputData[2 * threads + i];
            Check.True(previous == 0.0f || previous == 1.0f,
                $"CompareExchangeFloat lock returned {previous}, expected 0 or 1.");
            if (previous == 0.0f)
                successes++;
        }

        Check.Equal(1, successes, "Exactly one thread must win the float compare-exchange lock.");
        Check.Equal(BitConverter.SingleToUInt32Bits(1.0f), stateData[5], "Float lock value after dispatch");

        for (int i = 0; i < threads; i++)
        {
            Check.Equal(initialBits[i], BitConverter.SingleToUInt32Bits(outputData[3 * threads + i]),
                $"LoadFloat at element {i}");
            Check.Equal(BitConverter.SingleToUInt32Bits(initialValues[i] + 1.0f), bitData[i],
                $"StoreFloat at element {i}");
        }
    }

    [Test("Groupshared")]
    public static void Atomics_GroupBarrierOrdersGlobalTotals(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int groups = 32;
        const int groupSize = 64;
        using RWStructuredBuffer<int> counters = context.CreateRWStructuredBuffer<int>(groups);
        using RWStructuredBuffer<int> totals = context.CreateRWStructuredBuffer<int>(groups);
        using RWStructuredBuffer<uint> floatCounters = context.CreateRWStructuredBuffer<uint>(groups);
        using RWStructuredBuffer<float> floatTotals = context.CreateRWStructuredBuffer<float>(groups);
        using DivisionShader shader = context.CompileShader(typeof(AtomicsGroupBarrierShader));

        shader.SetRWStructuredBuffer("counters", counters);
        shader.SetRWStructuredBuffer("totals", totals);
        shader.SetRWStructuredBuffer("floatCounters", floatCounters);
        shader.SetRWStructuredBuffer("floatTotals", floatTotals);
        shader.Dispatch(shader.FindKernel("Execute"), groups, 1, 1);

        int[] counterData = counters.GetData();
        int[] totalData = totals.GetData();
        uint[] floatCounterData = floatCounters.GetData();
        float[] floatTotalData = floatTotals.GetData();
        for (int group = 0; group < groups; group++)
        {
            Check.Equal(groupSize, counterData[group], $"group {group} counter");
            Check.Equal(groupSize, totalData[group], $"group {group} int total read after barrier");
            Check.Equal(BitConverter.SingleToUInt32Bits(groupSize * 0.5f), floatCounterData[group],
                $"group {group} float counter");
            Check.Equal(groupSize * 0.5f, floatTotalData[group], $"group {group} float total read after barrier");
        }
    }

    [Test("Compiler")]
    public static void Atomics_TranslationEmitsExpectedHelpers(TestEnv env)
    {
        bool previous = DivisionShaderCompiler.PreferGeneratedDescriptors;
        try
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = false;
            var compiler = new DivisionShaderCompiler();
            HLSLTranslationResult translation = compiler.TranslateShader(typeof(AtomicsTranslationShader));
            Check.True(translation.IsSuccess, translation.ErrorMessage);
            Check.False(translation.UsedGeneratedDescriptor, "Expected runtime translation of the Atomics shader.");
            string hlsl = translation.HLSLCode!;

            Check.Contains(hlsl, "void DivisionAtomics_AddInt(RWStructuredBuffer<int> buffer, uint index, int value)");
            Check.Contains(hlsl, "InterlockedAdd(buffer[index], value);");
            Check.Contains(hlsl, "void DivisionAtomics_OrInt(RWStructuredBuffer<int> buffer, uint index, int value)");
            Check.Contains(hlsl, "InterlockedOr(buffer[index], value);");
            Check.Contains(hlsl, "void DivisionAtomics_AddFloat(RWStructuredBuffer<uint> buffer, uint index, float value)");
            Check.Contains(hlsl, "asuint(asfloat(assumed) + value)");
            Check.Contains(hlsl, "float DivisionAtomics_ExchangeFloat(RWStructuredBuffer<uint> buffer, uint index, float value)");
            Check.Contains(hlsl, "InterlockedExchange(buffer[index], asuint(value), previous);");
            Check.Contains(hlsl, "void DivisionAtomics_StoreFloat(RWStructuredBuffer<uint> buffer, uint index, float value)");
            Check.Contains(hlsl, "buffer[index] = asuint(value);");

            Check.Contains(hlsl, "DivisionAtomics_AddInt(counter, 0, 1);");
            Check.Contains(hlsl, "DivisionAtomics_OrInt(counter, 0, 2);");
            Check.Contains(hlsl, "DivisionAtomics_AddFloat(bits, 0, 1.0);");
            Check.Contains(hlsl, "DivisionAtomics_ExchangeFloat(bits, 0, 2.0);");
            Check.Contains(hlsl, "DivisionAtomics_StoreFloat(bits, 0, previous);");

            Check.DoesNotContain(hlsl, "DivisionAtomics_AddUInt");
            Check.DoesNotContain(hlsl, "DivisionAtomics_MinInt");
            Check.DoesNotContain(hlsl, "DivisionAtomics_LoadFloat");
            Check.DoesNotContain(hlsl, "DivisionAtomics_AddReturnFloat");

            int resourceIndex = hlsl.IndexOf("RWStructuredBuffer<int> counter : register(u0);", StringComparison.Ordinal);
            int helperIndex = hlsl.IndexOf("void DivisionAtomics_AddInt", StringComparison.Ordinal);
            int kernelIndex = hlsl.IndexOf("void Execute(uint3 id : SV_DispatchThreadID)", StringComparison.Ordinal);
            Check.True(resourceIndex >= 0, "Expected the counter resource declaration.");
            Check.True(helperIndex > resourceIndex, "Atomics helpers must be emitted after resource declarations.");
            Check.True(kernelIndex > helperIndex, "Atomics helpers must be emitted before kernel entry points.");

            HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(translation, ShaderFlags.SkipOptimization);
            Check.True(compilation.IsSuccess, compilation.DebugMessage);

            Check.True(DivisionShaderDescriptors.TryGet(typeof(AtomicsTranslationShader), out DivisionShaderDescriptor? generated),
                "The source generator should have produced a descriptor for the Atomics shader.");
            Check.Equal(translation.HLSLCode, generated!.HlslCode);
        }
        finally
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = previous;
        }
    }

    [Test("Compiler")]
    public static void Atomics_NonAtomicsShadersHaveNoHelpers(TestEnv env)
    {
        bool previous = DivisionShaderCompiler.PreferGeneratedDescriptors;
        try
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = false;
            var compiler = new DivisionShaderCompiler();
            foreach (Type shaderType in new[] { typeof(ScaleShader), typeof(AddShader), typeof(GroupSharedSumShader) })
            {
                HLSLTranslationResult translation = compiler.TranslateShader(shaderType);
                Check.True(translation.IsSuccess, translation.ErrorMessage);
                Check.DoesNotContain(translation.HLSLCode!, "DivisionAtomics_");
            }

            Check.True(DivisionShaderDescriptors.TryGet(typeof(ScaleShader), out DivisionShaderDescriptor? descriptor));
            Check.DoesNotContain(descriptor!.HlslCode, "DivisionAtomics_");
        }
        finally
        {
            DivisionShaderCompiler.PreferGeneratedDescriptors = previous;
        }
    }

    [Test("Compiler")]
    public static void Atomics_MalformedCallsAreRejectedDuringTranslation(TestEnv env)
    {
        CheckAtomicsRejected(WrongBufferTypeShaderSource, "WrongBufferTypeShader", "Invalid DivisionEngine.Atomics call");
        CheckAtomicsRejected(WrongArgumentCountShaderSource, "WrongArgumentCountShader", "Invalid DivisionEngine.Atomics call");
        CheckAtomicsRejected(FloatHelperOnIntBufferShaderSource, "FloatHelperOnIntBufferShader", "Invalid DivisionEngine.Atomics call");
        CheckAtomicsRejected(UnknownOperationShaderSource, "UnknownOperationShader", "Invalid DivisionEngine.Atomics call");
        CheckAtomicsRejected(NamedArgumentsShaderSource, "NamedArgumentsShader", "named arguments");
        CheckAtomicsRejected(NonResourceFieldShaderSource, "NonResourceFieldShader", "not a [ShaderResource] field");
    }

    private static void CheckIntPermutation(int[] values, int offset, int count, string label)
    {
        bool[] seen = new bool[count];
        for (int i = 0; i < count; i++)
        {
            int value = values[offset + i];
            Check.True(value >= 0 && value < count, $"{label}: value {value} at {i} is outside 0..{count - 1}.");
            Check.False(seen[value], $"{label}: duplicate value {value} at {i}.");
            seen[value] = true;
        }
    }

    private static void CheckUIntPermutation(uint[] values, int offset, int count, string label)
    {
        bool[] seen = new bool[count];
        for (int i = 0; i < count; i++)
        {
            uint value = values[offset + i];
            Check.True(value < (uint)count, $"{label}: value {value} at {i} is outside 0..{count - 1}.");
            Check.False(seen[(int)value], $"{label}: duplicate value {value} at {i}.");
            seen[(int)value] = true;
        }
    }

    private static void CheckFloatPermutation(float[] values, int offset, int count, string label)
    {
        bool[] seen = new bool[count];
        for (int i = 0; i < count; i++)
        {
            float value = values[offset + i];
            bool inRange = !float.IsNaN(value) && value >= 0.0f && value < count;
            Check.True(inRange, $"{label}: value {value} at {i} is outside 0..{count - 1}.");
            int asInt = (int)value;
            Check.Equal(value, (float)asInt, $"{label}: value {value} at {i} is not an integer.");
            Check.False(seen[asInt], $"{label}: duplicate value {asInt} at {i}.");
            seen[asInt] = true;
        }
    }

    private static void CheckAtomicsRejected(string source, string structName, string expectedMessageFragment)
    {
        try
        {
            string hlsl = TranslateAtomicsSource(source, structName);
            throw new Exception($"Expected translation of {structName} to fail, but it produced:\n{hlsl}");
        }
        catch (NotSupportedException ex)
        {
            Check.Contains(ex.Message, expectedMessageFragment);
        }
    }

    private static string TranslateAtomicsSource(string source, string structName)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        CSharpCompilation compilation = CSharpCompilation.Create(
            "AtomicsTranslatorTests_" + Guid.NewGuid().ToString("N"),
            [tree],
            s_translatorReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        StructDeclarationSyntax shaderStruct = tree.GetRoot()
            .DescendantNodes()
            .OfType<StructDeclarationSyntax>()
            .FirstOrDefault(candidate => candidate.Identifier.Text == structName)
            ?? throw new InvalidOperationException($"Struct '{structName}' was not found in the test source.");
        SemanticModel model = compilation.GetSemanticModel(tree);
        var translator = new DivisionTranslator(model, shaderType: null, compilation);
        return translator.Translate(shaderStruct);
    }

    private static readonly Lazy<IReadOnlyList<MetadataReference>> s_translatorReferences = new(() =>
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var references = new List<MetadataReference>();
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string trustedAssemblies)
        {
            foreach (string path in trustedAssemblies.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (paths.Add(path))
                    references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        string assemblyPath = typeof(Atomics).Assembly.Location;
        if (!string.IsNullOrEmpty(assemblyPath) && paths.Add(assemblyPath))
            references.Add(MetadataReference.CreateFromFile(assemblyPath));

        return references;
    });

    private const string WrongBufferTypeShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct WrongBufferTypeShader
        {
            [ShaderResource] public RWStructuredBuffer<float> floats;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.Add(floats, 0, 1);
            }
        }
        """;

    private const string WrongArgumentCountShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct WrongArgumentCountShader
        {
            [ShaderResource] public RWStructuredBuffer<int> counter;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.Add(counter, 0);
            }
        }
        """;

    private const string FloatHelperOnIntBufferShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct FloatHelperOnIntBufferShader
        {
            [ShaderResource] public RWStructuredBuffer<int> counter;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.AddFloat(counter, 0, 1.0f);
            }
        }
        """;

    private const string UnknownOperationShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct UnknownOperationShader
        {
            [ShaderResource] public RWStructuredBuffer<int> counter;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.Bogus(counter, 0, 1);
            }
        }
        """;

    private const string NamedArgumentsShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct NamedArgumentsShader
        {
            [ShaderResource] public RWStructuredBuffer<int> counter;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.Add(index: 0, buffer: counter, value: 1);
            }
        }
        """;

    private const string NonResourceFieldShaderSource = """
        using DivisionEngine;
        using DivisionEngine.Graphics;

        namespace AtomicsTranslatorTests;

        [Shader]
        public struct NonResourceFieldShader
        {
            public RWStructuredBuffer<int> counter;

            [Kernel(1, 1, 1)]
            public void Execute()
            {
                Atomics.Add(counter, 0, 1);
            }
        }
        """;
}
