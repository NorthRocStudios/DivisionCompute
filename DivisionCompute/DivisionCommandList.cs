//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using DivisionEngine.Graphics;
using Vortice.Direct3D12;

namespace DivisionEngine
{
    /// <summary>
    /// Pooled command allocator/list pair owned by a queue.
    /// </summary>
    internal sealed class CommandListEntry
    {
        internal CommandListEntry(int index, ID3D12CommandAllocator allocator, ID3D12GraphicsCommandList list, ulong descriptorBlockOffset)
        {
            Index = index;
            Allocator = allocator;
            List = list;
            DescriptorBlockOffset = descriptorBlockOffset;
        }

        internal int Index { get; }
        internal ID3D12CommandAllocator Allocator { get; }
        internal ID3D12GraphicsCommandList List { get; }
        internal ID3D12GraphicsCommandList10? List10 { get; private set; }
        internal ulong DescriptorBlockOffset { get; }
        internal uint DescriptorCursor { get; set; }
        internal ulong FenceValue { get; set; }
        internal bool InUse { get; set; }
        internal bool Recording { get; set; }

        internal ID3D12GraphicsCommandList10 GetList10()
        {
            if (List10 is not null)
                return List10;

            try
            {
                List10 = List.QueryInterface<ID3D12GraphicsCommandList10>();
                return List10;
            }
            catch (Exception ex)
            {
                throw new NotSupportedException(
                    "Work graphs require ID3D12GraphicsCommandList10 (Direct3D 12 Work Graphs Tier 1.0). " +
                    "This device or runtime does not provide it.", ex);
            }
        }

        internal void Dispose()
        {
            List10?.Dispose();
            List.Dispose();
            Allocator.Dispose();
        }
    }

    /// <summary>
    /// Records dispatches, copies, barriers and work graph launches into one Direct3D 12
    /// command list. Submit it with <see cref="Submit"/> when the batch is complete.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A command list reserves every GPU resource it records against until it is
    /// submitted or disposed: another open command list cannot touch the same resource.
    /// This keeps resource-state tracking unambiguous across explicit batches. For
    /// single dispatches the simple <c>Dispatch</c> overloads create and submit a list
    /// for you.
    /// </para>
    /// <para>
    /// Disposing a list without submitting it rolls back the resource states it
    /// recorded and returns it to the queue's pool.
    /// </para>
    /// </remarks>
    public sealed class DivisionCommandList : IDisposable
    {
        private readonly DivisionComputeContext _context;
        private readonly List<DivisionGpuResource> _resources = [];
        private readonly HashSet<DivisionGpuResource> _resourceSet = [];
        private readonly List<(DivisionGpuResource Resource, ResourceStates OldState)> _stateSnapshots = [];
        private readonly List<(DivisionCommandQueue Queue, ulong FenceValue)> _extraWaits = [];
        private readonly CommandListEntry _entry;
        private bool _recording = true;
        private bool _submitted;
        private bool _disposed;
        private bool _registered = true;

        internal DivisionCommandList(DivisionComputeContext context, DivisionCommandQueue queue)
        {
            _context = context;
            Queue = queue;

            lock (context.SyncRoot)
            {
                _entry = queue.AcquireEntry();
                context.RegisterOpenCommandList();
            }
        }

        /// <summary>The queue this list belongs to.</summary>
        public DivisionCommandQueue Queue { get; }

        /// <summary>The underlying command list. Advanced interop only.</summary>
        public ID3D12GraphicsCommandList Native => _entry.List;

        internal DivisionComputeContext Context => _context;
        internal bool IsRecording => _recording;
        internal ID3D12GraphicsCommandList10 Native10 => _entry.GetList10();

        internal uint AllocateDescriptors(uint count)
        {
            if (!_recording)
                throw new InvalidOperationException("The command list is no longer recording.");

            ulong end = (ulong)_entry.DescriptorCursor + count;
            if (end > (ulong)_context.Options.DescriptorsPerCommandList)
                throw new InvalidOperationException(
                    $"The command list ran out of descriptors ({_context.Options.DescriptorsPerCommandList} per list). " +
                    "Split the batch into smaller command lists.");

            uint offset = _entry.DescriptorCursor;
            _entry.DescriptorCursor = (uint)end;
            return offset;
        }

        internal CpuDescriptorHandle GetCpuDescriptorHandle(uint localOffset)
            => _context.GetCpuDescriptorHandle(_entry.DescriptorBlockOffset + localOffset);

        internal GpuDescriptorHandle GetGpuDescriptorHandle(uint localOffset)
            => _context.GetGpuDescriptorHandle(_entry.DescriptorBlockOffset + localOffset);

        /// <summary>
        /// Reserves a resource for the lifetime of this list and records it for
        /// cross-queue synchronization. Throws if another open list already owns it.
        /// </summary>
        internal void TrackResource(DivisionGpuResource resource)
        {
            if (!_recording)
                throw new InvalidOperationException("The command list is no longer recording.");

            if (resource.IsDisposed)
                throw new ObjectDisposedException(resource.Name);

            if (resource.ReservationOwner is { } owner && !ReferenceEquals(owner, this))
                throw new InvalidOperationException(
                    $"GPU resource '{resource.Name}' is already used by another open command list. " +
                    "Submit or dispose that command list before using the resource here.");

            if (resource.ReservationOwner is null)
            {
                // A resource that was last used by a different command-list type must pass
                // through COMMON before this queue can transition it. Submit the COMMON
                // barrier on its previous queue and make this list's queue wait for that
                // internal submission.
                if (resource.State != ResourceStates.Common &&
                    resource.LastQueueType is { } lastType &&
                    lastType != Queue.Type &&
                    resource.ProducerQueue is { } previousQueue)
                {
                    using (DivisionCommandList helper = previousQueue.CreateCommandList())
                    {
                        resource.Transition(helper, ResourceStates.Common);
                        helper.Submit();
                    }

                    if (resource.ProducerQueue is { } waitQueue && resource.ProducerFenceValue > 0)
                        _extraWaits.Add((waitQueue, resource.ProducerFenceValue));
                }

                resource.ReservationOwner = this;
                _stateSnapshots.Add((resource, resource.State));
            }

            if (_resourceSet.Add(resource))
                _resources.Add(resource);
        }

        /// <summary>
        /// Adds a GPU-side wait on <paramref name="queue"/>'s completion fence before this list
        /// executes. Readback copies use this to order a copy behind a producer on another queue
        /// even when <see cref="DivisionComputeContextOptions.AutoSynchronizeQueues"/> is disabled.
        /// </summary>
        internal void AddQueueWait(DivisionCommandQueue queue, ulong fenceValue)
        {
            ArgumentNullException.ThrowIfNull(queue);

            if (fenceValue == 0)
                return;

            if (!_recording)
                throw new InvalidOperationException("The command list is no longer recording.");

            _extraWaits.Add((queue, fenceValue));
        }

        /// <summary>
        /// Closes and submits the command list on its queue. Cross-queue waits are
        /// inserted before execution when configured.
        /// </summary>
        public void Submit()
        {
            lock (_context.SyncRoot)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_submitted)
                    throw new InvalidOperationException("This command list has already been submitted.");

                if (!_recording)
                    throw new InvalidOperationException("This command list can no longer be submitted.");

                _recording = false;

                try
                {
                    Queue.SubmitEntry(_entry, _resources, _extraWaits);
                    _submitted = true;
                }
                catch
                {
                    Queue.AbandonEntry(_entry);
                    RestoreStateSnapshots();
                    throw;
                }
                finally
                {
                    _context.UnregisterOpenCommandList();
                    _registered = false;
                    ReleaseReservations();
                    _stateSnapshots.Clear();
                }
            }
        }

        private void ReleaseReservations()
        {
            foreach (DivisionGpuResource resource in _resources)
            {
                if (ReferenceEquals(resource.ReservationOwner, this))
                    resource.ReservationOwner = null;
            }

            _resources.Clear();
            _resourceSet.Clear();
        }

        private void RestoreStateSnapshots()
        {
            for (int i = _stateSnapshots.Count - 1; i >= 0; i--)
            {
                (DivisionGpuResource resource, ResourceStates oldState) = _stateSnapshots[i];
                resource.State = oldState;
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
                return;

            lock (_context.SyncRoot)
            {
                if (_disposed)
                    return;

                if (!_submitted && _recording)
                {
                    _recording = false;
                    RestoreStateSnapshots();
                    Queue.AbandonEntry(_entry);
                }

                if (_registered)
                {
                    _context.UnregisterOpenCommandList();
                    _registered = false;
                }

                ReleaseReservations();
                _stateSnapshots.Clear();
                _extraWaits.Clear();
                _disposed = true;
            }
        }
    }
}
