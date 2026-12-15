//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Diagnostics;
using System.Reflection;
using DivisionEngine;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;

namespace DivisionCompute.Tests;

internal sealed record TestDefinition(
    string Name,
    string Category,
    TestCapabilities Requires,
    bool RequiresDebugLayer,
    Action<TestEnv> Run);

internal static class Program
{
    private static readonly string[] CategoryOrder =
    [
        "Compiler", "Device", "Buffer", "Texture", "Uniform", "Binding",
        "Async", "Groupshared", "Wave", "WorkGraph", "Stress",
    ];

    private static int Main(string[] args)
    {
        string? filter = null;
        string? categoryFilter = null;
        string adapterSelection = "both";
        bool enableDebugLayer = true;
        bool listOnly = false;
        int timeoutSeconds = 240;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--filter":
                    filter = NextValue(args, ref i);
                    break;
                case "--category":
                    categoryFilter = NextValue(args, ref i);
                    break;
                case "--hardware":
                    adapterSelection = "hardware";
                    break;
                case "--warp":
                    adapterSelection = "warp";
                    break;
                case "--both":
                case "--all":
                    adapterSelection = "both";
                    break;
                case "--no-debug-layer":
                    enableDebugLayer = false;
                    break;
                case "--list":
                    listOnly = true;
                    break;
                case "--verbose":
                    TestReporter.Verbose = true;
                    break;
                case "--timeout":
                    timeoutSeconds = int.Parse(NextValue(args, ref i));
                    break;
                case "--help":
                case "-h":
                    PrintHelp();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument: {arg}");
                    PrintHelp();
                    return 2;
            }
        }

        List<TestDefinition> tests = DiscoverTests();
        tests = tests
            .Where(test => filter is null || test.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Where(test => categoryFilter is null || test.Category.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(test => CategoryIndex(test.Category))
            .ThenBy(test => test.Name, StringComparer.Ordinal)
            .ToList();

        if (listOnly)
        {
            foreach (TestDefinition test in tests)
            {
                Console.WriteLine($"{test.Category,-12} {test.Name}" +
                    (test.Requires == TestCapabilities.None ? string.Empty : $"  [{test.Requires}]") +
                    (test.RequiresDebugLayer ? "  [debug-layer]" : string.Empty));
            }

            Console.WriteLine();
            Console.WriteLine($"{tests.Count} tests.");
            return 0;
        }

        if (tests.Count == 0)
        {
            Console.Error.WriteLine("No tests matched the filters.");
            return 1;
        }

        bool debugLayerAvailable = enableDebugLayer && ProbeDebugLayer();
        if (enableDebugLayer && !debugLayerAvailable)
        {
            Console.WriteLine("WARNING: the Direct3D 12 debug layer is not installed; validation checks are disabled.");
        }

        var adapters = new List<(bool UseWarp, string Label)>();
        if (adapterSelection is "hardware" or "both")
            adapters.Add((false, "Hardware"));
        if (adapterSelection is "warp" or "both")
            adapters.Add((true, "WARP"));

        int totalPassed = 0, totalFailed = 0, totalSkipped = 0;
        var totalStopwatch = Stopwatch.StartNew();

        foreach ((bool useWarp, string label) in adapters)
        {
            DivisionDeviceFeatures features;
            try
            {
                using var probe = new DivisionComputeContext(new DivisionComputeContextOptions
                {
                    UseWarp = useWarp,
                    AdapterIndex = 0,
                    AllowSoftwareAdapter = false,
                    EnableDebugLayer = debugLayerAvailable,
                });
                features = probe.Features;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"=== {label}: unavailable ({ex.Message}) ===");
                continue;
            }

            Console.WriteLine();
            Console.WriteLine($"=== {label}: {features.AdapterName} | {features.FeatureLevel} | SM {features.HighestShaderModel} | " +
                $"work graphs {features.WorkGraphsTier} | debug layer {(debugLayerAvailable ? "ON" : "OFF")} ===");

            var env = new TestEnv(useWarp, label, features, debugLayerAvailable);
            int passed = 0, failed = 0, skipped = 0;

            foreach (TestDefinition test in tests)
            {
                string? skipReason = GetSkipReason(test, features, debugLayerAvailable);
                if (skipReason is not null)
                {
                    skipped++;
                    Console.WriteLine($"  [SKIP] {test.Category,-12} {test.Name} — {skipReason}");
                    continue;
                }

                var stopwatch = Stopwatch.StartNew();
                try
                {
                    Task task = Task.Run(() => test.Run(env));
                    if (!task.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
                    {
                        Console.Error.WriteLine($"  [FAIL] {test.Category,-12} {test.Name} — timed out after {timeoutSeconds}s");
                        Console.Error.Flush();
                        Environment.Exit(3);
                    }

                    stopwatch.Stop();
                    passed++;
                    Console.WriteLine($"  [PASS] {test.Category,-12} {test.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                }
                catch (AggregateException aggregate)
                {
                    Exception inner = aggregate.Flatten().InnerExceptions[0];
                    stopwatch.Stop();

                    if (inner is SkipTestException skip)
                    {
                        skipped++;
                        Console.WriteLine($"  [SKIP] {test.Category,-12} {test.Name} — {skip.Message}");
                    }
                    else
                    {
                        failed++;
                        Console.WriteLine($"  [FAIL] {test.Category,-12} {test.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                        Console.WriteLine(Indent(inner.ToString()));
                    }
                }
                catch (Exception ex)
                {
                    stopwatch.Stop();
                    failed++;
                    Console.WriteLine($"  [FAIL] {test.Category,-12} {test.Name} ({stopwatch.ElapsedMilliseconds} ms)");
                    Console.WriteLine(Indent(ex.ToString()));
                }
            }

            Console.WriteLine($"  -- {label}: {passed} passed, {failed} failed, {skipped} skipped --");
            totalPassed += passed;
            totalFailed += failed;
            totalSkipped += skipped;
        }

        totalStopwatch.Stop();
        Console.WriteLine();
        Console.WriteLine("======================================================================");
        Console.WriteLine($"DivisionCompute D3D12/DXC verification: {totalPassed} passed, {totalFailed} failed, {totalSkipped} skipped " +
            $"in {totalStopwatch.Elapsed.TotalSeconds:F1} s");
        Console.WriteLine(totalFailed == 0
            ? "RESULT: OK"
            : "RESULT: FAILED");
        Console.WriteLine("Run: dotnet run --project DivisionCompute.Tests -c Release");
        Console.WriteLine("======================================================================");
        Console.Out.Flush();

        return totalFailed == 0 && totalPassed > 0 ? 0 : 1;
    }

    private static string NextValue(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"Missing value after {args[index]}.");
        return args[++index];
    }

    private static int CategoryIndex(string category)
    {
        int index = Array.IndexOf(CategoryOrder, category);
        return index >= 0 ? index : CategoryOrder.Length;
    }

    private static string Indent(string text)
        => "        " + text.Replace("\n", "\n        ").TrimEnd();

    private static void PrintHelp()
    {
        Console.WriteLine("DivisionCompute D3D12/DXC verification suite");
        Console.WriteLine("Options:");
        Console.WriteLine("  --filter <text>     Only tests whose name contains <text>");
        Console.WriteLine("  --category <text>   Only tests whose category contains <text>");
        Console.WriteLine("  --hardware          Run on the hardware adapter only");
        Console.WriteLine("  --warp              Run on WARP (Microsoft Basic Render Driver) only");
        Console.WriteLine("  --both              Run on hardware and WARP (default)");
        Console.WriteLine("  --no-debug-layer    Do not enable the Direct3D 12 debug layer");
        Console.WriteLine("  --list              List tests and exit");
        Console.WriteLine("  --verbose           Print extra diagnostics");
        Console.WriteLine("  --timeout <sec>     Per-test timeout in seconds (default 240)");
    }

    private static bool ProbeDebugLayer()
    {
        try
        {
            using ID3D12Debug? debug = D3D12.D3D12GetDebugInterface<ID3D12Debug>();
            return debug is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetSkipReason(TestDefinition test, DivisionDeviceFeatures features, bool debugLayerAvailable)
    {
        if ((test.Requires & TestCapabilities.WaveOps) != 0 && !features.SupportsWaveOps)
            return "device does not support wave ops";

        if ((test.Requires & TestCapabilities.WaveMatch) != 0 &&
            (!features.SupportsWaveOps || features.HighestShaderModel < ShaderModel.Model6_5))
        {
            return $"WaveMatch needs shader model 6.5 (device reports {features.HighestShaderModel})";
        }

        if ((test.Requires & TestCapabilities.WorkGraphs) != 0 && !features.SupportsWorkGraphs)
            return $"work graphs need SM 6.8 and Tier 1.0 (device reports {features.HighestShaderModel}, {features.WorkGraphsTier})";

        if (test.RequiresDebugLayer && !debugLayerAvailable)
            return "Direct3D 12 debug layer is not available";

        return null;
    }

    private static List<TestDefinition> DiscoverTests()
    {
        var tests = new List<TestDefinition>();

        foreach (Type type in typeof(Program).Assembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (MethodInfo method in type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                TestAttribute? attribute = method.GetCustomAttribute<TestAttribute>();
                if (attribute is null)
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (method.ReturnType != typeof(void) ||
                    parameters.Length != 1 ||
                    parameters[0].ParameterType != typeof(TestEnv))
                {
                    Console.Error.WriteLine($"Skipping malformed test {type.Name}.{method.Name}: " +
                        "expected 'static void Method(TestEnv env)'.");
                    continue;
                }

                var action = (Action<TestEnv>)method.CreateDelegate(typeof(Action<TestEnv>));
                tests.Add(new TestDefinition(
                    $"{type.Name}.{method.Name}",
                    attribute.Category,
                    attribute.Requires,
                    attribute.RequiresDebugLayer,
                    action));
            }
        }

        return tests;
    }
}
