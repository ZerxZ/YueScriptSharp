using System.Collections.Concurrent;
using YueScriptSharp.Native;

namespace YueScriptSharp.Compilation;

/// <summary>
/// Abstraction over the YueScript compiler backend, allowing native P/Invoke or custom test doubles.
/// </summary>
public interface IYueCompilerBackend
{
    YueCompileResult Compile(string yueSource, YueCompileOptions options);
    string GetVersion();
}

/// <summary>
/// Default compiler backend delegating to the native <c>yuescript_capi</c> library via P/Invoke.
/// </summary>
public sealed class NativeYueCompilerBackend : IYueCompilerBackend
{
    public static NativeYueCompilerBackend Instance { get; } = new();

    public YueCompileResult Compile(string yueSource, YueCompileOptions options)
    {
        ArgumentNullException.ThrowIfNull(yueSource);
        ArgumentNullException.ThrowIfNull(options);

        YueNativeCompileOutput native = YueNativeMethods.Compile(
            yueSource,
            options.TargetLuaVersion,
            options.ReserveLineNumber,
            options.ImplicitReturnRoot,
            options.LintGlobal,
            options.UseMacro);

        return new YueCompileResult(
            native.Success,
            native.LuaCode,
            native.ErrorMessage,
            native.ErrorLine,
            native.ErrorColumn);
    }

    public string GetVersion() => YueNativeMethods.GetVersion();
}

/// <summary>
/// High-level YueScript compiler with thread-safe content-hash caching.
/// </summary>
public sealed class YueCompiler
{
    private readonly IYueCompilerBackend _backend;
    private readonly ConcurrentDictionary<string, YueCompileResult> _cache = new(StringComparer.Ordinal);
    private readonly int _maxCacheEntries;
    private long _cacheHits;

    public YueCompiler(IYueCompilerBackend? backend = null, int maxCacheEntries = 512)
    {
        if (maxCacheEntries < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCacheEntries), "Cache capacity must be non-negative.");
        }

        _backend = backend ?? NativeYueCompilerBackend.Instance;
        _maxCacheEntries = maxCacheEntries;
    }

    /// <summary>Number of currently cached compilation entries.</summary>
    public int CacheCount => _cache.Count;

    /// <summary>Total number of cache hits served by this compiler instance.</summary>
    public long CacheHits => Interlocked.Read(ref _cacheHits);

    /// <summary>
    /// Compiles YueScript source code into Lua, throwing <see cref="YueCompileException"/> on error.
    /// </summary>
    public string Compile(string yueSource, YueCompileOptions? options = null, string? sourceName = null)
    {
        if (!TryCompile(yueSource, out YueCompileResult result, options))
        {
            throw new YueCompileException(
                result.ErrorMessage ?? "Unknown YueScript compilation error.",
                result.ErrorLine,
                result.ErrorColumn,
                sourceName);
        }

        return result.LuaCode ?? string.Empty;
    }

    /// <summary>
    /// Compiles UTF-8 YueScript bytes (such as C# <c>"""..."""u8</c> literals) into a reusable <see cref="YueCompiledScript"/>.
    /// </summary>
    public YueCompiledScript CompileToScript(
        ReadOnlySpan<byte> yueSourceUtf8,
        string? chunkName = null,
        YueCompileOptions? options = null)
    {
        string source = System.Text.Encoding.UTF8.GetString(yueSourceUtf8);
        return CompileToScript(source, chunkName, options);
    }

    /// <summary>
    /// Compiles YueScript source text into a reusable <see cref="YueCompiledScript"/> with pre-attached source map.
    /// </summary>
    public YueCompiledScript CompileToScript(
        string yueSource,
        string? chunkName = null,
        YueCompileOptions? options = null)
    {
        if (!TryCompile(yueSource, out YueCompileResult result, options))
        {
            throw new YueCompileException(
                result.ErrorMessage ?? "Unknown YueScript compilation error.",
                result.ErrorLine,
                result.ErrorColumn,
                chunkName);
        }

        return YueCompiledScript.FromLua(result.LuaCode ?? string.Empty, chunkName ?? "chunk.yue", result.SourceMap);
    }

    /// <summary>
    /// Attempts to compile YueScript source code into Lua, utilizing the content-hash cache when enabled.
    /// </summary>
    public bool TryCompile(string yueSource, out YueCompileResult result, YueCompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(yueSource);
        YueCompileOptions effectiveOptions = options ?? YueCompileOptions.Default;

        if (_maxCacheEntries == 0)
        {
            result = _backend.Compile(yueSource, effectiveOptions);
            return result.Success;
        }

        string key = effectiveOptions.ComputeCacheKey(yueSource);
        if (_cache.TryGetValue(key, out YueCompileResult? cached))
        {
            Interlocked.Increment(ref _cacheHits);
            result = cached;
            return cached.Success;
        }

        result = _backend.Compile(yueSource, effectiveOptions);

        // Cache successful compilations (avoid poisoning cache with transient or malformed drafts).
        if (result.Success)
        {
            if (_cache.Count >= _maxCacheEntries)
            {
                _cache.Clear();
            }

            _cache[key] = result;
        }

        return result.Success;
    }

    /// <summary>Clears all cached compilation results.</summary>
    public void ClearCache() => _cache.Clear();

    /// <summary>Gets the underlying YueScript compiler version string.</summary>
    public string GetVersion() => _backend.GetVersion();
}
