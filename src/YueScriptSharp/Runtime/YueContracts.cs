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
}

/// <summary>
/// Implemented automatically by the Roslyn incremental source generator for types marked with <c>[YueExport]</c>.
/// </summary>
public interface IYueExportable
{
    void BindTo(IYueBinder binder);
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
