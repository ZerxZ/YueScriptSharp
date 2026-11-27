using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using YueScriptSharp.Generators.Models;

namespace YueScriptSharp.Generators
{
    /// <summary>
    /// Roslyn incremental source generator for <c>[YueExport]</c> types:
    /// emits compile-time <c>IYueExportable.BindTo</c>, <c>IYueHookable.BindHooks</c>,
    /// diagnostics <c>YUE001</c>/<c>YUE002</c>, and aggregated LuaLS <c>---@meta</c> definitions.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class YueExportGenerator : IIncrementalGenerator
    {
        private const string YueExportAttributeFullName = "YueScriptSharp.Attributes.YueExportAttribute";
        private const string YueMemberAttributeFullName = "YueScriptSharp.Attributes.YueMemberAttribute";
        private const string YueIgnoreAttributeFullName = "YueScriptSharp.Attributes.YueIgnoreAttribute";
        private const string YueHookAttributeFullName = "YueScriptSharp.Attributes.YueHookAttribute";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValueProvider<bool> globalSnakeCaseProvider =
                context.AnalyzerConfigOptionsProvider.Select(static (options, _) => ReadSnakeCaseDefault(options));

            IncrementalValuesProvider<ExportedTypeModel?> exportedTypes =
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    YueExportAttributeFullName,
                    predicate: static (node, _) => node is TypeDeclarationSyntax,
                    transform: static (ctx, ct) => ExtractTypeModel(ctx, ct));

            IncrementalValuesProvider<ExportedTypeModel> validModels =
                exportedTypes
                    .Where(static m => m is not null)
                    .Select(static (m, _) => m!);

            IncrementalValueProvider<(ImmutableArray<ExportedTypeModel> Types, bool GlobalSnakeCase)> combined =
                validModels.Collect().Combine(globalSnakeCaseProvider);

            context.RegisterSourceOutput(combined, static (spc, pair) => Execute(spc, pair.Types, pair.GlobalSnakeCase));
        }

        private static bool ReadSnakeCaseDefault(AnalyzerConfigOptionsProvider optionsProvider)
        {
            if (optionsProvider.GlobalOptions.TryGetValue("build_property.YueSnakeCaseByDefault", out string? raw) &&
                !string.IsNullOrWhiteSpace(raw))
            {
                if (string.Equals(raw.Trim(), "false", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw.Trim(), "0", StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw.Trim(), "1", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return true;
        }

        private static ExportedTypeModel? ExtractTypeModel(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
        {
            if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol ||
                ctx.TargetNode is not TypeDeclarationSyntax typeDecl)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            AttributeData? exportAttr = ctx.Attributes.FirstOrDefault(a =>
                string.Equals(a.AttributeClass?.ToDisplayString(), YueExportAttributeFullName, StringComparison.Ordinal));
            if (exportAttr is null)
            {
                return null;
            }

            bool isPartial = typeDecl.Modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword));

            string? explicitTypeName = GetConstructorStringArg(exportAttr, 0);
            string typeScriptName = !string.IsNullOrWhiteSpace(explicitTypeName)
                ? explicitTypeName!
                : typeSymbol.Name;

            bool typeReadOnly = GetNamedBoolArg(exportAttr, "ReadOnly", out bool hasTypeReadOnly) && hasTypeReadOnly;
            bool hasTypeSnakeCase = TryGetNamedBoolArg(exportAttr, "SnakeCase", out bool typeSnakeCase);
            string? category = GetNamedStringArg(exportAttr, "Category");

            string typeKeyword = typeDecl switch
            {
                RecordDeclarationSyntax rec when rec.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) => "record struct",
                RecordDeclarationSyntax => "record class",
                StructDeclarationSyntax => "struct",
                _ => "class"
            };

            string ns = typeSymbol.ContainingNamespace is { IsGlobalNamespace: false }
                ? typeSymbol.ContainingNamespace.ToDisplayString()
                : string.Empty;

            string fqTypeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var membersBuilder = ImmutableArray.CreateBuilder<ExportedMemberModel>();
            var hooksBuilder = ImmutableArray.CreateBuilder<ExportedHookModel>();

            foreach (ISymbol member in typeSymbol.GetMembers())
            {
                ct.ThrowIfCancellationRequested();

                if (member.IsImplicitlyDeclared)
                {
                    continue;
                }

                // Always inspect [YueHook] on methods (even if private/internal or also exported).
                if (member is IMethodSymbol hookMethod && hookMethod.MethodKind == MethodKind.Ordinary)
                {
                    foreach (AttributeData attr in hookMethod.GetAttributes())
                    {
                        if (!string.Equals(attr.AttributeClass?.ToDisplayString(), YueHookAttributeFullName, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string? eventName = GetConstructorStringArg(attr, 0);
                        if (string.IsNullOrWhiteSpace(eventName))
                        {
                            continue;
                        }

                        int priority = GetNamedIntArg(attr, "Priority");
                        string? filter = GetNamedStringArg(attr, "Filter");

                        hooksBuilder.Add(new ExportedHookModel(
                            MethodName: hookMethod.Name,
                            EventName: eventName!,
                            Priority: priority,
                            Filter: filter,
                            ReturnsVoid: hookMethod.ReturnsVoid,
                            ReturnTypeFullyQualified: hookMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            Parameters: ExtractParameters(hookMethod.Parameters)));
                    }
                }

                // Skip non-public members for script export unless explicitly marked with [YueMember].
                AttributeData? memberAttr = FindAttribute(member, YueMemberAttributeFullName);
                bool hasIgnoreAttr = FindAttribute(member, YueIgnoreAttributeFullName) is not null;

                if (hasIgnoreAttr)
                {
                    continue;
                }

                if (member.DeclaredAccessibility != Accessibility.Public && memberAttr is null)
                {
                    continue;
                }

                string? explicitMemberName = memberAttr is not null ? GetConstructorStringArg(memberAttr, 0) : null;
                bool memberSnakeCase = false;
                bool hasMemberSnakeCase = memberAttr is not null && TryGetNamedBoolArg(memberAttr, "SnakeCase", out memberSnakeCase);

                bool memberAttrReadOnly = memberAttr is not null &&
                    TryGetNamedBoolArg(memberAttr, "ReadOnly", out bool roVal) && roVal;

                if (member is IPropertySymbol prop && !prop.IsIndexer)
                {
                    bool canRead = prop.GetMethod is not null && prop.GetMethod.DeclaredAccessibility == Accessibility.Public;
                    bool canWrite = prop.SetMethod is not null &&
                                    !prop.SetMethod.IsInitOnly &&
                                    prop.SetMethod.DeclaredAccessibility == Accessibility.Public;
                    bool effectiveReadOnly = typeReadOnly || memberAttrReadOnly || !canWrite;

                    membersBuilder.Add(new ExportedMemberModel(
                        CSharpName: prop.Name,
                        Kind: ExportedMemberKind.Property,
                        TypeFullyQualified: prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        LuaType: MapToLuaType(prop.Type),
                        IsReadOnly: effectiveReadOnly,
                        CanRead: canRead,
                        CanWrite: canWrite && !effectiveReadOnly,
                        IsStatic: prop.IsStatic,
                        ReturnsVoid: false,
                        Parameters: EquatableArray<ParameterModel>.Empty,
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(prop.Locations.FirstOrDefault())));
                }
                else if (member is IFieldSymbol field)
                {
                    bool isConstOrReadOnly = field.IsReadOnly || field.IsConst;
                    bool effectiveReadOnly = typeReadOnly || memberAttrReadOnly || isConstOrReadOnly;

                    membersBuilder.Add(new ExportedMemberModel(
                        CSharpName: field.Name,
                        Kind: ExportedMemberKind.Field,
                        TypeFullyQualified: field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        LuaType: MapToLuaType(field.Type),
                        IsReadOnly: effectiveReadOnly,
                        CanRead: true,
                        CanWrite: !effectiveReadOnly,
                        IsStatic: field.IsStatic,
                        ReturnsVoid: false,
                        Parameters: EquatableArray<ParameterModel>.Empty,
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(field.Locations.FirstOrDefault())));
                }
                else if (member is IMethodSymbol method &&
                         method.MethodKind == MethodKind.Ordinary &&
                         !IsInterfaceBoilerplate(method))
                {
                    membersBuilder.Add(new ExportedMemberModel(
                        CSharpName: method.Name,
                        Kind: ExportedMemberKind.Method,
                        TypeFullyQualified: method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        LuaType: MapToLuaType(method.ReturnType),
                        IsReadOnly: true,
                        CanRead: false,
                        CanWrite: false,
                        IsStatic: method.IsStatic,
                        ReturnsVoid: method.ReturnsVoid,
                        Parameters: ExtractParameters(method.Parameters),
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(method.Locations.FirstOrDefault())));
                }
            }

            return new ExportedTypeModel(
                Namespace: ns,
                TypeName: typeSymbol.Name,
                TypeDeclarationKeyword: typeKeyword,
                FullyQualifiedTypeName: fqTypeName,
                ScriptName: typeScriptName,
                Category: category,
                IsReadOnly: typeReadOnly,
                IsPartial: isPartial,
                HasTypeSnakeCase: hasTypeSnakeCase,
                TypeSnakeCase: typeSnakeCase,
                Location: DiagnosticLocationInfo.FromLocation(typeDecl.Identifier.GetLocation()),
                Members: new EquatableArray<ExportedMemberModel>(membersBuilder.ToImmutable()),
                Hooks: new EquatableArray<ExportedHookModel>(hooksBuilder.ToImmutable()));
        }

        private static void Execute(
            SourceProductionContext context,
            ImmutableArray<ExportedTypeModel> rawTypes,
            bool globalSnakeCase)
        {
            if (rawTypes.IsDefaultOrEmpty)
            {
                return;
            }

            var resolvedValidTypes = new List<ExportedTypeModel>(rawTypes.Length);
            var seenTypeNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (ExportedTypeModel type in rawTypes)
            {
                // Avoid duplicate generation if a partial class appears across multiple files.
                if (!seenTypeNames.Add(type.FullyQualifiedTypeName))
                {
                    continue;
                }

                if (!type.IsPartial)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.ExportedTypeMustBePartial,
                        type.Location.ToLocation(),
                        type.TypeName));
                    continue;
                }

                // Resolve ScriptName for every member using precedence:
                // Explicit Name > Member SnakeCase > Class SnakeCase > MSBuild YueSnakeCaseByDefault
                var resolvedMembers = new List<ExportedMemberModel>(type.Members.Length);
                foreach (ExportedMemberModel member in type.Members)
                {
                    string scriptName = ResolveScriptName(member, type, globalSnakeCase);
                    resolvedMembers.Add(member with { ResolvedScriptName = scriptName });
                }

                // Detect YUE002 collisions on ResolvedScriptName.
                // Standard C# method overloads (all Method + same CSharpName) are allowed and map to LuaLS ---@overload.
                // Any collision across different C# names OR mixed member kinds is reported as YUE002 and excluded.
                var conflictingScriptNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (IGrouping<string, ExportedMemberModel> group in resolvedMembers.GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
                {
                    List<ExportedMemberModel> items = group.ToList();
                    if (items.Count <= 1)
                    {
                        continue;
                    }

                    bool isValidMethodOverloadGroup =
                        items.All(m => m.Kind == ExportedMemberKind.Method) &&
                        items.Select(m => m.CSharpName).Distinct(StringComparer.Ordinal).Count() == 1;

                    if (isValidMethodOverloadGroup)
                    {
                        continue;
                    }

                    conflictingScriptNames.Add(group.Key);
                    string collidingMemberNames = string.Join(", ", items.Select(m => m.CSharpName).Distinct(StringComparer.Ordinal));
                    Location diagLocation = items[0].Location.ToLocation();
                    if (diagLocation == Location.None)
                    {
                        diagLocation = type.Location.ToLocation();
                    }

                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.DuplicateScriptMemberName,
                        diagLocation,
                        type.TypeName,
                        group.Key,
                        collidingMemberNames));
                }

                ImmutableArray<ExportedMemberModel> filteredMembers = resolvedMembers
                    .Where(m => !conflictingScriptNames.Contains(m.ResolvedScriptName))
                    .ToImmutableArray();

                ExportedTypeModel resolvedType = type with
                {
                    Members = new EquatableArray<ExportedMemberModel>(filteredMembers)
                };

                resolvedValidTypes.Add(resolvedType);

                string hintName = SanitizeHintName(resolvedType.FullyQualifiedTypeName) + ".YueExport.g.cs";
                string generatedCode = EmitPartialBindingSource(resolvedType);
                context.AddSource(hintName, generatedCode);
            }

            if (resolvedValidTypes.Count > 0)
            {
                string luaLsContent = LuaLsAnnotationEmitter.EmitFile(resolvedValidTypes);
                context.AddSource("YueLuaLsDefinitions.g.cs", EmitLuaLsDefinitionsClass(luaLsContent));
            }
        }

        private static string ResolveScriptName(
            ExportedMemberModel member,
            ExportedTypeModel type,
            bool globalSnakeCase)
        {
            if (!string.IsNullOrWhiteSpace(member.ExplicitScriptName))
            {
                return member.ExplicitScriptName!;
            }

            bool useSnakeCase = member.HasMemberSnakeCase
                ? member.MemberSnakeCase
                : type.HasTypeSnakeCase
                    ? type.TypeSnakeCase
                    : globalSnakeCase;

            return useSnakeCase
                ? NamingConverter.ToSnakeCase(member.CSharpName)
                : member.CSharpName;
        }

        private static string EmitPartialBindingSource(ExportedTypeModel type)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            string indent = string.Empty;
            if (!string.IsNullOrEmpty(type.Namespace))
            {
                sb.Append("namespace ").AppendLine(type.Namespace);
                sb.AppendLine("{");
                indent = "    ";
            }

            string interfaces = type.Hooks.IsEmpty
                ? "global::YueScriptSharp.Runtime.IYueExportable"
                : "global::YueScriptSharp.Runtime.IYueExportable, global::YueScriptSharp.Runtime.IYueHookable";

            sb.Append(indent)
              .Append("partial ")
              .Append(type.TypeDeclarationKeyword)
              .Append(' ')
              .Append(type.TypeName)
              .Append(" : ")
              .AppendLine(interfaces);
            sb.Append(indent).AppendLine("{");

            string memberIndent = indent + "    ";
            string bodyIndent = indent + "        ";

            // Emit BindTo
            sb.Append(memberIndent)
              .AppendLine("public void BindTo(global::YueScriptSharp.Runtime.IYueBinder binder)");
            sb.Append(memberIndent).AppendLine("{");
            sb.Append(bodyIndent)
              .Append("global::System.ArgumentNullException.ThrowIfNull(binder);")
              .AppendLine();
            sb.Append(bodyIndent)
              .Append("binder.BeginType(")
              .Append(Quote(type.ScriptName))
              .Append(", ")
              .Append(type.Category is null ? "null" : Quote(type.Category))
              .Append(", ")
              .Append(type.IsReadOnly ? "true" : "false")
              .AppendLine(");");

            // Properties and Fields
            foreach (ExportedMemberModel member in type.Members)
            {
                if (member.Kind == ExportedMemberKind.Method)
                {
                    continue;
                }

                string target = member.IsStatic ? type.FullyQualifiedTypeName : "this";
                string bindMethodName = member.Kind == ExportedMemberKind.Property ? "BindProperty" : "BindField";
                string getter = member.CanRead
                    ? $"() => {target}.{member.CSharpName}"
                    : "() => null";
                string setter = "null";
                if (member.CanWrite && !member.IsReadOnly)
                {
                    string nonNullType = StripNullableReferenceSuffix(member.TypeFullyQualified);
                    setter = $"value => {target}.{member.CSharpName} = value is null ? default! : (value is {nonNullType} typed ? typed : ({member.TypeFullyQualified})global::System.Convert.ChangeType(value, global::System.Nullable.GetUnderlyingType(typeof({nonNullType})) ?? typeof({nonNullType}), global::System.Globalization.CultureInfo.InvariantCulture))";
                }

                sb.Append(bodyIndent)
                  .Append("binder.")
                  .Append(bindMethodName)
                  .Append('(')
                  .Append(Quote(type.ScriptName))
                  .Append(", ")
                  .Append(Quote(member.ResolvedScriptName))
                  .Append(", ")
                  .Append(getter)
                  .Append(", ")
                  .Append(setter)
                  .Append(", ")
                  .Append(member.IsReadOnly ? "true" : "false")
                  .AppendLine(");");
            }

            // Methods (grouped for overload support)
            foreach (IGrouping<string, ExportedMemberModel> methodGroup in type.Members
                         .Where(m => m.Kind == ExportedMemberKind.Method)
                         .GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
            {
                List<ExportedMemberModel> overloads = methodGroup.ToList();
                if (overloads.Count == 1)
                {
                    ExportedMemberModel m = overloads[0];
                    string target = m.IsStatic ? type.FullyQualifiedTypeName : "this";
                    string delegateType = BuildDelegateType(m.Parameters, m.ReturnsVoid, m.TypeFullyQualified);

                    sb.Append(bodyIndent)
                      .Append("binder.BindMethod(")
                      .Append(Quote(type.ScriptName))
                      .Append(", ")
                      .Append(Quote(m.ResolvedScriptName))
                      .Append(", (")
                      .Append(delegateType)
                      .Append(")")
                      .Append(target)
                      .Append('.')
                      .Append(m.CSharpName)
                      .AppendLine(");");
                }
                else
                {
                    EmitOverloadedMethodBinding(sb, bodyIndent, type, methodGroup.Key, overloads);
                }
            }

            sb.Append(bodyIndent)
              .Append("binder.EndType(")
              .Append(Quote(type.ScriptName))
              .AppendLine(");");
            sb.Append(memberIndent).AppendLine("}");

            // Emit BindHooks when [YueHook] attributes are present.
            if (!type.Hooks.IsEmpty)
            {
                sb.AppendLine();
                sb.Append(memberIndent)
                  .AppendLine("public void BindHooks(global::YueScriptSharp.Runtime.IYueHookRegistry registry)");
                sb.Append(memberIndent).AppendLine("{");
                sb.Append(bodyIndent)
                  .AppendLine("global::System.ArgumentNullException.ThrowIfNull(registry);");

                foreach (ExportedHookModel hook in type.Hooks)
                {
                    string delegateType = BuildDelegateType(hook.Parameters, hook.ReturnsVoid, hook.ReturnTypeFullyQualified);
                    sb.Append(bodyIndent)
                      .Append("registry.RegisterHook(")
                      .Append(Quote(hook.EventName))
                      .Append(", (")
                      .Append(delegateType)
                      .Append(")this.")
                      .Append(hook.MethodName)
                      .Append(", ")
                      .Append(hook.Priority.ToString(CultureInfo.InvariantCulture))
                      .Append(", ")
                      .Append(hook.Filter is null ? "null" : Quote(hook.Filter))
                      .AppendLine(");");
                }

                sb.Append(memberIndent).AppendLine("}");
            }

            sb.Append(indent).AppendLine("}");

            if (!string.IsNullOrEmpty(type.Namespace))
            {
                sb.AppendLine("}");
            }

            return sb.ToString();
        }

        private static void EmitOverloadedMethodBinding(
            StringBuilder sb,
            string indent,
            ExportedTypeModel type,
            string scriptName,
            List<ExportedMemberModel> overloads)
        {
            sb.Append(indent)
              .Append("binder.BindMethod(")
              .Append(Quote(type.ScriptName))
              .Append(", ")
              .Append(Quote(scriptName))
              .AppendLine(", (global::System.Func<object?[], object?>)(args =>");
            sb.Append(indent).AppendLine("{");

            string innerIndent = indent + "    ";
            foreach (ExportedMemberModel overload in overloads.OrderByDescending(o => o.Parameters.Length))
            {
                string target = overload.IsStatic ? type.FullyQualifiedTypeName : "this";
                int paramCount = overload.Parameters.Length;

                sb.Append(innerIndent)
                  .Append("if (args.Length == ")
                  .Append(paramCount.ToString(CultureInfo.InvariantCulture))
                  .AppendLine(")");
                sb.Append(innerIndent).AppendLine("{");

                var argExprs = new List<string>(paramCount);
                for (int i = 0; i < paramCount; i++)
                {
                    ParameterModel p = overload.Parameters[i];
                    string nonNullParamType = StripNullableReferenceSuffix(p.TypeFullyQualified);
                    argExprs.Add($"args[{i}] is null ? default! : (args[{i}] is {nonNullParamType} p{i} ? p{i} : ({p.TypeFullyQualified})global::System.Convert.ChangeType(args[{i}]!, global::System.Nullable.GetUnderlyingType(typeof({nonNullParamType})) ?? typeof({nonNullParamType}), global::System.Globalization.CultureInfo.InvariantCulture))");
                }

                string call = $"{target}.{overload.CSharpName}({string.Join(", ", argExprs)})";
                if (overload.ReturnsVoid)
                {
                    sb.Append(innerIndent).Append("    ").Append(call).AppendLine(";");
                    sb.Append(innerIndent).AppendLine("    return null;");
                }
                else
                {
                    sb.Append(innerIndent).Append("    return ").Append(call).AppendLine(";");
                }

                sb.Append(innerIndent).AppendLine("}");
            }

            sb.Append(innerIndent)
              .Append("throw new global::System.ArgumentException(")
              .Append(Quote($"No matching overload for '{type.ScriptName}.{scriptName}' with the provided argument count."))
              .AppendLine(");");
            sb.Append(indent).AppendLine("}));");
        }

        private static string EmitLuaLsDefinitionsClass(string luaLsContent)
        {
            string escaped = luaLsContent.Replace("\"", "\"\"");
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("namespace YueScriptSharp.Generated");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Contains compile-time generated LuaLS <c>---@meta</c> annotations for all <c>[YueExport]</c> types.");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    internal static class YueLuaLsDefinitions");
            sb.AppendLine("    {");
            sb.Append("        public const string Content = @\"").Append(escaped).AppendLine("\";");
            sb.AppendLine();
            sb.AppendLine("        public static void WriteToFile(string filePath)");
            sb.AppendLine("        {");
            sb.AppendLine("            string? directory = global::System.IO.Path.GetDirectoryName(filePath);");
            sb.AppendLine("            if (!string.IsNullOrEmpty(directory))");
            sb.AppendLine("            {");
            sb.AppendLine("                global::System.IO.Directory.CreateDirectory(directory);");
            sb.AppendLine("            }");
            sb.AppendLine("            global::System.IO.File.WriteAllText(filePath, Content, global::System.Text.Encoding.UTF8);");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string BuildDelegateType(
            EquatableArray<ParameterModel> parameters,
            bool returnsVoid,
            string returnTypeFq)
        {
            if (returnsVoid)
            {
                if (parameters.IsEmpty)
                {
                    return "global::System.Action";
                }

                return "global::System.Action<" + string.Join(", ", parameters.Select(p => p.TypeFullyQualified)) + ">";
            }

            var typeArgs = new List<string>(parameters.Length + 1);
            foreach (ParameterModel p in parameters)
            {
                typeArgs.Add(p.TypeFullyQualified);
            }

            typeArgs.Add(returnTypeFq);
            return "global::System.Func<" + string.Join(", ", typeArgs) + ">";
        }

        private static EquatableArray<ParameterModel> ExtractParameters(ImmutableArray<IParameterSymbol> parameters)
        {
            if (parameters.IsDefaultOrEmpty)
            {
                return EquatableArray<ParameterModel>.Empty;
            }

            var builder = ImmutableArray.CreateBuilder<ParameterModel>(parameters.Length);
            foreach (IParameterSymbol p in parameters)
            {
                bool isNullable = p.NullableAnnotation == NullableAnnotation.Annotated ||
                                  p.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

                builder.Add(new ParameterModel(
                    Name: p.Name,
                    TypeFullyQualified: p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    LuaType: MapToLuaType(p.Type),
                    IsNullable: isNullable,
                    HasDefaultValue: p.HasExplicitDefaultValue,
                    DefaultValueText: p.HasExplicitDefaultValue ? FormatDefaultValue(p.ExplicitDefaultValue) : null,
                    IsParams: p.IsParams));
            }

            return new EquatableArray<ParameterModel>(builder.ToImmutable());
        }

        private static string FormatDefaultValue(object? value)
        {
            return value switch
            {
                null => "nil",
                bool b => b ? "true" : "false",
                string s => Quote(s),
                char c => Quote(c.ToString()),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "nil"
            };
        }

        private static string MapToLuaType(ITypeSymbol type)
        {
            bool isNullableAnnotated = type.NullableAnnotation == NullableAnnotation.Annotated;

            if (type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                named.TypeArguments.Length == 1)
            {
                return MapToLuaTypeCore(named.TypeArguments[0]) + "?";
            }

            string core = MapToLuaTypeCore(type);
            if (isNullableAnnotated && !core.EndsWith("?", StringComparison.Ordinal) && core != "any")
            {
                return core + "?";
            }

            return core;
        }

        private static string MapToLuaTypeCore(ITypeSymbol type)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Void:
                    return "nil";
                case SpecialType.System_Boolean:
                    return "boolean";
                case SpecialType.System_SByte:
                case SpecialType.System_Byte:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                    return "integer";
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_Decimal:
                    return "number";
                case SpecialType.System_String:
                case SpecialType.System_Char:
                    return "string";
                case SpecialType.System_Object:
                    return "any";
            }

            if (type is IArrayTypeSymbol arrayType)
            {
                return MapToLuaTypeCore(arrayType.ElementType) + "[]";
            }

            if (type is INamedTypeSymbol named)
            {
                string fullName = named.OriginalDefinition.ToDisplayString();
                if (fullName == "YueScriptSharp.Runtime.YueObject")
                {
                    return "table";
                }

                if (named.TypeKind == TypeKind.Enum)
                {
                    return "integer";
                }

                if (named.IsGenericType)
                {
                    string metaName = named.ConstructedFrom.ToDisplayString();
                    if ((metaName.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IDictionary<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IReadOnlyDictionary<", StringComparison.Ordinal)) &&
                        named.TypeArguments.Length == 2)
                    {
                        return $"table<{MapToLuaTypeCore(named.TypeArguments[0])}, {MapToLuaTypeCore(named.TypeArguments[1])}>";
                    }

                    if ((metaName.StartsWith("System.Collections.Generic.List<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IList<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IEnumerable<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IReadOnlyList<", StringComparison.Ordinal) ||
                         metaName.StartsWith("System.Collections.Generic.IReadOnlyCollection<", StringComparison.Ordinal)) &&
                        named.TypeArguments.Length == 1)
                    {
                        return MapToLuaTypeCore(named.TypeArguments[0]) + "[]";
                    }

                    if (metaName.StartsWith("System.Action<", StringComparison.Ordinal) ||
                        metaName.StartsWith("System.Func<", StringComparison.Ordinal))
                    {
                        return "function";
                    }
                }

                if (fullName == "System.Action")
                {
                    return "function";
                }

                return named.Name;
            }

            return "any";
        }

        private static bool IsInterfaceBoilerplate(IMethodSymbol method)
        {
            return method.Name == "BindTo" || method.Name == "BindHooks";
        }

        private static AttributeData? FindAttribute(ISymbol symbol, string fullMetadataName)
        {
            foreach (AttributeData attr in symbol.GetAttributes())
            {
                if (string.Equals(attr.AttributeClass?.ToDisplayString(), fullMetadataName, StringComparison.Ordinal))
                {
                    return attr;
                }
            }

            return null;
        }

        private static string? GetConstructorStringArg(AttributeData attr, int index)
        {
            if (attr.ConstructorArguments.Length > index &&
                attr.ConstructorArguments[index].Value is string str)
            {
                return str;
            }

            return null;
        }

        private static string? GetNamedStringArg(AttributeData attr, string name)
        {
            foreach (KeyValuePair<string, TypedConstant> kv in attr.NamedArguments)
            {
                if (string.Equals(kv.Key, name, StringComparison.Ordinal) && kv.Value.Value is string str)
                {
                    return str;
                }
            }

            return null;
        }

        private static int GetNamedIntArg(AttributeData attr, string name)
        {
            foreach (KeyValuePair<string, TypedConstant> kv in attr.NamedArguments)
            {
                if (string.Equals(kv.Key, name, StringComparison.Ordinal) && kv.Value.Value is int i)
                {
                    return i;
                }
            }

            return 0;
        }

        private static bool GetNamedBoolArg(AttributeData attr, string name, out bool found)
        {
            found = TryGetNamedBoolArg(attr, name, out bool value);
            return value;
        }

        private static bool TryGetNamedBoolArg(AttributeData attr, string name, out bool value)
        {
            foreach (KeyValuePair<string, TypedConstant> kv in attr.NamedArguments)
            {
                if (string.Equals(kv.Key, name, StringComparison.Ordinal) && kv.Value.Value is bool b)
                {
                    value = b;
                    return true;
                }
            }

            value = false;
            return false;
        }

        private static string Quote(string value)
        {
            return SymbolDisplay.FormatLiteral(value, quote: true);
        }

        private static string StripNullableReferenceSuffix(string fqType)
        {
            // Keep value-type Nullable<T> intact (Roslyn formats Nullable<int> as "int?" or "global::System.Nullable<int>").
            // For reference types with nullable annotation (e.g. "string?"), strip trailing '?' so typeof(...) and `is` compile cleanly.
            if (!fqType.EndsWith("?", StringComparison.Ordinal))
            {
                return fqType;
            }

            string core = fqType.Substring(0, fqType.Length - 1);
            switch (core)
            {
                case "bool":
                case "byte":
                case "sbyte":
                case "short":
                case "ushort":
                case "int":
                case "uint":
                case "long":
                case "ulong":
                case "float":
                case "double":
                case "decimal":
                case "char":
                    return fqType;
                default:
                    return core;
            }
        }

        private static string SanitizeHintName(string fqName)
        {
            return fqName
                .Replace("global::", string.Empty)
                .Replace('.', '_')
                .Replace('<', '_')
                .Replace('>', '_')
                .Replace(',', '_')
                .Replace(' ', '_');
        }
    }
}
