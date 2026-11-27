using System.Globalization;
using System.Text;
using YueScriptSharp.Compilation;

namespace YueScriptSharp.Runtime;

/// <summary>
/// Backend-agnostic high-level C# embedding engine for YueScript.
/// Pair with any <see cref="IYueLuaBackend"/> implementation (NLua, Lua-CSharp, Laylua, NuLua, etc.).
/// </summary>
public sealed class YueEngine : IDisposable
{
    private readonly List<string> _searchPaths = [];
    private readonly Dictionary<string, YueSourceMap> _moduleSourceMaps = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public YueEngine(
        IYueLuaBackend backend,
        YueCompiler? compiler = null,
        YueCompileOptions? defaultCompileOptions = null)
    {
        Backend = backend ?? throw new ArgumentNullException(nameof(backend));
        Compiler = compiler ?? new YueCompiler();
        DefaultCompileOptions = defaultCompileOptions ?? new YueCompileOptions
        {
            TargetLuaVersion = string.IsNullOrWhiteSpace(backend.TargetLuaVersion) ? "5.4" : backend.TargetLuaVersion
        };
        EventBus = new YueEventBus();

        Backend.RegisterModuleResolver(ResolveYueModule);
    }

    /// <summary>
    /// Fluent factory inspired by ChibiRuby <c>MRubyState.Create(cfg =&gt; ...)</c>.
    /// </summary>
    public static YueEngine Create(
        IYueLuaBackend backend,
        Action<YueEngine>? configure = null,
        YueCompiler? compiler = null,
        YueCompileOptions? defaultCompileOptions = null)
    {
        var engine = new YueEngine(backend, compiler, defaultCompileOptions);
        configure?.Invoke(engine);
        return engine;
    }

    public IYueLuaBackend Backend { get; }
    public YueCompiler Compiler { get; }
    public YueCompileOptions DefaultCompileOptions { get; }
    public YueEventBus EventBus { get; }
    public bool IsSandboxed => Backend.IsSandboxed;

    /// <summary>
    /// Gets or sets a global variable inside the active Lua backend.
    /// </summary>
    public object? this[string globalName]
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentException.ThrowIfNullOrWhiteSpace(globalName);
            return Backend.GetGlobal(globalName);
        }
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentException.ThrowIfNullOrWhiteSpace(globalName);
            Backend.SetGlobal(globalName, value);
        }
    }

    /// <summary>
    /// Reads and converts a global variable to <typeparamref name="T"/>.
    /// </summary>
    public T? GetGlobal<T>(string name)
    {
        object? raw = this[name];
        return ConvertReturnValue<T>(raw);
    }

    /// <summary>
    /// Retrieves a global Lua table wrapped as a disposable <see cref="YueObject"/>, or <c>null</c> if absent.
    /// </summary>
    public YueObject? GetGlobalObject(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Backend.GetGlobal(name) as YueObject;
    }

    /// <summary>
    /// Adds a directory to search when Lua <c>require("mod")</c> resolves <c>.yue</c> modules.
    /// </summary>
    public YueEngine AddSearchPath(string directoryPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        string fullPath = Path.GetFullPath(directoryPath);
        if (!_searchPaths.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
        {
            _searchPaths.Add(fullPath);
        }

        return this;
    }

    /// <summary>
    /// Redirects Lua <c>print(...)</c> output to a custom C# handler (useful for logging, UI consoles, and CLI).
    /// </summary>
    public YueEngine SetPrintHandler(Action<string>? printHandler)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Backend.SetPrintHandler(printHandler);
        return this;
    }

    /// <summary>
    /// Binds a source-generated <see cref="IYueExportable"/> instance into the active Lua backend
    /// and registers any <see cref="IYueHookable"/> hooks into <see cref="EventBus"/>.
    /// </summary>
    public YueEngine RegisterExport(IYueExportable exportable)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(exportable);

        exportable.BindTo(Backend.Binder);
        if (exportable is IYueHookable hookable)
        {
            hookable.BindHooks(EventBus);
        }

        return this;
    }

    /// <summary>
    /// Opt-in safe <c>Json</c> standard module (<c>Json.encode</c>, <c>Json.is_valid</c>),
    /// inspired by ChibiRuby's opt-in <c>DefineJson()</c>.
    /// </summary>
    public YueEngine UseJson() => RegisterExport(YueJsonModule.Instance);

    /// <summary>
    /// Compiles and executes UTF-8 YueScript bytes (supports C# <c>"""..."""u8</c> literals).
    /// </summary>
    public void ExecuteYue(ReadOnlySpan<byte> yueSourceUtf8, string? chunkName = null, YueCompileOptions? options = null)
        => ExecuteYue(Encoding.UTF8.GetString(yueSourceUtf8), chunkName, options);

    /// <summary>
    /// Compiles and evaluates UTF-8 YueScript bytes (supports C# <c>"""..."""u8</c> literals) into <see cref="YueValue"/>.
    /// </summary>
    public YueValue EvaluateValue(ReadOnlySpan<byte> yueSourceUtf8, string? chunkName = null, YueCompileOptions? options = null)
        => EvaluateValue(Encoding.UTF8.GetString(yueSourceUtf8), chunkName, options);

    /// <summary>
    /// Compiles and evaluates YueScript source into a zero-boxing <see cref="YueValue"/>.
    /// </summary>
    public YueValue EvaluateValue(string yueSource, string? chunkName = null, YueCompileOptions? options = null)
    {
        object?[] results = DoYueString(yueSource, chunkName, options);
        for (int i = 1; i < results.Length; i++)
        {
            if (results[i] is IDisposable extra)
            {
                extra.Dispose();
            }
        }

        return results.Length > 0 ? YueValue.FromObject(results[0]) : YueValue.Nil;
    }

    /// <summary>
    /// Executes a pre-compiled <see cref="YueCompiledScript"/> without invoking the native YueScript compiler at runtime.
    /// </summary>
    public object?[] Execute(YueCompiledScript script)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(script);

        try
        {
            return Backend.ExecuteLua(script.LuaCode, script.ChunkName);
        }
        catch (Exception ex)
        {
            YueRuntimeException? mapped = Backend.TryTranslateException(ex, script.SourceMap, script.ChunkName);
            if (mapped is not null)
            {
                throw mapped;
            }

            throw;
        }
    }

    /// <summary>
    /// Evaluates a pre-compiled <see cref="YueCompiledScript"/> into a <see cref="YueValue"/> without native compilation.
    /// </summary>
    public YueValue EvaluateValue(YueCompiledScript script)
    {
        object?[] results = Execute(script);
        for (int i = 1; i < results.Length; i++)
        {
            if (results[i] is IDisposable extra)
            {
                extra.Dispose();
            }
        }

        return results.Length > 0 ? YueValue.FromObject(results[0]) : YueValue.Nil;
    }

    /// <summary>
    /// Evaluates a pre-compiled <see cref="YueCompiledScript"/> into a strongly-typed <see cref="IYueTableModel{TSelf}"/>.
    /// </summary>
    public T EvaluateTable<T>(YueCompiledScript script)
        where T : IYueTableModel<T>
    {
        object?[] results = Execute(script);
        using var table = results.Length > 0 ? results[0] as YueObject : null;
        if (table is null)
        {
            throw new InvalidOperationException(
                $"Pre-compiled script '{script.ChunkName}' returned nil instead of a table for '{typeof(T).Name}'.");
        }

        return T.FromTable(table);
    }

    /// <summary>
    /// Compiles and executes YueScript source code, discarding return values.
    /// </summary>
    public void ExecuteYue(
        string yueSource,
        string? chunkName = null,
        YueCompileOptions? options = null)
    {
        object?[] results = DoYueString(yueSource, chunkName, options);
        foreach (object? item in results)
        {
            if (item is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    /// <summary>
    /// Compiles and executes YueScript source code, returning the primary result converted to <typeparamref name="T"/>.
    /// </summary>
    public T? EvaluateYue<T>(
        string yueSource,
        string? chunkName = null,
        YueCompileOptions? options = null)
    {
        object?[] results = DoYueString(yueSource, chunkName, options);
        if (results.Length == 0)
        {
            return default;
        }

        // Dispose any extra unused YueObject handles when caller only asks for the primary result.
        for (int i = 1; i < results.Length; i++)
        {
            if (results[i] is IDisposable extra)
            {
                extra.Dispose();
            }
        }

        return ConvertReturnValue<T>(results[0]);
    }

    /// <summary>
    /// Compiles and executes a YueScript chunk returning a Lua table, deserializes it into
    /// <typeparamref name="T"/> via its source-generated <see cref="IYueTableModel{TSelf}"/> implementation,
    /// and disposes the temporary <see cref="YueObject"/> handle automatically.
    /// </summary>
    public T EvaluateTable<T>(
        string yueSource,
        string? chunkName = null,
        YueCompileOptions? options = null)
        where T : IYueTableModel<T>
    {
        using YueObject? table = EvaluateYue<YueObject>(yueSource, chunkName, options);
        if (table is null)
        {
            throw new InvalidOperationException(
                $"YueScript chunk '{chunkName ?? "chunk.yue"}' returned nil instead of a table for '{typeof(T).Name}'.");
        }

        return T.FromTable(table);
    }

    /// <summary>
    /// Compiles YueScript source code and executes the resulting Lua chunk via <see cref="Backend"/>,
    /// translating runtime Lua errors back to <c>.yue</c> line numbers.
    /// </summary>
    public object?[] DoYueString(
        string yueSource,
        string? chunkName = null,
        YueCompileOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(yueSource);

        string effectiveName = string.IsNullOrWhiteSpace(chunkName) ? "chunk.yue" : chunkName;
        YueCompileOptions effectiveOptions = options ?? DefaultCompileOptions;

        if (!Compiler.TryCompile(yueSource, out YueCompileResult compileResult, effectiveOptions))
        {
            throw new YueCompileException(
                compileResult.ErrorMessage ?? "YueScript compilation failed.",
                compileResult.ErrorLine,
                compileResult.ErrorColumn,
                effectiveName);
        }

        string luaCode = compileResult.LuaCode ?? string.Empty;
        try
        {
            return Backend.ExecuteLua(luaCode, effectiveName);
        }
        catch (Exception ex)
        {
            YueRuntimeException? mapped = Backend.TryTranslateException(ex, compileResult.SourceMap, effectiveName);
            if (mapped is not null)
            {
                throw mapped;
            }

            throw;
        }
    }

    /// <summary>
    /// Reads, compiles, and executes a <c>.yue</c> script file.
    /// </summary>
    public object?[] DoYueFile(string filePath, YueCompileOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string fullPath = Path.GetFullPath(filePath);
        string source = File.ReadAllText(fullPath, Encoding.UTF8);
        return DoYueString(source, fullPath, options);
    }

    /// <summary>
    /// Executes raw Lua code directly via <see cref="Backend"/>.
    /// </summary>
    public object?[] DoLuaString(string luaCode, string? chunkName = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(luaCode);
        return Backend.ExecuteLua(luaCode, chunkName ?? "chunk");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Backend.Dispose();
    }

    private (string? LuaCode, string ChunkOrError) ResolveYueModule(string moduleName)
    {
        string relative = moduleName.Replace('.', Path.DirectorySeparatorChar);
        var tried = new List<string>();

        foreach (string root in _searchPaths)
        {
            string direct = Path.Combine(root, relative + ".yue");
            string init = Path.Combine(root, relative, "init.yue");

            foreach (string candidate in new[] { direct, init })
            {
                tried.Add(candidate);
                if (!File.Exists(candidate))
                {
                    continue;
                }

                string source = File.ReadAllText(candidate, Encoding.UTF8);
                if (!Compiler.TryCompile(source, out YueCompileResult result, DefaultCompileOptions))
                {
                    throw new YueCompileException(
                        result.ErrorMessage ?? "Failed to compile required YueScript module.",
                        result.ErrorLine,
                        result.ErrorColumn,
                        candidate);
                }

                _moduleSourceMaps[candidate] = result.SourceMap;
                return (result.LuaCode ?? string.Empty, "@" + candidate);
            }
        }

        string details = tried.Count == 0
            ? "\n\tno YueScript search paths configured"
            : string.Concat(tried.Select(p => $"\n\tno yue file '{p}'"));
        return (null, details);
    }

    private static T? ConvertReturnValue<T>(object? raw)
    {
        if (raw is null)
        {
            return default;
        }

        if (raw is T direct)
        {
            return direct;
        }

        Type targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (targetType.IsEnum)
        {
            if (raw is string str)
            {
                return (T)Enum.Parse(targetType, str, ignoreCase: true);
            }

            object underlying = Convert.ChangeType(raw, Enum.GetUnderlyingType(targetType), CultureInfo.InvariantCulture);
            return (T)Enum.ToObject(targetType, underlying);
        }

        if (raw is IConvertible && typeof(IConvertible).IsAssignableFrom(targetType))
        {
            return (T)Convert.ChangeType(raw, targetType, CultureInfo.InvariantCulture);
        }

        throw new InvalidCastException($"Cannot convert script result of type '{raw.GetType().FullName}' to '{typeof(T).FullName}'.");
    }
}
