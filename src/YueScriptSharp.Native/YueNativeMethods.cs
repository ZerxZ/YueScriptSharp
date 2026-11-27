using System.Runtime.InteropServices;

namespace YueScriptSharp.Native;

/// <summary>
/// AOT-compatible P/Invoke declarations and managed wrappers for the native <c>yuescript_capi</c> compiler library.
/// </summary>
public static partial class YueNativeMethods
{
    [LibraryImport(YueNativeLoader.LibraryName, EntryPoint = "yue_compile", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial YueCompileResultNative YueCompileNative(
        string sourceUtf8,
        in YueCompileOptionsNative options);

    [LibraryImport(YueNativeLoader.LibraryName, EntryPoint = "yue_free_result")]
    internal static partial void YueFreeResultNative(ref YueCompileResultNative result);

    [LibraryImport(YueNativeLoader.LibraryName, EntryPoint = "yue_version")]
    internal static partial nint YueVersionNative();

    /// <summary>
    /// Compiles YueScript source code into Lua using the native <c>yuescript_capi</c> library.
    /// </summary>
    public static YueNativeCompileOutput Compile(
        string sourceUtf8,
        string? targetLuaVersion = "5.4",
        bool reserveLineNumber = true,
        bool implicitReturnRoot = true,
        bool lintGlobal = false,
        bool useMacro = true)
    {
        ArgumentNullException.ThrowIfNull(sourceUtf8);
        YueNativeLoader.EnsureRegistered();

        nint targetVersionPtr = nint.Zero;
        YueCompileResultNative nativeResult = default;

        try
        {
            if (!string.IsNullOrEmpty(targetLuaVersion))
            {
                targetVersionPtr = Marshal.StringToCoTaskMemUTF8(targetLuaVersion);
            }

            var options = new YueCompileOptionsNative
            {
                TargetLuaVersion = targetVersionPtr,
                ReserveLineNumber = reserveLineNumber ? 1 : 0,
                ImplicitReturnRoot = implicitReturnRoot ? 1 : 0,
                LintGlobal = lintGlobal ? 1 : 0,
                UseMacro = useMacro ? 1 : 0
            };

            nativeResult = YueCompileNative(sourceUtf8, in options);

            bool success = nativeResult.Success != 0;
            string? luaCode = nativeResult.LuaCode != nint.Zero
                ? Marshal.PtrToStringUTF8(nativeResult.LuaCode)
                : null;
            string? errorMsg = nativeResult.ErrorMsg != nint.Zero
                ? Marshal.PtrToStringUTF8(nativeResult.ErrorMsg)
                : null;

            return new YueNativeCompileOutput(
                success,
                luaCode,
                errorMsg,
                nativeResult.ErrorLine,
                nativeResult.ErrorCol);
        }
        finally
        {
            if (nativeResult.LuaCode != nint.Zero || nativeResult.ErrorMsg != nint.Zero)
            {
                YueFreeResultNative(ref nativeResult);
            }

            if (targetVersionPtr != nint.Zero)
            {
                Marshal.FreeCoTaskMem(targetVersionPtr);
            }
        }
    }

    /// <summary>
    /// Returns the native YueScript compiler version string.
    /// </summary>
    public static string GetVersion()
    {
        YueNativeLoader.EnsureRegistered();
        nint ptr = YueVersionNative();
        return ptr == nint.Zero ? "unknown" : Marshal.PtrToStringUTF8(ptr) ?? "unknown";
    }
}
