//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;

namespace DivisionEngine.Graphics
{
    // These types exist only so work graph node methods compile as C#. The translator
    // maps each type and method directly to its HLSL work graph counterpart; nothing
    // here is executed on the CPU.

    /// <summary>HLSL <c>NodeOutput&lt;T&gt;</c>: a single output node.</summary>
    public sealed class NodeOutput<T> where T : unmanaged
    {
        /// <summary>Requests per-thread output records. HLSL <c>GetThreadNodeOutputRecords</c>.</summary>
        public ThreadNodeOutputRecords<T> GetThreadNodeOutputRecords(uint numRecordsForThisThread)
            => throw new NotSupportedException();

        /// <summary>Requests group-shared output records. HLSL <c>GetGroupNodeOutputRecords</c>.</summary>
        public GroupNodeOutputRecords<T> GetGroupNodeOutputRecords(uint numRecords)
            => throw new NotSupportedException();

        /// <summary>HLSL <c>IsValid</c>.</summary>
        public bool IsValid() => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>NodeOutputArray&lt;T&gt;</c>: an addressable array of output nodes.</summary>
    public sealed class NodeOutputArray<T> where T : unmanaged
    {
        /// <summary>Indexes an output node.</summary>
        public NodeOutput<T> this[uint index] => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>EmptyNodeOutput</c>: an output with zero-sized records.</summary>
    public sealed class EmptyNodeOutput
    {
        /// <summary>HLSL <c>GroupIncrementOutputCount</c>.</summary>
        public void GroupIncrementOutputCount(uint count) => throw new NotSupportedException();

        /// <summary>HLSL <c>ThreadIncrementOutputCount</c>.</summary>
        public void ThreadIncrementOutputCount(uint count) => throw new NotSupportedException();

        /// <summary>HLSL <c>IsValid</c>.</summary>
        public bool IsValid() => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>EmptyNodeOutputArray</c>.</summary>
    public sealed class EmptyNodeOutputArray
    {
        /// <summary>Indexes an empty output node.</summary>
        public EmptyNodeOutput this[uint index] => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>ThreadNodeOutputRecords&lt;T&gt;</c>.</summary>
    public sealed class ThreadNodeOutputRecords<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses a record. HLSL <c>Get</c>.</summary>
        public ref T Get(int index = 0) => ref _value;

        /// <summary>Accesses a record.</summary>
        public ref T this[int index] => ref _value;

        /// <summary>Completes the output. HLSL <c>OutputComplete</c>.</summary>
        public void OutputComplete() => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>GroupNodeOutputRecords&lt;T&gt;</c>.</summary>
    public sealed class GroupNodeOutputRecords<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses a record. HLSL <c>Get</c>.</summary>
        public ref T Get(int index = 0) => ref _value;

        /// <summary>Accesses a record.</summary>
        public ref T this[int index] => ref _value;

        /// <summary>Completes the output. HLSL <c>OutputComplete</c>.</summary>
        public void OutputComplete() => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>DispatchNodeInputRecord&lt;T&gt;</c>.</summary>
    public sealed class DispatchNodeInputRecord<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses the input record. HLSL <c>Get</c>.</summary>
        public ref T Get() => ref _value;
    }

    /// <summary>HLSL <c>RWDispatchNodeInputRecord&lt;T&gt;</c>.</summary>
    public sealed class RWDispatchNodeInputRecord<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses the input record. HLSL <c>Get</c>.</summary>
        public ref T Get() => ref _value;

        /// <summary>HLSL <c>FinishedCrossGroupSharing</c>.</summary>
        public bool FinishedCrossGroupSharing() => throw new NotSupportedException();
    }

    /// <summary>HLSL <c>ThreadNodeInputRecord&lt;T&gt;</c>.</summary>
    public sealed class ThreadNodeInputRecord<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses the input record. HLSL <c>Get</c>.</summary>
        public ref T Get() => ref _value;
    }

    /// <summary>HLSL <c>RWThreadNodeInputRecord&lt;T&gt;</c>.</summary>
    public sealed class RWThreadNodeInputRecord<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Accesses the input record. HLSL <c>Get</c>.</summary>
        public ref T Get() => ref _value;
    }

    /// <summary>HLSL <c>GroupNodeInputRecords&lt;T&gt;</c>.</summary>
    public sealed class GroupNodeInputRecords<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Number of coalesced records. HLSL <c>Count</c>.</summary>
        public uint Count() => throw new NotSupportedException();

        /// <summary>Accesses a record. HLSL <c>Get</c>.</summary>
        public ref T Get(int index = 0) => ref _value;

        /// <summary>Accesses a record.</summary>
        public ref T this[int index] => ref _value;
    }

    /// <summary>HLSL <c>RWGroupNodeInputRecords&lt;T&gt;</c>.</summary>
    public sealed class RWGroupNodeInputRecords<T> where T : unmanaged
    {
        private T _value;

        /// <summary>Number of coalesced records. HLSL <c>Count</c>.</summary>
        public uint Count() => throw new NotSupportedException();

        /// <summary>Accesses a record. HLSL <c>Get</c>.</summary>
        public ref T Get(int index = 0) => ref _value;

        /// <summary>Accesses a record.</summary>
        public ref T this[int index] => ref _value;
    }

    /// <summary>HLSL <c>EmptyNodeInput</c>.</summary>
    public sealed class EmptyNodeInput
    {
        /// <summary>Number of empty coalesced inputs. HLSL <c>Count</c>.</summary>
        public uint Count() => throw new NotSupportedException();
    }
}
