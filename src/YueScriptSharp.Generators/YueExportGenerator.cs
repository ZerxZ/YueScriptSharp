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
    /// Roslyn incremental source generator for <c>[YueExport]</c> and <c>[YueGlobal]</c> types:
    /// emits compile-time <c>IYueExportable.BindTo</c>, <c>IYueHookable.BindHooks</c>,
    /// constructor factories, Lua metamethods, runtime range/values validation,
    /// diagnostics <c>YUE001</c>/<c>YUE002</c>/<c>YUE003</c>/<c>YUE005</c>/<c>YUE006</c>,
    /// and aggregated LuaLS <c>---@meta</c> definitions.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class YueExportGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValueProvider<bool> globalSnakeCaseProvider =
                context.AnalyzerConfigOptionsProvider.Select(static (options, _) => GeneratorHelpers.ReadSnakeCaseDefault(options));

            IncrementalValuesProvider<ExportedTypeModel> exportTypes =
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    GeneratorHelpers.YueExportAttributeFullName,
                    predicate: static (node, _) => node is TypeDeclarationSyntax,
                    transform: static (ctx, ct) => ExtractTypeModel(ctx, isGlobalModule: false, ct))
                .Where(static m => m is not null)
                .Select(static (m, _) => m!);

            IncrementalValuesProvider<ExportedTypeModel> globalModules =
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    GeneratorHelpers.YueGlobalAttributeFullName,
                    predicate: static (node, _) => node is TypeDeclarationSyntax,
                    transform: static (ctx, ct) => ExtractTypeModel(ctx, isGlobalModule: true, ct))
                .Where(static m => m is not null)
                .Select(static (m, _) => m!);

            IncrementalValueProvider<((ImmutableArray<ExportedTypeModel> Exports, ImmutableArray<ExportedTypeModel> Globals) All, bool GlobalSnakeCase)> combined =
                exportTypes.Collect().Combine(globalModules.Collect()).Combine(globalSnakeCaseProvider);

            context.RegisterSourceOutput(combined, static (spc, tuple) =>
            {
                ImmutableArray<ExportedTypeModel> allTypes = tuple.All.Exports.AddRange(tuple.All.Globals);
                Execute(spc, allTypes, tuple.GlobalSnakeCase);
            });
        }

        private static ExportedTypeModel? ExtractTypeModel(
            GeneratorAttributeSyntaxContext ctx,
            bool isGlobalModule,
            CancellationToken ct)
        {
            if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol ||
                ctx.TargetNode is not TypeDeclarationSyntax typeDecl)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            string targetAttrName = isGlobalModule
                ? GeneratorHelpers.YueGlobalAttributeFullName
                : GeneratorHelpers.YueExportAttributeFullName;

            AttributeData? mainAttr = ctx.Attributes.FirstOrDefault(a =>
                string.Equals(a.AttributeClass?.ToDisplayString(), targetAttrName, StringComparison.Ordinal));
            if (mainAttr is null)
            {
                return null;
            }

            bool isPartial = typeDecl.Modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword));
            bool isStatic = typeSymbol.IsStatic;
            bool isGeneric = typeSymbol.IsGenericType;
            bool isRefLike = typeSymbol.IsRefLikeType;

            string? explicitTypeName = GeneratorHelpers.GetConstructorStringArg(mainAttr, 0);
            bool hasExplicitGlobalScriptName = !string.IsNullOrWhiteSpace(explicitTypeName);
            string typeScriptName = hasExplicitGlobalScriptName ? explicitTypeName! : typeSymbol.Name;

            bool typeReadOnly = !isGlobalModule &&
                GeneratorHelpers.TryGetNamedBoolArg(mainAttr, "ReadOnly", out bool ro) && ro;
            bool hasTypeSnakeCase = GeneratorHelpers.TryGetNamedBoolArg(mainAttr, "SnakeCase", out bool typeSnakeCase);
            string? category = GeneratorHelpers.GetNamedStringArg(mainAttr, "Category");
            DocInfo? typeDoc = GeneratorHelpers.ExtractDoc(typeSymbol);
            (bool typeDeprecated, string? typeDeprecatedMsg) = GeneratorHelpers.ExtractDeprecated(typeSymbol);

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
            var constructorsBuilder = ImmutableArray.CreateBuilder<ConstructorModel>();
            var metamethodsBuilder = ImmutableArray.CreateBuilder<MetamethodModel>();

            foreach (ISymbol member in typeSymbol.GetMembers())
            {
                ct.ThrowIfCancellationRequested();

                if (member.IsImplicitlyDeclared)
                {
                    continue;
                }

                // [YueConstructor]
                if (!isGlobalModule && !isStatic && member is IMethodSymbol ctorSymbol && ctorSymbol.MethodKind == MethodKind.Constructor)
                {
                    AttributeData? ctorAttr = GeneratorHelpers.FindAttribute(ctorSymbol, GeneratorHelpers.YueConstructorAttributeFullName);
                    if (ctorAttr is not null && ctorSymbol.DeclaredAccessibility == Accessibility.Public)
                    {
                        string ctorName = GeneratorHelpers.GetConstructorStringArg(ctorAttr, 0) ?? "new";
                        if (string.IsNullOrWhiteSpace(ctorName))
                        {
                            ctorName = "new";
                        }

                        constructorsBuilder.Add(new ConstructorModel(
                            ScriptName: ctorName,
                            Parameters: GeneratorHelpers.ExtractParameters(ctorSymbol.Parameters),
                            Doc: GeneratorHelpers.ExtractDoc(ctorSymbol),
                            Location: DiagnosticLocationInfo.FromLocation(ctorSymbol.Locations.FirstOrDefault())));
                    }

                    continue;
                }

                // [YueHook] & [YueMetamethod] on ordinary methods
                if (member is IMethodSymbol ordinaryMethod && ordinaryMethod.MethodKind == MethodKind.Ordinary)
                {
                    foreach (AttributeData attr in ordinaryMethod.GetAttributes())
                    {
                        string? attrFullName = attr.AttributeClass?.ToDisplayString();

                        if (!isGlobalModule && string.Equals(attrFullName, GeneratorHelpers.YueHookAttributeFullName, StringComparison.Ordinal))
                        {
                            string? eventName = GeneratorHelpers.GetConstructorStringArg(attr, 0);
                            if (!string.IsNullOrWhiteSpace(eventName))
                            {
                                hooksBuilder.Add(new ExportedHookModel(
                                    MethodName: ordinaryMethod.Name,
                                    EventName: eventName!,
                                    Priority: GeneratorHelpers.GetNamedIntArg(attr, "Priority"),
                                    Filter: GeneratorHelpers.GetNamedStringArg(attr, "Filter"),
                                    ReturnsVoid: ordinaryMethod.ReturnsVoid,
                                    ReturnTypeFullyQualified: ordinaryMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                                    Parameters: GeneratorHelpers.ExtractParameters(ordinaryMethod.Parameters)));
                            }
                        }
                        else if (!isGlobalModule && string.Equals(attrFullName, GeneratorHelpers.YueMetamethodAttributeFullName, StringComparison.Ordinal))
                        {
                            string kindName = ExtractMetamethodKindName(attr);
                            metamethodsBuilder.Add(new MetamethodModel(
                                MethodName: ordinaryMethod.Name,
                                KindName: kindName,
                                LuaMetamethodName: GeneratorHelpers.MapMetamethodName(kindName),
                                ReturnsVoid: ordinaryMethod.ReturnsVoid,
                                ReturnTypeFullyQualified: ordinaryMethod.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                                Parameters: GeneratorHelpers.ExtractParameters(ordinaryMethod.Parameters),
                                IsStatic: ordinaryMethod.IsStatic,
                                Location: DiagnosticLocationInfo.FromLocation(ordinaryMethod.Locations.FirstOrDefault())));
                        }
                    }
                }

                // Global modules only export static members (if static class) or public static/instance members.
                if (isGlobalModule && !member.IsStatic)
                {
                    continue;
                }

                AttributeData? memberAttr = GeneratorHelpers.FindAttribute(member, GeneratorHelpers.YueMemberAttributeFullName);
                bool hasIgnoreAttr = GeneratorHelpers.FindAttribute(member, GeneratorHelpers.YueIgnoreAttributeFullName) is not null;

                if (hasIgnoreAttr)
                {
                    continue;
                }

                // Methods marked solely with [YueMetamethod] should not also be exposed as normal methods unless [YueMember] is present.
                if (member is IMethodSymbol mm &&
                    GeneratorHelpers.FindAttribute(mm, GeneratorHelpers.YueMetamethodAttributeFullName) is not null &&
                    memberAttr is null)
                {
                    continue;
                }

                if (member.DeclaredAccessibility != Accessibility.Public && memberAttr is null)
                {
                    continue;
                }

                string? explicitMemberName = memberAttr is not null ? GeneratorHelpers.GetConstructorStringArg(memberAttr, 0) : null;
                bool memberSnakeCase = false;
                bool hasMemberSnakeCase = memberAttr is not null && GeneratorHelpers.TryGetNamedBoolArg(memberAttr, "SnakeCase", out memberSnakeCase);
                bool memberAttrReadOnly = memberAttr is not null &&
                    GeneratorHelpers.TryGetNamedBoolArg(memberAttr, "ReadOnly", out bool roVal) && roVal;

                DocInfo? doc = GeneratorHelpers.ExtractDoc(member);
                (bool isDep, string? depMsg) = GeneratorHelpers.ExtractDeprecated(member);
                EquatableArray<string> allowedValues = GeneratorHelpers.ExtractAllowedValues(member);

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
                        LuaType: GeneratorHelpers.MapToLuaType(prop.Type),
                        IsReadOnly: effectiveReadOnly,
                        CanRead: canRead,
                        CanWrite: canWrite && !effectiveReadOnly,
                        IsStatic: prop.IsStatic,
                        ReturnsVoid: false,
                        Parameters: EquatableArray<ParameterModel>.Empty,
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(prop.Locations.FirstOrDefault()),
                        Doc: doc,
                        DeprecatedMessage: depMsg,
                        IsDeprecated: isDep,
                        AllowedValues: allowedValues,
                        Range: GeneratorHelpers.ExtractRange(prop, prop.Type)));
                }
                else if (member is IFieldSymbol field)
                {
                    bool isConstOrReadOnly = field.IsReadOnly || field.IsConst;
                    bool effectiveReadOnly = typeReadOnly || memberAttrReadOnly || isConstOrReadOnly;

                    membersBuilder.Add(new ExportedMemberModel(
                        CSharpName: field.Name,
                        Kind: ExportedMemberKind.Field,
                        TypeFullyQualified: field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        LuaType: GeneratorHelpers.MapToLuaType(field.Type),
                        IsReadOnly: effectiveReadOnly,
                        CanRead: true,
                        CanWrite: !effectiveReadOnly,
                        IsStatic: field.IsStatic,
                        ReturnsVoid: false,
                        Parameters: EquatableArray<ParameterModel>.Empty,
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(field.Locations.FirstOrDefault()),
                        Doc: doc,
                        DeprecatedMessage: depMsg,
                        IsDeprecated: isDep,
                        AllowedValues: allowedValues,
                        Range: GeneratorHelpers.ExtractRange(field, field.Type)));
                }
                else if (member is IMethodSymbol method &&
                         method.MethodKind == MethodKind.Ordinary &&
                         !IsInterfaceBoilerplate(method))
                {
                    membersBuilder.Add(new ExportedMemberModel(
                        CSharpName: method.Name,
                        Kind: ExportedMemberKind.Method,
                        TypeFullyQualified: method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        LuaType: GeneratorHelpers.MapToLuaType(method.ReturnType),
                        IsReadOnly: true,
                        CanRead: false,
                        CanWrite: false,
                        IsStatic: method.IsStatic,
                        ReturnsVoid: method.ReturnsVoid,
                        Parameters: GeneratorHelpers.ExtractParameters(method.Parameters),
                        ExplicitScriptName: explicitMemberName,
                        HasMemberSnakeCase: hasMemberSnakeCase,
                        MemberSnakeCase: memberSnakeCase,
                        Location: DiagnosticLocationInfo.FromLocation(method.Locations.FirstOrDefault()),
                        Doc: doc,
                        DeprecatedMessage: depMsg,
                        IsDeprecated: isDep));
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
                IsStatic: isStatic,
                IsGeneric: isGeneric,
                IsRefLike: isRefLike,
                IsGlobalModule: isGlobalModule,
                HasExplicitGlobalScriptName: hasExplicitGlobalScriptName,
                HasTypeSnakeCase: hasTypeSnakeCase,
                TypeSnakeCase: typeSnakeCase,
                Location: DiagnosticLocationInfo.FromLocation(typeDecl.Identifier.GetLocation()),
                Members: new EquatableArray<ExportedMemberModel>(membersBuilder.ToImmutable()),
                Hooks: new EquatableArray<ExportedHookModel>(hooksBuilder.ToImmutable()),
                Constructors: new EquatableArray<ConstructorModel>(constructorsBuilder.ToImmutable()),
                Metamethods: new EquatableArray<MetamethodModel>(metamethodsBuilder.ToImmutable()),
                Doc: typeDoc,
                IsDeprecated: typeDeprecated,
                DeprecatedMessage: typeDeprecatedMsg);
        }

        private static string ExtractMetamethodKindName(AttributeData attr)
        {
            if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is int rawEnum)
            {
                return rawEnum switch
                {
                    0 => "ToString",
                    1 => "Add",
                    2 => "Sub",
                    3 => "Mul",
                    4 => "Div",
                    5 => "Mod",
                    6 => "Pow",
                    7 => "Unm",
                    8 => "Len",
                    9 => "Eq",
                    10 => "Lt",
                    11 => "Le",
                    12 => "Concat",
                    13 => "Call",
                    _ => "ToString"
                };
            }

            return "ToString";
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
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (ExportedTypeModel type in rawTypes)
            {
                string dedupeKey = (type.IsGlobalModule ? "G:" : "E:") + type.FullyQualifiedTypeName;
                if (!seenKeys.Add(dedupeKey))
                {
                    continue;
                }

                if (type.IsGeneric)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.UnsupportedExportType,
                        type.Location.ToLocation(),
                        type.TypeName,
                        "open generic types are not supported"));
                    continue;
                }

                if (type.IsRefLike)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.UnsupportedExportType,
                        type.Location.ToLocation(),
                        type.TypeName,
                        "ref structs cannot be boxed or held across script boundaries"));
                    continue;
                }

                if (!type.IsPartial && !type.IsGlobalModule)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        DiagnosticDescriptors.ExportedTypeMustBePartial,
                        type.Location.ToLocation(),
                        type.TypeName));
                    continue;
                }

                // Validate [YueRange] constraints (YUE005)
                var validMembers = new List<ExportedMemberModel>(type.Members.Length);
                foreach (ExportedMemberModel member in type.Members)
                {
                    if (member.Range is not null)
                    {
                        if (!member.Range.IsNumericTarget)
                        {
                            context.ReportDiagnostic(Diagnostic.Create(
                                DiagnosticDescriptors.InvalidRangeAttribute,
                                member.Range.Location.ToLocation(),
                                member.CSharpName,
                                "target member is not a numeric type"));
                            continue;
                        }

                        if (member.Range.Min > member.Range.Max)
                        {
                            context.ReportDiagnostic(Diagnostic.Create(
                                DiagnosticDescriptors.InvalidRangeAttribute,
                                member.Range.Location.ToLocation(),
                                member.CSharpName,
                                $"min ({member.Range.Min}) cannot be greater than max ({member.Range.Max})"));
                            continue;
                        }
                    }

                    string scriptName = ResolveScriptName(member, type, globalSnakeCase);
                    validMembers.Add(member with { ResolvedScriptName = scriptName });
                }

                // Validate [YueMetamethod] (YUE006)
                var validMetamethods = new List<MetamethodModel>(type.Metamethods.Length);
                var seenMetamethodKinds = new HashSet<string>(StringComparer.Ordinal);
                foreach (MetamethodModel meta in type.Metamethods)
                {
                    if (!seenMetamethodKinds.Add(meta.KindName))
                    {
                        context.ReportDiagnostic(Diagnostic.Create(
                            DiagnosticDescriptors.InvalidMetamethod,
                            meta.Location.ToLocation(),
                            type.TypeName,
                            meta.KindName,
                            meta.MethodName,
                            $"metamethod '{meta.LuaMetamethodName}' is declared more than once on this type"));
                        continue;
                    }

                    if (meta.KindName == "ToString" && meta.ReturnsVoid)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(
                            DiagnosticDescriptors.InvalidMetamethod,
                            meta.Location.ToLocation(),
                            type.TypeName,
                            meta.KindName,
                            meta.MethodName,
                            "__tostring metamethod must return a value"));
                        continue;
                    }

                    validMetamethods.Add(meta);
                }

                // Detect YUE002 collisions on ResolvedScriptName.
                var conflictingScriptNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (IGrouping<string, ExportedMemberModel> group in validMembers.GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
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

                ImmutableArray<ExportedMemberModel> filteredMembers = validMembers
                    .Where(m => !conflictingScriptNames.Contains(m.ResolvedScriptName))
                    .ToImmutableArray();

                ExportedTypeModel resolvedType = type with
                {
                    Members = new EquatableArray<ExportedMemberModel>(filteredMembers),
                    Metamethods = new EquatableArray<MetamethodModel>(validMetamethods.ToImmutableArray())
                };

                resolvedValidTypes.Add(resolvedType);

                if (resolvedType.IsGlobalModule)
                {
                    string hintName = GeneratorHelpers.SanitizeHintName(resolvedType.FullyQualifiedTypeName) + ".YueGlobal.g.cs";
                    context.AddSource(hintName, EmitGlobalModuleExporterSource(resolvedType));
                }
                else
                {
                    string hintName = GeneratorHelpers.SanitizeHintName(resolvedType.FullyQualifiedTypeName) + ".YueExport.g.cs";
                    context.AddSource(hintName, EmitPartialBindingSource(resolvedType));
                }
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

        private static string EmitGlobalModuleExporterSource(ExportedTypeModel type)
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

            string exporterName = type.TypeName + "YueGlobalExport";
            sb.Append(indent)
              .Append("public sealed class ")
              .Append(exporterName)
              .AppendLine(" : global::YueScriptSharp.Runtime.IYueExportable");
            sb.Append(indent).AppendLine("{");

            string memberIndent = indent + "    ";
            string bodyIndent = indent + "        ";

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

            if (type.HasExplicitGlobalScriptName)
            {
                sb.Append(bodyIndent)
                  .Append("binder.BeginType(")
                  .Append(GeneratorHelpers.Quote(type.ScriptName))
                  .Append(", ")
                  .Append(type.Category is null ? "null" : GeneratorHelpers.Quote(type.Category))
                  .AppendLine(", false);");
            }

            foreach (ExportedMemberModel member in type.Members)
            {
                if (member.Kind == ExportedMemberKind.Method)
                {
                    continue;
                }

                string getter = member.CanRead
                    ? $"() => {type.FullyQualifiedTypeName}.{member.CSharpName}"
                    : "() => null";
                string setter = BuildSetterExpression(type.FullyQualifiedTypeName, member);

                if (type.HasExplicitGlobalScriptName)
                {
                    string bindOp = member.Kind == ExportedMemberKind.Property ? "BindProperty" : "BindField";
                    sb.Append(bodyIndent)
                      .Append("binder.").Append(bindOp).Append('(')
                      .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                      .Append(GeneratorHelpers.Quote(member.ResolvedScriptName)).Append(", ")
                      .Append(getter).Append(", ")
                      .Append(setter).Append(", ")
                      .Append(member.IsReadOnly ? "true" : "false")
                      .AppendLine(");");
                }
                else
                {
                    sb.Append(bodyIndent)
                      .Append("binder.BindGlobalValue(")
                      .Append(GeneratorHelpers.Quote(member.ResolvedScriptName)).Append(", ")
                      .Append(getter).Append(", ")
                      .Append(setter).Append(", ")
                      .Append(member.IsReadOnly ? "true" : "false")
                      .AppendLine(");");
                }
            }

            foreach (IGrouping<string, ExportedMemberModel> methodGroup in type.Members
                         .Where(m => m.Kind == ExportedMemberKind.Method)
                         .GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
            {
                List<ExportedMemberModel> overloads = methodGroup.ToList();
                if (overloads.Count == 1)
                {
                    ExportedMemberModel m = overloads[0];
                    string delegateType = GeneratorHelpers.BuildDelegateType(m.Parameters, m.ReturnsVoid, m.TypeFullyQualified);
                    if (type.HasExplicitGlobalScriptName)
                    {
                        sb.Append(bodyIndent)
                          .Append("binder.BindMethod(")
                          .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                          .Append(GeneratorHelpers.Quote(m.ResolvedScriptName)).Append(", (")
                          .Append(delegateType).Append(')')
                          .Append(type.FullyQualifiedTypeName).Append('.').Append(m.CSharpName)
                          .AppendLine(");");
                    }
                    else
                    {
                        sb.Append(bodyIndent)
                          .Append("binder.BindGlobalFunction(")
                          .Append(GeneratorHelpers.Quote(m.ResolvedScriptName)).Append(", (")
                          .Append(delegateType).Append(')')
                          .Append(type.FullyQualifiedTypeName).Append('.').Append(m.CSharpName)
                          .AppendLine(");");
                    }
                }
                else
                {
                    EmitOverloadedMethodBinding(
                        sb,
                        bodyIndent,
                        type,
                        methodGroup.Key,
                        overloads,
                        bindAsGlobalFunction: !type.HasExplicitGlobalScriptName);
                }
            }

            if (type.HasExplicitGlobalScriptName)
            {
                sb.Append(bodyIndent)
                  .Append("binder.EndType(")
                  .Append(GeneratorHelpers.Quote(type.ScriptName))
                  .AppendLine(");");
            }

            sb.Append(memberIndent).AppendLine("}");
            sb.Append(indent).AppendLine("}");

            if (!string.IsNullOrEmpty(type.Namespace))
            {
                sb.AppendLine("}");
            }

            return sb.ToString();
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

            sb.Append(memberIndent)
              .AppendLine("public void BindTo(global::YueScriptSharp.Runtime.IYueBinder binder)");
            sb.Append(memberIndent).AppendLine("{");
            sb.Append(bodyIndent).AppendLine("global::System.ArgumentNullException.ThrowIfNull(binder);");
            sb.Append(bodyIndent)
              .Append("binder.BeginType(")
              .Append(GeneratorHelpers.Quote(type.ScriptName))
              .Append(", ")
              .Append(type.Category is null ? "null" : GeneratorHelpers.Quote(type.Category))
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
                string getter = member.CanRead ? $"() => {target}.{member.CSharpName}" : "() => null";
                string setter = BuildSetterExpression(target, member);

                sb.Append(bodyIndent)
                  .Append("binder.").Append(bindMethodName).Append('(')
                  .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                  .Append(GeneratorHelpers.Quote(member.ResolvedScriptName)).Append(", ")
                  .Append(getter).Append(", ")
                  .Append(setter).Append(", ")
                  .Append(member.IsReadOnly ? "true" : "false")
                  .AppendLine(");");
            }

            // [YueConstructor] factories
            foreach (ConstructorModel ctor in type.Constructors)
            {
                string paramDecl = string.Join(", ", ctor.Parameters.Select((p, idx) => $"{p.TypeFullyQualified} p{idx}"));
                string argPass = string.Join(", ", ctor.Parameters.Select((_, idx) => $"p{idx}"));
                string funcType = GeneratorHelpers.BuildDelegateType(ctor.Parameters, returnsVoid: false, type.FullyQualifiedTypeName);
                sb.Append(bodyIndent)
                  .Append("binder.BindMethod(")
                  .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                  .Append(GeneratorHelpers.Quote(ctor.ScriptName)).Append(", (")
                  .Append(funcType).Append(")((").Append(paramDecl).Append(") => new ")
                  .Append(type.FullyQualifiedTypeName).Append('(').Append(argPass).AppendLine(")));");
            }

            // Methods
            foreach (IGrouping<string, ExportedMemberModel> methodGroup in type.Members
                         .Where(m => m.Kind == ExportedMemberKind.Method)
                         .GroupBy(m => m.ResolvedScriptName, StringComparer.Ordinal))
            {
                List<ExportedMemberModel> overloads = methodGroup.ToList();
                if (overloads.Count == 1)
                {
                    ExportedMemberModel m = overloads[0];
                    string target = m.IsStatic ? type.FullyQualifiedTypeName : "this";
                    string delegateType = GeneratorHelpers.BuildDelegateType(m.Parameters, m.ReturnsVoid, m.TypeFullyQualified);

                    sb.Append(bodyIndent)
                      .Append("binder.BindMethod(")
                      .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                      .Append(GeneratorHelpers.Quote(m.ResolvedScriptName)).Append(", (")
                      .Append(delegateType).Append(')')
                      .Append(target).Append('.').Append(m.CSharpName)
                      .AppendLine(");");
                }
                else
                {
                    EmitOverloadedMethodBinding(sb, bodyIndent, type, methodGroup.Key, overloads, bindAsGlobalFunction: false);
                }
            }

            // [YueMetamethod] bindings
            foreach (MetamethodModel meta in type.Metamethods)
            {
                string target = meta.IsStatic ? type.FullyQualifiedTypeName : "this";
                string delegateType = GeneratorHelpers.BuildDelegateType(meta.Parameters, meta.ReturnsVoid, meta.ReturnTypeFullyQualified);
                sb.Append(bodyIndent)
                  .Append("binder.BindMetamethod(")
                  .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                  .Append(GeneratorHelpers.Quote(meta.LuaMetamethodName)).Append(", (")
                  .Append(delegateType).Append(')')
                  .Append(target).Append('.').Append(meta.MethodName)
                  .AppendLine(");");
            }

            sb.Append(bodyIndent)
              .Append("binder.EndType(")
              .Append(GeneratorHelpers.Quote(type.ScriptName))
              .AppendLine(");");
            sb.Append(memberIndent).AppendLine("}");

            if (!type.Hooks.IsEmpty)
            {
                sb.AppendLine();
                sb.Append(memberIndent)
                  .AppendLine("public void BindHooks(global::YueScriptSharp.Runtime.IYueHookRegistry registry)");
                sb.Append(memberIndent).AppendLine("{");
                sb.Append(bodyIndent).AppendLine("global::System.ArgumentNullException.ThrowIfNull(registry);");

                foreach (ExportedHookModel hook in type.Hooks)
                {
                    string delegateType = GeneratorHelpers.BuildDelegateType(hook.Parameters, hook.ReturnsVoid, hook.ReturnTypeFullyQualified);
                    sb.Append(bodyIndent)
                      .Append("registry.RegisterHook(")
                      .Append(GeneratorHelpers.Quote(hook.EventName)).Append(", (")
                      .Append(delegateType).Append(")this.").Append(hook.MethodName).Append(", ")
                      .Append(hook.Priority.ToString(CultureInfo.InvariantCulture)).Append(", ")
                      .Append(hook.Filter is null ? "null" : GeneratorHelpers.Quote(hook.Filter))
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

        private static string BuildSetterExpression(string target, ExportedMemberModel member)
        {
            if (!member.CanWrite || member.IsReadOnly)
            {
                return "null";
            }

            string nonNullType = GeneratorHelpers.StripNullableReferenceSuffix(member.TypeFullyQualified);
            string convertExpr = $"value is null ? default! : (value is {nonNullType} typed ? typed : ({member.TypeFullyQualified})global::System.Convert.ChangeType(value, global::System.Nullable.GetUnderlyingType(typeof({nonNullType})) ?? typeof({nonNullType}), global::System.Globalization.CultureInfo.InvariantCulture))";

            bool hasValidation = member.Range is not null || !member.AllowedValues.IsEmpty;
            if (!hasValidation)
            {
                return $"value => {target}.{member.CSharpName} = {convertExpr}";
            }

            var body = new StringBuilder();
            body.Append($"value => {{ var __converted = {convertExpr}; ");

            if (member.Range is not null)
            {
                string minLit = member.Range.Min.ToString("R", CultureInfo.InvariantCulture);
                string maxLit = member.Range.Max.ToString("R", CultureInfo.InvariantCulture);
                body.Append($"if ((object?)__converted is not null) {{ double __num = global::System.Convert.ToDouble(__converted, global::System.Globalization.CultureInfo.InvariantCulture); if (__num < {minLit} || __num > {maxLit}) throw new global::System.ArgumentOutOfRangeException({GeneratorHelpers.Quote(member.ResolvedScriptName)}, $\"Value '{{__num}}' for '{member.ResolvedScriptName}' must be between {minLit} and {maxLit}.\"); }} ");
            }

            if (!member.AllowedValues.IsEmpty)
            {
                string allowedChecks = string.Join(" && ", member.AllowedValues.Select(v => $"!string.Equals(__str, {GeneratorHelpers.Quote(v)}, global::System.StringComparison.Ordinal)"));
                string allowedList = string.Join(", ", member.AllowedValues);
                body.Append($"if (__converted is string __str && ({allowedChecks})) throw new global::System.ArgumentException($\"Value '{{__str}}' is not allowed for '{member.ResolvedScriptName}'. Allowed: {allowedList}.\"); ");
            }

            body.Append($"{target}.{member.CSharpName} = __converted; }}");
            return body.ToString();
        }

        private static void EmitOverloadedMethodBinding(
            StringBuilder sb,
            string indent,
            ExportedTypeModel type,
            string scriptName,
            List<ExportedMemberModel> overloads,
            bool bindAsGlobalFunction)
        {
            if (bindAsGlobalFunction)
            {
                sb.Append(indent)
                  .Append("binder.BindGlobalFunction(")
                  .Append(GeneratorHelpers.Quote(scriptName))
                  .AppendLine(", (global::System.Func<object?[], object?>)(args =>");
            }
            else
            {
                sb.Append(indent)
                  .Append("binder.BindMethod(")
                  .Append(GeneratorHelpers.Quote(type.ScriptName)).Append(", ")
                  .Append(GeneratorHelpers.Quote(scriptName))
                  .AppendLine(", (global::System.Func<object?[], object?>)(args =>");
            }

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
                    string nonNullParamType = GeneratorHelpers.StripNullableReferenceSuffix(p.TypeFullyQualified);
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
              .Append(GeneratorHelpers.Quote($"No matching overload for '{type.ScriptName}.{scriptName}' with the provided argument count."))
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
            sb.AppendLine("    /// Contains compile-time generated LuaLS <c>---@meta</c> annotations for all <c>[YueExport]</c> and <c>[YueGlobal]</c> types.");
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

        private static bool IsInterfaceBoilerplate(IMethodSymbol method)
        {
            return method.Name == "BindTo" || method.Name == "BindHooks";
        }
    }
}
