//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;

namespace DivisionEngine
{
    /// <summary>
    /// Shader compilation flags. Replaces the old D3DCompiler flag type so shader
    /// code and hosts do not depend on the compiler implementation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="None"/> means the DXC default: full optimization. Use
    /// <see cref="SkipOptimization"/> for the fast-debug iteration path (DXC's
    /// <c>-Od</c>), or one of the explicit optimization levels to override the default.
    /// </para>
    /// </remarks>
    [Flags]
    public enum ShaderFlags
    {
        /// <summary>Compiler defaults (DXC fully optimizes).</summary>
        None = 0,

        /// <summary>Embed debug information (<c>-Zi</c>).</summary>
        Debug = 1 << 0,

        /// <summary>Disable optimization (<c>-Od</c>).</summary>
        SkipOptimization = 1 << 1,

        /// <summary>Optimize for speed with level 1 (<c>-O1</c>).</summary>
        OptimizationLevel1 = 1 << 2,

        /// <summary>Optimize for speed with level 2 (<c>-O2</c>).</summary>
        OptimizationLevel2 = 1 << 3,

        /// <summary>Optimize for speed with level 3 (<c>-O3</c>).</summary>
        OptimizationLevel3 = 1 << 4,

        /// <summary>Treat warnings as errors (<c>-WX</c>).</summary>
        WarningsAreErrors = 1 << 5,

        /// <summary>Enable strict IEEE floating-point semantics (<c>-Gis</c>).</summary>
        IEEEStrict = 1 << 6,
    }
}
