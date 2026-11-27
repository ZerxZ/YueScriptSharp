# AGENTS.md — YueScriptSharp Repository Rules

本文件定义 AI Agent 在 `YueScriptSharp` 仓库内工作时必须遵守的架构铁律、编码规范与验证标准。

---

## 1. 项目架构铁律

- **编译器与 Lua 运行时彻底解耦**：`native/yuescript_capi` 仅封装 `IppClub/YueScript` 编译器核心，**严禁**在原生编译器库中链接任何 Lua VM 符号，防止与 `NLua` / `Laylua` / `NuLua` 等后端的 Lua 符号冲突。
- **零运行时反射 & NativeAOT / Trim 优先**：
  - `YueScriptSharp.Native` 与 `YueScriptSharp` 必须保持 `IsAotCompatible=true` 与 `IsTrimmable=true`，构建 **0 警告**。
  - P/Invoke 统一使用 `[LibraryImport]`（禁止新增 `[DllImport]`）。
  - 返回静态 C 字符串（如 `yue_version`）的 P/Invoke 必须返回 `nint` 并由 `Marshal.PtrToStringUTF8` 解码，严禁直接声明 `string` 返回值导致误释放。
  - 宿主导出与事件绑定由 `YueScriptSharp.Generators` 在编译期生成；尽量消除 `Delegate.DynamicInvoke` 与运行时反射。
- **源生成器增量安全**：
  - `YueScriptSharp.Generators` 必须保持 `TargetFramework=netstandard2.0`、`EnforceExtendedAnalyzerRules=true`、`IsRoslynComponent=true`。
  - 增量管线模型（`Models/`）**严禁**保存 `ISymbol`、`SyntaxNode` 或 `Compilation` 引用；必须使用值相等的 `record` 与 `EquatableArray<T>`。
  - 所有生成代码的类型引用必须带 `global::` 前缀，并同时正确处理可空值类型（`int?`）与可空引用类型（`string?`）。
  - 新增或修改诊断 ID（`YUE001`+）时，必须同步更新 `src/YueScriptSharp.Generators/AnalyzerReleases.Unshipped.md`。
- **安全与生命周期**：
  - 沙箱模式应坚持最小权限/白名单原则，禁止暴露 `os`、`io`、`debug`、`dofile`、`loadfile`、`package.loadlib` 与 C 动态库加载器。
  - 终结器（Finalizer）严禁直接调用非线程安全的原生 Lua/C 状态释放函数。

---

## 2. 仓库目录与参考资料

- `native/yuescript_capi/` + `xmake.lua`：纯 C ABI 原生编译器层（构建自动暂存至 `runtimes/<rid>/native/`）。
- `src/YueScriptSharp.Native/`：P/Invoke 与 `YueNativeLoader`。
- `src/YueScriptSharp/`：核心编译器缓存、行号映射、`YueObject`、Attributes、契约与 `YueEventBus`。
- `src/YueScriptSharp.Generators/`：增量源生成器、命名转换、`YUE001`/`YUE002` 诊断与 `LuaLsAnnotationEmitter`。
- `src/YueScriptSharp.NLua/`：NLua 运行时适配器、沙箱与 `.yue` 模块加载器。
- `tests/YueScriptSharp.Tests/`：xUnit 单元测试与端到端集成测试。
- `docs/`：文档规划（[DOCS_PLAN.md](docs/DOCS_PLAN.md)）与现代 .NET 10 设计指南（[MODERN_DOTNET10_DESIGN.md](docs/MODERN_DOTNET10_DESIGN.md)）。
- `.external/`（已在 `.gitignore` 中忽略）：本地克隆的参考项目（`ChibiRuby`、`Lua-CSharp`、`NuLua`、`Laylua`、`luau-dotnet`），仅作只读学习参考，**切勿修改 `.external/` 内的文件或将其提交至 Git**。

---

## 3. 现代 .NET / C# 编码风格

- **最低运行要求为 `.NET 8.0` (LTS)**：运行时库统一多目标 `net8.0;net9.0;net10.0`（`<LangVersion>14</LangVersion>`），测试项目同时验证最低基准 `net8.0` 与最新 `net10.0` LTS；`YueScriptSharp.Generators` 保持 `netstandard2.0`（Roslyn 分析器硬性要求）。
- 使用 `.NET 9/10` 专属运行时 API（如 `System.Threading.Lock`、`Dictionary.GetAlternateLookup`）时，必须通过 `#if NET9_0_OR_GREATER` 保持对 `net8.0` 的零降级兼容。
- 开启 `Nullable=enable`，遵循现代 .NET 10 / C# 14 惯用法（参见 [docs/MODERN_DOTNET10_DESIGN.md](docs/MODERN_DOTNET10_DESIGN.md)）。
- 热路径优先使用 `ReadOnlySpan<byte>`（UTF-8）、`ReadOnlySpan<char>`、`IBufferWriter<byte>`、`ArrayPool<T>`、`stackalloc` 与 `readonly struct`，减少堆分配与装箱。
- 命名转换规则必须严格遵守优先级：`[YueMember("explicit")] > 成员级 SnakeCase > 类级 SnakeCase > MSBuild YueSnakeCaseByDefault (默认 true)`。
- `NamingConverter.ToSnakeCase` 必须保持缩写词边界正确（如 `MaxHP -> max_hp`、`GetHTTPResponse -> get_http_response`）。

---

## 4. 构建与验证要求

在完成代码修改后，**必须**执行并通过以下验证（Windows PowerShell 使用 `;` 分隔命令）：

```powershell
# 1. 全解决方案编译与 xUnit 单元测试（要求 0 错误、0 警告）
dotnet test YueScriptSharp.sln --verbosity minimal

# 2. 若修改了 native/ 或 xmake.lua，必须同步验证原生动态库构建
xmake f -m release -y; if ($LASTEXITCODE -eq 0) { xmake }
```

- 不得跳过失败测试或仅靠抑制警告掩盖 AOT/Trim/Roslyn 分析器问题。
- 如需特定开发流程与设计规范，请优先加载 `.agents/skills/yuescriptsharp-dev/SKILL.md` 与 `.agents/skills/modern-dotnet10-design/SKILL.md`。
