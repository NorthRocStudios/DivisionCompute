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
    /// Verifies that every kernel in a shader struct gets its own compiled entry
    /// point, rather than every dispatch silently running the first kernel.
    /// </summary>
    [Shader]
    public struct MultiKernelTestShader
    {
        [ShaderResource]
        public RWStructuredBuffer<int> values;

        [Kernel(1, 1, 1)]
        public void SetValue(uint3 id)
        {
            values[0] = 11;
        }

        [Kernel(1, 1, 1)]
        public void AddValue(uint3 id)
        {
            values[0] = values[0] + 1;
        }
    }
}
