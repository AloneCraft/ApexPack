using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using ApexPack.Buffers;

namespace ApexPack;

/// <summary>
/// 登録のない型のフォーマッタを実行時に組み立てる。結果は呼び出し元の <see cref="FormatterCache{T}"/> にだけ置かれ、ここでは何もキャッシュしない。
/// </summary>
/// <remarks>
/// NativeAOT では生成コードのモジュール初期化子による登録を使う。ここはその登録がない型のための経路。
/// </remarks>
public static partial class FormatterResolver
{

    private static readonly Dictionary<Type, Type> s_simple = new()
    {
        [typeof(string)] = typeof(StringFormatter),
        [typeof(Uri)] = typeof(UriFormatter),
        [typeof(Version)] = typeof(VersionFormatter),
        [typeof(BigInteger)] = typeof(BigIntegerFormatter),
        [typeof(StringBuilder)] = typeof(StringBuilderFormatter),
        [typeof(Type)] = typeof(TypeFormatter),
        [typeof(CultureInfo)] = typeof(CultureInfoFormatter),
        [typeof(TimeZoneInfo)] = typeof(TimeZoneInfoFormatter),
        [typeof(BitArray)] = typeof(BitArrayFormatter),
    };

    private static readonly HashSet<Type> s_scalars = new()
    {
        typeof(decimal), typeof(DateTime), typeof(TimeSpan), typeof(DateTimeOffset), typeof(Guid),
        typeof(DateOnly), typeof(TimeOnly), typeof(Half), typeof(Int128), typeof(UInt128), typeof(Rune),
        typeof(Complex), typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Quaternion), typeof(Plane),
        typeof(Matrix3x2), typeof(Matrix4x4),
#if NET11_0_OR_GREATER
        typeof(BFloat16), typeof(Decimal32), typeof(Decimal64), typeof(Decimal128),
        typeof(Complex<Half>), typeof(Complex<float>), typeof(Complex<double>), typeof(Complex<BFloat16>),
        typeof(Complex<Decimal32>), typeof(Complex<Decimal64>), typeof(Complex<Decimal128>),
#endif
    };

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "AOT では生成コードのモジュール初期化子で登録される。ここは登録のない型の非 AOT 経路。")]
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "同上")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "同上")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "同上")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "同上")]
    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "同上")]
    public static Formatter<T> Create<T>()
    {
        var formatterType = GetFormatterType(typeof(T), root: true);
        if (formatterType is null)
        {
            return new UnsupportedFormatter<T>();
        }

        bool preserveReferences = NeedsReferences(typeof(T), 0);
#if NET9_0_OR_GREATER
        if (!preserveReferences && BitConverter.IsLittleEndian && typeof(T) == typeof(SortedDictionary<int, int>)
            && formatterType == typeof(SortedDictionaryFormatter<int, int, ScalarFormatter<int>, ScalarFormatter<int>>))
        {
            return (Formatter<T>)(object)new SortedIntDictionaryRootFormatter();
        }
#endif
        if (!preserveReferences && typeof(T).IsSZArray)
        {
            var element = typeof(T).GetElementType()!;
#if NET9_0 || NET10_0_OR_GREATER
            if (BitConverter.IsLittleEndian && element.IsValueType && IsPackable(element)
                && formatterType.IsGenericType && formatterType.GetGenericTypeDefinition() == typeof(ArrayFormatter<,>))
            {
                var elementFormatter = formatterType.GetGenericArguments()[1];
                if (elementFormatter.IsGenericType && elementFormatter.GetGenericTypeDefinition() == typeof(PackableFormatter<>))
                {
                    var rawType = typeof(RawPackableArrayRootFormatter<>).MakeGenericType(element);
                    var raw = (Formatter<T>)Activator.CreateInstance(rawType)!;
                    if (raw.RootRawArrayElementSize > 0) return raw;
                }
            }
#endif
#if NET9_0_OR_GREATER
            // AOT では閉じた型のコードが残る保証がないので、従来の FormatterAdapter のままにする。
            if (RuntimeFeature.IsDynamicCodeSupported && BitConverter.IsLittleEndian
                && formatterType.IsGenericType && formatterType.GetGenericTypeDefinition() == typeof(ArrayFormatter<,>))
            {
                var elementFormatter = formatterType.GetGenericArguments()[1];
                if (elementFormatter.IsGenericType && elementFormatter.GetGenericTypeDefinition() == typeof(ScalarFormatter<>))
                {
                    var raw = (Formatter<T>)Activator.CreateInstance(typeof(RawScalarArrayRootFormatter<>).MakeGenericType(element))!;
                    if (raw.RootRawArrayElementSize > 0) return raw;
                }
            }
#endif
            if (TryGetExactNonNullSize(element, out int nonNullSize))
            {
                var exactType = typeof(ExactSizeArrayFormatter<,>).MakeGenericType(formatterType.GetGenericArguments());
                return (Formatter<T>)Activator.CreateInstance(exactType, new object[] { nonNullSize })!;
            }
        }
        if (!preserveReferences && typeof(T).IsGenericType && typeof(T).GetGenericTypeDefinition() == typeof(List<>))
        {
            var element = typeof(T).GetGenericArguments()[0];
            if (TryGetExactNonNullSize(element, out int nonNullSize))
            {
                var exactType = typeof(ExactSizeListFormatter<,>).MakeGenericType(formatterType.GetGenericArguments());
                return (Formatter<T>)Activator.CreateInstance(exactType, new object[] { nonNullSize })!;
            }
        }
        var adapterType = typeof(FormatterAdapter<,>).MakeGenericType(typeof(T), formatterType);
        // 引数は配列で渡す(bool 1 つだと CreateInstance(Type, bool nonPublic) が選ばれ、コンストラクタに渡らない)
        return (Formatter<T>)Activator.CreateInstance(adapterType, new object[] { preserveReferences })!;
    }

    /// <summary>
    /// ルートで参照追跡を始めるか。[Packable] 型は生成コードの static ApexPreserveReferences
    /// (自分かメンバーに参照保持の型を含む)で決め、配列・ジェネリック型(List&lt;Node&gt; など)は要素・型引数をたどる。
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "非 AOT 経路")]
    private static bool NeedsReferences(Type type, int depth)
    {
        if (depth > 8) return false;
        if (type.GetCustomAttribute<PackableAttribute>(inherit: false) is { PreserveReferences: true }) return true;
        if (IsPackable(type))
        {
            return type.GetProperty("ApexPreserveReferences", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is true;
        }
        if (type.IsArray) return NeedsReferences(type.GetElementType()!, depth + 1);
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                if (NeedsReferences(argument, depth + 1)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 型に対応する合成フォーマッタ型を返す。<paramref name="root"/> が false(要素位置)で未知の型なら
    /// <see cref="CachedFormatter{T}"/> を返し、利用者登録のフォーマッタへ委譲する。
    /// </summary>
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2076", Justification = "非 AOT 経路")]
    public static Type? GetFormatterType(Type type, bool root = false)
    {
        if (IsPackable(type))
        {
            if (!root && type.IsClass && !type.IsGenericType
                && type.GetNestedType("__ApexCollectionElement", BindingFlags.NonPublic) is { IsValueType: true } generated
                && generated.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                && typeof(IFormatter<>).MakeGenericType(type).IsAssignableFrom(generated))
                return generated;
            return typeof(PackableFormatter<>).MakeGenericType(type);
        }

        if (s_simple.TryGetValue(type, out var simple))
        {
            return simple;
        }

        if (type.IsPrimitive || type.IsEnum || s_scalars.Contains(type))
        {
            return typeof(ScalarFormatter<>).MakeGenericType(type);
        }

        if (type.IsArray)
        {
            var element = type.GetElementType()!;
            int rank = type.GetArrayRank();
            if (rank == 1 && type.IsSZArray)
            {
                var inner = Nullable.GetUnderlyingType(element);
                if (inner is not null)
                {
                    return typeof(NullableArrayFormatter<,>).MakeGenericType(inner, Element(inner));
                }
                return typeof(ArrayFormatter<,>).MakeGenericType(element, Element(element));
            }
            var md = rank switch
            {
                2 => typeof(Array2DFormatter<,>),
                3 => typeof(Array3DFormatter<,>),
                4 => typeof(Array4DFormatter<,>),
                _ => null
            };
            return md?.MakeGenericType(element, Element(element));
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();

            if (definition == typeof(Nullable<>))
            {
                return typeof(NullableFormatter<,>).MakeGenericType(args[0], Element(args[0]));
            }
            if (definition == typeof(List<>) && Nullable.GetUnderlyingType(args[0]) is { } nullableInner)
            {
                return typeof(NullableListFormatter<,>).MakeGenericType(nullableInner, Element(nullableInner));
            }
            if (s_oneArg.TryGetValue(definition, out var one))
            {
                return one.MakeGenericType(args[0], Element(args[0]));
            }
            if (s_twoArg.TryGetValue(definition, out var two))
            {
                return two.MakeGenericType(args[0], args[1], Element(args[0]), Element(args[1]));
            }
            var tuple = TupleFormatterDefinition(definition);
            if (tuple is not null)
            {
                var all = new Type[args.Length * 2];
                for (int i = 0; i < args.Length; i++)
                {
                    all[i] = args[i];
                    all[args.Length + i] = Element(args[i]);
                }
                return tuple.MakeGenericType(all);
            }
        }

        // 参照を含まない未知の構造体はそのままのメモリ表現で扱う(エンディアン非可搬)
        if (type.IsValueType && !ContainsReferences(type))
        {
            return typeof(ScalarFormatter<>).MakeGenericType(type);
        }

        return root ? null : typeof(CachedFormatter<>).MakeGenericType(type);
    }

    private static Type Element(Type type) => GetFormatterType(type, root: false)!;

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "非 AOT 経路")]
    internal static bool TryGetExactNonNullSize(Type element, out int nonNullSize)
    {
        if (element.IsClass && IsPackable(element)
            && element.GetMethod("ApexExactSize", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
                binder: null, types: [element.MakeByRefType()], modifiers: null) is { ReturnType: var sizeType }
            && sizeType == typeof(int))
        {
            var field = element.GetField("__ApexNonNullWireSize", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            nonNullSize = field is { IsLiteral: true } && field.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                && field.GetRawConstantValue() is int size ? size : 0;
            return true;
        }
        nonNullSize = 0;
        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "非 AOT 経路")]
    private static bool IsPackable(Type type)
    {
        foreach (var i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISerializePackable<>) && i.GetGenericArguments()[0] == type)
            {
                return true;
            }
        }
        return false;
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "非 AOT 経路")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "非 AOT 経路")]
    private static bool ContainsReferences(Type type)
    {
        var method = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!.MakeGenericMethod(type);
        return (bool)method.Invoke(null, null)!;
    }

    private static Type? TupleFormatterDefinition(Type definition)
    {
        if (definition == typeof(ValueTuple<>)) return typeof(ValueTupleFormatter<,>);
        if (definition == typeof(ValueTuple<,>)) return typeof(ValueTupleFormatter<,,,>);
        if (definition == typeof(ValueTuple<,,>)) return typeof(ValueTupleFormatter<,,,,,>);
        if (definition == typeof(ValueTuple<,,,>)) return typeof(ValueTupleFormatter<,,,,,,,>);
        if (definition == typeof(ValueTuple<,,,,>)) return typeof(ValueTupleFormatter<,,,,,,,,,>);
        if (definition == typeof(ValueTuple<,,,,,>)) return typeof(ValueTupleFormatter<,,,,,,,,,,,>);
        if (definition == typeof(ValueTuple<,,,,,,>)) return typeof(ValueTupleFormatter<,,,,,,,,,,,,,>);
        if (definition == typeof(ValueTuple<,,,,,,,>)) return typeof(ValueTupleFormatter<,,,,,,,,,,,,,,,>);
        if (definition == typeof(Tuple<>)) return typeof(TupleFormatter<,>);
        if (definition == typeof(Tuple<,>)) return typeof(TupleFormatter<,,,>);
        if (definition == typeof(Tuple<,,>)) return typeof(TupleFormatter<,,,,,>);
        if (definition == typeof(Tuple<,,,>)) return typeof(TupleFormatter<,,,,,,,>);
        if (definition == typeof(Tuple<,,,,>)) return typeof(TupleFormatter<,,,,,,,,,>);
        if (definition == typeof(Tuple<,,,,,>)) return typeof(TupleFormatter<,,,,,,,,,,,>);
        if (definition == typeof(Tuple<,,,,,,>)) return typeof(TupleFormatter<,,,,,,,,,,,,,>);
        if (definition == typeof(Tuple<,,,,,,,>)) return typeof(TupleFormatter<,,,,,,,,,,,,,,,>);
        return null;
    }
}

/// <summary>対応していない型。使った時点で例外を投げる。</summary>
internal sealed class UnsupportedFormatter<T> : Formatter<T>
{
    public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        => ThrowHelper.ThrowNotSupported(typeof(T));

    public override T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
    {
        ThrowHelper.ThrowNotSupported(typeof(T));
        return default!;
    }

    // 既存の値があっても、上の入口で「対応していない型」と伝える
    public override bool ReadsOver => false;
}
