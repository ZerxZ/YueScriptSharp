using NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.NLua;

/// <summary>
/// <see cref="IYueObjectBackend"/> implementation backed by an <see cref="LuaTable"/>.
/// </summary>
public sealed class NLuaObjectBackend : IYueObjectBackend
{
    private readonly Lua _lua;
    private readonly LuaTable _table;
    private bool _disposed;

    public NLuaObjectBackend(LuaTable table, Lua lua)
    {
        _table = table ?? throw new ArgumentNullException(nameof(table));
        _lua = lua ?? throw new ArgumentNullException(nameof(lua));
    }

    internal LuaTable Table
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _table;
        }
    }

    public object? GetMember(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(name);
        object? raw = _table[name];
        if (raw is null && long.TryParse(name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long index))
        {
            raw = _table[index];
        }

        return WrapFromLua(raw, _lua);
    }

    public void SetMember(string name, object? value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(name);
        _table[name] = UnwrapForLua(value);
    }

    public object?[] Invoke(string methodName, params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrEmpty(methodName);

        object? member = _table[methodName];
        if (member is not LuaFunction func)
        {
            throw new MissingMethodException($"Lua object does not have a callable method '{methodName}'.");
        }

        using (func)
        {
            // Pass `self` (_table) as the first argument to match Lua/YueScript class method semantics.
            object?[] callArgs = new object?[args.Length + 1];
            callArgs[0] = _table;
            for (int i = 0; i < args.Length; i++)
            {
                callArgs[i + 1] = UnwrapForLua(args[i]);
            }

            object[] rawResults = func.Call(callArgs) ?? [];
            return WrapArrayFromLua(rawResults, _lua);
        }
    }

    public object?[] Call(params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var invoker = (LuaFunction)_lua.DoString("return function(t, ...) return t(...) end")[0];
        object?[] callArgs = new object?[args.Length + 1];
        callArgs[0] = _table;
        for (int i = 0; i < args.Length; i++)
        {
            callArgs[i + 1] = UnwrapForLua(args[i]);
        }

        object[] rawResults = invoker.Call(callArgs) ?? [];
        return WrapArrayFromLua(rawResults, _lua);
    }

    public bool HasMember(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _table[name] is not null;
    }

    public IEnumerable<string> GetKeys()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var keys = new List<string>();
        foreach (object? key in _table.Keys)
        {
            if (key is not null)
            {
                keys.Add(key.ToString()!);
            }
        }

        return keys;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _table.Dispose();
    }

    internal static object? WrapFromLua(object? value, Lua lua)
    {
        if (value is LuaTable table)
        {
            return new YueObject(new NLuaObjectBackend(table, lua));
        }

        return value;
    }

    internal static object?[] WrapArrayFromLua(object?[] values, Lua lua)
    {
        if (values.Length == 0)
        {
            return [];
        }

        object?[] wrapped = new object?[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            wrapped[i] = WrapFromLua(values[i], lua);
        }

        return wrapped;
    }

    internal static object? UnwrapForLua(object? value)
    {
        if (value is YueObject yueObj && yueObj.Backend is NLuaObjectBackend nluaBackend)
        {
            return nluaBackend.Table;
        }

        return value;
    }
}
