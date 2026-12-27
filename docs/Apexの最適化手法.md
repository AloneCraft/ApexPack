# Apexの最適化手法

対象は 2026-12-02 の `c6c6ba4`。ApexPack の Git 履歴を初期実装からたどり、現行の Core、Generator、MemoryPack 互換層、生成用テンプレートと測定記録で確認した手法をまとめた。同じ手法の型・サイズ・ランタイム違いは同じ行に集めた。横展開先、対応するコード位置、試験条件は [未適用の高速化候補一覧](#高速化候補一覧) を参照。スカラー配列とDictionaryの読込（05・15）、見送った手法、採用の確かめ方には、2026-12-22 の変更と測定も反映した。候補1・4・5・10は、2026-12-24 時点の実装に合わせた。末尾の対応表は 2026-12-02 時点の測定値で、最新値は [公開ページ](index.html#charts) にある。

## 履歴の読み方

| 時期・コミット | 導入・発展した手法 |
|---|---|
| `5ab0ff7` ～ `cd5501b` | 初期のビット詰め、SIMD、UTF-16のブロック転送、型別生成、チャンク並列化。初期形式と現在のv2は別世代。 |
| `841cd14` ～ `22e7125` | v2の長さ・文字列・null表現、型引数で合成するフォーマッタ、固定長型の直接入出力、具象型列挙、トラッカーとバッファの再利用。 |
| `8f4628e` ～ `ea6f30a` | パディングを除く転送、具象ルートの生成、参照型要素のまとめ読み、固定幅配列・文字列・辞書のランタイム別経路。 |
| `72d0144` ～ `194ae3b` | 昇順辞書・SortedListの一括構築、固定幅キーペアの一括読込、順序崩れ・重複時のAddへの復帰。 |
| `b0237bc` | 型単位の差分生成、型規則の共通化、分割入力の直接復元、nullable配列・短文・参照ID・辞書の改善。 |
| `c6c6ba4` | nullableループの初回JIT最適化、短いraw配列の直接転送、生成した子メソッドの直呼び、昇順辞書と件数不明の列挙で一時配列を再利用。 |

## 保存表現とCPUの処理

| 番号 | 手法 | どこで何を省くか・適用条件 |
|---|---|---|
| 01 | 短いヘッダーとマスク | 長さ・Unionタグ・参照IDに小さい値を短く表すCompactUIntを使う。オブジェクトのbool、nullable、null可参照をマスクに集約し、存在する本文だけを書く。確定した非nullの位置では余分な標識を省き、条件の合う固定クラスは標識と本文をまとめる。v2の正確なバイト列が条件。[保存形式](WireFormat.md) · [生成器](../src/ApexPack.Generator/CodeEmitter.cs) |
| 02 | 固定幅・エンディアンを先に決める | 固定幅のスカラー、ValueTuple、パック可能型、条件付き固定長のジェネリック構造体を型メタデータで判定。LEで表現が一致する場合は非整列ロード・ストア。不一致なら成分ごとの符号化を使う。[Wire](../src/ApexPack.Core/Buffers/Wire.cs) · [タプル](../src/ApexPack.Core/Formatters/TupleFormatters.cs) |
| 03 | 連続フィールドと配列をまとめてコピー | 生成器が連続する固定幅フィールドをグループ化し、実レイアウトを確認。列では本文長を先に検査し、要素ごとの境界検査と呼出しをまとめる。2～4次元配列も行優先のSpanへ変換する。[生成器](../src/ApexPack.Generator/CodeEmitter.cs) · [Sequence](../src/ApexPack.Core/Formatters/Sequence.cs) · [MultiDim](../src/ApexPack.Core/Formatters/MiscFormatters.cs) |
| 04 | パディングを飛ばす | 末尾だけに詰め物がある型は有効な先頭バイトだけを転送する。配列はメモリ上のstrideとワイヤ幅を分け、PackStrided / UnpackStridedで詰め直す。内部の穴や参照を持つ型へ拡張するには別のレイアウト証明が要る。[Wire](../src/ApexPack.Core/Buffers/Wire.cs) |
| 05 | サイズ別・CPU別のコピー | 短いヘッダー、1要素、16 B×32、12 Bや128 B要素、大きい本文を区別。固定幅の展開コピー、非整列ブロック転送、ベクトル転送、条件付きで整列した非一時ストアを使う。.NET 11のraw配列書込は、AVXが使えて本文が256 KiB以上のときに非一時ストアを使い、128 KiBでは通常のコピーで書く。GCを強制しない製品交互計測では128 B要素1,024件が10.90%、同じ本文サイズの16 B要素8,192件が11.95%短縮した。.NET 9の4 B raw値32要素は、正規の1 B件数ヘッダーを書き、128 Bを結果配列へ固定長コピーする。int[]の製品交互計測で13.38%短縮し、出力129 Bと割り当て160 B/回は同じ。.NET 9の16 B raw値32要素は、512 Bの固定長非整列コピーで結果配列へ転送する。製品書込は16.46～28.05%短縮した。128 B raw値32要素も4,096 Bを固定長コピーし、.NET 9の製品書込は交互測定で7.60～9.32%、.NET 11の製品読込は公開計測で10.43～12.72%短縮した。.NET 9の読み込みにも正規32件の本文を一括取得する経路を使い、交互測定で13.11%短縮した。.NET 10の短い128 B配列は本文4,096 B以上で未初期化の結果配列へ直接読み、32件は10.56%短縮した。どちらも割り当て4,120 B/回は同じ。標準のint配列は、リトルエンディアンの信頼済み連続入力で3バイトの件数ヘッダーと本文長をまとめて検証してから、結果配列に直接コピーする。.NET 9では正規の3バイトヘッダー付き配列の最小長より短い入力を従来経路で読む。.NET 10の128 B raw値の短いルート配列で、本文が4,096 B以上なら、結果配列を未初期化で確保してヘッダーと本文ですべて埋める。32要素の製品書込は12.56～19.20%短縮した。.NET 11の16 B raw値32要素は、ルートで正規ヘッダーと残りの512 Bを検証して結果配列へ直接転送する。製品交互計測で14.20%短縮し、割り当て536 B/回は同じ。.NET 11のBFloat16配列にも直接書込がある。同ランタイムの128 B raw値1要素のルート配列は、正規のヘッダーと入力全長を確認して本文を結果配列に直接転送する。製品ビルドで読込が59.10～59.83%短縮し、152 B/回の割り当ては同じだった。int[]やGuid[]などスカラー配列のルートも、1・3 Bの件数ヘッダーを入力から直接読み、本文を未初期化の結果配列へ一括コピーする。reader・追跡・共有ジェネリックの型検索を省く。空・null・長いヘッダー・途中切れは従来経路で読む。製品交互計測でint[] 32件の読込は.NET 9・10・11の順に20.61%・33.95%・28.07%短縮し、割り当ては同じ。1,024件はコピーが大半を占めるので、差は揺れの範囲だった。NativeAOTでは登録済みのFormatterAdapterを使う。[書込](../src/ApexPack.Core/Serializer.cs) · [読込](../src/ApexPack.Core/Formatters/IFormatter.cs) · [raw配列](../src/ApexPack.Core/Formatters/RawPackableArrayRootFormatter.cs) · [スカラー配列](../src/ApexPack.Core/Formatters/RawScalarArrayRootFormatter.cs) |
| 06 | nullable列の圧縮・展開 | 配列とListで存在ビットマップ＋有効値のみを共有。固定幅なら書込上限を予約し実使用分だけ進める。復元はpopcountで本文長を検証し、全nullなら結果をクリア。可変幅のビットマップ退避は小サイズをスタック、大サイズをプールに置く。[NullableSequence](../src/ApexPack.Core/Formatters/MiscFormatters.cs) |
| 07 | SIMDの並べ替えと密度別処理 | 4/8 B値、LE、AVX2、Nullableの実配置を確認してベクトル化。4 B経路は8要素分の存在ビットと並べ替え・長さ表を使い、密な先頭区間をまとめて書く。末尾や非対応CPUにはスカラー経路。Write32 / Read32 は初回から最適化する。[NullableVector](../src/ApexPack.Core/Formatters/NullableVector.cs) |
| 08 | 文字種判定と変換をまとめる | Latin-1へ縮めながら判定し、必要時はUTF-16へ切り替える。.NET 9と.NET 11以降のリトルエンディアン環境では、4～7文字の文字列を4文字ずつ検査し、全てLatin-1ならヘッダーと詰めた本文を直接書く。範囲外やUTF-16は共通経路で処理する。.NET 9・10では縮小ループのTryNarrowだけを独立して初回JITから最適化し、UTF-16のフォールバックを含むWriteCharsには段階的JITを適用する。.NET 11以降では共通のWriteCharsを初回のJITコンパイルから最適化する。256文字のクラス配列32件の書込が製品ビルドで50.92～51.56%短縮し、出力8,449 Bと割り当て8,480 B/回は一致した。読込は結果文字列への直接展開や短文ベクトル化を使う。[文字列コーデック](../src/ApexPack.Core/Buffers/StringCodec.cs) · [ペアの入口](../src/ApexPack.Core/Formatters/Sequence.cs) |

## メモリ、コレクション、I/O

| 番号 | 手法 | どこで何を省くか・適用条件 |
|---|---|---|
| 09 | 正確な長さで結果へ直接書く | 固定幅、ExactSize、件数×幅、生成した非null本文サイズから出力長を求める。byte配列を1回確保してSpanへ書く。クラス配列は1件なら同じ要素をサイズ算出と書込に使い、多件ならnull・参照追跡・サイズ超過を確認する。.NET 9・10・11では複数の固定長クラス本文を書くSerializeFixedBodiesを初回のJITから最適化する。製品交互計測で16 Bクラス32件は24.32～27.97%、1,024件は11.03～17.65%、128 Bクラス32件は20.49～26.72%短縮し、出力と割り当ては同じだった。全バイトを埋める経路には未初期化配列も使う。.NET 9の制約付き固定長書込は、1〜64 Bなら通常の配列確保を使う。パディング付き構造体は製品交互計測で3.71%短縮し、出力15 Bと割り当て40 B/回は同じ。.NET 10の制約付き固定長書込は、1〜16 Bなら通常の配列確保を使う。パディング付き構造体の製品交互計測は9.00%短縮し、出力15 Bと割り当て40 B/回は同じ。.NET 10で値渡しの公開APIから128 Bのraw構造体単体を書くときも通常の配列確保を使う。ロード順を均等にした製品交互計測216組で23.86%短縮し、出力128 B・割り当て152 B/回は同じだった。[アダプタ](../src/ApexPack.Core/Formatters/IFormatter.cs) · [クラス配列](../src/ApexPack.Core/Formatters/ExactSizeArrayFormatter.cs) |
| 10 | バッファ成長時のコピーを遅らせる | 初期領域を再利用し、不足時は次の領域を借りる。最初の退避セグメントはフィールドに置き、さらに伸びた場合だけリストを作る。配列を返す時に1回結合する。Span・IBufferWriterを渡せる入口では宛先へ直接書く。[BufferWriter](../src/ApexPack.Core/Buffers/BufferWriter.cs) · [公開入口](../src/ApexPack.Core/Serializer.cs) |
| 11 | 連続入力を借用し、分割入力は結果へ集める | 単一セグメントはFirstSpanを使用。標準の整数・浮動小数点配列（候補3）は最大5 Bの長さを読み、残量を検証しセグメントから結果へ転送。公開可能なMemoryStreamはバッファを借り、読んだ1件分だけPositionを進める。[Core](../src/ApexPack.Core/Serializer.cs) |
| 12 | 件数と具象型に合わせて列挙・構築 | 配列・List・派生List・MemoryはSpanを使い、結果Listは容量とCountを確定して内部Spanへ復元。.NET 10・11で標準のList<int>を3 B件数ヘッダーの範囲で書く場合は、要素のSpanから結果配列へ一括転送する。.NET 11では具体的なListFormatter<int, ScalarFormatter<int>>を使用するアダプター内で選択し、他のコレクションを通る公開入口への分岐追加を避ける。製品交互計測で1,024件は.NET 10で27.80%、.NET 11で24.35%短縮し、出力4,099 Bと割り当て4,128 B/回は同じ。ICollectionではプール＋CopyTo、独自コレクションでは具象Add/EnsureCapacityを使う。Stackは逆順、Queueは順序を保ち、LinkedListの条件付き直接復元や小さなStack/FrozenSetのインライン一時領域もある。標準intのLinkedListを書き込む場合も、LEのSpanで本文全体が収まれば一度だけ予約する。3ランタイムの製品交互計測で32件は20.58～28.52%、1,024件は28.64～31.10%短縮し、出力と割り当ては同じ。.NET 9・10・11ではLinkedListの共通書込を初回のJITから最適化する。一括予約を含む版からの製品交互計測で、固定長クラス値は32件が16.06～21.90%、1,024件が14.93～19.31%、整数は32件が58.05～59.62%、1,024件が63.86～68.27%短縮した。出力と割り当ては同じ。標準int要素の連続LE入力では、LinkedListの本文を一度に検査し、4 Bずつ復元してノードを追加する。3ランタイムで32件は14.91～19.27%、1,024件は12.11～23.85%短縮した。.NET 9・10・11では信頼済み・追跡なしのLinkedList参照型経路で、既存の一時領域に最大8件を復元してからノードへ追加する。.NET 9の製品交互測定では1,024件が13.49%、32件が4.20%短縮した。.NET 10の製品交互測定では1,024件が18.89%、32件が5.84%短縮した。.NET 11の製品ベンチマークでは1,024件が13.86～19.83%、32件が6.51～20.73%短縮した。[列処理](../src/ApexPack.Core/Formatters/Sequence.cs) · [生成元](../tools/gen_collections.py) |
| 13 | 件数不明の列挙を1回で蓄積 | ArrayPoolの容量を段階的に増やし、有効範囲だけを書く。列挙子のDisposeを終えてから要素を符号化。例外時も返却し参照を消す。FullJoinの中間リストを削減した経路。.NET 11では件数不明の書き込みを初回のJITから最適化し、製品の交互測定でFullJoin 1,500件が6.40%、同じ値を返す遅延列挙が18.71%短縮した。FullJoinの出力19,393 Bと割り当て171,240 B/回は同じだった。[WriteUnknownCount](../src/ApexPack.Core/Formatters/Sequence.cs) |
| 14 | 中間のBCLオブジェクトを省く | ILookupはグループを直接構築しnullキーは別管理。ImmutableArrayは取得した配列をそのまま包む。ConcurrentDictionaryは容量を先に与える。BitArrayはTFMに応じビット領域へアクセスし、BigIntegerはTryWriteBytesで宛先へ出力。StringBuilderは中間stringを経ずに復元し、大きな単一チャンクのASCIIでは結果配列へ直接書く。[組込み型](../src/ApexPack.Core/Formatters/MiscFormatters.cs) · [コレクション](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs) |
| 15 | 辞書の固定幅ペアをまとめる | 標準int/intならキーと値を8 Bとして読み書き。標準int/intのDictionaryを連続したLE入力から読むときは、全ペアを一度に取得する。16件以上なら、空の辞書の内部配列へバケットとペアを直接並べる。製品交互計測の読込は.NET 9・10・11の順に、32件で47.97%・44.71%・45.48%、1,024件で51.83%・55.28%・52.69%短縮し、割り当ては同じ。内部項目の名前と型を照合し、公開APIで作った辞書と内部の並びが一致したときだけ使う。それ以外のランタイム、NativeAOT、重複キー、16件未満では、1件ずつ追加する。標準intのキーと値を持つSortedList 1,024件は、十分なリトルエンディアンの連続出力とSSE2がある場合に、比較器順に並ぶキー配列と値配列を4件ずつ交互に並べて本文へ書く。.NET 9・10・11の製品交互計測で書込79.50～80.52%短縮し、出力8,195 B・割り当て8,224 B/回は同じ。その他の件数や内部配列を取得できない場合は、既存の添字または列挙の経路で書く。整数SortedListの昇順1,024件では、SSE2で4件ずつキーと値に分けて順序を検証しながら結果へ直接書く。製品交互計測の読込は.NET 9・10・11で68.34～71.79%短縮し、割り当ては8,304 B/回で同じ。SSE2が使えない場合は既存のスカラー経路を使う。ルートのSortedDictionary<int,int> 1,024件はBCLのCopyToでプール済みペア配列に取り込み、列挙子で変更を検出してから既存の8 Bペア形式で書く。.NET 9・10・11で58.36～66.00%短縮し、GC割り当ては304～312 B/回増えた。.NET 9・10・11ではペアのサイズ・キーと値の並びを検証し、既存の8 B形式と一致した場合にプール内の有効範囲を本文へ一括転送する。従来のペア単位書込からランタイム順に28.41%／25.17%／24.41%短縮し、出力8,195 Bと各ランタイムの割り当ては同じだった。件数・長さ・列挙の変化を確認し、Add時の重複例外とreaderの位置を保つ。[辞書群](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs) · [Dictionaryの直接構築](../src/ApexPack.Core/Formatters/IntDictionaryBuilder.cs) · [既存試験](../tests/ApexPack.Tests/FixedIntDictionaryReadTests.cs) |
| 16 | 昇順データから完成形を作る | 対象条件下でSortedDictionaryは検証したペアから木を構築、SortedListはキー・値配列を埋める。.NET 9・10・11では、標準intキーと標準int値または対応する参照型値の32件も木構築の対象にする。整数32件はワイヤの8 Bペアをプールした32要素へ読み、昇順なら直接木を構築する。製品読込は3ランタイムで87.02～87.60%短縮した。固定長クラス値32件の製品読込は、.NET 9で64.41～66.86%、.NET 10で71.38～72.29%、.NET 11で70.27～71.15%短縮した。intキー1,024件経路のペア配列はプール化。符号付きsbyte/intも専用処理で、ペア配列をプールから借りる。内部ヘルパー不在、順序崩れ、重複は通常経路の動作を保つ。[木](../src/ApexPack.Core/Formatters/SortedDictionaryAscending.cs) · [SortedList](../src/ApexPack.Core/Formatters/SortedListAscendingInt.cs) |
| 17 | 参照追跡の表を必要な方向だけ持つ | 追跡不要ならNullReferenceTracker。追跡時は書込の同一性ハッシュ検索と登録をまとめ、読込はIDから配列で引く。作業領域をスレッド単位で再利用し、戻す際に参照を解放する。共有オブジェクトと循環のID発行順を維持する。.NET 9・10・11で作業表に空きがあるとき、新しい参照の登録に検索済みバケットを使う。.NET 9の二分木100件と共有1,000件は6.00%・3.36%、.NET 10の4種類・各2サイズは4.46～9.27%短縮した。製品の交互測定で二分木100件・1,000件は7.06%・5.63%、チェーン1,000件は4.56%、共有・非循環1,000件は3.60%短縮した。参照グラフの出力と割り当ては同じ。.NET 9・10・11では、参照を保持しコールバックを持たない生成型の本文読込を、初回のJITコンパイルから最適化する。チェーン100ノードと循環100／1,000ノードの製品交互計測では、.NET 9で35.08～35.72%、.NET 10で47.59～49.77%、.NET 11で45.58～48.34%短縮した。同じ製品で二分木と共有・非循環の各100／1,000ノード、チェーン1,000ノード、既存の循環シナリオも追加計測した。これらの短縮率は.NET 9で28.96～37.51%、.NET 10で37.70～55.39%、.NET 11で38.21～54.74%。参照IDの登録順、同一性の復元、検査、割り当ては従来どおり。[参照追跡](../src/ApexPack.Core/References/IReferenceTracker.cs) |
| 18 | 独立チャンクを並列処理 | 明示的なApexPackParallel APIではオフセット表とチャンクを使い、読み書きをParallel.Forで分担する。読込は最終配列の担当範囲へ書く。APXPヘッダーとチャンク単位の参照契約を持つ。[並列API](../src/ApexPack.Core/Parallel/ParallelSerializer.cs) |

## 呼び出しとコード生成

| 番号 | 手法 | どこで何を省くか・適用条件 |
|---|---|---|
| 19 | フォーマッタ・検査・追跡を型で選ぶ | structのフォーマッタ、静的インターフェースメソッド、ref/byref、型別のstaticキャッシュ、信頼済み/制限付きguardで、ホットループの反射、boxing、仮想呼出しを削る。.NET 9の固定長ルートでは、呼出側がTier 1になっても別呼出しで残るReadFixedRootを初回から最適化する。.NET 9・10・11の固定長クラス単体では、マーカーと固定本文をまとめて検査できる生成ルートのDeserializeも初回から最適化する。製品交互計測で16 Bクラス／128 Bクラスは.NET 9で6.69%／7.22%、.NET 10で6.16%／4.71%、.NET 11で6.33%／4.58%短縮し、復元時の割り当て32 B／144 Bは同じ。.NET 9・10・11の制約付き公開APIで固定長・正確なサイズの事前算出・参照追跡の各経路から外れる書き込みも、SerializeVariableを初回から最適化する。製品交互計測でPerson／Strings／NestedObjectは.NET 9で12.75%／9.52%／7.49%、.NET 10で29.41%／20.75%／18.25%、.NET 11で28.06%／18.20%／18.37%短縮し、出力と割り当ては一致した。.NET 9・10・11の生成Union読込ではタグと具象型の判定を行うメソッドを初回から最適化する。PolymorphicShapeの製品交互計測はランタイム順に8.51%／7.90%／5.11%短縮し、復元の割り当て72 B/回は同じ。タグの形式、型の選択、参照追跡と安全性検査は従来の経路を使う。.NET 9・10・11では、参照追跡やコールバックのない固定長クラスのコレクション読込ループを生成する際、TryReadElementsを初回から最適化する。16 BクラスのList 1,024件は.NET 9で7.38～11.67%、.NET 10で6.50%、.NET 11で5.98%短縮し、128 Bクラス配列32件は.NET 10で5.90%、.NET 11で7.84%短縮した。同じ製品バイナリでは16 Bクラス配列32件／1,024件と128 Bクラス配列1,024件も、.NET 10で6.19%／7.36%／7.41%、.NET 11で9.51%／8.54%／6.43%短縮した。参照追跡やコールバックがなく、生成された具象クラスの子を1つだけ持つ親の本文書込も、.NET 11では初回JITから最適化する。親の配列1,024件の製品交互計測で子がnull許容／必須の場合は30.63%／46.89%短縮し、出力17,411 Bと割り当て17,440 B/回が一致した。生成された具象クラスの子を1つだけ持つ親にも、.NET 9・11では追跡・コールバックなしの条件で同じループ最適化を適用する。製品バイナリの交互測定で親の配列1,024件の読込は、子がnull許容／必須の順に.NET 9で3.69%／5.26%、.NET 11で4.45%／5.29%短縮した。.NET 9・10・11の通常Dictionaryの書込も初回のJITから最適化する。製品交互計測で固定長クラス値32件／1,024件は.NET 9で47.29%／47.90%、.NET 10で42.93%／46.82%、.NET 11で44.43%／45.20%短縮。整数値32件／1,024件は同じランタイム順に66.66%／78.78%、62.22%／76.47%、64.33%／78.16%短縮。辞書を含むCombinatorialは10.52%／10.80%／11.80%短縮した。出力と割り当ては同じだった。.NET 9・10・11のDictionaryの読込も最初の呼出しから最適化する。3ランタイムの製品ビルドで、固定長クラス値32件は23.10～29.61%、1,024件は22.93～30.70%、int値32件は39.98～50.30%、1,024件は39.68～52.38%短縮した。Dictionary<string, int>を含む複合モデルでも.NET 10・11で4.34～6.80%短縮した。.NET 11では、追跡やコールバックがなく可変長メンバーが標準文字列1個のObjectクラスも、生成するTryReadElementsを初回から最適化する。製品の交互測定でnull許容文字列モデルの配列1,024件は、全値nullで9.97%、約33%がnullで4.16%、全値非nullで3.29%短縮した。復元の割り当ては同じ。.NET 9・10・11のSortedDictionaryの共通書込を初回のJITから最適化する。固定長クラス値は、製品の交互計測で32件が27.89～28.38%、1,024件が27.12～27.89%短縮した。出力は673／21,507 B、確保は840／21,752 B/回で一致した。.NET 9・10・11の標準整数SortedDictionaryのルート書込も初回からJITで最適化する。32件の製品書込は.NET 9で22.82～24.12%、.NET 10で20.77～24.63%、.NET 11で11.01～20.57%短縮し、出力と割り当ては同じ。.NET 9・10・11のSortedListの共通書込も初回のJITから最適化する。固定長クラス値32件の製品交互計測は46.23～63.77%、1,024件は47.51～65.04%短縮した。出力は673／21,507 B、確保は752／21,584 B/回で一致した。.NET 9・10・11のSortedListの読込も、JITが最初の呼出しから最適化するよう指定する。.NET 9の製品交互測定では固定長クラス値32件が19.37%、1,024件が17.15%、int値32件が23.78%短縮した。出力サイズと復元の割り当ては同じだった。.NET 11の製品ビルドでは固定長クラス値32件が22.86～25.30%、1,024件が19.32～25.71%、int値32件が22.12～25.31%短縮した。読込処理、重複キーの例外、消費バイト数は通常の経路と同じ。 .NET 11の[NullableArrayFormatterの読込](../src/ApexPack.Core/Formatters/MiscFormatters.cs#L234)も初回から最適化する。int?[] 1,000件の公開ベンチマークでは時間が22.07～29.06%短縮し、出力2,793 Bと読込割り当て8,048 B/回は一致した。例外・低頻度処理は別メソッドへ分離する。[型別キャッシュ](../src/ApexPack.Core/Formatters/IFormatter.cs) · [安全設定](../src/ApexPack.Core/Security/Security.cs) |
| 20 | 具象型の読み書きを生成 | 具象ルート用フォーマッタ、配列・List中のクラス要素のまとめ読み、固定フィールド群・入れ子の直接処理を生成。条件を満たす同一コンパイル内の生成クラスにはSerializeNonNull / DeserializeNonNullを直接呼ぶ。手書きの静的実装、互換コールバック、外部型には元のディスパッチ。[解析](../src/ApexPack.Generator/TypeAnalyzer.cs) · [出力](../src/ApexPack.Generator/CodeEmitter.cs) |
| 21 | 実行時型・Unionの検索結果を再利用 | Type APIの型別bridge、オープンジェネリック登録、短い型名のキャッシュは型のアンロードを許す弱いキーを利用。生成Unionはタグ別分岐、動的Unionは更新時に表を差し替え、密なタグは配列で引く。短い型名は従来の名前も復元できる。[bridge](../src/ApexPack.Core/ObjectBridge.cs) · [登録](../src/ApexPack.Core/Formatters/FormatterRegistry.cs) · [動的Union](../src/ApexPack.Core/Formatters/DynamicUnionFormatter.cs) |
| 22 | 互換アダプターの中継を短くする | Type指定APIをCoreへ渡す。カスタムフォーマッタのルートは互換writer/readerを直接使う。コールバックなどで一時writerが必要な場合はスレッド単位で再利用する。再入、上書き、例外の変換が適用条件。[アダプター](../src/ApexPack.MemoryPackCompat/Internal.cs) · [互換API](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs) |
| 23 | Roslynの再出力を型単位にする | 属性の定義元・宣言位置で重複を除き、解析モデルをシンボルから切り離してメンバー列を内容比較。診断位置は別に追跡し、最後に登録行だけを集約する。partial・基底型・Union・子型の変更もクリーン生成と照合。[パイプライン](../src/ApexPack.Generator/ApexPackGenerator.cs) · [モデル](../src/ApexPack.Generator/TypeModel.cs) |
| 24 | Generatorの一時オブジェクトを減らす | 固定・可変メンバーの分類を型内で再利用。出力用StringBuilderだけをスレッド単位で貸し戻しし、32 Ki文字を超えるものは保持しない。モデルやCompilationをプロセス全体で保持しない。[CodeEmitter](../src/ApexPack.Generator/CodeEmitter.cs) |
| 25 | 型規則をビルド時に展開 | 標準コレクション52組の宣言からGenerator用とCore用の対応を生成。手編集の重複をなくし、実行時の型検索に文字列変換を追加せずに済む。これは保守・ビルドの改善で、単体の実行時間短縮率は測っていない。[型対応表](../src/CollectionMaps.targets) |

## 同じ手法でも実装を分けた例

- **検査とカーソル更新をまとめる（01・03・08）。** `SpanReader` は定形ヘッダーと本文を一度に取り出す。例えば短いLatin-1や3 Bの件数ヘッダーでは、全長が足りることを確かめてから本文のSpanを返す。試行するメソッドが失敗した場合は通常のデコーダーが同じ位置から再開する。[SpanReader](../src/ApexPack.Core/Buffers/SpanReader.cs)
- **最初の要素だけインラインに置く（10・17）。** 作業writerの先頭の退避セグメント、参照トラッカーの読込ID 0はフィールドで保持する。追加の要素が来るまで補助配列・リストの費用を払わない。参照の書込表は同一性ハッシュを一度求めて検索と追加に使う。[バッファ](../src/ApexPack.Core/Buffers/BufferWriter.cs) · [IDの登録](../src/ApexPack.Core/References/IReferenceTracker.cs)
- **一度だけ反射で結合する（16・21）。** 昇順辞書の木構築は対象のCoreCLRメンバーと署名を検査し、利用可能なときに限り型ごとに構築デリゲートを作る。毎回のペアに反射を使わない。SortedListは検査済みフィールドを使う別実装。[木構築](../src/ApexPack.Core/Formatters/SortedDictionaryAscending.cs) · [SortedList](../src/ApexPack.Core/Formatters/SortedListAscendingInt.cs)
- **生成器の解析と出力で必要な表現を分ける（23・24）。** 解析後に記号から宣言・メンバー情報を取り出し、`FinishAnalysis` でシンボル参照を外す。出力ではマスク、固定領域、可変領域の順序とrawフィールド群を読み書きで共用する。[解析モデル](../src/ApexPack.Generator/TypeModel.cs) · [RawRuns](../src/ApexPack.Generator/CodeEmitter.cs#L1169)

## 効果が確認された条件

| 測定 | 変更前 → 変更後 | 読み方 |
|---|---|---|
| Roslyn、無関係なファイルの編集 | 137.812 → 74.306 µs、114,816 → 38,216 B/回 | 同一GeneratorDriverを更新した測定。初回生成の割当も140,568 → 111,752 B/回。[生成器・分割入力の測定](refactoring-designs/20261202-apexpack-refactoring.md) |
| 分割入力のint[1024] | 全長4,099 Bの中間コピーが消失。割当は両方4,120 B/回 | プール再利用時にもコピーは発生していた。3要素では時間の中央値が増えた。[分割入力の測定](refactoring-designs/20261202-apexpack-refactoring.md) |
| .NET 10、int?[] 1,000件、1/3 null | 書込948.2 → 358.6 ns、読込1,106.9 → 568.5 ns | 通常の段階的JITで観測。階層化無効での対照やAVX2無効時は別条件。[測定・個別追試](history/2026-12-02-apex-memorypack-followup.md) |
| .NET 10、16 B構造体32件 | 書込77.8 → 47.8 ns、読込93.9 → 57.4 ns | 参照なし・rawレイアウト・ルート配列の実測。[測定表](history/2026-12-02-apex-memorypack-followup.md) |
| 昇順辞書、FullJoin | .NET 10のint値辞書で8,216 B/回、クラス値辞書で16,408 B/回、.NET 11のFullJoin書込で65,744 B/回の割当減 | プール保持量は別指標。FullJoinの個別追試は時間がほぼ同じ。[測定表](history/2026-12-02-apex-memorypack-followup.md) |

## 試したが一律に展開しなかった手法

- nullableの16要素展開と存在マスクを別の表に埋め込む試作は、ランタイムや測定順で優劣が変わった。現行は8要素のループ。次に試す時は通常JITと段階的コンパイル無効を分ける。[比較記録](history/2026-12-02-apex-memorypack-followup.md)
- SortedDictionaryのAdd経路にNoInliningを付ける試作では、単独読込と公開APIで勝敗が変わった。現在の未解決箇所に属性を一律に付ける根拠にはならない。[呼出境界と再実験条件](history/2026-12-01-sorteddictionary-add-deserialize.md)
- 隔離試作には、符号付き辞書の「5 Bペアを一括予約」と「ExactSizeのみ」を個別に切り替えた実験、短いSortedListの昇順・降順一括構築、.NET 9のList本文一括検査、raw配列で確保とコピー命令を別々に比べた実験もある。前二者は一部の条件で短縮し、後二者は単体の差だけでは採用判断ができなかった。対象コード、現行版での追試方法は候補17・19・20・21に示した。元のローカル測定記録は `artifacts/nonnullable-parity/ranked/Remaining13/FINDINGS.md`。[高速化候補一覧](#高速化候補一覧)
- 64 KiB以上256 KiB未満の本文を、32 Bに整列したAVXの書込と4 KiB先の先読みで写す試作は見送った。計測の直前にGCを強制する条件（公開データと同じ、20回）では、MemoryPackとの比が12条件すべてで約3～7ポイント上がった。しかしGCを強制せずに連続で実行すると（現行と交互に5回）、.NET 9のサーバー用GCでは128 B構造体1,024件の読込が22%、`Vector3[]` 10,000件の読込が24%遅かった。.NET 11の通常のGCでは逆に大きく縮むなど、向きがそろわない。この大きさは大きいオブジェクト用の領域に入り、時間の大半が確保・GC・メモリの置き場所で決まるためと考えられる。
- 先読み用の別スレッドは、4 KiBで21%、32 KiBで2%遅く、128 KiBで6%、1 MiBで11%速かった。常に1コアを占有するので採用しない。
- 結果を書いた直後に読む場合、非一時ストアは16～32 KiBで24～38%遅かった。128 KiB以下には使わない。
- `List<int>` の本文を未初期化で確保する試作は、.NET 10で12%遅く、ほかでも改善しなかった。例外用メソッドの切り出しも効果がなかった。
- 圧縮・新しいフレーム・ファイル索引は設計案にある。既存v2の実装済み手法の横展開とは別の製品判断を伴う。[I/O設計案](refactoring-designs/20261116-1032-io-performance-strategy.md)

## 採用の確かめ方

変更前・候補・候補・変更前の順に同一条件のReleaseプロセスで測る。書込と読込、初回と暖機後、入力サイズ、ランタイムを分け、ns/操作、割当B/操作、ワイヤ長、コピー量、借用最大サイズを記録する。Roslynは初回と差分で時間・割当・世代別GCを測る。プールとSIMDはコールド時と非対応CPUも確認する。公開APIの順位と単体の結果が食い違う場合は両方残す。1回の長いループで測ると、ループの途中で差し替わる機械語（OSR）を測ってしまい、結果が変わる。.NET 10のGuid[] 32件の書込では、これだけで11～15%の見かけの差が出た。短い呼び出しを重ねて通常のTier 1に移してから測る。

公開データは [収集スクリプト](../tools/Collect-WindowsBenchmarks.ps1) で取る。ApexPackが速い側も遅い側も同じ条件で測り直し、[同じ境界](../tools/BenchmarkStatistics.ps1) で「速い・差なし・判定できず・遅い」を決める。区間が等倍をまたぐだけでは「差なし」としない。機械語が両ライブラリで同一の `Compare_Shape_Struct16_Single` の書込（.NET 10・11）でも、1回の計測では3%を超える差が出る。

採用条件はv2の固定バイト列、失敗時の例外・消費位置、安全上限、参照同一性、コールバックの回数・順序、公開APIとプラグインのアンロードを維持すること。計測項目を全件同じ重みで集約する場合は時間比の幾何平均を使う。[全510操作](data/2026-12-02-apex-memorypack-followup.csv) · [既存の受入条件](refactoring-designs/20261202-apexpack-refactoring.md)

## 高速化候補一覧

前半の手法をCoreの型付き・Type指定・バッファ・Stream・並列API、組込み/生成コレクション、Generatorの解析・出力・登録、MemoryPack互換層に照合した。1行は同じ変更と試験で扱える一群。対象を限定できるよう、現行コードの位置と成立条件を示す。

**1、2、4、5、7、8、10、12、15、30、31** は実装済みで、**3** は標準の数値配列まで、**36** は標準のキー型まで済んだ。1～5、7、8、12、15、30、31は確保バイト数や借用バイト数で効果を確かめた。これらと36の所要時間は測っていない。互換層で次に取り組む予定としていた2と7は終えた。時間面で優先して調査したいのは **22**。全件測定での後退は再現しているが、単独追試で差が縮む。表に挙げた新しい適用先での高速化率は未測定である。

### コピー・割り当ての発生箇所を特定できる候補

| 番号 | 手法番号 | 対象と現行処理 | 比較する変更・試験 |
|---:|---|---|---|
| 1 | 11・22 | **実装済み。** 互換Type指定のSequence読込は2オーバーロードとも、単一セグメントならFirstSpanを直接読む。複数セグメントは従来どおりToArrayする（候補2）。[互換API L218](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs#L218) | int[] 100,000件（入力400,005 B）の割当は800,056 → 400,024 B/回で、.NET 9・10・11とも同じ。空、余剰データ、切断、空セグメント、ref上書き、消費長を[試験](../tests/ApexPack.Tests/MemoryPackCompatBufferTests.cs)で確認。 |
| 2 | 11・22 | **実装済み。** 互換の分割入力は、型引数付き・Type指定とも、候補3のCoreの直接読込を消費長付きで共有する。Coreの公開APIは増やさず、互換層にだけ内部公開した。直接読めない型は全長を借りた配列へ写す（Type指定も新しい配列を作らない）。[互換API L178](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs#L178) | int[] 100,000件（入力400,005 B）で、型引数付きは524,288 Bの借用が0に、Type指定は割当が800,056 → 400,024 B/回になり、どちらも全長の写しが1回減る。直接読めないstring[]のType指定は、割当が入力の長さの分だけ減り、写しは1回のまま。.NET 9・10・11とも同じ。ヘッダー内・要素内の分割、空セグメント、余剰データ、切断、独自登録、例外型、消費長、ref上書きを[試験](../tests/ApexPack.Tests/MemoryPackCompatSegmentedReadTests.cs)で確認。 |
| 3 | 11 | **標準の数値配列は実装済み。** Coreの分割入力は、byte[]・int[]に加えてshort・ushort・uint・long・ulong・float・doubleの配列も直接復元する。標準の登録で、要素の配置が保存形式と一致するリトルエンディアン機だけが対象。独自登録、参照追跡、その他の型は全長コピーのまま。[Core L638](../src/ApexPack.Core/Serializer.cs#L638) | 100,000件の読込で、全長を写すための借用がshort[]は262,144 → 0 B、double[]は1,048,576 → 0 Bになる。割当（結果の配列だけ）は変わらず、.NET 9・10・11とも同じ。0～70,000要素、末尾・切断・空セグメント、NaNのビット列を[試験](../tests/ApexPack.Tests/SegmentedScalarArrayTests.cs)で確認。raw構造体、enum、Guidなどは未着手。 |
| 4 | 10・11 | **実装済み。** 互換のType指定一般Stream読込、StreamingのPipeReader/Stream読込の3入口は、作業用MemoryStreamの有効長だけを借用して読む。全量を読み込む動作は変えていない（候補6）。[互換 L224](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs#L224) · [Streaming L31](../src/ApexPack.MemoryPackCompat/Extras.cs#L31) | 3入口とも入力の長さの配列1本分が減る。int[] 100,000件のType指定Stream読込は2,075,424 → 1,675,392 B/回。空、切断、余剰データ、大容量、取消、列挙開始時機を[試験](../tests/ApexPack.Tests/MemoryPackCompatBufferTests.cs)で確認。 |
| 5 | 10・22 | **実装済み。** 互換Type指定→IBufferWriterは、プールから借りたバッファに書き終えてから宛先へ渡す。宛先へ直接書くと、途中で失敗したときに書いた分が宛先に残るため採らなかった。[互換 L93](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs#L93) · [bridge](../src/ApexPack.MemoryPackCompat/ObjectWriteBridge.cs) | 暖機後のint[] 100,000件の割当は400,032 → 0 B/回。失敗時に宛先が無傷であること、宛先の例外を包まないこと、複数バッファにまたがる出力を[試験](../tests/ApexPack.Tests/MemoryPackCompatBufferTests.cs)で確認。struct writerには参照のまま書くので、型引数付きの入口と同じく呼び出し元の変数に結果が残る（以前は箱詰めした複製へ書いていて、残らなかった）。 |
| 6 | 10・11 | Coreと互換の一般Streamは書込で全量byte[]、読込でEOFまでMemoryStreamへ集約する。[Core L413](../src/ApexPack.Core/Serializer.cs#L413) · [互換 L178](../src/ApexPack.MemoryPackCompat/MemoryPackSerializer.cs#L178) | 確定長の単一値で借用バッファを比較。取消、失敗時の書込、EOF、ピークBを測る。公開可能なMemoryStreamでの1件分のPositionを保つ。 |
| 7 | 10・13 | **実装済み（最後のbyte[]の削減）。** 互換StreamingのPipeWriter/Stream書込は、結果をプールから借りた1本の配列に作り、宛先へ1回で渡してから返す。書込の失敗と取消では、宛先がまだ読んでいる場合に備えてプールへ返さない。独自に登録した配列と参照追跡がある型は従来どおりbyte[]を作る。[Streaming L19](../src/ApexPack.MemoryPackCompat/Extras.cs#L19) · [Core L535](../src/ApexPack.Core/Serializer.cs#L535) | 暖機後の割当は、int[] 100,000件で400,032 → 0 B/回（借用524,288 B）、string[] 100,000件（988,895 B）で989,040 → 120 B/回（借用は1,048,576 B増）。この2例の写しの回数は同じで、int?[]では1回減る。件数不一致、単回列挙、null許容値の配列、失敗時に宛先が無傷であること、取消を[試験](../tests/ApexPack.Tests/MemoryPackCompatStreamingWriteTests.cs)で確認。要素を集める処理の削減は見送った。書く前に件数の不一致を調べ、配列のフォーマッタへ渡すため、要素をそろえた配列が要る。 |
| 8 | 10・11 | **実装済み。** ReadOnlySequence&lt;T&gt;値の書込は、複数セグメントでも全体をToArrayせず、件数を1回書いて各セグメントの要素を順に書く。固定幅の要素は領域を1回で確保する。配列にできない件数の列と、RunningIndexが中身と食い違う列だけは、結果と例外を変えないようToArrayに残す。[列 L69](../src/ApexPack.Core/Formatters/Sequence.cs#L69) | 4分割した100,000件をIBufferWriterへ書く割当は、intが400,024 → 0 B/回、stringとint?が800,024 → 0 B/回で、.NET 9・10・11とも同じ。空セグメント、1要素ずつの分割、null、可変幅、追跡あり、独自登録、書込中の列の変更を[試験](../tests/ApexPack.Tests/SegmentedSequenceWriteTests.cs)で確認。 |
| 9 | 09 | 明示的SerializeArray&lt;T&gt;は作業writerに書いてToArrayする。[Core L587](../src/ApexPack.Core/Serializer.cs#L587) | 専用APIと同じformatter・追跡契約を保てる固定幅入力だけ結果へ直書き。null、空、最大長、独自登録時の差を確認。 |
| 10 | 13・16 | **実装済み（`f21063f`）。** 昇順SortedDictionary&lt;sbyte,int&gt;の読込は、ペア配列をプールから借り、木を構築した後に返す。[昇順辞書 L27](../src/ApexPack.Core/Formatters/SortedDictionaryAscending.cs#L27) | 途中降順と重複では通常経路に戻り、readerの位置を進めない。例外時もペア配列を返す。 |
| 11 | 08・10 | StringBuilderの一般Writeは全長のchar[]を借りCopyTo。ルートの一部には単一チャンク直接処理がある。[組込み型 L898](../src/ApexPack.Core/Formatters/MiscFormatters.cs#L898) | まず単一チャンクをSpanで書く。複数チャンクでは全体の文字幅を決める走査費を含める。ASCII、Latin-1、末尾だけ幅広文字。 |
| 12 | 10・14 | **実装済み。** ILookupの読込は、2回目以降に現れたキーの要素列を控えておき、全グループを読み終えてからグループごとに一度だけ結合する。控えの配列はプールから借りて返す。容量を余分に持つ方式は、件数の欄が増えて重複のない入力でもlong・stringのキーで1グループ8 B増えるため採らなかった。[Lookup L620](../src/ApexPack.Core/Formatters/MiscFormatters.cs#L620) | 割当は.NET 9・10・11で同じ。キーlong・値int 1件ずつの同じキー1/2/100回は384 → 384、456 → 456、30,024 → 7,680 B/回。10件ずつ100回は214,792 → 14,480 B/回。重複なし1,000キーは103,112 B/回のまま（intのキーは94,288 B/回に減る）。所要時間は測っていない。回数、nullキー、順序、空の要素列、各メンバー、切断時の例外、安全上限を[試験](../tests/ApexPack.Tests/LookupReadTests.cs)で確認。 |
| 13 | 10・14 | BitArrayの旧TFM向け読込では中間int[]を確保する。[BitArray L1091](../src/ApexPack.Core/Formatters/MiscFormatters.cs#L1091) | 結果の長さを維持できる方法で借用または小サイズ経路を比較。0/1/31/32/33ビット、大容量、端数ビットとBCL内のコピー量。 |
| 14 | 09・18 | APXP並列書込は各チャンクをToArrayし、最終配列へ改めてコピー。[並列 L19](../src/ApexPack.Core/Parallel/ParallelSerializer.cs#L19) | 副作用なく長さが確定する要素だけオフセットを事前計算し、結果配列へ並列書込。チャンク境界、順序、例外、実CPU数とピークB。 |
| 15 | 17・21 | **実装済み。** 実行時Unionの初期登録は、先頭の組から順に検査し、最後に対応表を1回だけ作る。以前は1組ごとにAddし、そのたびに表を全件から作り直していた。公開メソッドのAddとRemoveの動作は変えていない。[Union L67](../src/ApexPack.Core/Formatters/DynamicUnionFormatter.cs#L67) | 初期登録1回の割当は、1件840 → 688 B、16件15,240 → 9,368 B、1,024件9,232,392 → 573,248 B（.NET 9・10。.NET 11は変更前だけ832、15,112、9,224,200 Bで、変更後は同じ）。例外の種類と順序、同じ型の置換、外れたタグの再使用、Remove後のプラグインの解放を[試験](../tests/ApexPack.Tests/DynamicUnionInitialRegistrationTests.cs)で確認。 |

### 適用条件を広げて比較する候補

| 番号 | 手法番号 | 対象と現行処理 | 比較する変更・試験 |
|---:|---|---|---|
| 16 | 09 | 標準コレクションのExactSize。生成済み49型中、明示実装は6型。残り43型は下表に全列挙。[フォーマッタ](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs) | O(1)で幅と件数が定まり、同じ入力を書ける型を先行。default ImmutableArray、Array.MaxLength、Countの副作用、並行変更。 |
| 17 | 09・15 | Dictionary、SortedDictionary、SortedListのExactSizeは標準int/intだけ。[辞書 L1065](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1065) | 固定幅同士でchecked計算し結果へ直書き。int/long、short/int、独自formatter、列挙順、可変幅への復帰を比較。 |
| 18 | 15 | ReadOnlyDictionary、IDictionary、IReadOnlyDictionary、ImmutableDictionary、ImmutableSortedDictionary、IImmutableDictionary、FrozenDictionary、PriorityQueueのペア処理。[生成コード L1392](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1392) | 標準intペアの8 B処理を方向別に試す。結果の型、Add時の重複例外、優先度の順序、32/1,024件を検証。 |
| 19 | 16 | 昇順SortedDictionary/SortedListの型・件数制限外は通常Add。sbyte/intには既に256件の経路がある。[木構築](../src/ApexPack.Core/Formatters/SortedDictionaryAscending.cs) · [SortedList](../src/ApexPack.Core/Formatters/SortedListAscendingInt.cs) | 32件と閾値前後、別の固定幅値から評価。降順・先頭/末尾重複・切断、内部ヘルパー非対応、コールバックを含める。 |
| 20 | 05 | 短いraw配列、16/128 B要素の直接転送の分岐はTFMごとに異なる。.NET 11の16 B×32書込は対MP +78.20%。[raw配列](../src/ApexPack.Core/Formatters/RawPackableArrayRootFormatter.cs) · [ルート選択](../src/ApexPack.Core/Formatters/FormatterResolver.cs#L81) | .NET 10の勝った実装と通常経路を別TFMで比較。長さ1/32/251/252、AVX無効、配列確保とコピーを分離。 |
| 21 | 05・12 | 固定幅のList読込。.NET 11では、信頼済みの連続入力でワイヤ形式とメモリ表現が一致する場合、1バイトまたは3バイトの件数ヘッダーと本文全体を確認し、Listの内部Spanに一括コピーする。[ReadList](../src/ApexPack.Core/Formatters/Sequence.cs#L393) | 同じ条件の.NET 9を独立に評価する。32件と1,024件、長さ境界、途中切れ、消費位置、安全上限を比較する。 |
| 22 | 09・20 | 固定長クラスListの書込。配列には非nullの本文長を使う専用経路がある。ListはSpanで列処理に進む。[配列 L43](../src/ApexPack.Core/Formatters/ExactSizeArrayFormatter.cs#L43) · [列 L18](../src/ApexPack.Core/Formatters/Sequence.cs#L18) | .NET 10の1,024件は全件測定で対MP +171.70%。単独と全件の双方で公開API→要素ループを追う。32件、途中null、独自登録・追跡ありを対照にする。 |
| 23 | 08 | 信頼済み・追跡なしの標準文字列ペアまとめ読みは.NET 11条件付き。[分岐 L231](../src/ApexPack.Core/Formatters/Sequence.cs#L231) · [コーデック L164](../src/ApexPack.Core/Buffers/StringCodec.cs#L164) | .NET 9/10で同じタプル配列を作って比較。短文・長文・wide・null、ヘッダー境界、途中切れ。 |
| 24 | 06・07 | nullableのSIMDは配置検査済みの4/8 B値。1/2/16 B等は別の並べ替えが必要。8 BループのJIT適用条件も4 Bと異なる。[NullableVector L41](../src/ApexPack.Core/Formatters/NullableVector.cs#L41) | 要素幅×null率、配列/List、AVX2無効と通常/段階的JIT無効を比較。末尾やSpanの外に触れないこと。 |
| 25 | 08 | .NET 9と.NET 11以降の4～7文字のLatin-1書込は専用経路を採用済み。読込の短文ベクトル化は別条件。[文字列](../src/ApexPack.Core/Buffers/StringCodec.cs) | .NET 10で短文は改善したが長文の悪化を除外できなかった。再評価では長文が通る呼び出しのJITと測定順の影響を切り分ける。 |
| 26 | 09・20 | 実行時サイズが分かるジェネリック親モデル。TryGetRuntimeSizedMemberは直接格納の単一型引数メンバーに限定。[生成 L1183](../src/ApexPack.Generator/CodeEmitter.cs#L1183) | 副作用なく確定できる複数メンバーを試す。getter回数、formatter登録順、null、可変長・循環、生成サイズ。 |
| 27 | 10・12 | 小件数のStack/FrozenSet読込にはインライン領域。Queue読込やQueue/Stack書込にはRent経路がある。[小件数 L424](../src/ApexPack.Core/Formatters/Sequence.cs#L424) · [Queue L221](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L221) | 0～9件と100件、参照型と大きい構造体。Stack順、折り返したQueue、スタック使用量を比較。 |
| 28 | 13・14 | ConcurrentQueue、ConcurrentStack、ConcurrentBag、BlockingCollection、ConcurrentDictionaryはToArrayでスナップショットを取る。[並行コレクション L533](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L533) | 同じ時点の件数と要素を取れる場合のみ借用領域を試す。並行追加/削除中に照合。Count→CopyToの二操作では同等性を保証できない。 |
| 29 | 10・11 | 互換readerはセグメント境界で新しいbyte[]を作りrefを返す。[reader L77](../src/ApexPack.MemoryPackCompat/MemoryPackReader.cs#L77) | 寿命が呼出し内で完結する値読込だけ小さいscratchを試す。公開refを保持したまま次を読むケース、1/2/4/8 Bの境界。 |
| 30 | 23・24 | **実装済み。** 型名と型定義名の文字列は1回の解析の中で一度だけ作る。属性は型名と名前空間で照合し、完全名の文字列を作らない。`[Order]` のない型ではメンバー一覧を作らない。[型名の共有 L41](../src/ApexPack.Generator/TypeAnalyzer.cs#L41) · [属性の照合 L89](../src/ApexPack.Generator/TypeAnalyzer.cs#L89) · [メンバー順 L793](../src/ApexPack.Generator/TypeAnalyzer.cs#L793) | .NET 10・Roslyn 4.8.0の割当（B/回）。無関係なファイルの編集は、intメンバー1個の型で38,152 → 34,744、小型100個で2,674,883 → 約992,000、200メンバーの大型1個で883,444 → 285,452。初回は順に119,896 → 116,488、8,004,589 → 6,316,635、1,758,260 → 1,160,268。生成コードと診断は変更前と全文一致。診断位置と差分更新での使い回しを[試験](../tests/ApexPack.Tests/GeneratorSharedAnalysisTests.cs)で確認。所要時間は未測定。 |
| 31 | 24 | **実装済み。** ビットのメンバーは、マスクの全部の語を通して1回だけたどる。互換層のコールバックの塊の有無は、1つの型につき1回だけ判定する。固定/可変メンバーとRawRunsは以前から再利用している。[マスク L1488](../src/ApexPack.Generator/CodeEmitter.cs#L1488) · [判定 L412](../src/ApexPack.Generator/CodeEmitter.cs#L412) | 減るのは初回生成の割当だけで、量は小さい（.NET 10・Roslyn 4.8.0）。マスクのある型で1型あたり336 B、256ビットのクラスで約1 KB。互換コールバックのある入力（8型）では392,752 → 388,720 B/回。0/1/64/65/256ビットとコールバックあり/なしの生成コードは変更前と全文一致し、ビットの割り当てと塊の有無を[試験](../tests/ApexPack.Tests/GeneratorSharedEmissionTests.cs)で確認。所要時間は未測定。 |
| 32 | 25 | 標準コレクションは共通宣言、単純formatter・スカラーの型規則はGeneratorとCoreにも個別定義が残る。[解析 L133](../src/ApexPack.Generator/TypeAnalyzer.cs#L133) · [Core L25](../src/ApexPack.Core/Formatters/FormatterResolver.cs#L25) | 同義の型・TFM条件だけをビルド時に展開。型指定/生成のバイト列、生成コスト、手編集箇所数で評価。 |
| 33 | 20 | 生成Unionの型別caseはタグを解決した後もPackableNonNullFormatter経由で読み書きする。[Union生成 L207](../src/ApexPack.Generator/CodeEmitter.cs#L207) | 同一コンパイルの具象生成クラスに、親子メンバーで使った直接呼出しの条件を移す。手書きstatic実装、型引数、外部case、タグと追跡を両方向で確認。 |
| 34 | 19・02 | SpanのDeserializeは固定長ルートを直接処理するが、out consumed付きはフォーマッタに委譲する。[Core L429](../src/ApexPack.Core/Serializer.cs#L429) | 登録済みの固定長メタデータと矛盾しない場合だけ同じ読込を共有。固定長0、末尾付き、切断、旧登録時の例外・消費長を照合。 |
| 35 | 08・20 | 標準の文字列ペアで専用のまとめ読みがある一方、可変長要素の書込はWriteElementsの要素ループを通る。[列 L42](../src/ApexPack.Core/Formatters/Sequence.cs#L42) | FullJoinの列挙と切り離し、構築済みタプル配列で短文ペアのまとめ書きを対照測定。片側null、ASCIIからUTF-16への切替、バッファ成長。 |
| 36 | 17・14 | **実装済み（標準のキー型だけ）。** string、整数・浮動小数・bool・char、enum、decimal、Guid、日付・時刻、Int128・UInt128のキーは、GetValueRefOrAddDefaultで検索と登録を1回にまとめる。登録した項目には、例外の出る処理をはさまずに位置を入れる。[Lookup L591](../src/ApexPack.Core/Formatters/MiscFormatters.cs#L591) | 利用者のキー型やnull許容のキーなど、ほかの型は従来どおり検索と登録を分け、ハッシュ計算と等値比較の回数を変えない。割当は候補12の後と同じ。所要時間は測っていない。標準のキー型ごとの検索、nullキー、-0.0とNaN、利用者のキーの呼出回数と例外を[試験](../tests/ApexPack.Tests/LookupReadTests.cs)で確認。 |

#### 既存の隔離試作を再利用できる条件

候補17のうち昇順 `SortedDictionary<sbyte,int>` 書込では、5 Bペアの本文を一括予約する試作が固定プローブの前後差で.NET 9は−264.66 ns、.NET 10は−1,166.24 nsだった。ExactSizeと一括予約を別々にオン・オフして比較できる。候補19では.NET 10の `SortedList<int,int>` 通常32件で221.148 → 81.916 nsの隔離結果があり、降順と末尾だけ逆転する入力も測っている。候補21の.NET 9本文一括検査では、置換試作5組の前後差が+1.76 nsで採用を見送った。これらは現在のHEADより前の隔離結果なので、同じ実験条件と公開APIで再現してから判断する。元の記録は `artifacts/nonnullable-parity/ranked/Remaining13/FINDINGS.md`。

### 適用済み・原因未特定の扱い

多次元配列の固定幅一括転送、Listの内部Spanへの復元、新TFMのBitArray直接転送、.NET 11の文字列ペア読込は適用済み。追跡不要時の呼出しを共有・循環グラフにも使用すると同一性が失われる。Safe入口の検査、独自formatter・callback、公開refや戻り値の所有権も適用範囲を制限する。[設計と不変条件](refactoring-designs/20261202-apexpack-refactoring.md)

.NET 9の基本型モデル読込は、履歴の全件測定で対MP +101.21%だった。個別測定では固定幅ルートを初回から最適化することで、34.54 nsから10.90 nsに短縮した。.NET 10の固定長クラスList書込は全件と単独で挙動が違うため、最新の全件測定で差を確認する。履歴の遅い148操作にはすでに最適化済みの経路があり、速い362操作にも削れるコピーがある。[全件および単独追試](history/2026-12-02-apex-memorypack-followup.md) · [全510操作のCSV](data/2026-12-02-apex-memorypack-followup.csv)

### 標準コレクション49型のExactSize適用表

候補16の内訳。生成コードに明示実装がなければインターフェースの既定値は−1。ルート専用経路や本文の一括コピーの有無は別に判定する。変更時は生成元も更新する。[生成コード](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs) · [既定値と呼出側](../src/ApexPack.Core/Formatters/IFormatter.cs) · [生成元](../tools/gen_collections.py)

| フォーマッタ | ExactSize | 適用の判断 |
|---|---|---|
| [ArrayFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L17) | 実装済み | 型の条件に応じたサイズ算出経路あり。 |
| [ListFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L55) | 実装済み | 型の条件に応じたサイズ算出経路あり。 |
| [MemoryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L90) | 未適用 | Length/Countと固定幅を使用。空、長さの上限、Sequenceのセグメント境界を確認。 |
| [ReadOnlyMemoryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L111) | 未適用 | Length/Countと固定幅を使用。空、長さの上限、Sequenceのセグメント境界を確認。 |
| [ArraySegmentFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L132) | 未適用 | Length/Countと固定幅を使用。空、長さの上限、Sequenceのセグメント境界を確認。 |
| [ReadOnlySequenceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L154) | 未適用 | Length/Countと固定幅を使用。空、長さの上限、Sequenceのセグメント境界を確認。 |
| [LinkedListFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L176) | 実装済み | 型の条件に応じたサイズ算出経路あり。 |
| [QueueFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L221) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [StackFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L277) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [HashSetFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L337) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [SortedSetFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L377) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [CollectionFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L417) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ReadOnlyCollectionFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L453) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ObservableCollectionFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L475) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ReadOnlyObservableCollectionFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L511) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ConcurrentQueueFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L533) | 未適用 | スナップショットの件数を使う。外からCountを先読みすると同時変更で一致しない。 |
| [ConcurrentStackFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L569) | 未適用 | スナップショットの件数を使う。外からCountを先読みすると同時変更で一致しない。 |
| [ConcurrentBagFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L607) | 未適用 | スナップショットの件数を使う。外からCountを先読みすると同時変更で一致しない。 |
| [BlockingCollectionFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L643) | 未適用 | スナップショットの件数を使う。外からCountを先読みすると同時変更で一致しない。 |
| [EnumerableFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L668) | 未適用 | 安価な件数が保証されない。二重列挙を避け、具体型や既存スナップショットで件数を得られる場合に限定。 |
| [ReadOnlyCollectionInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L688) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ReadOnlyListInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L708) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [CollectionInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L728) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ListInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L748) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [SetInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L768) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ReadOnlySetInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L792) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ImmutableArrayFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L816) | 未適用 | 安定したLengthと固定幅。defaultと空のヘッダーを区別。 |
| [ImmutableListFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L838) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ImmutableQueueFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L861) | 未適用 | 安価な件数が保証されない。二重列挙を避け、具体型や既存スナップショットで件数を得られる場合に限定。 |
| [ImmutableStackFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L882) | 未適用 | 安価な件数が保証されない。二重列挙を避け、具体型や既存スナップショットで件数を得られる場合に限定。 |
| [ImmutableHashSetFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L905) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ImmutableSortedSetFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L928) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ImmutableListInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L951) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ImmutableQueueInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L972) | 未適用 | 安価な件数が保証されない。二重列挙を避け、具体型や既存スナップショットで件数を得られる場合に限定。 |
| [ImmutableStackInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L993) | 未適用 | 安価な件数が保証されない。二重列挙を避け、具体型や既存スナップショットで件数を得られる場合に限定。 |
| [ImmutableSetInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1016) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [FrozenSetFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1037) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [DictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1065) | 実装済み | 標準int/int。別の固定幅ペアは候補17。 |
| [SortedDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1149) | 実装済み | 標準int/int。別の固定幅ペアは候補17。 |
| [SortedListFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1240) | 実装済み | 標準int/int。別の固定幅ペアは候補17。 |
| [ConcurrentDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1359) | 未適用 | スナップショットの件数を使う。外からCountを先読みすると同時変更で一致しない。 |
| [ReadOnlyDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1392) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [DictionaryInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1424) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ReadOnlyDictionaryInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1456) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [ImmutableDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1506) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ImmutableSortedDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1556) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [ImmutableDictionaryInterfaceFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1588) | 未適用 | Countや列挙に副作用を持つ実装がある。既知の具体型で同じ値を一度だけ読む条件が必要。 |
| [FrozenDictionaryFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1620) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |
| [PriorityQueueFormatter](../src/ApexPack.Core/Formatters/CollectionFormatters.g.cs#L1652) | 未適用 | 固定幅かつ件数が安定する具体型で長さ事前計算を試す。 |

### 現行ベンチマーク全件との対応

同じシナリオ名をまとめた87行。数値は変更後の対MemoryPack所要時間差（%）で、各セルは書込／読込。3ランタイムで255シナリオ、計510操作。— は該当ランタイムにシナリオがない。候補番号は比較に使える入力を示す。分割入力・互換API・Generatorのように新しい入口が必要なものは、この表の数字を効果に流用しない。「対照」は現行の適用範囲を守る回帰用で、新しい適用先を特定していない。

| シナリオ | .NET 9 | .NET 10 | .NET 11 | 関係する候補・使い方 |
|---|---:|---:|---:|---|
| Compare_Collection_Array_Class16_1024 | -70.55 / -39.51 | -70.13 / -49.19 | -69.95 / -43.27 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_Array_Class16_32 | -28.27 / -5.16 | +3.26 / +10.11 | -66.37 / -35.73 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_Array_Int32_1024 | +1.91 / +12.10 | +4.07 / -2.39 | +0.49 / +8.17 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_Array_Int32_32 | -20.86 / +26.13 | +18.08 / +50.38 | -4.96 / +55.28 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_Dictionary_Class16_1024 | -44.28 / -38.01 | -29.32 / -38.68 | -40.19 / -47.26 | 17 固定幅ペア書込の対照。クラス値は固定幅前提から除く。 |
| Compare_Collection_Dictionary_Class16_32 | -20.94 / +14.24 | -56.68 / +9.61 | +5.07 / -5.77 | 17 固定幅ペア書込の対照。クラス値は固定幅前提から除く。 |
| Compare_Collection_Dictionary_Int32_1024 | -25.08 / -29.53 | -24.65 / -40.96 | -25.19 / -40.86 | 17 固定幅ペア書込の対照。クラス値は固定幅前提から除く。 |
| Compare_Collection_Dictionary_Int32_32 | -22.67 / -31.53 | -32.65 / -28.10 | -26.09 / -25.28 | 17 固定幅ペア書込の対照。クラス値は固定幅前提から除く。 |
| Compare_Collection_LinkedList_Class16_1024 | +45.35 / +14.47 | -30.64 / -11.22 | -27.37 / -8.55 | 12 .NET 9・10・11の読込に最大8件のまとめ読みを採用。 |
| Compare_Collection_LinkedList_Class16_32 | -15.42 / +37.94 | -14.49 / +20.64 | +19.26 / -5.85 | 12 .NET 9・10・11の読込に最大8件のまとめ読みを採用。 |
| Compare_Collection_LinkedList_Int32_1024 | -6.66 / -26.21 | -12.16 / -17.74 | +16.21 / -28.56 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_LinkedList_Int32_32 | -15.80 / -23.92 | -2.16 / -22.69 | -7.27 / -22.62 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Collection_List_Class16_1024 | +21.22 / -48.91 | +171.70 / -36.37 | +1.99 / -35.71 | 22 書込。32件と1,024件の対照。 |
| Compare_Collection_List_Class16_32 | -10.25 / -11.24 | -25.10 / -27.31 | +27.80 / -67.09 | 22 書込。32件と1,024件の対照。 |
| Compare_Collection_List_Int32_1024 | -15.69 / +2.06 | -2.10 / +12.95 | -7.47 / +7.14 | 21 読込。小/中サイズでヘッダー経路を比較。 |
| Compare_Collection_List_Int32_32 | +40.97 / +16.36 | +40.79 / +43.31 | +27.15 / +61.86 | 21 読込。小/中サイズでヘッダー経路を比較。 |
| Compare_Collection_SortedDictionary_Class16_1024 | -16.57 / -90.67 | -10.55 / -92.90 | -14.49 / -93.34 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedDictionary_Class16_32 | -7.67 / +1.55 | -8.11 / +0.60 | +0.24 / +0.10 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedDictionary_Int32_1024 | -7.00 / -95.48 | -2.44 / -95.32 | -7.85 / -95.24 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedDictionary_Int32_32 | -7.64 / -5.09 | -5.47 / -4.39 | -7.73 / +1.29 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedList_Class16_1024 | -31.88 / -12.28 | -21.72 / -16.96 | -25.01 / -10.44 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedList_Class16_32 | -17.87 / +8.54 | -14.91 / +7.13 | -1.49 / +14.49 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedList_Int32_1024 | -70.79 / -80.42 | -82.14 / -81.77 | -81.94 / -83.94 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Collection_SortedList_Int32_32 | -64.15 / -20.21 | -80.37 / -21.84 | -79.00 / -17.85 | 17・19 書込の型幅と読込の件数制限。標準条件は既存経路の対照。 |
| Compare_Graph_Chain_100 | -98.23 / -10.11 | -98.87 / -32.89 | -99.45 / -0.30 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Chain_1000 | -99.50 / -42.40 | -99.60 / -46.10 | -99.62 / -44.26 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Cycle_100 | -99.50 / -35.75 | -99.41 / -38.41 | -99.44 / -35.63 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Cycle_1000 | -99.52 / -42.46 | -99.50 / -41.58 | -99.68 / -42.00 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Shared_100 | -99.34 / -37.22 | -99.24 / -46.55 | -99.27 / -54.38 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Shared_1000 | -99.40 / -36.46 | -99.37 / -34.64 | -99.40 / -36.62 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Tree_100 | -75.82 / -28.57 | -76.71 / -28.85 | -84.69 / -41.81 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Graph_Tree_1000 | -84.44 / -46.16 | -85.19 / -51.36 | -85.80 / -48.85 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| Compare_Nullability_OptionalChild | -8.04 / +34.94 | +9.21 / +26.63 | +1.69 / +19.53 | 対照。子型直接呼出しの既存条件と比較。 |
| Compare_Nullability_OptionalText | +1.50 / +24.79 | +8.36 / +18.34 | +3.55 / +17.14 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Nullability_OptionalText100 | -2.66 / +4.89 | -2.69 / +27.13 | -4.31 / +26.23 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Nullability_OptionalText33 | +4.82 / -2.25 | +8.91 / +19.65 | +6.84 / +20.61 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Nullability_RequiredChild | -9.38 / +18.93 | +0.85 / +10.22 | -9.58 / +12.51 | 対照。子型直接呼出しの既存条件と比較。 |
| Compare_Nullability_RequiredText | -47.72 / -36.91 | -37.06 / -39.60 | -37.11 / -38.03 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_Class128_Array1 | -29.69 / +6.31 | -37.39 / +17.11 | -23.63 / +6.55 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class128_Array1024 | -36.23 / +10.04 | -38.03 / -6.57 | -36.89 / +8.19 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class128_Array32 | -21.02 / +16.31 | -17.42 / +4.26 | +0.41 / +16.70 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class128_Single | -27.52 / -0.91 | -9.15 / +11.90 | -28.66 / +0.38 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class16_Array1 | -69.09 / +18.54 | -67.67 / +26.73 | -46.34 / -5.96 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class16_Array1024 | -0.27 / +22.02 | +3.25 / -5.01 | -69.79 / -47.19 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class16_Array32 | -18.45 / +25.82 | -23.56 / -5.24 | +0.73 / -13.93 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Class16_Single | -16.90 / -0.57 | -29.74 / -3.24 | -24.37 / +8.73 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_ClassLongText_Array1 | +19.44 / +0.87 | +27.45 / +7.48 | +28.59 / +5.67 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassLongText_Array1024 | -25.52 / +9.76 | -10.37 / +9.91 | -3.59 / -14.35 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassLongText_Array32 | -26.95 / -11.83 | -16.99 / -16.76 | -14.02 / -17.12 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassLongText_Single | -26.32 / +35.28 | -17.85 / +16.70 | -16.80 / -2.07 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassShortText_Array1 | +47.05 / +9.46 | +63.37 / +21.31 | +63.65 / +15.82 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassShortText_Array1024 | +13.19 / +22.07 | -8.25 / -12.56 | -10.58 / -16.86 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassShortText_Array32 | +17.55 / +20.58 | +24.50 / +17.49 | +12.33 / +3.27 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_ClassShortText_Single | -20.68 / -3.59 | -19.03 / +0.49 | -24.39 / +0.55 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_Struct128_Array1 | -29.55 / -27.16 | -27.38 / -51.17 | +7.71 / +8.04 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct128_Array1024 | -6.15 / -9.65 | -0.20 / -0.66 | -29.46 / -8.05 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct128_Array32 | +10.33 / -6.28 | +18.73 / -3.81 | -1.39 / +2.92 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct128_Single | -36.25 / -90.92 | -6.50 / -42.25 | -2.04 / -33.41 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_Struct16_Array1 | -35.07 / -38.47 | -31.02 / -59.98 | -1.14 / +19.38 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct16_Array1024 | -3.50 / -0.06 | +9.79 / -8.85 | +1.61 / -0.43 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct16_Array32 | -4.86 / -17.18 | -18.40 / -39.82 | +78.20 / -12.09 | 20 raw配列の書込・読込。TFM別に既存分岐を確認。 |
| Compare_Shape_Struct16_Single | -52.37 / -95.58 | -1.42 / +3.58 | +0.52 / +0.16 | 対照。標準シナリオでの新しい適用先は未特定。 |
| Compare_Shape_StructLongText_Array1 | +21.64 / +25.68 | +6.52 / +13.14 | -21.59 / -11.86 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructLongText_Array1024 | -19.14 / +60.50 | -1.43 / +17.55 | -9.24 / +8.81 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructLongText_Array32 | -21.09 / +15.21 | -14.47 / -6.47 | -15.54 / -14.58 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructLongText_Single | -40.65 / +2.99 | -25.74 / -37.73 | -26.31 / -33.72 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructShortText_Array1 | +69.18 / -4.30 | -7.95 / +11.06 | +52.26 / +20.55 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructShortText_Array1024 | -10.04 / -29.89 | -25.01 / -23.89 | -43.49 / -38.83 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructShortText_Array32 | -1.72 / -25.70 | -4.64 / -32.17 | -0.95 / -29.45 | 25 主に短文読込。長文・null率違いは対照。 |
| Compare_Shape_StructShortText_Single | +7.89 / -23.00 | -67.38 / -78.09 | -17.61 / -65.94 | 25 主に短文読込。長文・null率違いは対照。 |
| T1_01_Primitives | -21.98 / +101.21 | -3.28 / -78.87 | -2.20 / -78.09 | .NET 9は19の固定幅ルートでTier 0の呼出しを観測し、初回JIT最適化を適用済み。34 消費長付き入口は別の比較対象。 |
| T1_02_Vector3Array | +7.56 / -13.60 | +6.55 / +8.59 | -7.47 / +2.84 | 03・20の比較用入力。分割入力は別入口で測る。 |
| T1_03_Person | -72.23 / -29.21 | -70.96 / -34.09 | -19.19 / -35.31 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T1_04_Strings | -69.04 / -52.57 | -63.86 / -47.95 | -42.63 / -46.57 | 25 主に短文読込。長文・null率違いは対照。 |
| T1_05_PaddedStruct | -51.52 / +62.30 | +1.18 / -1.24 | +5.84 / -0.53 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T2_01_PolymorphicShape | -52.66 / -27.99 | -56.14 / -28.75 | -39.36 / -20.04 | 33 生成Unionのcase呼出しを照合。 |
| T2_02_Combinatorial | -46.71 / -9.55 | -54.17 / -16.41 | -9.53 / -9.01 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T2_03_NestedObject | -71.60 / -26.13 | -69.40 / -21.41 | -43.32 / -13.12 | 対照。子型直接呼出しの既存条件と比較。 |
| T2_04_ObjectList | -65.22 / -5.32 | -65.74 / -12.35 | -48.75 / -9.35 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T3_01_SparseDto | -51.50 / -20.92 | -55.84 / -24.86 | -21.13 / -17.63 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T3_02_ManyBools | -25.02 / -34.25 | -21.46 / -34.57 | -24.41 / -24.12 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T3_03_NullableArray | -15.44 / +47.20 | -9.39 / +53.85 | -24.56 / +45.95 | 24 4 B・1/3 nullは適用済み対照。他幅・密度を追加。 |
| T3_04_CircularGraph | -96.43 / -28.16 | -95.71 / -39.11 | -96.54 / -23.78 | 対照。参照IDと同一性、追跡表の費用を確認。 |
| T3_05_LargePayload | -78.77 / -0.27 | -86.64 / -10.23 | -43.26 / -6.50 | 対照。標準シナリオでの新しい適用先は未特定。 |
| T3_06_FullJoin | — | — | -4.28 / -40.55 | 35 書込。23の読込は.NET 11で適用済み。列挙とペア本文を分離。 |
| T3_07_BFloat16Array | — | — | -3.70 / +2.13 | 03・20の比較用入力。分割入力は別入口で測る。 |
| T3_08_ComplexDecimal128Array | — | — | +2.03 / +0.55 | 03・20の比較用入力。分割入力は別入口で測る。 |
