using NLua;
using YueScriptSharp.Compilation;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.NLua;

/// <summary>
/// NLua-backed convenience facade over <see cref="YueEngine"/> and <see cref="NLuaBackend"/>.
/// For backend-agnostic C# embedding (swappable with Lua-CSharp, Laylua, NuLua, etc.),
/// prefer <see cref="YueEngine"/> with any <see cref="IYueLuaBackend"/>.
/// </summary>
public sealed class YueLuaEngine : IDisposable
{
    private readonly NLuaBackend _backend;

    public YueLuaEngine(
        YueCompiler? compiler = null,
        YueCompileOptions? defaultCompileOptions = null,
        bool sandboxed = false)
    {
        _backend = new NLuaBackend(sandboxed);
        Engine = new YueEngine(_backend, compiler, defaultCompileOptions);
    }

    public YueEngine Engine { get; }
    public Lua Lua => _backend.Lua;
    public YueCompiler Compiler => Engine.Compiler;
    public YueCompileOptions DefaultCompileOptions => Engine.DefaultCompileOptions;
    public YueEventBus EventBus => Engine.EventBus;
    public NLuaBinder Binder => _backend.NLuaBinder;
    public bool IsSandboxed => _backend.IsSandboxed;

    /// <summary>
    /// Creates a sandboxed <see cref="YueLuaEngine"/> with dangerous globals
    /// (<c>os</c>, <c>io</c>, <c>debug</c>, <c>dofile</c>, <c>loadfile</c>, <c>package.loadlib</c>, C searchers) removed.
    /// </summary>
    public static YueLuaEngine CreateSandboxed(
        YueCompiler? compiler = null,
        YueCompileOptions? defaultCompileOptions = null)
    {
        return new YueLuaEngine(compiler, defaultCompileOptions, sandboxed: true);
    }

    public void AddSearchPath(string directoryPath) => Engine.AddSearchPath(directoryPath);

    public void RegisterExport(IYueExportable exportable) => Engine.RegisterExport(exportable);

    public void ExecuteYue(string yueSource, string? chunkName = null, YueCompileOptions? options = null)
        => Engine.ExecuteYue(yueSource, chunkName, options);

    public T? EvaluateYue<T>(string yueSource, string? chunkName = null, YueCompileOptions? options = null)
        => Engine.EvaluateYue<T>(yueSource, chunkName, options);

    public object?[] DoYueString(string yueSource, string? chunkName = null, YueCompileOptions? options = null)
        => Engine.DoYueString(yueSource, chunkName, options);

    public object?[] DoYueFile(string filePath, YueCompileOptions? options = null)
        => Engine.DoYueFile(filePath, options);

    public object?[] DoLuaString(string luaCode, string? chunkName = null)
        => Engine.DoLuaString(luaCode, chunkName);

    public YueObject? GetGlobalObject(string name) => Engine.GetGlobalObject(name);

    public void Dispose() => Engine.Dispose();
}
