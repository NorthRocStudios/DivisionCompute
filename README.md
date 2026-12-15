# DivisionCompute

[![NuGet](https://img.shields.io/nuget/v/NorthRoc.DivisionCompute?label=NuGet&logo=nuget)](https://www.nuget.org/packages/NorthRoc.DivisionCompute/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/NorthRoc.DivisionCompute?label=Downloads&logo=nuget)](https://www.nuget.org/packages/NorthRoc.DivisionCompute/)
[![.NET](https://img.shields.io/badge/.NET-10.0-purple)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows-blue)](https://github.com/NorthRocStudios/DivisionCompute)
[![GPU](https://img.shields.io/badge/GPU-Direct3D%2012-green)](https://learn.microsoft.com/en-us/windows/win32/direct3d12/direct3d-12-graphics)
[![API](https://img.shields.io/badge/API-ComputeSharp--shaped-blue)](https://github.com/NorthRocStudios/DivisionCompute)
[![Build](https://img.shields.io/github/actions/workflow/status/NorthRocStudios/DivisionCompute/ci.yml?branch=master&label=build)](https://github.com/NorthRocStudios/DivisionCompute/actions/workflows/ci.yml)

**Your compute shaders are C#. DivisionCompute translates them to HLSL and compiles them to DXIL with DXC — at build time and at runtime when you edit them.**

DivisionCompute is a source-to-source compiler and runtime that lets you write compute shaders directly in C#. A Roslyn source generator translates `[Shader]` and `[WorkGraph]` structs to HLSL during `dotnet build` and bakes the HLSL, kernel/node names, resource layout, packed uniform layout, and source hash into the assembly. The runtime translator takes over when a shader's source changes, so hot reload still works.

The current backend is **Direct3D 12 on Windows** and compiles with **DXC** to **DXIL**, targeting shader model 6.0 and later. The API is ComputeSharp-shaped, not a drop-in replacement. The core translator is backend-agnostic, but a Vulkan backend is planned, not started. **No engine required.** The `DivisionEngine` namespace is shared with [Division Engine](https://github.com/NorthRocStudios/DivisionEngine) for convenience, but nothing in this package references the engine. [MIT](https://github.com/NorthRocStudios/DivisionCompute/blob/master/LICENSE.txt).

> **Upgrading from a Direct3D 11 / FXC build?** The Direct3D 11 backend has been removed in this release. See the **[migration guide](https://github.com/NorthRocStudios/DivisionCompute/blob/master/docs/MIGRATION.md)** for the API mapping, a DivisionEngine checklist, and the full list of breaking changes.

## ✨ Features

- **Write Shaders in C#**: Use familiar C# structs and methods to define GPU kernels.
- **Direct3D 12 + DXC**: DXIL bytecode for shader models 6.0–6.9. No FXC, no D3D11, no Windows SDK needed.
- **Build-Time or Runtime Compilation**: A source generator translates shaders during `dotnet build` and bakes the HLSL and layouts into the assembly. Shaders with no generated descriptor (or translated from changed source) go through the runtime translator.
- **Groupshared Memory**: Field arrays marked `[GroupShared(N)]` become `groupshared` declarations; use the `Barriers` class for group synchronization.
- **Wave and Quad Intrinsics**: `Wave`, `Quad`, and `Barriers` cover the SM 6.0 wave/quad surface plus `Wave.Match`, `Wave.MultiPrefix*`, and the quad operations. SM 6.5 ops are available by selecting shader model 6.5.
- **Work Graphs**: `[WorkGraph]` and `[Node]` methods compile to a DXC `lib_6_8` library and run through a D3D12 state object. Broadcasting, coalescing, and thread nodes, CPU input records, node arrays, multiple entrypoints, resources, and uniforms are supported.
- **Async Compute**: `DirectQueue`, `ComputeQueue`, and `CopyQueue`, explicit fences and waits, batched command lists, and automatic cross-queue hazard handling by default.
- **Unified Resource Types**: The same `StructuredBuffer<T>`, `RWStructuredBuffer<T>`, `Texture2D<T>`, `Texture3D<T>`, and typed buffer classes are used in shader code and on the CPU for allocation and readback.
- **Runtime-Friendly Resource Mode**: `GetData`, `SetData`, `CopyTo`, and partial-range writes work without a device context, with an optional queue parameter.
- **Unity-Style Parameters**: Plain fields on the shader struct become uniforms, set with `shader.SetFloat`, `SetVector`, `SetInt`, `SetBool`, or generic `Set<T>` — no parameter structs or manual packing.
- **Fast Iteration**: Build-time translation, parallel per-kernel DXC compilation, a generated-descriptor path, and a `.dxil` disk cache.
- **CPU/GPU Parity**: Paired with [DivisionMath](https://github.com/NorthRocStudios/DivisionMath), the same math types and rules run on CPU and GPU.
- **Verification Suite**: The repository includes an end-to-end test runner that exercises every feature on hardware and WARP with the Direct3D 12 debug layer.

## 🚀 Getting Started

### Prerequisites

- .NET 10.0 or later
- Windows 10 or 11 with Direct3D 12
- A Direct3D 12 device with compute support (feature level 11_0+) and shader model 6.0 or later
- Work graphs require shader model 6.8 and Work Graphs Tier 1.0 (the test runner skips those tests when the device does not report support)
- Wave `Match` and `MultiPrefix` require shader model 6.5

DXC is delivered as a NuGet dependency (`Vortice.Dxc.Native`); you do not need the Windows SDK or a separate DXC install.

### Installation

You can install DivisionCompute via NuGet:

```bash
dotnet add package NorthRoc.DivisionCompute
```

The package depends on `Vortice.Direct3D12` 3.8.3 and `Vortice.Dxc` 3.8.3. Referencing the package is enough to get the runtime, the source generator, and the DXC native binaries.

### First shader

```csharp
using DivisionEngine;
using DivisionEngine.Graphics;

public struct Item
{
    public uint value;
}

[Shader]
public struct DoubleShader
{
    [ShaderResource] public StructuredBuffer<Item> input;
    [ShaderResource] public RWStructuredBuffer<Item> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)input.Length)
            return;

        Item item = input[index];
        item.value *= 2u;
        output[index] = item;
    }
}
```

```csharp
using DivisionEngine;
using DivisionEngine.Graphics;

using var context = new DivisionComputeContext();
using var shader = context.CompileShader(typeof(DoubleShader));

Item[] items =
[
    new Item { value = 1u },
    new Item { value = 2u },
    new Item { value = 3u },
];

using var input = context.CreateStructuredBuffer(items);
using var output = context.CreateRWStructuredBuffer<Item>(items.Length);

shader.SetStructuredBuffer("input", input);
shader.SetRWStructuredBuffer("output", output);

int kernel = shader.FindKernel("Execute");
shader.Dispatch(kernel, (uint)((items.Length + 63) / 64), 1, 1);

Item[] result = output.GetData();
```

Create a debug-layer context when diagnosing:

```csharp
using var context = new DivisionComputeContext(new DivisionComputeContextOptions
{
    EnableDebugLayer = true,
});
```

### Async compute, in three lines

```csharp
shader.Dispatch(context.ComputeQueue, kernel, groupsX, 1, 1);
Item[] result = output.GetData(); // waits for the producer queue before reading back
```

`DirectQueue` is the default queue, `ComputeQueue` runs the same compute command lists asynchronously, and `CopyQueue` is available for uploads and readbacks. Cross-queue resource hazards are handled automatically by default; set `AutoSynchronizeQueues = false` to manage ordering yourself with `DivisionFence` and `DivisionCommandQueue.Signal/Wait`. See [Async compute](#-async-compute).

## 🧪 Verify Your Installation

The repository contains a console test runner that builds and runs every test on hardware and WARP by default:

```powershell
dotnet run --project DivisionCompute.Tests -c Release
```

The runner prints one `[PASS]`, `[FAIL]`, or `[SKIP]` line per test, a per-adapter summary, a final summary, and exits with code `1` if any test failed. It reports hardware and WARP runs, capability-gates tests that the device cannot run, and turns Direct3D 12 debug-layer errors into test failures when the debug layer is available.

Useful options:

```powershell
dotnet run --project DivisionCompute.Tests -c Release -- --hardware
dotnet run --project DivisionCompute.Tests -c Release -- --warp
dotnet run --project DivisionCompute.Tests -c Release -- --category WorkGraph
dotnet run --project DivisionCompute.Tests -c Release -- --filter Groupshared
dotnet run --project DivisionCompute.Tests -c Release -- --list
dotnet run --project DivisionCompute.Tests -c Release -- --no-debug-layer
dotnet run --project DivisionCompute.Tests -c Release -- --verbose --timeout 600
```

`--filter` is a substring match on the fully qualified test name; `--category` matches a category such as `Compiler`, `Device`, `Buffer`, `Texture`, `Uniform`, `Binding`, `Async`, `Groupshared`, `Wave`, `WorkGraph`, or `Stress`. Debug-layer-dependent tests are skipped when the debug layer is unavailable or `--no-debug-layer` is passed. Work-graph tests are skipped when the selected device does not report shader model 6.8 and Work Graphs Tier 1.0.

The suite covers: compiler translation/DXIL/cache determinism and generated-descriptor parity, device and option validation, structured/typed buffers and partial updates, 2D/3D textures and copy-queue transfers, uniform packing and enum uniforms, invalid-binding and stale-binding isolation, command-list pooling and descriptor budgets, async queues/fences and manual synchronization, groupshared reductions, the wave/quad/multi-prefix/match surface, and work graphs (broadcasting, coalescing, thread nodes, typed input records, uniforms, structured resources, multiple entrypoints, node arrays, and compute-queue dispatch).

The tests are repository-only; the NuGet package contains the library and source generator.

## 🧱 Groupshared Memory

Mark an array field on a shader with `[GroupShared(N)]`. The field is emitted as an HLSL `groupshared` declaration and is excluded from the uniform layout.

```csharp
using DivisionEngine;
using DivisionEngine.Graphics;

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

- The field must be an array; the attribute count is the HLSL array length.
- Element types follow the normal shader struct layout rules (vectors, scalars, compatible structs).
- Available barriers: `GroupMemoryBarrierWithGroupSync`, `DeviceMemoryBarrierWithGroupSync`, `AllMemoryBarrierWithGroupSync`, plus the non-sync `GroupMemoryBarrier`, `DeviceMemoryBarrier`, and `AllMemoryBarrier` variants.

## 🌊 Wave and Quad Intrinsics

`Wave` exposes the wave-intrinsic surface, `Quad` the quad operations, and `Barriers` the memory barriers:

```csharp
uint lane = Wave.GetLaneIndex();
uint waveSize = Wave.GetLaneCount();
uint sum = Wave.ActiveSum(value);
uint4 matches = Wave.Match(group);          // shader model 6.5
uint prefix = Wave.PrefixSum(value);
uint first = Wave.ReadLaneFirst(value);
```

- `Wave`: `GetLaneIndex`, `GetLaneCount`, `IsFirstLane`, `ActiveSum`, `ActiveProduct`, `ActiveMin`, `ActiveMax`, `ActiveBitAnd`, `ActiveBitOr`, `ActiveBitXor`, `ActiveCountBits`, `ActiveAllTrue`, `ActiveAnyTrue`, `ActiveBallot`, `PrefixSum`, `PrefixProduct`, `PrefixCountBits`, `ReadLaneAt`, `ReadLaneFirst`, `Match`, and the `MultiPrefix*` family.
- `Quad`: `ReadLaneAt`, `ReadAcrossX`, `ReadAcrossY`, `ReadAcrossDiagonal`, `Any`, `All`.
- `Wave.Match` and `Wave.MultiPrefix*` require shader model 6.5. Set it on the context:

```csharp
using var context = new DivisionComputeContext(new DivisionComputeContextOptions
{
    ShaderModel = DivisionShaderModel.Model6_5,
});
```

Check `context.Features.HighestShaderModel` and `context.Features.SupportsWaveOps` before relying on a higher shader model. The default shader model is 6.0, so existing shaders keep compiling at 6.0 unless you opt in.

## 🔗 Work Graphs

Work graphs use `[WorkGraph]` structs and `[Node]` methods. The source generator accepts them just like `[Shader]` structs; the runtime compiles the C# to HLSL and DXC to a `lib_6_8` library, creates a D3D12 state object, and dispatches CPU input records.

```csharp
using DivisionEngine;
using DivisionEngine.Graphics;

public struct Payload
{
    public uint value;
}

[WorkGraph]
public struct DoublingGraph
{
    [ShaderResource] public RWStructuredBuffer<uint> output;

    [Node(Launch = NodeLaunchType.Broadcasting, IsProgramEntry = true, ThreadsX = 64)]
    public void Root(
        [SystemValue(NodeSystemValue.DispatchThreadID)] uint3 id,
        [MaxRecords(64)] NodeOutput<Payload> Child)
    {
        ThreadNodeOutputRecords<Payload> record = Child.GetThreadNodeOutputRecords(1);
        record.Get().value = id.x + 1u;
        record.OutputComplete();
    }

    [Node(Launch = NodeLaunchType.Thread)]
    public void Child(ThreadNodeInputRecord<Payload> input)
    {
        uint index = input.Get().value - 1u;
        output[index] = input.Get().value;
    }
}
```

```csharp
using var context = new DivisionComputeContext();
using RWStructuredBuffer<uint> output = context.CreateRWStructuredBuffer<uint>(64);
using DivisionWorkGraph graph = context.CompileWorkGraph(typeof(DoublingGraph));

graph.SetRWStructuredBuffer("output", output);
graph.Dispatch(); // single entrypoint: Root

uint[] result = output.GetData();
```

Node methods can be launched as broadcasting, coalescing, or thread nodes. CPU input-record graphs use `DispatchNodeInputRecord<T>`/`RWDispatchNodeInputRecord<T>` and `graph.Dispatch<T>("Root", records)`. Multiple entrypoints are launched by name (`graph.Dispatch("Root")`); `graph.EntrypointNames` lists them. Node arrays use `NodeOutputArray<T>` with `[NodeArraySize(n)]` and `[NodeId("Name", index)]` on child nodes.

Requirements: the device must report shader model 6.8 and Work Graphs Tier 1.0 (`context.Features.SupportsWorkGraphs`). See [the migration guide](https://github.com/NorthRocStudios/DivisionCompute/blob/master/docs/MIGRATION.md#work-graphs) for the node IO types and supported/unsupported work-graph features.

## ⚡ Async Compute

```csharp
// Default: auto-synchronize resources that cross queues.
shader.Dispatch(context.ComputeQueue, kernel, groupsX, 1, 1);
float[] result = output.GetData();

// Explicit batching on one queue:
using (DivisionCommandList list = context.ComputeQueue.CreateCommandList())
{
    shaderA.Dispatch(list, kernelA, groupsX, 1, 1);
    shaderB.Dispatch(list, kernelB, groupsX, 1, 1);
    list.Submit();
}

// Explicit fences:
using DivisionFence fence = context.CreateFence();
context.ComputeQueue.Signal(fence, 1);
context.DirectQueue.Wait(fence, 1);

// Full manual control:
using var manual = new DivisionComputeContext(new DivisionComputeContextOptions
{
    AutoSynchronizeQueues = false,
});
```

- `shader.Dispatch(queue, ...)` / `shader.Dispatch(list, ...)` submit immediately or record into an open command list. `DivisionWorkGraph` dispatches to a queue (default `DirectQueue`); there is no work-graph command-list overload yet.
- With `AutoSynchronizeQueues = true` (the default) the runtime inserts GPU waits when a resource is used on a different queue than its producer. With it disabled, you are responsible for ordering.
- `GetData`/`SetData`/`CopyTo` wait for the resource's producer queue before submitting their own work. A `queue` parameter selects the queue that performs the transfer.
- A command list reserves each resource it uses. Submit or dispose the list before using that resource in another open list; disposing an unsubmitted list rolls resource states back and returns the list to the pool.
- Command-list pools and per-list descriptor budgets are configurable through `DivisionComputeContextOptions`.
- `CopyQueue` handles its COMMON-state requirements internally when resources cross command-list types.

`DivisionDirectQueue`, `ComputeQueue`, and `CopyQueue` are all real D3D12 queues; whether two independent submissions overlap on the GPU depends on the workload and driver.

## 🧠 Shader Compilation

The pipeline has two stages:

| Stage | Compiler | When | Cached by |
| --- | --- | --- | --- |
| C# → HLSL | Roslyn | build time (source generator) or runtime (hot reload) | the generated descriptor / shared compilation |
| HLSL → DXIL | DXC (1.9.2602.17) | runtime, first use | the `.dxil` disk cache |

- Compute profiles are `cs_6_0` through `cs_6_9`; work graphs compile as `lib_6_8`.
- `ShaderFlags` has `None`, `Debug`, `SkipOptimization`, `OptimizationLevel1/2/3`, `WarningsAreErrors`, and `IEEEStrict`.
- `DivisionShaderCompiler.CompileHLSL(translation, flags, shaderModel)` selects the profile per compilation; `DivisionComputeContextOptions.ShaderModel` sets the context default used by `CompileShader`.
- Translation runs from the generated descriptor by default. Hot reload, `PreferGeneratedDescriptors = false`, `DIVISION_FORCE_RUNTIME_TRANSLATION=1`, changed source files, or `[Shader(GenerateDescriptor = false)]` use the runtime Roslyn path.
- All kernels in a shader are compiled in parallel; work graphs compile as one library blob.

### Build-Time Shader Generation

Referencing `NorthRoc.DivisionCompute` also brings in a small Roslyn source generator (`analyzers/dotnet/cs/DivisionCompute.SourceGenerators.dll`). For every `[Shader]` and `[WorkGraph]` struct it runs the same translator the runtime uses during `dotnet build` and emits a module initializer that registers a descriptor:

- the generated **HLSL** (the same text the runtime translator produces),
- the **kernel or node names** in declaration order,
- the **resource layout** (`SRV`/`UAV` name → register slot),
- the **packed uniform layout** (name, HLSL type, byte size, byte offset, cbuffer size),
- the **source file path and a normalized SHA-256 of its text**.

At startup `TranslateShader` returns the baked HLSL and `CompileShader`/`CompileWorkGraph` apply the baked layouts, so a generated shader involves no Roslyn parsing, no semantic model, and no reflection over its fields. The generator is an optimization, never a requirement; runtime translation stays fully supported for hot reload:

| Situation | What happens |
| --- | --- |
| No descriptor for the type | Roslyn translation at runtime |
| **Source file changed since the build** | **Roslyn translation automatically** (descriptor is stale) |
| `DivisionShaderCompiler.PreferGeneratedDescriptors = false` | Roslyn translation for every shader |
| `DIVISION_FORCE_RUNTIME_TRANSLATION=1` | Same as above, without touching code |
| `DivisionShaderCompiler.DetectShaderSourceChanges = false` | Trust the descriptor even if the source changed |
| `[Shader(GenerateDescriptor = false)]` / `[WorkGraph(GenerateDescriptor = false)]` | Always translated at runtime |
| `DivisionShaderDescriptors.Unregister(type)` | Drops the baked descriptor at runtime |

The stale-source check is what makes hot reload work with build-time shaders: edit a shader's `.cs` file, ask the host to reload shaders, and `TranslateShader` notices the file no longer matches the hash recorded at build time, translates the edited source with Roslyn, and marks the result `UsedGeneratedDescriptor = false` so `CreateShader` builds the layouts from reflection. Restoring the file (or rebuilding) makes the descriptor authoritative again. The hash is computed over text with normalized line endings and no BOM, so a line-ending-only checkout does not count as an edit; a missing source file (a deployed build) always trusts the descriptor. Disable detection with `DIVISION_DISABLE_SOURCE_CHANGE_DETECTION=1`.

Shader errors become **build errors** instead of runtime exceptions: `DIVSGEN001` reports a shader the translator rejects (with the source location and the reason), and `DIVSGEN002` reports a shader or work graph with no entry points. Use `[Shader(GenerateDescriptor = false)]` or `[WorkGraph(GenerateDescriptor = false)]` for shaders that only exist to test failure paths.

> **Build host note:** the generator targets the same runtime as the library
> (`net10.0`) because it compiles the runtime translator from source. `dotnet
> build` runs the compiler on .NET 10, so it loads there. A host whose compiler
> runs on .NET Framework (Visual Studio's older compiler service) cannot load it
> and falls back to runtime translation - correct, just not accelerated.

### Batch Compilation

Translation and kernel compilation parallelize across shaders:

```csharp
IReadOnlyList<HLSLCompilationResult> results = compiler.CompileShaders(
[
    typeof(BlurShader),
    typeof(BlurShader2),
    typeof(SdfShader),
]);
```

`TranslateShaders` performs only the C# → HLSL half. Each shader in a batch shares one Roslyn compilation and one metadata reference set (`UseSharedCompilation`); kernel compilation then runs DXC in parallel. `compiler.CompileShaders` uses the context's shader model when the compiler came from `context.Compiler`; `DivisionShaderCompiler.CompileHLSL` static calls accept an explicit shader model.

### Shader Compilation Cache

A successful compilation is cached on disk:

- Location: `%LOCALAPPDATA%\DivisionEngine\ShaderCache`
- Files end in `.dxil`.
- Key: SHA-256 over the generated HLSL, entry point, DXC profile, compiler flags, Vortice.Dxc assembly version, and a cache-schema version, so editing a shader or changing the profile invalidates its entry automatically.
- Override the directory with `DivisionShaderCompiler.CacheDirectory`, or turn caching off entirely with `DIVISION_DISABLE_SHADER_CACHE=1`.
- Cache writes are best-effort: a missing or unwritable cache simply compiles.
- Work graphs compile to one `.dxil` library containing all nodes.

Old Direct3D 11 `.dxbc` cache files are never read by this backend; clear the cache directory when upgrading if you want to reclaim space.

## 📦 Structured Buffers

The resource types are both shader field types and CPU-side owners. `StructuredBuffer<T>` creates a default-heap buffer and an SRV; `RWStructuredBuffer<T>` adds a UAV.

```csharp
using DivisionEngine;
using DivisionEngine.Graphics;
using DivisionEngine.MathLib;

public struct SDFObject
{
    public float3 position;
    public float radius;
    public int materialId;
}

[Shader]
public struct SDFShader
{
    [ShaderResource] public StructuredBuffer<SDFObject> input;
    [ShaderResource] public RWStructuredBuffer<SDFObject> output;

    [Kernel(64, 1, 1)]
    public void Execute(uint3 id)
    {
        uint index = id.x;
        if (index >= (uint)input.Length)
            return;

        SDFObject item = input[index];
        item.radius *= 2.0f;
        output[index] = item;
    }
}
```

```csharp
using var context = new DivisionComputeContext();
using var shader = context.CompileShader(typeof(SDFShader));
using var input = context.CreateStructuredBuffer(objects);
using var output = context.CreateRWStructuredBuffer<SDFObject>(objects.Length);

shader.SetStructuredBuffer("input", input);
shader.SetRWStructuredBuffer("output", output);

shader.Dispatch(shader.FindKernel("Execute"), (uint)((objects.Length + 63) / 64), 1, 1);

SDFObject[] results = output.GetData();
```

### Reading and Writing

- `input.Length` and `input.Count` are real CPU properties on the buffer object. Inside HLSL they translate to a generated `GetDimensions` helper; HLSL structured buffers have no `Length` property.
- `GetData` copies through a readback buffer and waits for the resource's producer queue before returning; `SetData` uploads through the upload ring and submits on the chosen queue (default `DirectQueue`).
- Both `GetData` and `SetData` have overloads that take a `Span<T>`/`ReadOnlySpan<T>` and an optional `DivisionCommandQueue? queue`.
- `SetData(int elementOffset, ReadOnlySpan<T> data)` updates a sub-range of a buffer; leading-element updates are also supported with `SetData(ReadOnlySpan<T>)`.
- `RWStructuredBuffer<T>` can be bound to a `StructuredBuffer<T>` field with `SetStructuredBuffer` for a later read-only pass.
- `Buffer<T>.Length` and `RWBuffer<T>.Length` translate to `GetDimensions` as well.
- `Texture2D<T>`, `RWTexture2D<T>`, `Texture3D<T>`, and `RWTexture3D<T>` follow the same ownership pattern; `CopyTo` copies between same-dimension textures.
- `DivisionGpuResource.Resource` exposes the underlying `ID3D12Resource` for advanced interop. There are no `.Srv`/`.Uav` view properties; the runtime owns and writes descriptors per dispatch.

### Element Layout Rules

`T` must be an unmanaged, sequential struct whose C# layout matches its HLSL layout. Supported fields:

- `float`, `double`, `int`, `uint`
- DivisionMath vectors such as `float2`, `float3`, `float4`, `int2`, `uint4`
- enums backed by `int` or `uint`
- nested structs made from the same supported fields

Rejected with a diagnostic instead of being sent to the GPU with the wrong stride:

- `bool` and `char` (C# and HLSL use different sizes)
- matrices (layout rules need an explicit contract)
- arrays, strings, reference types, properties, and explicit/packed layouts

Element structs may be declared in another file or assembly. The translator resolves them from metadata, emits their HLSL declarations in dependency order, and the runtime validates the stride before allocating the buffer. Nested structs are supported and emitted before their parent.

## 🧱 Textures

```csharp
[Shader]
public struct TextureCopyShader
{
    [ShaderResource] public Texture3D<float4> input;
    [ShaderResource] public RWTexture3D<float4> output;

    [Kernel(4, 4, 4)]
    public void Execute(uint3 id)
    {
        uint3 coord = new uint3(id.x, id.y, id.z);
        output[coord] = input[coord];
    }
}
```

```csharp
using var input = context.CreateTexture3D<float4>(4, 4, 4);
using var output = context.CreateRWTexture3D<float4>(4, 4, 4);

input.SetData(inputData);

shader.SetTexture3D("input", input);
shader.SetRWTexture3D("output", output);
shader.Dispatch(shader.FindKernel("Execute"), 1, 1, 1);

float4[] result = output.GetData();
```

- `CreateTexture2D<T>(width, height)` and `CreateTexture3D<T>(width, height, depth)` infer the DXGI format from `T`. Explicit-format overloads exist for special cases; the format's element size must match `T`.
- `GetData` returns row-major data: `x + y * Width` for 2D and `x + y * Width + z * Width * Height` for 3D.
- `SetData` requires a complete image/volume.
- Texture indexers are shader-only; use `SetData` / `GetData` on the CPU.
- `GetData`, `SetData`, and `CopyTo` accept an optional queue, so transfers can be issued on `CopyQueue`.

## 🎛️ Shader Parameters

Plain fields on the shader struct are uniforms. Set them by name from C#; no parameter struct and no manual packing is needed.

```csharp
[Shader]
public struct BlurShader
{
    public float width;
    public float height;
    public float radius;
    public float3 tint;

    [ShaderResource] public RWTexture2D<float4> output;

    [Kernel(8, 8, 1)]
    public void Execute(uint3 id)
    {
        float sigma = radius * 0.5f;
        output[new int2((int)id.x, (int)id.y)] = new float4(tint, sigma);
    }
}
```

```csharp
using DivisionShader shader = context.CompileShader(typeof(BlurShader));

shader.SetFloat("width", 1280);
shader.SetFloat("height", 720);
shader.SetVector("tint", new float3(1f, 0.8f, 0.6f));
shader.SetFloat("radius", 6f);

shader.Dispatch2D(shader.FindKernel("Execute"), 1280, 720);

shader.SetFloat("radius", 12f);
shader.Dispatch2D(shader.FindKernel("Execute"), 1280, 720);
```

- `SetFloat`, `SetInt`, `SetUInt`, `SetBool`, `SetVector` (`float2/3/4`, `int2/3/4`, `uint2/3/4`), and generic `Set<T>` write into a CPU-side mirror of the parameter buffer. Only dirty uniforms are uploaded, once per dispatch.
- The translator emits a single `cbuffer DivisionParams : register(b0)` and keeps uniform fields as plain identifiers in shader code.
- Values are packed with Direct3D constant-buffer rules (16-byte registers, no member may straddle a register boundary) from the field types, so the C# struct needs **no manual padding**.
- Unknown names and type mismatches throw `ArgumentException` at the call site; `shader.UniformNames` lists what is settable, and `GetUniformData()` returns the packed bytes.
- Supported types: `float`, `int`, `uint`, `bool`, int/uint-backed enums, and DivisionMath float/int/uint vectors. Matrices, nested structs, arrays, and `double` are rejected with a diagnostic; put larger data in a structured buffer.
- Uniforms live in the root signature's root CBV, so they need no descriptor-table slot. Resources use explicit `t#`/`u#` slots and a root descriptor table.

## 🔄 Migrating from a Direct3D 11 Build

The Direct3D 11/FXC backend has been removed in this release. The source-language surface (`[Shader]`, `[Kernel]`, `[ShaderResource]`, resource classes, `Set*`, uniforms) is intentionally familiar, but the host API changed:

- `DivisionComputeContext.Device` is now an `ID3D12Device`; the old immediate `Context` property is gone. Use `DirectQueue`, `ComputeQueue`, and `CopyQueue`.
- `GetData`, `SetData`, and `CopyTo` no longer take a device context; pass an optional `DivisionCommandQueue` instead.
- `ShaderFlags` is now `DivisionEngine.ShaderFlags`; remove `Vortice.D3DCompiler` references.
- Compiled shaders are DXIL and cached as `.dxil`; `.dxbc` cache files are obsolete.
- `DivisionShaderCompiler.CompileHLSL` accepts a shader model; `DivisionShaderModel` covers 6.0–6.9.

The full before/after mapping, a DivisionEngine checklist, and the list of new shader features are in **[docs/MIGRATION.md](https://github.com/NorthRocStudios/DivisionCompute/blob/master/docs/MIGRATION.md)**.

## What this isn't

- **Not a graphics renderer.** DivisionCompute is compute-only: no graphics pipelines, render targets, swap chains, or presentation. DivisionEngine is the renderer; DivisionCompute is its compute backend.
- **Not cross-platform yet.** Direct3D 12 on Windows. The core translator is backend-agnostic and a Vulkan backend is planned, but no Vulkan code has been written yet. If you need Linux or macOS today, this is not for you.
- **Not a ComputeSharp drop-in.** The API is ComputeSharp-shaped, not compatible. `Device.For(...)` and `Allocate`/`Readback` do not map one-to-one.
- **Not D3D11-compatible.** The Direct3D 11/FXC backend and its shims are gone; there is no fallback path.
- **Not a work-graphs-everything implementation.** Supported: broadcasting, coalescing, and thread nodes; CPU input records; node output arrays; multiple entrypoints; resources and uniforms. Not yet exposed: GPU-side input records, node local root arguments, mesh/draw nodes, and explicit work-graph command-list recording.
- **Not device-injecting.** `DivisionComputeContext` creates and owns its D3D12 device and queues; there is no constructor that adopts a caller's existing `ID3D12Device`.
- **Not 1.0.** Expect changes between minor versions. This release is a deliberate breaking change for Direct3D 11 consumers; the shader-authoring syntax is the surface that is intended to stay stable.

## 💖 Support

If you want to support DivisionCompute and the rest of the Division Engine ecosystem, sponsor me on GitHub:

[![Sponsor](https://img.shields.io/badge/Sponsor-GitHub%20Sponsors-ea4aaa?style=flat&logo=githubsponsors&logoColor=white)](https://github.com/sponsors/Rex-J-W)
