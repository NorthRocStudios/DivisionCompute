//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using System.Threading;
using SharpGen.Runtime;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// A GPU fence with firmware-side wait/signal and CPU-side wait support.
    /// </summary>
    /// <remarks>
    /// Use <see cref="DivisionCommandQueue.Signal"/> to have a queue signal this fence
    /// on the GPU, and <see cref="DivisionCommandQueue.Wait"/> to make a queue wait for
    /// it. <see cref="Wait"/> blocks the calling CPU thread.
    /// </remarks>
    public sealed class DivisionFence : IDisposable
    {
        private readonly ID3D12Fence _fence;
        private readonly AutoResetEvent _waitEvent = new(false);
        private readonly object _waitLock = new();
        private bool _disposed;

        internal DivisionFence(ID3D12Fence fence)
        {
            _fence = fence;
        }

        /// <summary>
        /// The current completed fence value.
        /// </summary>
        public ulong CompletedValue => _fence.CompletedValue;

        /// <summary>
        /// Signals the fence from the CPU.
        /// </summary>
        /// <param name="value">The value to signal.</param>
        public void Signal(ulong value)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _fence.Signal(value);
        }

        /// <summary>
        /// Blocks the calling thread until the GPU completes <paramref name="value"/>.
        /// </summary>
        /// <param name="value">The fence value to wait for.</param>
        /// <param name="timeoutMilliseconds">Timeout, or <see cref="uint.MaxValue"/> to wait forever.</param>
        /// <exception cref="TimeoutException">If the timeout expires first.</exception>
        public void Wait(ulong value, uint timeoutMilliseconds = uint.MaxValue)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_fence.CompletedValue >= value)
                return;

            lock (_waitLock)
            {
                if (_fence.CompletedValue >= value)
                    return;

                Result result = _fence.SetEventOnCompletion(value, _waitEvent);
                if (result.Failure)
                    throw new InvalidOperationException($"Could not register a fence wait: {result.Description}");

                if (timeoutMilliseconds == uint.MaxValue)
                {
                    _waitEvent.WaitOne();
                }
                else if (!_waitEvent.WaitOne(unchecked((int)timeoutMilliseconds)))
                {
                    throw new TimeoutException($"Timed out after {timeoutMilliseconds} ms waiting for fence value {value}.");
                }
            }
        }

        internal ID3D12Fence Native => _fence;

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _waitEvent.Dispose();
            _fence.Dispose();
        }
    }
}
