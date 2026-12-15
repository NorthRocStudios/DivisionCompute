//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Reflection;
using DivisionEngine;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;

namespace DivisionCompute.Tests;

[Flags]
internal enum TestCapabilities
{
    None = 0,
    WaveOps = 1 << 0,
    WaveMatch = 1 << 1,
    WorkGraphs = 1 << 2,
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute
{
    public TestAttribute(string category) => Category = category;

    public string Category { get; }
    public TestCapabilities Requires { get; set; }
    public bool RequiresDebugLayer { get; set; }
}

internal sealed class SkipTestException : Exception
{
    public SkipTestException(string reason) : base(reason)
    {
    }
}

internal static class TestReporter
{
    public static bool Verbose { get; set; }
    public static bool DebugValidation { get; set; }

    public static void Log(string message)
    {
        if (Verbose)
            Console.WriteLine("    " + message);
    }
}

/// <summary>
/// Per-adapter environment handed to each test.
/// </summary>
internal sealed class TestEnv
{
    private readonly bool _debugLayerEnabled;

    internal TestEnv(bool useWarp, string adapterLabel, DivisionDeviceFeatures features, bool debugLayerEnabled)
    {
        UseWarp = useWarp;
        AdapterLabel = adapterLabel;
        Features = features;
        _debugLayerEnabled = debugLayerEnabled;
    }

    public bool UseWarp { get; }
    public string AdapterLabel { get; }
    public DivisionDeviceFeatures Features { get; }
    public bool DebugLayerEnabled => _debugLayerEnabled;

    public DivisionComputeContext CreateContext(Action<DivisionComputeContextOptions>? configure = null)
    {
        var options = new DivisionComputeContextOptions
        {
            UseWarp = UseWarp,
            AdapterIndex = 0,
            AllowSoftwareAdapter = false,
            EnableDebugLayer = _debugLayerEnabled,
        };

        configure?.Invoke(options);
        return new DivisionComputeContext(options);
    }

    public TestContextScope CreateScope(Action<DivisionComputeContextOptions>? configure = null)
        => new(CreateContext(configure), _debugLayerEnabled);
}

/// <summary>
/// Owns a test context, checks Direct3D 12 debug-layer messages when the test ends,
/// and disposes the context.
/// </summary>
internal sealed class TestContextScope : IDisposable
{
    private readonly ID3D12InfoQueue? _infoQueue;
    private bool _disposed;

    internal TestContextScope(DivisionComputeContext context, bool validate)
    {
        Context = context;

        if (validate)
        {
            try
            {
                _infoQueue = context.Device.QueryInterface<ID3D12InfoQueue>();
                _infoQueue.ClearStoredMessages();
            }
            catch
            {
                _infoQueue = null;
            }
        }
    }

    public DivisionComputeContext Context { get; }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        var errors = new List<string>();
        var warnings = new List<string>();

        try
        {
            Context.WaitForIdle();
        }
        catch (Exception ex)
        {
            errors.Add("WaitForIdle failed: " + ex.Message);
        }

        if (_infoQueue is not null)
        {
            try
            {
                ulong count = _infoQueue.NumStoredMessages;
                for (ulong i = 0; i < count; i++)
                {
                    Message message = _infoQueue.GetMessage(i);
                    if (message.Severity <= MessageSeverity.Error)
                        errors.Add(message.ToString());
                    else if (message.Severity == MessageSeverity.Warning)
                        warnings.Add(message.ToString());
                }

                _infoQueue.ClearStoredMessages();
            }
            catch (Exception ex)
            {
                errors.Add("Could not read Direct3D 12 debug messages: " + ex.Message);
            }

            _infoQueue.Dispose();
        }

        try
        {
            Context.Dispose();
        }
        catch (Exception ex)
        {
            errors.Add("Context.Dispose failed: " + ex.Message);
        }

        foreach (string warning in warnings)
            TestReporter.Log("D3D12 warning: " + warning);

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Direct3D 12 validation reported errors:\n  " + string.Join("\n  ", errors));
        }
    }
}
