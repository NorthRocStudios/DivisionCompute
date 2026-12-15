//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using Vortice.Direct3D12;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// A raw GPU resource that has no shader-visible descriptor of its own (for
    /// example a work graph's backing memory). It still participates in resource-state
    /// tracking and cross-queue synchronization.
    /// </summary>
    internal sealed class DivisionOpaqueResource : DivisionGpuResource
    {
        internal DivisionOpaqueResource(
            DivisionComputeContext context,
            ID3D12Resource resource,
            ResourceStates initialState)
            : base(context, resource, initialState, (long)resource.Description.Width)
        {
        }

        internal override bool SupportsSrv => false;
        internal override bool SupportsUav => true;

        internal override void WriteSrvDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
            => throw new System.NotSupportedException("This resource has no shader resource view.");

        internal override void WriteUavDescriptor(ID3D12Device device, CpuDescriptorHandle destination)
            => throw new System.NotSupportedException("This resource has no unordered access view.");
    }
}
