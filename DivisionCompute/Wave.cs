//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using DivisionEngine.MathLib;

namespace DivisionEngine
{
    /// <summary>
    /// Shader-only C# surface for HLSL wave intrinsics. Calls translate directly to
    /// the matching HLSL intrinsic; nothing here executes on the CPU.
    /// </summary>
    /// <remarks>
    /// All methods require shader model 6.0 and a device reporting wave ops. The
    /// methods marked as 6.5 (<see cref="Match{T}"/> and the multi-prefix family) need
    /// a context configured with <see cref="DivisionShaderModel.Model6_5"/> or higher.
    /// </remarks>
    public static class Wave
    {
        /// <summary>Index of the current lane in the wave. Maps to <c>WaveGetLaneIndex</c>.</summary>
        public static uint GetLaneIndex() => throw new NotSupportedException();

        /// <summary>Number of lanes in the wave. Maps to <c>WaveGetLaneCount</c>.</summary>
        public static uint GetLaneCount() => throw new NotSupportedException();

        /// <summary>True when this lane is the first active lane. Maps to <c>WaveIsFirstLane</c>.</summary>
        public static bool IsFirstLane() => throw new NotSupportedException();

        /// <summary>Sum of active lanes. Maps to <c>WaveActiveSum</c>.</summary>
        public static T ActiveSum<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Product of active lanes. Maps to <c>WaveActiveProduct</c>.</summary>
        public static T ActiveProduct<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Minimum of active lanes. Maps to <c>WaveActiveMin</c>.</summary>
        public static T ActiveMin<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Maximum of active lanes. Maps to <c>WaveActiveMax</c>.</summary>
        public static T ActiveMax<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Bitwise AND of active lanes. Maps to <c>WaveActiveBitAnd</c>.</summary>
        public static T ActiveBitAnd<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Bitwise OR of active lanes. Maps to <c>WaveActiveBitOr</c>.</summary>
        public static T ActiveBitOr<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Bitwise XOR of active lanes. Maps to <c>WaveActiveBitXor</c>.</summary>
        public static T ActiveBitXor<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Counts active lanes for which <paramref name="predicate"/> is true. Maps to <c>WaveActiveCountBits</c>.</summary>
        public static uint ActiveCountBits(bool predicate) => throw new NotSupportedException();

        /// <summary>True when all active lanes satisfy the predicate. Maps to <c>WaveActiveAllTrue</c>.</summary>
        public static bool ActiveAllTrue(bool predicate) => throw new NotSupportedException();

        /// <summary>True when any active lane satisfies the predicate. Maps to <c>WaveActiveAnyTrue</c>.</summary>
        public static bool ActiveAnyTrue(bool predicate) => throw new NotSupportedException();

        /// <summary>Ballot of active lanes. Maps to <c>WaveActiveBallot</c>.</summary>
        public static uint4 ActiveBallot(bool predicate) => throw new NotSupportedException();

        /// <summary>Exclusive prefix sum across active lanes. Maps to <c>WavePrefixSum</c>.</summary>
        public static T PrefixSum<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Exclusive prefix product across active lanes. Maps to <c>WavePrefixProduct</c>.</summary>
        public static T PrefixProduct<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Exclusive prefix count of true predicates. Maps to <c>WavePrefixCountBits</c>.</summary>
        public static uint PrefixCountBits(bool predicate) => throw new NotSupportedException();

        /// <summary>Reads a value from a lane. Maps to <c>WaveReadLaneAt</c>.</summary>
        public static T ReadLaneAt<T>(T value, uint lane) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Reads the value of the first active lane. Maps to <c>WaveReadLaneFirst</c>.</summary>
        public static T ReadLaneFirst<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Marks lanes with matching values. Maps to <c>WaveMatch</c> (shader model 6.5).</summary>
        public static uint4 Match<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Multi-lane prefix sum. Maps to <c>WaveMultiPrefixSum</c> (shader model 6.5).</summary>
        public static T MultiPrefixSum<T>(T value, uint4 mask) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Multi-lane prefix product. Maps to <c>WaveMultiPrefixProduct</c> (shader model 6.5).</summary>
        public static T MultiPrefixProduct<T>(T value, uint4 mask) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Multi-lane prefix count. Maps to <c>WaveMultiPrefixCountBits</c> (shader model 6.5).</summary>
        public static uint MultiPrefixCountBits(bool predicate, uint4 mask) => throw new NotSupportedException();

        /// <summary>Multi-lane prefix bitwise AND. Maps to <c>WaveMultiPrefixBitAnd</c> (shader model 6.5).</summary>
        public static T MultiPrefixBitAnd<T>(T value, uint4 mask) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Multi-lane prefix bitwise OR. Maps to <c>WaveMultiPrefixBitOr</c> (shader model 6.5).</summary>
        public static T MultiPrefixBitOr<T>(T value, uint4 mask) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Multi-lane prefix bitwise XOR. Maps to <c>WaveMultiPrefixBitXor</c> (shader model 6.5).</summary>
        public static T MultiPrefixBitXor<T>(T value, uint4 mask) where T : unmanaged => throw new NotSupportedException();
    }

    /// <summary>
    /// Shader-only C# surface for HLSL quad intrinsics.
    /// </summary>
    public static class Quad
    {
        /// <summary>Reads a value from a lane in the same quad. Maps to <c>QuadReadLaneAt</c>.</summary>
        public static T ReadLaneAt<T>(T value, int lane) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Reads the value from the neighboring quad lane in X. Maps to <c>QuadReadAcrossX</c>.</summary>
        public static T ReadAcrossX<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Reads the value from the neighboring quad lane in Y. Maps to <c>QuadReadAcrossY</c>.</summary>
        public static T ReadAcrossY<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>Reads the value from the diagonal quad lane. Maps to <c>QuadReadAcrossDiagonal</c>.</summary>
        public static T ReadAcrossDiagonal<T>(T value) where T : unmanaged => throw new NotSupportedException();

        /// <summary>True when any quad lane satisfies the predicate. Maps to <c>QuadAny</c>.</summary>
        public static bool Any(bool predicate) => throw new NotSupportedException();

        /// <summary>True when all quad lanes satisfy the predicate. Maps to <c>QuadAll</c>.</summary>
        public static bool All(bool predicate) => throw new NotSupportedException();
    }
}
