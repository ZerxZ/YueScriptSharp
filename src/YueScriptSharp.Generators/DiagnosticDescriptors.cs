using Microsoft.CodeAnalysis;

namespace YueScriptSharp.Generators
{
    public static class DiagnosticDescriptors
    {
        private const string Category = "YueScriptSharp";

        public static readonly DiagnosticDescriptor ExportedTypeMustBePartial = new DiagnosticDescriptor(
            id: "YUE001",
            title: "Exported type must be declared partial",
            messageFormat: "Type '{0}' is marked with [YueExport] or [YueGlobal] and must be declared as 'partial'",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Types decorated with [YueExport] or [YueGlobal] require the 'partial' modifier so YueScriptSharp can generate compile-time binding implementations.");

        public static readonly DiagnosticDescriptor DuplicateScriptMemberName = new DiagnosticDescriptor(
            id: "YUE002",
            title: "Duplicate exported script member name",
            messageFormat: "Type '{0}' exports multiple members with the same script name '{1}': {2}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Each distinct exported member must resolve to a unique script name. Conflicting members are excluded from generated bindings.");

        public static readonly DiagnosticDescriptor UnsupportedExportType = new DiagnosticDescriptor(
            id: "YUE003",
            title: "Unsupported type for YueScript generation",
            messageFormat: "Type '{0}' cannot be used with YueScript generation because {1}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Open generic types and ref structs cannot be exported or deserialized by YueScriptSharp source generators.");

        public static readonly DiagnosticDescriptor TableModelMustBePartialNonStatic = new DiagnosticDescriptor(
            id: "YUE004",
            title: "YueFromTable type must be a non-static partial type",
            messageFormat: "Type '{0}' is marked with [YueFromTable] and must be a non-static 'partial' class or struct",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Types decorated with [YueFromTable] must be non-static partial classes, records, or structs so IYueTableModel<T> can be generated.");

        public static readonly DiagnosticDescriptor InvalidRangeAttribute = new DiagnosticDescriptor(
            id: "YUE005",
            title: "Invalid YueRange constraint",
            messageFormat: "Member '{0}' has an invalid [YueRange] attribute: {1}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "[YueRange(min, max)] requires min <= max and must be applied to a numeric property, field, or parameter.");

        public static readonly DiagnosticDescriptor InvalidMetamethod = new DiagnosticDescriptor(
            id: "YUE006",
            title: "Invalid or duplicate YueMetamethod declaration",
            messageFormat: "Type '{0}' has an invalid [YueMetamethod({1})] on '{2}': {3}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Each Lua metamethod kind may only be bound once per exported type and must match its expected arity.");
    }
}
