using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace YueScriptSharp.Runtime;

public enum YueValueType : byte
{
    Nil = 0,
    Boolean = 1,
    Integer = 2,
    Number = 3,
    String = 4,
    Object = 5,
    Other = 6
}

/// <summary>
/// Compact tagged-union value struct (inspired by ChibiRuby <c>MRubyValue</c> &amp; Lua-CSharp <c>LuaValue</c>)
/// avoiding primitive boxing on script boundaries. <c>default(YueValue)</c> is <see cref="Nil"/>.
/// </summary>
public readonly struct YueValue : IEquatable<YueValue>
{
    [StructLayout(LayoutKind.Explicit)]
    private readonly struct PrimitiveUnion
    {
        [FieldOffset(0)] public readonly bool Boolean;
        [FieldOffset(0)] public readonly long Integer;
        [FieldOffset(0)] public readonly double Number;

        public PrimitiveUnion(bool value) : this() => Boolean = value;
        public PrimitiveUnion(long value) : this() => Integer = value;
        public PrimitiveUnion(double value) : this() => Number = value;
    }

    private readonly PrimitiveUnion _primitive;
    private readonly object? _reference;

    public YueValueType Type { get; }

    public static YueValue Nil => default;

    private YueValue(bool value)
    {
        Type = YueValueType.Boolean;
        _primitive = new PrimitiveUnion(value);
        _reference = null;
    }

    private YueValue(long value)
    {
        Type = YueValueType.Integer;
        _primitive = new PrimitiveUnion(value);
        _reference = null;
    }

    private YueValue(double value)
    {
        Type = YueValueType.Number;
        _primitive = new PrimitiveUnion(value);
        _reference = null;
    }

    private YueValue(string value)
    {
        Type = YueValueType.String;
        _primitive = default;
        _reference = value;
    }

    private YueValue(YueObject value)
    {
        Type = YueValueType.Object;
        _primitive = default;
        _reference = value;
    }

    private YueValue(object value)
    {
        Type = YueValueType.Other;
        _primitive = default;
        _reference = value;
    }

    public bool IsNil => Type == YueValueType.Nil;
    public bool IsTruthy => Type != YueValueType.Nil && (Type != YueValueType.Boolean || _primitive.Boolean);

    public bool BooleanValue => Type == YueValueType.Boolean ? _primitive.Boolean : IsTruthy;
    public long IntegerValue => Type switch
    {
        YueValueType.Integer => _primitive.Integer,
        YueValueType.Number => (long)_primitive.Number,
        _ => throw new InvalidCastException($"Cannot read YueValue of type {Type} as integer.")
    };

    public double NumberValue => Type switch
    {
        YueValueType.Number => _primitive.Number,
        YueValueType.Integer => _primitive.Integer,
        _ => throw new InvalidCastException($"Cannot read YueValue of type {Type} as number.")
    };

    public string? StringValue => Type switch
    {
        YueValueType.Nil => null,
        YueValueType.String => (string?)_reference,
        _ => ToString()
    };

    public YueObject? ObjectValue => Type == YueValueType.Object ? (YueObject?)_reference : null;

    public static YueValue FromObject(object? value) => value switch
    {
        null => Nil,
        YueValue v => v,
        bool b => new YueValue(b),
        sbyte i => new YueValue((long)i),
        byte i => new YueValue((long)i),
        short i => new YueValue((long)i),
        ushort i => new YueValue((long)i),
        int i => new YueValue((long)i),
        uint i => new YueValue((long)i),
        long i => new YueValue(i),
        float f => new YueValue((double)f),
        double d => new YueValue(d),
        decimal m => new YueValue((double)m),
        string s => new YueValue(s),
        YueObject obj => new YueValue(obj),
        _ => new YueValue(value)
    };

    public object? ToObject() => Type switch
    {
        YueValueType.Nil => null,
        YueValueType.Boolean => _primitive.Boolean,
        YueValueType.Integer => _primitive.Integer,
        YueValueType.Number => _primitive.Number,
        _ => _reference
    };

    /// <summary>
    /// JIT-specialized zero-boxing generic read (using <c>typeof(T)</c> + <see cref="Unsafe.As{TFrom, TTo}(ref TFrom)"/>).
    /// </summary>
    public bool TryRead<T>(out T value)
    {
        if (typeof(T) == typeof(YueValue))
        {
            YueValue copy = this;
            value = Unsafe.As<YueValue, T>(ref copy);
            return true;
        }

        if (typeof(T) == typeof(bool) && Type == YueValueType.Boolean)
        {
            bool b = _primitive.Boolean;
            value = Unsafe.As<bool, T>(ref b);
            return true;
        }

        if (typeof(T) == typeof(int) && (Type == YueValueType.Integer || Type == YueValueType.Number))
        {
            int i = Type == YueValueType.Integer ? checked((int)_primitive.Integer) : (int)_primitive.Number;
            value = Unsafe.As<int, T>(ref i);
            return true;
        }

        if (typeof(T) == typeof(long) && (Type == YueValueType.Integer || Type == YueValueType.Number))
        {
            long l = Type == YueValueType.Integer ? _primitive.Integer : (long)_primitive.Number;
            value = Unsafe.As<long, T>(ref l);
            return true;
        }

        if (typeof(T) == typeof(double) && (Type == YueValueType.Number || Type == YueValueType.Integer))
        {
            double d = Type == YueValueType.Number ? _primitive.Number : _primitive.Integer;
            value = Unsafe.As<double, T>(ref d);
            return true;
        }

        if (typeof(T) == typeof(float) && (Type == YueValueType.Number || Type == YueValueType.Integer))
        {
            float f = Type == YueValueType.Number ? (float)_primitive.Number : _primitive.Integer;
            value = Unsafe.As<float, T>(ref f);
            return true;
        }

        if (typeof(T) == typeof(string) && Type == YueValueType.String)
        {
            string s = (string)_reference!;
            value = Unsafe.As<string, T>(ref s);
            return true;
        }

        if (typeof(T) == typeof(YueObject) && Type == YueValueType.Object)
        {
            YueObject o = (YueObject)_reference!;
            value = Unsafe.As<YueObject, T>(ref o);
            return true;
        }

        if (_reference is T direct)
        {
            value = direct;
            return true;
        }

        value = default!;
        return false;
    }

    public T Read<T>()
    {
        if (TryRead(out T value))
        {
            return value;
        }

        throw new InvalidCastException($"Cannot convert YueValue of type {Type} to '{typeof(T).FullName}'.");
    }

    public static implicit operator YueValue(bool value) => new(value);
    public static implicit operator YueValue(int value) => new((long)value);
    public static implicit operator YueValue(long value) => new(value);
    public static implicit operator YueValue(float value) => new((double)value);
    public static implicit operator YueValue(double value) => new(value);
    public static implicit operator YueValue(string? value) => value is null ? Nil : new(value);
    public static implicit operator YueValue(YueObject? value) => value is null ? Nil : new(value);

    public bool Equals(YueValue other)
    {
        if (Type != other.Type)
        {
            return false;
        }

        return Type switch
        {
            YueValueType.Nil => true,
            YueValueType.Boolean => _primitive.Boolean == other._primitive.Boolean,
            YueValueType.Integer => _primitive.Integer == other._primitive.Integer,
            YueValueType.Number => _primitive.Number.Equals(other._primitive.Number),
            _ => Equals(_reference, other._reference)
        };
    }

    public override bool Equals(object? obj) => obj is YueValue other && Equals(other);

    public override int GetHashCode() => Type switch
    {
        YueValueType.Nil => 0,
        YueValueType.Boolean => HashCode.Combine(Type, _primitive.Boolean),
        YueValueType.Integer => HashCode.Combine(Type, _primitive.Integer),
        YueValueType.Number => HashCode.Combine(Type, _primitive.Number),
        _ => HashCode.Combine(Type, _reference)
    };

    public static bool operator ==(YueValue left, YueValue right) => left.Equals(right);
    public static bool operator !=(YueValue left, YueValue right) => !left.Equals(right);

    public override string ToString() => Type switch
    {
        YueValueType.Nil => "nil",
        YueValueType.Boolean => _primitive.Boolean ? "true" : "false",
        YueValueType.Integer => _primitive.Integer.ToString(CultureInfo.InvariantCulture),
        YueValueType.Number => _primitive.Number.ToString(CultureInfo.InvariantCulture),
        _ => _reference?.ToString() ?? "nil"
    };
}
