//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.Graphics;

namespace DivisionEngine
{
    /// <summary>
    /// Shader-only C# surface for atomic operations on <see cref="RWStructuredBuffer{T}"/>.
    /// Calls translate to small generated HLSL helpers (prefixed <c>DivisionAtomics_</c>)
    /// that wrap the HLSL <c>Interlocked*</c> intrinsics; nothing here executes on the CPU.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A shader resource is not a C# variable, so <c>ref buffer[index]</c> cannot be
    /// written in shader source. Instead, these static methods take the buffer and the
    /// element index alongside the operand. The buffer argument must name an
    /// <c>[ShaderResource]</c> field of the shader struct: <c>RWStructuredBuffer&lt;int&gt;</c>
    /// for the <c>int</c> overloads and <c>RWStructuredBuffer&lt;uint&gt;</c> for the
    /// <c>uint</c> and <c>float</c> overloads. Every operation accepts an <c>int</c> or
    /// <c>uint</c> index.
    /// </para>
    /// <para>
    /// The integer operations map directly to <c>InterlockedAdd</c>, <c>InterlockedMin</c>,
    /// <c>InterlockedMax</c>, <c>InterlockedExchange</c>, <c>InterlockedCompareExchange</c>,
    /// <c>InterlockedAnd</c>, <c>InterlockedOr</c> and <c>InterlockedXor</c>. The float
    /// helpers operate on IEEE-754 float bits stored in an <c>RWStructuredBuffer&lt;uint&gt;</c>:
    /// <c>AddFloat</c>, <c>MinFloat</c> and <c>MaxFloat</c> are compare-exchange loops,
    /// <c>ExchangeFloat</c> uses <c>InterlockedExchange</c>, and <c>LoadFloat</c>/<c>StoreFloat</c>
    /// reinterpret through <c>asfloat</c>/<c>asuint</c>. All helpers therefore work on the
    /// backend's default shader model 6.0 and do not need the shader model 6.6 float atomics.
    /// </para>
    /// <para>
    /// Operations that return a value return the value that was at <c>buffer[index]</c>
    /// before the operation, matching the <c>original_value</c> output of the HLSL
    /// intrinsics. <c>CompareExchangeFloat</c> compares bit patterns, so
    /// <c>+0.0f</c> and <c>-0.0f</c> are different values and the comparison is not
    /// numeric (NaN payloads compare by bits as well). <c>MinFloat</c> and
    /// <c>MaxFloat</c> use the HLSL <c>min</c>/<c>max</c> intrinsics inside their
    /// compare-exchange loops, so NaN handling follows HLSL min/max semantics.
    /// </para>
    /// <para>
    /// Interlocked operations do not imply a memory fence. When another thread must
    /// observe the result, synchronize first, for example with
    /// <see cref="Barriers.GroupMemoryBarrierWithGroupSync"/>,
    /// <see cref="Barriers.DeviceMemoryBarrierWithGroupSync"/> or
    /// <see cref="Barriers.AllMemoryBarrierWithGroupSync"/>.
    /// </para>
    /// <para>
    /// Supported destination types are only <c>RWStructuredBuffer&lt;int&gt;</c> and
    /// <c>RWStructuredBuffer&lt;uint&gt;</c>; typed buffers, byte-address buffers,
    /// groupshared arrays and 64-bit atomics are not exposed. The backend's default
    /// shader model 6.0 is sufficient; the SM 6.6 float atomics are not used.
    /// </para>
    /// </remarks>
    public static class Atomics
    {
        // ---------------------------------------------------------------- int buffers

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AddInt</c>.</summary>
        public static void Add(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AddInt</c>.</summary>
        public static void Add(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c> and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnInt</c>.</summary>
        public static int AddReturn(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c> and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnInt</c>.</summary>
        public static int AddReturn(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically stores the signed minimum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MinInt</c>.</summary>
        public static void Min(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically stores the signed minimum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MinInt</c>.</summary>
        public static void Min(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically stores the signed maximum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MaxInt</c>.</summary>
        public static void Max(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically stores the signed maximum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MaxInt</c>.</summary>
        public static void Max(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically replaces <c>buffer[index]</c> with <paramref name="value"/> and returns the previous value. Maps to <c>DivisionAtomics_ExchangeInt</c>.</summary>
        public static int Exchange(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically replaces <c>buffer[index]</c> with <paramref name="value"/> and returns the previous value. Maps to <c>DivisionAtomics_ExchangeInt</c>.</summary>
        public static int Exchange(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares <c>buffer[index]</c> with <paramref name="compare"/>; if equal, replaces it with
        /// <paramref name="value"/>. Returns the previous value. Maps to <c>DivisionAtomics_CompareExchangeInt</c>.
        /// </summary>
        public static int CompareExchange(RWStructuredBuffer<int> buffer, uint index, int compare, int value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares <c>buffer[index]</c> with <paramref name="compare"/>; if equal, replaces it with
        /// <paramref name="value"/>. Returns the previous value. Maps to <c>DivisionAtomics_CompareExchangeInt</c>.
        /// </summary>
        public static int CompareExchange(RWStructuredBuffer<int> buffer, int index, int compare, int value) => throw new NotSupportedException();

        /// <summary>Atomically ANDs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AndInt</c>.</summary>
        public static void And(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically ANDs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AndInt</c>.</summary>
        public static void And(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically ORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_OrInt</c>.</summary>
        public static void Or(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically ORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_OrInt</c>.</summary>
        public static void Or(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        /// <summary>Atomically XORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_XorInt</c>.</summary>
        public static void Xor(RWStructuredBuffer<int> buffer, uint index, int value) => throw new NotSupportedException();

        /// <summary>Atomically XORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_XorInt</c>.</summary>
        public static void Xor(RWStructuredBuffer<int> buffer, int index, int value) => throw new NotSupportedException();

        // --------------------------------------------------------------- uint buffers

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AddUInt</c>.</summary>
        public static void Add(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AddUInt</c>.</summary>
        public static void Add(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c> and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnUInt</c>.</summary>
        public static uint AddReturn(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically adds <paramref name="value"/> to <c>buffer[index]</c> and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnUInt</c>.</summary>
        public static uint AddReturn(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically stores the unsigned minimum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MinUInt</c>.</summary>
        public static void Min(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically stores the unsigned minimum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MinUInt</c>.</summary>
        public static void Min(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically stores the unsigned maximum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MaxUInt</c>.</summary>
        public static void Max(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically stores the unsigned maximum of <c>buffer[index]</c> and <paramref name="value"/>. Maps to <c>DivisionAtomics_MaxUInt</c>.</summary>
        public static void Max(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically replaces <c>buffer[index]</c> with <paramref name="value"/> and returns the previous value. Maps to <c>DivisionAtomics_ExchangeUInt</c>.</summary>
        public static uint Exchange(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically replaces <c>buffer[index]</c> with <paramref name="value"/> and returns the previous value. Maps to <c>DivisionAtomics_ExchangeUInt</c>.</summary>
        public static uint Exchange(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares <c>buffer[index]</c> with <paramref name="compare"/>; if equal, replaces it with
        /// <paramref name="value"/>. Returns the previous value. Maps to <c>DivisionAtomics_CompareExchangeUInt</c>.
        /// </summary>
        public static uint CompareExchange(RWStructuredBuffer<uint> buffer, uint index, uint compare, uint value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares <c>buffer[index]</c> with <paramref name="compare"/>; if equal, replaces it with
        /// <paramref name="value"/>. Returns the previous value. Maps to <c>DivisionAtomics_CompareExchangeUInt</c>.
        /// </summary>
        public static uint CompareExchange(RWStructuredBuffer<uint> buffer, int index, uint compare, uint value) => throw new NotSupportedException();

        /// <summary>Atomically ANDs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AndUInt</c>.</summary>
        public static void And(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically ANDs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_AndUInt</c>.</summary>
        public static void And(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically ORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_OrUInt</c>.</summary>
        public static void Or(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically ORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_OrUInt</c>.</summary>
        public static void Or(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically XORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_XorUInt</c>.</summary>
        public static void Xor(RWStructuredBuffer<uint> buffer, uint index, uint value) => throw new NotSupportedException();

        /// <summary>Atomically XORs <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_XorUInt</c>.</summary>
        public static void Xor(RWStructuredBuffer<uint> buffer, int index, uint value) => throw new NotSupportedException();

        // ------------------------------------------- float helpers on uint bit patterns

        /// <summary>
        /// Atomically adds the float <paramref name="value"/> to the float stored in <c>buffer[index]</c> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_AddFloat</c>.
        /// </summary>
        public static void AddFloat(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically adds the float <paramref name="value"/> to the float stored in <c>buffer[index]</c> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_AddFloat</c>.
        /// </summary>
        public static void AddFloat(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically adds the float <paramref name="value"/> to the float stored in <c>buffer[index]</c> using a
        /// compare-exchange loop and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnFloat</c>.
        /// </summary>
        public static float AddFloatReturn(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically adds the float <paramref name="value"/> to the float stored in <c>buffer[index]</c> using a
        /// compare-exchange loop and returns the value before the add. Maps to <c>DivisionAtomics_AddReturnFloat</c>.
        /// </summary>
        public static float AddFloatReturn(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically stores the minimum of the float in <c>buffer[index]</c> and <paramref name="value"/> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_MinFloat</c>.
        /// </summary>
        public static void MinFloat(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically stores the minimum of the float in <c>buffer[index]</c> and <paramref name="value"/> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_MinFloat</c>.
        /// </summary>
        public static void MinFloat(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically stores the maximum of the float in <c>buffer[index]</c> and <paramref name="value"/> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_MaxFloat</c>.
        /// </summary>
        public static void MaxFloat(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically stores the maximum of the float in <c>buffer[index]</c> and <paramref name="value"/> using a
        /// compare-exchange loop. Maps to <c>DivisionAtomics_MaxFloat</c>.
        /// </summary>
        public static void MaxFloat(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically replaces the float in <c>buffer[index]</c> with <paramref name="value"/> and returns the previous
        /// float. Maps to <c>DivisionAtomics_ExchangeFloat</c>.
        /// </summary>
        public static float ExchangeFloat(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically replaces the float in <c>buffer[index]</c> with <paramref name="value"/> and returns the previous
        /// float. Maps to <c>DivisionAtomics_ExchangeFloat</c>.
        /// </summary>
        public static float ExchangeFloat(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares the float bits in <c>buffer[index]</c> with the bits of <paramref name="compare"/>; if
        /// equal, stores <paramref name="value"/>. Returns the previous float. Maps to
        /// <c>DivisionAtomics_CompareExchangeFloat</c>.
        /// </summary>
        public static float CompareExchangeFloat(RWStructuredBuffer<uint> buffer, uint index, float compare, float value) => throw new NotSupportedException();

        /// <summary>
        /// Atomically compares the float bits in <c>buffer[index]</c> with the bits of <paramref name="compare"/>; if
        /// equal, stores <paramref name="value"/>. Returns the previous float. Maps to
        /// <c>DivisionAtomics_CompareExchangeFloat</c>.
        /// </summary>
        public static float CompareExchangeFloat(RWStructuredBuffer<uint> buffer, int index, float compare, float value) => throw new NotSupportedException();

        /// <summary>Loads the float stored as bits in <c>buffer[index]</c>. Maps to <c>DivisionAtomics_LoadFloat</c>.</summary>
        public static float LoadFloat(RWStructuredBuffer<uint> buffer, uint index) => throw new NotSupportedException();

        /// <summary>Loads the float stored as bits in <c>buffer[index]</c>. Maps to <c>DivisionAtomics_LoadFloat</c>.</summary>
        public static float LoadFloat(RWStructuredBuffer<uint> buffer, int index) => throw new NotSupportedException();

        /// <summary>Stores the bits of <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_StoreFloat</c>.</summary>
        public static void StoreFloat(RWStructuredBuffer<uint> buffer, uint index, float value) => throw new NotSupportedException();

        /// <summary>Stores the bits of <paramref name="value"/> into <c>buffer[index]</c>. Maps to <c>DivisionAtomics_StoreFloat</c>.</summary>
        public static void StoreFloat(RWStructuredBuffer<uint> buffer, int index, float value) => throw new NotSupportedException();
    }
}
