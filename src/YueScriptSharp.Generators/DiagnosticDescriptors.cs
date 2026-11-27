using Microsoft.CodeAnalysis;

namespace YueScriptSharp.Generators
{
    public static class DiagnosticDescriptors
    {
        private const string Category = "YueScriptSharp";

        public static readonly DiagnosticDescriptor ExportedTypeMustBePartial = new DiagnosticDescriptor(
            id: "YUE001",
            title: "Exported type must be declared partial",
            messageFormat: "Type '{0}' is marked with [YueExport] and must be declared as 'partial'",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Types decorated with [YueExport] require the 'partial' modifier so YueScriptSharp can generate compile-time binding implementations.");

        public static readonly DiagnosticDescriptor DuplicateScriptMemberName = new DiagnosticDescriptor(
            id: "YUE002",
            title: "Duplicate exported script member name",
            messageFormat: "Type '{0}' exports multiple members with the same script name '{1}': {2}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Each distinct exported member on a [YueExport] type must resolve to a unique script name. Conflicting members are excluded from generated bindings.");
    }
}
