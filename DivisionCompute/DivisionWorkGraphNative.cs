//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Runtime.InteropServices;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// Creates a Direct3D 12 work graph state object.
    /// </summary>
    /// <remarks>
    /// Vortice 3.8.3 exposes <c>WorkGraphDescription</c> and the command-list work
    /// graph APIs, but not a marshallable state-subobject description for
    /// <c>D3D12_STATE_SUBOBJECT_TYPE_WORK_GRAPH</c>. This helper builds the native
    /// descriptor and calls the documented <c>ID3D12Device5::CreateStateObject</c>
    /// slot (vtable index 62, matching Vortice's own generated binding for that method).
    /// </remarks>
    internal static unsafe class DivisionWorkGraphNative
    {
        private const int StateObjectTypeExecutable = 4;
        private const int SubObjectTypeGlobalRootSignature = 1;
        private const int SubObjectTypeDxilLibrary = 5;
        private const int SubObjectTypeWorkGraph = 13;
        private const uint WorkGraphFlagIncludeAllAvailableNodes = 1;
        private const int CreateStateObjectVTableSlot = 62;
        private const int DispatchGraphVTableSlot = 85;
        private const int DispatchModeNodeCpuInput = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeShaderBytecode
        {
            public void* Data;
            public nuint Length;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeDxilLibrary
        {
            public NativeShaderBytecode Bytecode;
            public uint NumExports;
            public IntPtr Exports;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeGlobalRootSignature
        {
            public IntPtr RootSignature;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeWorkGraph
        {
            public IntPtr ProgramName;
            public uint Flags;
            public uint NumEntrypoints;
            public IntPtr Entrypoints;
            public uint NumExplicitlyDefinedNodes;
            public IntPtr ExplicitlyDefinedNodes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeStateSubObject
        {
            public int Type;
            public IntPtr Description;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeStateObject
        {
            public int Type;
            public uint NumSubObjects;
            public IntPtr SubObjects;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeNodeCpuInput
        {
            public uint EntrypointIndex;
            public uint NumRecords;
            public IntPtr Records;
            public ulong RecordStrideInBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeDispatchGraph
        {
            public int Mode;
            public int Padding;
            public NativeNodeCpuInput NodeCpuInput;
        }

        internal static ID3D12StateObject Create(
            DivisionComputeContext context,
            byte[] libraryBytecode,
            ID3D12RootSignature rootSignature,
            string programName)
        {
            ArgumentNullException.ThrowIfNull(libraryBytecode);
            ArgumentNullException.ThrowIfNull(rootSignature);
            ArgumentException.ThrowIfNullOrEmpty(programName);

            IntPtr programNamePointer = Marshal.StringToHGlobalUni(programName);
            try
            {
                fixed (byte* bytecodePointer = libraryBytecode)
                {
                    var library = new NativeDxilLibrary
                    {
                        Bytecode = new NativeShaderBytecode
                        {
                            Data = bytecodePointer,
                            Length = (nuint)libraryBytecode.Length,
                        },
                        NumExports = 0,
                        Exports = IntPtr.Zero,
                    };

                    var root = new NativeGlobalRootSignature
                    {
                        RootSignature = rootSignature.NativePointer,
                    };

                    var workGraph = new NativeWorkGraph
                    {
                        ProgramName = programNamePointer,
                        Flags = WorkGraphFlagIncludeAllAvailableNodes,
                        NumEntrypoints = 0,
                        Entrypoints = IntPtr.Zero,
                        NumExplicitlyDefinedNodes = 0,
                        ExplicitlyDefinedNodes = IntPtr.Zero,
                    };

                    var subObjects = stackalloc NativeStateSubObject[3];
                    subObjects[0] = new NativeStateSubObject
                    {
                        Type = SubObjectTypeGlobalRootSignature,
                        Description = (IntPtr)(&root),
                    };
                    subObjects[1] = new NativeStateSubObject
                    {
                        Type = SubObjectTypeDxilLibrary,
                        Description = (IntPtr)(&library),
                    };
                    subObjects[2] = new NativeStateSubObject
                    {
                        Type = SubObjectTypeWorkGraph,
                        Description = (IntPtr)(&workGraph),
                    };

                    var stateObject = new NativeStateObject
                    {
                        Type = StateObjectTypeExecutable,
                        NumSubObjects = 3,
                        SubObjects = (IntPtr)subObjects,
                    };

                    using ID3D12Device5 device5 = context.Device.QueryInterface<ID3D12Device5>();
                    nint* vtable = *(nint**)device5.NativePointer;
                    nint createStateObject = vtable[CreateStateObjectVTableSlot];

                    Guid iid = typeof(ID3D12StateObject).GUID;
                    IntPtr stateObjectPointer = IntPtr.Zero;

                    int hr = ((delegate* unmanaged[Stdcall]<nint, NativeStateObject*, Guid*, IntPtr*, int>)createStateObject)(
                        device5.NativePointer,
                        &stateObject,
                        &iid,
                        &stateObjectPointer);

                    if (hr < 0)
                    {
                        throw new InvalidOperationException(
                            $"ID3D12Device5::CreateStateObject failed with HRESULT 0x{hr:X8}. " +
                            "Enable the Direct3D 12 debug layer to see the detailed validation message.");
                    }

                    return new ID3D12StateObject(stateObjectPointer);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(programNamePointer);
            }
        }

        /// <summary>
        /// Calls <c>ID3D12GraphicsCommandList10::DispatchGraph</c> with a
        /// CPU-input descriptor. Vortice 3.8.3's generated wrapper for this method
        /// marshals an empty native struct, so the call is made directly here.
        /// </summary>
        internal static void DispatchGraph(
            ID3D12GraphicsCommandList10 commandList,
            uint entrypointIndex,
            uint numRecords,
            ulong recordStrideInBytes,
            IntPtr records)
        {
            ArgumentNullException.ThrowIfNull(commandList);

            var dispatch = new NativeDispatchGraph
            {
                Mode = DispatchModeNodeCpuInput,
                NodeCpuInput = new NativeNodeCpuInput
                {
                    EntrypointIndex = entrypointIndex,
                    NumRecords = numRecords,
                    Records = records,
                    RecordStrideInBytes = recordStrideInBytes,
                },
            };

            nint* vtable = *(nint**)commandList.NativePointer;
            nint dispatchGraph = vtable[DispatchGraphVTableSlot];
            ((delegate* unmanaged[Stdcall]<nint, NativeDispatchGraph*, void>)dispatchGraph)(
                commandList.NativePointer,
                &dispatch);
        }
    }
}
