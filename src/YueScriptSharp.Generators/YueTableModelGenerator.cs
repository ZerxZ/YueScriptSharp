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
using YueScriptSharp.Generators.Internal;
using YueScriptSharp.Generators.Models;

namespace YueScriptSharp.Generators
{
    /// <summary>
    /// Roslyn incremental source generator for <c>[YueFromTable]</c> DTO classes/structs/records:
    /// emits zero-reflection <c>IYueTableModel&lt;T&gt;</c> (<c>FromTable</c>, <c>TryFromTable</c>, <c>WriteToTable</c>)
    /// supporting <c>[YueRequired]</c>, <c>[YueDefault]</c>, <c>[YueRange]</c>, <c>[YueValues]</c>, enums, nested DTOs,
    /// and LuaLS <c>---@class</c> declarations (<c>YueTableModelLuaLsDefinitions</c>).
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class YueTableModelGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValueProvider<bool> globalSnakeCaseProvider =
                context.AnalyzerConfigOptionsProvider.Select(static (options, _) => GeneratorHelpers.ReadSnakeCaseDefault(options));

            IncrementalValuesProvider<TableModelDescriptor> models =
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    GeneratorHelpers.YueFromTableAttributeFullName,
                    predicate: static (node, _) => node is TypeDeclarationSyntax,
                    transform: static (ctx, ct) => ExtractTableModel(ctx, ct))
                .Where(static m => m is not null)
                .Select(static (m, _) => m!);

            IncrementalValueProvider<(ImmutableArray<TableModelDescriptor> Models, bool GlobalSnakeCase)> combined =
                models.Collect().Combine(globalSnakeCaseProvider);

            context.RegisterSourceOutput(combined, static (spc, pair) => Execute(spc, pair.Models, pair.GlobalSnakeCase));
        }

        private static TableModelDescriptor? ExtractTableModel(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
        {
            if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol ||
                ctx.TargetNode is not TypeDeclarationSyntax typeDecl)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            AttributeData? attr = ctx.Attributes.FirstOrDefault(a =>
                string.Equals(a.AttributeClass?.ToDisplayString(), GeneratorHelpers.YueFromTableAttributeFullName, StringComparison.Ordinal));
            if (attr is null)
            {
                return null;
            }

            bool isPartial = typeDecl.Modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword));
            string? explicitName = GeneratorHelpers.GetConstructorStringArg(attr, 0);
            string scriptName = !string.IsNullOrWhiteSpace(explicitName) ? explicitName! : typeSymbol.Name;
            bool hasSnakeCase = GeneratorHelpers.TryGetNamedBoolArg(attr, "SnakeCase", out bool snakeCase);
            string? category = GeneratorHelpers.GetNamedStringArg(attr, "Category");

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

            var fieldsBuilder = ImmutableArray.CreateBuilder<TableFieldModel>();

            foreach (ISymbol member in typeSymbol.GetMembers())
            {
                if (member.IsImplicitlyDeclared || member.IsStatic)
                {
                    continue;
                }

                if (GeneratorHelpers.FindAttribute(member, GeneratorHelpers.YueIgnoreAttributeFullName) is not null)
                {
                    continue;
                }

                ITypeSymbol? memberType = null;
                bool isProperty = false;

                if (member is IPropertySymbol prop &&
                    !prop.IsIndexer &&
                    prop.DeclaredAccessibility == Accessibility.Public &&
                    prop.SetMethod is not null &&
                    prop.SetMethod.DeclaredAccessibility == Accessibility.Public)
                {
                    memberType = prop.Type;
                    isProperty = true;
                }
                else if (member is IFieldSymbol field &&
                         field.DeclaredAccessibility == Accessibility.Public &&
                         !field.IsReadOnly &&
                         !field.IsConst)
                {
                    memberType = field.Type;
                    isProperty = false;
                }

                if (memberType is null)
                {
                    continue;
                }

                AttributeData? memberAttr = GeneratorHelpers.FindAttribute(member, GeneratorHelpers.YueMemberAttributeFullName);
                string? explicitMemberName = memberAttr is not null ? GeneratorHelpers.GetConstructorStringArg(memberAttr, 0) : null;
                bool memberSnakeCase = false;
                bool hasMemberSnakeCase = memberAttr is not null && GeneratorHelpers.TryGetNamedBoolArg(memberAttr, "SnakeCase", out memberSnakeCase);

                bool isNullable = memberType.NullableAnnotation == NullableAnnotation.Annotated ||
                                  memberType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                ITypeSymbol unwrapped = memberType is INamedTypeSymbol n &&
                                        n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                                        n.TypeArguments.Length == 1
                    ? n.TypeArguments[0]
                    : memberType;

                bool isNestedTableModel = unwrapped is INamedTypeSymbol nestedNamed &&
                                          GeneratorHelpers.FindAttribute(nestedNamed, GeneratorHelpers.YueFromTableAttributeFullName) is not null;

                bool isRequired = GeneratorHelpers.FindAttribute(member, GeneratorHelpers.YueRequiredAttributeFullName) is not null;
                (bool hasDef, string? defCs, string? defLua) = GeneratorHelpers.ExtractDefaultAttribute(member);

                fieldsBuilder.Add(new TableFieldModel(
                    CSharpName: member.Name,
                    IsProperty: isProperty,
                    TypeFullyQualified: memberType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    NonNullableTypeFullyQualified: unwrapped.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    LuaType: GeneratorHelpers.MapToLuaType(memberType),
                    IsNullable: isNullable,
                    IsValueType: unwrapped.IsValueType,
                    IsEnum: unwrapped.TypeKind == TypeKind.Enum,
                    IsNestedTableModel: isNestedTableModel,
                    IsRequired: isRequired,
                    HasDefaultValue: hasDef,
                    DefaultValueCSharpLiteral: defCs,
                    DefaultValueLuaLiteral: defLua,
                    ExplicitScriptName: explicitMemberName,
                    HasMemberSnakeCase: hasMemberSnakeCase,
                    MemberSnakeCase: memberSnakeCase,
                    AllowedValues: GeneratorHelpers.ExtractAllowedValues(member),
                    Range: GeneratorHelpers.ExtractRange(member, memberType),
                    Doc: GeneratorHelpers.ExtractDoc(member),
                    Location: DiagnosticLocationInfo.FromLocation(member.Locations.FirstOrDefault())));
            }

            return new TableModelDescriptor(
                Namespace: ns,
                TypeName: typeSymbol.Name,
                TypeDeclarationKeyword: typeKeyword,
                FullyQualifiedTypeName: typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                ScriptName: scriptName,
                Category: category,
                IsPartial: isPartial,
                IsStatic: typeSymbol.IsStatic,
                IsGeneric: typeSymbol.IsGenericType,
                IsRefLike: typeSymbol.IsRefLikeType,
                IsValueType: typeSymbol.IsValueType,
                HasTypeSnakeCase: hasSnakeCase,
                TypeSnakeCase: snakeCase,
                Doc: GeneratorHelpers.ExtractDoc(typeSymbol),
                Location: DiagnosticLocationInfo.FromLocation(typeDecl.Identifier.GetLocation()),
                Fields: new EquatableArray<TableFieldModel>(fieldsBuilder.ToImmutable()));
        }

        private static void Execute(
            SourceProductionContext context,
            ImmutableArray<TableModelDescriptor> rawModels,
            bool globalSnakeCase)
        {
            if (rawModels.IsDefaultOrEmpty)
            {
                return;
            }

            var resolvedModels = new List<TableModelDescriptor>(rawModels.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (TableModelDescriptor model in rawModels)
            {
                if (!seen.Add(model.FullyQualifiedTypeName))
                {
                    continue;
                }

                if (model.IsGeneric)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.UnsupportedExportType,
                        model.Location.ToLocation(),
                        model.TypeName,
                        "open generic types are not supported"));
                    continue;
                }

                if (model.IsRefLike)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.UnsupportedExportType,
                        model.Location.ToLocation(),
                        model.TypeName,
                        "ref structs cannot be deserialized via IYueTableModel<T>"));
                    continue;
                }

                if (!model.IsPartial || model.IsStatic)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.TableModelMustBePartialNonStatic,
                        model.Location.ToLocation(),
                        model.TypeName));
                    continue;
                }

                var validFields = new List<TableFieldModel>(model.Fields.Length);
                foreach (TableFieldModel f in model.Fields)
                {
                    if (f.Range is not null)
                    {
                        if (!f.Range.IsNumericTarget)
                        {
                            context.ReportDiagnostic(Diagnostic.Create(
                                DiagnosticDescriptors.InvalidRangeAttribute,
                                f.Range.Location.ToLocation(),
                                f.CSharpName,
                                "target member is not a numeric type"));
                            continue;
                        }

                        if (f.Range.Min > f.Range.Max)
                        {
                            context.ReportDiagnostic(Diagnostic.Create(
                                DiagnosticDescriptors.InvalidRangeAttribute,
                                f.Range.Location.ToLocation(),
                                f.CSharpName,
                                $"min ({f.Range.Min}) cannot be greater than max ({f.Range.Max})"));
                            continue;
                        }
                    }

                    string scriptName;
                    if (!string.IsNullOrWhiteSpace(f.ExplicitScriptName))
                    {
                        scriptName = f.ExplicitScriptName!;
                    }
                    else
                    {
                        bool useSnake = f.HasMemberSnakeCase
                            ? f.MemberSnakeCase
                            : model.HasTypeSnakeCase
                                ? model.TypeSnakeCase
                                : globalSnakeCase;
                        scriptName = useSnake ? NamingConverter.ToSnakeCase(f.CSharpName) : f.CSharpName;
                    }

                    validFields.Add(f with { ResolvedScriptName = scriptName });
                }

                TableModelDescriptor resolved = model with
                {
                    Fields = new EquatableArray<TableFieldModel>(validFields.ToImmutableArray())
                };

                resolvedModels.Add(resolved);
                string hintName = GeneratorHelpers.SanitizeHintName(resolved.FullyQualifiedTypeName) + ".YueTableModel.g.cs";
                context.AddSource(hintName, EmitTableModelSource(resolved));
            }

            if (resolvedModels.Count > 0)
            {
                string luaLs = LuaLsAnnotationEmitter.EmitTableModels(resolvedModels);
                context.AddSource("YueTableModelLuaLsDefinitions.g.cs", EmitTableModelLuaLsClass(luaLs));
            }
        }

        private static string EmitTableModelSource(TableModelDescriptor model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            string indent = string.Empty;
            if (!string.IsNullOrEmpty(model.Namespace))
            {
                sb.Append("namespace ").AppendLine(model.Namespace);
                sb.AppendLine("{");
                indent = "    ";
            }

            string memberIndent = indent + "    ";
            string bodyIndent = indent + "        ";

            sb.Append(indent)
              .Append("partial ")
              .Append(model.TypeDeclarationKeyword)
              .Append(' ')
              .Append(model.TypeName)
              .Append(" : global::YueScriptSharp.Runtime.IYueTableModel<")
              .Append(model.FullyQualifiedTypeName)
              .AppendLine(">");
            sb.Append(indent).AppendLine("{");

            string outParamType = model.IsValueType
                ? model.FullyQualifiedTypeName
                : model.FullyQualifiedTypeName + "?";

            // FromTable
            sb.Append(memberIndent)
              .Append("public static ")
              .Append(model.FullyQualifiedTypeName)
              .AppendLine(" FromTable(global::YueScriptSharp.Runtime.YueObject table)");
            sb.Append(memberIndent).AppendLine("{");
            string nullFailCheck = model.IsValueType ? string.Empty : " || result is null";
            sb.Append(bodyIndent)
              .Append("if (!TryFromTable(table, out var result, out string? error)")
              .Append(nullFailCheck)
              .AppendLine(")");
            sb.Append(bodyIndent).AppendLine("{");
            sb.Append(bodyIndent)
              .Append("    throw new global::System.FormatException(error ?? ")
              .Append(GeneratorHelpers.Quote($"Failed to deserialize Lua table into '{model.TypeName}'."))
              .AppendLine(");");
            sb.Append(bodyIndent).AppendLine("}");
            sb.Append(bodyIndent).AppendLine("return result;");
            sb.Append(memberIndent).AppendLine("}");
            sb.AppendLine();

            // TryFromTable
            sb.Append(memberIndent)
              .Append("public static bool TryFromTable(global::YueScriptSharp.Runtime.YueObject table, out ")
              .Append(outParamType)
              .AppendLine(" result, out string? error)");
            sb.Append(memberIndent).AppendLine("{");
            sb.Append(bodyIndent).AppendLine("global::System.ArgumentNullException.ThrowIfNull(table);");
            sb.Append(bodyIndent).Append("var instance = new ").Append(model.FullyQualifiedTypeName).AppendLine("();");

            foreach (TableFieldModel f in model.Fields)
            {
                string keyLit = GeneratorHelpers.Quote(f.ResolvedScriptName);
                sb.Append(bodyIndent).Append('{').AppendLine();
                string bi = bodyIndent + "    ";
                sb.Append(bi).Append("object? raw = table[").Append(keyLit).AppendLine("];");
                sb.Append(bi).AppendLine("if (raw is null)");
                sb.Append(bi).AppendLine("{");

                if (f.IsRequired)
                {
                    sb.Append(bi).Append("    result = default; error = ")
                      .Append(GeneratorHelpers.Quote($"Missing required table field '{f.ResolvedScriptName}' for '{model.TypeName}'."))
                      .AppendLine("; return false;");
                }
                else if (f.HasDefaultValue)
                {
                    sb.Append(bi).Append("    instance.").Append(f.CSharpName).Append(" = (")
                      .Append(f.TypeFullyQualified).Append(')').Append(f.DefaultValueCSharpLiteral).AppendLine(";");
                }

                sb.Append(bi).AppendLine("}");
                sb.Append(bi).AppendLine("else");
                sb.Append(bi).AppendLine("{");
                string ei = bi + "    ";

                if (f.IsNestedTableModel)
                {
                    sb.Append(ei).AppendLine("if (raw is not global::YueScriptSharp.Runtime.YueObject nestedTable)");
                    sb.Append(ei).AppendLine("{");
                    sb.Append(ei).Append("    result = default; error = ")
                      .Append(GeneratorHelpers.Quote($"Field '{f.ResolvedScriptName}' on '{model.TypeName}' expected a nested table."))
                      .AppendLine("; return false;");
                    sb.Append(ei).AppendLine("}");
                    sb.Append(ei).AppendLine("using (nestedTable)");
                    sb.Append(ei).AppendLine("{");
                    sb.Append(ei).Append("    if (!").Append(f.NonNullableTypeFullyQualified)
                      .AppendLine(".TryFromTable(nestedTable, out var nestedVal, out string? nestedErr))");
                    sb.Append(ei).AppendLine("    {");
                    sb.Append(ei).Append("        result = default; error = $\"Field '").Append(f.ResolvedScriptName)
                      .AppendLine("': {nestedErr}\"; return false;");
                    sb.Append(ei).AppendLine("    }");
                    sb.Append(ei).Append("    instance.").Append(f.CSharpName).AppendLine(" = nestedVal!;");
                    sb.Append(ei).AppendLine("}");
                }
                else if (f.IsEnum)
                {
                    sb.Append(ei).Append("if (raw is string __enumStr && global::System.Enum.TryParse<")
                      .Append(f.NonNullableTypeFullyQualified)
                      .AppendLine(">(__enumStr, ignoreCase: true, out var __parsedEnum))");
                    sb.Append(ei).Append("    instance.").Append(f.CSharpName).AppendLine(" = __parsedEnum;");
                    sb.Append(ei).AppendLine("else if (raw is global::System.IConvertible)");
                    sb.Append(ei).Append("    instance.").Append(f.CSharpName).Append(" = (").Append(f.NonNullableTypeFullyQualified)
                      .Append(")global::System.Enum.ToObject(typeof(").Append(f.NonNullableTypeFullyQualified)
                      .Append("), global::System.Convert.ChangeType(raw, global::System.Enum.GetUnderlyingType(typeof(")
                      .Append(f.NonNullableTypeFullyQualified).AppendLine(")), global::System.Globalization.CultureInfo.InvariantCulture));");
                    sb.Append(ei).AppendLine("else");
                    sb.Append(ei).Append("    { result = default; error = ")
                      .Append(GeneratorHelpers.Quote($"Field '{f.ResolvedScriptName}' on '{model.TypeName}' could not be parsed as enum '{f.NonNullableTypeFullyQualified}'."))
                      .AppendLine("; return false; }");
                }
                else
                {
                    sb.Append(ei).Append(f.NonNullableTypeFullyQualified).AppendLine(" __val;");
                    sb.Append(ei).Append("if (raw is ").Append(f.NonNullableTypeFullyQualified).AppendLine(" __direct)");
                    sb.Append(ei).AppendLine("    __val = __direct;");
                    sb.Append(ei).AppendLine("else");
                    sb.Append(ei).AppendLine("{");
                    sb.Append(ei).AppendLine("    try");
                    sb.Append(ei).AppendLine("    {");
                    sb.Append(ei).Append("        __val = (").Append(f.NonNullableTypeFullyQualified)
                      .Append(")global::System.Convert.ChangeType(raw, typeof(").Append(f.NonNullableTypeFullyQualified)
                      .AppendLine("), global::System.Globalization.CultureInfo.InvariantCulture);");
                    sb.Append(ei).AppendLine("    }");
                    sb.Append(ei).AppendLine("    catch (global::System.Exception __convEx)");
                    sb.Append(ei).AppendLine("    {");
                    sb.Append(ei).Append("        result = default; error = $\"Field '").Append(f.ResolvedScriptName)
                      .AppendLine("': {__convEx.Message}\"; return false;");
                    sb.Append(ei).AppendLine("    }");
                    sb.Append(ei).AppendLine("}");

                    if (f.Range is not null)
                    {
                        string minLit = f.Range.Min.ToString("R", CultureInfo.InvariantCulture);
                        string maxLit = f.Range.Max.ToString("R", CultureInfo.InvariantCulture);
                        sb.Append(ei).AppendLine("double __num = global::System.Convert.ToDouble(__val, global::System.Globalization.CultureInfo.InvariantCulture);");
                        sb.Append(ei).Append($"if (__num < {minLit} || __num > {maxLit}) {{ result = default; error = $\"Field '{f.ResolvedScriptName}' value '{{__num}}' is outside [{minLit}, {maxLit}].\"; return false; }}").AppendLine();
                    }

                    if (!f.AllowedValues.IsEmpty)
                    {
                        string checks = string.Join(" && ", f.AllowedValues.Select(v => $"!string.Equals(__s, {GeneratorHelpers.Quote(v)}, global::System.StringComparison.Ordinal)"));
                        string allowedList = string.Join(", ", f.AllowedValues);
                        sb.Append(ei).Append($"if (__val is string __s && ({checks})) {{ result = default; error = $\"Field '{f.ResolvedScriptName}' value '{{__s}}' is not in allowed set ({allowedList}).\"; return false; }}").AppendLine();
                    }

                    sb.Append(ei).Append("instance.").Append(f.CSharpName).AppendLine(" = __val;");
                }

                sb.Append(bi).AppendLine("}");
                sb.Append(bodyIndent).Append('}').AppendLine();
            }

            sb.Append(bodyIndent).AppendLine("result = instance;");
            sb.Append(bodyIndent).AppendLine("error = null;");
            sb.Append(bodyIndent).AppendLine("return true;");
            sb.Append(memberIndent).AppendLine("}");
            sb.AppendLine();

            // WriteToTable
            sb.Append(memberIndent).AppendLine("public void WriteToTable(global::YueScriptSharp.Runtime.YueObject table)");
            sb.Append(memberIndent).AppendLine("{");
            sb.Append(bodyIndent).AppendLine("global::System.ArgumentNullException.ThrowIfNull(table);");
            foreach (TableFieldModel f in model.Fields)
            {
                if (f.IsNestedTableModel)
                {
                    continue;
                }

                string keyLit = GeneratorHelpers.Quote(f.ResolvedScriptName);
                string valueExpr = f.IsEnum
                    ? $"global::System.Convert.ToInt64(this.{f.CSharpName}, global::System.Globalization.CultureInfo.InvariantCulture)"
                    : $"this.{f.CSharpName}";
                sb.Append(bodyIndent).Append("table.SetMember(").Append(keyLit).Append(", ").Append(valueExpr).AppendLine(");");
            }

            sb.Append(memberIndent).AppendLine("}");

            sb.Append(indent).AppendLine("}");

            if (!string.IsNullOrEmpty(model.Namespace))
            {
                sb.AppendLine("}");
            }

            return sb.ToString();
        }

        private static string EmitTableModelLuaLsClass(string luaLsContent)
        {
            string escaped = luaLsContent.Replace("\"", "\"\"");
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("namespace YueScriptSharp.Generated");
            sb.AppendLine("{");
            sb.AppendLine("    internal static class YueTableModelLuaLsDefinitions");
            sb.AppendLine("    {");
            sb.Append("        public const string Content = @\"").Append(escaped).AppendLine("\";");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }
}
