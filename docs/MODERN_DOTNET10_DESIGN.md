# 现代 .NET 10 / C# 14 库设计深度学习指南

> 本文档面向 `YueScriptSharp` 的下一代（v2.0）演进，系统梳理 **.NET 8 → .NET 9 → .NET 10** 与 **C# 12 → C# 13 → C# 14** 中对高性能脚本引擎、零反射源生成器、跨语言互操作与 NativeAOT SDK 最具价值的设计模式与语言特性，并给出可直接落地的代码范式。

---

## 1. 现代 .NET 10 库设计的五大核心支柱

1. **Zero-Allocation Hot Paths（热路径零分配）**：用 `Span<T>` / `ReadOnlySpan<byte>`（UTF-8）、`IBufferWriter<byte>`、`ArrayPool<T>`、`GetAlternateLookup` 与栈值类型替代 `string` / `byte[]` / `object[]` 装箱。
2. **AOT & Trimming First（编译期静态化）**：全面启用 `<IsAotCompatible>true</IsAotCompatible>`、`<IsTrimmable>true</IsTrimmable>`；以 `[LibraryImport]`、`IIncrementalGenerator`、`[ModuleInitializer]` 静态注册与 `Unsafe.As` 泛型特化彻底消除运行时反射与 `DynamicInvoke`。
3. **JIT-Aware Data Layout（面向 JIT 的数据布局）**：利用 .NET 10 的逃逸分析（`ref struct` 写屏障消除）、结构体物理提升（Physical Promotion）与 `readonly struct` 标签联合体设计。
4. **Ergonomic Yet Predictable APIs（符合直觉且可控的 API）**：利用 C# 14 扩展成员、`field` 关键字、隐式 `Span<T>` 转换、`params ReadOnlySpan<T>`、`[OverloadResolutionPriority]` 兼顾简洁调用与极致性能。
5. **Explicit Ownership & Safety（显式所有权与并发安全）**：使用 `System.Threading.Lock`、`IDisposable` 值视图 + Roslyn 泄漏分析器、能力白名单沙箱与协作式 `CancellationToken`。

---

## 2. C# 14 & .NET 10 关键新特性与在 YueScriptSharp 中的落地

### 2.1 C# 14 扩展成员（Extension Members：`extension(...)`）

C# 14 允许在一个 `extension` 块中同时定义**扩展方法、扩展属性与静态扩展成员**，非常适合分离“核心最小契约 (`IYueRuntime`)”与“高层语法糖”：

```csharp
public static class YueValueExtensions
{
    extension(YueValue value)
    {
        // 扩展属性：替代旧式 IsNil(value) 静态方法
        public bool IsNil => value.Type == YueValueType.Nil;
        public bool IsTruthy => !value.IsNil && (value.Type != YueValueType.Boolean || value.Read<bool>());

        // 扩展方法
        public T? As<T>() => value.TryRead<T>(out var result) ? result : default;
    }

    extension(YueEngine)
    {
        // 静态扩展属性/工厂（可选用于后端包扩展，如 YueEngine.CreateLuaCSharp()）
        public static YueSandboxOptions StrictSandbox => new()
        {
            AllowedLibraries = YueLibraries.SafeDefault,
            MaxMemoryBytes = 8 * 1024 * 1024,
            MaxInstructions = 500_000
        };
    }
}
```

> **设计价值**：各后端包（`Backend.LuaCSharp`、`Backend.Laylua`、`Backend.NuLua`）可以通过扩展静态成员直接向 `YueEngine` 注入强类型工厂与能力属性，而无需污染核心库依赖。

---

### 2.2 C# 14 `field` 关键字（半自动属性）

无需手写私有 `_backingField`，直接在 `get`/`set` 中校验参数、规范化路径或触发缓存失效：

```csharp
public sealed class YueNativeConfig
{
    public string? ExplicitLibraryPath
    {
        get => field;
        set => field = string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
    }

    public int MaxCacheEntries
    {
        get => field;
        init => field = value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value));
    } = 512;
}
```

---

### 2.3 C# 14 隐式 `Span<T>` / `ReadOnlySpan<T>` 转换 + `params ReadOnlySpan<T>`

- **C# 13 `params ReadOnlySpan<T>`**：调用 `obj.Invoke("attack", 10, "fire")` 时，编译器直接在栈上构造 `ReadOnlySpan<YueValue>`，**零堆数组分配**。
- **C# 14 一等 `Span<T>` 隐式转换**：`T[]` 与 `Span<T>` / `ReadOnlySpan<T>` 在泛型推断、扩展接收者与重载解析中更自然地参与隐式转换，减少 `.AsSpan()` 噪音。

```csharp
public YueResults Invoke(ReadOnlySpan<byte> utf8MethodName, params ReadOnlySpan<YueValue> args);

// 调用侧零数组分配：
using var res = hero.Invoke("deal_damage"u8, 25, "fire");
```

---

### 2.4 C# 13 `allows ref struct` 与 .NET 9/10 `Dictionary.GetAlternateLookup<TAlternateKey>`

在脚本宿主中，最常见的高频分配来源是：**拿到原生 UTF-8 / `ReadOnlySpan<char>` 标识符，却必须 `new string(...)` 才能查 `Dictionary<string, T>`**。

结合 `allows ref struct` 反约束与 `GetAlternateLookup` 可彻底消除该分配：

```csharp
private readonly Dictionary<string, BoundAccessor> _accessors = new(StringComparer.Ordinal);

public bool TryGetAccessor(ReadOnlySpan<char> memberName, [NotNullWhen(true)] out BoundAccessor? accessor)
{
    var lookup = _accessors.GetAlternateLookup<ReadOnlySpan<char>>();
    return lookup.TryGetValue(memberName, out accessor);
}
```

> **延伸技巧**：对于已知编译期成员列表的 `[YueExport]` 类型，源生成器甚至不需要字典——直接发射 `utf8Key.SequenceEqual("max_hp"u8)`（由 JIT 编译为单条 64-bit 寄存器比较指令），速度比哈希表更快且 0 分配。

---

### 2.5 .NET 10 JIT 逃逸分析与 `ref struct` 写屏障消除

.NET 10 运行时对结构体与 `ref struct` 的两项底层优化直接利好脚本 VM / 绑定层：

1. **GC 写屏障消除（Write Barrier Elision）**：JIT 可证明 `ref struct` 绝不会逃逸到托管堆，因此向 `ref struct` 内部的引用字段（如 `YueCallContext` 中的 `YueEngine` 或 `string`）写入时完全跳过 GC 卡表（Card Table）写屏障。
2. **结构体物理提升（Physical Promotion）与栈分配逃逸分析**：小型 `readonly struct`（如 `YueValue`、`YueResults`、`YueStackGuard`）的字段可直接提升至 CPU 寄存器；未逃逸的短生命周期数组/委托也能被 .NET 10 JIT 栈分配。

**实践准则**：
- 执行上下文（`YueCallContext`）、栈水位守卫（`YueStackSnapshot`）尽量设计为 `readonly ref struct`（仅当需跨 `await` 时提供 `ReadOnlyMemory<YueValue>` 副本）。
- 热路径值联合体（`YueValue`）保持 `readonly struct` + 紧凑布局（≤ 24 字节），并配合 `typeof(T) == typeof(...)` + `Unsafe.As` 让 JIT 在内联时折叠掉全部类型分支。

---

### 2.6 `System.Threading.Lock`（替代 `lock (new object())`）

.NET 9/10 引入专用同步原语 `System.Threading.Lock`，编译为 `Lock.EnterScope()` 模式，性能更高、语义更明确且避免误锁任意对象：

```csharp
// 现代 .NET 9/10 写法（推荐替代 private readonly object _gate = new();）
private readonly Lock _gate = new();

public void Clear()
{
    lock (_gate)
    {
        _subscriptions.Clear();
    }
}
```

> 若项目同时多目标 `net8.0;net10.0`，可用 `#if NET9_0_OR_GREATER` 切换 `Lock` 与 `object`，或当仅面向 `net10.0` 时直接使用 `Lock`。

---

### 2.7 `[OverloadResolutionPriority]` 与 `[Experimental]` 演进控制

- **`[OverloadResolutionPriority(int)]`**：当同时提供旧签名 `DoYue(string)` 与高性能新签名 `DoYue(ReadOnlySpan<char>)` 或 `params ReadOnlySpan<YueValue>` 与 `params object?[]` 时，使用 `[OverloadResolutionPriority(1)]` 引导编译器默认选中零分配重载，同时保持源码与二进制向后兼容。
- **`[Experimental("YUEEXP001")]`**：标记尚在演进期的实验性 API（如新的多后端扩展接口或协程调度器），让使用者在充分知情下启用。

---

### 2.8 `SearchValues<T>` 与 `[GeneratedRegex]` 加速解析

- `YueSourceMapper` 已使用 `[GeneratedRegex]`（编译期生成状态机，AOT 友好）。
- 在通配符匹配（`YueEventBus`）、标识符校验与行号扫描等场景中，优先使用 `SearchValues<char>` / `SearchValues<byte>` / `SearchValues<string>`（.NET 9/10 SIMD 向量化加速）替代手工循环或运行时 `new Regex(...)`。

---

### 2.9 现代 P/Invoke 与 NativeAOT 黄金法则

| 传统写法（避免） | 现代 .NET 10 写法（推荐） | 收益 |
| :--- | :--- | :--- |
| `[DllImport("...")]` | `[LibraryImport("...", StringMarshalling = StringMarshalling.Utf8)]` | 编译期生成封送代码，零运行时 Stub 与 AOT 友好 |
| `Marshal.AllocHGlobal` 传递短 C 字符串 | `stackalloc byte[256]` + `ArrayPool<byte>.Shared` 回退 | 避免高频原生堆分配与碎片 |
| 返回 `string` 接收静态 `const char*` | 返回 `nint` + `Marshal.PtrToStringUTF8(ptr)` | 避免错误调用 `CoTaskMemFree` 导致崩溃 |
| 每委托生成一个 `Marshal.GetFunctionPointerForDelegate` | 单静态 `delegate* unmanaged[Cdecl]` trampoline + `GCHandle` upvalue | 零动态代码生成、100% NativeAOT/IL2CPP 兼容 |
| 运行时 `Type.GetMethods()` / `Delegate.DynamicInvoke` | `IIncrementalGenerator` + `[ModuleInitializer]` + `Cache<T>` 静态泛型表 | O(1) 分发、支持完全裁剪（Trimming） |

---

## 3. 多目标框架策略（最低要求 `.NET 8.0` LTS）

本项目已确立 **`.NET 8.0` (LTS) 为最低运行要求**，并同步面向 `.NET 9.0` 与 `.NET 10.0` (LTS) 释放最新运行时红利：

- **运行时库目标框架**：`TargetFrameworks` 为 `net8.0;net9.0;net10.0`，统一开启 `<LangVersion>14</LangVersion>`。
  - 语言层纯编译器特性（如 C# 14 `field`、`extension(...)`、集合表达式、UTF-8 字面量 `"..."u8`、`params ReadOnlySpan<T>`）在 `net8.0` 上同样可用。
  - `.NET 9/10` 新增运行时 API（如 `System.Threading.Lock`、`Dictionary.GetAlternateLookup<ReadOnlySpan<char>>`、`SearchValues<string>`）通过 `#if NET9_0_OR_GREATER` 条件编译启用，`net8.0` 回退至等效安全实现。
- **测试矩阵**：`YueScriptSharp.Tests` 同时针对 `net8.0;net10.0` 双 LTS 目标运行全量测试，确保最低支持版本与最新 LTS 均零回归。
- **源生成器特别提醒**：`YueScriptSharp.Generators` 虽然目标框架必须是 `netstandard2.0`，但 `<LangVersion>latest</LangVersion>` 允许在生成器源码中使用最新 C# 语法，同时对生成代码保持与 `.NET 8.0+` 宿主完全兼容。

---

## 4. 学习与实践检查清单（Code Review Checklist）

每次新增或重构 `YueScriptSharp` 公共 API 时，按以下清单逐项核对：

1. [ ] 热路径是否避免了 `object` 装箱、`params object[]` 与不必要的 `string` 分配？
2. [ ] 字符串/源码入口是否提供 `ReadOnlySpan<byte>`（UTF-8）与 `ReadOnlySpan<char>` 对偶重载？
3. [ ] 新增类型与方法是否零警告通过 `<IsAotCompatible>true</IsAotCompatible>` 与 `<IsTrimmable>true</IsTrimmable>`？
4. [ ] 源生成器增量管线是否严禁缓存 `ISymbol`/`SyntaxNode`，所有模型是否使用不可变 `record` + `EquatableArray<T>`？
5. [ ] 跨原生边界的错误路径是否确保不会让 `longjmp`/C++ 异常穿透托管栈帧，且所有原生堆内存都在 `finally` 中释放？
6. [ ] 任何需要手动 `Dispose()` 的栈视图或句柄类型是否文档化并配套 Roslyn 分析器检查？
7. [ ] 同步锁是否优先采用 `Lock`（.NET 9+），且终结器严禁直接访问非线程安全的原生 Lua 状态？
