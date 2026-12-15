//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionCompute.Tests.Shaders;
using DivisionEngine;
using DivisionEngine.Graphics;

namespace DivisionCompute.Tests;

internal static class WaveTests
{
    [Test("Wave", Requires = TestCapabilities.WaveOps)]
    public static void Wave_ActiveProductBitsBallotPrefix(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64 * 16);
        using DivisionShader shader = context.CompileShader(typeof(WaveMoreShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = output.GetData();
        uint laneCount = actual[15];
        Check.True(laneCount > 0 && laneCount <= 64, $"Unexpected wave lane count {laneCount}.");
        Check.Equal(0u, 64u % laneCount, "Test assumes the wave size divides the 64-thread group.");

        uint expectedBallotX = laneCount >= 4 ? 0xFu : (1u << (int)laneCount) - 1u;

        for (uint lane = 0; lane < 64; lane++)
        {
            uint wavePos = lane % laneCount;
            uint waveStart = lane - wavePos;

            uint product = 1u;
            uint bitAnd = 0xFFFFFFFFu;
            uint bitOr = 0u;
            uint bitXor = 0u;
            for (uint j = 1; j <= laneCount; j++)
            {
                uint laneValue = waveStart + j;
                product = unchecked(product * laneValue);
                bitAnd &= laneValue;
                bitOr |= laneValue;
                bitXor ^= laneValue;
            }

            uint prefixSum = 0u;
            uint prefixProduct = 1u;
            for (uint j = 1; j <= wavePos; j++)
            {
                uint laneValue = waveStart + j;
                prefixSum = unchecked(prefixSum + laneValue);
                prefixProduct = unchecked(prefixProduct * laneValue);
            }

            uint b = lane * 16u;
            Check.Equal(product, actual[b + 0u], $"lane {lane} ActiveProduct");
            Check.Equal(bitAnd, actual[b + 1u], $"lane {lane} ActiveBitAnd");
            Check.Equal(bitOr, actual[b + 2u], $"lane {lane} ActiveBitOr");
            Check.Equal(bitXor, actual[b + 3u], $"lane {lane} ActiveBitXor");
            Check.Equal(1u, actual[b + 4u], $"lane {lane} ActiveAllTrue");
            Check.Equal(1u, actual[b + 5u], $"lane {lane} ActiveAnyTrue");
            Check.Equal(expectedBallotX, actual[b + 6u], $"lane {lane} ActiveBallot.x");
            Check.Equal(0u, actual[b + 7u], $"lane {lane} ActiveBallot.y");
            Check.Equal(0u, actual[b + 8u], $"lane {lane} ActiveBallot.z");
            Check.Equal(0u, actual[b + 9u], $"lane {lane} ActiveBallot.w");
            Check.Equal(prefixSum, actual[b + 10u], $"lane {lane} PrefixSum");
            Check.Equal(prefixProduct, actual[b + 11u], $"lane {lane} PrefixProduct");
            Check.Equal(wavePos, actual[b + 12u], $"lane {lane} PrefixCountBits");
            Check.Equal(waveStart + 1u, actual[b + 13u], $"lane {lane} ReadLaneAt");
            Check.Equal(waveStart + 1u, actual[b + 14u], $"lane {lane} ReadLaneFirst");
            Check.Equal(laneCount, actual[b + 15u], $"lane {lane} GetLaneCount");
        }
    }

    [Test("Wave", Requires = TestCapabilities.WaveOps)]
    public static void Wave_QuadOperations(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64 * 8);
        using DivisionShader shader = context.CompileShader(typeof(QuadShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = output.GetData();
        for (uint lane = 0; lane < 64; lane++)
        {
            uint wavePos = actual[lane * 8u + 7u];
            uint b = lane * 8u;

            Check.Equal(wavePos ^ 1u, actual[b + 0u], $"lane {lane} ReadAcrossX");
            Check.Equal(wavePos ^ 2u, actual[b + 1u], $"lane {lane} ReadAcrossY");
            Check.Equal(wavePos ^ 3u, actual[b + 2u], $"lane {lane} ReadAcrossDiagonal");
            Check.Equal(wavePos ^ 1u, actual[b + 3u], $"lane {lane} ReadLaneAt");
            Check.Equal(1u, actual[b + 4u], $"lane {lane} QuadAny");
            Check.Equal(1u, actual[b + 5u], $"lane {lane} QuadAll");
            Check.Equal(0u, actual[b + 6u], $"lane {lane} QuadAll (false)");
        }
    }

    [Test("Wave", Requires = TestCapabilities.WaveMatch)]
    public static void Wave_MatchReturnsLaneMasks(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.ShaderModel = DivisionShaderModel.Model6_5);
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64 * 6);
        using DivisionShader shader = context.CompileShader(typeof(WaveMatchShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = output.GetData();
        uint laneCount = actual[5];
        Check.True(laneCount > 0 && laneCount <= 64 && laneCount % 4u == 0u, $"Unexpected wave lane count {laneCount}.");

        for (uint lane = 0; lane < 64; lane++)
        {
            uint wavePos = actual[lane * 6u + 4u];
            uint expectedWavePos = lane % laneCount;
            Check.Equal(expectedWavePos, wavePos, $"lane {lane} wave position");

            uint group = wavePos / 4u;
            uint[] expectedWords = new uint[4];
            for (uint j = 0; j < laneCount; j++)
            {
                if (j / 4u == group)
                    expectedWords[j / 32u] |= 1u << (int)(j % 32u);
            }

            Check.Equal(expectedWords[0], actual[lane * 6u + 0u], $"lane {lane} Mask.x");
            Check.Equal(expectedWords[1], actual[lane * 6u + 1u], $"lane {lane} Mask.y");
            Check.Equal(expectedWords[2], actual[lane * 6u + 2u], $"lane {lane} Mask.z");
            Check.Equal(expectedWords[3], actual[lane * 6u + 3u], $"lane {lane} Mask.w");
            Check.Equal(laneCount, actual[lane * 6u + 5u], $"lane {lane} GetLaneCount");
        }
    }

    [Test("Wave", Requires = TestCapabilities.WaveMatch)]
    public static void Wave_MultiPrefixWithAllLanes(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.ShaderModel = DivisionShaderModel.Model6_5);
        DivisionComputeContext context = scope.Context;

        using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64 * 5);
        using DivisionShader shader = context.CompileShader(typeof(WaveMultiPrefixShader));

        shader.SetRWStructuredBuffer("output", output);
        shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

        uint[] actual = output.GetData();
        uint laneCount = actual[4];
        Check.True(laneCount > 0 && laneCount <= 64, $"Unexpected wave lane count {laneCount}.");

        for (uint lane = 0; lane < 64; lane++)
        {
            uint wavePos = lane % laneCount;
            uint sum = 0u;
            uint product = 1u;

            for (uint j = 1; j <= wavePos; j++)
            {
                sum = unchecked(sum + j);
                product = unchecked(product * j);
            }

            uint b = lane * 5u;
            Check.Equal(sum, actual[b + 0u], $"lane {lane} MultiPrefixSum");
            Check.Equal(product, actual[b + 1u], $"lane {lane} MultiPrefixProduct");
            Check.Equal(wavePos, actual[b + 2u], $"lane {lane} MultiPrefixCountBits");
            Check.Equal(wavePos, actual[b + 3u], $"lane {lane} wave position");
            Check.Equal(laneCount, actual[b + 4u], $"lane {lane} lane count");
        }
    }
}
