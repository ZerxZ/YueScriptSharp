using YueScriptSharp.Compilation;

namespace YueScriptSharp.Runtime;

/// <summary>
/// Runtime-agnostic contract for plugging any Lua VM backend (such as NLua, Lua-CSharp,
/// Laylua, NuLua, or MoonSharp) into <see cref="YueEngine"/>.
/// </summary>
public interface IYueLuaBackend : IDisposable
{
    /// <summary>Human-readable backend identifier (e.g. "NLua", "Lua-CSharp", "Laylua", "NuLua").</summary>
    string BackendName { get; }

    /// <summary>Default Lua version targeted by this backend (e.g. "5.4", "5.2", "5.1").</summary>
    string TargetLuaVersion { get; }

    /// <summary>Indicates whether this backend instance was created with sandboxing enabled.</summary>
    bool IsSandboxed { get; }

    /// <summary>Gets the <see cref="IYueBinder"/> used to bind source-generated <see cref="IYueExportable"/> types.</summary>
    IYueBinder Binder { get; }

    /// <summary>Executes compiled Lua source code and returns results (wrapping Lua tables as <see cref="YueObject"/>).</summary>
    object?[] ExecuteLua(string luaCode, string chunkName);

    /// <summary>Reads a global variable from the Lua environment.</summary>
    object? GetGlobal(string name);

    /// <summary>Writes a global variable into the Lua environment.</summary>
    void SetGlobal(string name, object? value);

    /// <summary>Installs a resolver invoked when Lua scripts call <c>require("mod")</c> for <c>.yue</c> modules.</summary>
    void RegisterModuleResolver(Func<string, (string? LuaCode, string ChunkOrError)> resolver);

    /// <summary>Optional hook redirecting Lua <c>print(...)</c> output to a host callback.</summary>
    void SetPrintHandler(Action<string>? printHandler);

    /// <summary>
    /// Converts a backend-specific runtime exception into a source-mapped <see cref="YueRuntimeException"/>,
    /// or returns <c>null</c> if the exception is not a Lua runtime error from this backend.
    /// </summary>
    YueRuntimeException? TryTranslateException(Exception exception, YueSourceMap sourceMap, string chunkName);
}
