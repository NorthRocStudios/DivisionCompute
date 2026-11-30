# TranslatorConsole

The end-to-end verification harness and benchmark for DivisionCompute.

This is not the "getting started" sample. It is the project the main README tells you to
run when you want to check that a build of the compiler and the D3D11 runtime actually
works on your machine. It exercises the whole pipeline and prints a PASS/FAIL line for
every assertion.

## Requirements

- Windows 10 or 11
- .NET 10 SDK
- A Direct3D 11-capable GPU (the harness creates a hardware device; it does not fall back
  to WARP)

## Run the verification suite

From the repository root:

```powershell
dotnet run --project TranslatorConsole
```

The app prints the seven-stage pipeline (translate, compile, create shader, allocate,
dispatch, read back, write an image), then runs the feature and compiler-invariant checks:

- texture, structured-buffer, multi-kernel, and stale-binding round trips;
- generated descriptor layouts match reflection-built layouts;
- generated HLSL is byte-identical to runtime-translated HLSL;
- translation and `D3DCompile` are deterministic, and the batch APIs agree with the
  single-shader APIs;
- constant-buffer packing follows the D3D rules and survives GPU readback;
- shaders without a generated descriptor still translate and dispatch.

The process exits with code `0` when every check passes and `1` when any check fails, so
it can gate a release from a script. The final line reports the number of checks.

## Output

The demo shader renders a 1024×1024 image. It is written next to the built executable:

```text
TranslatorConsole/bin/<Configuration>/net10.0/output.ppm
```

`output.ppm` is a binary PPM; open it in an image viewer that supports PPM, or convert it
with most image tools.

## Benchmark

```powershell
dotnet run --project TranslatorConsole -- --bench
```

The benchmark measures the stages separately: cold Roslyn translation, steady-state
translation (sequential and shared-compilation/parallel), generated-descriptor
translation, `D3DCompile` in sequence and in parallel, and end-to-end compilation. It
does not create a D3D11 device, so it can run on a machine without a suitable GPU. The
numbers are machine-specific; the ratios between stages are the point.

## Runtime-only fallback

The source generator is optional. Rebuild without it and run the same checks to exercise
the runtime Roslyn path:

```powershell
dotnet build TranslatorConsole -c Debug -t:Rebuild -p:EnableDivisionShaderGenerator=false
dotnet run --project TranslatorConsole -c Debug --no-build
```

Descriptor-specific assertions are skipped in that build, and every shader is translated
at runtime.

## Shader cache

Successful `D3DCompile` results are cached under
`%LOCALAPPDATA%\DivisionEngine\ShaderCache`. The cache is keyed by the generated HLSL,
entry point, profile, and flags. Set `DIVISION_DISABLE_SHADER_CACHE=1` to bypass it, or
change `DivisionShaderCompiler.CacheDirectory` in code.

See the [main README](../README.md) for the library itself.
