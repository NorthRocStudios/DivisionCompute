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
using DivisionEngine.MathLib;

namespace DivisionCompute.Tests;

/// <summary>
/// Uploads larger than the upload ring. The buffer and texture helpers stage a payload
/// that exceeds the ring in chunks, submitting each chunk before the next allocation so
/// a ring wrap can drain the queues safely. Each test uses a deliberately small ring so
/// the chunked path runs everywhere; small single-chunk uploads are covered by the
/// regular buffer/texture tests.
/// </summary>
internal static class UploadRingTests
{
    private const int OneMiB = 1024 * 1024;

    [Test("Buffer")]
    public static void UploadRing_BufferLargerThanRing_ChunkedCreateUpdateAndReadback(TestEnv env)
    {
        const int ringBytes = 16 * OneMiB;
        const int payloadBytes = 20 * OneMiB;
        using TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = ringBytes);
        DivisionComputeContext context = scope.Context;

        // A small upload that precedes the big one: the ring wrap during the big upload
        // must not disturb data that was already copied to its own resource.
        uint[] small = [1u, 2u, 3u, 4u];
        using Buffer<uint> smallBuffer = context.CreateBuffer<uint>(small);

        int elementCount = payloadBytes / sizeof(uint);
        uint[] initial = new uint[elementCount];
        for (int i = 0; i < initial.Length; i++)
            initial[i] = unchecked((uint)i * 2654435761u) ^ 0xA5A55A5Au;

        // CreateBuffer -> UploadInitialData: one payload larger than the ring.
        using Buffer<uint> buffer = context.CreateBuffer<uint>(initial);
        Check.SequenceEqual(small, smallBuffer.GetData());
        Check.SequenceEqual(initial, buffer.GetData());

        // SetData -> GpuBufferHelpers.Write: the update path chunks too.
        uint[] updated = new uint[elementCount];
        for (int i = 0; i < updated.Length; i++)
            updated[i] = unchecked(initial[i] + 1u);

        buffer.SetData(updated);
        Check.SequenceEqual(updated, buffer.GetData());

        // A partial update that starts inside the buffer and still exceeds the ring.
        const int elementOffset = 7;
        uint[] patch = new uint[elementCount - elementOffset];
        for (int i = 0; i < patch.Length; i++)
            patch[i] = unchecked(0xDEAD0000u + (uint)i);

        buffer.SetData(elementOffset, patch);
        Array.Copy(patch, 0, updated, elementOffset, patch.Length);
        Check.SequenceEqual(updated, buffer.GetData());
    }

    [Test("Buffer")]
    public static void UploadRing_RWBufferZeroInitAndCopyQueueBeyondRing(TestEnv env)
    {
        const int ringBytes = OneMiB;
        const int payloadBytes = 2 * OneMiB;
        using TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = ringBytes);
        DivisionComputeContext context = scope.Context;

        int count = payloadBytes / sizeof(uint);
        using RWBuffer<uint> buffer = context.CreateRWBuffer<uint>(count);

        // Zero-initialisation of a resource larger than the ring goes through the same
        // chunked upload path.
        uint[] zeros = buffer.GetData();
        for (int i = 0; i < zeros.Length; i++)
        {
            if (zeros[i] != 0u)
                throw new Exception($"Expected zero at index {i}, actual {zeros[i]}.");
        }

        // Chunked upload on the copy queue: copy queues cannot insert state transitions,
        // so this also checks the chunked path keeps the resource in a copyable state.
        uint[] values = new uint[count];
        for (int i = 0; i < values.Length; i++)
            values[i] = unchecked((uint)i * 747796405u + 2891336453u);

        buffer.SetData(values, context.CopyQueue);
        Check.SequenceEqual(values, buffer.GetData());
    }

    [Test("Buffer")]
    public static void UploadRing_StructuredBufferBeyondRing_ComputeRoundTrip(TestEnv env)
    {
        const int ringBytes = 8 * OneMiB;
        const int elementCount = 2_500_000; // 9.54 MiB of float, larger than the ring.
        using TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = ringBytes);
        DivisionComputeContext context = scope.Context;

        float[] input = new float[elementCount];
        for (int i = 0; i < input.Length; i++)
            input[i] = (i % 1009) * 0.25f;

        using RWStructuredBuffer<float> buffer = context.CreateRWStructuredBuffer<float>(input);
        using DivisionShader shader = context.CompileShader(typeof(ScaleShader));

        const float factor = 2.5f;
        shader.SetFloat("factor", factor);
        shader.SetRWStructuredBuffer("data", buffer);
        int kernel = shader.FindKernel("Execute");
        Check.True(kernel >= 0);
        shader.Dispatch(kernel, (uint)((elementCount + 63) / 64), 1, 1);

        float[] actual = buffer.GetData();
        for (int i = 0; i < input.Length; i++)
        {
            float expected = input[i] * factor;
            if (actual[i] != expected)
                throw new Exception($"Element {i}: expected {expected}, actual {actual[i]}.");
        }
    }

    [Test("Texture")]
    public static void UploadRing_Texture2DBeyondRing_RowChunks(TestEnv env)
    {
        const int ringBytes = 2 * OneMiB;
        const int width = 1024;
        const int height = 512; // 8 MiB of float4; rows are used because a slice exceeds the ring.
        using TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = ringBytes);
        DivisionComputeContext context = scope.Context;

        float4[] data = new float4[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                data[y * width + x] = new float4(x, y, x + y * 0.5f, 1f);

        using Texture2D<float4> texture = context.CreateTexture2D<float4>(width, height);
        texture.SetData(data);
        Check.SequenceEqual(data, texture.GetData());

        // The same chunked path on the copy queue.
        using Texture2D<float4> copyQueueTexture = context.CreateTexture2D<float4>(width, height);
        copyQueueTexture.SetData(data, context.CopyQueue);
        Check.SequenceEqual(data, copyQueueTexture.GetData(queue: context.CopyQueue));
    }

    [Test("Texture")]
    public static void UploadRing_Texture3DBeyondRing_SliceAndRowChunks(TestEnv env)
    {
        // Depth chunks: one 64x64x128 float4 texture (8 MiB) through a 4 MiB ring.
        const int sliceRingBytes = 4 * OneMiB;
        const int sliceWidth = 64, sliceHeight = 64, sliceDepth = 128;
        using (TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = sliceRingBytes))
        {
            DivisionComputeContext context = scope.Context;
            float4[] data = new float4[sliceWidth * sliceHeight * sliceDepth];
            for (int z = 0; z < sliceDepth; z++)
                for (int y = 0; y < sliceHeight; y++)
                    for (int x = 0; x < sliceWidth; x++)
                        data[x + y * sliceWidth + z * sliceWidth * sliceHeight] = new float4(x, y, z, 1f);

            using Texture3D<float4> texture = context.CreateTexture3D<float4>(sliceWidth, sliceHeight, sliceDepth);
            texture.SetData(data);
            Check.SequenceEqual(data, texture.GetData());
        }

        // Row chunks: a 512x256x2 float4 texture (4 MiB, 2 MiB per slice) through a 1 MiB
        // ring, so each slice is split into row bands.
        const int rowRingBytes = OneMiB;
        const int rowWidth = 512, rowHeight = 256, rowDepth = 2;
        using (TestContextScope scope = env.CreateScope(options => options.UploadRingSizeInBytes = rowRingBytes))
        {
            DivisionComputeContext context = scope.Context;
            float4[] data = new float4[rowWidth * rowHeight * rowDepth];
            for (int z = 0; z < rowDepth; z++)
                for (int y = 0; y < rowHeight; y++)
                    for (int x = 0; x < rowWidth; x++)
                        data[x + y * rowWidth + z * rowWidth * rowHeight] = new float4(x, y, z + 0.25f, 1f);

            using Texture3D<float4> texture = context.CreateTexture3D<float4>(rowWidth, rowHeight, rowDepth);
            texture.SetData(data);
            Check.SequenceEqual(data, texture.GetData());
        }
    }
}
