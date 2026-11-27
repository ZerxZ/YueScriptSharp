using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using YueScriptSharp.Generators.Internal;
using YueScriptSharp.Generators.Models;

namespace YueScriptSharp.Generators
{
    /// <summary>
    /// Roslyn incremental source generator for <c>[YueEnum]</c> enums:
    /// emits a zero-reflection read-only <c>IYueExportable</c> helper (<c>&lt;EnumName&gt;YueExport.Instance</c>)
    /// and aggregated LuaLS <c>---@enum</c> type declarations (<c>YueEnumLuaLsDefinitions</c>).
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class YueEnumGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValueProvider<bool> globalSnakeCaseProvider =
                context.AnalyzerConfigOptionsProvider.Select(static (options, _) => GeneratorHelpers.ReadSnakeCaseDefault(options));

            IncrementalValuesProvider<ExportedEnumModel> enumModels =
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    GeneratorHelpers.YueEnumAttributeFullName,
                    predicate: static (node, _) => node is EnumDeclarationSyntax,
                    transform: static (ctx, ct) => ExtractEnumModel(ctx, ct))
                .Where(static m => m is not null)
                .Select(static (m, _) => m!);

            IncrementalValueProvider<(ImmutableArray<ExportedEnumModel> Enums, bool GlobalSnakeCase)> combined =
                enumModels.Collect().Combine(globalSnakeCaseProvider);

            context.RegisterSourceOutput(combined, static (spc, pair) => Execute(spc, pair.Enums, pair.GlobalSnakeCase));
        }

        private static ExportedEnumModel? ExtractEnumModel(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
        {
            if (ctx.TargetSymbol is not INamedTypeSymbol enumSymbol ||
                enumSymbol.TypeKind != TypeKind.Enum ||
                ctx.TargetNode is not EnumDeclarationSyntax enumDecl)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            AttributeData? attr = ctx.Attributes.FirstOrDefault(a =>
                string.Equals(a.AttributeClass?.ToDisplayString(), GeneratorHelpers.YueEnumAttributeFullName, StringComparison.Ordinal));
            if (attr is null)
            {
                return null;
            }

            string? explicitName = GeneratorHelpers.GetConstructorStringArg(attr, 0);
            string scriptName = !string.IsNullOrWhiteSpace(explicitName) ? explicitName! : enumSymbol.Name;
            bool hasSnakeCase = GeneratorHelpers.TryGetNamedBoolArg(attr, "SnakeCase", out bool snakeCase);
            bool exportAsStrings = GeneratorHelpers.TryGetNamedBoolArg(attr, "ExportAsStrings", out bool asStr) && asStr;
            string? category = GeneratorHelpers.GetNamedStringArg(attr, "Category");
            DocInfo? doc = GeneratorHelpers.ExtractDoc(enumSymbol);
            (bool isDep, string? depMsg) = GeneratorHelpers.ExtractDeprecated(enumSymbol);

            string ns = enumSymbol.ContainingNamespace is { IsGlobalNamespace: false }
                ? enumSymbol.ContainingNamespace.ToDisplayString()
                : string.Empty;

            var membersBuilder = ImmutableArray.CreateBuilder<EnumMemberModel>();
            foreach (ISymbol member in enumSymbol.GetMembers())
            {
                if (member is not IFieldSymbol field || !field.HasConstantValue)
                {
                    continue;
                }

                if (GeneratorHelpers.FindAttribute(field, GeneratorHelpers.YueIgnoreAttributeFullName) is not null)
                {
                    continue;
                }

                AttributeData? memberAttr = GeneratorHelpers.FindAttribute(field, GeneratorHelpers.YueMemberAttributeFullName);
                string? explicitMemberName = memberAttr is not null ? GeneratorHelpers.GetConstructorStringArg(memberAttr, 0) : null;
                bool memberSnakeCase = false;
                bool hasMemberSnakeCase = memberAttr is not null && GeneratorHelpers.TryGetNamedBoolArg(memberAttr, "SnakeCase", out memberSnakeCase);

                long numericValue = field.ConstantValue is IConvertible c
                    ? c.ToInt64(CultureInfo.InvariantCulture)
                    : 0L;

                (bool mDep, string? mDepMsg) = GeneratorHelpers.ExtractDeprecated(field);

                membersBuilder.Add(new EnumMemberModel(
                    CSharpName: field.Name,
                    NumericValue: numericValue,
                    ExplicitScriptName: explicitMemberName,
                    HasMemberSnakeCase: hasMemberSnakeCase,
                    MemberSnakeCase: memberSnakeCase,
                    Doc: GeneratorHelpers.ExtractDoc(field),
                    IsDeprecated: mDep,
                    DeprecatedMessage: mDepMsg,
                    Location: DiagnosticLocationInfo.FromLocation(field.Locations.FirstOrDefault())));
            }

            return new ExportedEnumModel(
                Namespace: ns,
                EnumName: enumSymbol.Name,
                FullyQualifiedEnumName: enumSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                ScriptName: scriptName,
                Category: category,
                ExportAsStrings: exportAsStrings,
                HasEnumSnakeCase: hasSnakeCase,
                EnumSnakeCase: snakeCase,
                Doc: doc,
                IsDeprecated: isDep,
                DeprecatedMessage: depMsg,
                Location: DiagnosticLocationInfo.FromLocation(enumDecl.Identifier.GetLocation()),
                Members: new EquatableArray<EnumMemberModel>(membersBuilder.ToImmutable()));
        }

        private static void Execute(
            SourceProductionContext context,
            ImmutableArray<ExportedEnumModel> rawEnums,
            bool globalSnakeCase)
        {
            if (rawEnums.IsDefaultOrEmpty)
            {
                return;
            }

            var resolvedEnums = new List<ExportedEnumModel>(rawEnums.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (ExportedEnumModel en in rawEnums)
            {
                if (!seen.Add(en.FullyQualifiedEnumName))
                {
                    continue;
                }

                var resolvedMembers = new List<EnumMemberModel>(en.Members.Length);
                foreach (EnumMemberModel m in en.Members)
                {
                    string scriptName;
                    if (!string.IsNullOrWhiteSpace(m.ExplicitScriptName))
                    {
                        scriptName = m.ExplicitScriptName!;
                    }
                    else
                    {
                        bool useSnake = m.HasMemberSnakeCase
                            ? m.MemberSnakeCase
                            : en.HasEnumSnakeCase
                                ? en.EnumSnakeCase
                                : globalSnakeCase;
                        scriptName = useSnake ? NamingConverter.ToSnakeCase(m.CSharpName) : m.CSharpName;
                    }

                    resolvedMembers.Add(m with { ResolvedScriptName = scriptName });
                }

                // Check YUE002 collisions
                var collidingNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (IGrouping<string, EnumMemberModel> group in resolvedMembers.GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
                {
                    List<EnumMemberModel> items = group.ToList();
                    if (items.Count <= 1)
                    {
                        continue;
                    }

                    collidingNames.Add(group.Key);
                    string membersList = string.Join(", ", items.Select(x => x.CSharpName));
                    Location loc = items[0].Location.ToLocation();
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.DuplicateScriptMemberName,
                        loc == Location.None ? en.Location.ToLocation() : loc,
                        en.EnumName,
                        group.Key,
                        membersList));
                }

                ExportedEnumModel resolved = en with
                {
                    Members = new EquatableArray<EnumMemberModel>(
                        resolvedMembers.Where(m => !collidingNames.Contains(m.ResolvedScriptName)).ToImmutableArray())
                };

                resolvedEnums.Add(resolved);

                string hintName = GeneratorHelpers.SanitizeHintName(resolved.FullyQualifiedEnumName) + ".YueEnum.g.cs";
                context.AddSource(hintName, EmitEnumExporterSource(resolved));
            }

            if (resolvedEnums.Count > 0)
            {
                string luaLs = LuaLsAnnotationEmitter.EmitEnums(resolvedEnums);
                context.AddSource("YueEnumLuaLsDefinitions.g.cs", EmitEnumLuaLsClass(luaLs));
            }
        }

        private static string EmitEnumExporterSource(ExportedEnumModel en)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            string indent = string.Empty;
            if (!string.IsNullOrEmpty(en.Namespace))
            {
                sb.Append("namespace ").AppendLine(en.Namespace);
                sb.AppendLine("{");
                indent = "    ";
            }

            string exporterName = en.EnumName + "YueExport";
            string memberIndent = indent + "    ";
            string bodyIndent = indent + "        ";

            sb.Append(indent)
              .Append("public sealed class ")
              .Append(exporterName)
              .AppendLine(" : global::YueScriptSharp.Runtime.IYueExportable");
            sb.Append(indent).AppendLine("{");
            sb.Append(memberIndent)
              .Append("public static ")
              .Append(exporterName)
              .Append(" Instance { get; } = new ")
              .Append(exporterName)
              .AppendLine("();");
            sb.AppendLine();
            sb.Append(memberIndent)
              .AppendLine("public void BindTo(global::YueScriptSharp.Runtime.IYueBinder binder)");
            sb.Append(memberIndent).AppendLine("{");
            sb.Append(bodyIndent).AppendLine("global::System.ArgumentNullException.ThrowIfNull(binder);");
            sb.Append(bodyIndent)
              .Append("binder.BeginType(")
              .Append(GeneratorHelpers.Quote(en.ScriptName)).Append(", ")
              .Append(en.Category is null ? "null" : GeneratorHelpers.Quote(en.Category))
              .AppendLine(", true);");

            foreach (EnumMemberModel m in en.Members)
            {
                string valueExpr = en.ExportAsStrings
                    ? GeneratorHelpers.Quote(m.ResolvedScriptName)
                    : m.NumericValue.ToString(CultureInfo.InvariantCulture) + "L";

                sb.Append(bodyIndent)
                  .Append("binder.BindField(")
                  .Append(GeneratorHelpers.Quote(en.ScriptName)).Append(", ")
                  .Append(GeneratorHelpers.Quote(m.ResolvedScriptName)).Append(", () => ")
                  .Append(valueExpr)
                  .AppendLine(", null, true);");
            }

            sb.Append(bodyIndent)
              .Append("binder.EndType(")
              .Append(GeneratorHelpers.Quote(en.ScriptName))
              .AppendLine(");");
            sb.Append(memberIndent).AppendLine("}");
            sb.Append(indent).AppendLine("}");

            if (!string.IsNullOrEmpty(en.Namespace))
            {
                sb.AppendLine("}");
            }

            return sb.ToString();
        }

        private static string EmitEnumLuaLsClass(string luaLsContent)
        {
            string escaped = luaLsContent.Replace("\"", "\"\"");
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("namespace YueScriptSharp.Generated");
            sb.AppendLine("{");
            sb.AppendLine("    internal static class YueEnumLuaLsDefinitions");
            sb.AppendLine("    {");
            sb.Append("        public const string Content = @\"").Append(escaped).AppendLine("\";");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }
}
