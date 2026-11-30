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
    /// Used only by the console validation test: bool has a different size in C#
    /// and HLSL, so translation must fail rather than emit a corrupt layout.
    /// </summary>
    /// <remarks>
    /// Descriptor generation is disabled so the failure happens at runtime, which is
    /// what the test asserts; otherwise the source generator would fail the build.
    /// </remarks>
    [Shader(GenerateDescriptor = false)]
    public struct InvalidStructuredBufferShader
    {
        [ShaderResource]
        public StructuredBuffer<bool> flags;

        [Kernel(1, 1, 1)]
        public void Execute(uint3 id)
        {
        }
    }
}
