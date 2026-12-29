//
// Copyright (c) 2026 Rex Woodfield and DivisionCompute contributors
//
// This file is part of DivisionCompute and is subject to the terms
// of the DivisionCompute License. See the LICENSE.txt file in the
// project root for full license terms.
//
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace DivisionEngine.Graphics
{
    /// <summary>
    /// Live pending state of a <see cref="ReadbackToken"/> owned by a <see cref="TextureReadback{T}"/>.
    /// </summary>
    internal interface IReadbackTokenOwner
    {
        bool IsPendingToken(ReadbackToken token);
    }

    /// <summary>
    /// CPU timings of one asynchronous readback operation, in milliseconds.
    /// </summary>
    /// <remarks>
    /// These are CPU wall-clock Stopwatch durations, not GPU timestamps. They split the
    /// blocking synchronous <c>GetData</c> into the three pieces the async path exposes:
    /// recording/submitting the copy, waiting for the copy's completion fence, and mapping
    /// plus copying rows into the caller's destination.
    /// </remarks>
    public readonly struct ReadbackTiming
    {
        /// <summary>Creates a timing record.</summary>
        /// <param name="copyRecordMs">CPU time spent recording and submitting the GPU copy.</param>
        /// <param name="waitMs">CPU time blocked waiting for the copy's completion fence.</param>
        /// <param name="copyOutMs">CPU time spent mapping, copying rows and unmapping.</param>
        public ReadbackTiming(double copyRecordMs, double waitMs, double copyOutMs)
        {
            CopyRecordMs = copyRecordMs;
            WaitMs = waitMs;
            CopyOutMs = copyOutMs;
        }

        /// <summary>CPU time spent recording and submitting the GPU copy (no wait).</summary>
        public double CopyRecordMs { get; }

        /// <summary>CPU time blocked waiting for the copy's completion fence; zero when it had already completed.</summary>
        public double WaitMs { get; }

        /// <summary>CPU time spent mapping the staging buffer, copying rows into the destination and unmapping.</summary>
        public double CopyOutMs { get; }

        /// <summary>Sum of <see cref="CopyRecordMs"/>, <see cref="WaitMs"/> and <see cref="CopyOutMs"/>.</summary>
        public double TotalMs => CopyRecordMs + WaitMs + CopyOutMs;

        /// <inheritdoc/>
        public override string ToString()
            => $"record={CopyRecordMs:F3} ms, wait={WaitMs:F3} ms, copyOut={CopyOutMs:F3} ms";
    }

    /// <summary>
    /// Completion handle for one GPU copy recorded by <see cref="TextureReadback{T}.Enqueue"/>.
    /// </summary>
    /// <remarks>
    /// A token is valid while its copy is pending and belongs to the readback that issued it.
    /// It becomes invalid once the copy is consumed or drained, or the readback is resized or
    /// disposed. <see cref="IsValid"/> queries that live state, so a stale copy of the struct
    /// reports false as soon as the copy is consumed.
    /// </remarks>
    public readonly struct ReadbackToken
    {
        internal ReadbackToken(IReadbackTokenOwner owner, int generation, ulong fenceValue, double copyRecordMs)
        {
            Owner = owner;
            Generation = generation;
            FenceValue = fenceValue;
            CopyRecordMs = copyRecordMs;
        }

        internal IReadbackTokenOwner? Owner { get; }
        internal int Generation { get; }
        internal double CopyRecordMs { get; }

        /// <summary>The queue fence value that completes when the GPU copy has finished.</summary>
        public ulong FenceValue { get; }

        /// <summary>True while this token's copy is still pending and can be consumed.</summary>
        public bool IsValid => Owner is { } owner && owner.IsPendingToken(this);
    }

    /// <summary>
    /// Persistent CPU-visible staging buffer and completion tracking for non-blocking readback
    /// of a 2D texture.
    /// </summary>
    /// <typeparam name="T">Texel type; must have a typed DXGI format (for example <c>float4</c> or <c>uint</c>).</typeparam>
    /// <remarks>
    /// <para>
    /// One committed readback-heap resource is allocated at construction (and only re-allocated
    /// by <see cref="Resize"/>), so per-frame readback does not create or destroy GPU resources.
    /// <see cref="Enqueue"/> records a copy from the texture into that staging buffer and submits
    /// it without any CPU wait or queue drain. The returned <see cref="ReadbackToken"/> identifies
    /// the copy's completion fence. <c>TryConsume</c> checks completion without blocking;
    /// <c>Consume</c> waits only for that copy's fence, maps the staging buffer and copies
    /// the rows (row pitch to tight packed) into the caller's destination.
    /// </para>
    /// <para>
    /// A single staging buffer holds one pending copy at a time. The intended live-path order is:
    /// consume the previous frame's token (which overlaps the current frame's GPU execution), then
    /// enqueue the current frame's copy. This gives one frame of readback latency; <see cref="Enqueue"/>
    /// throws while a previous token is still pending so the staging buffer can never be overwritten
    /// before it is read. Use two instances if two copies must be in flight at once.
    /// </para>
    /// <para>
    /// The copy is recorded on the context's DirectQueue by default, which matches the synchronous
    /// <c>GetData</c> path: same-queue submission order guarantees the copy sees the producer's
    /// output without any CPU wait, and the texture is left in the CopySource state. A CopyQueue
    /// may be supplied instead; the texture then passes through the COMMON state (via the existing
    /// cross-queue transition helper) and the copy queue waits on the producer's GPU fence. When
    /// the readback queue differs from the texture's producer, Enqueue records a GPU-side wait on
    /// the producer fence, so ordering does not depend on
    /// <see cref="DivisionComputeContextOptions.AutoSynchronizeQueues"/> for the copy itself.
    /// A CopyQueue readback still relies on AutoSynchronizeQueues (the default) or caller fences
    /// to order the next DirectQueue write after the copy.
    /// </para>
    /// <para>
    /// Enqueue and Consume must be called after every command list using the texture has been
    /// submitted (the texture must not be reserved by an open command list). Enqueue takes
    /// <see cref="DivisionComputeContext.SyncRoot"/> only around recording and submission; it never
    /// holds that lock while waiting on the GPU, and Consume never takes it while waiting, so a
    /// pending copy cannot deadlock submissions on other threads. Do not call Enqueue concurrently
    /// with Consume/Dispose on the same instance; the instance serializes them internally.
    /// </para>
    /// <para>
    /// Device loss: Enqueue, IsComplete, TryConsume and Consume throw
    /// <see cref="InvalidOperationException"/> (after raising <see cref="DivisionComputeContext.DeviceLost"/>
    /// through <see cref="DivisionComputeContext.CheckDeviceLost"/>) when the device is removed.
    /// <see cref="Drain"/> and <see cref="Dispose"/> are teardown-safe: they never block on a dead
    /// device, never throw for a dead device and are idempotent.
    /// </para>
    /// </remarks>
    public sealed class TextureReadback<T> : IReadbackTokenOwner, IDisposable where T : unmanaged
    {
        private readonly DivisionComputeContext _context;
        private readonly DivisionCommandQueue _queue;
        private readonly Format _format;
        private readonly int _elementSize;
        private readonly object _gate = new();

        private ID3D12Resource? _staging;
        private int _width;
        private int _height;
        private uint _rowPitch;
        private int _totalBytes;

        private bool _hasPending;
        private ulong _pendingFenceValue;
        private int _pendingGeneration;
        private double _pendingRecordMs;

        private volatile int _generation;
        private volatile bool _disposed;

        /// <summary>
        /// Creates a persistent readback for 2D textures of <paramref name="width"/> x
        /// <paramref name="height"/> texels of type <typeparamref name="T"/>.
        /// </summary>
        /// <param name="context">The context that owns the D3D12 device.</param>
        /// <param name="width">Texture width in texels.</param>
        /// <param name="height">Texture height in texels.</param>
        /// <param name="queue">
        /// Queue used for the copy. Defaults to <see cref="DivisionComputeContext.DirectQueue"/>;
        /// pass <see cref="DivisionComputeContext.CopyQueue"/> to copy on the copy queue.
        /// </param>
        public TextureReadback(DivisionComputeContext context, int width, int height, DivisionCommandQueue? queue = null)
        {
            ArgumentNullException.ThrowIfNull(context);
            GpuTexture2DHelpers.ValidateSize(width, height);

            DivisionCommandQueue readbackQueue = queue ?? context.DirectQueue;
            if (!ReferenceEquals(readbackQueue, context.DirectQueue) && !ReferenceEquals(readbackQueue, context.CopyQueue))
                throw new ArgumentException(
                    "A readback queue must be the context's DirectQueue or CopyQueue; the compute queue does not support resource transitions.",
                    nameof(queue));

            _context = context;
            _queue = readbackQueue;
            _format = GpuTexture2DHelpers.GetFormat<T>();
            _elementSize = GpuTexture2DHelpers.GetElementSize<T>();
            _width = width;
            _height = height;
            _rowPitch = DivisionD3D12Helpers.RowPitch(width, _elementSize);

            ulong totalBytes = (ulong)_rowPitch * (ulong)height;
            if (totalBytes > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(height), "The texture is too large for a single readback allocation.");

            _totalBytes = checked((int)totalBytes);
            _staging = CreateStaging(context, _totalBytes);
        }

        /// <summary>Width in texels of the textures this readback accepts.</summary>
        public int Width => _width;

        /// <summary>Height in texels of the textures this readback accepts.</summary>
        public int Height => _height;

        /// <summary>The DXGI format of the textures this readback accepts.</summary>
        public Format Format => _format;

        /// <summary>Size of one texel in bytes.</summary>
        public int ElementSize => _elementSize;

        /// <summary>The queue copies are submitted on.</summary>
        public DivisionCommandQueue Queue => _queue;

        /// <summary>True while a recorded copy is waiting to be consumed or drained.</summary>
        public bool IsPending => _hasPending;

        /// <summary>
        /// The pending copy's token, or <c>default</c> when nothing is pending or the readback is disposed.
        /// </summary>
        public ReadbackToken PendingToken
        {
            get
            {
                lock (_gate)
                {
                    return !_disposed && _hasPending
                        ? new ReadbackToken(this, _pendingGeneration, _pendingFenceValue, _pendingRecordMs)
                        : default;
                }
            }
        }

        /// <summary>
        /// Timings of the most recent Enqueue/Consume/TryConsume operation, in milliseconds.
        /// </summary>
        /// <remarks>
        /// After <see cref="Enqueue"/> the record contains only <see cref="ReadbackTiming.CopyRecordMs"/>.
        /// After a completed <c>Consume</c> or <c>TryConsume</c> it contains that
        /// token's copy-record time plus the wait and copy-out times.
        /// </remarks>
        public ReadbackTiming LastTiming { get; private set; }

        /// <summary>
        /// Records a GPU copy from <paramref name="texture"/> into the persistent staging buffer and
        /// submits it, without waiting on the CPU.
        /// </summary>
        /// <param name="texture">
        /// The 2D texture to copy. Its size, format and element size must match this readback.
        /// </param>
        /// <returns>A token identifying this copy's completion fence.</returns>
        /// <remarks>
        /// The copy is submitted on <see cref="Queue"/>. When that queue is the texture's producer
        /// queue, same-queue order makes the copy read the producer's output; when it is a different
        /// queue, a GPU-side wait on the producer fence is recorded before the copy. No CPU wait is
        /// performed. Call after all command lists that use <paramref name="texture"/> have been
        /// submitted; an open command list reserving the texture makes this throw.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// A previous copy is still pending, the texture is reserved by an open command list, a copy
        /// already failed, or the device was removed.
        /// </exception>
        /// <exception cref="ArgumentException">The texture does not match this readback's shape or format.</exception>
        /// <exception cref="ObjectDisposedException">The readback or texture has been disposed.</exception>
        public ReadbackToken Enqueue(DivisionTextureBase texture)
        {
            ArgumentNullException.ThrowIfNull(texture);

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_hasPending)
                    throw new InvalidOperationException(
                        "A readback copy is already pending on this TextureReadback. " +
                        "Consume, drain or discard it before enqueueing another.");

                ValidateTexture(texture);
                ThrowIfDeviceLost();

                ID3D12Resource staging = _staging ?? throw new ObjectDisposedException(nameof(TextureReadback<T>));
                long start = Stopwatch.GetTimestamp();
                ulong fenceValue;

                lock (_context.SyncRoot)
                {
                    if (texture.ReservationOwner is not null)
                        throw new InvalidOperationException(
                            $"Cannot read GPU texture '{texture.Name}' while it is used by an open command list.");

                    using (DivisionCommandList list = _queue.CreateCommandList())
                    {
                        // Same transition as the synchronous Read path: the texture is left in
                        // CopySource on the DirectQueue (the next producer transitions it back).
                        texture.Transition(list, ResourceStates.CopySource);

                        // If the producer ran on a different queue, order the copy behind it on the
                        // GPU. The existing cross-queue helper handles the COMMON-state transition,
                        // and this explicit wait covers the case where the texture was already in
                        // COMMON (where TrackResource inserts no wait of its own).
                        DivisionCommandQueue? producerQueue = texture.ProducerQueue;
                        ulong producerFenceValue = texture.ProducerFenceValue;
                        if (producerQueue is not null &&
                            producerFenceValue > 0 &&
                            !ReferenceEquals(producerQueue, _queue))
                        {
                            list.AddQueueWait(producerQueue, producerFenceValue);
                        }

                        var placed = new PlacedSubresourceFootPrint
                        {
                            Offset = 0,
                            Footprint = new SubresourceFootPrint(_format, (uint)_width, (uint)_height, 1, _rowPitch),
                        };

                        var destinationLocation = new TextureCopyLocation(staging, placed);
                        var sourceLocation = new TextureCopyLocation(texture.Resource, 0);
                        list.Native.CopyTextureRegion(destinationLocation, 0, 0, 0, sourceLocation, null);
                        list.Submit();

                        // SubmitEntry stamps every tracked resource with this submission's fence
                        // value, so the texture carries the completion fence of the copy.
                        fenceValue = texture.ProducerFenceValue;
                    }
                }

                if (fenceValue == 0)
                    throw new InvalidOperationException("The readback copy was submitted without a completion fence.");

                double copyRecordMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                _pendingFenceValue = fenceValue;
                _pendingGeneration = _generation;
                _pendingRecordMs = copyRecordMs;
                _hasPending = true;

                ReadbackToken token = new(this, _generation, fenceValue, copyRecordMs);
                LastTiming = new ReadbackTiming(copyRecordMs, 0.0, 0.0);
                return token;
            }
        }

        /// <summary>Returns true when the GPU copy for <paramref name="token"/> has completed.</summary>
        /// <exception cref="InvalidOperationException">The token is stale or the device was removed.</exception>
        /// <exception cref="ArgumentException">The token belongs to a different readback.</exception>
        /// <exception cref="ObjectDisposedException">The readback was disposed.</exception>
        public bool IsComplete(ReadbackToken token)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ValidatePendingToken(token);
                ThrowIfDeviceLost();
                return _queue.CompletedFenceValue >= token.FenceValue;
            }
        }

        /// <summary>
        /// Non-blocking consume: copies the completed staging contents into <paramref name="destination"/>
        /// and returns true, or returns false (leaving the token pending) when the GPU copy is not done yet.
        /// </summary>
        /// <param name="token">The token returned by <see cref="Enqueue"/>.</param>
        /// <param name="destination">
        /// Destination for the tight-packed rows; must hold at least <see cref="Width"/> * <see cref="Height"/> elements.
        /// </param>
        /// <returns>True when the copy was consumed; false when it is still pending.</returns>
        public bool TryConsume(ReadbackToken token, Span<T> destination)
            => TryConsume(token, destination, out _);

        /// <summary>
        /// Non-blocking consume with timings: copies the completed staging contents into
        /// <paramref name="destination"/> and returns true, or returns false (leaving the token pending)
        /// when the GPU copy is not done yet.
        /// </summary>
        /// <param name="token">The token returned by <see cref="Enqueue"/>.</param>
        /// <param name="destination">Destination for the tight-packed rows.</param>
        /// <param name="timing">
        /// Timings of this operation. On success this includes the copy's record time and the copy-out
        /// time; on a not-yet-complete check it contains the record time with zero wait and copy-out.
        /// </param>
        /// <returns>True when the copy was consumed; false when it is still pending.</returns>
        public bool TryConsume(ReadbackToken token, Span<T> destination, out ReadbackTiming timing)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ValidatePendingToken(token);
                ValidateDestination(destination);
                ThrowIfDeviceLost();

                if (_queue.CompletedFenceValue < token.FenceValue)
                {
                    timing = new ReadbackTiming(_pendingRecordMs, 0.0, 0.0);
                    LastTiming = timing;
                    return false;
                }

                double copyOutMs;
                try
                {
                    copyOutMs = CopyOut(destination);
                }
                catch
                {
                    if (IsDeviceLostSafe()) ClearPending();
                    throw;
                }

                timing = new ReadbackTiming(_pendingRecordMs, 0.0, copyOutMs);
                LastTiming = timing;
                ClearPending();
                return true;
            }
        }

        /// <summary>
        /// Waits only for <paramref name="token"/>'s completion fence and then copies the staging
        /// contents into <paramref name="destination"/>.
        /// </summary>
        /// <param name="token">The token returned by <see cref="Enqueue"/>.</param>
        /// <param name="destination">
        /// Destination for the tight-packed rows; must hold at least <see cref="Width"/> * <see cref="Height"/> elements.
        /// </param>
        /// <param name="timeoutMilliseconds">
        /// Maximum time to wait for the copy's fence; <see cref="uint.MaxValue"/> waits indefinitely.
        /// On timeout a <see cref="TimeoutException"/> is thrown and the token stays pending.
        /// </param>
        public void Consume(ReadbackToken token, Span<T> destination, uint timeoutMilliseconds = uint.MaxValue)
            => Consume(token, destination, out _, timeoutMilliseconds);

        /// <summary>
        /// Waits only for <paramref name="token"/>'s completion fence, copies the staging contents
        /// into <paramref name="destination"/> and reports per-operation timings.
        /// </summary>
        /// <param name="token">The token returned by <see cref="Enqueue"/>.</param>
        /// <param name="destination">Destination for the tight-packed rows.</param>
        /// <param name="timing">Timings of this operation: record time, fence wait time and map/copy time.</param>
        /// <param name="timeoutMilliseconds">
        /// Maximum time to wait for the copy's fence; <see cref="uint.MaxValue"/> waits indefinitely.
        /// On timeout a <see cref="TimeoutException"/> is thrown and the token stays pending.
        /// </param>
        /// <exception cref="TimeoutException">The copy did not complete within the timeout; the token remains pending.</exception>
        /// <exception cref="InvalidOperationException">The token is stale or the device was removed.</exception>
        /// <exception cref="ArgumentException">The token belongs to a different readback or the destination is too small.</exception>
        /// <exception cref="ObjectDisposedException">The readback was disposed.</exception>
        public void Consume(ReadbackToken token, Span<T> destination, out ReadbackTiming timing, uint timeoutMilliseconds = uint.MaxValue)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ValidatePendingToken(token);
                ValidateDestination(destination);
                ThrowIfDeviceLost();

                double waitMs = 0.0;
                if (_queue.CompletedFenceValue < token.FenceValue)
                {
                    long waitStart = Stopwatch.GetTimestamp();
                    bool signaled = WaitForFence(token.FenceValue, timeoutMilliseconds);
                    waitMs = Stopwatch.GetElapsedTime(waitStart).TotalMilliseconds;

                    if (IsDeviceLostSafe())
                    {
                        ClearPending();
                        ThrowIfDeviceLost();
                    }

                    if (!signaled)
                    {
                        timing = new ReadbackTiming(_pendingRecordMs, waitMs, 0.0);
                        LastTiming = timing;
                        throw new TimeoutException(
                            $"Timed out after {timeoutMilliseconds} ms waiting for the readback copy " +
                            $"(fence value {token.FenceValue}). The token is still pending and can be consumed again.");
                    }
                }

                double copyOutMs;
                try
                {
                    copyOutMs = CopyOut(destination);
                }
                catch
                {
                    if (IsDeviceLostSafe()) ClearPending();
                    throw;
                }

                timing = new ReadbackTiming(_pendingRecordMs, waitMs, copyOutMs);
                LastTiming = timing;
                ClearPending();
            }
        }

        /// <summary>
        /// Waits for the pending copy (if any) without copying it out, then invalidates its token.
        /// </summary>
        /// <remarks>
        /// Safe when nothing is pending and when the device has been removed; it never throws for a
        /// dead device. Use this when readback is being skipped while a token is still pending.
        /// </remarks>
        public void Drain()
        {
            lock (_gate)
            {
                if (_disposed) return;
                DrainPendingLocked();
            }
        }

        /// <summary>
        /// Resizes the staging buffer for a new texture size; a no-op when the size is unchanged.
        /// </summary>
        /// <remarks>
        /// Any pending copy is drained (waited for) and its token invalidated before the staging
        /// buffer is re-created. This is the only path, other than construction, that allocates a
        /// readback resource.
        /// </remarks>
        public void Resize(int width, int height)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                GpuTexture2DHelpers.ValidateSize(width, height);

                if (width == _width && height == _height)
                    return;

                uint rowPitch = DivisionD3D12Helpers.RowPitch(width, _elementSize);
                ulong totalBytes = (ulong)rowPitch * (ulong)height;
                if (totalBytes > int.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(height), "The texture is too large for a single readback allocation.");

                DrainPendingLocked();

                // Allocate the replacement before releasing the old buffer so a failed allocation
                // leaves the object in its previous, consistent shape.
                ID3D12Resource staging = CreateStaging(_context, checked((int)totalBytes));
                _staging?.Dispose();
                _staging = staging;
                _width = width;
                _height = height;
                _rowPitch = rowPitch;
                _totalBytes = checked((int)totalBytes);
                _generation++;
                LastTiming = default;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Idempotent. Waits for a pending copy before releasing the staging buffer; when the device
        /// is already removed it releases the buffer without waiting or throwing.
        /// </remarks>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                try
                {
                    DrainPendingLocked();
                }
                catch
                {
                    // Teardown must release the staging buffer even when the fence could not be
                    // waited on; the device is being torn down or removed.
                }

                ClearPending();
                _disposed = true;
                _staging?.Dispose();
                _staging = null;
            }

            GC.SuppressFinalize(this);
        }

        bool IReadbackTokenOwner.IsPendingToken(ReadbackToken token)
            => _hasPending
                && ReferenceEquals(token.Owner, this)
                && token.Generation == _pendingGeneration
                && token.Generation == _generation;

        private static ID3D12Resource CreateStaging(DivisionComputeContext context, int totalBytes)
        {
            ID3D12Resource resource = context.Device.CreateCommittedResource(
                new HeapProperties(HeapType.Readback),
                HeapFlags.None,
                DivisionD3D12Helpers.BufferDescription((ulong)totalBytes, ResourceFlags.None),
                ResourceStates.CopyDest,
                null);
            resource.Name = "DivisionCompute.TextureReadback";
            return resource;
        }

        private void ValidateTexture(DivisionTextureBase texture)
        {
            if (!ReferenceEquals(texture.Context, _context))
                throw new ArgumentException("The texture belongs to a different DivisionComputeContext.", nameof(texture));

            if (texture.IsDisposed)
                throw new ObjectDisposedException(texture.Name, "The texture has been disposed.");

            if (texture.Depth != 1 || texture.Width != _width || texture.Height != _height)
                throw new ArgumentException(
                    $"The texture is {texture.Width}x{texture.Height}x{texture.Depth} but this readback is " +
                    $"{_width}x{_height}. Resize the readback when the render size changes.",
                    nameof(texture));

            if (texture.Format != _format || texture.ElementSize != _elementSize)
                throw new ArgumentException(
                    $"The texture format {texture.Format} (element size {texture.ElementSize}) does not match " +
                    $"this readback ({_format}, element size {_elementSize}).",
                    nameof(texture));
        }

        private void ValidateDestination(Span<T> destination)
        {
            int required = checked(_width * _height);
            if (destination.Length < required)
                throw new ArgumentException(
                    $"The destination has {destination.Length} elements but the readback requires {required}.",
                    nameof(destination));
        }

        private void ValidatePendingToken(ReadbackToken token)
        {
            if (token.Owner is null)
                throw new InvalidOperationException(
                    "The readback token is not valid. It may be the default token, or its copy was already consumed or drained.");

            if (!ReferenceEquals(token.Owner, this))
                throw new ArgumentException("The readback token belongs to a different TextureReadback instance.", nameof(token));

            if (!_hasPending || token.Generation != _pendingGeneration || token.Generation != _generation)
                throw new InvalidOperationException(
                    "The readback token is no longer valid: its copy was already consumed or drained, " +
                    "or the readback was resized or disposed.");

            if (token.FenceValue != _pendingFenceValue)
                throw new InvalidOperationException("The readback token does not match the pending copy.");
        }

        private void ClearPending()
        {
            _hasPending = false;
        }

        private void ThrowIfDeviceLost()
        {
            if (!_context.IsDeviceLost)
                return;

            _context.CheckDeviceLost();
            throw new InvalidOperationException(
                "The Direct3D 12 device was removed; the readback copy cannot complete.");
        }

        private bool IsDeviceLostSafe()
        {
            try
            {
                return _context.IsDeviceLost;
            }
            catch
            {
                return true;
            }
        }

        private bool WaitForFence(ulong fenceValue, uint timeoutMilliseconds)
        {
            if (_queue.CompletedFenceValue >= fenceValue)
                return true;

            // A fresh event per wait keeps a timed-out registration from satisfying a later wait.
            using var waitEvent = new AutoResetEvent(false);
            Result result = _queue.NativeFence.SetEventOnCompletion(fenceValue, waitEvent);
            if (result.Failure)
            {
                if (IsDeviceLostSafe())
                    return true; // The caller re-checks the device state and reports the loss.

                throw new InvalidOperationException($"Could not register a readback fence wait: {result.Description}");
            }

            if (timeoutMilliseconds == uint.MaxValue)
            {
                waitEvent.WaitOne();
                return true;
            }

            int timeout = (int)Math.Min(timeoutMilliseconds, int.MaxValue);
            return waitEvent.WaitOne(timeout);
        }

        private double CopyOut(Span<T> destination)
        {
            ThrowIfDeviceLost();

            ID3D12Resource staging = _staging ?? throw new ObjectDisposedException(nameof(TextureReadback<T>));
            long start = Stopwatch.GetTimestamp();
            Span<byte> mapped;
            try
            {
                mapped = staging.Map<byte>(0, _totalBytes);
            }
            catch (Exception ex) when (IsDeviceLostSafe())
            {
                throw new InvalidOperationException(
                    "Mapping the readback staging buffer failed because the Direct3D 12 device was removed.", ex);
            }

            try
            {
                unsafe
                {
                    fixed (T* destinationPointer = destination)
                    {
                        byte* destinationBytes = (byte*)destinationPointer;
                        byte* sourceBytes = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(mapped));
                        int rowBytes = _width * _elementSize;

                        // Same row copy as the synchronous Read path: mapped row pitch to tight packed.
                        for (int y = 0; y < _height; y++)
                        {
                            byte* src = sourceBytes + (long)y * _rowPitch;
                            byte* dst = destinationBytes + (long)y * rowBytes;
                            System.Buffer.MemoryCopy(src, dst, rowBytes, rowBytes);
                        }
                    }
                }
            }
            finally
            {
                staging.Unmap(0, null);
            }

            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        private void DrainPendingLocked()
        {
            if (!_hasPending)
                return;

            ulong fenceValue = _pendingFenceValue;
            ClearPending();

            if (IsDeviceLostSafe())
                return;

            try
            {
                WaitForFence(fenceValue, uint.MaxValue);
            }
            catch (Exception) when (IsDeviceLostSafe())
            {
                // The device went away while draining; there is no copy left to wait for.
            }
        }
    }
}
