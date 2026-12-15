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

namespace DivisionCompute.Tests.Shaders;

[Shader]
public struct ScaleShader
{
    [ShaderResource] public RWStructuredBuffer<float> data;
    public float factor;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)data.Length)
            return;

        data[index] = data[index] * factor;
    }
}

[Shader]
public struct AddShader
{
    [ShaderResource] public StructuredBuffer<float> input;
    [ShaderResource] public RWStructuredBuffer<float> output;
    public float offset;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)input.Length)
            return;

        output[index] = input[index] + offset;
    }
}

[Shader]
public struct TypedBufferReadShader
{
    [ShaderResource] public Buffer<uint> input;
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)input.Length)
            return;

        output[index] = input[index] * 2u + 1u;
    }
}

[Shader]
public struct FillTexture2DShader
{
    [ShaderResource] public RWTexture2D<float4> output;
    public float4 color;

    [Kernel(8, 8, 1)]
    public void Execute(uint3 id)
    {
        output[new int2((int)id.x, (int)id.y)] =
            color + new float4((float)id.x, (float)id.y, 0.0f, 1.0f);
    }
}

[Shader]
public struct CopyTexture2DShader
{
    [ShaderResource] public Texture2D<float4> input;
    [ShaderResource] public RWTexture2D<float4> output;

    [Kernel(8, 8, 1)]
    public void Execute(uint3 id)
    {
        uint2 uv = new uint2(id.x, id.y);
        output[uv] = input[uv];
    }
}

[Shader]
public struct FillTexture3DShader
{
    [ShaderResource] public RWTexture3D<float4> output;

    [Kernel(4, 4, 4)]
    public void Execute(uint3 id)
    {
        uint3 coord = new uint3(id.x, id.y, id.z);
        output[coord] = new float4((float)id.x, (float)id.y, (float)id.z, 1.0f);
    }
}

[Shader]
public struct UniformTypesShader
{
    [ShaderResource] public RWStructuredBuffer<float> output;

    public float f;
    public int i;
    public uint u;
    public bool b;
    public float3 v;
    public int2 iv;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        output[0] = f;
        output[1] = (float)i;
        output[2] = (float)u;
        output[3] = b ? 1.0f : 0.0f;
        output[4] = v.x;
        output[5] = v.y;
        output[6] = v.z;
        output[7] = (float)iv.x;
        output[8] = (float)iv.y;
    }
}

[Shader]
public struct UniformPackingShader
{
    [ShaderResource] public RWStructuredBuffer<float> output;

    public float3 a;
    public float b;
    public float4 c;
    public float d;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        output[0] = a.x;
        output[1] = a.y;
        output[2] = a.z;
        output[3] = b;
        output[4] = c.x;
        output[5] = c.y;
        output[6] = c.z;
        output[7] = c.w;
        output[8] = d;
    }
}

[Shader]
public struct GroupSharedSumShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;
    [GroupShared(64)] public uint[] scratch;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x % 64u;
        scratch[lane] = lane + 1u;
        Barriers.GroupMemoryBarrierWithGroupSync();

        if (lane == 0u)
        {
            uint sum = 0u;
            for (uint i = 0u; i < 64u; i++)
                sum += scratch[i];

            output[id.x / 64u] = sum;
        }
    }
}

[Shader]
public struct WaveBasicsShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x;
        uint value = lane + 1u;
        uint sum = Wave.ActiveSum(value);
        uint min = Wave.ActiveMin(value);
        uint max = Wave.ActiveMax(value);
        uint count = Wave.ActiveCountBits(true);
        uint laneIndex = Wave.GetLaneIndex();
        uint laneCount = Wave.GetLaneCount();

        output[lane * 6u + 0u] = sum;
        output[lane * 6u + 1u] = min;
        output[lane * 6u + 2u] = max;
        output[lane * 6u + 3u] = count;
        output[lane * 6u + 4u] = laneIndex;
        output[lane * 6u + 5u] = laneCount;
    }
}

[Shader]
public struct WaveMatchShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x;
        uint wavePos = Wave.GetLaneIndex();
        uint group = wavePos / 4u;
        uint4 mask = Wave.Match(group);

        output[lane * 6u + 0u] = mask.x;
        output[lane * 6u + 1u] = mask.y;
        output[lane * 6u + 2u] = mask.z;
        output[lane * 6u + 3u] = mask.w;
        output[lane * 6u + 4u] = wavePos;
        output[lane * 6u + 5u] = Wave.GetLaneCount();
    }
}

[Shader]
public struct SpinShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;
    public uint iterations;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        uint acc = id.x + 1u;
        for (uint i = 0u; i < iterations; i++)
            acc = acc * 1664525u + 1013904223u;

        output[0] = acc;
    }
}

[Shader]
public struct TwoKernelShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;
    public uint bias;

    [Kernel(1, 1, 1)]
    public void KernelA(uint3 id)
    {
        output[0] = 11u + bias;
    }

    [Kernel(1, 1, 1)]
    public void KernelB(uint3 id)
    {
        output[1] = 22u + bias;
    }
}

[Shader]
public struct CopyBufferShader
{
    [ShaderResource] public StructuredBuffer<uint> input;
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        output[0] = input[0] + 1u;
    }
}

[Shader]
public struct RWTypedBufferShader
{
    [ShaderResource] public RWBuffer<uint> data;
    public uint add;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)data.Length)
            return;

        data[index] = data[index] + add;
    }
}

[Shader(GenerateDescriptor = false)]
public struct RuntimeOnlyShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(1, 1, 1)]
    public void Execute(uint3 id)
    {
        output[0] = 77u;
    }
}

public struct WorkGraphPayload
{
    public uint value;
}

[WorkGraph]
public struct SimpleWorkGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 64, ThreadsY = 1, ThreadsZ = 1, DispatchX = 1, DispatchY = 1, DispatchZ = 1)]
    public void Root(
        [SystemValue(NodeSystemValue.DispatchThreadID)] uint3 id,
        [MaxRecords(64)] NodeOutput<WorkGraphPayload> Child)
    {
        ThreadNodeOutputRecords<WorkGraphPayload> record = Child.GetThreadNodeOutputRecords(1);
        record.Get().value = id.x + 1u;
        record.OutputComplete();
    }

    [Node(Launch = NodeLaunchType.Thread)]
    public void Child(ThreadNodeInputRecord<WorkGraphPayload> input)
    {
        uint value = input.Get().value;
        output[value - 1u] = value * 2u;
    }
}

[WorkGraph]
public struct InputWorkGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 1, DispatchX = 1)]
    public void Root(
        [SystemValue(NodeSystemValue.DispatchThreadID)] uint3 id,
        DispatchNodeInputRecord<WorkGraphPayload> input)
    {
        if (id.x == 0u)
            output[0] = input.Get().value;
    }
}
