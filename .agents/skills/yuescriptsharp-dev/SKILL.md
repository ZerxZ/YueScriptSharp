---
name: yuescriptsharp-dev
description: >-
  End-to-end development, build, testing, and extension workflow for the YueScriptSharp
  multi-project solution. Use this skill when modifying the native C ABI (xmake),
  updating the Roslyn incremental source generator or LuaLS emitter, adding diagnostics,
  or implementing/extending Lua runtime backends in YueScriptSharp.
---

# YueScriptSharp Development Workflow

Follow this runbook when making changes across any layer of `YueScriptSharp`.

## 1. Layer Ownership Map

- **Native C ABI**: `native/yuescript_capi/yue_capi.h`, `yue_capi.cpp`, `xmake.lua`
- **P/Invoke & Loader**: `src/YueScriptSharp.Native/`
- **Core Abstractions & Runtime**: `src/YueScriptSharp/`
- **Roslyn Incremental Generator**: `src/YueScriptSharp.Generators/`
- **Lua Runtime Adapter(s)**: `src/YueScriptSharp.NLua/` (and future `src/YueScriptSharp.Backend.*`)
- **Packaging & IDE Config**: `build/YueScriptSharp.props`, `.luarc.json.example`
- **Tests**: `tests/YueScriptSharp.Tests/`

## 2. Native C ABI Changes (`native/yuescript_capi/`)

1. Keep `yue_capi.h` strictly pure C ABI (`extern "C"`, fixed-width `int32_t`, no C++ types in exported signatures).
2. Never link a Lua VM into `yuescript_capi`; compile only `IppClub/YueScript` compiler core sources when `native/third_party/YueScript` is present.
3. Ensure every heap-allocated UTF-8 output buffer (`lua_code`, `error_msg`) is freed by `yue_free_result` using the same CRT allocator.
4. Build and stage into `runtimes/<rid>/native/`:
   ```powershell
   xmake f -m release -y; if ($LASTEXITCODE -eq 0) { xmake }
   ```
5. Verify the corresponding `[LibraryImport]` signatures in `src/YueScriptSharp.Native/YueNativeMethods.cs` and run `NativePInvoke_LoadsStagedLibraryAndRoundTripsUtf8MemorySafely`.

## 3. Roslyn Source Generator & Diagnostic Changes (`YueScriptSharp.Generators`)

1. Preserve `netstandard2.0` target and incremental value equality:
   - Never store `ISymbol`, `SyntaxNode`, or `Compilation` in pipeline models (`Models/GeneratorModels.cs`).
   - Wrap collections in `EquatableArray<T>`.
2. When adding a new diagnostic (`YUE00X`):
   - Declare its `DiagnosticDescriptor` in `DiagnosticDescriptors.cs`.
   - Register the rule in `src/YueScriptSharp.Generators/AnalyzerReleases.Unshipped.md` (required by `EnforceExtendedAnalyzerRules`).
   - Add a `CSharpGeneratorDriver` unit test in `tests/YueScriptSharp.Tests/SourceGeneratorTests.cs` asserting diagnostic ID, severity, and message.
3. When modifying generated binding code:
   - Prefix all emitted type names with `global::`.
   - Test both nullable value types (`int?`) and nullable reference types (`string?`) so `typeof(...)` and pattern matching compile without CS8639/CS8665.
   - Verify `outputCompilation.GetDiagnostics()` has zero errors in `SourceGeneratorTests.cs`.
4. When modifying `LuaLsAnnotationEmitter.cs`:
   - Verify `---@meta`, `---@class`, `---@field`, `---@param`, `---@return`, `---@overload`, Lua keyword escaping (`p_end`, `p_local`), and default value comments.

## 4. Runtime Backend & Sandbox Changes

1. Keep `YueCompiler` decoupled from the Lua runtime; inject `IYueCompilerBackend` in unit tests so tests remain deterministic with or without upstream YueScript sources.
2. Preserve `.yue` line-number mapping via `YueSourceMapper.WrapException` on all script execution paths.
3. Ensure sandboxed engines deny `os`, `io`, `debug`, `dofile`, `loadfile`, `package.loadlib`, and C searchers while preserving `math`, `string`, `table`.

## 5. Verification Checklist

Run full validation before finishing any change:

```powershell
dotnet test YueScriptSharp.sln --verbosity normal
```

Confirm:
- All target frameworks (`net8.0`, `net9.0`, `netstandard2.0`, and `net10.0` if enabled) compile with **0 errors and 0 warnings**.
- All xUnit tests pass, including live source generation (`SampleHero`) and staged native DLL P/Invoke tests.
- Documentation and `docs/DOCS_PLAN.md` stay synchronized with public API changes.
