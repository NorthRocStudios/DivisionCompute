# Migration guide: Direct3D 11/FXC → Direct3D 12/DXC

This guide is for:

- consumers upgrading from an older `NorthRoc.DivisionCompute` (the Direct3D 11 / FXC line, 0.1–0.5.x) to the Direct3D 12 / DXC backend in this repository, and
- maintainers migrating [DivisionEngine](https://github.com/NorthRocStudios/DivisionEngine) to this backend.

The target is package version **0.9.0** in this repository. There is **no Direct3D 11 compatibility layer**: the old backend, the D3D11 win32 types, and the FXC dependency are gone. Shader authoring stays the same; host code around the device changes.

## Why migrate

- **DXC and DXIL instead of FXC and DXBC.** The translator and runtime now target shader models 6.0–6.9, with DXC 1.9.2602.17 delivered through `Vortice.Dxc.Native`. No Windows SDK is required.
- **Much faster compilation of the worst shaders.** Before this migration, DivisionEngine's `SDFShader3D` Execute kernel took roughly 11 minutes to compile with FXC (`SkipOptimization`, the unoptimized path the engine uses while the optimized variant builds in the background). Compiling the same HLSL with DXC 1.9.2602.17 (`-Od`) produced 3.23 MB of DXIL in about **31 seconds** in a single measurement on the development machine. That is roughly a 20× improvement for the pathological shader. Your shader mix and hardware will differ; measure with the engine CLI and `--verbose` after migrating.
- **Groupshared memory, wave/quad intrinsics, and work graphs** are supported by the same translator and runtime.
- **Async compute** is now a first-class part of the API: `DirectQueue`, `ComputeQueue`, `CopyQueue`, fences, command-list batching, and automatic cross-queue synchronization.
- **Build-time generation still works**, including work graphs, with a `.dxil` disk cache and parallel per-kernel compilation.

## Requirements and packages

- .NET 10 or later.
- Windows 10/11 with Direct3D 12 and feature level 11_0 or later.
- A device with shader model 6.0 for the default profile. Shader model 6.5 is required for `Wave.Match` and `Wave.MultiPrefix*`; shader model 6.8 and Work Graphs Tier 1.0 are required for work graphs.
- New package dependencies: `Vortice.Direct3D12` 3.8.3, `Vortice.Dxc` 3.8.3, and transitively `Vortice.Dxc.Native` 1.0.5 (DXC 1.9.2602.17). `Vortice.Dxc.Native` carries native `dxcompiler.dll`/`dxil.dll` for Windows x64/ARM64 (and other RIDs); expect a larger package footprint than the D3D11 line.
- Remove direct references to `Vortice.Direct3D11` or `Vortice.D3DCompiler` if you added them yourself. If you used `Vortice.D3DCompiler.ShaderFlags`, replace it with `DivisionEngine.ShaderFlags`; if you used D3D11 types from Vortice, they no longer belong in your DivisionCompute host code.

## Host API map

| Concern | Old (0.5.x, Direct3D 11) | New (Direct3D 12) |
| --- | --- | --- |
| Context creation | `new DivisionComputeContext()` | `new DivisionComputeContext()` or `new DivisionComputeContext(options)` |
| Device | `context.Device` is `ID3D11Device` | `context.Device` is `ID3D12Device` |
| Immediate context | `context.Context` is `ID3D11DeviceContext` | Removed. Use `DirectQueue`, `ComputeQueue`, `CopyQueue` and `DivisionCommandList` |
| Compiler | `context.Compiler` | `context.Compiler` (associated with the context and its shader model) |
| Shader flags | `Vortice.D3DCompiler.ShaderFlags` | `DivisionEngine.ShaderFlags` |
| Shader compile result | DXBC blobs | DXIL blobs (`IsWorkGraph` is new) |
| Device lost | `IsDeviceLost`, `CheckDeviceLost`, `DeviceLost` event | Same API; event is still raised the first time `CheckDeviceLost` observes removal |
| Shader resource readback | `GetData(context, ...)` | `GetData()`, `GetData(span)`, `GetData(queue)` |
| Shader resource upload | `SetData(context, ...)`, raw `UpdateSubresource` | `SetData(...)`, `SetData(elementOffset, ...)`, optional queue |
| Texture copy | `CopyTo(context, destination)` | `CopyTo(destination, queue?)` |
| Resource views | `.Srv` / `.Uav` and raw `SetSrv` / `SetUav` / `SetConstantBuffer` | Typed `Set*` methods; runtime writes descriptors per dispatch. `.Resource` is now `ID3D12Resource` |
| Queues and fences | Immediate context only | `DirectQueue`, `ComputeQueue`, `CopyQueue`, `DivisionFence`, `DivisionCommandList` |
| Disk cache | `.dxbc` | `.dxil`; old `.dxbc` files are ignored |

New context members: `Options`, `Features`, `DirectQueue`, `ComputeQueue`, `CopyQueue`, `CreateFence`, `WaitForIdle`, and the existing `CreateShader`/`CompileShader` plus `CreateWorkGraph`/`CompileWorkGraph`. New options live on `DivisionComputeContextOptions`: `EnableDebugLayer`, `EnableGpuBasedValidation`, `UseWarp`, `AllowSoftwareAdapter`, `AdapterIndex`, `AutoSynchronizeQueues`, `CommandListPoolSize`, `DescriptorsPerCommandList`, `UploadRingSizeInBytes`, and `ShaderModel` (default 6.0).

### Removed `DivisionShader` members

- `DivisionShader.FromCompilation(...)` — use `context.CreateShader(compilation, shaderType)` or `context.CompileShader(shaderType)`.
- `SetResourceLayout(...)`, `EnableUniforms(...)` — layouts and uniforms are installed automatically from the compilation/descriptor.
- `SetUav`, `SetSrv`, and `SetConstantBuffer` — use the typed setters (`SetStructuredBuffer`, `SetRWStructuredBuffer`, `SetTexture2D`, `SetBuffer`, and friends). There are no public view properties to bind.
- `ResourceLayout`, `GetThreadGroupSize`, `GetUniformData`, `UniformNames`, `UniformBufferName`, and the `Set*` uniform methods remain (the `UniformBufferName` constant is kept for consumers that compare against the uniform buffer's name).

### Removed resource members

- Public resource constructors that took an `ID3D11Device` are gone. Create resources through the context factories (`context.CreateStructuredBuffer`, `CreateRWStructuredBuffer`, `CreateBuffer`, `CreateRWBuffer`, `CreateTexture2D`, `CreateRWTexture2D`, `CreateTexture3D`, `CreateRWTexture3D`).
- `StructuredBuffer<T>.Buffer`, `RWStructuredBuffer<T>.Buffer`, `Texture2D<T>.Texture`, and the `.Srv`/`.Uav` properties are gone. `DivisionGpuResource.Resource` is now the `ID3D12Resource` for raw interop; the runtime owns view/descriptor creation.
- The CPU-side buffer/texture indexers (`buffer[i]`, `texture[coord]`) belonged to the D3D11 resource wrappers. Use `GetData`/`SetData` on the CPU. Indexers inside a `[Shader]`/`[WorkGraph]` struct are unchanged and still translate to HLSL indexing.
- `Buffer<T>` now has `SetData` and partial-range update overloads. Previously only `StructuredBuffer<T>`/`RWStructuredBuffer<T>`/`RWBuffer<T>` could be uploaded, which is why D3D11 code commonly used raw `UpdateSubresource` for typed buffers.

## Minimal before and after

Before (Direct3D 11):

```csharp
using var context = new DivisionComputeContext();
using var shader = context.CompileShader(typeof(DoubleShader));

using var input = context.CreateStructuredBuffer(items);
using var output = context.CreateRWStructuredBuffer<Item>(items.Length);

shader.SetStructuredBuffer("input", input);
shader.SetRWStructuredBuffer("output", output);
shader.Dispatch(shader.FindKernel("Execute"), groupsX, 1, 1);

Item[] result = output.GetData(context.Context);
```

After (Direct3D 12):

```csharp
using var context = new DivisionComputeContext();
using var shader = context.CompileShader(typeof(DoubleShader));

using var input = context.CreateStructuredBuffer(items);
using var output = context.CreateRWStructuredBuffer<Item>(items.Length);

shader.SetStructuredBuffer("input", input);
shader.SetRWStructuredBuffer("output", output);
shader.Dispatch(shader.FindKernel("Execute"), groupsX, 1, 1);

Item[] result = output.GetData();                       // default queue
// or: Item[] result = output.GetData(context.ComputeQueue);
```

If you want the debug layer or an explicit shader model, pass options:

```csharp
using var context = new DivisionComputeContext(new DivisionComputeContextOptions
{
    EnableDebugLayer = true,
    ShaderModel = DivisionShaderModel.Model6_5,
});
```

`CompileShader(Type)` uses the context's `ShaderModel` and default DXC optimization. The old API did not have a flags parameter on the context either; code that compiled with explicit flags used `DivisionShaderCompiler.CompileHLSL`. That pattern still works and gains a shader-model argument:

```csharp
HLSLTranslationResult translation = context.Compiler.TranslateShader(typeof(MyShader));
HLSLCompilationResult compilation = DivisionShaderCompiler.CompileHLSL(
    translation,
    ShaderFlags.SkipOptimization,
    context.Options.ShaderModel);
using DivisionShader shader = context.CreateShader(compilation, typeof(MyShader));
```

## Resource calls

The resource **factories on `DivisionComputeContext` are unchanged**:

`CreateStructuredBuffer`, `CreateRWStructuredBuffer`, `CreateBuffer`, `CreateRWBuffer`, `CreateTexture2D`, `CreateRWTexture2D`, `CreateTexture3D`, and `CreateRWTexture3D`.

Only the instance calls that took an `ID3D11DeviceContext` change:

```csharp
// old
buffer.SetData(context.Context, data);
buffer.GetData(context.Context, destination);
texture.SetData(context.Context, pixels);
texture.CopyTo(context.Context, destinationTexture);
float[] values = output.GetData(context.Context);

// new
buffer.SetData(data);
buffer.GetData(destination);
texture.SetData(pixels);
texture.CopyTo(destinationTexture);
float[] values = output.GetData();

// the queue is optional on every transfer
buffer.SetData(data, context.CopyQueue);
texture.CopyTo(destinationTexture, context.ComputeQueue);
```

`GetData()`/`GetData(span)` and the array-returning overloads block until the resource's producer queue has finished. `SetData` submits an upload copy to the chosen queue (default `DirectQueue`) and returns; the copy is ordered before later work on that queue, and before another queue's work when `AutoSynchronizeQueues` is on.

### Typed and partial updates

`Buffer<T>` now supports uploads, which is what replaces the raw `UpdateSubresource` calls:

```csharp
// old: full typed buffer, no box
context.UpdateSubresource(TerrainSystem.AllTerrainChunkInfo, chunkInfoBuffer.Resource, 0, 0, 0, null);

// new
chunkInfoBuffer.SetData(TerrainSystem.AllTerrainChunkInfo);

// old: partial float4 range with a Box (byteOffset = offset * 16, byteCount = count * 16)
context.UpdateSubresource(
    new ReadOnlySpan<float4>(TerrainSystem.AllTerrainData, offset, count),
    heightBuffer.Resource, 0, 0, 0, box);

// new: elementOffset is in elements, not bytes
heightBuffer.SetData(offset, new ReadOnlySpan<float4>(TerrainSystem.AllTerrainData, offset, count));
```

- `SetData(ReadOnlySpan<T>)` updates leading elements (or the whole buffer when lengths match).
- `SetData(int elementOffset, ReadOnlySpan<T>)` updates a range starting at an element offset. Out-of-range offsets and oversized spans throw before any GPU work.
- `GetData(span)` copies into an existing span/array without allocating a new array.
- `StructuredBuffer<T>`, `RWStructuredBuffer<T>`, `Buffer<T>`, and `RWBuffer<T>` all support the same full and partial upload overloads.
- To update a **readback/upload heap** resource by raw D3D12 calls, use `.Resource` (now `ID3D12Resource`). If you bypass the wrappers, you own resource-state management for that resource; wrappers cache state and will not know about raw barriers.
- The D3D11 view properties (`.Srv`, `.Uav`, and view-holder fields) are gone. Binding is always through the shader's typed `Set*` methods; descriptors are written per dispatch, so stale bindings cannot leak between shaders.

## Shader compiler, flags, models, and cache

The compiler object API is mostly unchanged:

```csharp
DivisionShaderCompiler compiler = context.Compiler;       // new: context-aware constructor exists
HLSLTranslationResult translation = compiler.TranslateShader(typeof(MyShader));
HLSLCompilationResult result = DivisionShaderCompiler.CompileHLSL(
    translation, flags, DivisionShaderModel.Model6_5);
```

- `ShaderFlags` is the same flag set (`None`, `Debug`, `SkipOptimization`, `OptimizationLevel1/2/3`, `WarningsAreErrors`, `IEEEStrict`) but lives in the `DivisionEngine` namespace.
- Mapping to DXC: default optimization for `None`, `-Od` for `SkipOptimization`, `-O1/-O2/-O3` for the optimization levels, `-Zi` for `Debug`, `-WX` for `WarningsAreErrors`, and `-Gis` for `IEEEStrict`. Compute profiles are `cs_6_0`–`cs_6_9`; work graphs compile as `lib_6_8`.
- `DivisionShaderModel` covers `Model6_0` through `Model6_9`. It is selected per context (`DivisionComputeContextOptions.ShaderModel`, default `Model6_0`) or per compile through the `CompileHLSL` overload.
- `DivisionShaderCompiler` has an additional constructor taking a `DivisionComputeContext`, used by batch `CompileShaders` so the context's shader model applies.
- All kernels are compiled via DXC in parallel. Work graphs produce one library blob for all nodes; `KernelNames` lists the nodes and `KernelBytecodes` has one entry.
- `HLSLCompilationResult.IsWorkGraph` and `DivisionShaderDescriptor.IsWorkGraph` are new. Use `CompileWorkGraph`/`CreateWorkGraph` for graph libraries; `CompileShader`/`CreateShader` reject them with a clear error.
- Build-time generated descriptors must come from the new source generator in this package. Rebuild after upgrading; old generated modules are not compatible with the new descriptor constructor/layout.

### Cache

- Default location is still `%LOCALAPPDATA%\DivisionEngine\ShaderCache`, but files now end in `.dxil`.
- The key is the generated HLSL, entry point, profile, flags, DXC version, and a cache-schema version. The cache survives a package version bump as long as those inputs match, but not a DXC upgrade.
- `.dxbc` entries left by the D3D11 builds are never used. Delete the old files (or the whole directory) if you want to reclaim space or avoid confusion.
- `DivisionShaderCompiler.CacheDirectory`, `DIVISION_DISABLE_SHADER_CACHE=1`, and the engine CLI's `--cache-dir` still work. Rebuild any precompiled cache directory you ship with the new backend.

### HLSL source differences

- `Buffer<T>.Length` and `RWBuffer<T>.Length` now both translate to `GetDimensions` helpers. DXC rejects the direct `.Length` spelling that the old FXC path tolerated.
- The translator still forces `[loop]` on loops and emits explicit register slots for resources; these are intentional compile-time and binding-stability choices carried over from the FXC backend.
- DXC is stricter than FXC in places and produces its own warning set (for example, ambiguous shift-literal warnings). Compile warnings were not errors in the engine's default flags, but consumers using `ShaderFlags.WarningsAreErrors` should expect to fix any new warnings.

## Shader language and new features

Existing `[Shader]`, `[Kernel]`, `[ShaderResource]`, uniform, and resource field syntax is unchanged. The new features are additive at the shader-authoring level:

### Groupshared memory

```csharp
[Shader]
public struct BlockSumShader
{
    [ShaderResource] public RWStructuredBuffer<uint> output;
    [GroupShared(256)] public uint[] scratch;

    [Kernel(256, 1, 1)]
    public void Execute(uint3 id)
    {
        uint lane = id.x % 256u;
        scratch[lane] = lane + 1u;
        Barriers.GroupMemoryBarrierWithGroupSync();

        if (lane == 0u)
        {
            uint sum = 0u;
            for (uint i = 0u; i < 256u; i++)
                sum += scratch[i];
            output[id.x / 256u] = sum;
        }
    }
}
```

`[GroupShared(N)]` must be on an array field. Groupshared fields are excluded from uniform packing. Barriers are available through the `Barriers` class (group/device/all, with and without group synchronization).

### Wave, quad, and barrier intrinsics

`Wave` covers lane queries (`GetLaneIndex`, `GetLaneCount`, `IsFirstLane`), active operations (`ActiveSum`, `ActiveProduct`, `ActiveMin`, `ActiveMax`, `ActiveBitAnd/Or/Xor`, `ActiveCountBits`, `ActiveAllTrue`, `ActiveAnyTrue`, `ActiveBallot`), prefix operations (`PrefixSum`, `PrefixProduct`, `PrefixCountBits`), lane reads (`ReadLaneAt`, `ReadLaneFirst`), `Match`, and `MultiPrefixSum/Product/CountBits/BitAnd/BitOr/BitXor`. `Quad` covers `ReadLaneAt`, the cross-quad reads, `Any`, and `All`.

`Wave.Match` and the `Wave.MultiPrefix*` family require shader model 6.5. Set `DivisionComputeContextOptions.ShaderModel = DivisionShaderModel.Model6_5` (and check `context.Features.HighestShaderModel` and `SupportsWaveOps`). Everything else is available at the default shader model 6.0.

### Shader model selection

```csharp
using var context = new DivisionComputeContext(new DivisionComputeContextOptions
{
    ShaderModel = DivisionShaderModel.Model6_5,
});
```

With the default 6.0, `Wave.Match`, `Wave.MultiPrefix*`, and other 6.1+ features will fail at DXC time with a clear shader-model error. The translated HLSL does not depend on the shader-model selection; only the DXC profile does.

## Work graphs

Work graphs require **shader model 6.8 and Work Graphs Tier 1.0**. Check `context.Features.SupportsWorkGraphs` (which requires both) before creating a graph. DXC compiles the host's HLSL to `lib_6_8`, the runtime creates a D3D12 state object, and `DivisionWorkGraph` owns the state object and the backing memory for CPU input records.

### C# syntax

- Put `[WorkGraph]` on the struct (instead of `[Shader]`).
- Put `[Node]` on node methods. Attribute properties: `Launch` (`NodeLaunchType.Broadcasting`, `Coalescing`, or `Thread`), `IsProgramEntry`, `NodeId`, `ThreadsX/Y/Z`, `DispatchX/Y/Z`, and `MaxRecursionDepth`.
- Node parameters can be:
  - system values: `[SystemValue(NodeSystemValue.DispatchThreadID)]`, `GroupThreadID`, `GroupIndex`, `GroupID`;
  - node IO: `NodeOutput<T>`, `NodeOutputArray<T>`, `EmptyNodeOutput`, `EmptyNodeOutputArray`, `ThreadNodeOutputRecords<T>`, `GroupNodeOutputRecords<T>`, `DispatchNodeInputRecord<T>`, `RWDispatchNodeInputRecord<T>`, `ThreadNodeInputRecord<T>`, `RWThreadNodeInputRecord<T>`, `GroupNodeInputRecords<T>`, `RWGroupNodeInputRecords<T>`, `EmptyNodeInput`;
  - with `[MaxRecords(n)]`, optional `[NodeArraySize(n)]` for output arrays, and optional `[NodeId("name", index)]` on node methods for array elements.
- Record types are ordinary layout-compatible structs (`uint`, `float3`, nested structs, and the rest of the structured-buffer rules). `NodeOutput<T>.GetThreadNodeOutputRecords(num)` / `NodeOutputArray<T>[index]`, `records.Get()`, `records.OutputComplete()`, and input `Get()`/indexing/counting are exposed on the C# wrappers and translate directly to the HLSL node intrinsics.

A graph with multiple entrypoints gets every `[Node(IsProgramEntry = true)]` node as an entrypoint. `graph.EntrypointNames` lists them; `Dispatch()` requires exactly one entrypoint and throws otherwise. Dispatch by name with `Dispatch("Root", queue?)`.

### Dispatching CPU input records

```csharp
using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(InputGraph));
graph.SetRWStructuredBuffer("output", output);

// Graph node parameter: DispatchNodeInputRecord<Payload> input
graph.Dispatch<Payload>("Root", [new Payload { value = 7u }]);
```

Record span length, record size, and the node's expected input record type are validated at dispatch. Calling a node that expects an input record without records throws; unknown entrypoint names throw `ArgumentException`.

### Supported and verified slice

Verified by the repository test suite (on hardware and WARP where the device reports support):

- broadcasting → thread handoff, coalescing launch with `GroupNodeInputRecords<T>`, thread nodes;
- CPU input records (`DispatchNodeInputRecord<T>`) and empty-input roots;
- uniforms and `StructuredBuffer`/`RWStructuredBuffer` resources in nodes;
- multiple entrypoints, entrypoint lookup by name, compute-queue dispatch;
- node output arrays (`NodeOutputArray<T>`, `[NodeArraySize]`, `[NodeId]` array elements).

Exposed by the translator/API but not yet covered by the test suite: read-write input records, group output records, `EmptyNodeOutput`/`EmptyNodeOutputArray`/`EmptyNodeInput`, recursion depth, and multi-node CPU input dispatch. Treat those as preview surfaces until you add tests for your use.

### Not supported yet

- GPU-side input records (`NodeGPUInput`/multi-node GPU input) and GPU-recorded graphs.
- Node local root arguments and node-local root signatures (`NodeLocalRootArgumentsTable` is left empty).
- Mesh/draw nodes; only broadcasting, coalescing, and thread nodes.
- Recording a work-graph dispatch into a `DivisionCommandList`. `DivisionWorkGraph.Dispatch` takes an optional `DivisionCommandQueue` and submits immediately.
- Dynamic/recursive graph shapes beyond what the HLSL attributes allow; `MaxRecursionDepth` is emitted but recursion is not part of the verified test slice.

### State object notes

- The runtime queries the device for work-graph properties, resolves node entrypoints and record sizes, and creates the state object and backing memory. You do not hand-write D3D12 subobjects.
- This repository targets Vortice.Direct3D12 3.8.3. That version does not marshal work-graph state-object subobjects and has an empty native marshal for `DispatchGraphDescription`; the library contains internal native interop for those two calls. If you upgrade Vortice later, re-run the work-graph tests before shipping.

## Async compute

The default queue is `DirectQueue`; `ComputeQueue` runs the same compute command lists asynchronously; `CopyQueue` is for transfers. All queues are real D3D12 queues owned by the context.

```csharp
using var context = new DivisionComputeContext();

// Auto-sync is on by default.
shader.Dispatch(context.ComputeQueue, kernel, groupsX, 1, 1);
float[] values = output.GetData();          // waits for the producer queue

// Batched recording.
using DivisionCommandList list = context.ComputeQueue.CreateCommandList();
shaderA.Dispatch(list, kernelA, groupsX, 1, 1);
shaderB.Dispatch(list, kernelB, groupsX, 1, 1);
list.Submit();

// Manual ordering.
using DivisionFence fence = context.CreateFence();
context.ComputeQueue.Signal(fence, 1);
context.DirectQueue.Wait(fence, 1);
fence.Wait(1);                               // CPU wait, optional
```

Key rules:

- `AutoSynchronizeQueues` defaults to `true`: when a resource used by this command list was last produced by another queue, the runtime adds a GPU wait. Independent resources are not forced through a shared fence.
- With `AutoSynchronizeQueues = false`, you own every cross-queue dependency, including uploads and readbacks. `GetData`/`SetData` still wait for the resource's own producer queue before submitting their transfer.
- A resource can be reserved by one open command list at a time. Submit or dispose the list before using that resource in another open list. Disposing an unsubmitted list abandons its recorded work, rolls tracked resource states back, and returns the list to the pool.
- Each recorded list has a descriptor budget (`DescriptorsPerCommandList`) and each queue has a command-list pool size (`CommandListPoolSize`); exhausting either produces a clear exception instead of corrupting descriptors.
- When a default-heap resource crosses command-list types, the runtime submits the required COMMON-state transition on the previous queue and makes the new list's queue wait for it, even when auto-sync is disabled. Copy queues require COMMON state and the library handles that internally.
- Hardware overlap of independent queues is workload- and driver-dependent; the tests verify ordering/correctness, not a guaranteed timing overlap.

## Debugging and validation

```csharp
using var context = new DivisionComputeContext(new DivisionComputeContextOptions
{
    EnableDebugLayer = true,
    EnableGpuBasedValidation = false, // only when hunting sync bugs; very slow
});
```

- The D3D12 debug layer requires the Graphics Tools optional feature/Developer Mode to be installed. The test runner probes for it, enables validation per test context, and treats Information Queue errors as failures. `--no-debug-layer` runs without it.
- Old D3D11-specific debugging tools and assumptions do not carry over. PIX/RenderDoc may not support compute-only workloads on every setup; the D3D12 debug layer is the baseline.
- For raw interop through `.Resource`, you are responsible for state transitions. Wrappers will not see barriers you record directly; avoid mixing raw D3D12 commands and wrapper-managed uses of the same resource unless you re-establish the state you expect.

## DivisionEngine migration checklist

DivisionEngine was not modified as part of the DivisionCompute migration; this is the follow-up plan. The current engine sources use only a small set of APIs that changed. The exact list is expected to drift, so start with a search, then work through the cases below.

### 1. Project and using directives

- Build against this checkout with the existing project reference:

  ```powershell
  dotnet build DivisionEngine.sln -c Release -p:DivisionComputeProject=..\DivisionTranslate\DivisionCompute\DivisionCompute.csproj
  ```

- The engine's package fallback is still `NorthRoc.DivisionCompute` 0.5.1. Use the local project while migrating; bump the package reference only after this backend is published. Do not bump the package version in this repository as part of the engine port.
- Remove `using Vortice.D3DCompiler;` from `DivisionEngine.Core\Rendering\RenderPipeline.cs` and `DivisionEngine\CLI\DivisionComputeCLI.cs`. `ShaderFlags` now resolves from the `DivisionEngine` namespace, which these files already import.
- Remove `using Vortice.Direct3D11;` from `RenderPipeline.cs` (and any other file) once `ID3D11DeviceContext` uses are gone. There should be no D3D11 types left in engine code after this migration.
- The source generator path already flows through the engine's `DivisionShaderGeneratorProject`; a rebuild regenerates descriptors with the new D3D12-compatible generator.

Search for the remaining call sites (case-sensitive):

```powershell
Select-String -Path (Get-ChildItem -Recurse -Filter *.cs).FullName `
  -Pattern 'ID3D11|Vortice\.Direct3D11|Vortice\.D3DCompiler|UpdateSubresource|Context\.Context'
```

Do **not** blanket-replace every `.Context` token: several engine files have unrelated Avalonia/Skia-like drawing contexts (`context.Context.DrawRectangle`, `DrawImage`, and so on). Match only `DivisionComputeContext.Context` and the local variables that hold it.

### 2. `RenderPipeline` terrain upload block

`DivisionEngine.Core\Rendering\RenderPipeline.cs` currently contains a terrain refresh block that does approximately:

```csharp
ID3D11DeviceContext context = Context.Context;

if (TerrainSystem.AllTerrainMetadata.Length > 0)
    terrainMetadataBuffer.SetData(context, TerrainSystem.AllTerrainMetadata);
if (TerrainSystem.AllTerrainChunkInfo.Length > 0)
    context.UpdateSubresource(TerrainSystem.AllTerrainChunkInfo, terrainChunkInfoBuffer.Resource, 0, 0, 0, null);

terrainUploadScratch.Clear();
TerrainSystem.ConsumeTerrainUploads(terrainUploadScratch);

foreach ((int offset, int count) in terrainUploadScratch)
{
    if (offset < 0 || count <= 0 || offset + count > TerrainSystem.AllTerrainData.Length)
        continue;

    int byteOffset = offset * 16;
    int byteCount = count * 16;
    Box box = new Box(byteOffset, 0, 0, byteOffset + byteCount, 1, 1);
    context.UpdateSubresource(
        new ReadOnlySpan<float4>(TerrainSystem.AllTerrainData, offset, count),
        terrainHeightBuffer.Resource, 0, 0, 0, box);
}
```

Replace it with:

```csharp
if (TerrainSystem.AllTerrainMetadata.Length > 0)
    terrainMetadataBuffer.SetData(TerrainSystem.AllTerrainMetadata);
if (TerrainSystem.AllTerrainChunkInfo.Length > 0)
    terrainChunkInfoBuffer.SetData(TerrainSystem.AllTerrainChunkInfo);

terrainUploadScratch.Clear();
TerrainSystem.ConsumeTerrainUploads(terrainUploadScratch);

foreach ((int offset, int count) in terrainUploadScratch)
{
    if (offset < 0 || count <= 0 || offset + count > TerrainSystem.AllTerrainData.Length)
        continue;

    terrainHeightBuffer.SetData(
        offset,
        new ReadOnlySpan<float4>(TerrainSystem.AllTerrainData, offset, count));
}
```

The `ID3D11DeviceContext` local and the `Box` are no longer needed. The typed buffers (`Buffer<T>`, `StructuredBuffer<T>`) gain `SetData` overloads for exactly this pattern: full/leading uploads and element-offset updates. The compiler's type checks and range checks replace the old raw `UpdateSubresource` arguments.

### 3. Other resource call sites

Remove the first `context.Context` argument from resource transfers and give resources a queue only where you want a non-default one:

| File (at time of writing) | Pattern |
| --- | --- |
| `DivisionEngine.Core\Rendering\RenderPipeline.cs` | `sdfObjBuffer.SetData(Context!.Context, ...)`, `lightsBuffer.SetData(Context!.Context, ...)`, `customShapeBuffer.SetData(Context!.Context, ...)`, `ctssEdgeTex!.CopyTo(Context!.Context, ...)`, `depthNormalsTex.CopyTo(Context!.Context, ...)`, `GetData(Context!.Context, ...)` |
| `DivisionEngine.Core\Rendering\DivisionPostProcess.cs` | `depthNormals.CopyTo(context.Context, ...)`, `SetData(context.Context, ...)` |
| `DivisionEngine.Core\Systems\TerrainSystem.cs` | `output.GetData(context.Context)` |
| `DivisionEngine\CLI\DivisionComputeCLI.cs` | `GetData(context.Context)`, `SetData(context.Context, ...)`, `CopyTo(context.Context, ...)` |
| `DivisionEngine\CLI\PostProcessTest.cs` | `SetData(context.Context, ...)`, `GetData(context.Context)` |
| `DivisionEngine\CLI\TerrainTest.cs` | `GetData(context.Context)` |
| `DivisionEngine\NodeEditor\DsdfComputePreview.cs` | `GetData(context.Context)` |

The new calls are simply `resource.GetData()`, `resource.SetData(data)`, `resource.CopyTo(destination)`. Keep `using var`/disposal timings unchanged; `GetData` and `SetData` still block or submit on the same semantics as before, just without the immediate-context parameter.

### 4. Engine CLI info

`DivisionEngine\CLI\DivisionComputeCLI.cs` currently obtains an `IDXGIDevice` and reads `context.Device.FeatureLevel`. `ID3D12Device` has no `FeatureLevel` property and is not an `IDXGIDevice`. Use `context.Features`:

```csharp
using DivisionComputeContext context = new();

Console.WriteLine($"Adapter        : {context.Features.AdapterName}");
Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
    "Dedicated VRAM : {0:N0} MB", context.Features.DedicatedVideoMemory / (1024 * 1024)));
Console.WriteLine($"Feature level  : {context.Features.FeatureLevel}");
Console.WriteLine($"Highest shader : {context.Features.HighestShaderModel}");
Console.WriteLine($"Wave ops       : {context.Features.SupportsWaveOps} (lanes {context.Features.WaveLaneCountMin}..{context.Features.WaveLaneCountMax})");
Console.WriteLine($"Work graphs    : {context.Features.SupportsWorkGraphs} ({context.Features.WorkGraphsTier})");
Console.WriteLine($"Device removed : {context.Device.DeviceRemovedReason}");
```

Delete the `IDXGIDevice dxgiDevice = context.Device.QueryInterface<IDXGIDevice>()` block. If the CLI should keep printing adapter vendor/device IDs, enumerate DXGI adapters separately and match on adapter name; `DivisionDeviceFeatures` exposes the adapter name and dedicated VRAM, not vendor/device IDs.

### 5. Shader flags and background compilation

- The CLI's `--skip-opt`, `--opt1`, `--opt2`, and `--opt3` flags keep working; they now select DXC flags.
- Update help text and comments that say `D3DCompile` or imply FXC; the cache files are `.dxil`.
- `RenderPipeline.CompileShaderWithFlags` already uses the helper pattern (`TranslateShader` → `CompileHLSL` → `CreateShader`). When passing a shader model, extend its `CompileHLSL` call with `Context.Options.ShaderModel` — the optional parameter defaults to 6.0.
- Background shader compilation on worker threads is still valid: DXC compilation and D3D12 PSO creation are thread-safe. Reproduce the editor's background SDF compile and background optimized variant as part of the engine verification.
- `ShaderFlags.Debug` now emits `-Zi`; debug info is not embedded in the D3D12 PSO automatically. If the engine relies on shader debugging, wire PIX/debug information explicitly or keep debug builds unoptimized as needed.

### 6. Cache, shaders, and messages

- Delete `%LOCALAPPDATA%\DivisionEngine\ShaderCache` (or at least its `.dxbc` files) before the first D3D12 run. The cache will repopulate with `.dxil` files.
- No engine shader syntax changes are required. The translator handles the D3D12-specific HLSL fixes, including `Buffer<T>.Length`/`RWBuffer<T>.Length`. Shaders containing `using Vortice.D3DCompiler;` need that using removed.
- The `[Shader]`-generated descriptors will be regenerated after a clean build. If the engine ships any precompiled descriptor artifacts, rebuild those through the normal build.
- Update user-facing log/help text that says "D3D11", "FXC", or "D3DCompile" to reflect D3D12/DXC. This is cosmetic but avoids misleading diagnostics while comparing migration timings.
- DXC may produce a different instruction sequence and numerically equivalent but not bit-identical results for floating-point shaders. Run the engine's golden-image gates and inspect differences instead of rebaselining immediately. D3D12 debug-layer validation is stricter than D3D11's; if the engine's own probe shaders trigger validation errors, fix them before considering the port complete.

### 7. Device loss and queues

- `DivisionComputeContext.IsDeviceLost`, `CheckDeviceLost()`, and the `DeviceLost` event are retained. The event is raised the first time `CheckDeviceLost` observes a removed device, exactly as before; the engine's `DeviceLost += Device_DeviceLost` subscriptions compile and should keep working.
- Engine resources and shaders are recreated after device loss by the existing recovery path; verify it with a forced device-removal test. D3D12 resource creation failures after removal should be treated the same way.
- The engine currently uses only the default queue. That remains valid: the default `DirectQueue` has the same role as the old immediate context for ordering. Async compute can be adopted incrementally by passing `ComputeQueue` to `Dispatch`; `AutoSynchronizeQueues` is on by default.
- Frame uploads made through `SetData` are asynchronous submissions now. The terrain refresh loop performs one upload per dirty range; profile it. If it becomes a hotspot, reduce the number of dirty ranges or batch larger ranges; a batched upload command-list API is a possible follow-up, not part of this migration.

### 8. Engine verification gates

After the changes above compile:

```powershell
# From the DivisionEngine repository root, using this DivisionCompute checkout.
dotnet build DivisionEngine.sln -c Release -p:DivisionComputeProject=..\DivisionTranslate\DivisionCompute\DivisionCompute.csproj

# Run DivisionCompute's own suite first (or the project reference build won't mean much).
dotnet run --project ..\DivisionTranslate\DivisionCompute.Tests -c Release

# Device and feature info, then a full shader compile and the GPU/CPU probe selftest.
<engine-output>\DivisionEngine.Editor.exe --cli compute info
<engine-output>\DivisionEngine.Editor.exe --cli compute compile --verbose
<engine-output>\DivisionEngine.Editor.exe --cli compute selftest
```

For a cold compile timing, point `--cache-dir` at an empty directory (or delete the new `.dxil` entries) and measure the `compile --verbose` sweep. Then run the engine's normal test suite, golden-image gates, and editor launch smoke test. The `--cli compute selftest` probe shaders remain the fastest way to compare GPU output and the CPU reference after the backend switch.

## Known limitations and follow-ups

- `DivisionComputeContext` owns its D3D12 device, descriptor heap, and queues. There is no API yet to adopt an existing `ID3D12Device` or external queues. Engine and other hosts must use the context's objects.
- Work graphs are limited to the slice listed above (CPU input records, broadcasting/coalescing/thread nodes, node arrays). GPU-side input records, local root arguments, mesh/draw nodes, and command-list graph recording are follow-ups.
- `CompileShader(Type)` does not take a flags or shader-model argument; use `TranslateShader` + `CompileHLSL` + `CreateShader` when you need either. The context default is `Model6_0`.
- The D3D12 backend does not implement enhanced barriers; it uses legacy resource barriers internally. `Features.SupportsEnhancedBarriers` is reported for information only.
- Async overlap depends on the GPU and driver. Synchronization correctness is tested; a performance assertion for overlap is not.
- The backend is Direct3D 12 on Windows only; Vulkan remains planned, not started.
- The package is still pre-1.0. This backend intentionally breaks Direct3D 11 consumers; no D3D11 shim will be maintained.

## Version note

The package version in this repository is `0.9.0`. The Direct3D 11 line was the 0.1–0.5.x series; the Direct3D 12/DXC backend in this repository is the migration target. The test runner in `DivisionCompute.Tests` is the canonical verification command for this backend:

```powershell
dotnet run --project DivisionCompute.Tests -c Release
```
