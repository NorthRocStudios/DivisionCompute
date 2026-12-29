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
using Vortice.Direct3D12;

namespace DivisionCompute.Tests;

/// <summary>
/// Device-removal coverage for the persistent readback API.
/// </summary>
/// <remarks>
/// <c>ID3D12Device5.RemoveDevice()</c> is a debug-layer test API that suspends the adapter for the
/// rest of the process: any later <c>D3D12CreateDevice</c> on that adapter fails with
/// <c>DXGI_ERROR_DEVICE_REMOVED</c>. This suite therefore lives in its own class whose name sorts
/// after <see cref="ReadbackTests"/> and whose category sorts last, is excluded from the
/// <c>--filter Readback</c> run (its name deliberately does not contain "Readback") and is run as
/// its own <c>--filter DeviceLoss</c> process after every other readback suite. Within a full test
/// run it executes last for each adapter, after which no further device is created in that
/// adapter's section.
/// </remarks>
internal static class ZDeviceLossTests
{
    private static void Fill(DivisionShader shader, RWTexture2D<float4> texture, float4 color)
    {
        shader.SetVector("color", color);
        shader.SetRWTexture2D("output", texture);
        shader.Dispatch2D(shader.FindKernel("Execute"), texture.Width, texture.Height);
    }

    [Test("Readback", RequiresDebugLayer = true)]
    public static void DeviceLoss_AsyncTextureCopy_ThrowsOnUse_AndDrainDisposeAreSafe(TestEnv env)
    {
        // Device removal is a debug-layer test API (ID3D12Device5.RemoveDevice). This test
        // deliberately does not use TestContextScope: removing the device is expected to make
        // the info queue noisy, and the scope's WaitForIdle/validation would fail by design.
        DivisionComputeContext context = env.CreateContext();
        try
        {
            const int width = 64, height = 48;
            var color = new float4(1f, 2f, 3f, 4f);
            RWTexture2D<float4> texture = context.CreateRWTexture2D<float4>(width, height);
            using DivisionShader shader = context.CompileShader(typeof(FillTexture2DShader));
            Fill(shader, texture, color);
            float4[] expected = texture.GetData();

            var readback = new TextureReadback<float4>(context, width, height);
            ReadbackToken consumedToken = readback.Enqueue(texture);
            float4[] actual = new float4[width * height];
            readback.Consume(consumedToken, actual);
            Check.SequenceEqual(expected, actual);

            // Leave a copy pending, then remove the device underneath it.
            ReadbackToken pending = readback.Enqueue(texture);
            Check.True(pending.IsValid);

            ID3D12Device5? device5 = null;
            try
            {
                device5 = context.Device.QueryInterface<ID3D12Device5>();
            }
            catch
            {
                device5 = null;
            }

            if (device5 is null)
                throw new SkipTestException("ID3D12Device5 (device removal test API) is not available on this device");

            using (ID3D12Device5 device5ToRemove = device5)
                device5ToRemove.RemoveDevice();

            // Removal is observed asynchronously through the public device state.
            bool lost = false;
            for (int i = 0; i < 500 && !lost; i++)
            {
                Thread.Sleep(10);
                try
                {
                    lost = context.IsDeviceLost;
                }
                catch
                {
                    lost = true;
                }
            }

            Check.True(lost, "the device should report removed after ID3D12Device5.RemoveDevice()");

            // API use on a removed device throws InvalidOperationException so RenderFrame's
            // existing catch tears the device down and recovers.
            Check.Throws<InvalidOperationException>(() => readback.Enqueue(texture));
            Check.Throws<InvalidOperationException>(() => readback.IsComplete(pending));
            Check.Throws<InvalidOperationException>(() => readback.TryConsume(pending, actual));
            Check.Throws<InvalidOperationException>(() => readback.Consume(pending, actual));

            // Drain and Dispose never wait on or throw for a dead device.
            readback.Drain();
            Check.False(pending.IsValid);
            Check.False(readback.IsPending);
            readback.Dispose();
            readback.Dispose();
            Check.Throws<ObjectDisposedException>(() => readback.Enqueue(texture));
        }
        finally
        {
            try
            {
                context.Dispose();
            }
            catch
            {
                // A removed device can make teardown calls fail; the test has already asserted
                // the readback API's own device-loss behaviour above.
            }
        }
    }
}
