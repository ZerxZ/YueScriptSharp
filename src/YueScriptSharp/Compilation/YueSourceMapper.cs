using System.Text.RegularExpressions;

namespace YueScriptSharp.Compilation;

/// <summary>
/// Holds the 1-based line-number map from generated Lua lines back to original <c>.yue</c> lines.
/// </summary>
public sealed class YueSourceMap
{
    public static YueSourceMap Empty { get; } = new(new Dictionary<int, int>());

    private readonly Dictionary<int, int> _luaToYueLine;

    public YueSourceMap(Dictionary<int, int> luaToYueLine)
    {
        _luaToYueLine = luaToYueLine;
    }

    public IReadOnlyDictionary<int, int> LineMappings => _luaToYueLine;

    public int Count => _luaToYueLine.Count;

    /// <summary>
    /// Maps a 1-based Lua line number to its corresponding 1-based YueScript line number.
    /// When <paramref name="allowNearestPreceding"/> is true, falls back to the nearest earlier mapped line.
    /// </summary>
    public bool TryMapLine(int luaLine, out int yueLine, bool allowNearestPreceding = true)
    {
        if (luaLine <= 0 || _luaToYueLine.Count == 0)
        {
            yueLine = 0;
            return false;
        }

        if (_luaToYueLine.TryGetValue(luaLine, out yueLine))
        {
            return true;
        }

        if (!allowNearestPreceding)
        {
            yueLine = 0;
            return false;
        }

        int bestLuaLine = -1;
        int bestYueLine = 0;
        foreach (var pair in _luaToYueLine)
        {
            if (pair.Key < luaLine && pair.Key > bestLuaLine)
            {
                bestLuaLine = pair.Key;
                bestYueLine = pair.Value;
            }
        }

        if (bestLuaLine > 0)
        {
            yueLine = bestYueLine;
            return true;
        }

        yueLine = 0;
        return false;
    }
}

/// <summary>
/// Parses YueScript's trailing <c>-- &lt;line&gt;</c> comments in generated Lua code and rewrites
/// Lua runtime errors and stack traces back to <c>.yue</c> line numbers.
/// </summary>
public static partial class YueSourceMapper
{
    [GeneratedRegex(@"--\s*(\d+)\s*$")]
    private static partial Regex TrailingLineCommentRegex();

    [GeneratedRegex(@"(?<prefix>(?:\[string\s+""[^""]*""\]|[^\s:]+)):(?<line>\d+)(?<suffix>:(?:\s|$)|\b)")]
    private static partial Regex LuaStackLineRegex();

    /// <summary>
    /// Parses trailing <c>-- &lt;line&gt;</c> comments from generated Lua source code.
    /// </summary>
    public static YueSourceMap Parse(string luaCode)
    {
        if (string.IsNullOrEmpty(luaCode))
        {
            return YueSourceMap.Empty;
        }

        var map = new Dictionary<int, int>();
        using var reader = new StringReader(luaCode);
        int luaLine = 0;
        string? line;

        while ((line = reader.ReadLine()) is not null)
        {
            luaLine++;
            Match match = TrailingLineCommentRegex().Match(line);
            if (match.Success && int.TryParse(match.Groups[1].ValueSpan, out int yueLine) && yueLine > 0)
            {
                map[luaLine] = yueLine;
            }
        }

        return new YueSourceMap(map);
    }

    /// <summary>
    /// Rewrites Lua line references inside an error message or stack traceback using <paramref name="sourceMap"/>.
    /// </summary>
    public static string MapStackTrace(
        string luaErrorOrTraceback,
        YueSourceMap sourceMap,
        string? sourceName,
        out int? firstLuaLine,
        out int? firstYueLine)
    {
        ArgumentNullException.ThrowIfNull(sourceMap);

        firstLuaLine = null;
        firstYueLine = null;

        if (string.IsNullOrEmpty(luaErrorOrTraceback))
        {
            return string.Empty;
        }

        int? capturedLua = null;
        int? capturedYue = null;

        string rewritten = LuaStackLineRegex().Replace(luaErrorOrTraceback, match =>
        {
            if (!int.TryParse(match.Groups["line"].ValueSpan, out int luaLine))
            {
                return match.Value;
            }

            capturedLua ??= luaLine;

            if (!sourceMap.TryMapLine(luaLine, out int yueLine))
            {
                return match.Value;
            }

            capturedYue ??= yueLine;

            string prefix = match.Groups["prefix"].Value;
            if (!string.IsNullOrEmpty(sourceName) && prefix.StartsWith("[string ", StringComparison.Ordinal))
            {
                prefix = sourceName;
            }

            string suffix = match.Groups["suffix"].Value;
            return $"{prefix}:{yueLine}{suffix}";
        });

        firstLuaLine = capturedLua;
        firstYueLine = capturedYue;
        return rewritten;
    }

    /// <summary>
    /// Rewrites Lua line references inside an error message or stack traceback directly from generated Lua code.
    /// </summary>
    public static string MapStackTrace(string luaErrorOrTraceback, string luaCode, string? sourceName = null)
    {
        YueSourceMap map = Parse(luaCode);
        return MapStackTrace(luaErrorOrTraceback, map, sourceName, out _, out _);
    }

    /// <summary>
    /// Wraps a Lua runtime exception into a <see cref="YueRuntimeException"/> with mapped <c>.yue</c> line numbers.
    /// </summary>
    public static YueRuntimeException WrapException(
        Exception innerException,
        string luaCode,
        string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(innerException);
        YueSourceMap map = Parse(luaCode);
        return WrapException(innerException, map, sourceName);
    }

    /// <summary>
    /// Wraps a Lua runtime exception into a <see cref="YueRuntimeException"/> using a pre-parsed <see cref="YueSourceMap"/>.
    /// </summary>
    public static YueRuntimeException WrapException(
        Exception innerException,
        YueSourceMap sourceMap,
        string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(innerException);
        ArgumentNullException.ThrowIfNull(sourceMap);

        string originalError = innerException.Message;
        string mapped = MapStackTrace(originalError, sourceMap, sourceName, out int? luaLine, out int? yueLine);

        string origin = string.IsNullOrEmpty(sourceName) ? "<chunk>" : sourceName;
        string headline = yueLine.HasValue
            ? $"YueScript runtime error in {origin} at line {yueLine.Value}: {mapped}"
            : $"YueScript runtime error in {origin}: {mapped}";

        return new YueRuntimeException(
            headline,
            originalError,
            mapped,
            yueLine,
            luaLine,
            sourceName,
            innerException);
    }
}
