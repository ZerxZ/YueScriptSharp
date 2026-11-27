---
name: modern-dotnet10-design
description: >-
  Modern .NET 10 and C# 14 library architecture and high-performance API design guide.
  Use this skill when designing new public APIs, refactoring hot paths for zero allocation
  and NativeAOT compatibility, adopting C# 14 features (extension members, field keyword,
  first-class Span conversions), or reviewing library ergonomics in YueScriptSharp.
---

# Modern .NET 10 / C# 14 Library Design Skill

Use this skill when designing or refactoring .NET libraries in this workspace to follow modern .NET 10, C# 14, and NativeAOT best practices.

For full examples and rationale tailored to `YueScriptSharp`, read [docs/MODERN_DOTNET10_DESIGN.md](../../../docs/MODERN_DOTNET10_DESIGN.md).

## 1. API Design Principles

1. **Zero-Boxing Value Primitives**:
   - Represent cross-language values as a compact `readonly struct` tagged union (`YueValue`, ≤ 24 bytes) with `default` equal to `Nil`.
   - Use JIT-folded `typeof(T) == typeof(...)` + `Unsafe.As<TSource, T>` inside `TryRead<T>` / `Read<T>` so primitive reads emit zero boxing.
2. **UTF-8 & Span-First Overloads**:
   - Pair `ReadOnlySpan<char>` APIs with `ReadOnlySpan<byte>` (UTF-8) and `IBufferWriter<byte>` overloads for zero-copy compiler and interop pipelines.
   - Prefer `params ReadOnlySpan<T>` (C# 13+) over `params object?[]` for variadic calls; use `[OverloadResolutionPriority(1)]` to steer overload resolution when legacy overloads coexist.
   - Use `Dictionary<string, T>.GetAlternateLookup<ReadOnlySpan<char>>()` (.NET 9/10) to avoid allocating strings during lookups.
3. **C# 14 Ergonomics**:
   - Use `extension(T receiver) { ... }` blocks for clean extension properties, methods, and static extension factories on decoupled backend packages.
   - Use the `field` contextual keyword for validated/lazy-normalized properties without verbose private backing fields.
   - Leverage C# 14 first-class implicit `Span<T>` / `ReadOnlySpan<T>` conversions to remove noisy `.AsSpan()` calls.
4. **JIT-Friendly `ref struct` & Struct Lifetimes**:
   - Use `readonly ref struct` for stack-scoped call contexts and stack-top guards (`using (Stack.Snapshot())`), taking advantage of .NET 10 GC write-barrier elision and physical struct promotion.
   - Pair disposable return-view structs (`YueResults : IDisposable`) with a Roslyn analyzer warning when undisposed.
5. **Concurrency & NativeAOT**:
   - Prefer `System.Threading.Lock` (.NET 9/10) over `lock (new object())`.
   - Maintain `<IsAotCompatible>true</IsAotCompatible>` and `<IsTrimmable>true</IsTrimmable>`.
   - Replace runtime reflection and `Delegate.DynamicInvoke` with `IIncrementalGenerator` + `[ModuleInitializer]` registration into static generic caches (`Cache<T>.Instance`) and UTF-8 `ReadOnlySpan<byte>` (`"member"u8`) dispatch.
   - Use `[LibraryImport]` + `stackalloc byte[256]` (falling back to `ArrayPool<byte>.Shared`) for C interop; never `Marshal.AllocHGlobal` on hot paths.

## 2. Design Review Procedure

When asked to design or review an API:
1. Check whether the public surface cleanly separates **stateless compilation**, **core runtime abstractions**, and **pluggable VM backends**.
2. Audit every hot-path signature for hidden allocations (`object?[]`, `string` transcoding, closure captures, `DynamicInvoke`, unpooled `Task` on sync paths).
3. Verify sync-fast-path `ValueTask` semantics (`IsCompletedSuccessfully`) and `CancellationToken` propagation for all async script operations.
4. Verify sandboxing defaults to **capability opt-in** (deny-by-default) with explicit resource bounds (memory, instructions, call depth).
5. Cross-check against reference patterns in `.external/` (`Laylua`, `Lua-CSharp`, `NuLua`, `ChibiRuby`, `luau-dotnet`) when designing interop, marshaling, or lifetime safety mechanisms.
