using System.Reflection;
using System.Text;
using NLua;
using NLua.Exceptions;
using YueScriptSharp.Compilation;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.NLua;

/// <summary>
/// <see cref="IYueLuaBackend"/> implementation backed by <see cref="global::NLua.Lua"/>.
/// Can be passed directly to <see cref="YueEngine"/> or swapped out for any third-party Lua backend.
/// </summary>
public sealed class NLuaBackend : IYueLuaBackend
{
    private Func<string, (string? LuaCode, string ChunkOrError)>? _moduleResolver;
    private Action<string>? _printHandler;
    private bool _moduleLoaderInstalled;
    private bool _printBridgeInstalled;
    private bool _disposed;

    public NLuaBackend(bool sandboxed = false)
    {
        IsSandboxed = sandboxed;
        Lua = new Lua();
        Lua.State.Encoding = Encoding.UTF8;
        NLuaBinder = new NLuaBinder(Lua);

        if (sandboxed)
        {
            ApplySandbox();
        }
    }

    public static NLuaBackend CreateSandboxed() => new(sandboxed: true);

    public Lua Lua { get; }
    public NLuaBinder NLuaBinder { get; }

    public string BackendName => "NLua";
    public string TargetLuaVersion => "5.4";
    public bool IsSandboxed { get; }
    public IYueBinder Binder => NLuaBinder;

    public object?[] ExecuteLua(string luaCode, string chunkName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        object[] raw = Lua.DoString(luaCode, chunkName) ?? [];
        return NLuaObjectBackend.WrapArrayFromLua(raw, Lua);
    }

    public object? GetGlobal(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return NLuaObjectBackend.WrapFromLua(Lua[name], Lua);
    }

    public void SetGlobal(string name, object? value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lua[name] = NLuaObjectBackend.UnwrapForLua(value);
    }

    public void RegisterModuleResolver(Func<string, (string? LuaCode, string ChunkOrError)> resolver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _moduleResolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

        if (_moduleLoaderInstalled)
        {
            return;
        }

        _moduleLoaderInstalled = true;
        Lua.RegisterFunction(
            "__yue_resolve_module",
            this,
            typeof(NLuaBackend).GetMethod(nameof(BridgeResolveModule), BindingFlags.Instance | BindingFlags.NonPublic)!);

        Lua.DoString("""
            if package then
                local searchers = package.searchers or package.loaders
                if searchers then
                    table.insert(searchers, 2, function(modname)
                        local luaCode, chunkOrErr = __yue_resolve_module(modname)
                        if luaCode == nil then
                            return chunkOrErr
                        end
                        local loader, loadErr = load(luaCode, chunkOrErr)
                        if not loader then
                            error("Error loading compiled YueScript module '" .. tostring(modname) .. "': " .. tostring(loadErr))
                        end
                        return loader
                    end)
                end
            end
            """);
    }

    public void SetPrintHandler(Action<string>? printHandler)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _printHandler = printHandler;

        if (printHandler is null || _printBridgeInstalled)
        {
            return;
        }

        _printBridgeInstalled = true;
        Lua.RegisterFunction(
            "__yue_host_print",
            this,
            typeof(NLuaBackend).GetMethod(nameof(BridgePrint), BindingFlags.Instance | BindingFlags.NonPublic)!);

        Lua.DoString("""
            local __yue_orig_print = print
            function print(...)
                local n = select('#', ...)
                local parts = {}
                for i = 1, n do
                    parts[i] = tostring(select(i, ...))
                end
                if not __yue_host_print(table.concat(parts, "\t")) and __yue_orig_print then
                    __yue_orig_print(...)
                end
            end
            """);
    }

    public YueRuntimeException? TryTranslateException(Exception exception, YueSourceMap sourceMap, string chunkName)
    {
        return exception is LuaException
            ? YueSourceMapper.WrapException(exception, sourceMap, chunkName)
            : null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Lua.Dispose();
    }

    private void ApplySandbox()
    {
        Lua.DoString("""
            os = nil
            io = nil
            debug = nil
            dofile = nil
            loadfile = nil
            if package then
                package.loadlib = nil
                package.cpath = ""
                if package.searchers then
                    package.searchers[4] = nil
                    package.searchers[3] = nil
                elseif package.loaders then
                    package.loaders[4] = nil
                    package.loaders[3] = nil
                end
            end
            """);
    }

    private object? BridgeResolveModule(string moduleName, out string chunkOrError)
    {
        if (_moduleResolver is null)
        {
            chunkOrError = "\n\tno YueScript module resolver registered";
            return null;
        }

        (string? luaCode, string info) = _moduleResolver(moduleName);
        chunkOrError = info;
        return luaCode;
    }

    private bool BridgePrint(string text)
    {
        if (_printHandler is null)
        {
            return false;
        }

        _printHandler(text);
        return true;
    }
}
