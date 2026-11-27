using System.Runtime.InteropServices;

namespace YueScriptSharp.Native;

[StructLayout(LayoutKind.Sequential)]
public struct YueCompileOptionsNative
{
    public nint TargetLuaVersion;
    public int ReserveLineNumber;
    public int ImplicitReturnRoot;
    public int LintGlobal;
    public int UseMacro;
}

[StructLayout(LayoutKind.Sequential)]
public struct YueCompileResultNative
{
    public int Success;
    public nint LuaCode;
    public nint ErrorMsg;
    public int ErrorLine;
    public int ErrorCol;
}

public readonly record struct YueNativeCompileOutput(
    bool Success,
    string? LuaCode,
    string? ErrorMessage,
    int ErrorLine,
    int ErrorColumn);
