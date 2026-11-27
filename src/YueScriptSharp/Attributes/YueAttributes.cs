namespace YueScriptSharp.Attributes;

/// <summary>
/// Supported Lua metamethods for <see cref="YueMetamethodAttribute"/>.
/// </summary>
public enum YueMetamethodKind
{
    ToString,
    Add,
    Sub,
    Mul,
    Div,
    Mod,
    Pow,
    Unm,
    Len,
    Eq,
    Lt,
    Le,
    Concat,
    Call
}

/// <summary>
/// Marks a partial class or struct for compile-time YueScript/Lua binding generation
/// and LuaLS <c>---@meta</c> type annotation emission.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class YueExportAttribute : Attribute
{
    public YueExportAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>Explicit script-side type name. When null or empty, the C# type name is used.</summary>
    public string? ScriptName { get; }

    /// <summary>When true, all exported fields and properties default to read-only from script code.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Overrides the MSBuild <c>YueSnakeCaseByDefault</c> setting for members of this type.</summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>Optional logical category used for organizing LuaLS annotations or tooling.</summary>
    public string? Category { get; set; }
}

/// <summary>
/// Exports a partial class (including <c>static partial class</c>) as top-level Lua globals
/// (when <see cref="ScriptName"/> is null) or as a global module table.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class YueGlobalAttribute : Attribute
{
    public YueGlobalAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>Optional module table name. When null, members are registered directly in <c>_G</c>.</summary>
    public string? ScriptName { get; }

    /// <summary>Overrides the MSBuild <c>YueSnakeCaseByDefault</c> setting for members of this global module.</summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>Optional logical category for LuaLS documentation.</summary>
    public string? Category { get; set; }
}

/// <summary>
/// Generates a read-only Lua enum table exporter (<c>&lt;EnumName&gt;YueExport</c>) and LuaLS <c>---@enum</c> declarations.
/// </summary>
[AttributeUsage(AttributeTargets.Enum, Inherited = false, AllowMultiple = false)]
public sealed class YueEnumAttribute : Attribute
{
    public YueEnumAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>Explicit script-side enum table name. Defaults to the C# enum name.</summary>
    public string? ScriptName { get; }

    /// <summary>Overrides the MSBuild <c>YueSnakeCaseByDefault</c> setting for enum member names.</summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>When true, exports enum values as lowercase/script-named strings instead of integers.</summary>
    public bool ExportAsStrings { get; set; }

    /// <summary>Optional logical category for LuaLS documentation.</summary>
    public string? Category { get; set; }
}

/// <summary>
/// Generates zero-reflection <see cref="Runtime.IYueTableModel{TSelf}"/> (<c>FromTable</c>, <c>TryFromTable</c>, <c>WriteToTable</c>)
/// and LuaLS DTO class annotations for a partial class, record, or struct.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class YueFromTableAttribute : Attribute
{
    public YueFromTableAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>Explicit LuaLS class name. Defaults to the C# type name.</summary>
    public string? ScriptName { get; }

    /// <summary>Overrides the MSBuild <c>YueSnakeCaseByDefault</c> setting for table keys.</summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>Optional logical category for LuaLS documentation.</summary>
    public string? Category { get; set; }
}

/// <summary>
/// Customizes how a specific property, field, method, or enum member is exported to scripts.
/// </summary>
[AttributeUsage(
    AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method,
    Inherited = false,
    AllowMultiple = false)]
public sealed class YueMemberAttribute : Attribute
{
    public YueMemberAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>Explicit script-side member name. Takes highest precedence over any naming convention.</summary>
    public string? ScriptName { get; }

    /// <summary>Forces the member to be read-only from script code.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Overrides class-level and MSBuild-level snake_case settings for this member.</summary>
    public bool SnakeCase { get; set; } = true;
}

/// <summary>
/// Excludes a public property, field, method, or enum member from YueScript export and LuaLS emission.
/// </summary>
[AttributeUsage(
    AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method,
    Inherited = false,
    AllowMultiple = false)]
public sealed class YueIgnoreAttribute : Attribute
{
}

/// <summary>
/// Exposes a constructor on a <see cref="YueExportAttribute"/> type as a script factory function (default <c>new</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Constructor, Inherited = false, AllowMultiple = false)]
public sealed class YueConstructorAttribute : Attribute
{
    public YueConstructorAttribute(string scriptName = "new")
    {
        ScriptName = string.IsNullOrWhiteSpace(scriptName) ? "new" : scriptName;
    }

    public string ScriptName { get; }
}

/// <summary>
/// Binds a method on an exported type to a Lua metamethod (e.g. <c>__tostring</c>, <c>__len</c>, <c>__call</c>).
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class YueMetamethodAttribute : Attribute
{
    public YueMetamethodAttribute(YueMetamethodKind kind)
    {
        Kind = kind;
    }

    public YueMetamethodKind Kind { get; }
}

/// <summary>
/// Binds a method on an exported type to a named event on <see cref="Runtime.IYueHookRegistry"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class YueHookAttribute : Attribute
{
    public YueHookAttribute(string eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            throw new ArgumentException("Event name cannot be null or whitespace.", nameof(eventName));
        }

        EventName = eventName;
    }

    /// <summary>Name of the event to subscribe to.</summary>
    public string EventName { get; }

    /// <summary>Execution priority. Higher values execute first.</summary>
    public int Priority { get; set; }

    /// <summary>Optional filter pattern (exact string or wildcard <c>*</c>) matched against event tags.</summary>
    public string? Filter { get; set; }
}

/// <summary>
/// Attaches structured documentation emitted into LuaLS <c>---@meta</c> comments.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum |
    AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method |
    AttributeTargets.Constructor | AttributeTargets.Parameter,
    Inherited = false,
    AllowMultiple = false)]
public sealed class YueDocAttribute : Attribute
{
    public YueDocAttribute(string summary)
    {
        Summary = summary;
    }

    public string Summary { get; }
    public string? Remarks { get; set; }
    public string? Example { get; set; }
}

/// <summary>
/// Constrains a string property, field, or parameter to a fixed set of allowed literal values.
/// Emits LuaLS string literal unions (e.g. <c>"idle" | "run"</c>) and generates runtime validation.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
public sealed class YueValuesAttribute : Attribute
{
    public YueValuesAttribute(params string[] allowedValues)
    {
        AllowedValues = allowedValues ?? [];
    }

    public string[] AllowedValues { get; }
}

/// <summary>
/// Constrains a numeric property, field, or parameter to an inclusive <c>[Min, Max]</c> range.
/// Generates compile-time bounds validation and LuaLS range hints.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
public sealed class YueRangeAttribute : Attribute
{
    public YueRangeAttribute(double min, double max)
    {
        Min = min;
        Max = max;
    }

    public double Min { get; }
    public double Max { get; }
}

/// <summary>
/// Marks a property or field on a <see cref="YueFromTableAttribute"/> DTO as required during Lua table deserialization.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
public sealed class YueRequiredAttribute : Attribute
{
}

/// <summary>
/// Declares an explicit fallback default value for <see cref="YueFromTableAttribute"/> deserialization and LuaLS docs.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, Inherited = false, AllowMultiple = false)]
public sealed class YueDefaultAttribute : Attribute
{
    public YueDefaultAttribute(object? value)
    {
        Value = value;
    }

    public object? Value { get; }
}

/// <summary>
/// Marks an exported type, enum, or member as deprecated in emitted LuaLS <c>---@deprecated</c> annotations.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum |
    AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method,
    Inherited = false,
    AllowMultiple = false)]
public sealed class YueDeprecatedAttribute : Attribute
{
    public YueDeprecatedAttribute(string? message = null)
    {
        Message = message;
    }

    public string? Message { get; }
}
