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
    /// Shader-only C# surface for HLSL barrier intrinsics, needed for groupshared
    /// reductions and other cross-thread cooperation. Calls translate one-to-one to
    /// the HLSL intrinsics; nothing here executes on the CPU.
    /// </summary>
    public static class Barriers
    {
        /// <summary>HLSL <c>GroupMemoryBarrierWithGroupSync()</c>: orders groupshared memory and syncs the group.</summary>
        public static void GroupMemoryBarrierWithGroupSync() => throw new NotSupportedException();

        /// <summary>HLSL <c>DeviceMemoryBarrierWithGroupSync()</c>.</summary>
        public static void DeviceMemoryBarrierWithGroupSync() => throw new NotSupportedException();

        /// <summary>HLSL <c>AllMemoryBarrierWithGroupSync()</c>.</summary>
        public static void AllMemoryBarrierWithGroupSync() => throw new NotSupportedException();

        /// <summary>HLSL <c>GroupMemoryBarrier()</c>.</summary>
        public static void GroupMemoryBarrier() => throw new NotSupportedException();

        /// <summary>HLSL <c>DeviceMemoryBarrier()</c>.</summary>
        public static void DeviceMemoryBarrier() => throw new NotSupportedException();

        /// <summary>HLSL <c>AllMemoryBarrier()</c>.</summary>
        public static void AllMemoryBarrier() => throw new NotSupportedException();
    }
}
