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

namespace DivisionCompute.Tests.Shaders;

[Shader(GenerateDescriptor = false)]
public struct BadGroupSharedScalarShader
{
    [GroupShared(4)] public float notAnArray;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
    }
}

[Shader(GenerateDescriptor = false)]
public struct NoKernelShader
{
    public float unused;
}

[WorkGraph(GenerateDescriptor = false)]
public struct EmptyWorkGraph
{
    public uint unused;
}

[Shader(GenerateDescriptor = false)]
public struct InvalidUniformShader
{
    public double value;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
    }
}
