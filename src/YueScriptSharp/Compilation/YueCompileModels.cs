using System.Security.Cryptography;
using System.Text;

namespace YueScriptSharp.Compilation;

/// <summary>
/// Options controlling YueScript-to-Lua compilation.
/// </summary>
public sealed record YueCompileOptions
{
    public static YueCompileOptions Default { get; } = new();

    /// <summary>Target Lua version (e.g. "5.1", "5.2", "5.3", "5.4", "5.5").</summary>
    public string TargetLuaVersion { get; init; } = "5.4";

    /// <summary>Reserve source line numbers as trailing <c>-- &lt;line&gt;</c> comments.</summary>
    public bool ReserveLineNumber { get; init; } = true;

    /// <summary>Implicitly return the last expression of the root chunk.</summary>
    public bool ImplicitReturnRoot { get; init; } = true;

    /// <summary>Enable global variable linting.</summary>
    public bool LintGlobal { get; init; }

    /// <summary>Enable compile-time macro expansion.</summary>
    public bool UseMacro { get; init; } = true;

    /// <summary>
    /// Computes a deterministic SHA-256 cache key combining source text and compilation flags.
    /// </summary>
    public string ComputeCacheKey(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        string payload = string.Create(
            source.Length + TargetLuaVersion.Length + 16,
            (source, this),
            static (span, state) =>
            {
                var (src, opts) = state;
                int pos = 0;
                opts.TargetLuaVersion.AsSpan().CopyTo(span[pos..]);
                pos += opts.TargetLuaVersion.Length;
                span[pos++] = '|';
                span[pos++] = opts.ReserveLineNumber ? '1' : '0';
                span[pos++] = opts.ImplicitReturnRoot ? '1' : '0';
                span[pos++] = opts.LintGlobal ? '1' : '0';
                span[pos++] = opts.UseMacro ? '1' : '0';
                span[pos++] = '|';
                src.AsSpan().CopyTo(span[pos..]);
            });

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }
}

/// <summary>
/// Immutable result of compiling YueScript source code.
/// </summary>
public sealed record YueCompileResult(
    bool Success,
    string? LuaCode,
    string? ErrorMessage,
    int ErrorLine,
    int ErrorColumn)
{
    private YueSourceMap? _sourceMap;

    /// <summary>
    /// Gets the lazily parsed line-number mapping for <see cref="LuaCode"/>.
    /// </summary>
    public YueSourceMap SourceMap =>
        _sourceMap ??= Success && !string.IsNullOrEmpty(LuaCode)
            ? YueSourceMapper.Parse(LuaCode)
            : YueSourceMap.Empty;
}

/// <summary>
/// Thrown when YueScript compilation fails.
/// </summary>
public sealed class YueCompileException : Exception
{
    public YueCompileException(
        string rawErrorMessage,
        int errorLine = 0,
        int errorColumn = 0,
        string? sourceName = null,
        Exception? innerException = null)
        : base(FormatMessage(rawErrorMessage, errorLine, errorColumn, sourceName), innerException)
    {
        RawErrorMessage = rawErrorMessage;
        ErrorLine = errorLine;
        ErrorColumn = errorColumn;
        SourceName = sourceName;
    }

    public string RawErrorMessage { get; }
    public int ErrorLine { get; }
    public int ErrorColumn { get; }
    public string? SourceName { get; }

    private static string FormatMessage(string rawError, int line, int col, string? sourceName)
    {
        string origin = string.IsNullOrEmpty(sourceName) ? "<chunk>" : sourceName;
        return line > 0
            ? $"YueScript compile error in {origin} at ({line},{col}): {rawError}"
            : $"YueScript compile error in {origin}: {rawError}";
    }
}

/// <summary>
/// Thrown when a compiled YueScript chunk fails at runtime in the Lua VM,
/// with Lua line numbers mapped back to original <c>.yue</c> source lines.
/// </summary>
public sealed class YueRuntimeException : Exception
{
    public YueRuntimeException(
        string message,
        string originalLuaError,
        string mappedStackTrace,
        int? yueLine = null,
        int? luaLine = null,
        string? sourceName = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        OriginalLuaError = originalLuaError;
        MappedStackTrace = mappedStackTrace;
        YueLine = yueLine;
        LuaLine = luaLine;
        SourceName = sourceName;
    }

    public string OriginalLuaError { get; }
    public string MappedStackTrace { get; }
    public int? YueLine { get; }
    public int? LuaLine { get; }
    public string? SourceName { get; }
}
