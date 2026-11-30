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

namespace DivisionEngine.TestShaders
{
    /// <summary>
    /// First shader in the stale-binding test. Both shaders use t0 for their source,
    /// so the second dispatch would inherit this one's source without explicit slot
    /// clearing.
    /// </summary>
    [Shader]
    public struct StaleBindingShaderA
    {
        [ShaderResource]
        public StructuredBuffer<int> source;

        [ShaderResource]
        public RWStructuredBuffer<int> result;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
            result[0] = source[0];
        }
    }

    /// <summary>
    /// Second shader in the stale-binding test. It deliberately leaves source unbound
    /// for its first dispatch so the test can prove that t0 reads zero, not A's value.
    /// </summary>
    [Shader]
    public struct StaleBindingShaderB
    {
        [ShaderResource]
        public StructuredBuffer<int> source;

        [ShaderResource]
        public RWStructuredBuffer<int> result;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
            result[0] = source[0];
        }
    }
}
