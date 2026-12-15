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
public struct WaveMoreShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x;
        uint value = lane + 1u;
        uint wavePos = Wave.GetLaneIndex();
        uint waveSize = Wave.GetLaneCount();

        uint product = Wave.ActiveProduct(value);
        uint bitAnd = Wave.ActiveBitAnd(value);
        uint bitOr = Wave.ActiveBitOr(value);
        uint bitXor = Wave.ActiveBitXor(value);
        bool allTrue = Wave.ActiveAllTrue(wavePos < 64u);
        bool anyTrue = Wave.ActiveAnyTrue(wavePos == 0u);
        uint4 ballot = Wave.ActiveBallot(wavePos < 4u);
        uint prefixSum = Wave.PrefixSum(value);
        uint prefixProduct = Wave.PrefixProduct(value);
        uint prefixCount = Wave.PrefixCountBits(true);
        uint readAt0 = Wave.ReadLaneAt(value, 0u);
        uint readFirst = Wave.ReadLaneFirst(value);

        uint b = lane * 16u;
        output[b + 0u] = product;
        output[b + 1u] = bitAnd;
        output[b + 2u] = bitOr;
        output[b + 3u] = bitXor;
        output[b + 4u] = allTrue ? 1u : 0u;
        output[b + 5u] = anyTrue ? 1u : 0u;
        output[b + 6u] = ballot.x;
        output[b + 7u] = ballot.y;
        output[b + 8u] = ballot.z;
        output[b + 9u] = ballot.w;
        output[b + 10u] = prefixSum;
        output[b + 11u] = prefixProduct;
        output[b + 12u] = prefixCount;
        output[b + 13u] = readAt0;
        output[b + 14u] = readFirst;
        output[b + 15u] = waveSize;
    }
}

[Shader]
public struct QuadShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x;
        uint wavePos = Wave.GetLaneIndex();
        uint inQuad = wavePos % 4u;

        uint acrossX = Quad.ReadAcrossX(wavePos);
        uint acrossY = Quad.ReadAcrossY(wavePos);
        uint diagonal = Quad.ReadAcrossDiagonal(wavePos);
        uint laneAt = Quad.ReadLaneAt(wavePos, (int)(inQuad ^ 1u));
        bool any = Quad.Any(inQuad == 0u);
        bool all = Quad.All(inQuad < 4u);
        bool allMinus = Quad.All(inQuad < 3u);

        uint b = lane * 8u;
        output[b + 0u] = acrossX;
        output[b + 1u] = acrossY;
        output[b + 2u] = diagonal;
        output[b + 3u] = laneAt;
        output[b + 4u] = any ? 1u : 0u;
        output[b + 5u] = all ? 1u : 0u;
        output[b + 6u] = allMinus ? 1u : 0u;
        output[b + 7u] = wavePos;
    }
}

[Shader]
public struct WaveMultiPrefixShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x;
        uint wavePos = Wave.GetLaneIndex();
        uint waveSize = Wave.GetLaneCount();
        uint value = wavePos + 1u;
        uint4 mask = Wave.ActiveBallot(true);

        uint sum = Wave.MultiPrefixSum(value, mask);
        uint product = Wave.MultiPrefixProduct(value, mask);
        uint count = Wave.MultiPrefixCountBits(true, mask);

        uint b = lane * 5u;
        output[b + 0u] = sum;
        output[b + 1u] = product;
        output[b + 2u] = count;
        output[b + 3u] = wavePos;
        output[b + 4u] = waveSize;
    }
}

[Shader]
public struct GroupSharedVectorShader
{
    [ShaderResource] public RWStructuredBuffer<float4> output;
    [GroupShared(32)] public float4[] scratch;

    [Kernel(32, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x % 32u;
        scratch[lane] = new float4((float)lane, (float)lane + 1.0f, 0.5f, 2.0f);
        Barriers.GroupMemoryBarrierWithGroupSync();

        if (lane == 0u)
        {
            float4 sum = new float4(0.0f, 0.0f, 0.0f, 0.0f);
            for (uint i = 0u; i < 32u; i++)
                sum += scratch[i];

            output[id.x / 32u] = sum;
        }
    }
}

public struct GroupSharedEntry
{
    public uint value;
    public float weight;
}

[Shader]
public struct GroupSharedStructShader
{
    [ShaderResource] public RWStructuredBuffer<float> output;
    [GroupShared(16)] public GroupSharedEntry[] scratch;

    [Kernel(16, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x % 16u;
        GroupSharedEntry entry = new GroupSharedEntry();
        entry.value = lane;
        entry.weight = (float)lane;
        scratch[lane] = entry;
        Barriers.GroupMemoryBarrierWithGroupSync();

        if (lane == 0u)
        {
            float sum = 0.0f;
            for (uint i = 0u; i < 16u; i++)
                sum += (float)scratch[i].value * scratch[i].weight;

            output[id.x / 16u] = sum;
        }
    }
}

[WorkGraph]
public struct UniformWorkGraph
{
    [ShaderResource] public StructuredBuffer<uint> input;
    [ShaderResource] public RWStructuredBuffer<uint> output;
    public uint add;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 1, DispatchX = 1)]
    public void Root([SystemValue(NodeSystemValue.GroupThreadID)] uint3 gtid)
    {
        if (gtid.x == 0u)
            output[0] = input[0] + add;
    }
}

[WorkGraph]
public struct TwoEntryWorkGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 1, DispatchX = 1)]
    public void A([SystemValue(NodeSystemValue.GroupIndex)] uint groupIndex)
    {
        if (groupIndex == 0u)
            output[0] = 1u;
    }

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 1, DispatchX = 1)]
    public void B([SystemValue(NodeSystemValue.GroupIndex)] uint groupIndex)
    {
        if (groupIndex == 0u)
            output[1] = 2u;
    }
}

[WorkGraph]
public struct CoalescingWorkGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 64, DispatchX = 1)]
    public void Root(
        [SystemValue(NodeSystemValue.DispatchThreadID)] uint3 id,
        [MaxRecords(64)] NodeOutput<WorkGraphPayload> Coalesce)
    {
        ThreadNodeOutputRecords<WorkGraphPayload> record = Coalesce.GetThreadNodeOutputRecords(1);
        record.Get().value = id.x + 1u;
        record.OutputComplete();
    }

    [Node(Launch = NodeLaunchType.Coalescing, ThreadsX = 64, ThreadsY = 1, ThreadsZ = 1)]
    public void Coalesce(
        [MaxRecords(64)] GroupNodeInputRecords<WorkGraphPayload> inputs,
        [SystemValue(NodeSystemValue.GroupThreadID)] uint3 groupThreadId)
    {
        if (groupThreadId.x >= inputs.Count())
            return;

        WorkGraphPayload payload = inputs[(int)groupThreadId.x];
        output[payload.value - 1u] = payload.value * 3u;
    }
}

[WorkGraph]
public struct NodeArrayWorkGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 1, DispatchX = 1)]
    public void Root(
        [SystemValue(NodeSystemValue.GroupThreadID)] uint3 gtid,
        [MaxRecords(2)] [NodeArraySize(2)] NodeOutputArray<WorkGraphPayload> Worker)
    {
        ThreadNodeOutputRecords<WorkGraphPayload> first = Worker[0u].GetThreadNodeOutputRecords(1);
        first.Get().value = 10u;
        first.OutputComplete();

        ThreadNodeOutputRecords<WorkGraphPayload> second = Worker[1u].GetThreadNodeOutputRecords(1);
        second.Get().value = 20u;
        second.OutputComplete();
    }

    [Node(Launch = NodeLaunchType.Thread)]
    [NodeId("Worker", 0u)]
    public void WorkerA(ThreadNodeInputRecord<WorkGraphPayload> input)
    {
        output[0] = input.Get().value;
    }

    [Node(Launch = NodeLaunchType.Thread)]
    [NodeId("Worker", 1u)]
    public void WorkerB(ThreadNodeInputRecord<WorkGraphPayload> input)
    {
        output[1] = input.Get().value;
    }
}
