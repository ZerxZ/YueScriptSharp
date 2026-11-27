using System.Globalization;

namespace YueScriptSharp.Runtime;

/// <summary>
/// Runtime-specific handle backing a <see cref="YueObject"/> (e.g. a Lua table or YueScript class instance).
/// </summary>
public interface IYueObjectBackend : IDisposable
{
    object? GetMember(string name);
    void SetMember(string name, object? value);
    object?[] Invoke(string methodName, params object?[] args);
    object?[] Call(params object?[] args);
    bool HasMember(string name);
    IEnumerable<string> GetKeys();
}

/// <summary>
/// Disposable managed handle over a script table or YueScript class instance.
/// </summary>
public sealed class YueObject : IDisposable
{
    private readonly IYueObjectBackend _backend;
    private bool _disposed;

    public YueObject(IYueObjectBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public bool IsDisposed => _disposed;

    /// <summary>
    /// Gets the underlying backend implementation.
    /// </summary>
    public IYueObjectBackend Backend
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _backend;
        }
    }

    /// <summary>
    /// Gets or sets a script member by key.
    /// </summary>
    public object? this[string key]
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _backend.GetMember(key);
        }
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _backend.SetMember(key, value);
        }
    }

    /// <summary>
    /// Reads and converts a member value to <typeparamref name="T"/>.
    /// </summary>
    public T? Get<T>(string key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        object? raw = _backend.GetMember(key);
        return ConvertValue<T>(raw);
    }

    /// <summary>
    /// Sets a member on the underlying script object.
    /// </summary>
    public void SetMember(string key, object? value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _backend.SetMember(key, value);
    }

    /// <summary>
    /// Invokes a method on the script object and converts its primary return value to <typeparamref name="T"/>.
    /// </summary>
    public T? Invoke<T>(string methodName, params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        object?[] results = _backend.Invoke(methodName, args);
        return results.Length > 0 ? ConvertValue<T>(results[0]) : default;
    }

    /// <summary>
    /// Invokes a method on the script object without expecting a return value.
    /// </summary>
    public void Invoke(string methodName, params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _backend.Invoke(methodName, args);
    }

    /// <summary>
    /// Invokes the object itself (e.g. a callable table / YueScript class constructor) and converts the first return value.
    /// </summary>
    public T? Call<T>(params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        object?[] results = _backend.Call(args);
        return results.Length > 0 ? ConvertValue<T>(results[0]) : default;
    }

    public bool HasMember(string key)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _backend.HasMember(key);
    }

    public IEnumerable<string> GetKeys()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _backend.GetKeys();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _backend.Dispose();
    }

    private static T? ConvertValue<T>(object? raw)
    {
        if (raw is null)
        {
            return default;
        }

        if (raw is T direct)
        {
            return direct;
        }

        if (typeof(T) == typeof(YueObject) && raw is IYueObjectBackend nestedBackend)
        {
            return (T)(object)new YueObject(nestedBackend);
        }

        Type targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

        if (targetType.IsEnum)
        {
            if (raw is string str)
            {
                return (T)Enum.Parse(targetType, str, ignoreCase: true);
            }

            object underlying = Convert.ChangeType(raw, Enum.GetUnderlyingType(targetType), CultureInfo.InvariantCulture);
            return (T)Enum.ToObject(targetType, underlying);
        }

        if (raw is IConvertible && typeof(IConvertible).IsAssignableFrom(targetType))
        {
            return (T)Convert.ChangeType(raw, targetType, CultureInfo.InvariantCulture);
        }

        throw new InvalidCastException($"Cannot convert script value of type '{raw.GetType().FullName}' to '{typeof(T).FullName}'.");
    }
}
