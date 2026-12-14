# API リファレンス

.NET 10（`net10.0`）向けの公開 API をソースコードから自動生成しています（内部実装寄りの組み込みフォーマッタ群・低レベル補助型は除外しています）。

## コア API（`ApexPack`）

### シリアライズ / 設定
- [Serializer](xref:ApexPack.Serializer) — 値をバイト列に保存し、指定した型で読み戻す基本エントリポイント。
- [ParallelSerializer](xref:ApexPack.ParallelSerializer) — 大規模配列・バッチ向けの並列シリアライザー。
- [SerializerOptions](xref:ApexPack.SerializerOptions) / [SecurityOptions](xref:ApexPack.SecurityOptions) — 参照追跡・深度制限・サイズ上限などの実行オプション。
- [ISerializePackable\<T\>](xref:ApexPack.ISerializePackable`1) — ソース生成器が自動実装する高速シリアライズ契約。

### 属性（ソース生成設定）
- [PackableAttribute](xref:ApexPack.PackableAttribute) / [GenerateType](xref:ApexPack.GenerateType) — 対象型に付与し、シリアライザーコードを生成します。
- [UnionAttribute](xref:ApexPack.UnionAttribute) — 抽象クラス・インターフェースの多態シリアライズ定義。
- [OrderAttribute](xref:ApexPack.OrderAttribute) / [IgnoreAttribute](xref:ApexPack.IgnoreAttribute) / [IncludeAttribute](xref:ApexPack.IncludeAttribute) — メンバー順序・除外・明示包含の制御。
- [ConstructorAttribute](xref:ApexPack.ConstructorAttribute) / [FormatterAttribute](xref:ApexPack.FormatterAttribute) — 復元コンストラクタ・カスタムフォーマッタ指定。
- [OnSerializingAttribute](xref:ApexPack.OnSerializingAttribute) / [OnSerializedAttribute](xref:ApexPack.OnSerializedAttribute) / [OnDeserializingAttribute](xref:ApexPack.OnDeserializingAttribute) / [OnDeserializedAttribute](xref:ApexPack.OnDeserializedAttribute) — 直列化・復元前後のコールバック。

### カスタム拡張 / 例外
- [Formatter\<T\>](xref:ApexPack.Formatter`1) / [IFormatter\<T\>](xref:ApexPack.IFormatter`1) / [FormatterRegistry](xref:ApexPack.FormatterRegistry) — 任意型のカスタムフォーマッタ実装と登録。
- [DynamicUnion](xref:ApexPack.DynamicUnion) / [DynamicUnionFormatter\<T\>](xref:ApexPack.DynamicUnionFormatter`1) — 実行時に派生型を登録する動的 Union。
- [PackSecurityException](xref:ApexPack.PackSecurityException) / [FeatureNotSupportedException](xref:ApexPack.FeatureNotSupportedException) — 危険データ検知・未対応機能時の例外。

## MemoryPack 互換 API（`MemoryPack`）

- [MemoryPackSerializer](xref:MemoryPack.MemoryPackSerializer) — MemoryPack 互換のシリアライズ API。
- [MemoryPackableAttribute](xref:MemoryPack.MemoryPackableAttribute) / [MemoryPackUnionAttribute](xref:MemoryPack.MemoryPackUnionAttribute) — 既存の MemoryPack 属性からの移行用 API。
- [MemoryPackFormatterProvider](xref:MemoryPack.MemoryPackFormatterProvider) / [MemoryPackFormatter\<T\>](xref:MemoryPack.MemoryPackFormatter`1) — 互換フォーマッタ登録。

## 関連ドキュメント

- [トップ & ベンチマーク比較チャート](../index.html)
- [QuickStart・使い方](../index.html#quickstart)
- [WebAssembly 体験版](../demo/index.html)
- [保存形式（WireFormat）](../WireFormat.md)
