//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.Graphics;
using SharpGen.Runtime;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// The kind of Direct3D 12 command queue.
    /// </summary>
    public enum DivisionQueueType
    {
        /// <summary>Supports compute and copy work; the default queue.</summary>
        Direct,
        /// <summary>Async-compute queue for work that can overlap the default queue.</summary>
        Compute,
        /// <summary>Copy-only queue for uploads and readbacks.</summary>
        Copy,
    }

    /// <summary>
    /// A Direct3D 12 command queue with its own command allocator pool and completion fence.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each queue signals an internal fence after every submission. When
    /// <see cref="DivisionComputeContextOptions.AutoSynchronizeQueues"/> is enabled, a
    /// submission on one queue waits for the other queues that last touched each of its
    /// resources before executing.
    /// </para>
    /// </remarks>
    public sealed class DivisionCommandQueue : IDisposable
    {
        private readonly DivisionComputeContext _context;
        private readonly ID3D12CommandQueue _queue;
        private readonly ID3D12Fence _fence;
        private readonly CommandListEntry[] _entries;
        private readonly object _gate = new();
        private ulong _nextFenceValue;
        private bool _disposed;

        internal DivisionCommandQueue(DivisionComputeContext context, DivisionQueueType type, int queueIndex)
        {
            _context = context;
            Type = type;
            QueueIndex = queueIndex;

            CommandListType listType = ToListType(type);
            _queue = context.Device.CreateCommandQueue(listType, CommandQueuePriority.Normal, CommandQueueFlags.None, 0);
            _fence = context.Device.CreateFence(0, FenceFlags.None);

            int poolSize = context.Options.CommandListPoolSize;
            _entries = new CommandListEntry[poolSize];

            for (int i = 0; i < poolSize; i++)
            {
                ID3D12CommandAllocator allocator = context.Device.CreateCommandAllocator(listType);
                ID3D12GraphicsCommandList list = context.Device.CreateCommandList<ID3D12GraphicsCommandList>(listType, allocator, null);
                list.Close();

                ulong descriptorOffset = (ulong)((queueIndex * poolSize + i) * context.Options.DescriptorsPerCommandList);
                _entries[i] = new CommandListEntry(i, allocator, list, descriptorOffset);
                _entries[i].Recording = false;
            }
        }

        /// <summary>The queue type.</summary>
        public DivisionQueueType Type { get; }

        /// <summary>The queue's current completed fence value.</summary>
        public ulong CompletedFenceValue => _fence.CompletedValue;

        internal int QueueIndex { get; }
        internal ID3D12Fence NativeFence => _fence;
        internal ID3D12CommandQueue NativeQueue => _queue;

        /// <summary>
        /// Creates an empty command list bound to this queue. Submit or dispose it.
        /// </summary>
        public DivisionCommandList CreateCommandList() => new(_context, this);

        /// <summary>
        /// Returns this queue's GPU timestamp counter frequency in ticks per second,
        /// for converting D3D12 timestamp query values into durations.
        /// </summary>
        public ulong GetTimestampFrequency()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Result result = _queue.GetTimestampFrequency(out ulong frequency);
            if (result.Failure)
                throw new InvalidOperationException($"Could not query the GPU timestamp frequency: {result.Description}");
            return frequency;
        }

        /// <summary>
        /// Makes the GPU wait on this queue for a fence value.
        /// </summary>
        public void Wait(DivisionFence fence, ulong value)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(fence);
            Result result = _queue.Wait(fence.Native, value);
            if (result.Failure)
                throw new InvalidOperationException($"Queue wait failed: {result.Description}");
        }

        /// <summary>
        /// Makes this queue signal a fence on the GPU.
        /// </summary>
        public void Signal(DivisionFence fence, ulong value)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(fence);
            Result result = _queue.Signal(fence.Native, value);
            if (result.Failure)
                throw new InvalidOperationException($"Queue signal failed: {result.Description}");
        }

        /// <summary>
        /// Blocks until all work submitted to this queue has completed.
        /// </summary>
        public void WaitIdle()
        {
            ulong value;
            lock (_context.SyncRoot)
            {
                value = _nextFenceValue;
            }

            WaitForFenceValue(value);
        }

        internal void WaitForFenceValue(ulong value)
        {
            if (value == 0 || _fence.CompletedValue >= value)
                return;

            using var waitEvent = new AutoResetEvent(false);
            Result result = _fence.SetEventOnCompletion(value, waitEvent);
            if (result.Failure)
                throw new InvalidOperationException($"Could not register an internal fence wait: {result.Description}");
            waitEvent.WaitOne();
        }

        internal CommandListEntry AcquireEntry()
        {
            lock (_gate)
            {
                // Reuse an entry whose previous submission has completed.
                foreach (CommandListEntry entry in _entries)
                {
                    if (!entry.InUse && IsComplete(entry.FenceValue))
                    {
                        PrepareEntry(entry);
                        return entry;
                    }
                }

                // No completed entries: wait for the oldest idle one.
                CommandListEntry? oldest = null;
                foreach (CommandListEntry entry in _entries)
                {
                    if (!entry.InUse && (oldest is null || entry.FenceValue < oldest.FenceValue))
                        oldest = entry;
                }

                if (oldest is null)
                    throw new InvalidOperationException(
                        $"All {_entries.Length} command lists on the {Type} queue are in use. " +
                        "Submit or dispose an open command list before acquiring another.");

                WaitForFenceValue(oldest.FenceValue);
                PrepareEntry(oldest);
                return oldest;
            }
        }

        private bool IsComplete(ulong value) => value == 0 || _fence.CompletedValue >= value;

        private void PrepareEntry(CommandListEntry entry)
        {
            if (entry.Recording)
            {
                entry.List.Close();
                entry.Recording = false;
            }

            entry.Allocator.Reset();
            entry.List.Reset(entry.Allocator, null);
            entry.DescriptorCursor = 0;
            entry.InUse = true;
            entry.Recording = true;
        }

        internal void AbandonEntry(CommandListEntry entry)
        {
            lock (_gate)
            {
                if (entry.Recording)
                {
                    try
                    {
                        entry.List.Close();
                    }
                    catch
                    {
                        // The list may already be closed; the allocator is reset on next use.
                    }

                    entry.Recording = false;
                }

                entry.InUse = false;
                entry.FenceValue = 0;
                entry.DescriptorCursor = 0;
            }
        }

        internal void SubmitEntry(
            CommandListEntry entry,
            List<DivisionGpuResource> resources,
            List<(DivisionCommandQueue Queue, ulong FenceValue)>? extraWaits = null)
        {
            entry.List.Close();
            lock (_gate)
            {
                entry.Recording = false;
            }

            if (extraWaits is not null)
            {
                foreach ((DivisionCommandQueue waitQueue, ulong fenceValue) in extraWaits)
                {
                    if (fenceValue == 0 || ReferenceEquals(waitQueue, this))
                        continue;

                    Result waitResult = _queue.Wait(waitQueue.NativeFence, fenceValue);
                    if (waitResult.Failure)
                        throw new InvalidOperationException($"Queue wait failed: {waitResult.Description}");
                }
            }

            if (_context.Options.AutoSynchronizeQueues)
            {
                foreach (DivisionGpuResource resource in resources)
                {
                    DivisionCommandQueue? producer = resource.ProducerQueue;
                    if (producer is not null && !ReferenceEquals(producer, this) && resource.ProducerFenceValue > 0)
                    {
                        Result waitResult = _queue.Wait(producer.NativeFence, resource.ProducerFenceValue);
                        if (waitResult.Failure)
                            throw new InvalidOperationException($"Cross-queue wait failed: {waitResult.Description}");
                    }
                }
            }

            _queue.ExecuteCommandList(entry.List);

            ulong value = ++_nextFenceValue;
            Result signalResult = _queue.Signal(_fence, value);
            if (signalResult.Failure)
                throw new InvalidOperationException($"Queue completion signal failed: {signalResult.Description}");

            foreach (DivisionGpuResource resource in resources)
            {
                resource.ProducerQueue = this;
                resource.ProducerFenceValue = value;
                resource.LastQueueType = Type;
            }

            lock (_gate)
            {
                entry.FenceValue = value;
                entry.InUse = false;
            }
        }

        private static CommandListType ToListType(DivisionQueueType type) => type switch
        {
            DivisionQueueType.Direct => CommandListType.Direct,
            DivisionQueueType.Compute => CommandListType.Compute,
            DivisionQueueType.Copy => CommandListType.Copy,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown queue type."),
        };

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;

            try
            {
                WaitIdle();
            }
            catch
            {
                // Shutdown should still release what it can even if the device was removed.
            }

            _disposed = true;

            foreach (CommandListEntry entry in _entries)
                entry.Dispose();

            _fence.Dispose();
            _queue.Dispose();
        }
    }
}
