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
    /// A valid shader that opts out of build-time generation, so it is always
    /// translated by the runtime Roslyn translator. Proves the hot-reload path still
    /// works end to end for shaders the generator does not cover.
    /// </summary>
    [Shader(GenerateDescriptor = false)]
    public struct RuntimeOnlyShader
    {
        public float value;

        [ShaderResource]
        public RWStructuredBuffer<float> output;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
            output[0] = value * 2.0f;
        }
    }
}
