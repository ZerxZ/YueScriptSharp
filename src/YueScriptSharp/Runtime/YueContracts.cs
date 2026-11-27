namespace YueScriptSharp.Runtime;

/// <summary>
/// Receives compile-time generated member bindings from <see cref="IYueExportable"/> implementations.
/// </summary>
public interface IYueBinder
{
    void BeginType(string scriptName, string? category = null, bool isReadOnly = false);
    void BindProperty(string typeScriptName, string memberScriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly);
    void BindField(string typeScriptName, string memberScriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly);
    void BindMethod(string typeScriptName, string memberScriptName, Delegate handler);
    void EndType(string scriptName);

    /// <summary>Binds a Lua metamethod (e.g. <c>__tostring</c>, <c>__len</c>, <c>__call</c>) on an exported type.</summary>
    void BindMetamethod(string typeScriptName, string metamethodName, Delegate handler) { }

    /// <summary>Registers a top-level function directly into the Lua global environment (<c>_G</c>).</summary>
    void BindGlobalFunction(string scriptName, Delegate handler) { }

    /// <summary>Registers a top-level value/constant directly into the Lua global environment (<c>_G</c>).</summary>
    void BindGlobalValue(string scriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly) { }
}

/// <summary>
/// Implemented automatically by the Roslyn incremental source generator for types marked with
/// <c>[YueExport]</c>, <c>[YueGlobal]</c>, or <c>[YueEnum]</c>.
/// </summary>
public interface IYueExportable
{
    void BindTo(IYueBinder binder);
}

/// <summary>
/// Implemented automatically by <c>YueTableModelGenerator</c> for types marked with <c>[YueFromTable]</c>.
/// Enables zero-reflection Lua table to C# DTO deserialization and write-back.
/// </summary>
public interface IYueTableModel<TSelf>
    where TSelf : IYueTableModel<TSelf>
{
    static abstract TSelf FromTable(YueObject table);
    static abstract bool TryFromTable(YueObject table, out TSelf? result, out string? error);
    void WriteToTable(YueObject table);
}

/// <summary>
/// Registers event hooks declared via <c>[YueHook]</c>.
/// </summary>
public interface IYueHookRegistry
{
    IDisposable RegisterHook(string eventName, Delegate handler, int priority = 0, string? filter = null);
}

/// <summary>
/// Implemented automatically by the source generator when an exported type declares <c>[YueHook]</c> methods.
/// </summary>
public interface IYueHookable
{
    void BindHooks(IYueHookRegistry registry);
}
