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
/// Coverage for the persistent-staging asynchronous readback API
/// (<see cref="TextureReadback{T}"/>) against the synchronous GetData path.
/// Every test runs inside <see cref="TestContextScope"/>, so the D3D12 debug layer
/// also validates resource states, fences and the staging buffer lifetime.
/// </summary>
internal static class ReadbackTests
{
    private static void Fill(DivisionShader shader, RWTexture2D<float4> texture, float4 color)
    {
        shader.SetVector("color", color);
        shader.SetRWTexture2D("output", texture);
        shader.Dispatch2D(shader.FindKernel("Execute"), texture.Width, texture.Height);
    }

    private static float4 Expected(float4 color, int x, int y)
        => color + new float4((float)x, (float)y, 0.0f, 1.0f);

    private static void CheckPixel(float4[] pixels, int width, int x, int y, float4 color, string what)
    {
        int index = y * width + x;
        Check.VectorEqual(Expected(color, x, y), pixels[index]);
    }

    private static void CheckFrameSample(float4[] pixels, int width, int height, float4 color, string what)
    {
        Check.Equal(width * height, pixels.Length, what + " length");
        CheckPixel(pixels, width, 0, 0, color, what);
        CheckPixel(pixels, width, width - 1, height - 1, color, what);
        CheckPixel(pixels, width, width / 2, height / 3, color, what);
    }

    [Test("Readback")]
    public static void Readback_DirectQueue_MatchesSyncGetData_OddWidthRowPitch(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        // 37 float4 texels = 592 bytes per row; the D3D12 row pitch is 768 bytes, so the
        // copy-out must unpack the padded rows exactly like the synchronous Read path.
        const int width = 37, height = 23;
        var color = new float4(1.5f, -2.25f, 3.0f, 0.5f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, color);

        float4[] expected = texture.GetData(); // existing synchronous path

        using var readback = new TextureReadback<float4>(context, width, height);
        Check.Equal(width, readback.Width);
        Check.Equal(height, readback.Height);
        Check.Equal(16, readback.ElementSize);
        Check.True(ReferenceEquals(readback.Queue, context.DirectQueue));
        Check.False(readback.IsPending);
        Check.False(default(ReadbackToken).IsValid);

        ReadbackToken token = readback.Enqueue(texture);
        Check.True(token.FenceValue > 0, "token carries the copy submission's fence value");
        Check.True(token.IsValid);
        Check.True(readback.IsPending);
        Check.True(readback.PendingToken.IsValid);
        Check.Equal(token.FenceValue, readback.PendingToken.FenceValue);
        Check.True(readback.LastTiming.CopyRecordMs > 0.0, "Enqueue records CPU copy-record time");
        Check.Equal(0.0, readback.LastTiming.WaitMs);
        Check.Equal(0.0, readback.LastTiming.CopyOutMs);

        float4[] actual = new float4[width * height];
        readback.Consume(token, actual, out ReadbackTiming timing);
        Check.False(token.IsValid, "consumed token is invalid");
        Check.False(readback.IsPending);
        Check.SequenceEqual(expected, actual);
        Check.True(timing.CopyRecordMs > 0.0);
        Check.True(timing.WaitMs >= 0.0);
        Check.True(timing.CopyOutMs > 0.0);
        Check.True(timing.TotalMs >= timing.CopyOutMs);
        Check.Equal(timing.CopyRecordMs, readback.LastTiming.CopyRecordMs);
        Check.Equal(timing.WaitMs, readback.LastTiming.WaitMs);
        Check.Equal(timing.CopyOutMs, readback.LastTiming.CopyOutMs);

        // Independent spot check against the fill shader's formula.
        CheckFrameSample(actual, width, height, color, "frame");
        TestReporter.Log($"Readback odd-width {width}x{height}: {timing}, fence={token.FenceValue}");
    }

    [Test("Readback")]
    public static void Readback_PersistentStaging_ConsumePreviousThenEnqueueCurrent(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 128, height = 96;
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        using var readback = new TextureReadback<float4>(context, width, height);

        float4[] pixels = new float4[width * height];
        ReadbackToken token = default;
        ulong previousFence = 0;
        const int frames = 8;

        // Live-path order: consume frame N-1, then enqueue frame N into the same staging
        // buffer. The copy for frame N must see frame N's fill, never frame N+1's.
        for (int frame = 0; frame < frames; frame++)
        {
            var color = new float4(frame, frame * 0.5f, -frame, 1.0f);
            Fill(shader, texture, color);

            if (readback.IsPending)
            {
                readback.Consume(token, pixels, out ReadbackTiming timing);
                var previousColor = new float4(frame - 1, (frame - 1) * 0.5f, -(frame - 1), 1.0f);
                CheckFrameSample(pixels, width, height, previousColor, $"frame {frame - 1} consumed during frame {frame}");
                Check.False(token.IsValid);
                Check.True(timing.WaitMs >= 0.0);
            }

            token = readback.Enqueue(texture);
            Check.True(token.FenceValue > previousFence, "each frame's copy gets a new fence value");
            previousFence = token.FenceValue;
            Check.True(readback.IsPending);
        }

        // Drain the last frame's token.
        readback.Consume(token, pixels, out ReadbackTiming lastTiming);
        CheckFrameSample(pixels, width, height, new float4(frames - 1, (frames - 1) * 0.5f, -(frames - 1), 1.0f), "last frame");
        Check.False(readback.IsPending);
        TestReporter.Log($"Readback {frames} persistent frames: last={lastTiming}, lastFence={previousFence}");
    }

    [Test("Readback")]
    public static void Readback_1440p_RGBA32F_MatchesSyncGetData(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 2560, height = 1440;
        const long stagingBytes = (long)width * height * 16;
        Check.Equal(58_982_400L, stagingBytes, "1440p RGBA32F staging payload");

        var color = new float4(0.25f, -0.5f, 1.0f, 0.75f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, color);

        using var readback = new TextureReadback<float4>(context, width, height);
        Check.Equal((int)stagingBytes, width * height * readback.ElementSize);

        float4[] pixels = new float4[width * height];
        ReadbackToken firstToken = readback.Enqueue(texture);
        readback.Consume(firstToken, pixels, out ReadbackTiming firstTiming, 60_000);
        float4[] syncFirst = texture.GetData();
        Check.SequenceEqual(syncFirst, pixels);
        CheckPixel(pixels, width, 0, 0, color, "1440p first");
        CheckPixel(pixels, width, width - 1, height - 1, color, "1440p first");

        // Second frame reuses the same persistent staging buffer (no per-frame allocation).
        var secondColor = new float4(-1.5f, 2.5f, 0.125f, 1.0f);
        Fill(shader, texture, secondColor);
        ReadbackToken secondToken = readback.Enqueue(texture);
        Check.True(secondToken.FenceValue > firstToken.FenceValue);
        readback.Consume(secondToken, pixels, out ReadbackTiming secondTiming, 60_000);
        float4[] syncSecond = texture.GetData();
        Check.SequenceEqual(syncSecond, pixels);
        CheckPixel(pixels, width, 0, 0, secondColor, "1440p second");
        CheckPixel(pixels, width, width - 1, height - 1, secondColor, "1440p second");

        TestReporter.Log($"Readback 1440p RGBA32F {stagingBytes} bytes, direct queue: " +
            $"frame0 record={firstTiming.CopyRecordMs:F3} ms wait={firstTiming.WaitMs:F3} ms copyOut={firstTiming.CopyOutMs:F3} ms; " +
            $"frame1 record={secondTiming.CopyRecordMs:F3} ms wait={secondTiming.WaitMs:F3} ms copyOut={secondTiming.CopyOutMs:F3} ms");
    }

    [Test("Readback")]
    public static void Readback_TryConsume_NonBlockingAndTimeoutKeepsTokenPending(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 64, height = 64;
        var color = new float4(0.5f, 1.5f, 2.5f, 3.5f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader fill = context.CompileShader(typeof(FillTexture2DShader));
        Fill(fill, texture, color);
        float4[] expected = texture.GetData();

        using DivisionShader spin = context.CompileShader(typeof(SpinShader));
        using RWStructuredBuffer<uint> spinOutput = context.CreateRWStructuredBuffer<uint>(1);
        spin.SetUInt("iterations", 8_000_000u);
        spin.SetRWStructuredBuffer("output", spinOutput);

        using var readback = new TextureReadback<float4>(context, width, height);
        float4[] actual = new float4[width * height];

        // A single-thread spin on the direct queue keeps the copy from completing so the
        // non-blocking check and the timeout path are deterministic.
        spin.Dispatch(spin.FindKernel("Execute"), 1, 1, 1);
        ReadbackToken token = readback.Enqueue(texture);
        Check.False(readback.IsComplete(token), "copy should still be queued behind the spin dispatch");
        Check.False(readback.TryConsume(token, actual), "TryConsume must not block while the copy is pending");
        Check.True(token.IsValid, "a non-blocking check leaves the token pending");
        Check.True(readback.IsPending);

        Check.Throws<TimeoutException>(() => readback.Consume(token, actual, 1));
        Check.True(token.IsValid, "a timed-out consume leaves the token pending");
        Check.True(readback.IsPending);
        Check.True(readback.LastTiming.WaitMs > 0.0, "the timed-out wait duration is measured");
        Check.Equal(0.0, readback.LastTiming.CopyOutMs);

        readback.Consume(token, actual, out ReadbackTiming timing, 60_000);
        Check.False(token.IsValid);
        Check.False(readback.IsPending);
        Check.SequenceEqual(expected, actual);
        Check.True(timing.CopyOutMs > 0.0);
        TestReporter.Log($"Readback pending/timeout/success: {timing}");
    }

    [Test("Readback")]
    public static void Readback_CopyQueue_MatchesSync_AcrossConsecutiveFrames(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 96, height = 64;
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        using var readback = new TextureReadback<float4>(context, width, height, context.CopyQueue);
        Check.True(ReferenceEquals(readback.Queue, context.CopyQueue));

        float4[] actual = new float4[width * height];

        // Frame 0: texture is in UAV state on the DirectQueue; the copy-queue Enqueue must
        // transition it through COMMON and the copy queue must wait for the fill's fence.
        var firstColor = new float4(0.25f, 0.5f, 0.75f, 1.0f);
        Fill(shader, texture, firstColor);
        ReadbackToken firstToken = readback.Enqueue(texture);
        readback.Consume(firstToken, actual, out ReadbackTiming firstTiming, 30_000);
        CheckFrameSample(actual, width, height, firstColor, "copy-queue frame 0");

        // Frame 1: after the copy-queue copy the texture is COMMON and owned by the copy
        // queue; the DirectQueue fill must wait for it, then the next copy-queue readback runs.
        var secondColor = new float4(-0.25f, 1.5f, 2.25f, 0.5f);
        Fill(shader, texture, secondColor);
        ReadbackToken secondToken = readback.Enqueue(texture);
        Check.True(secondToken.FenceValue > firstToken.FenceValue);
        readback.Consume(secondToken, actual, out ReadbackTiming secondTiming, 30_000);
        CheckFrameSample(actual, width, height, secondColor, "copy-queue frame 1");

        // The synchronous path still reads the same contents afterwards.
        float4[] sync = texture.GetData();
        Check.SequenceEqual(sync, actual);
        TestReporter.Log($"Readback copy queue: frame0 {firstTiming}; frame1 {secondTiming}");
    }

    [Test("Readback")]
    public static void Readback_Resize_DrainsPendingAndInvalidatesTokens(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int firstWidth = 32, firstHeight = 24;
        using RWTexture2D<float4> firstTexture = context.CreateRWTexture2D<float4>(firstWidth, firstHeight);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, firstTexture, new float4(1f, 2f, 3f, 4f));

        using var readback = new TextureReadback<float4>(context, firstWidth, firstHeight);
        ReadbackToken pending = readback.Enqueue(firstTexture);
        Check.True(pending.IsValid);

        // Resizing while a copy is pending must wait for that copy, then invalidate its token.
        readback.Resize(64, 48);
        Check.False(pending.IsValid);
        Check.False(readback.IsPending);
        Check.False(readback.PendingToken.IsValid);
        Check.Equal(64, readback.Width);
        Check.Equal(48, readback.Height);
        Check.Throws<InvalidOperationException>(() => readback.IsComplete(pending));
        Check.Throws<InvalidOperationException>(() => readback.Consume(pending, new float4[firstWidth * firstHeight]));

        // The old texture size is rejected after the resize.
        Check.Throws<ArgumentException>(() => readback.Enqueue(firstTexture));

        using RWTexture2D<float4> secondTexture = context.CreateRWTexture2D<float4>(64, 48);
        var color = new float4(-1f, 0.5f, 2f, 0.25f);
        Fill(shader, secondTexture, color);
        float4[] expected = secondTexture.GetData();

        ReadbackToken token = readback.Enqueue(secondTexture);
        // A same-size Resize is a no-op and leaves the pending token valid.
        readback.Resize(64, 48);
        Check.True(token.IsValid);
        float4[] actual = new float4[64 * 48];
        readback.Consume(token, actual);
        Check.SequenceEqual(expected, actual);

        // Shrinking back is also safe, and the new size works immediately.
        readback.Resize(firstWidth, firstHeight);
        Check.Equal(firstWidth, readback.Width);
        Check.Equal(firstHeight, readback.Height);
        Fill(shader, firstTexture, new float4(9f, 8f, 7f, 6f));
        float4[] expectedSmall = firstTexture.GetData();
        token = readback.Enqueue(firstTexture);
        float4[] actualSmall = new float4[firstWidth * firstHeight];
        readback.Consume(token, actualSmall);
        Check.SequenceEqual(expectedSmall, actualSmall);
    }

    [Test("Readback")]
    public static void Readback_Drain_InvalidatesPendingWithoutCopyAndAllowsReuse(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 40, height = 30;
        var color = new float4(3f, -1f, 0.5f, 2f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, color);
        float4[] expected = texture.GetData();

        using var readback = new TextureReadback<float4>(context, width, height);
        ReadbackToken skipped = readback.Enqueue(texture);
        Check.True(skipped.IsValid);

        // Simulates the skip-readback path: wait for the copy, drop it, keep the staging buffer.
        readback.Drain();
        Check.False(skipped.IsValid);
        Check.False(readback.IsPending);
        Check.Throws<InvalidOperationException>(() => readback.Consume(skipped, new float4[width * height]));
        Check.Throws<InvalidOperationException>(() => readback.IsComplete(skipped));

        // Drain with nothing pending is a no-op.
        readback.Drain();

        // The next frame can reuse the same staging buffer immediately.
        ReadbackToken token = readback.Enqueue(texture);
        float4[] actual = new float4[width * height];
        readback.Consume(token, actual);
        Check.SequenceEqual(expected, actual);
    }

    [Test("Readback")]
    public static void Readback_Dispose_WaitsForPendingCopyAndIsIdempotent(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 48, height = 32;
        var color = new float4(0.75f, 1.25f, -0.5f, 4f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, color);
        float4[] expected = texture.GetData();

        var readback = new TextureReadback<float4>(context, width, height);
        ReadbackToken token = readback.Enqueue(texture);
        Check.True(token.IsValid);

        // Disposing with a copy in flight must wait for it before releasing the staging buffer.
        readback.Dispose();
        Check.False(token.IsValid);
        Check.False(readback.IsPending);
        Check.Throws<ObjectDisposedException>(() => readback.Enqueue(texture));
        Check.Throws<ObjectDisposedException>(() => readback.IsComplete(token));
        Check.Throws<ObjectDisposedException>(() => readback.Consume(token, new float4[width * height]));
        Check.Throws<ObjectDisposedException>(() => readback.TryConsume(token, new float4[width * height]));
        Check.Throws<ObjectDisposedException>(() => readback.Resize(8, 8));

        readback.Dispose(); // idempotent
        readback.Drain();    // no-op after dispose

        // The context and the synchronous path remain healthy.
        float4[] sync = texture.GetData();
        Check.SequenceEqual(expected, sync);
    }

    [Test("Readback")]
    public static void Readback_EnqueueValidation_ShapeFormatPendingAndReservation(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 16, height = 12;
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using RWTexture2D<float4> otherSize = context.CreateRWTexture2D<float4>(32, 12);
        using RWTexture2D<float> otherFormat = context.CreateRWTexture2D<float>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, new float4(2f, 3f, 4f, 5f));

        using var readback = new TextureReadback<float4>(context, width, height);
        using var otherReadback = new TextureReadback<float4>(context, width, height);

        // Tokens are tied to the readback that issued them.
        ReadbackToken otherToken = otherReadback.Enqueue(texture);
        Check.Throws<ArgumentException>(() => readback.IsComplete(otherToken));
        Check.Throws<ArgumentException>(() => readback.Consume(otherToken, new float4[width * height]));
        Check.Throws<InvalidOperationException>(() => readback.Consume(default, new float4[width * height]));
        Check.Throws<InvalidOperationException>(() => readback.TryConsume(default, new float4[width * height]));
        otherReadback.Consume(otherToken, new float4[width * height]);

        // Wrong shape / format are rejected before anything is recorded.
        Check.Throws<ArgumentException>(() => readback.Enqueue(otherSize));
        Check.Throws<ArgumentException>(() => readback.Enqueue(otherFormat));

        // Destination too small is rejected and leaves the token pending.
        ReadbackToken token = readback.Enqueue(texture);
        Check.Throws<ArgumentException>(() => readback.Consume(token, new float4[width * height - 1]));
        Check.True(token.IsValid);
        Check.True(readback.IsPending);

        // Only one pending copy per staging buffer.
        Check.Throws<InvalidOperationException>(() => readback.Enqueue(texture));

        float4[] actual = new float4[width * height];
        readback.Consume(token, actual);
        Check.Throws<InvalidOperationException>(() => readback.Consume(token, actual)); // stale token
        Check.Throws<InvalidOperationException>(() => readback.IsComplete(token));

        // An open command list reserving the texture blocks Enqueue, exactly like sync Read.
        ReadbackToken afterOpen;
        using (DivisionCommandList list = context.DirectQueue.CreateCommandList())
        {
            shader.SetVector("color", new float4(7f, 7f, 7f, 7f));
            shader.SetRWTexture2D("output", texture);
            shader.Dispatch2D(list, shader.FindKernel("Execute"), width, height);
            Check.Throws<InvalidOperationException>(() => readback.Enqueue(texture));
        }

        // Disposing the recording list rolls back its reservation and state (the unsubmitted
        // dispatch never ran), so the texture can be filled and read back again.
        Fill(shader, texture, new float4(7f, 7f, 7f, 7f));
        afterOpen = readback.Enqueue(texture);
        readback.Consume(afterOpen, actual);
        CheckFrameSample(actual, width, height, new float4(7f, 7f, 7f, 7f), "after open list disposed");

        // A queue from another context is rejected at construction.
        using TestContextScope otherScope = env.CreateScope();
        Check.Throws<ArgumentException>(() => new TextureReadback<float4>(otherScope.Context, width, height, context.CopyQueue));
        Check.Throws<ArgumentException>(() => new TextureReadback<float4>(context, width, height, context.ComputeQueue));
    }

    [Test("Readback")]
    public static void Readback_AutoSyncDisabled_CrossQueueProducerOrdered(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope(options => options.AutoSynchronizeQueues = false);
        DivisionComputeContext context = scope.Context;

        // Copy-queue upload leaves the texture in COMMON with the copy queue as producer and no
        // state mismatch, so TrackResource inserts no wait. Enqueue's explicit producer-fence wait
        // must order the DirectQueue readback copy behind the upload even with auto-sync disabled.
        const int width = 512, height = 256;
        float4[] data = new float4[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                data[y * width + x] = new float4(x, y, x + y * 0.25f, 1f);

        using Texture2D<float4> uploaded = context.CreateTexture2D<float4>(width, height);
        uploaded.SetData(data, context.CopyQueue);
        using (var uploadReadback = new TextureReadback<float4>(context, width, height))
        {
            ReadbackToken uploadToken = uploadReadback.Enqueue(uploaded);
            float4[] uploadedActual = new float4[width * height];
            uploadReadback.Consume(uploadToken, uploadedActual, 60_000);
            Check.SequenceEqual(data, uploadedActual);
        }

        // ComputeQueue producer: TrackResource's COMMON-state helper plus the explicit wait.
        const int computeSize = 64;
        using RWTexture2D<float4> computeTexture = context.CreateRWTexture2D<float4>(computeSize, computeSize);
        using DivisionShader fill = context.CompileShader(typeof(FillTexture2DShader));
        var color = new float4(2f, 3f, 4f, 5f);
        fill.SetVector("color", color);
        fill.SetRWTexture2D("output", computeTexture);
        fill.Dispatch2D(context.ComputeQueue, fill.FindKernel("Execute"), computeSize, computeSize);

        using var computeReadback = new TextureReadback<float4>(context, computeSize, computeSize);
        ReadbackToken computeToken = computeReadback.Enqueue(computeTexture);
        float4[] computeActual = new float4[computeSize * computeSize];
        computeReadback.Consume(computeToken, computeActual, 60_000);
        CheckFrameSample(computeActual, computeSize, computeSize, color, "compute-queue producer");
    }

    [Test("Readback")]
    public static void Readback_TryConsume_CompletesAndReportsTiming(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 64, height = 48;
        var color = new float4(4f, -2f, 0.25f, 3f);
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        Fill(shader, texture, color);
        float4[] expected = texture.GetData();

        using var readback = new TextureReadback<float4>(context, width, height);
        ReadbackToken token = readback.Enqueue(texture);

        // Poll the completion query until the copy has finished, then take the non-blocking path.
        int spins = 0;
        while (!readback.IsComplete(token))
        {
            spins++;
            if (spins > 10_000_000)
                throw new Exception("Timed out polling IsComplete for the readback copy.");
            Thread.Sleep(0);
        }

        float4[] actual = new float4[width * height];
        Check.True(readback.TryConsume(token, actual, out ReadbackTiming timing), "TryConsume succeeds once IsComplete is true");
        Check.False(token.IsValid);
        Check.False(readback.IsPending);
        Check.SequenceEqual(expected, actual);
        Check.Equal(0.0, timing.WaitMs, "TryConsume never waits");
        Check.True(timing.CopyRecordMs > 0.0);
        Check.True(timing.CopyOutMs > 0.0);
        Check.Equal(timing.CopyRecordMs, readback.LastTiming.CopyRecordMs);
        Check.Equal(timing.CopyOutMs, readback.LastTiming.CopyOutMs);
    }

    [Test("Readback")]
    public static void Readback_100Frames_TokenAndStagingReuse(TestEnv env)
    {
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 64, height = 48;
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        using var readback = new TextureReadback<float4>(context, width, height);

        float4[] pixels = new float4[width * height];
        ReadbackToken token = default;
        ulong previousFence = 0;
        int consumed = 0;
        for (int frame = 0; frame < 100; frame++)
        {
            var color = new float4(frame, frame * 0.5f, -frame, 1f);
            Fill(shader, texture, color);
            if (readback.IsPending)
            {
                readback.Consume(token, pixels);
                CheckPixel(pixels, width, 0, 0, new float4(frame - 1, (frame - 1) * 0.5f, -(frame - 1), 1f), $"frame {frame - 1}");
                CheckPixel(pixels, width, width - 1, height - 1, new float4(frame - 1, (frame - 1) * 0.5f, -(frame - 1), 1f), $"frame {frame - 1}");
                consumed++;
            }

            token = readback.Enqueue(texture);
            Check.True(token.FenceValue > previousFence, $"fence increases on frame {frame}");
            previousFence = token.FenceValue;
        }

        readback.Consume(token, pixels);
        consumed++;
        CheckPixel(pixels, width, 0, 0, new float4(99, 49.5f, -99, 1f), "last frame");
        Check.Equal(100, consumed);
        Check.True(readback.LastTiming.CopyRecordMs > 0.0);
        Check.True(readback.LastTiming.CopyOutMs > 0.0);
        Check.False(readback.IsPending);
    }

    [Test("Readback")]
    public static void Readback_ManyFrames_SmallSizes_NoStaleData(TestEnv env)
    {
        // 720p-sized float4 (14.06 MiB) with 12 frames: exercises the persistent staging
        // buffer and token reuse at a common live-path size without the 1440p cost.
        using TestContextScope scope = env.CreateScope();
        DivisionComputeContext context = scope.Context;

        const int width = 1280, height = 720;
        using RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
        using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
        using var readback = new TextureReadback<float4>(context, width, height);

        float4[] pixels = new float4[width * height];
        ReadbackToken token = default;
        const int frames = 12;
        double totalWait = 0.0, totalCopyOut = 0.0, totalRecord = 0.0;
        for (int frame = 0; frame < frames; frame++)
        {
            var color = new float4(frame * 0.125f, -frame, frame + 0.5f, 1.0f);
            Fill(shader, texture, color);

            if (readback.IsPending)
            {
                readback.Consume(token, pixels, out ReadbackTiming timing);
                var previousColor = new float4((frame - 1) * 0.125f, -(frame - 1), frame - 1 + 0.5f, 1.0f);
                CheckFrameSample(pixels, width, height, previousColor, $"720p frame {frame - 1}");
                totalRecord += timing.CopyRecordMs;
                totalWait += timing.WaitMs;
                totalCopyOut += timing.CopyOutMs;
            }

            token = readback.Enqueue(texture);
        }

        readback.Consume(token, pixels, out ReadbackTiming finalTiming);
        CheckFrameSample(pixels, width, height, new float4((frames - 1) * 0.125f, -(frames - 1), frames - 1 + 0.5f, 1.0f), "720p last frame");
        totalRecord += finalTiming.CopyRecordMs;
        totalWait += finalTiming.WaitMs;
        totalCopyOut += finalTiming.CopyOutMs;

        TestReporter.Log($"Readback 720p x{frames} frames avg: record={totalRecord / frames:F3} ms, " +
            $"wait={totalWait / frames:F3} ms, copyOut={totalCopyOut / frames:F3} ms");
    }
}
