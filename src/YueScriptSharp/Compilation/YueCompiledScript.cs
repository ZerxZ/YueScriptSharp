using System.Text;

namespace YueScriptSharp.Compilation;

/// <summary>
/// Pre-compiled, reusable YueScript unit (inspired by ChibiRuby <c>Irep</c> / embedded bytecode assets).
/// Can be generated ahead of time via <c>yuesharp compile --format csharp</c> and executed in production
/// with zero runtime dependency on <c>yuescript_capi.dll</c> while preserving full <c>.yue</c> line mapping.
/// </summary>
public sealed class YueCompiledScript
{
    private string? _luaCode;
    private YueSourceMap? _sourceMap;

    private YueCompiledScript(string chunkName, ReadOnlyMemory<byte> luaUtf8, string? luaCode, YueSourceMap? sourceMap)
    {
        ChunkName = string.IsNullOrWhiteSpace(chunkName) ? "chunk.yue" : chunkName;
        LuaUtf8 = luaUtf8;
        _luaCode = luaCode;
        _sourceMap = sourceMap;
    }

    public string ChunkName { get; }

    /// <summary>UTF-8 encoded Lua output produced by compiling YueScript.</summary>
    public ReadOnlyMemory<byte> LuaUtf8 { get; }

    /// <summary>Decoded Lua source code (cached lazily).</summary>
    public string LuaCode => _luaCode ??= Encoding.UTF8.GetString(LuaUtf8.Span);

    /// <summary>Line-number mapping back to original <c>.yue</c> lines (parsed lazily).</summary>
    public YueSourceMap SourceMap => _sourceMap ??= YueSourceMapper.Parse(LuaCode);

    public static YueCompiledScript FromLuaUtf8(ReadOnlySpan<byte> luaUtf8, string chunkName = "chunk.yue")
    {
        return new YueCompiledScript(chunkName, luaUtf8.ToArray(), null, null);
    }

    public static YueCompiledScript FromLua(string luaCode, string chunkName = "chunk.yue", YueSourceMap? sourceMap = null)
    {
        ArgumentNullException.ThrowIfNull(luaCode);
        return new YueCompiledScript(chunkName, Encoding.UTF8.GetBytes(luaCode), luaCode, sourceMap);
    }
}
