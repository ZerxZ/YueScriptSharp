using System.Globalization;
using System.Reflection;
using NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.NLua;

/// <summary>
/// Implements <see cref="IYueBinder"/> for NLua by installing metatable-backed proxy tables
/// so Lua scripts can read/write properties, respect <c>ReadOnly</c>, and invoke C# methods
/// without requiring runtime CLR reflection on exported types.
/// </summary>
public sealed class NLuaBinder : IYueBinder
{
    private sealed record BoundAccessor(Func<object?> Getter, Action<object?>? Setter, bool IsReadOnly);

    private sealed class BoundTypeRecord
    {
        public required string ScriptName { get; init; }
        public string? Category { get; init; }
        public bool IsReadOnly { get; init; }
        public Dictionary<string, BoundAccessor> Accessors { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Delegate> Methods { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Delegate> Metamethods { get; } = new(StringComparer.Ordinal);
    }

    private readonly Lua _lua;
    private readonly Dictionary<string, BoundTypeRecord> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Delegate> _globalFunctions = new(StringComparer.Ordinal);
    private bool _bridgeInitialized;

    public NLuaBinder(Lua lua)
    {
        _lua = lua ?? throw new ArgumentNullException(nameof(lua));
    }

    public void BeginType(string scriptName, string? category = null, bool isReadOnly = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        EnsureBridge();

        _types[scriptName] = new BoundTypeRecord
        {
            ScriptName = scriptName,
            Category = category,
            IsReadOnly = isReadOnly
        };
    }

    public void BindProperty(
        string typeScriptName,
        string memberScriptName,
        Func<object?> getter,
        Action<object?>? setter,
        bool isReadOnly)
    {
        BindAccessor(typeScriptName, memberScriptName, getter, setter, isReadOnly);
    }

    public void BindField(
        string typeScriptName,
        string memberScriptName,
        Func<object?> getter,
        Action<object?>? setter,
        bool isReadOnly)
    {
        BindAccessor(typeScriptName, memberScriptName, getter, setter, isReadOnly);
    }

    public void BindMethod(string typeScriptName, string memberScriptName, Delegate handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberScriptName);
        ArgumentNullException.ThrowIfNull(handler);

        BoundTypeRecord record = GetOrThrowType(typeScriptName);
        record.Methods[memberScriptName] = handler;
    }

    public void BindMetamethod(string typeScriptName, string metamethodName, Delegate handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metamethodName);
        ArgumentNullException.ThrowIfNull(handler);

        BoundTypeRecord record = GetOrThrowType(typeScriptName);
        record.Metamethods[metamethodName] = handler;
    }

    public void BindGlobalFunction(string scriptName, Delegate handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        ArgumentNullException.ThrowIfNull(handler);
        EnsureBridge();

        _globalFunctions[scriptName] = handler;
        using var registerGlobalFn = (LuaFunction)_lua["__yue_register_global_fn"];
        registerGlobalFn.Call(scriptName);
    }

    public void BindGlobalValue(string scriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);
        ArgumentNullException.ThrowIfNull(getter);

        _lua[scriptName] = NLuaObjectBackend.UnwrapForLua(getter());
    }

    public void EndType(string scriptName)
    {
        BoundTypeRecord record = GetOrThrowType(scriptName);
        EnsureBridge();

        using var factory = (LuaFunction)_lua["__yue_create_host_proxy"];
        factory.Call(record.ScriptName);

        if (record.Metamethods.Count > 0)
        {
            using var attachMeta = (LuaFunction)_lua["__yue_attach_metamethod"];
            foreach (string metaName in record.Metamethods.Keys)
            {
                attachMeta.Call(record.ScriptName, metaName);
            }
        }
    }

    private void BindAccessor(
        string typeScriptName,
        string memberScriptName,
        Func<object?> getter,
        Action<object?>? setter,
        bool isReadOnly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberScriptName);
        ArgumentNullException.ThrowIfNull(getter);

        BoundTypeRecord record = GetOrThrowType(typeScriptName);
        bool effectiveReadOnly = record.IsReadOnly || isReadOnly || setter is null;
        record.Accessors[memberScriptName] = new BoundAccessor(getter, effectiveReadOnly ? null : setter, effectiveReadOnly);
    }

    private BoundTypeRecord GetOrThrowType(string typeScriptName)
    {
        if (!_types.TryGetValue(typeScriptName, out BoundTypeRecord? record))
        {
            throw new InvalidOperationException($"Type '{typeScriptName}' was not started via BeginType.");
        }

        return record;
    }

    private void EnsureBridge()
    {
        if (_bridgeInitialized)
        {
            return;
        }

        _bridgeInitialized = true;

        _lua.RegisterFunction(
            "__yue_bridge_get",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeGet), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.RegisterFunction(
            "__yue_bridge_has_method",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeHasMethod), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.RegisterFunction(
            "__yue_bridge_set",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeSet), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.RegisterFunction(
            "__yue_bridge_invoke",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeInvoke), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.RegisterFunction(
            "__yue_bridge_invoke_meta",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeInvokeMetamethod), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.RegisterFunction(
            "__yue_bridge_invoke_global",
            this,
            typeof(NLuaBinder).GetMethod(nameof(BridgeInvokeGlobal), BindingFlags.Instance | BindingFlags.NonPublic)!);

        _lua.DoString("""
            function __yue_create_host_proxy(typeName)
                local methodCache = {}
                local proxy = {}
                local mt = {
                    __index = function(tbl, key)
                        if type(key) ~= "string" then return nil end
                        local cached = methodCache[key]
                        if cached ~= nil then return cached end
                        if __yue_bridge_has_method(typeName, key) then
                            local fn = function(...)
                                local argc = select('#', ...)
                                local first = select(1, ...)
                                local packed
                                if argc >= 1 and first == tbl then
                                    packed = { n = argc - 1, select(2, ...) }
                                else
                                    packed = { n = argc, ... }
                                end
                                local ok, res = __yue_bridge_invoke(typeName, key, packed)
                                if not ok then
                                    error(res, 2)
                                end
                                return res
                            end
                            methodCache[key] = fn
                            return fn
                        end
                        return __yue_bridge_get(typeName, key)
                    end,
                    __newindex = function(tbl, key, value)
                        local err = __yue_bridge_set(typeName, tostring(key), value)
                        if err ~= nil then
                            error(err, 2)
                        end
                    end
                }
                setmetatable(proxy, mt)
                _G[typeName] = proxy
                return proxy
            end

            function __yue_attach_metamethod(typeName, metaName)
                local proxy = _G[typeName]
                local mt = getmetatable(proxy)
                if not mt then return end
                mt[metaName] = function(...)
                    local argc = select('#', ...)
                    local first = select(1, ...)
                    local packed
                    if argc >= 1 and first == proxy then
                        packed = { n = argc - 1, select(2, ...) }
                    else
                        packed = { n = argc, ... }
                    end
                    local ok, res = __yue_bridge_invoke_meta(typeName, metaName, packed)
                    if not ok then
                        error(res, 2)
                    end
                    return res
                end
            end

            function __yue_register_global_fn(fnName)
                _G[fnName] = function(...)
                    local packed = { n = select('#', ...), ... }
                    local ok, res = __yue_bridge_invoke_global(fnName, packed)
                    if not ok then
                        error(res, 2)
                    end
                    return res
                end
            end
            """);
    }

    private bool BridgeHasMethod(string typeName, string memberName)
    {
        return _types.TryGetValue(typeName, out BoundTypeRecord? record) &&
               record.Methods.ContainsKey(memberName);
    }

    private object? BridgeGet(string typeName, string memberName)
    {
        if (_types.TryGetValue(typeName, out BoundTypeRecord? record) &&
            record.Accessors.TryGetValue(memberName, out BoundAccessor? accessor))
        {
            return NLuaObjectBackend.UnwrapForLua(accessor.Getter());
        }

        return null;
    }

    private string? BridgeSet(string typeName, string memberName, object? value)
    {
        if (!_types.TryGetValue(typeName, out BoundTypeRecord? record))
        {
            return $"Unknown exported host type '{typeName}'.";
        }

        if (!record.Accessors.TryGetValue(memberName, out BoundAccessor? accessor))
        {
            return $"Member '{memberName}' does not exist on exported type '{typeName}'.";
        }

        if (accessor.IsReadOnly || accessor.Setter is null)
        {
            return $"Member '{typeName}.{memberName}' is read-only.";
        }

        try
        {
            accessor.Setter(NLuaObjectBackend.WrapFromLua(value, _lua));
            return null;
        }
        catch (Exception ex)
        {
            return ex.InnerException?.Message ?? ex.Message;
        }
    }

    private bool BridgeInvoke(string typeName, string methodName, LuaTable packedArgs, out object? resultOrError)
    {
        try
        {
            if (!_types.TryGetValue(typeName, out BoundTypeRecord? record) ||
                !record.Methods.TryGetValue(methodName, out Delegate? handler))
            {
                resultOrError = $"Method '{typeName}.{methodName}' is not registered.";
                return false;
            }

            object?[] rawArgs = UnpackArgs(packedArgs);
            object? result = InvokeDelegate(handler, rawArgs);
            resultOrError = NLuaObjectBackend.UnwrapForLua(result);
            return true;
        }
        catch (Exception ex)
        {
            resultOrError = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
        finally
        {
            packedArgs.Dispose();
        }
    }

    private bool BridgeInvokeMetamethod(string typeName, string metaName, LuaTable packedArgs, out object? resultOrError)
    {
        try
        {
            if (!_types.TryGetValue(typeName, out BoundTypeRecord? record) ||
                !record.Metamethods.TryGetValue(metaName, out Delegate? handler))
            {
                resultOrError = $"Metamethod '{typeName}.{metaName}' is not registered.";
                return false;
            }

            object?[] rawArgs = UnpackArgs(packedArgs);
            resultOrError = NLuaObjectBackend.UnwrapForLua(InvokeDelegate(handler, rawArgs));
            return true;
        }
        catch (Exception ex)
        {
            resultOrError = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
        finally
        {
            packedArgs.Dispose();
        }
    }

    private bool BridgeInvokeGlobal(string fnName, LuaTable packedArgs, out object? resultOrError)
    {
        try
        {
            if (!_globalFunctions.TryGetValue(fnName, out Delegate? handler))
            {
                resultOrError = $"Global function '{fnName}' is not registered.";
                return false;
            }

            object?[] rawArgs = UnpackArgs(packedArgs);
            resultOrError = NLuaObjectBackend.UnwrapForLua(InvokeDelegate(handler, rawArgs));
            return true;
        }
        catch (Exception ex)
        {
            resultOrError = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
        finally
        {
            packedArgs.Dispose();
        }
    }

    private object?[] UnpackArgs(LuaTable packedArgs)
    {
        int argc = packedArgs["n"] is IConvertible c
            ? c.ToInt32(CultureInfo.InvariantCulture)
            : 0;

        object?[] rawArgs = new object?[argc];
        for (int i = 0; i < argc; i++)
        {
            rawArgs[i] = NLuaObjectBackend.WrapFromLua(packedArgs[i + 1], _lua);
        }

        return rawArgs;
    }

    private static object? InvokeDelegate(Delegate handler, object?[] rawArgs)
    {
        // Use exact runtime type check (not `is`) because Func<in T, out R> contravariance
        // makes Func<object?, string> match `is Func<object?[], object?>`.
        if (handler.GetType() == typeof(Func<object?[], object?>))
        {
            return ((Func<object?[], object?>)handler)(rawArgs);
        }

        ParameterInfo[] parameters = handler.Method.GetParameters();
        object?[] converted = ConvertMethodArguments(parameters, rawArgs);
        return handler.DynamicInvoke(converted);
    }

    private static object?[] ConvertMethodArguments(ParameterInfo[] parameters, object?[] rawArgs)
    {
        object?[] finalArgs = new object?[parameters.Length];

        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo param = parameters[i];

            if (i < rawArgs.Length)
            {
                finalArgs[i] = ConvertSingleArgument(rawArgs[i], param.ParameterType);
            }
            else if (param.HasDefaultValue)
            {
                finalArgs[i] = param.DefaultValue;
            }
            else
            {
                finalArgs[i] = param.ParameterType.IsValueType
                    ? Activator.CreateInstance(param.ParameterType)
                    : null;
            }
        }

        return finalArgs;
    }

    private static object? ConvertSingleArgument(object? value, Type targetType)
    {
        if (value is null)
        {
            return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
        }

        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        Type underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsEnum)
        {
            if (value is string s)
            {
                return Enum.Parse(underlying, s, ignoreCase: true);
            }

            object num = Convert.ChangeType(value, Enum.GetUnderlyingType(underlying), CultureInfo.InvariantCulture);
            return Enum.ToObject(underlying, num);
        }

        if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(underlying))
        {
            return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
        }

        return value;
    }
}
