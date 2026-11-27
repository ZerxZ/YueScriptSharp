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
        bool IsParams);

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
        string ResolvedScriptName = "");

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
        bool HasTypeSnakeCase,
        bool TypeSnakeCase,
        DiagnosticLocationInfo Location,
        EquatableArray<ExportedMemberModel> Members,
        EquatableArray<ExportedHookModel> Hooks);
}
