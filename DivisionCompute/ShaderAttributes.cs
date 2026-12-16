//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Runtime.CompilerServices;

namespace DivisionEngine
{
    /// <summary>
    /// Marks a struct as a compute shader that DivisionTranslate can translate
    /// to HLSL and run on the GPU.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When applied without arguments (<c>[Shader]</c>), the compiler injects the
    /// source file path via <see cref="CallerFilePathAttribute"/>. That path is
    /// absolute at build time, and DivisionTranslate falls back to searching for
    /// the shader by filename if the absolute path is stale (for example, after
    /// the project has been moved to another machine).
    /// </para>
    /// <para>
    /// You may also pass an explicit path - either absolute or relative - such as
    /// <c>[Shader("Shaders/MyShader.cs")]</c>. Relative paths are resolved
    /// against the app base directory, the containing assembly's directory, the
    /// nearest project root, and the current working directory, in that order.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Struct)]
    public class ShaderAttribute([CallerFilePath] string sourceFilePath = "") : Attribute
    {
        /// <summary>
        /// Absolute or relative path to the C# file containing the shader struct.
        /// </summary>
        /// <remarks>
        /// Populated automatically from <see cref="CallerFilePathAttribute"/> when
        /// no argument is passed to the attribute. Set explicitly to override the
        /// auto-detected path.
        /// </remarks>
        public string SourceFilePath { get; set; } = sourceFilePath;

        /// <summary>
        /// When <c>false</c>, the DivisionCompute source generator skips this struct,
        /// so it is always translated by the runtime Roslyn translator.
        /// </summary>
        /// <remarks>
        /// Use this for shaders that only exist to test diagnostics, for shaders whose
        /// code is generated at runtime, or during hot reload when the source on disk
        /// is ahead of the built assembly. The default is <c>true</c>.
        /// </remarks>
        public bool GenerateDescriptor { get; set; } = true;
    }

    /// <summary>
    /// Marks a method inside a <see cref="ShaderAttribute"/>-decorated struct as a
    /// dispatchable GPU kernel. The method's body is translated to HLSL and compiled
    /// as a compute shader entry point.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The decorated method must return <c>void</c> and take a single
    /// <c>uint3 id</c> parameter (the dispatch thread ID). It will be emitted as
    /// <c>void MethodName(uint3 id : SV_DispatchThreadID)</c> in the generated HLSL.
    /// </para>
    /// <para>
    /// The thread-group size specified by this attribute is emitted as the
    /// <c>[numthreads(x, y, z)]</c> attribute above the HLSL entry point and is
    /// read back at dispatch time so <see cref="DivisionShader.Dispatch(int, uint, uint, uint)"/> can
    /// compute total thread counts.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method)]
    public class KernelAttribute : Attribute
    {
        /// <summary>
        /// Number of threads along X per thread group. Defaults to 64.
        /// </summary>
        public int ThreadsX { get; set; } = 64;

        /// <summary>
        /// Number of threads along Y per thread group. Defaults to 1.
        /// </summary>
        public int ThreadsY { get; set; } = 1;

        /// <summary>
        /// Number of threads along Z per thread group. Defaults to 1.
        /// </summary>
        public int ThreadsZ { get; set; } = 1;

        /// <summary>
        /// Creates a kernel attribute with a default thread-group size of 64 × 1 × 1.
        /// </summary>
        public KernelAttribute()
        {
            ThreadsX = 64;
            ThreadsY = 1;
            ThreadsZ = 1;
        }

        /// <summary>
        /// Creates a kernel attribute with an explicit thread-group size.
        /// </summary>
        /// <param name="threadsX">Number of threads along X per thread group.</param>
        /// <param name="threadsY">Number of threads along Y per thread group.</param>
        /// <param name="threadsZ">Number of threads along Z per thread group.</param>
        public KernelAttribute(int threadsX, int threadsY, int threadsZ)
        {
            ThreadsX = threadsX;
            ThreadsY = threadsY;
            ThreadsZ = threadsZ;
        }
    }

    /// <summary>
    /// Marks a field inside a <see cref="ShaderAttribute"/>-decorated struct as a
    /// GPU resource (texture, buffer, or sampler). The field's declared type
    /// determines which HLSL resource type it translates to, and the fields are
    /// assigned register slots in declaration order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order of <c>[ShaderResource]</c> fields in the struct determines the
    /// HLSL register slots. UAVs are bound to <c>u0</c>, <c>u1</c>, … and SRVs to
    /// <c>t0</c>, <c>t1</c>, … . This layout is mirrored on the CPU side by
    /// <see cref="DivisionComputeContext.GetResourceLayout(Type)"/>, so reordering
    /// fields shifts their slots - keep SRV and UAV counts stable when possible
    /// to avoid rebinding surprises.
    /// </para>
    /// <para>
    /// Fields <b>without</b> this attribute are shader uniforms. They are packed
    /// into <c>cbuffer DivisionParams</c> at <c>b0</c> and set by name with
    /// <see cref="DivisionShader.SetFloat(string, float)"/> and friends, the same
    /// way a Unity compute shader is driven.
    /// </para>
    /// <para>
    /// The <see cref="Slot"/> and <see cref="Type"/> properties are reserved for
    /// future explicit-slot support. Currently the runtime derives both from the
    /// field's position and declared type.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field)]
    public class ShaderResourceAttribute : Attribute
    {
        /// <summary>
        /// Reserved. When set, will override the auto-assigned register slot.
        /// Currently ignored by the translator, which always uses declaration order.
        /// </summary>
        public int Slot { get; set; }

        /// <summary>
        /// Reserved. When set, will hint at the expected resource category.
        /// Currently ignored; the translator infers the category from the field's type.
        /// </summary>
        public ShaderResourceType Type { get; set; }
    }

    /// <summary>
    /// Categorizes the kind of GPU resource a <see cref="ShaderResourceAttribute"/>
    /// field represents. Reserved for future explicit-slot declarations; the
    /// translator currently infers this from the field's declared type.
    /// </summary>
    public enum ShaderResourceType
    {
        /// <summary>
        /// Typed buffer: <c>Buffer&lt;T&gt;</c> / <c>RWBuffer&lt;T&gt;</c>.
        /// </summary>
        Buffer,

        /// <summary>
        /// 2D texture: <c>Texture2D&lt;T&gt;</c> / <c>RWTexture2D&lt;T&gt;</c>.
        /// </summary>
        Texture2D,

        /// <summary>
        /// 3D texture: <c>Texture3D&lt;T&gt;</c> / <c>RWTexture3D&lt;T&gt;</c>.
        /// </summary>
        Texture3D,

        /// <summary>
        /// Sampler state.</summary>
        Sampler,

        /// <summary>
        /// Structured buffer: <c>StructuredBuffer&lt;T&gt;</c> / <c>RWStructuredBuffer&lt;T&gt;</c>.
        /// </summary>
        StructuredBuffer,
    }

    /// <summary>
    /// The launch mode of a work graph node.
    /// </summary>
    public enum NodeLaunchType
    {
        /// <summary>One dispatch grid of thread groups per input record.</summary>
        Broadcasting,
        /// <summary>One thread group per one or more coalesced input records.</summary>
        Coalescing,
        /// <summary>One thread per input record.</summary>
        Thread,
    }

    /// <summary>
    /// Marks a struct as a work graph: methods decorated with <see cref="NodeAttribute"/>
    /// become node shaders compiled into one DXIL library.
    /// </summary>
    [AttributeUsage(AttributeTargets.Struct)]
    public class WorkGraphAttribute([CallerFilePath] string sourceFilePath = "") : Attribute
    {
        /// <summary>Source file path, populated automatically by the compiler.</summary>
        public string SourceFilePath { get; set; } = sourceFilePath;

        /// <summary>Set false to always translate this work graph at runtime.</summary>
        public bool GenerateDescriptor { get; set; } = true;
    }

    /// <summary>
    /// Marks a method inside a <see cref="WorkGraphAttribute"/> struct as a work graph node.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public class NodeAttribute : Attribute
    {
        /// <summary>Launch mode. Defaults to <see cref="NodeLaunchType.Broadcasting"/>.</summary>
        public NodeLaunchType Launch { get; set; } = NodeLaunchType.Broadcasting;

        /// <summary>Emits <c>[NodeIsProgramEntry]</c> so the node can be launched from a command list.</summary>
        public bool IsProgramEntry { get; set; }

        /// <summary>Optional node name. Defaults to the C# method name.</summary>
        public string? NodeId { get; set; }

        /// <summary>Thread group X size for broadcasting/coalescing nodes.</summary>
        public int ThreadsX { get; set; } = 64;
        /// <summary>Thread group Y size for broadcasting/coalescing nodes.</summary>
        public int ThreadsY { get; set; } = 1;
        /// <summary>Thread group Z size for broadcasting/coalescing nodes.</summary>
        public int ThreadsZ { get; set; } = 1;

        /// <summary>Fixed dispatch grid X size for broadcasting nodes.</summary>
        public int DispatchX { get; set; } = 1;
        /// <summary>Fixed dispatch grid Y size for broadcasting nodes.</summary>
        public int DispatchY { get; set; } = 1;
        /// <summary>Fixed dispatch grid Z size for broadcasting nodes.</summary>
        public int DispatchZ { get; set; } = 1;

        /// <summary>Emits <c>[NodeMaxRecursionDepth(n)]</c> when greater than zero.</summary>
        public int MaxRecursionDepth { get; set; }
    }

    /// <summary>
    /// Marks a work-graph IO parameter with <c>[MaxRecords(count)]</c>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class MaxRecordsAttribute : Attribute
    {
        /// <summary>Creates the attribute with the given record budget.</summary>
        public MaxRecordsAttribute(int count) => Count = count;

        /// <summary>The maximum number of records.</summary>
        public int Count { get; }
    }

    /// <summary>
    /// Sets the HLSL <c>[NodeArraySize(count)]</c> on a node output array parameter.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class NodeArraySizeAttribute : Attribute
    {
        /// <summary>Creates the attribute with the array length.</summary>
        public NodeArraySizeAttribute(int count) => Count = count;

        /// <summary>Number of output nodes in the array.</summary>
        public int Count { get; }
    }

    /// <summary>
    /// Overrides the HLSL node name of a node method or output parameter.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Parameter)]
    public sealed class NodeIdAttribute : Attribute
    {
        /// <summary>Creates the attribute with a node name.</summary>
        public NodeIdAttribute(string name) => Name = name;

        /// <summary>Creates the attribute with a node name and array index.</summary>
        public NodeIdAttribute(string name, uint arrayIndex)
        {
            Name = name;
            ArrayIndex = arrayIndex;
        }

        /// <summary>The HLSL node name.</summary>
        public string Name { get; }

        /// <summary>The node array index.</summary>
        public uint ArrayIndex { get; }
    }

    /// <summary>
    /// Declares a module-scope <c>groupshared</c> array on a shader struct.
    /// </summary>
    /// <remarks>
    /// Apply it to a C# array field: <c>[GroupShared(64)] public float[] scratch;</c>
    /// becomes <c>groupshared float scratch[64];</c>. The field is not a uniform.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class GroupSharedAttribute : Attribute
    {
        /// <summary>Creates the attribute with the array length.</summary>
        public GroupSharedAttribute(int count) => Count = count;

        /// <summary>Number of elements in the groupshared array.</summary>
        public int Count { get; }
    }

    /// <summary>
    /// Emits the HLSL <c>[noinline]</c> attribute on a translated shader function.
    /// </summary>
    /// <remarks>
    /// Apply it to a C# helper method in a <see cref="ShaderAttribute"/>-decorated struct
    /// to keep the function as a real DXIL call instead of inlining it at every call site.
    /// DXC rejects vector or struct parameters on <c>[noinline]</c> functions in DXIL
    /// validation, so give an outlined function scalar parameters only.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class NoInlineAttribute : Attribute
    {
    }

    /// <summary>System values a work graph node parameter can receive.</summary>
    public enum NodeSystemValue
    {
        /// <summary><c>SV_DispatchThreadID</c>.</summary>
        DispatchThreadID,
        /// <summary><c>SV_GroupThreadID</c>.</summary>
        GroupThreadID,
        /// <summary><c>SV_GroupIndex</c>.</summary>
        GroupIndex,
        /// <summary><c>SV_GroupID</c>.</summary>
        GroupID,
    }

    /// <summary>
    /// Declares a work graph node method parameter as an HLSL system value.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class SystemValueAttribute : Attribute
    {
        /// <summary>Creates the attribute with the system value.</summary>
        public SystemValueAttribute(NodeSystemValue value) => Value = value;

        /// <summary>The system value.</summary>
        public NodeSystemValue Value { get; }
    }
}
