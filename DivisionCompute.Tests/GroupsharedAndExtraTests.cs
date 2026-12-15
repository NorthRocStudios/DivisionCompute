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

internal static class GroupsharedTests
{
    [Test("Groupshared")]
    public static void Groupshared_VectorReduction(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float4> output = context.CreateRWStructuredBuffer<float4>(2);
        using DivisionShader shader = context.CompileShader(typeof(GroupSharedVectorShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 2, 1, 1);

        float4[] actual = output.GetData();
        var expected = new float4(496f, 528f, 16f, 64f);
        Check.VectorEqual(expected, actual[0]);
        Check.VectorEqual(expected, actual[1]);
    }

    [Test("Groupshared")]
    public static void Groupshared_StructArrayReduction(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<float> output = context.CreateRWStructuredBuffer<float>(2);
        using DivisionShader shader = context.CompileShader(typeof(GroupSharedStructShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 2, 1, 1);

        float[] actual = output.GetData();
        Check.NearlyEqual(1240f, actual[0]);
        Check.NearlyEqual(1240f, actual[1]);
    }
}
