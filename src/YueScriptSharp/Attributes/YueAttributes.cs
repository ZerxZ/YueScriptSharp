namespace YueScriptSharp.Attributes;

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

    /// <summary>
    /// Explicit script-side type name. When null or empty, the C# type name is used.
    /// </summary>
    public string? ScriptName { get; }

    /// <summary>
    /// When true, all exported fields and properties default to read-only from script code.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>
    /// Overrides the MSBuild <c>YueSnakeCaseByDefault</c> setting for members of this type.
    /// </summary>
    public bool SnakeCase { get; set; } = true;

    /// <summary>
    /// Optional logical category used for organizing LuaLS annotations or tooling.
    /// </summary>
    public string? Category { get; set; }
}

/// <summary>
/// Customizes how a specific property, field, or method is exported to scripts.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class YueMemberAttribute : Attribute
{
    public YueMemberAttribute(string? scriptName = null)
    {
        ScriptName = scriptName;
    }

    /// <summary>
    /// Explicit script-side member name. Takes highest precedence over any naming convention.
    /// </summary>
    public string? ScriptName { get; }

    /// <summary>
    /// Forces the member to be read-only from script code.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <summary>
    /// Overrides class-level and MSBuild-level snake_case settings for this member.
    /// </summary>
    public bool SnakeCase { get; set; } = true;
}

/// <summary>
/// Excludes a public property, field, or method from YueScript export and LuaLS emission.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class YueIgnoreAttribute : Attribute
{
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

    /// <summary>
    /// Name of the event to subscribe to.
    /// </summary>
    public string EventName { get; }

    /// <summary>
    /// Execution priority. Higher values execute first.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Optional filter pattern (exact string or wildcard <c>*</c>) matched against event tags.
    /// </summary>
    public string? Filter { get; set; }
}
