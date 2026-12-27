using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApexPack.Generator;

/// <summary>
/// [Packable] 型を解析して <see cref="TypeModel"/> を作る。型からフォーマッタ式への対応もここに置く
/// (実行時の FormatterResolver と同じ対応を保つこと)。
/// </summary>
internal sealed partial class TypeAnalyzer
{
    private const string Ns = "global::ApexPack.";

    private static readonly SymbolDisplayFormat FullName = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private readonly Compilation _compilation;
    private readonly List<Diagnostic> _diagnostics;
    private readonly Dictionary<INamedTypeSymbol, TypeModel?> _cache = new(SymbolEqualityComparer.Default);
    private readonly HashSet<INamedTypeSymbol> _inProgress = new(SymbolEqualityComparer.Default);
    private readonly INamedTypeSymbol? _packableInterface;

    // 同じ型の名前を何度も作らないための控え。解析器は対象の型ごとに作り直すので、シンボルは解析後に残らない
    private Dictionary<ITypeSymbol, string>? _names;
    private Dictionary<ITypeSymbol, string>? _definitionNames;

    public TypeAnalyzer(Compilation compilation, List<Diagnostic> diagnostics)
    {
        _compilation = compilation;
        _diagnostics = diagnostics;
        _packableInterface = compilation.GetTypeByMetadataName("ApexPack.ISerializePackable`1");
    }

    public static string Name(ITypeSymbol type) => type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(FullName);

    /// <summary><see cref="Name"/> と同じ名前。この解析の中では一度だけ作る。</summary>
    private string SharedName(ITypeSymbol type) => Shared(ref _names, type, static t => Name(t));

    /// <summary>型引数を開いた定義の表示名(例: System.Collections.Generic.List&lt;T&gt;)。この解析の中では一度だけ作る。</summary>
    private string DefinitionName(ITypeSymbol type) => Shared(ref _definitionNames, type.OriginalDefinition, static t => t.ToDisplayString());

    private static string Shared(ref Dictionary<ITypeSymbol, string>? names, ITypeSymbol type, Func<ITypeSymbol, string> create)
    {
        names ??= new(SymbolEqualityComparer.IncludeNullability);
        if (!names.TryGetValue(type, out var name))
        {
            name = create(type);
            names.Add(type, name);
        }
        return name;
    }

    // ====================================================================
    // 型の分類
    // ====================================================================

    /// <summary>MemoryPack と同じ名前の属性を提供する互換層のアセンブリ名。本物の MemoryPack の属性には反応しない。</summary>
    internal const string CompatAssembly = "ApexPack.MemoryPackCompat";

    /// <summary>ApexPack の属性と、同じ役割の MemoryPack 互換属性の対応。</summary>
    private static readonly Dictionary<string, string> CompatAlias = new()
    {
        ["ApexPack.PackableAttribute"] = "MemoryPack.MemoryPackableAttribute",
        ["ApexPack.OrderAttribute"] = "MemoryPack.MemoryPackOrderAttribute",
        ["ApexPack.IgnoreAttribute"] = "MemoryPack.MemoryPackIgnoreAttribute",
        ["ApexPack.IncludeAttribute"] = "MemoryPack.MemoryPackIncludeAttribute",
        ["ApexPack.ConstructorAttribute"] = "MemoryPack.MemoryPackConstructorAttribute",
        ["ApexPack.UnionAttribute"] = "MemoryPack.MemoryPackUnionAttribute",
        ["ApexPack.OnSerializingAttribute"] = "MemoryPack.MemoryPackOnSerializingAttribute",
        ["ApexPack.OnSerializedAttribute"] = "MemoryPack.MemoryPackOnSerializedAttribute",
        ["ApexPack.OnDeserializingAttribute"] = "MemoryPack.MemoryPackOnDeserializingAttribute",
        ["ApexPack.OnDeserializedAttribute"] = "MemoryPack.MemoryPackOnDeserializedAttribute",
    };

    internal static bool IsCompat(AttributeData attribute) => attribute.AttributeClass?.ContainingAssembly?.Name == CompatAssembly;

    /// <summary>属性が指定の ApexPack 属性、または同じ役割の互換属性なら true。</summary>
    internal static bool Is(AttributeData attribute, string apexName)
    {
        if (HasName(attribute, apexName)) return true;
        return CompatAlias.TryGetValue(apexName, out var alias) && HasName(attribute, alias) && IsCompat(attribute);
    }

    /// <summary>属性の完全名を比べる。型名と名前空間で決まる場合は、完全名の文字列を作らない。</summary>
    private static bool HasName(AttributeData attribute, string fullName)
    {
        if (attribute.AttributeClass is not { } type || !fullName.EndsWith(type.Name, StringComparison.Ordinal)) return false;
        // ApexPack.XxxAttribute のように、1階層の名前空間の直下にある普通のクラス
        if (type is { TypeKind: TypeKind.Class, Arity: 0, ContainingType: null, ContainingNamespace: { ContainingNamespace.IsGlobalNamespace: true } ns }
            && fullName.Length == ns.Name.Length + 1 + type.Name.Length)
        {
            return fullName[ns.Name.Length] == '.' && fullName.StartsWith(ns.Name, StringComparison.Ordinal);
        }
        return type.ToDisplayString() == fullName;
    }

    /// <summary>
    /// [Packable] または互換の [MemoryPackable]。互換の GenerateType.NoGenerate はコードを作らない印なので、付いていないものとして扱う
    /// (その型は実行時の登録、たとえば後付け Union で扱う)。
    /// </summary>
    public static AttributeData? GetPackableAttribute(ISymbol symbol)
        => symbol.GetAttributes().FirstOrDefault(a => Is(a, "ApexPack.PackableAttribute") && !IsNoGenerate(a));

    private static bool IsNoGenerate(AttributeData attribute)
        => IsCompat(attribute) && attribute.ConstructorArguments.Any(arg => arg.Type?.ToDisplayString() == "MemoryPack.GenerateType" && arg.Value is 4);

    private static bool HasAttribute(ISymbol symbol, string fullName) => GetAttribute(symbol, fullName) is not null;

    private static AttributeData? GetAttribute(ISymbol symbol, string fullName)
    {
        // メンバーごとに何度も呼ぶので、ラムダ式の割り当てを避ける
        foreach (var attribute in symbol.GetAttributes())
        {
            if (Is(attribute, fullName)) return attribute;
        }
        return null;
    }

    /// <summary>[Packable](このコンパイル内で生成中)または ISerializePackable&lt;T&gt; 実装済み(参照先)なら true。</summary>
    public bool IsPackable(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol named) return false;
        return GetPackableAttribute(named) is not null || ImplementsPackable(named);
    }

    private bool ImplementsPackable(INamedTypeSymbol named)
    {
        if (_packableInterface is null) return false;
        foreach (var i in named.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, _packableInterface)
                && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], named))
            {
                return true;
            }
        }
        return false;
    }

    private (int Size, bool Raw)? ScalarInfo(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: return (1, true);
            case SpecialType.System_Byte:
            case SpecialType.System_SByte: return (1, true);
            case SpecialType.System_Char:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16: return (2, true);
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Single: return (4, true);
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Double:
            case SpecialType.System_DateTime: return (8, true);
            case SpecialType.System_Decimal: return (16, true);
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr: return (8, false);
        }

        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol e && e.EnumUnderlyingType is { } underlying)
        {
            var info = ScalarInfo(underlying);
            return info is null ? null : (info.Value.Size, true);
        }

        switch (DefinitionName(type))
        {
            case "System.Guid": return (16, true);
            case "System.TimeSpan": return (8, true);
            case "System.DateTimeOffset": return (10, false);
            case "System.DateOnly": return (4, true);
            case "System.TimeOnly": return (8, true);
            case "System.Half": return (2, true);
            case "System.Int128":
            case "System.UInt128": return (16, true);
            case "System.Text.Rune": return (4, true);
            case "System.Numerics.Complex": return (16, true);
            case "System.Numerics.Vector2": return (8, true);
            case "System.Numerics.Vector3": return (12, true);
            case "System.Numerics.Vector4":
            case "System.Numerics.Quaternion":
            case "System.Numerics.Plane": return (16, true);
            case "System.Numerics.Matrix3x2": return (24, true);
            case "System.Numerics.Matrix4x4": return (64, true);
        }
        return null;
    }

    private bool IsNet11PortableNumeric(ITypeSymbol type)
    {
        // 旧ジェネレーターが可変メンバー群に置いた型なので、ScalarInfo に足して並びを変えない。
        if (type is INamedTypeSymbol named && DefinitionName(named) == "System.Numerics.Complex<T>")
        {
            type = named.TypeArguments[0];
            if (type.SpecialType is SpecialType.System_Single or SpecialType.System_Double
                || type.ToDisplayString() == "System.Half") return true;
        }

        return type.ToDisplayString() is "System.Numerics.BFloat16" or "System.Numerics.Decimal32"
            or "System.Numerics.Decimal64" or "System.Numerics.Decimal128";
    }

    /// <summary>固定長で表せる型なら情報を返す(スカラー、またはこのコンパイル内の固定長 [Packable] 構造体)。</summary>
    public FixedInfo? GetFixed(ITypeSymbol type)
    {
        var scalar = ScalarInfo(type);
        if (scalar is not null)
        {
            return new FixedInfo { TypeName = SharedName(type), Size = scalar.Value.Size, IsRaw = scalar.Value.Raw };
        }

        if (type is INamedTypeSymbol named && named.IsValueType && GetPackableAttribute(named) is not null
            && named.DeclaringSyntaxReferences.Length > 0 && !named.IsGenericType)
        {
            var model = Analyze(named, report: false);
            if (model is { Kind: PackKind.FixedStruct })
            {
                return new FixedInfo { TypeName = SharedName(type), Size = model.FixedBytes, IsPackable = true, IsRaw = model.FixedRawEligible,
                    HasCallback = model.HasAnyCallback || model.Members.Any(m => m.Fixed!.HasCallback) };
            }
        }
        return null;
    }

    private static readonly Dictionary<string, string> Simple = new()
    {
        ["string"] = "StringFormatter",
        ["System.Uri"] = "UriFormatter",
        ["System.Version"] = "VersionFormatter",
        ["System.Numerics.BigInteger"] = "BigIntegerFormatter",
        ["System.Text.StringBuilder"] = "StringBuilderFormatter",
        ["System.Type"] = "TypeFormatter",
        ["System.Globalization.CultureInfo"] = "CultureInfoFormatter",
        ["System.TimeZoneInfo"] = "TimeZoneInfoFormatter",
        ["System.Collections.BitArray"] = "BitArrayFormatter",
    };

    /// <summary>
    /// 型に対応する合成フォーマッタの型名を返す。参照型の [Packable] は注釈で null 可否を決める
    /// (注釈なし = null を取らない位置)。対応がなければ実行時解決の CachedFormatter を返す。
    /// </summary>
    public string Formatter(ITypeSymbol type, ISymbol diagnosticTarget)
    {
        if (type is ITypeParameterSymbol)
        {
            return $"{Ns}CachedFormatter<{SharedName(type)}>";
        }

        if (IsPackable(type))
        {
            bool nonNull = !type.IsValueType && type.NullableAnnotation == NullableAnnotation.NotAnnotated;
            return $"{Ns}{(nonNull ? "PackableNonNullFormatter" : "PackableFormatter")}<{SharedName(type)}>";
        }

        if (Simple.TryGetValue(DefinitionName(type), out var simple))
        {
            return Ns + simple;
        }

        if (ScalarInfo(type) is not null)
        {
            return $"{Ns}ScalarFormatter<{SharedName(type)}>";
        }

        if (type is IArrayTypeSymbol array)
        {
            var element = array.ElementType;
            if (array.IsSZArray)
            {
                if (IsNullableValue(element, out var inner))
                {
                    return $"{Ns}NullableArrayFormatter<{SharedName(inner)}, {Formatter(inner, diagnosticTarget)}>";
                }
                return $"{Ns}ArrayFormatter<{SharedName(element)}, {Formatter(element, diagnosticTarget)}>";
            }
            if (array.Rank >= 2 && array.Rank <= 4)
            {
                return $"{Ns}Array{array.Rank}DFormatter<{SharedName(element)}, {Formatter(element, diagnosticTarget)}>";
            }
        }

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var args = named.TypeArguments;
            string definition = DefinitionName(named);

            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            {
                return $"{Ns}NullableFormatter<{SharedName(args[0])}, {Formatter(args[0], diagnosticTarget)}>";
            }
            if (definition == "System.Collections.Generic.List<T>" && IsNullableValue(args[0], out var nullableInner))
            {
                return $"{Ns}NullableListFormatter<{SharedName(nullableInner)}, {Formatter(nullableInner, diagnosticTarget)}>";
            }
            if (OneArg.TryGetValue(definition, out var one))
            {
                return $"{Ns}{one}<{SharedName(args[0])}, {Formatter(args[0], diagnosticTarget)}>";
            }
            if (TwoArg.TryGetValue(definition, out var two))
            {
                return $"{Ns}{two}<{SharedName(args[0])}, {SharedName(args[1])}, {Formatter(args[0], diagnosticTarget)}, {Formatter(args[1], diagnosticTarget)}>";
            }
            if (named.IsTupleType || definition.StartsWith("System.Tuple<", StringComparison.Ordinal) || definition.StartsWith("System.ValueTuple<", StringComparison.Ordinal))
            {
                var tupleArgs = named.IsTupleType ? named.TupleUnderlyingType?.TypeArguments ?? args : args;
                string kind = named.IsValueType ? "ValueTupleFormatter" : "TupleFormatter";
                var names = tupleArgs.Select(SharedName);
                var formatters = tupleArgs.Select(a => Formatter(a, diagnosticTarget));
                return $"{Ns}{kind}<{string.Join(", ", names.Concat(formatters))}>";
            }
        }

        if (type.IsUnmanagedType && type.TypeKind == TypeKind.Struct)
        {
            if (!IsNet11PortableNumeric(type))
                Report(Diagnostics.NonPortableStruct, diagnosticTarget, Name(type));
            return $"{Ns}ScalarFormatter<{SharedName(type)}>";
        }

        Report(Diagnostics.RuntimeResolved, diagnosticTarget, Name(type));
        return $"{Ns}CachedFormatter<{SharedName(type)}>";
    }

    private static bool IsNullableValue(ITypeSymbol type, out ITypeSymbol inner)
    {
        if (type is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            inner = n.TypeArguments[0];
            return true;
        }
        inner = type;
        return false;
    }

    // ====================================================================
    // 型の解析
    // ====================================================================

    public TypeModel? Analyze(INamedTypeSymbol symbol, bool report = true)
    {
        if (_cache.TryGetValue(symbol, out var cached)) return cached;
        if (!_inProgress.Add(symbol)) return null; // 構造体の自己参照など

        TypeModel? model;
        int diagnosticsBefore = _diagnostics.Count;
        try
        {
            model = AnalyzeCore(symbol);
            if (model is not null)
            {
                model.RootPreserveReferences = model.PreserveReferences || NeedsReferences(symbol, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
            }
        }
        finally
        {
            _inProgress.Remove(symbol);
        }

        if (!report && _diagnostics.Count > diagnosticsBefore)
        {
            // 入れ子として解析しただけの型の診断は、その型自身の解析で出す
            _diagnostics.RemoveRange(diagnosticsBefore, _diagnostics.Count - diagnosticsBefore);
            return model;
        }
        _cache[symbol] = model;
        return model;
    }

    private TypeModel? AnalyzeCore(INamedTypeSymbol symbol)
    {
        if (!ValidateApexAttributes(symbol)) return null;
        var attribute = GetPackableAttribute(symbol);
        var model = new TypeModel
        {
            Symbol = symbol,
            IsValueType = symbol.IsValueType,
            IsInterface = symbol.TypeKind == TypeKind.Interface,
            IsAbstract = symbol.IsAbstract && symbol.TypeKind != TypeKind.Interface,
            SelfName = SelfName(symbol),
        };

        if (attribute is not null && IsCompat(attribute))
        {
            // MemoryPack 互換: [MemoryPackable(GenerateType, SerializeLayout)] を ApexPack の意味に読み替える
            model.IsCompat = true;
            foreach (var arg in attribute.ConstructorArguments)
            {
                if (arg.Type?.ToDisplayString() != "MemoryPack.GenerateType" || arg.Value is not int generateType) continue;
                switch (generateType)
                {
                    case 1: // VersionTolerant
                        return Unsupported(model, "VersionTolerant(スキーマ変更への耐性)");
                    case 2: // CircularReference
                        model.PreserveReferences = true;
                        break;
                    case 3: // Collection
                        model.Kind = PackKind.Collection;
                        break;
                    case 4: // NoGenerate
                        return null;
                }
            }
        }
        else if (attribute is not null)
        {
            foreach (var arg in attribute.NamedArguments)
            {
                if (arg.Key == "PreserveReferences" && arg.Value.Value is bool preserve) model.PreserveReferences = preserve;
                if (arg.Key == "Versioning" && arg.Value.Value is true) Report(Diagnostics.VersioningNotSupported, symbol, symbol.Name);
                if (arg.Key == "GenerateType" && arg.Value.Value is int generateType && generateType == 1) model.Kind = PackKind.Collection;
            }
        }

        for (var b = symbol.BaseType; b is not null; b = b.BaseType)
        {
            if (!IsPackable(b)) continue;
            // 生成コードは非抽象クラスに ApexMinBodySize、PreserveReferences = true の型に ApexPreserveReferences を出す
            if (!b.IsAbstract) model.HidesBaseMinBodySize = true;
            if (GetPackableAttribute(b) is not null && NeedsReferences(b, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)))
            {
                model.HidesBasePreserveReferences = true;
            }
        }

        if (model.IsInterface || model.IsAbstract)
        {
            if (model.Kind == PackKind.Collection && attribute is not null && !model.IsCompat)
            {
                var syntax = attribute.ApplicationSyntaxReference?.GetSyntax() as AttributeSyntax;
                var argument = syntax?.ArgumentList?.Arguments
                    .FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "GenerateType");
                ReportAt(Diagnostics.UnionCollection, symbol, argument?.GetLocation() ?? syntax?.GetLocation(), symbol.Name);
                return null;
            }
            model.Kind = PackKind.Union;
            return AnalyzeUnion(model) ? model : null;
        }

        if (model.Kind == PackKind.Collection)
        {
            return AnalyzeCollection(model) ? model : null;
        }

        if (symbol.IsRefLikeType)
        {
            Report(Diagnostics.UnsupportedType, symbol, symbol.Name);
            return null;
        }

        CollectMembers(model);
        if (model.IsCompat)
        {
            // 互換層で対象外とした属性(組み込み属性フォーマッタ、SuppressDefaultInitialization)を使うメンバーがあれば、型ごと対象外にする
            foreach (var m in model.Members)
            {
                var unsupported = m.Symbol.GetAttributes().FirstOrDefault(a => IsCompat(a) && IsUnsupportedCompatAttribute(a));
                if (unsupported is not null)
                {
                    return Unsupported(model, CompatFeatureName(unsupported));
                }
            }
        }
        if (!ApplyOrder(model)) return null;

        // コールバックが書き足すデータは長さが決まらないので、その型は固定長にできない
        model.Kind = model.IsValueType && !symbol.IsGenericType && !HasStreamCallback(model) && model.Members.All(m => GetFixed(m.Type) is not null && !HasAttribute(m.Symbol, "ApexPack.FormatterAttribute"))
            ? PackKind.FixedStruct
            : PackKind.Object;

        if (!SelectConstructor(model)) return null;

            if (model.Kind == PackKind.FixedStruct)
            {
                LayoutFixedStruct(model);
            }
            else
            {
                LayoutObject(model);
            }
            model.NeedsRecursionGuard = !model.IsValueType && !model.PreserveReferences && model.Kind == PackKind.Object
                && model.Members.Any(m => m.Encoding is MemberEncoding.Variable or MemberEncoding.NullableVariable or MemberEncoding.InlineCollection
                    && !m.Type.IsValueType && m.Type.SpecialType != SpecialType.System_String)
                && CanGraphRecurse(symbol, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), 0);

        CollectCallbacks(model);
        // メモリをまとめて写すと値ごとの呼び出しができないので、1 件ずつ読み書きさせる(この型を含む構造体や配列も同じ)。形式は変わらない
        if (model.HasAnyCallback) model.FixedRawEligible = false;
        model.ConditionalFixed = model.IsValueType && model.Kind == PackKind.Object && symbol.IsGenericType && model.MaskBytes == 0
            && !model.HasAnyCallback
            && model.Members.All(m => m.Encoding == MemberEncoding.Fixed || (m.Encoding == MemberEncoding.Variable && m.Type is ITypeParameterSymbol))
            && model.Members.Any(m => m.Type is ITypeParameterSymbol);
        return model;
    }

    /// <summary>
    /// [MemoryPackUnionFormatter(typeof(IUnion))] + [MemoryPackUnion(tag, typeof(Case))] を付けた型から、後付け Union を読む。
    /// </summary>
    public static IEnumerable<ExternalUnionModel> AnalyzeExternalUnions(INamedTypeSymbol holder)
    {
        foreach (var attr in holder.GetAttributes())
        {
            if (!IsCompat(attr) || attr.AttributeClass?.ToDisplayString() != "MemoryPack.MemoryPackUnionFormatterAttribute") continue;
            if (attr.ConstructorArguments.Length != 1 || attr.ConstructorArguments[0].Value is not INamedTypeSymbol unionType) continue;

            var model = new ExternalUnionModel();
            if (unionType.IsUnboundGenericType)
            {
                model.IsOpenGeneric = true;
                model.OpenUnionTypeName = TypeOfName(unionType);
            }
            else
            {
                model.UnionTypeName = Name(unionType);
            }

            foreach (var unionAttr in holder.GetAttributes().Where(a => Is(a, "ApexPack.UnionAttribute")))
            {
                if (unionAttr.ConstructorArguments.Length != 2 || unionAttr.ConstructorArguments[1].Value is not INamedTypeSymbol derived) continue;
                ushort tag = Convert.ToUInt16(unionAttr.ConstructorArguments[0].Value);
                model.Cases.Add(new UnionCase { Tag = tag, TypeName = derived.IsUnboundGenericType ? TypeOfName(derived) : Name(derived) });
            }
            yield return model;
        }
    }

    /// <summary>typeof に書ける名前。開いたジェネリックは型引数を空にする(global::NS.Outer.Inner&lt;,&gt;)。</summary>
    private static string TypeOfName(INamedTypeSymbol type)
    {
        if (!type.IsUnboundGenericType) return Name(type);
        string prefix = type.ContainingType is not null
            ? TypeOfName(type.ContainingType)
            : type.ContainingNamespace.IsGlobalNamespace ? "global:" : "global::" + type.ContainingNamespace.ToDisplayString();
        return $"{prefix}.{EscapeIdentifier(type.Name)}<{new string(',', type.Arity - 1)}>".Replace("global:.", "global::");
    }

    /// <summary>[Packable(PreserveReferences = true)] または互換の GenerateType.CircularReference なら true。</summary>
    private static bool OwnPreserveReferences(AttributeData attribute)
        => IsCompat(attribute)
            ? attribute.ConstructorArguments.Any(a => a.Type?.ToDisplayString() == "MemoryPack.GenerateType" && a.Value is 2)
            : attribute.NamedArguments.Any(a => a.Key == "PreserveReferences" && a.Value.Value is true);

    /// <summary>
    /// 型(配列の要素、ジェネリック引数、[Packable] のメンバーと Union の case をたどる)に参照保持の型が含まれるか。
    /// このコンパイルの [Packable] 型だけを見る(参照先アセンブリの型は実行時の FormatterResolver が判定する)。
    /// </summary>
    private bool NeedsReferences(ITypeSymbol type, HashSet<ITypeSymbol> visited)
    {
        if (!visited.Add(type)) return false;
        if (type is IArrayTypeSymbol array) return NeedsReferences(array.ElementType, visited);
        if (type is not INamedTypeSymbol named) return false;
        foreach (var argument in named.TypeArguments)
        {
            if (NeedsReferences(argument, visited)) return true;
        }

        var attribute = GetPackableAttribute(named.OriginalDefinition);
        if (attribute is null) return false;
        if (OwnPreserveReferences(attribute)) return true;

        for (var current = named; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic || member.IsImplicitlyDeclared) continue;
                var memberType = member switch
                {
                    IFieldSymbol f when f.AssociatedSymbol is null && !f.IsConst => f.Type,
                    IPropertySymbol p when !p.IsIndexer => p.Type,
                    _ => null,
                };
                if (memberType is not null && NeedsReferences(memberType, visited)) return true;
            }
        }

        foreach (var union in named.GetAttributes().Where(a => Is(a, "ApexPack.UnionAttribute")))
        {
            if (union.ConstructorArguments.Length == 2 && union.ConstructorArguments[1].Value is INamedTypeSymbol derived
                && NeedsReferences(derived.IsUnboundGenericType ? derived.OriginalDefinition : derived, visited))
            {
                return true;
            }
        }
        return false;
    }

    private static TypeModel Unsupported(TypeModel model, string feature)
    {
        model.Kind = PackKind.Unsupported;
        model.UnsupportedFeature = feature;
        return model;
    }

    /// <summary>互換層で「対象外」として定義した属性(基底クラス MemoryPack.ApexUnsupportedAttribute を持つ)なら true。</summary>
    private static bool IsUnsupportedCompatAttribute(AttributeData attribute)
    {
        for (var t = attribute.AttributeClass; t is not null; t = t.BaseType)
        {
            if (t.ToDisplayString() == "MemoryPack.ApexUnsupportedAttribute") return true;
        }
        return false;
    }

    private static string CompatFeatureName(AttributeData attribute)
    {
        var name = attribute.AttributeClass!.Name;
        if (name.EndsWith("Attribute", StringComparison.Ordinal)) name = name.Substring(0, name.Length - "Attribute".Length);
        return name == "SuppressDefaultInitialization"
            ? "SuppressDefaultInitialization(スキーマ変更への耐性)"
            : $"組み込み属性フォーマッタ([{name}])";
    }

    internal static string SelfName(INamedTypeSymbol symbol)
        => symbol.TypeParameters.Length == 0
            ? EscapeIdentifier(symbol.Name)
            : $"{EscapeIdentifier(symbol.Name)}<{string.Join(", ", symbol.TypeParameters.Select(t => t.Name))}>";

    internal static string EscapeIdentifier(string name)
        => Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) != Microsoft.CodeAnalysis.CSharp.SyntaxKind.None ? "@" + name : name;

    private bool AnalyzeUnion(TypeModel model)
    {
        var symbol = model.Symbol;
        bool valid = true;
        foreach (var attr in symbol.GetAttributes().Where(a => Is(a, "ApexPack.UnionAttribute")))
        {
            if (attr.ConstructorArguments.Length != 2 || attr.ConstructorArguments[1].Value is not ITypeSymbol caseType) continue;
            var derived = caseType as INamedTypeSymbol;
            // ジェネリックな基底型の case に開いたジェネリック(typeof(Case<>))を書いた場合は、基底型の型引数で閉じる
            if (derived is { IsUnboundGenericType: true } && symbol.IsGenericType && derived.Arity == symbol.Arity)
            {
                derived = derived.ConstructedFrom.Construct(symbol.TypeArguments.ToArray());
            }
            if (!IsCompat(attr) && caseType.TypeKind != TypeKind.Error && !IsUnionCase(derived, symbol))
            {
                var syntax = attr.ApplicationSyntaxReference?.GetSyntax() as AttributeSyntax;
                var argument = syntax?.ArgumentList?.Arguments.Select(a => a.Expression)
                    .FirstOrDefault(expression => expression is TypeOfExpressionSyntax);
                ReportAt(Diagnostics.InvalidUnionCase, symbol, argument?.GetLocation() ?? syntax?.GetLocation(),
                    caseType.ToDisplayString(), symbol.ToDisplayString());
                valid = false;
                continue;
            }
            if (derived is null) continue;
            ushort tag = Convert.ToUInt16(attr.ConstructorArguments[0].Value);
            if (model.UnionCases.Any(c => c.Tag == tag))
            {
                Report(Diagnostics.DuplicateUnionTag, symbol, tag.ToString());
                continue;
            }
            int depth = 0;
            for (var b = derived.BaseType; b is not null; b = b.BaseType) depth++;
            model.UnionCases.Add(new UnionCase
            {
                Tag = tag,
                TypeName = Name(derived),
                Depth = depth,
                CallGeneratedNonNull = CanCallGeneratedNonNull(derived)
            });
        }

        if (!valid) return false;
        if (model.UnionCases.Count == 0)
        {
            Report(Diagnostics.UnionWithoutCases, symbol, symbol.Name);
        }

        // 派生の深い型から照合する(基底型の case が派生型を先に捕まえないように)
        model.UnionCases = new(model.UnionCases.OrderByDescending(c => c.Depth).ThenBy(c => c.Tag));
        return true;
    }

    private bool IsUnionCase(INamedTypeSymbol? derived, INamedTypeSymbol union)
    {
        if (derived is null || derived.IsUnboundGenericType) return false;
        var conversion = _compilation.ClassifyConversion(derived, union);
        return conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing) && !conversion.IsIdentity;
    }

    private bool AnalyzeCollection(TypeModel model)
    {
        var symbol = model.Symbol;
        var collection = symbol.AllInterfaces.FirstOrDefault(i => i.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.ICollection<T>");
        bool hasDefaultCtor = symbol.InstanceConstructors.Any(c => c.Parameters.Length == 0);
        if (collection is null || !hasDefaultCtor || model.IsValueType)
        {
            Report(Diagnostics.InvalidCollectionType, symbol, symbol.Name);
            return false;
        }
        var element = collection.TypeArguments[0];
        model.CollectionElement = Name(element);
        model.CollectionElementFormatter = Formatter(element, symbol);

        // 具象型のメソッドを直接呼べるか(インターフェース経由の呼び出しと列挙子の箱詰めを避ける)
        for (var b = symbol.BaseType; b is not null; b = b.BaseType)
        {
            if (b.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.List<T>"
                && SymbolEqualityComparer.Default.Equals(b.TypeArguments[0], element))
            {
                model.CollectionIsList = true;
                break;
            }
        }
        var methods = new List<IMethodSymbol>();
        for (INamedTypeSymbol? t = symbol; t is not null; t = t.BaseType)
        {
            methods.AddRange(t.GetMembers().OfType<IMethodSymbol>().Where(m => !m.IsStatic && m.DeclaredAccessibility == Accessibility.Public));
        }
        if (methods.Any(m => m.Name == "Add" && m.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, element)))
        {
            model.CollectionAdd = "direct";
        }
        else if (element is INamedTypeSymbol kv && kv.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.KeyValuePair<TKey, TValue>"
            && methods.Any(m => m.Name == "Add" && m.Parameters.Length == 2
                && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, kv.TypeArguments[0])
                && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, kv.TypeArguments[1])))
        {
            model.CollectionAdd = "keyvalue";
        }
        model.CollectionEnsureCapacity = methods.Any(m => m.Name == "EnsureCapacity" && m.Parameters.Length == 1 && m.Parameters[0].Type.SpecialType == SpecialType.System_Int32);
        return true;
    }

    private void CollectMembers(TypeModel model)
    {
        var symbol = model.Symbol;
        var hierarchy = new List<INamedTypeSymbol>();
        for (var current = symbol; current is not null && current.SpecialType != SpecialType.System_Object && current.SpecialType != SpecialType.System_ValueType; current = current.BaseType)
        {
            hierarchy.Add(current);
        }
        hierarchy.Reverse();

        var members = new ModelList<MemberModel>();
        foreach (var type in hierarchy)
        {
            foreach (var member in type.GetMembers())
            {
                if (member.IsStatic || member.IsImplicitlyDeclared) continue;
                if (HasAttribute(member, "ApexPack.IgnoreAttribute")) continue;

                bool include = member.DeclaredAccessibility == Accessibility.Public || HasAttribute(member, "ApexPack.IncludeAttribute");
                if (!include) continue;
                // 基底型の private メンバーは派生型の生成コードから触れない
                if (!SymbolEqualityComparer.Default.Equals(type, symbol) && member.DeclaredAccessibility == Accessibility.Private) continue;

                MemberModel? m = null;
                if (member is IFieldSymbol field)
                {
                    if (field.IsConst || field.AssociatedSymbol is not null) continue;
                    m = new MemberModel
                    {
                        Symbol = field,
                        Name = field.Name,
                        Type = field.Type,
                        IsReadOnly = field.IsReadOnly,
                        CanSetAfterConstruction = !field.IsReadOnly,
                        IsRequired = field.IsRequired,
                    };
                }
                else if (member is IPropertySymbol property)
                {
                    if (property.IsIndexer || property.GetMethod is null) continue;
                    bool init = property.SetMethod?.IsInitOnly == true;
                    m = new MemberModel
                    {
                        Symbol = property,
                        Name = property.Name,
                        Type = property.Type,
                        IsInitOnly = init,
                        IsReadOnly = property.SetMethod is null,
                        CanSetAfterConstruction = property.SetMethod is not null && !init,
                        IsRequired = property.IsRequired,
                    };
                }

                if (m is null) continue;
                m.TypeName = SharedName(m.Type);
                members.RemoveAll(existing => existing.Name == m.Name); // 派生側の同名メンバーを優先
                members.Add(m);
            }
        }

        for (int i = 0; i < members.Count; i++) members[i].Order = i;
        model.Members = members;
    }

    private bool ApplyOrder(TypeModel model)
    {
        if (!model.Members.Any(m => HasAttribute(m.Symbol, "ApexPack.OrderAttribute"))) return true;
        var withOrder = model.Members
            .Select(m => (Member: m, Attr: GetAttribute(m.Symbol, "ApexPack.OrderAttribute")))
            .ToList();
        int specified = withOrder.Count(x => x.Attr is not null);
        if (specified != withOrder.Count)
        {
            Report(Diagnostics.InvalidOrder, model.Symbol, model.Symbol.Name);
            return false;
        }
        var ordered = withOrder.Select(x => (x.Member, Order: (int)x.Attr!.ConstructorArguments[0].Value!)).ToList();
        if (ordered.Select(x => x.Order).Distinct().Count() != ordered.Count)
        {
            Report(Diagnostics.InvalidOrder, model.Symbol, model.Symbol.Name);
            return false;
        }
        model.Members = new(ordered.OrderBy(x => x.Order).Select(x => x.Member));
        for (int i = 0; i < model.Members.Count; i++) model.Members[i].Order = i;
        return true;
    }

    private bool SelectConstructor(TypeModel model)
    {
        var symbol = model.Symbol;
        var ctors = symbol.InstanceConstructors
            .Where(c => !IsCopyConstructor(c, symbol))
            .ToList();

        IMethodSymbol? chosen = ctors.FirstOrDefault(c => HasAttribute(c, "ApexPack.ConstructorAttribute"));
        bool allAssignable = model.Members.All(m => m.CanSetAfterConstruction || m.IsInitOnly);

        if (chosen is null)
        {
            var parameterless = ctors.FirstOrDefault(c => c.Parameters.Length == 0);
            if (parameterless is not null && allAssignable)
            {
                chosen = parameterless;
            }
            else
            {
                var withParameters = ctors.Where(c => c.Parameters.Length > 0).ToList();
                if (withParameters.Count == 1)
                {
                    chosen = withParameters[0];
                }
                else if (parameterless is not null)
                {
                    chosen = parameterless; // 代入できないメンバーは後で除外される
                }
                else if (model.IsValueType && allAssignable)
                {
                    chosen = null; // 構造体の既定値から作る
                }
                else
                {
                    Report(Diagnostics.NoConstructor, symbol, symbol.Name);
                    return false;
                }
            }
        }

        model.Constructor = chosen is { Parameters.Length: > 0 } ? chosen : null;
        if (model.Constructor is not null)
        {
            foreach (var parameter in model.Constructor.Parameters)
            {
                // 名前は大文字小文字を区別せず比べる。先頭の _ は除いて比べる(private フィールド _value とパラメーター value)
                var member = model.Members.FirstOrDefault(m => string.Equals(m.Name, parameter.Name, StringComparison.OrdinalIgnoreCase))
                    ?? model.Members.FirstOrDefault(m => string.Equals(m.Name.TrimStart('_'), parameter.Name.TrimStart('_'), StringComparison.OrdinalIgnoreCase));
                if (member is null)
                {
                    Report(Diagnostics.ConstructorParameterMismatch, model.Constructor, parameter.Name);
                    return false;
                }
                member.CtorParameterIndex = parameter.Ordinal;
                model.ConstructorArguments.Add(member);
            }
        }

        // コンストラクタでも代入でも設定できないメンバーは直列化しない
        model.Members = new(model.Members.Where(m => m.CtorParameterIndex >= 0 || m.CanSetAfterConstruction || m.IsInitOnly));
        for (int i = 0; i < model.Members.Count; i++) model.Members[i].Order = i;

        model.CreateEarly = !model.IsValueType
            && model.Constructor is null
            && model.Members.All(m => m.CanSetAfterConstruction && !m.IsRequired);
        return true;
    }

    private static bool IsCopyConstructor(IMethodSymbol ctor, INamedTypeSymbol type)
        => type.IsRecord && ctor.Parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, type);

    private void LayoutFixedStruct(TypeModel model)
    {
        int offset = 0;
        bool raw = model.Symbol.DeclaringSyntaxReferences.Length == 1
            && !HasAttribute(model.Symbol, "System.Runtime.InteropServices.StructLayoutAttribute")
            && FieldsMatchMembers(model);
        foreach (var m in model.Members)
        {
            m.Encoding = MemberEncoding.Fixed;
            m.Fixed = GetFixed(m.Type)!;
            offset += m.Fixed.Size;
            if (!m.Fixed.IsRaw) raw = false;
            if (m.Fixed.IsPackable) model.FixedRawConditions.Add($"{m.Fixed.TypeName}.ApexIsRawLayout");
        }
        model.FixedBytes = offset;
        model.FixedRawEligible = raw;
    }

    /// <summary>構造体のインスタンスフィールドが、直列化メンバーと同じ順序で 1 対 1 に対応するか。</summary>
    private static bool FieldsMatchMembers(TypeModel model)
    {
        var fields = model.Symbol.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst).ToList();
        if (fields.Count != model.Members.Count) return false;
        for (int i = 0; i < fields.Count; i++)
        {
            var target = (ISymbol?)fields[i].AssociatedSymbol ?? fields[i];
            if (!SymbolEqualityComparer.Default.Equals(target, model.Members[i].Symbol)) return false;
        }
        return true;
    }

    private void LayoutObject(TypeModel model)
    {
        int bit = 0;
        int fixedBytes = 0;
        int nullableFixed = 0;

        foreach (var m in model.Members)
        {
            var custom = GetAttribute(m.Symbol, "ApexPack.FormatterAttribute");
            if (custom is not null && custom.ConstructorArguments.Length == 1 && custom.ConstructorArguments[0].Value is ITypeSymbol formatterType)
            {
                m.Encoding = MemberEncoding.Variable;
                m.Formatter = Name(formatterType);
                continue;
            }

            var type = m.Type;
            if (type.SpecialType == SpecialType.System_Boolean)
            {
                m.Encoding = MemberEncoding.BoolBit;
                continue;
            }

            if (IsNullableValue(type, out var inner))
            {
                var innerFixed = GetFixed(inner);
                if (innerFixed is not null)
                {
                    m.Encoding = MemberEncoding.NullableFixed;
                    m.Fixed = innerFixed;
                    nullableFixed += innerFixed.Size;
                }
                else
                {
                    m.Encoding = MemberEncoding.NullableVariable;
                    m.Formatter = Formatter(inner, m.Symbol);
                }
                continue;
            }

            var fixedInfo = GetFixed(type);
            if (fixedInfo is not null)
            {
                m.Encoding = MemberEncoding.Fixed;
                m.Fixed = fixedInfo;
                fixedBytes += fixedInfo.Size;
                continue;
            }

            // null を取り得る参照型(? 注釈、または nullable 無効の文脈)は、null をマスクの 1 ビットで表し本体は値があるときだけ書く
            bool nullableReference = !type.IsValueType && type is not ITypeParameterSymbol && type.NullableAnnotation != NullableAnnotation.NotAnnotated;

            if (TryInlineCollection(type, out var element, out bool isList))
            {
                m.Encoding = MemberEncoding.InlineCollection;
                m.InlineIsList = isList;
                m.InlineElement = SharedName(element);
                m.InlineCallGenerated = element is INamedTypeSymbol inlineNamed && CanCallGeneratedNonNull(inlineNamed);
                m.Formatter = Formatter(element, m.Symbol);
                m.BitGuarded = nullableReference;
                continue;
            }

            m.Encoding = MemberEncoding.Variable;
            if (!type.IsValueType && type is INamedTypeSymbol named && IsPackable(named))
            {
                m.Formatter = $"{Ns}PackableNonNullFormatter<{SharedName(type)}>";
                m.CallGeneratedNonNull = CanCallGeneratedNonNull(named);
                m.CallOnNull = nullableReference && HasNullEntry(named, over: false);
                m.CallOnNullOver = model.IsCompat && nullableReference && HasNullEntry(named, over: true);
            }
            else
            {
                m.Formatter = Formatter(type, m.Symbol);
            }
            m.BitGuarded = nullableReference;
        }

        if (model.IsCompat)
        {
            foreach (var m in model.Members) m.WriteInPlace = m.Encoding == MemberEncoding.Variable && m.Symbol is IFieldSymbol
                && (CanChangeOnWrite(m.Type) || m.Formatter.StartsWith($"{Ns}CachedFormatter<", StringComparison.Ordinal));
            model.LastEarlyMember = FindLastEarlyMember(model);
        }

        // ビットはマスクの宣言順に割り当てる(クラスでマスクがあれば bit0 は非 null の印)
        int bitCount = model.Members.Count(UsesBit);
        model.BitCount = bitCount;
        model.HasMarkerBit = !model.IsValueType && bitCount > 0;
        bit = model.HasMarkerBit ? 1 : 0;
        foreach (var m in model.Members)
        {
            if (UsesBit(m))
            {
                m.Bit = bit++;
            }
        }

        model.FixedBytes = fixedBytes;
        model.NullableFixedMaxBytes = nullableFixed;
    }

    private bool CanCallGeneratedNonNull(INamedTypeSymbol named)
        => named.TypeKind == TypeKind.Class && !named.IsAbstract && !named.DeclaringSyntaxReferences.IsEmpty
            && GetPackableAttribute(named) is { } attribute && !IsCompat(attribute) && !ImplementsPackable(named)
            && !attribute.NamedArguments.Any(arg => arg.Key == "GenerateType" && arg.Value.Value is 1);

    /// <summary>
    /// 固定長のメンバーは可変長のメンバーより前に置くので、そのまま並びの順に処理すると、コールバックの順番が宣言順にならない。
    /// 宣言では後なのに先に処理される、コールバック付きのメンバーのうち、最後のものの位置を返す(なければ -1)。
    /// </summary>
    private int FindLastEarlyMember(TypeModel model)
    {
        int last = -1, latest = -1; // latest: ここまでの、利用者のコードを呼ぶメンバーのうち、いちばん後に処理される段階
        for (int i = 0; i < model.Members.Count; i++)
        {
            var m = model.Members[i];
            int stage = m.Encoding switch { MemberEncoding.Fixed or MemberEncoding.BoolBit => 0, MemberEncoding.NullableFixed => 1, _ => 2 };
            if (stage < 2 ? m.Fixed is not { HasCallback: true } : !MayRunUserCode(m)) continue;
            if (stage < latest) last = i;
            latest = Math.Max(latest, stage);
        }
        return last;
    }

    /// <summary>可変長のメンバーの読み書きで、コールバックや手書きのフォーマッタが呼ばれ得るか(分からなければ true)。</summary>
    private bool MayRunUserCode(MemberModel m)
    {
        return m.Formatter.Contains("CachedFormatter<") || GetAttribute(m.Symbol, "ApexPack.FormatterAttribute") is not null || Check(m.Type);

        bool Check(ITypeSymbol type) => type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => Check(array.ElementType),
            INamedTypeSymbol named => IsPackable(named) || named.TypeArguments.Any(Check),
            _ => false,
        };
    }

    /// <summary>書込のコールバックが、渡した変数の中身(構造体の値、またはクラスの参照そのもの)を変え得る型か。</summary>
    private static bool CanChangeOnWrite(ITypeSymbol type)
        => type.IsValueType || type is ITypeParameterSymbol
            || type is INamedTypeSymbol { TypeKind: TypeKind.Class } named && GetPackableAttribute(named) is { } attribute && IsCompat(attribute);

    /// <summary>書くと、渡された変数の中身が変わり得る互換型か。参照型のメンバーの先は、変数を写しても同じ物を指すので含めない。</summary>
    public static bool ChangesSource(TypeModel model)
    {
        if (!model.IsCompat || model.Kind is not (PackKind.Object or PackKind.FixedStruct)) return false;
        var callbacks = model.OnSerializing.Concat(model.OnSerialized);
        return model.IsValueType
            ? callbacks.Any(c => !c.IsStatic || c.WithStream) || model.Members.Any(m => m.Symbol is IFieldSymbol && (MayChange(m.Type) || m.Formatter.Contains("CachedFormatter<")))
            : callbacks.Any(c => c.IsStatic && c.WithStream);

        static bool MayChange(ITypeSymbol type)
            => type is ITypeParameterSymbol
               || type is INamedTypeSymbol { IsTupleType: true } tuple && tuple.TypeArguments.Any(MayChange)
               || type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } named && GetPackableAttribute(named) is { } attribute && IsCompat(attribute);
    }

    /// <summary>
    /// 値が null でも呼ぶ static コールバックがあり、生成コードが null 用の入口(ApexSerializeNull / ApexDeserializeNull)を持つ互換クラスか。
    /// </summary>
    /// <param name="named">メンバーの型。</param>
    /// <param name="over">既存の値へ読むときの入口(ApexReadOverNull)を調べる。こちらは、読込前のコールバックがインスタンスメソッドでも持つ。</param>
    private bool HasNullEntry(INamedTypeSymbol named, bool over)
    {
        if (named.TypeKind != TypeKind.Class || named.IsAbstract || GetPackableAttribute(named) is not { } attribute || !IsCompat(attribute)) return false;
        // 参照先のアセンブリでは private のコールバックが見えないので、生成済みの入口の有無で決める
        if (!SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, _compilation.Assembly)) return !named.GetMembers(over ? "ApexReadOverNull" : "ApexSerializeNull").IsEmpty;

        // VersionTolerant と Collection は、コールバックを呼ぶ生成コードを持たない
        if (ImplementsPackable(named) || attribute.ConstructorArguments.Any(a => a.Type?.ToDisplayString() == "MemoryPack.GenerateType" && a.Value is 1 or 3)) return false;
        if (!named.GetMembers().OfType<IMethodSymbol>().Any(method => method.MethodKind == MethodKind.Ordinary
            && (method.Parameters.Length == 0 || TakesStream(method))
            && (over ? HasAttribute(method, "ApexPack.OnDeserializingAttribute") : method.IsStatic && HasCallbackAttribute(method)))) return false;
        // 対象外の属性を使うメンバーがある型は、型ごと対象外になる
        for (var current = named; current is not null; current = current.BaseType)
        {
            if (current.GetMembers().Any(member => member.GetAttributes().Any(a => IsCompat(a) && IsUnsupportedCompatAttribute(a)))) return false;
        }
        return true;
    }

    private bool CanGraphRecurse(ITypeSymbol type, HashSet<ITypeSymbol> visiting, int depth)
    {
        if (depth > 16) return true;
        if (type.IsValueType)
        {
            if (type.IsUnmanagedType || type is not INamedTypeSymbol vnamed || !IsPackable(vnamed)) return false;
            if (!visiting.Add(vnamed)) return true;
            foreach (var member in GetCandidateMembers(vnamed))
            {
                if (CanGraphRecurse(member.Type, visiting, depth + 1)) return true;
            }
            visiting.Remove(vnamed);
            return false;
        }
        if (type.SpecialType == SpecialType.System_String) return false;
        if (type is IArrayTypeSymbol arr) return CanGraphRecurse(arr.ElementType, visiting, depth + 1);
        if (type is not INamedTypeSymbol named) return true;
        if (named.IsGenericType)
        {
            string def = DefinitionName(named);
            if (OneArg.ContainsKey(def) || TwoArg.ContainsKey(def))
            {
                foreach (var arg in named.TypeArguments)
                {
                    if (CanGraphRecurse(arg, visiting, depth + 1)) return true;
                }
                return false;
            }
        }
        if (!CanCallGeneratedNonNull(named)) return true;
        if (!visiting.Add(named)) return true;
        foreach (var member in GetCandidateMembers(named))
        {
            if (CanGraphRecurse(member.Type, visiting, depth + 1)) return true;
        }
        visiting.Remove(named);
        return false;
    }

    private IEnumerable<(ITypeSymbol Type, ISymbol Symbol)> GetCandidateMembers(INamedTypeSymbol symbol)
    {
        for (var cur = symbol; cur is not null && cur.SpecialType != SpecialType.System_Object; cur = cur.BaseType)
        {
            foreach (var member in cur.GetMembers())
            {
                if (member.IsStatic || member.IsImplicitlyDeclared) continue;
                if (member is IFieldSymbol f && !f.IsConst) yield return (f.Type, f);
                else if (member is IPropertySymbol p && !p.IsIndexer && p.GetMethod is not null) yield return (p.Type, p);
            }
        }
    }

    private static bool UsesBit(MemberModel m)
        => m.BitGuarded || m.Encoding is MemberEncoding.BoolBit or MemberEncoding.NullableFixed or MemberEncoding.NullableVariable;

    private bool TryInlineCollection(ITypeSymbol type, out ITypeSymbol element, out bool isList)
    {
        element = type;
        isList = false;
        if (type is IArrayTypeSymbol { IsSZArray: true } array)
        {
            element = array.ElementType;
        }
        else if (type is INamedTypeSymbol named && named.IsGenericType && DefinitionName(named) == "System.Collections.Generic.List<T>")
        {
            element = named.TypeArguments[0];
            isList = true;
        }
        else
        {
            return false;
        }
        return !element.IsValueType && element is not ITypeParameterSymbol && IsPackable(element);
    }

    private bool ValidateApexAttributes(INamedTypeSymbol symbol)
    {
        int diagnosticsBefore = _diagnostics.Count;
        bool constructorMarked = false;
        foreach (var member in symbol.GetMembers())
        {
            if (member is IFieldSymbol or IPropertySymbol)
            {
                var include = GetNativeAttribute(member, "ApexPack.IncludeAttribute");
                if (include is not null && GetNativeAttribute(member, "ApexPack.IgnoreAttribute") is not null)
                {
                    ReportAt(Diagnostics.ConflictingMemberAttributes, member,
                        include.ApplicationSyntaxReference?.GetSyntax().GetLocation(), member.Name);
                }
            }
            else if (member is IMethodSymbol method)
            {
                if (method.MethodKind == MethodKind.Constructor &&
                    GetNativeAttribute(method, "ApexPack.ConstructorAttribute") is { } constructor)
                {
                    if (constructorMarked)
                    {
                        ReportAt(Diagnostics.MultipleApexConstructors, method,
                            constructor.ApplicationSyntaxReference?.GetSyntax().GetLocation(), symbol.Name);
                    }
                    constructorMarked = true;
                }
                if (method.Parameters.Length == 0) continue;
                foreach (var attribute in method.GetAttributes())
                {
                    if (attribute.AttributeClass?.ToDisplayString() is
                        "ApexPack.OnSerializingAttribute" or "ApexPack.OnSerializedAttribute" or
                        "ApexPack.OnDeserializingAttribute" or "ApexPack.OnDeserializedAttribute")
                    {
                        ReportAt(Diagnostics.CallbackHasParameters, method,
                            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), method.Name);
                    }
                }
            }
        }
        return diagnosticsBefore == _diagnostics.Count;
    }

    private static AttributeData? GetNativeAttribute(ISymbol symbol, string name)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (HasName(attribute, name)) return attribute;
        }
        return null;
    }

    /// <summary>MemoryPack 互換: (ref MemoryPackWriter&lt;T&gt; writer, ref T? value) / (ref MemoryPackReader reader, ref T? value) を受け取るメソッドか。</summary>
    private static bool TakesStream(IMethodSymbol method)
        => method.Parameters.Length == 2
            && method.Parameters.All(p => p.RefKind == RefKind.Ref)
            && method.Parameters[0].Type.OriginalDefinition.ToDisplayString() is "MemoryPack.MemoryPackWriter<TBufferWriter>" or "MemoryPack.MemoryPackReader";

    private static bool HasStreamCallback(TypeModel model)
        => model.IsCompat && model.Symbol.GetMembers().OfType<IMethodSymbol>().Any(method
            => method.MethodKind == MethodKind.Ordinary && TakesStream(method) && HasCallbackAttribute(method));

    private static bool HasCallbackAttribute(IMethodSymbol method)
        => HasAttribute(method, "ApexPack.OnSerializingAttribute") || HasAttribute(method, "ApexPack.OnSerializedAttribute")
            || HasAttribute(method, "ApexPack.OnDeserializingAttribute") || HasAttribute(method, "ApexPack.OnDeserializedAttribute");

    private void CollectCallbacks(TypeModel model)
    {
        foreach (var method in model.Symbol.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.MethodKind != MethodKind.Ordinary) continue;
            bool withStream = model.IsCompat && TakesStream(method);
            if (method.Parameters.Length != 0 && !withStream) continue;
            var callback = new CallbackModel { Name = EscapeIdentifier(method.Name), IsStatic = method.IsStatic, WithStream = withStream };
            if (HasAttribute(method, "ApexPack.OnSerializingAttribute")) model.OnSerializing.Add(callback);
            if (HasAttribute(method, "ApexPack.OnSerializedAttribute")) model.OnSerialized.Add(callback);
            if (HasAttribute(method, "ApexPack.OnDeserializedAttribute")) model.OnDeserialized.Add(callback);
            if (HasAttribute(method, "ApexPack.OnDeserializingAttribute"))
            {
                if (!method.IsStatic && !model.CreateEarly && !model.IsCompat)
                {
                    Report(Diagnostics.InstanceOnDeserializing, method, method.Name);
                    continue;
                }
                model.OnDeserializing.Add(callback);
            }
        }
    }

    private void Report(DiagnosticDescriptor descriptor, ISymbol symbol, params object[] args)
        => ReportAt(descriptor, symbol, null, args);

    private void ReportAt(DiagnosticDescriptor descriptor, ISymbol symbol, Location? markedLocation, params object[] args)
    {
        var location = markedLocation ?? symbol.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None;
        _diagnostics.Add(Diagnostic.Create(descriptor, location, args));
    }
}
