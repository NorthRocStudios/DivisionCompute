//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System;
using Vortice.Direct3D12;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Common base for GPU resources owned by a <see cref="DivisionComputeContext"/>:
    /// buffers and textures. Tracks the Direct3D 12 resource state and the queue that
    /// last used it so cross-queue dependencies can be resolved automatically.
    /// </summary>
    public abstract class DivisionGpuResource : IDisposable
    {
        internal DivisionGpuResource(
            DivisionComputeContext context,
            ID3D12Resource resource,
            ResourceStates initialState,
            long sizeInBytes)
        {
            Context = context;
            Resource = resource;
            State = initialState;
            SizeInBytes = sizeInBytes;
        }

        /// <summary>The context that owns the device and this resource.</summary>
        public DivisionComputeContext Context { get; }

        /// <summary>The underlying Direct3D 12 resource.</summary>
        public ID3D12Resource Resource { get; }

        /// <summary>Total size of the resource in bytes.</summary>
        public long SizeInBytes { get; protected set; }

        /// <summary>Debug name of the resource.</summary>
        public string Name
        {
            get => Resource.Name ?? string.Empty;
            set => Resource.Name = value;
        }

        internal ResourceStates State { get; set; }
        internal DivisionCommandQueue? ProducerQueue { get; set; }
        internal ulong ProducerFenceValue { get; set; }
        internal DivisionQueueType? LastQueueType { get; set; }
        internal object? ReservationOwner { get; set; }
        internal bool IsDisposed { get; private set; }

        internal abstract bool SupportsSrv { get; }
        internal abstract bool SupportsUav { get; }

        internal abstract void WriteSrvDescriptor(ID3D12Device device, CpuDescriptorHandle destination);
        internal abstract void WriteUavDescriptor(ID3D12Device device, CpuDescriptorHandle destination);

        /// <summary>
        /// Transitions the resource into <paramref name="target"/> and records the barrier.
        /// </summary>
        internal void Transition(DivisionCommandList list, ResourceStates target)
        {
            list.TrackResource(this);

            // Copy command lists can only touch default-heap resources in COMMON state;
            // transitions themselves are not valid on a copy queue.
            if (list.Queue.Type == DivisionQueueType.Copy)
            {
                if (State != ResourceStates.Common)
                {
                    throw new InvalidOperationException(
                        $"Resource '{Name}' is in state {State} and cannot be used on a copy queue; " +
                        "it must be in the COMMON state first.");
                }

                return;
            }

            if (State == target)
                return;

            list.Native.ResourceBarrierTransition(Resource, State, target, uint.MaxValue, ResourceBarrierFlags.None);
            State = target;
        }

        /// <summary>
        /// Records a UAV barrier for this resource.
        /// </summary>
        internal void UnorderedAccessBarrier(DivisionCommandList list)
        {
            list.TrackResource(this);
            list.Native.ResourceBarrierUnorderedAccessView(Resource);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (IsDisposed)
                return;

            Context.DisposeResource(this);
            IsDisposed = true;
            GC.SuppressFinalize(this);
        }
    }
}
