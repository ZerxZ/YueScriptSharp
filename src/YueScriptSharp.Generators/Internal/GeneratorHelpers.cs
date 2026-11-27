using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using YueScriptSharp.Generators.Models;

namespace YueScriptSharp.Generators.Internal
{
    internal static class GeneratorHelpers
    {
        public const string YueExportAttributeFullName = "YueScriptSharp.Attributes.YueExportAttribute";
        public const string YueGlobalAttributeFullName = "YueScriptSharp.Attributes.YueGlobalAttribute";
        public const string YueEnumAttributeFullName = "YueScriptSharp.Attributes.YueEnumAttribute";
        public const string YueFromTableAttributeFullName = "YueScriptSharp.Attributes.YueFromTableAttribute";
        public const string YueMemberAttributeFullName = "YueScriptSharp.Attributes.YueMemberAttribute";
        public const string YueIgnoreAttributeFullName = "YueScriptSharp.Attributes.YueIgnoreAttribute";
        public const string YueHookAttributeFullName = "YueScriptSharp.Attributes.YueHookAttribute";
        public const string YueConstructorAttributeFullName = "YueScriptSharp.Attributes.YueConstructorAttribute";
        public const string YueMetamethodAttributeFullName = "YueScriptSharp.Attributes.YueMetamethodAttribute";
        public const string YueDocAttributeFullName = "YueScriptSharp.Attributes.YueDocAttribute";
        public const string YueValuesAttributeFullName = "YueScriptSharp.Attributes.YueValuesAttribute";
        public const string YueRangeAttributeFullName = "YueScriptSharp.Attributes.YueRangeAttribute";
        public const string YueRequiredAttributeFullName = "YueScriptSharp.Attributes.YueRequiredAttribute";
        public const string YueDefaultAttributeFullName = "YueScriptSharp.Attributes.YueDefaultAttribute";
        public const string YueDeprecatedAttributeFullName = "YueScriptSharp.Attributes.YueDeprecatedAttribute";

        private static readonly Regex XmlSummaryRegex = new Regex(
            @"<summary>\s*(.*?)\s*</summary>",
            RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex XmlTagRegex = new Regex(
            @"<[^>]+>",
            RegexOptions.Compiled);

        public static bool ReadSnakeCaseDefault(AnalyzerConfigOptionsProvider optionsProvider)
        {
            if (optionsProvider.GlobalOptions.TryGetValue("build_property.YueSnakeCaseByDefault", out string? raw) &&
                !string.IsNullOrWhiteSpace(raw))
            {
                string trimmed = raw.Trim();
                if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "0", StringComparison.Ordinal))
                {
                    return false;
                }

                if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "1", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return true;
        }

        public static AttributeData? FindAttribute(ISymbol symbol, string fullMetadataName)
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

        public static string? GetConstructorStringArg(AttributeData attr, int index)
        {
            if (attr.ConstructorArguments.Length > index &&
                attr.ConstructorArguments[index].Value is string str)
            {
                return str;
            }

            return null;
        }

        public static string? GetNamedStringArg(AttributeData attr, string name)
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

        public static int GetNamedIntArg(AttributeData attr, string name)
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

        public static bool TryGetNamedBoolArg(AttributeData attr, string name, out bool value)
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

        public static DocInfo? ExtractDoc(ISymbol symbol)
        {
            AttributeData? docAttr = FindAttribute(symbol, YueDocAttributeFullName);
            if (docAttr is not null)
            {
                string? summary = GetConstructorStringArg(docAttr, 0);
                string? remarks = GetNamedStringArg(docAttr, "Remarks");
                string? example = GetNamedStringArg(docAttr, "Example");
                if (!string.IsNullOrWhiteSpace(summary) || !string.IsNullOrWhiteSpace(remarks) || !string.IsNullOrWhiteSpace(example))
                {
                    return new DocInfo(summary, remarks, example);
                }
            }

            // Fallback to C# XML doc <summary> if available.
            string? xml = symbol.GetDocumentationCommentXml();
            if (!string.IsNullOrWhiteSpace(xml))
            {
                Match match = XmlSummaryRegex.Match(xml);
                if (match.Success)
                {
                    string cleaned = XmlTagRegex.Replace(match.Groups[1].Value, string.Empty);
                    cleaned = string.Join(" ", cleaned.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
                    if (!string.IsNullOrWhiteSpace(cleaned))
                    {
                        return new DocInfo(cleaned, null, null);
                    }
                }
            }

            return null;
        }

        public static (bool IsDeprecated, string? Message) ExtractDeprecated(ISymbol symbol)
        {
            AttributeData? attr = FindAttribute(symbol, YueDeprecatedAttributeFullName);
            if (attr is not null)
            {
                return (true, GetConstructorStringArg(attr, 0));
            }

            AttributeData? obsolete = FindAttribute(symbol, "System.ObsoleteAttribute");
            if (obsolete is not null)
            {
                return (true, GetConstructorStringArg(obsolete, 0));
            }

            return (false, null);
        }

        public static EquatableArray<string> ExtractAllowedValues(ISymbol symbol)
        {
            AttributeData? attr = FindAttribute(symbol, YueValuesAttributeFullName);
            if (attr is null || attr.ConstructorArguments.Length == 0)
            {
                return EquatableArray<string>.Empty;
            }

            TypedConstant arg = attr.ConstructorArguments[0];
            if (arg.Kind != TypedConstantKind.Array || arg.Values.IsDefaultOrEmpty)
            {
                return EquatableArray<string>.Empty;
            }

            var builder = ImmutableArray.CreateBuilder<string>(arg.Values.Length);
            foreach (TypedConstant item in arg.Values)
            {
                if (item.Value is string s)
                {
                    builder.Add(s);
                }
            }

            return new EquatableArray<string>(builder.ToImmutable());
        }

        public static RangeConstraintInfo? ExtractRange(ISymbol symbol, ITypeSymbol targetType)
        {
            AttributeData? attr = FindAttribute(symbol, YueRangeAttributeFullName);
            if (attr is null || attr.ConstructorArguments.Length < 2)
            {
                return null;
            }

            double min = Convert.ToDouble(attr.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
            double max = Convert.ToDouble(attr.ConstructorArguments[1].Value, CultureInfo.InvariantCulture);
            return new RangeConstraintInfo(
                Min: min,
                Max: max,
                IsNumericTarget: IsNumericType(targetType),
                Location: DiagnosticLocationInfo.FromLocation(symbol.Locations.FirstOrDefault()));
        }

        public static (bool HasDefault, string? CSharpLiteral, string? LuaLiteral) ExtractDefaultAttribute(ISymbol symbol)
        {
            AttributeData? attr = FindAttribute(symbol, YueDefaultAttributeFullName);
            if (attr is null || attr.ConstructorArguments.Length == 0)
            {
                return (false, null, null);
            }

            object? val = attr.ConstructorArguments[0].Value;
            return (true, FormatCSharpLiteral(val), FormatLuaDefaultValue(val));
        }

        public static bool IsNumericType(ITypeSymbol type)
        {
            if (type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                named.TypeArguments.Length == 1)
            {
                type = named.TypeArguments[0];
            }

            return type.SpecialType switch
            {
                SpecialType.System_SByte or
                SpecialType.System_Byte or
                SpecialType.System_Int16 or
                SpecialType.System_UInt16 or
                SpecialType.System_Int32 or
                SpecialType.System_UInt32 or
                SpecialType.System_Int64 or
                SpecialType.System_UInt64 or
                SpecialType.System_Single or
                SpecialType.System_Double or
                SpecialType.System_Decimal => true,
                _ => false
            };
        }

        public static EquatableArray<ParameterModel> ExtractParameters(ImmutableArray<IParameterSymbol> parameters)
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
                EquatableArray<string> allowedValues = ExtractAllowedValues(p);
                RangeConstraintInfo? range = ExtractRange(p, p.Type);
                (bool hasDefaultAttr, _, string? luaDefaultAttr) = ExtractDefaultAttribute(p);

                bool hasDefault = p.HasExplicitDefaultValue || hasDefaultAttr;
                string? defaultText = p.HasExplicitDefaultValue
                    ? FormatLuaDefaultValue(p.ExplicitDefaultValue)
                    : luaDefaultAttr;

                string luaType = allowedValues.IsEmpty
                    ? MapToLuaType(p.Type)
                    : FormatStringUnionLuaType(allowedValues);

                builder.Add(new ParameterModel(
                    Name: p.Name,
                    TypeFullyQualified: p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    LuaType: luaType,
                    IsNullable: isNullable,
                    HasDefaultValue: hasDefault,
                    DefaultValueText: defaultText,
                    IsParams: p.IsParams,
                    AllowedValues: allowedValues,
                    Range: range,
                    Doc: ExtractDoc(p)));
            }

            return new EquatableArray<ParameterModel>(builder.ToImmutable());
        }

        public static string FormatStringUnionLuaType(EquatableArray<string> allowedValues)
        {
            return string.Join(" | ", allowedValues.Select(Quote));
        }

        public static string FormatLuaDefaultValue(object? value)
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

        public static string FormatCSharpLiteral(object? value)
        {
            return value switch
            {
                null => "default!",
                bool b => b ? "true" : "false",
                string s => Quote(s),
                char c => SymbolDisplay.FormatLiteral(c, quote: true),
                float f => f.ToString("R", CultureInfo.InvariantCulture) + "f",
                double d => d.ToString("R", CultureInfo.InvariantCulture) + "d",
                decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
                long l => l.ToString(CultureInfo.InvariantCulture) + "L",
                IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "default!"
            };
        }

        public static string MapToLuaType(ITypeSymbol type)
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

                // If enum is marked [YueEnum], reference its LuaLS enum name!
                AttributeData? enumAttr = FindAttribute(named, YueEnumAttributeFullName);
                if (named.TypeKind == TypeKind.Enum)
                {
                    if (enumAttr is not null)
                    {
                        string? explicitName = GetConstructorStringArg(enumAttr, 0);
                        return !string.IsNullOrWhiteSpace(explicitName) ? explicitName! : named.Name;
                    }

                    return "integer";
                }

                // If type is marked [YueFromTable] or [YueExport], reference its script name!
                AttributeData? tableAttr = FindAttribute(named, YueFromTableAttributeFullName)
                                           ?? FindAttribute(named, YueExportAttributeFullName);
                if (tableAttr is not null)
                {
                    string? explicitName = GetConstructorStringArg(tableAttr, 0);
                    return !string.IsNullOrWhiteSpace(explicitName) ? explicitName! : named.Name;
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

        public static string BuildDelegateType(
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

        public static string StripNullableReferenceSuffix(string fqType)
        {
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

        public static string Quote(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

        public static string SanitizeHintName(string fqName)
        {
            return fqName
                .Replace("global::", string.Empty)
                .Replace('.', '_')
                .Replace('<', '_')
                .Replace('>', '_')
                .Replace(',', '_')
                .Replace(' ', '_');
        }

        public static string MapMetamethodName(string kindName)
        {
            return kindName switch
            {
                "ToString" => "__tostring",
                "Add" => "__add",
                "Sub" => "__sub",
                "Mul" => "__mul",
                "Div" => "__div",
                "Mod" => "__mod",
                "Pow" => "__pow",
                "Unm" => "__unm",
                "Len" => "__len",
                "Eq" => "__eq",
                "Lt" => "__lt",
                "Le" => "__le",
                "Concat" => "__concat",
                "Call" => "__call",
                _ => "__" + kindName.ToLowerInvariant()
            };
        }
    }
}
