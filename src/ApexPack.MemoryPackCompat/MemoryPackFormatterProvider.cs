using System.Diagnostics.CodeAnalysis;
using ApexPack;
using MemoryPack.Internal;

namespace MemoryPack
{
    /// <summary>
    /// MemoryPack のフォーマッタ登録。登録先は ApexPack の <see cref="FormatterCache{T}"/> と <see cref="FormatterRegistry"/>
    /// (どちらも型を強く握らない。アンロード可能性の不変条件)。
    /// </summary>
    public static class MemoryPackFormatterProvider
    {
        /// <summary>
        /// フォーマッタを登録する。ApexPack はその型を一度使うとフォーマッタを固定するので、使った後の差し替えは対象外。
        /// </summary>
        public static void Register<T>(MemoryPackFormatter<T> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Formatter<T> apex = formatter is IApexFormatterSource<T> source
                ? source.CreateApexFormatter()
                : new MemoryPackFormatterBridge<T>(formatter);
            if (!FormatterCache<T>.Register(apex))
            {
                ApexCompatThrow.Feature(ApexCompatThrow.LateReplaceFeature);
            }
        }

        public static void Register<T>()
            where T : IMemoryPackFormatterRegister
            => T.RegisterFormatter();

        /// <summary>開いたジェネリック型に、開いたフォーマッタ型(<see cref="MemoryPackFormatter{T}"/> の派生)を登録する。</summary>
        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "ジェネリック型の一括登録は実行時に型を閉じる")]
        [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "同上")]
        [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "同上")]
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "同上")]
        public static void RegisterGenericType(Type genericType, Type genericFormatterType)
        {
            ArgumentNullException.ThrowIfNull(genericType);
            ArgumentNullException.ThrowIfNull(genericFormatterType);
            FormatterRegistry.RegisterGenericFactory(genericType, closed =>
            {
                var formatterType = genericFormatterType.MakeGenericType(closed.GetGenericArguments());
                var formatter = Activator.CreateInstance(formatterType)!;
                // フォーマッタが扱う型は closed と注釈(?)だけ違うことがある。実行時の型は同じ
                var bridgeType = typeof(MemoryPackFormatterBridge<>).MakeGenericType(closed);
                return Activator.CreateInstance(bridgeType, formatter)!;
            });
        }

        /// <summary>独自のコレクション型を登録する(件数 + 要素の形式)。</summary>
        public static void RegisterCollection<TCollection, TElement>()
            where TCollection : ICollection<TElement?>, new()
            => FormatterCache<TCollection>.Register(new ApexCollectionFormatter<TCollection, TElement>());
    }

    /// <summary>ApexPack のフォーマッタを直接作れる互換フォーマッタ(橋渡しを通さない)。</summary>
    internal interface IApexFormatterSource<T>
    {
        Formatter<T> CreateApexFormatter();
    }

    internal sealed class ApexCollectionFormatter<TCollection, TElement> : Formatter<TCollection>
        where TCollection : ICollection<TElement?>, new()
    {
        public override void Write<TWriter, TTracker>(ref TWriter writer, scoped in TCollection value, ref TTracker tracker)
        {
            if (value is null)
            {
                ApexPack.Buffers.BufferExtensions.WriteNullCollectionHeader(ref writer);
                return;
            }
            ApexPack.Buffers.BufferExtensions.WriteCollectionHeader(ref writer, value.Count);
            var element = FormatterCache<TElement?>.Instance;
            foreach (var item in value)
            {
                element.Write(ref writer, in item, ref tracker);
            }
        }

        public override TCollection Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        {
            int count = ApexPack.Buffers.BufferExtensions.ReadCollectionHeader(ref reader, ref guard);
            if (count < 0) return default!;
            var collection = new TCollection();
            var element = FormatterCache<TElement?>.Instance;
            for (int i = 0; i < count; i++)
            {
                collection.Add(element.Read(ref reader, ref tracker, ref guard));
            }
            return collection;
        }

        // MemoryPack と同じく、既存のインスタンスがあっても新しく作る
        public override bool ReadsOver => false;
    }
}

namespace MemoryPack.Formatters
{
    /// <summary>
    /// 実行時 Union(MemoryPack と同じ使い方)。中身は ApexPack の <see cref="ApexPack.DynamicUnionFormatter{T}"/>。
    /// </summary>
    public sealed class DynamicUnionFormatter<T> : MemoryPackFormatter<T>, IApexFormatterSource<T>
        where T : class
    {
        private readonly ApexPack.DynamicUnionFormatter<T> _inner;

        public DynamicUnionFormatter(params (ushort Tag, Type Type)[] memoryPackUnions)
            => _inner = new ApexPack.DynamicUnionFormatter<T>(memoryPackUnions);

        public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref T? value)
        {
            var tracker = new NullReferenceTracker();
            _inner.Write(ref writer, in value!, ref tracker);
        }

        public override void Deserialize(ref MemoryPackReader reader, scoped ref T? value)
        {
            var tracker = new NullReferenceTracker();
            var guard = new TrustedSecurityGuard();
            value = value is null ? _inner.Read(ref reader, ref tracker, ref guard) : _inner.ReadOver(ref reader, value, ref tracker, ref guard);
        }

        Formatter<T> IApexFormatterSource<T>.CreateApexFormatter() => _inner;
    }
}
