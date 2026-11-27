<div align="center">

<p>
  <img src="docs/assets/yuescript.png" alt="YueScript" width="92" height="92" />
  &nbsp;&nbsp;&nbsp;
  <img src="docs/assets/dotnet.svg" alt=".NET" width="92" height="92" />
</p>

# YueScriptSharp

**面向现代 .NET 的 [YueScript](https://github.com/IppClub/YueScript) 原生编译器绑定、零反射 Roslyn 增量源生成器、CLI / REPL 与 LuaLS 工具链。**

[![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%209.0%20%7C%2010.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![C# 14](https://img.shields.io/badge/C%23-14-239120?logo=csharp&logoColor=white)](https://learn.microsoft.com/dotnet/csharp/)
[![NativeAOT](https://img.shields.io/badge/NativeAOT-Compatible-0078D4)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![License](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

[English](README.md) | **简体中文**

</div>

---

> [!WARNING]
> **项目声明**：本项目由 **Gemini** 通过 **vibe coding** 生成，**没有长期维护计划**，仅作为架构探索与工程实践的**参考示例**提供，生产使用请自行评估。

**YueScriptSharp** 将优雅且富有表现力的 Lua 方言 **[YueScript](https://yuescript.org)** 引入现代 **.NET（最低要求 `net8.0` LTS，多目标支持 `net8.0` / `net9.0` / `net10.0` LTS）**。它在架构上将官方 C++20 YueScript 编译器与可插拔 Lua 运行时彻底解耦，通过 Roslyn 增量源生成器消除运行时反射，并自动输出 `---@meta` 类型注解实现 `lua-language-server`（LuaLS）智能补全闭环。

适用于游戏脚本、Mod 扩展、嵌入式 DSL、规则引擎与交互式脚本工具。

## 为什么选择 YueScript + .NET？

YueScript 在保留 Lua 轻量与高性能的同时，提供类、列表推导、箭头函数、管道运算符与简洁的缩进语法：

```yue
-- 示例：游戏英雄脚本
class Hero
  new: (@name, @hp = 100) =>
  heal: (amount) =>
    @hp += amount
    @hp

-- 调用源生成器导出的 C# 宿主 API（自动 snake_case + LuaLS 智能提示）
Player\heal 25
bonus = [x * 2 for x = 1, 5 when x % 2 == 0]
print "Healed #{Player.max_hp}, bonus count = #{#bonus}"
```

## 核心特性

- **编译器与 Lua 运行时彻底解耦** — `native/yuescript_capi` 仅封装官方 `IppClub/YueScript` C++20 编译器核心（`YUE_COMPILER_ONLY` + `YUE_NO_MACRO`），**不链接任何 Lua VM 符号**，彻底消除与 `NLua`、`Laylua`、`NuLua` 或 `Lua-CSharp` 的符号冲突。
- **最低 .NET 8.0 LTS + 现代 .NET 10 / C# 14** — 运行时库多目标 `net8.0;net9.0;net10.0`（`<LangVersion>14</LangVersion>`），并通过 `#if NET9_0_OR_GREATER` 条件启用 `System.Threading.Lock` 等新运行时优化。
- **NativeAOT 与裁剪友好** — `YueScriptSharp.Native` 与 `YueScriptSharp` 全面启用 `IsAotCompatible=true`、`IsTrimmable=true` 与 `[LibraryImport]` P/Invoke，全方案 0 警告编译。
- **三大 Roslyn 增量源生成器（`YueScriptSharp.Generators`）**：
  - **`YueExportGenerator`**：`[YueExport]`、`[YueGlobal]`（`_G` 顶层函数或全局模块）、`[YueMember]`、`[YueIgnore]`、`[YueHook(AllowMultiple = true, Priority, Filter)]`、`[YueConstructor]`、`[YueMetamethod]`（`__tostring`、`__len`、`__add`、`__call` 等）、`[YueRange]`、`[YueValues]`、`[YueDoc]`、`[YueDeprecated]`。
  - **`YueEnumGenerator`**：`[YueEnum(ExportAsStrings?)]` 自动生成只读 Lua 枚举导出器（`<Enum>YueExport.Instance`）与 LuaLS `---@enum` 声明。
  - **`YueTableModelGenerator`**：`[YueFromTable]` 生成零反射 `IYueTableModel<T>`（`FromTable` / `TryFromTable` / `WriteToTable` 与 `engine.EvaluateTable<T>(...)`），支持 `[YueRequired]`、`[YueDefault]`、`[YueRange]`、`[YueValues]`、枚举与嵌套 DTO。
  - 准确识别缩写边界的 `NamingConverter.ToSnakeCase`（`MaxHP -> max_hp`、`GetHTTPResponse -> get_http_response`）。
  - 支持 MSBuild 属性 `<YueSnakeCaseByDefault>`（默认 `true`），优先级：`显式名称 > 成员级 SnakeCase > 类级 SnakeCase > MSBuild 全局属性`。
  - 编译期诊断：`YUE001`–`YUE006`（缺少 `partial`、重名冲突、不支持开放泛型/`ref struct`、非 `partial` DTO、非法 `[YueRange]`、重复/非法 `[YueMetamethod]`）。
- **LuaLS 注解发射与 `.luarc.json` 联动** — 自动生成 `---@meta`、`---@class`、`---@field`、`---@param`、`---@return` 与 `---@overload`（支持可空 `?`、默认值注释与 Lua 保留字避让如 `end -> p_end`）。
- **源码行号还原与内容哈希缓存** — `YueCompiler` 内置基于 SHA-256 的编译缓存；`YueSourceMapper` 解析 `-- <line>` 注释，将 Lua 运行时报错堆栈精确还原至 `.yue` 行号（`YueRuntimeException`）。
- **沙箱模式与 `.yue` 模块加载器** — `YueLuaEngine.CreateSandboxed()` 移除 `os`、`io`、`debug`、`dofile`、`loadfile`、`package.loadlib` 与 C 加载器，同时内置 `.yue` 的 `require` 加载器。
- **命令行工具与交互式 REPL（`yuesharp`）** — 支持单文件/目录编译、直接运行脚本、多行交互式 REPL、`--sandbox` 沙箱与 `--show-lua` 实时预览生成的 Lua。
- **xUnit 单元测试与 BenchmarkDotNet** — 同时在 `net8.0` 与 `net10.0` 双 LTS 上验证通过，并内置编译器、行号映射、事件总线与宿主互操作性能基准测试。

## 快速开始

### 1. 在 C# 中嵌入并执行 YueScript（支持任意替换 Lua 后端）

```csharp
using YueScriptSharp.Runtime;
using YueScriptSharp.NLua;

// 默认注入 NLuaBackend；也可一行替换为任意第三方 IYueLuaBackend（Lua-CSharp / Laylua / NuLua / MoonSharp）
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
> **随时替换底层 Lua 运行时**：核心包 `YueScriptSharp` 仅依赖抽象接口 [`IYueLuaBackend`](src/YueScriptSharp/Runtime/IYueLuaBackend.cs)，**完全不依赖 NLua**。只需实现 `IYueLuaBackend`，即可无缝切换到 **Lua-CSharp**（纯 C# 无原生 Lua DLL / AOT / WASM）、**Laylua**（Lua 5.4 内存与指令配额沙箱）、**NuLua**（Lua 5.1–5.5 / LuaJIT）或 **MoonSharp**，而业务 `.yue` 脚本、`[YueExport]` 导出类与 `YueEventBus` 钩子无需改动。

### 2. 使用 CLI 与交互式 REPL（`yuesharp`）

```bash
# 编译单个 .yue 文件或整个目录为 .lua
dotnet run --project src/YueScriptSharp.Cli -- compile scripts/main.yue -o out/main.lua

# AOT 预编译并嵌入为 C# ReadOnlySpan<byte> 静态类（生产环境可完全免带原生编译器 DLL！）
dotnet run --project src/YueScriptSharp.Cli -- compile scripts/main.yue -o MainScript.g.cs --format csharp --csharp-namespace MyApp.Scripts

# 编译内联 YueScript 片段并输出到标准输出
dotnet run --project src/YueScriptSharp.Cli -- compile -e "add = (a, b) -> a + b"

# 在沙箱模式下运行 .yue 脚本
dotnet run --project src/YueScriptSharp.Cli -- run scripts/main.yue --sandbox

# 启动交互式 REPL（启用沙箱并显示编译出的 Lua）
dotnet run --project src/YueScriptSharp.Cli -- repl --sandbox --show-lua
```

## 整体架构

```mermaid
graph TB
    subgraph build["编译期与工具链"]
        YUE[".yue 源码"] -->|"yuescript_capi (C++20，零 Lua VM)"| LUA["标准 Lua 5.1–5.5"]
        CS["C# [YueExport] / [YueHook]"] -->|"YueScriptSharp.Generators"| GEN["partial BindTo / BindHooks<br/>+ LuaLS ---@meta"]
    end

    subgraph runtime[".NET 8 / 9 / 10 运行时"]
        LUA --> COMP["YueCompiler (SHA-256 缓存)<br/>+ YueSourceMapper"]
        GEN --> ENG["YueLuaEngine (NLua / 沙箱)<br/>+ YueObject + YueEventBus"]
        COMP --> ENG
    end
```

## 目录导航

- [解决方案项目一览](#解决方案项目一览)
- [使用 Xmake 构建原生编译器](#使用-xmake-构建原生编译器)
- [宿主 API 导出与事件钩子](#宿主-api-导出与事件钩子)
- [编译期诊断规则（YUE001 / YUE002）](#编译期诊断规则yue001--yue002)
- [LuaLS 与 `.luarc.json` 配置](#luals-与-luarcjson-配置)
- [CLI 与 REPL 命令速查](#cli-与-repl-命令速查)
- [单元测试与 BenchmarkDotNet 基准测试](#单元测试与-benchmarkdotnet-基准测试)
- [文档规划与设计指南](#文档规划与设计指南)

## 解决方案项目一览

| 项目 | 目标框架 | 说明 |
| :--- | :--- | :--- |
| [`YueScriptSharp.Native`](src/YueScriptSharp.Native) | `net8.0;net9.0;net10.0` | `[LibraryImport]` P/Invoke 绑定与跨平台 `YueNativeLoader`（AOT 兼容） |
| [`YueScriptSharp`](src/YueScriptSharp) | `net8.0;net9.0;net10.0` | `YueCompiler`、SHA-256 缓存、`YueSourceMapper`、`YueObject`、Attributes、`YueEventBus`（AOT 兼容） |
| [`YueScriptSharp.Generators`](src/YueScriptSharp.Generators) | `netstandard2.0` | Roslyn `IIncrementalGenerator`、`NamingConverter`、`YUE001`/`YUE002`、`LuaLsAnnotationEmitter` |
| [`YueScriptSharp.NLua`](src/YueScriptSharp.NLua) | `net8.0;net9.0;net10.0` | `YueLuaEngine`、`NLuaBinder`、`NLuaObjectBackend`、沙箱模式与 `.yue` 模块加载器 |
| [`YueScriptSharp.Cli`](src/YueScriptSharp.Cli) | `net8.0;net10.0` | `yuesharp` 命令行工具（`compile`、`run`、`repl`、`--sandbox`） |
| [`YueScriptSharp.Tests`](tests/YueScriptSharp.Tests) | `net8.0;net10.0` | xUnit 单元测试（覆盖真实原生编译、源生成器、诊断、LuaLS、CLI 与 NLua 集成） |
| [`YueScriptSharp.Benchmarks`](benchmarks/YueScriptSharp.Benchmarks) | `net8.0;net10.0` | BenchmarkDotNet 基准测试（冷/热编译、行号映射、命名转换、事件总线与运行时互操作） |

## 使用 Xmake 构建原生编译器

`xmake.lua` 会自动检测 `native/third_party/YueScript` 或 `.external/YueScript` 下的官方 `IppClub/YueScript` 源码，以纯 C++20 仅编译编译器核心（不链接 Lua VM），并自动将产物暂存到 `runtimes/<rid>/native/`：

```bash
# 可选：拉取官方 YueScript 编译器源码
git clone --depth 1 https://github.com/IppClub/YueScript.git native/third_party/YueScript

# 构建动态库并自动暂存至 runtimes/<rid>/native/
xmake f -m release -y
xmake
```

> 若未放置上游源码，`xmake` 会自动编译纯 C ABI stub 动态库，确保 CI 与托管侧开发流畅无阻。

### 跨平台自动构建与上游 YueScript 自动更新（GitHub Actions）

- [`.github/workflows/build-native-and-sync.yml`](.github/workflows/build-native-and-sync.yml) 每日定时检查 [`IppClub/YueScript`](https://github.com/IppClub/YueScript) 最新提交并与 [`native/YUESCRIPT_UPSTREAM_VERSION`](native/YUESCRIPT_UPSTREAM_VERSION) 比对（亦支持手动 `workflow_dispatch` 触发）。检测到更新后自动编译 6 大平台原生库（`win-x64`、`win-arm64`、`linux-x64`、`linux-arm64`、`osx-x64`、`osx-arm64`），校验导出的 C ABI 与零 Lua VM 符号隔离，运行 `dotnet test` 验证，并自动提交更新 `runtimes/<rid>/native/` 的 Pull Request。
- [`.github/workflows/ci.yml`](.github/workflows/ci.yml) 在 Windows / Linux / macOS 上运行 `.NET 8.0` 与 `.NET 10.0` 全量构建与 xUnit 单元测试。

## 宿主 API 导出与事件钩子

在业务项目中导入 [`build/YueScriptSharp.props`](build/YueScriptSharp.props) 以暴露 `<YueSnakeCaseByDefault>` 并自动拷贝 `runtimes/<rid>/native/` 原生库：

```xml
<Import Project="path/to/build/YueScriptSharp.props" />

<PropertyGroup>
  <YueSnakeCaseByDefault>true</YueSnakeCaseByDefault>
</PropertyGroup>
```

零运行时反射声明宿主 API 与事件钩子：

```csharp
using YueScriptSharp.Attributes;

[YueExport("Player", Category = "Gameplay")]
public partial class PlayerApi
{
    public int MaxHP { get; set; } = 100;           // -> max_hp

    [YueMember(ReadOnly = true)]
    public string PlayerId { get; set; } = "p_01";  // -> player_id（只读）

    [YueIgnore]
    public string InternalSecret { get; set; } = "hidden";

    public int Heal(int amount, int end = 5) => MaxHP += amount + end;

    public int DealDamage(int amount) => amount;
    public int DealDamage(int amount, string element) => amount * 2;

    [YueHook("combat.hit", Priority = 100, Filter = "player.*")]
    public void OnHit(int damage) => MaxHP -= damage;
}
```

在引擎中绑定并触发事件：

```csharp
using var engine = YueLuaEngine.CreateSandboxed();
engine.AddSearchPath("./scripts");

var player = new PlayerApi();
engine.RegisterExport(player); // 自动执行生成的 BindTo 与 BindHooks

engine.DoYueString("Player\\heal 20", chunkName: "buff.yue");
engine.EventBus.Publish("combat.hit", 15, filterTag: "player.hero");
```

## 编译期诊断规则（YUE001 – YUE006）

| 诊断 ID | 级别 | 说明 |
| :--- | :--- | :--- |
| `YUE001` | Error | 标记 `[YueExport]` 的类型未声明 `partial` 修饰符。 |
| `YUE002` | Error | 同一类型中不同成员转换后的最终 `ScriptName` 发生重名冲突（列出所有冲突 C# 成员名并自动剔除生成）。 |
| `YUE003` | Error | `[YueExport]` / `[YueGlobal]` / `[YueFromTable]` 标记在开放泛型类或 `ref struct` 上。 |
| `YUE004` | Error | `[YueFromTable]` 类型未声明为非静态 `partial` 类、记录或结构体。 |
| `YUE005` | Error | `[YueRange(min, max)]` 存在 `min > max` 或标记在非数值类型成员上。 |
| `YUE006` | Error | 同一导出类型中 `[YueMetamethod]` 重复声明或签名不兼容。 |

## LuaLS 与 `.luarc.json` 配置

1. 将编译期自动生成的 `---@meta` 声明写出到脚本工作区：
   ```csharp
   YueScriptSharp.Generated.YueLuaLsDefinitions.WriteToFile("annotations/host_api.lua");
   ```
2. 将 [`.luarc.json.example`](.luarc.json.example) 复制为 `.luarc.json`：
   ```json
   {
     "$schema": "https://raw.githubusercontent.com/LuaLS/vscode-lua/master/setting/schema.json",
     "runtime.version": "Lua 5.4",
     "workspace.library": ["./annotations"],
     "workspace.checkThirdParty": false
   }
   ```
3. 在 VS Code 或 JetBrains Rider 中启用 `lua-language-server`，即可享受宿主 API 补全、重载提示与参数检查。

## CLI 与 REPL 命令速查

| 命令 | 说明 |
| :--- | :--- |
| `yuesharp compile <file\|dir> [-o <path>]` | 编译 `.yue` 文件或目录为 `.lua`（`-o -` 或 `--stdout` 输出到终端） |
| `yuesharp compile -e "<code>"` | 编译内联 YueScript 代码并输出 Lua |
| `yuesharp run <file.yue> [--sandbox] [-I <dir>]` | 编译并执行 `.yue` 脚本，自动支持 `.yue` `require` |
| `yuesharp run -e "<code>" [--sandbox] [--show-lua]` | 编译并执行内联 YueScript 代码 |
| `yuesharp repl [--sandbox] [--show-lua]` | 启动多行交互式 REPL（内置 `:help`、`:lua`、`:sandbox`、`:reset`、`:version`、`:quit`） |
| `yuesharp version` | 查看 .NET 运行时与原生 YueScript 编译器版本 |

## 单元测试与 BenchmarkDotNet 基准测试

```bash
# 在 net8.0 (LTS) 与 net10.0 (LTS) 双目标下运行全量 xUnit 单元测试
dotnet test YueScriptSharp.sln

# 运行 BenchmarkDotNet 性能基准测试（必须使用 Release 模式）
dotnet run -c Release --project benchmarks/YueScriptSharp.Benchmarks -- --filter "*"
```

## 文档规划与设计指南

- [docs/DOCS_PLAN.md](docs/DOCS_PLAN.md)：完整文档规划、ADR 与里程碑。
- [docs/MODERN_DOTNET10_DESIGN.md](docs/MODERN_DOTNET10_DESIGN.md)：现代 .NET 10 / C# 14 零分配与 NativeAOT 库设计深度学习指南。
- [AGENTS.md](AGENTS.md) 与 [`.agents/skills/`](.agents/skills)：仓库级 AI 协作铁律与开发技能手册。

## 许可证

MIT License。上游 YueScript 编译器核心与图标归 [IppClub/YueScript](https://github.com/IppClub/YueScript) 所有（MIT License）。
