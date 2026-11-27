# YueScriptSharp 文档规划 (Documentation Plan)

本文档定义 `YueScriptSharp` 仓库的文档体系、目录结构、受众分层、撰写规范与演进优先级，确保框架从 v0.1 到 v2.0 具备清晰的架构资产、开发者手册与 AI 协作上下文。

---

## 1. 文档受众与目标

| 受众 | 核心诉求 | 对应文档层 |
| :--- | :--- | :--- |
| **应用/游戏接入者** | 5 分钟跑通 `.yue` 脚本、宿主导出、沙箱与 LuaLS 智能提示 | `README.md`、`docs/guides/` |
| **框架贡献者 / 维护者** | 理解分层架构、C++ C ABI、增量源生成器、多后端适配与现代 .NET 10 规范 | `docs/architecture/`、`docs/MODERN_DOTNET10_DESIGN.md`、`docs/adr/` |
| **IDE / 工具链用户** | 配置 `.luarc.json`、自动生成 `---@meta`、排查 `YUE001`–`YUE006` 诊断 | `docs/diagnostics/`、`docs/guides/luals-integration.md` |
| **AI Coding Agent** | 遵守仓库铁律、零反射/AOT 约束、测试与构建工作流 | `AGENTS.md`、`.agents/skills/*/SKILL.md` |

---

## 2. 目标目录结构 (`docs/` & Agent 定制)

```text
YueScriptSharp/
├── README.md                                  # 项目总览、快速上手、构建命令与入口索引
├── AGENTS.md                                  # 仓库级 AI 协作规则（无 frontmatter，始终生效）
├── .agents/
│   └── skills/
│       ├── yuescriptsharp-dev/
│       │   └── SKILL.md                       # YueScriptSharp 开发、源生成器、原生构建与测试 Runbook
│       └── modern-dotnet10-design/
│           └── SKILL.md                       # 现代 .NET 10 / C# 14 零分配与 NativeAOT 库设计规范
└── docs/
    ├── DOCS_PLAN.md                           # 本文件：文档规划与维护规范
    ├── MODERN_DOTNET10_DESIGN.md              # 现代 .NET 10 / C# 14 架构与库设计深度学习指南
    ├── guides/                                # [P1] 面向使用者的实践指南
    │   ├── getting-started.md                 # 安装、xmake 编译原生库、第一个 .yue 脚本
    │   ├── host-export-and-hooks.md           # [YueExport]/[YueMember]/[YueHook] 与命名优先级
    │   ├── sandboxing-and-security.md         # 白名单沙箱、内存/指令配额、YuePlatform 虚拟化
    │   ├── async-and-coroutines.md            # ValueTask、CancellationToken 与 Lua 协程桥接
    │   ├── luals-integration.md               # LuaLS ---@meta 导出与 .luarc.json 最佳实践
    │   └── aot-and-precompilation.md          # NativeAOT 发布与离线预编译 .yue 管线
    ├── architecture/                          # [P1] 面向贡献者的架构蓝图
    │   ├── overview.md                        # 编译层 / 核心契约层 / 生成器 / 多后端分层总览
    │   ├── native-cabi.md                     # yuescript_capi 纯 C ABI、UTF-8 内存契约与 Split-RID 打包
    │   ├── source-generator-internals.md      # IIncrementalGenerator 管线、EquatableArray 与 UTF-8 分派
    │   ├── value-and-memory-model.md          # YueValue 零装箱联合体、身份缓存与终结器延迟释放队列
    │   └── backend-comparison.md              # NLua / Lua-CSharp / Laylua / NuLua 选型与适配对照
    ├── diagnostics/                           # [P2] 编译期诊断与修复参考
    │   ├── YUE001.md                          # 导出类型必须声明为 partial
    │   ├── YUE002.md                          # 最终 ScriptName 冲突与剔除策略
    │   └── YUE003-YUE006.md                   # 规划中：不支持泛型/封送类型/未释放 YueResults 检查
    └── adr/                                   # [P1/P2] 架构决策记录 (Architecture Decision Records)
        ├── 0001-decouple-compiler-from-lua-vm.md
        ├── 0002-zero-reflection-incremental-generator.md
        ├── 0003-yuevalue-unboxed-union-and-multi-backend.md
        └── 0004-capability-sandbox-over-blacklist.md
```

---

## 3. 建设优先级与里程碑

### P0（已完成 / 立即落地）
- [x] `README.md`：快速上手、目录结构、`xmake` 与 `.luarc.json` 配置。
- [x] `AGENTS.md`：仓库级架构铁律、构建/测试命令与代码约束。
- [x] `.agents/skills/yuescriptsharp-dev/SKILL.md`：面向本项目的增量开发与验证流程。
- [x] `.agents/skills/modern-dotnet10-design/SKILL.md`：.NET 10 / C# 14 现代库设计技能手册。
- [x] `docs/DOCS_PLAN.md`：文档架构规划。
- [x] `docs/MODERN_DOTNET10_DESIGN.md`：.NET 10 / C# 14 库设计深度学习文档。

### P1（随 v2.0 Phase 1–2 重构同步补齐）
- [ ] `docs/architecture/overview.md` 与 `docs/architecture/value-and-memory-model.md`（同步 `YueValue` / `IYueTypeHandler<T>` / `IYueRuntimeBackend` 落地）。
- [ ] `docs/guides/host-export-and-hooks.md` 与 `docs/guides/sandboxing-and-security.md`。
- [ ] `docs/adr/0001`–`0004`：记录关键架构权衡（如为什么不用 x64 汇编 trampoline 而用 C 保护包装、为什么采用 Split-RID NuGet 包）。

### P2（随 v2.0 Phase 3–4 与 NuGet 首个预览版发布补齐）
- [ ] `docs/guides/luals-integration.md`、`docs/guides/async-and-coroutines.md`、`docs/guides/aot-and-precompilation.md`。
- [ ] `docs/diagnostics/YUE001.md`–`YUE006.md`（并配置诊断 `helpLinkUri` 指向对应页面）。
- [ ] 引入 DocFX 或自动化 Markdown 校验，确保公共 API XML 注释与示例代码随 CI 编译通过。

---

## 4. 文档编写与维护规范

1. **代码即事实来源（Docs-as-Code）**：所有公共 API 变更（属性、特性参数、诊断 ID、MSBuild 属性）必须在同一 PR 中同步更新对应文档与 `AnalyzerReleases.Unshipped.md`。
2. **示例可编译原则**：指南中的 C# 示例必须与当前 `src/` 实际签名一致；核心用法优先在 `tests/YueScriptSharp.Tests/` 中存在对应测试覆盖。
3. **ADR 统一模板**：每篇 ADR 必须包含 `Status`、`Context`、`Decision`、`Consequences`、`Alternatives Considered` 五节，简明记录“为什么这么选”与“放弃了什么”。
4. **控制 `AGENTS.md` 与 `SKILL.md` 体积**：
   - `AGENTS.md` 始终加载，保持精炼高信噪比（控制在 10 KB 以内，严禁超过 24 KB 上限）。
   - 详尽参考材料放入 `docs/` 或 `.agents/skills/<name>/references/`，通过渐进式披露按需读取。
