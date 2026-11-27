using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace YueScriptSharp.Generators.Models
{
    /// <summary>
    /// Value-equatable wrapper around <see cref="ImmutableArray{T}"/> for Roslyn incremental generator caching.
    /// </summary>
    public readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        public static readonly EquatableArray<T> Empty = new EquatableArray<T>(ImmutableArray<T>.Empty);

        private readonly ImmutableArray<T> _array;

        public EquatableArray(ImmutableArray<T> array)
        {
            _array = array.IsDefault ? ImmutableArray<T>.Empty : array;
        }

        public ImmutableArray<T> AsImmutableArray() => _array.IsDefault ? ImmutableArray<T>.Empty : _array;

        public int Length => _array.IsDefault ? 0 : _array.Length;

        public bool IsEmpty => Length == 0;

        public T this[int index] => _array[index];

        public bool Equals(EquatableArray<T> other)
        {
            ImmutableArray<T> left = AsImmutableArray();
            ImmutableArray<T> right = other.AsImmutableArray();

            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            ImmutableArray<T> items = AsImmutableArray();
            unchecked
            {
                int hash = 17;
                foreach (T item in items)
                {
                    hash = (hash * 31) + (item is null ? 0 : EqualityComparer<T>.Default.GetHashCode(item));
                }

                return hash;
            }
        }

        public ImmutableArray<T>.Enumerator GetEnumerator() => AsImmutableArray().GetEnumerator();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)AsImmutableArray()).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)AsImmutableArray()).GetEnumerator();
    }

    /// <summary>
    /// Syntax-free diagnostic location info safe for incremental generator pipelines.
    /// </summary>
    public sealed record DiagnosticLocationInfo(
        string FilePath,
        TextSpan TextSpan,
        LinePositionSpan LineSpan)
    {
        public static DiagnosticLocationInfo FromLocation(Location? location)
        {
            if (location is null || !location.IsInSource)
            {
                return new DiagnosticLocationInfo(string.Empty, default, default);
            }

            FileLinePositionSpan mapped = location.GetLineSpan();
            return new DiagnosticLocationInfo(
                mapped.Path ?? string.Empty,
                location.SourceSpan,
                mapped.Span);
        }

        public Location ToLocation()
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return Location.None;
            }

            return Location.Create(FilePath, TextSpan, LineSpan);
        }
    }

    public sealed record DocInfo(
        string? Summary,
        string? Remarks,
        string? Example);

    public sealed record RangeConstraintInfo(
        double Min,
        double Max,
        bool IsNumericTarget,
        DiagnosticLocationInfo Location);

    public enum ExportedMemberKind
    {
        Property,
        Field,
        Method
    }

    public sealed record ParameterModel(
        string Name,
        string TypeFullyQualified,
        string LuaType,
        bool IsNullable,
        bool HasDefaultValue,
        string? DefaultValueText,
        bool IsParams,
        EquatableArray<string> AllowedValues = default,
        RangeConstraintInfo? Range = null,
        DocInfo? Doc = null);

    public sealed record ConstructorModel(
        string ScriptName,
        EquatableArray<ParameterModel> Parameters,
        DocInfo? Doc,
        DiagnosticLocationInfo Location);

    public sealed record MetamethodModel(
        string MethodName,
        string KindName,
        string LuaMetamethodName,
        bool ReturnsVoid,
        string ReturnTypeFullyQualified,
        EquatableArray<ParameterModel> Parameters,
        bool IsStatic,
        DiagnosticLocationInfo Location);

    public sealed record ExportedMemberModel(
        string CSharpName,
        ExportedMemberKind Kind,
        string TypeFullyQualified,
        string LuaType,
        bool IsReadOnly,
        bool CanRead,
        bool CanWrite,
        bool IsStatic,
        bool ReturnsVoid,
        EquatableArray<ParameterModel> Parameters,
        string? ExplicitScriptName,
        bool HasMemberSnakeCase,
        bool MemberSnakeCase,
        DiagnosticLocationInfo Location,
        string ResolvedScriptName = "",
        DocInfo? Doc = null,
        string? DeprecatedMessage = null,
        bool IsDeprecated = false,
        EquatableArray<string> AllowedValues = default,
        RangeConstraintInfo? Range = null);

    public sealed record ExportedHookModel(
        string MethodName,
        string EventName,
        int Priority,
        string? Filter,
        bool ReturnsVoid,
        string ReturnTypeFullyQualified,
        EquatableArray<ParameterModel> Parameters);

    public sealed record ExportedTypeModel(
        string Namespace,
        string TypeName,
        string TypeDeclarationKeyword,
        string FullyQualifiedTypeName,
        string ScriptName,
        string? Category,
        bool IsReadOnly,
        bool IsPartial,
        bool IsStatic,
        bool IsGeneric,
        bool IsRefLike,
        bool IsGlobalModule,
        bool HasExplicitGlobalScriptName,
        bool HasTypeSnakeCase,
        bool TypeSnakeCase,
        DiagnosticLocationInfo Location,
        EquatableArray<ExportedMemberModel> Members,
        EquatableArray<ExportedHookModel> Hooks,
        EquatableArray<ConstructorModel> Constructors = default,
        EquatableArray<MetamethodModel> Metamethods = default,
        DocInfo? Doc = null,
        bool IsDeprecated = false,
        string? DeprecatedMessage = null);

    public sealed record EnumMemberModel(
        string CSharpName,
        long NumericValue,
        string? ExplicitScriptName,
        bool HasMemberSnakeCase,
        bool MemberSnakeCase,
        DocInfo? Doc,
        bool IsDeprecated,
        string? DeprecatedMessage,
        DiagnosticLocationInfo Location,
        string ResolvedScriptName = "");

    public sealed record ExportedEnumModel(
        string Namespace,
        string EnumName,
        string FullyQualifiedEnumName,
        string ScriptName,
        string? Category,
        bool ExportAsStrings,
        bool HasEnumSnakeCase,
        bool EnumSnakeCase,
        DocInfo? Doc,
        bool IsDeprecated,
        string? DeprecatedMessage,
        DiagnosticLocationInfo Location,
        EquatableArray<EnumMemberModel> Members);

    public sealed record TableFieldModel(
        string CSharpName,
        bool IsProperty,
        string TypeFullyQualified,
        string NonNullableTypeFullyQualified,
        string LuaType,
        bool IsNullable,
        bool IsValueType,
        bool IsEnum,
        bool IsNestedTableModel,
        bool IsRequired,
        bool HasDefaultValue,
        string? DefaultValueCSharpLiteral,
        string? DefaultValueLuaLiteral,
        string? ExplicitScriptName,
        bool HasMemberSnakeCase,
        bool MemberSnakeCase,
        EquatableArray<string> AllowedValues,
        RangeConstraintInfo? Range,
        DocInfo? Doc,
        DiagnosticLocationInfo Location,
        string ResolvedScriptName = "");

    public sealed record TableModelDescriptor(
        string Namespace,
        string TypeName,
        string TypeDeclarationKeyword,
        string FullyQualifiedTypeName,
        string ScriptName,
        string? Category,
        bool IsPartial,
        bool IsStatic,
        bool IsGeneric,
        bool IsRefLike,
        bool IsValueType,
        bool HasTypeSnakeCase,
        bool TypeSnakeCase,
        DocInfo? Doc,
        DiagnosticLocationInfo Location,
        EquatableArray<TableFieldModel> Fields);
}
