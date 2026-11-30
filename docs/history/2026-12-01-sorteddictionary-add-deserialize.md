# 一括構築を使わない SortedDictionary の逆直列化

2026-12-01 時点で追加調査を保留。対象は .NET 11.0.0 Release の `SortedDictionary<int,int>` 1,024件と MemoryPack 1.22.0。昇順一括構築の効果と分け、従来どおり各ペアを `Add` する経路で公開 `Deserialize` の残差を追う。将来、AI による機械語と実行トレースの照合や、ランタイム診断の精度が向上したときの再開用とする。

- **観測済み。** 本文を一度検証する8 B読み取り＋従来の `Add` では、対MemoryPackの組内差の中央値は、読み取り単体で −0.161 µs（ApexPack 10/10勝）、公開APIで +0.473 µs（9/10劣後）。同じ復元済みペアを使う `Add` 単体の A/A 対照は +0.105 µs、読み取りと `Add` の再現ループは対MemoryPack −0.827 µs。各区間の独立測定値を差し引いて公開APIの内訳にはできない。[8 B＋Add](../../artifacts/nonnullable-parity/ranked/SortedDictionaryAddOnly11/README.md) · [切り分け](../../artifacts/nonnullable-parity/ranked/SortedDictionaryInterleave11/README.md)
- **呼び出し境界の証拠。** 8 B読み取りと `Add` を保ち、辞書フォーマッターの `Read` に `NoInlining` だけを付けた別の10組では、対MemoryPackの組内差が +0.320 µs から −1.763 µs（−5.48%）に反転。7/10勝。メソッド本体のILは一致し、Tier 1の呼び出し元に明示的な呼び出しが残ることを逆アセンブルで確認した。差を生んだ個別の命令、分岐や配置の寄与は未確定。この属性は隔離試作。[結果・逆アセンブル・パッチ](../../artifacts/nonnullable-parity/ranked/SortedDictionaryNoInline11/README.md)
- **旧4 B×2の別現象。** 約5 µsの読み取り単体の劣後は、通常入口Tier 1のロード前に見られた。ロード後は両者とも約1.6 µs。チェックと位置更新を各2回に保ったまま汎用フォーマッターの補助呼び出し群を外した診断で、ロード前でも勝敗が反転した。こちらの差を、8 B経路の公開API残差の内訳として扱わない。[Tier移行のブロック計測](../../artifacts/nonnullable-parity/ranked/SortedDictionaryReadTier11Extended/README.md) · [要因別の対照](../../artifacts/nonnullable-parity/ranked/SortedDictionaryReadCodegen11/README.md)
- **再開時の実験。** 保存済みの入力・DLLハッシュ・組を照合し、`Add` 単体の A/A と公開APIの A/B を同じ入力、Release、GC、CPU、ウォームアップ条件で取り直す。公開入口から辞書読み取りと `Add` までを、計測区間内の実行アドレスに基づいて Tier 0／通常入口 Tier 1／OSR の版、GCと照合する。差が再現した段階で、同じJIT段階に揃えて呼び出し境界、分岐、コード配置を一要因ずつ変える。効果は独立した再測定で確認し、旧ワイヤ、重複時の例外と読み取り位置、切断、割り当ても照合する。現状の証拠の対象は上記1条件。ほかの型・件数・ランタイムに広げる場合は別途確認する。

詳細な調査記録と計測の生データは、元のローカルチェックアウトの `artifacts/nonnullable-parity/ranked/` に保存。本文の参照先はその保存物を指す。 [元の調査記録](../../artifacts/nonnullable-parity/ranked/Remaining13/FINDINGS.md)
