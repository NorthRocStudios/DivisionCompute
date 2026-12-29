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
public struct AtomicsIntAddShader
{
    [ShaderResource] public RWStructuredBuffer<int> counters;
    [ShaderResource] public RWStructuredBuffer<int> returns;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        returns[id.x] = Atomics.AddReturn(counters, 0, 1);
        Atomics.Add(counters, 1u, 1);
    }
}

[Shader]
public struct AtomicsIntMinMaxShader
{
    [ShaderResource] public RWStructuredBuffer<int> state;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        int value = (int)((id.x * 2654435761u) % 2000001u) - 1000000;
        Atomics.Min(state, 0, value);
        Atomics.Max(state, 1, value);

        if (id.x == 0u)
        {
            Atomics.Min(state, 2, int.MinValue);
            Atomics.Max(state, 3, int.MaxValue);
            Atomics.Min(state, 4, int.MaxValue);
            Atomics.Max(state, 5, int.MinValue);
        }
    }
}

[Shader]
public struct AtomicsIntBitwiseShader
{
    [ShaderResource] public RWStructuredBuffer<int> state;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        int bit = (int)(id.x % 32u);
        int mask = 1 << bit;
        Atomics.And(state, 0, ~mask);
        Atomics.Or(state, 1, mask);
        Atomics.Xor(state, 2, mask);
    }
}

[Shader]
public struct AtomicsIntExchangeShader
{
    [ShaderResource] public RWStructuredBuffer<int> state;
    [ShaderResource] public RWStructuredBuffer<int> claims;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        claims[id.x] = Atomics.Exchange(state, 0u, (int)id.x + 1);
    }
}

[Shader]
public struct AtomicsIntCompareExchangeShader
{
    [ShaderResource] public RWStructuredBuffer<int> state;
    [ShaderResource] public RWStructuredBuffer<int> output;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        uint n = 4096u;
        int lockPrevious = Atomics.CompareExchange(state, 0, 0, 1);

        int ticket = -1;
        while (true)
        {
            int observed = state[1];
            int previous = Atomics.CompareExchange(state, 1, observed, observed + 1);
            if (previous == observed)
            {
                ticket = observed;
                break;
            }
        }

        output[id.x] = lockPrevious;
        output[n + id.x] = ticket;
    }
}

[Shader]
public struct AtomicsUIntShader
{
    [ShaderResource] public RWStructuredBuffer<uint> state;
    [ShaderResource] public RWStructuredBuffer<uint> returns;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        uint n = 4096u;
        uint value = id.x * 2654435761u + 12345u;

        Atomics.Add(state, 0, 1u);
        returns[id.x] = Atomics.AddReturn(state, 1, 1u);
        Atomics.Min(state, 2u, value);
        Atomics.Max(state, 3u, value);
        returns[n + id.x] = Atomics.Exchange(state, 4u, id.x + 1u);
        returns[2u * n + id.x] = Atomics.CompareExchange(state, 5u, 0u, 1u);

        uint bit = 1u << (int)(id.x % 32u);
        Atomics.And(state, 6u, ~bit);
        Atomics.Or(state, 7u, bit);
        Atomics.Xor(state, 8u, bit);

        uint ticket = 0u;
        while (true)
        {
            uint observed = state[9];
            uint previous = Atomics.CompareExchange(state, 9u, observed, observed + 1u);
            if (previous == observed)
            {
                ticket = observed;
                break;
            }
        }

        returns[3u * n + id.x] = ticket;
    }
}

[Shader]
public struct AtomicsFloatShader
{
    [ShaderResource] public RWStructuredBuffer<uint> state;
    [ShaderResource] public RWStructuredBuffer<uint> bits;
    [ShaderResource] public RWStructuredBuffer<float> output;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        uint n = 65536u;
        float value = (float)(id.x % 2001u) - 1000.0f;

        Atomics.AddFloat(state, 0, 1.0f);
        float addPrevious = Atomics.AddFloatReturn(state, 1, 1.0f);
        Atomics.MinFloat(state, 2, value);
        Atomics.MaxFloat(state, 3, value);
        float exchangePrevious = Atomics.ExchangeFloat(state, 4, (float)(id.x + 1u));
        float lockPrevious = Atomics.CompareExchangeFloat(state, 5, 0.0f, 1.0f);

        float loaded = Atomics.LoadFloat(bits, id.x);
        Atomics.StoreFloat(bits, id.x, loaded + 1.0f);

        output[id.x] = addPrevious;
        output[n + id.x] = exchangePrevious;
        output[2u * n + id.x] = lockPrevious;
        output[3u * n + id.x] = loaded;
    }
}

[Shader]
public struct AtomicsGroupBarrierShader
{
    [ShaderResource] public RWStructuredBuffer<int> counters;
    [ShaderResource] public RWStructuredBuffer<int> totals;
    [ShaderResource] public RWStructuredBuffer<uint> floatCounters;
    [ShaderResource] public RWStructuredBuffer<float> floatTotals;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x % 64u;
        uint group = id.x / 64u;

        Atomics.Add(counters, group, 1);
        Atomics.AddFloat(floatCounters, group, 0.5f);
        Barriers.GroupMemoryBarrierWithGroupSync();

        if (lane == 0u)
        {
            totals[group] = counters[group];
            floatTotals[group] = Atomics.LoadFloat(floatCounters, group);
        }
    }
}

[Shader]
public struct AtomicsTranslationShader
{
    [ShaderResource] public RWStructuredBuffer<int> counter;
    [ShaderResource] public RWStructuredBuffer<uint> bits;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        Atomics.Add(counter, 0, 1);
        Atomics.Or(counter, 0, 2);
        Atomics.AddFloat(bits, 0, 1.0f);
        float previous = Atomics.ExchangeFloat(bits, 0, 2.0f);
        Atomics.StoreFloat(bits, 0, previous);
    }
}
