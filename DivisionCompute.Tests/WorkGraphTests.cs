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

namespace DivisionCompute.Tests;

internal static class WorkGraphTests
{
    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_UniformAndStructuredInput(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using StructuredBuffer<uint> input = context.CreateStructuredBuffer<uint>(new[] { 100u });
        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(UniformWorkGraph));

        graph.SetStructuredBuffer("input", input);
        graph.SetRWStructuredBuffer("output", output);
        graph.SetUInt("add", 23u);
        graph.Dispatch("Root");

        Check.Equal(123u, output.GetData()[0]);
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_TwoEntrypoints(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(TwoEntryWorkGraph));
        graph.SetRWStructuredBuffer("output", output);

        Check.Equal(2, graph.EntrypointNames.Count);
        Check.True(graph.EntrypointNames.Contains("A"));
        Check.True(graph.EntrypointNames.Contains("B"));
        Check.Throws<InvalidOperationException>(() => graph.Dispatch());

        graph.Dispatch("A");
        Check.Equal(1u, output.GetData()[0]);
        Check.Equal(0u, output.GetData()[1]);

        graph.Dispatch("B");
        Check.Equal(2u, output.GetData()[1]);
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_CoalescingLaunch(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(CoalescingWorkGraph));

        graph.SetRWStructuredBuffer("output", output);
        graph.Dispatch("Root");

        uint[] actual = output.GetData();
        for (uint i = 0; i < 64; i++)
            Check.Equal((i + 1u) * 3u, actual[i], $"record {i}");
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_InvalidDispatchArgumentsThrow(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(1);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(SimpleWorkGraph));
        graph.SetRWStructuredBuffer("output", output);

        Check.Throws<ArgumentException>(() => graph.Dispatch("Missing"));

        using DivisionWorkGraph inputGraph = context.CompileWorkGraph(typeof(InputWorkGraph));
        inputGraph.SetRWStructuredBuffer("output", output);
        Check.Throws<InvalidOperationException>(() => inputGraph.Dispatch("Root"));
        Check.Throws<ArgumentException>(() => inputGraph.Dispatch(
            "Root",
            ReadOnlySpan<WorkGraphPayload>.Empty));
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_ComputeQueueAutoSynchronizes(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(SimpleWorkGraph));

        graph.SetRWStructuredBuffer("output", output);
        graph.Dispatch("Root", context.ComputeQueue);

        uint[] actual = output.GetData();
        for (uint i = 0; i < 64; i++)
            Check.Equal((i + 1u) * 2u, actual[i]);
    }

    [Test("WorkGraph", Requires = TestCapabilities.WorkGraphs)]
    public static void WorkGraph_NodeArrayOutputs(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(2);
        using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(NodeArrayWorkGraph));

        graph.SetRWStructuredBuffer("output", output);
        graph.Dispatch("Root");

        Check.SequenceEqual(new uint[] { 10u, 20u }, output.GetData());
    }
}
