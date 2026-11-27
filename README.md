<div align="center">

<p>
  <img src="docs/assets/yuescript.png" alt="YueScript" width="92" height="92" />
  &nbsp;&nbsp;&nbsp;
  <img src="docs/assets/dotnet.svg" alt=".NET" width="92" height="92" />
</p>

# YueScriptSharp

**Modern .NET bindings, zero-reflection Roslyn source generator, CLI/REPL, and LuaLS tooling for [YueScript](https://github.com/IppClub/YueScript).**

[![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%209.0%20%7C%2010.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![C# 14](https://img.shields.io/badge/C%23-14-239120?logo=csharp&logoColor=white)](https://learn.microsoft.com/dotnet/csharp/)
[![NativeAOT](https://img.shields.io/badge/NativeAOT-Compatible-0078D4)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![License](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**English** | [简体中文](README.zh-CN.md)

</div>

---

> [!WARNING]
> **Project Status / Disclaimer**: This project was generated with **Gemini** via **vibe coding** as an experimental / architectural exploration. There is **no plan for long-term maintenance**, and it is provided **for reference and learning purposes only**. Use in production at your own discretion.

**YueScriptSharp** brings [YueScript](https://yuescript.org) — a concise, expressive MoonScript-derived language that compiles to Lua — to modern **.NET (`net8.0` LTS / `net9.0` / `net10.0` LTS)**. It decouples the native C++20 YueScript compiler from pluggable Lua runtimes, eliminates runtime reflection via a Roslyn incremental source generator, and generates `---@meta` annotations for full `lua-language-server` (LuaLS) autocomplete.

It is designed for game scripting, moddable engines, embedded DSLs, server rules engines, and interactive tooling.

## Why YueScript on .NET?

YueScript keeps Lua's speed and portability while giving script authors classes, comprehensions, arrow functions, pipe operators, and clean indentation-based syntax:

```yue
-- Example: gameplay hero script
class Hero
  new: (@name, @hp = 100) =>
  heal: (amount) =>
    @hp += amount
    @hp

-- Call source-generated C# host API (auto snake_case + LuaLS autocomplete)
Player\heal 25
bonus = [x * 2 for x = 1, 5 when x % 2 == 0]
print "Healed #{Player.max_hp}, bonus count = #{#bonus}"
```

## Features

- **Compiler & Lua Runtime Completely Decoupled** — `native/yuescript_capi` embeds *only* the official `IppClub/YueScript` C++20 compiler core (`YUE_COMPILER_ONLY`, `YUE_NO_MACRO`) with **zero Lua VM symbols**, eliminating Lua symbol conflicts with `NLua`, `Laylua`, `NuLua`, or `Lua-CSharp`.
- **Minimum .NET 8.0 LTS + Modern .NET 10 / C# 14** — Runtime libraries multi-target `net8.0;net9.0;net10.0` (`LangVersion 14`) with `#if NET9_0_OR_GREATER` conditional optimizations (such as `System.Threading.Lock`).
- **NativeAOT & Trim Friendly** — `YueScriptSharp.Native` and `YueScriptSharp` compile with `IsAotCompatible=true`, `IsTrimmable=true`, and `[LibraryImport]` P/Invoke (0 warnings).
- **Three Roslyn Incremental Source Generators (`YueScriptSharp.Generators`)**:
  - **`YueExportGenerator`**: `[YueExport]`, `[YueGlobal]` (top-level `_G` functions or global modules), `[YueMember]`, `[YueIgnore]`, `[YueHook(AllowMultiple = true, Priority, Filter)]`, `[YueConstructor]`, `[YueMetamethod]` (`__tostring`, `__len`, `__add`, `__call`, etc.), `[YueRange]`, `[YueValues]`, `[YueDoc]`, `[YueDeprecated]`.
  - **`YueEnumGenerator`**: `[YueEnum(ExportAsStrings?)]` emitting read-only Lua enum table exporters (`<Enum>YueExport.Instance`) and LuaLS `---@enum` annotations.
  - **`YueTableModelGenerator`**: `[YueFromTable]` emitting zero-reflection `IYueTableModel<T>` (`FromTable` / `TryFromTable` / `WriteToTable` + `engine.EvaluateTable<T>(...)`) with `[YueRequired]`, `[YueDefault]`, `[YueRange]`, `[YueValues]`, enums, and nested DTOs.
  - Acronym-aware `NamingConverter.ToSnakeCase` (`MaxHP -> max_hp`, `GetHTTPResponse -> get_http_response`).
  - MSBuild property `YueSnakeCaseByDefault` (default `true`) with precedence: `Explicit Name > Member SnakeCase > Class SnakeCase > MSBuild Global`.
  - Compile-time diagnostics `YUE001`–`YUE006` (missing `partial`, duplicate `ScriptName`, unsupported generic/`ref struct`, non-partial `[YueFromTable]`, invalid `[YueRange]`, duplicate/invalid `[YueMetamethod]`).
- **LuaLS Type Annotation Emitter & `.luarc.json`** — Automatically generates `---@meta`, `---@class`, `---@field`, `---@param`, `---@return`, and `---@overload` (nullable `?`, defaults, and Lua keyword escaping such as `end -> p_end`).
- **Source-Mapped Errors & Content-Hash Cache** — `YueCompiler` caches compiled Lua by SHA-256 `(source + options)`; `YueSourceMapper` rewrites Lua runtime stack traces back to `.yue` line numbers (`YueRuntimeException`).
- **Sandboxed Execution & `.yue` `require` Loader** — `YueLuaEngine.CreateSandboxed()` strips `os`, `io`, `debug`, `dofile`, `loadfile`, `package.loadlib`, and C searchers while supporting `.yue` module imports.
- **CLI & Interactive REPL (`yuesharp`)** — Compile `.yue` files/directories to `.lua`, execute scripts, or start an interactive multi-line REPL with `--sandbox` and `--show-lua`.
- **xUnit Test Suite & BenchmarkDotNet** — Verified across `net8.0` and `net10.0`, with microbenchmarks for cold/cached compilation, source mapping, event bus, and host interop.

## Quick Start

### 1. Compile and Execute YueScript in C# (Pluggable Lua Backend)

```csharp
using YueScriptSharp.Runtime;
using YueScriptSharp.NLua;

// Plug in NLuaBackend (or swap for your own IYueLuaBackend: Lua-CSharp / Laylua / NuLua / MoonSharp)
using var engine = new YueEngine(NLuaBackend.CreateSandboxed())
    .SetPrintHandler(Console.WriteLine);

engine["scale"] = 2;

int result = engine.EvaluateYue<int>("""
    fibonacci = (n) ->
      return n if n <= 1
      fibonacci(n - 1) + fibonacci(n - 2)

    fibonacci(10) * scale
    """, chunkName: "fib.yue");

Console.WriteLine(result); // 110
```

> [!TIP]
> **Swap Lua Runtimes Anytime**: `YueEngine` depends only on [`IYueLuaBackend`](src/YueScriptSharp/Runtime/IYueLuaBackend.cs) — **zero NLua dependency** in the core `YueScriptSharp` package. Implement `IYueLuaBackend` to swap in **Lua-CSharp** (pure C# AOT/WASM/Unity), **Laylua** (Lua 5.4 memory/instruction sandbox), **NuLua** (Lua 5.1–5.5 / LuaJIT), or **MoonSharp** without changing your `.yue` scripts, `[YueExport]` host types, or `YueEventBus` hooks.

### 2. Use the CLI & Interactive REPL (`yuesharp`)

```bash
# Compile a .yue file or directory to .lua
dotnet run --project src/YueScriptSharp.Cli -- compile scripts/main.yue -o out/main.lua

# Ahead-of-time embed compiled YueScript as a C# ReadOnlySpan<byte> class (zero native DLL at runtime!)
dotnet run --project src/YueScriptSharp.Cli -- compile scripts/main.yue -o MainScript.g.cs --format csharp --csharp-namespace MyApp.Scripts

# Compile inline YueScript to stdout
dotnet run --project src/YueScriptSharp.Cli -- compile -e "add = (a, b) -> a + b"

# Run a YueScript file in sandbox mode
dotnet run --project src/YueScriptSharp.Cli -- run scripts/main.yue --sandbox

# Launch the interactive REPL (with sandbox & generated Lua preview)
dotnet run --project src/YueScriptSharp.Cli -- repl --sandbox --show-lua
```

## Architecture

```mermaid
graph TB
    subgraph build["Compile Time / Tooling"]
        YUE[".yue Source"] -->|"yuescript_capi (C++20, No Lua VM)"| LUA["Standard Lua 5.1–5.5"]
        CS["C# [YueExport] / [YueHook]"] -->|"YueScriptSharp.Generators"| GEN["partial BindTo / BindHooks<br/>+ LuaLS ---@meta"]
    end

    subgraph runtime[".NET 8 / 9 / 10 Runtime"]
        LUA --> COMP["YueCompiler (SHA-256 Cache)<br/>+ YueSourceMapper"]
        GEN --> ENG["YueLuaEngine (NLua / Sandboxed)<br/>+ YueObject + YueEventBus"]
        COMP --> ENG
    end
```

## Table of Contents

- [Solution Projects](#solution-projects)
- [Building Native Compiler (`xmake`)](#building-native-compiler-xmake)
- [Host API Export & Event Hooks](#host-api-export--event-hooks)
- [Diagnostics (`YUE001` / `YUE002`)](#diagnostics-yue001--yue002)
- [LuaLS & `.luarc.json` Integration](#luals--luarcjson-integration)
- [CLI & REPL Reference](#cli--repl-reference)
- [Testing & Benchmarks](#testing--benchmarks)
- [Documentation & Design Guides](#documentation--design-guides)

## Solution Projects

| Project | Target Framework | Description |
| :--- | :--- | :--- |
| [`YueScriptSharp.Native`](src/YueScriptSharp.Native) | `net8.0;net9.0;net10.0` | `[LibraryImport]` P/Invoke bindings & cross-platform `YueNativeLoader` (`IsAotCompatible`) |
| [`YueScriptSharp`](src/YueScriptSharp) | `net8.0;net9.0;net10.0` | `YueCompiler`, SHA-256 cache, `YueSourceMapper`, `YueObject`, Attributes, `YueEventBus` (`IsAotCompatible`) |
| [`YueScriptSharp.Generators`](src/YueScriptSharp.Generators) | `netstandard2.0` | Roslyn `IIncrementalGenerator`, `NamingConverter`, `YUE001`/`YUE002`, `LuaLsAnnotationEmitter` |
| [`YueScriptSharp.NLua`](src/YueScriptSharp.NLua) | `net8.0;net9.0;net10.0` | `YueLuaEngine`, `NLuaBinder`, `NLuaObjectBackend`, sandbox mode, `.yue` `require` loader |
| [`YueScriptSharp.Cli`](src/YueScriptSharp.Cli) | `net8.0;net10.0` | `yuesharp` CLI tool (`compile`, `run`, `repl`, `--sandbox`) |
| [`YueScriptSharp.Tests`](tests/YueScriptSharp.Tests) | `net8.0;net10.0` | xUnit test suite covering native compiler, generator, diagnostics, LuaLS, CLI, and NLua |
| [`YueScriptSharp.Benchmarks`](benchmarks/YueScriptSharp.Benchmarks) | `net8.0;net10.0` | BenchmarkDotNet suite for compiler, mapper, naming, event bus, and runtime interop |

## Building Native Compiler (`xmake`)

`xmake.lua` automatically detects upstream `IppClub/YueScript` in `native/third_party/YueScript` or `.external/YueScript`, compiles **only** the pure C++20 compiler core (no Lua VM), and stages the binary to `runtimes/<rid>/native/`:

```bash
# Optional: clone upstream YueScript compiler sources
git clone --depth 1 https://github.com/IppClub/YueScript.git native/third_party/YueScript

# Build shared library and stage to runtimes/<rid>/native/
xmake f -m release -y
xmake
```

> Without upstream sources present, `xmake` builds a safe C ABI stub library so CI and managed development keep working smoothly.

### Automated Cross-Platform Builds & Upstream Sync (GitHub Actions)

- [`.github/workflows/build-native-and-sync.yml`](.github/workflows/build-native-and-sync.yml) runs on a daily schedule (and on manual `workflow_dispatch`) to check [`IppClub/YueScript`](https://github.com/IppClub/YueScript) against [`native/YUESCRIPT_UPSTREAM_VERSION`](native/YUESCRIPT_UPSTREAM_VERSION). When upstream updates, it cross-compiles `yuescript_capi` for all 6 desktop RIDs (`win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`), verifies zero Lua VM symbol linkage, runs `dotnet test`, and automatically opens a Pull Request updating `runtimes/<rid>/native/`.
- [`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs managed build and xUnit tests across Windows, Linux, and macOS (.NET 8.0 & .NET 10.0).

## Host API Export & Event Hooks

Import [`build/YueScriptSharp.props`](build/YueScriptSharp.props) in consuming projects to expose `<YueSnakeCaseByDefault>` and automatically copy staged native binaries:

```xml
<Import Project="path/to/build/YueScriptSharp.props" />

<PropertyGroup>
  <YueSnakeCaseByDefault>true</YueSnakeCaseByDefault>
</PropertyGroup>
```

Declare exported APIs and event hooks with zero runtime reflection:

```csharp
using YueScriptSharp.Attributes;

[YueExport("Player", Category = "Gameplay")]
public partial class PlayerApi
{
    public int MaxHP { get; set; } = 100;           // -> max_hp

    [YueMember(ReadOnly = true)]
    public string PlayerId { get; set; } = "p_01";  // -> player_id (read-only)

    [YueIgnore]
    public string InternalSecret { get; set; } = "hidden";

    public int Heal(int amount, int end = 5) => MaxHP += amount + end;

    public int DealDamage(int amount) => amount;
    public int DealDamage(int amount, string element) => amount * 2;

    [YueHook("combat.hit", Priority = 100, Filter = "player.*")]
    public void OnHit(int damage) => MaxHP -= damage;
}
```

Register and invoke from C# & YueScript:

```csharp
using var engine = YueLuaEngine.CreateSandboxed();
engine.AddSearchPath("./scripts");

var player = new PlayerApi();
engine.RegisterExport(player); // Calls generated BindTo + BindHooks

engine.DoYueString("Player\\heal 20", chunkName: "buff.yue");
engine.EventBus.Publish("combat.hit", 15, filterTag: "player.hero");
```

## Diagnostics (`YUE001` – `YUE006`)

| ID | Severity | Description |
| :--- | :--- | :--- |
| `YUE001` | Error | A type decorated with `[YueExport]` is missing the `partial` modifier. |
| `YUE002` | Error | Two or more distinct members resolve to the same final `ScriptName` (lists all colliding C# member names and excludes them from generation). |
| `YUE003` | Error | `[YueExport]` / `[YueGlobal]` / `[YueFromTable]` applied to an open generic type or `ref struct`. |
| `YUE004` | Error | `[YueFromTable]` type is not a non-static `partial` class, record, or struct. |
| `YUE005` | Error | `[YueRange(min, max)]` has `min > max` or targets a non-numeric member. |
| `YUE006` | Error | Duplicate or invalid `[YueMetamethod]` declaration on the same exported type. |

## LuaLS & `.luarc.json` Integration

1. Write the compile-time generated `---@meta` definitions to disk:
   ```csharp
   YueScriptSharp.Generated.YueLuaLsDefinitions.WriteToFile("annotations/host_api.lua");
   ```
2. Copy [`.luarc.json.example`](.luarc.json.example) to `.luarc.json` in your script workspace:
   ```json
   {
     "$schema": "https://raw.githubusercontent.com/LuaLS/vscode-lua/master/setting/schema.json",
     "runtime.version": "Lua 5.4",
     "workspace.library": ["./annotations"],
     "workspace.checkThirdParty": false
   }
   ```
3. Open VS Code or Rider with `lua-language-server` installed to get full hover docs, overload signatures, and autocomplete for your C# host APIs.

## CLI & REPL Reference

| Command | Description |
| :--- | :--- |
| `yuesharp compile <file\|dir> [-o <path>]` | Compile `.yue` file(s) to `.lua` (`-o -` or `--stdout` writes to stdout) |
| `yuesharp compile -e "<code>"` | Compile an inline YueScript snippet to stdout |
| `yuesharp run <file.yue> [--sandbox] [-I <dir>]` | Compile and execute a `.yue` file with `.yue` `require` support |
| `yuesharp run -e "<code>" [--sandbox] [--show-lua]` | Compile and execute inline YueScript |
| `yuesharp repl [--sandbox] [--show-lua]` | Interactive multi-line REPL (`:help`, `:lua`, `:sandbox`, `:reset`, `:version`, `:quit`) |
| `yuesharp version` | Display .NET runtime and native YueScript compiler version |

## Testing & Benchmarks

```bash
# Run full xUnit test suite across both net8.0 (LTS) and net10.0 (LTS)
dotnet test YueScriptSharp.sln

# Run BenchmarkDotNet microbenchmarks (Release mode required)
dotnet run -c Release --project benchmarks/YueScriptSharp.Benchmarks -- --filter "*"
```

## Documentation & Design Guides

- [docs/DOCS_PLAN.md](docs/DOCS_PLAN.md) — Documentation roadmap, ADR plan, and conventions.
- [docs/MODERN_DOTNET10_DESIGN.md](docs/MODERN_DOTNET10_DESIGN.md) — Modern .NET 10 / C# 14 zero-allocation & NativeAOT library design guide.
- [AGENTS.md](AGENTS.md) & [`.agents/skills/`](.agents/skills) — Repository architecture rules and development skills.

## License

MIT License. Upstream YueScript compiler core and logo are copyright [IppClub/YueScript](https://github.com/IppClub/YueScript) (MIT License).
