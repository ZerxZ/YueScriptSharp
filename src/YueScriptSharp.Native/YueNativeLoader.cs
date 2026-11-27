using System.Reflection;
using System.Runtime.InteropServices;

namespace YueScriptSharp.Native;

/// <summary>
/// Resolves and caches the native <c>yuescript_capi</c> dynamic library across platforms
/// following the order: explicit path -&gt; AppContext.BaseDirectory -&gt; runtimes/&lt;rid&gt;/native/ -&gt; system default.
/// </summary>
public static class YueNativeLoader
{
    public const string LibraryName = "yuescript_capi";

#if NET9_0_OR_GREATER
    private static readonly Lock SyncRoot = new();
#else
    private static readonly object SyncRoot = new();
#endif
    private static bool _resolverRegistered;
    private static string? _explicitPath;
    private static nint _cachedHandle;

    static YueNativeLoader()
    {
        EnsureRegistered();
    }

    /// <summary>
    /// Ensures the <see cref="DllImportResolver"/> is registered for <c>YueScriptSharp.Native</c>.
    /// </summary>
    public static void EnsureRegistered()
    {
        lock (SyncRoot)
        {
            if (_resolverRegistered)
            {
                return;
            }

            NativeLibrary.SetDllImportResolver(typeof(YueNativeLoader).Assembly, Resolve);
            _resolverRegistered = true;
        }
    }

    /// <summary>
    /// Configures an explicit absolute or relative file path to the native <c>yuescript_capi</c> library.
    /// </summary>
    public static void ConfigureExplicitPath(string? libraryPath)
    {
        lock (SyncRoot)
        {
            _explicitPath = string.IsNullOrWhiteSpace(libraryPath) ? null : Path.GetFullPath(libraryPath);
            _cachedHandle = nint.Zero;
        }
    }

    /// <summary>
    /// Returns the currently configured explicit library path, if any.
    /// </summary>
    public static string? ExplicitPath
    {
        get
        {
            lock (SyncRoot)
            {
                return _explicitPath;
            }
        }
    }

    /// <summary>
    /// Gets the platform-specific native library file name (e.g. <c>yuescript_capi.dll</c>).
    /// </summary>
    public static string GetNativeLibraryFileName()
    {
        if (OperatingSystem.IsWindows())
        {
            return $"{LibraryName}.dll";
        }

        if (OperatingSystem.IsMacOS())
        {
            return $"lib{LibraryName}.dylib";
        }

        return $"lib{LibraryName}.so";
    }

    /// <summary>
    /// Computes the current .NET Runtime Identifier (RID) such as <c>win-x64</c>, <c>linux-x64</c>, or <c>osx-arm64</c>.
    /// </summary>
    public static string GetCurrentRid()
    {
        string os = OperatingSystem.IsWindows() ? "win"
            : OperatingSystem.IsMacOS() ? "osx"
            : "linux";

        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
        };

        return $"{os}-{arch}";
    }

    /// <summary>
    /// Enumerates candidate probe paths in resolution priority order (excluding system default search).
    /// </summary>
    public static IReadOnlyList<string> GetCandidatePaths()
    {
        var candidates = new List<string>(4);
        string fileName = GetNativeLibraryFileName();
        string rid = GetCurrentRid();

        string? explicitPath;
        lock (SyncRoot)
        {
            explicitPath = _explicitPath;
        }

        if (!string.IsNullOrEmpty(explicitPath))
        {
            candidates.Add(explicitPath);
        }

        string baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir))
        {
            candidates.Add(Path.Combine(baseDir, fileName));
            candidates.Add(Path.Combine(baseDir, "runtimes", rid, "native", fileName));
        }

        return candidates;
    }

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return nint.Zero;
        }

        lock (SyncRoot)
        {
            if (_cachedHandle != nint.Zero)
            {
                return _cachedHandle;
            }

            foreach (string candidate in GetCandidatePaths())
            {
                if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out nint handle))
                {
                    _cachedHandle = handle;
                    return handle;
                }
            }

            // Fallback to OS / CLR default dynamic library search paths.
            if (NativeLibrary.TryLoad(libraryName, assembly, searchPath, out nint fallbackHandle))
            {
                _cachedHandle = fallbackHandle;
                return fallbackHandle;
            }

            return nint.Zero;
        }
    }
}
