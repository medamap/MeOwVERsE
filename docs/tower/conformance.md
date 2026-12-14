# TOWER 適合テスト: フィクスチャとハーネスの運用規則

- 対象: TOWER-M1（オンライン MeOwVERsE）の適合フィクスチャとテストハーネス（チケット TOWER-0）。
- 正本: [基本仕様 v1.0](TOWER_spec.md) と [ドメイン設計 companion](TOWER_domain_design.md)。この文書はその適合試験（conformance suite）の置き場・版管理・運用手順を定める。仕様そのものは変えない。
- 現状: フィクスチャセット版 **1.3.0**、フィクスチャ置き場 `tests/conformance/v1/`、ハーネス `tests/conformance/ConformanceHarness/`。

---

## 1. この文書が定めるもの

1. 適合フィクスチャが何を固定し、何を固定しないか。
2. フィクスチャの版管理規則（変更＝仕様変更という手続き）。
3. ハーネスの実行方法と、合格の判定。
4. C# 実装と PHP 実装の双方を同じフィクスチャで検証する運用。

規範的な語（ MUST / SHOULD / MAY ）は日本語の「必須」「推奨」「任意」に対応する。

---

## 2. フィクスチャは language independent である

フィクスチャは JSON であり、C# と PHP のどちらのコードも依存しない。フィクスチャが固定するのは **仕様の意味** であり、実装の内部状態ではない。

この区別が形に出る場所が二つある。

### 2.1 絶対値ではなく関係を固定する

watermark はリポジトリごとの連番であり、その絶対値は **それまでに_push された履歴** に依存する。実装が違えば履歴も違うため、`"head_watermark": 10` のような絶対値を golden に書くと、片方の実装でしか通らないフィクスチャになる。

そこで golden は **関係** を書く。

| 書き方 | 意味 |
|---|---|
| `watermark_increased` | 前のケースの head watermark より大きい |
| `watermark_unchanged` | 前のケースの head watermark と等しい |
| `watermark_assigned` | 応答の head watermark と等しく、正である |
| `integer_gt` / `integer_ge` / `integer_lt` / `integer_le` | 整数の大小関係 |
| `array_length` | 配列の要素数 |
| `array_contains_entry` / `array_excludes_entry` | 指定 id のエントリの有無 |
| `entries_ordered_by_watermark` | 配列のエントリが watermark の昇順である |

仕様が値を固定しているもの（HTTP ステータス、却下理由コード、原因リポジトリ名、sha256、秒数 900、claim_epoch の一致関係など）は、文字どおり値を書いてよい。

### 2.2 各フィクスチャは自分のリポジトリを持つ

基本仕様第1章のとおり、リポジトリ（`{name}.mewmew`）は独立した台帳である。フィクスチャが「前提とする台帳の状態」を `setup` として明示し、その台帳を自分のリポジトリに置く。

| フィクスチャ | リポジトリ | 状態の由来 |
|---|---|---|
| `push.golden.json` | `push.mewmew` | `setup` がドメインツリー・マイルストーン・チケット・キュー項目・ノード登録を push する |
| `pull.golden.json` | `pull.mewmew` | 同上 |
| `queue.golden.json` | `queue.mewmew` | 同上 |
| `dequeue.golden.json` | `dequeue.mewmew` | 同上（リース待ちのキュー項目を含む） |
| `rules.cases.json` | `rules.mewmew` | 同上（規則ケースが参照するドメインノードを宣言） |

これにより、各フィクスチャの `setup` がそのフィクスチャの台帳の全体であり、ケースが観測するものはケース自身が決めたものだけになる。実装が履歴をどう作っても結果は変わらない。

### 2.3 シーケンス

同じ `sequence` 名を持つケースは、記録された順に同じタワーへ送る。`watermark_increased` などの比較は、**同じシーケンスの直前のケース**の観測値に対して行う。`since=previous_head` は、直前のケースが観測した head watermark に harness が置き換える。

シーケンス名は、ケースをまたいで成立する関係だけを入れる（冪等再送、リース期限切れ、差分 pull）。

---

## 3. フィクスチャセットの中身

`tests/conformance/v1/` にある。

| ファイル | 中身 |
|---|---|
| `manifest.json` | フィクスチャセットの版と、各ファイルの sha256。各ファイル-change を固定する。 |
| `entries.canonical.json` | エントリ正規形のサンプル。全 kind の最小例と代表例、順序の例。 |
| `push.golden.json` | Push の要求・応答。正常系・冪等再送・hash 不一致・id 衝突・expected-version 不一致・スコープ外・正本外・名前衝突・凍結・マウント先。 |
| `pull.golden.json` | Pull の要求・応答。全量・差分・更新なし・スコープフィルタ・共通エントリ・不正 since・未認証。 |
| `queue.golden.json` | Queue の要求・応答。ロール宛・プール宛・冪等再送・スコープ外・凍結・宛先なし/曖昧。 |
| `dequeue.golden.json` | Dequeue の要求・応答。候補取得・冪等再 Dequeue・リース期限切れ・古い epoch の報告・スコープ外・凍結・epoch 単調増加。 |
| `lease.golden.json` | リースの深さ。リース延長（成功・古い epoch・epoch 無し・リース無し）・期限切れ後の再 claim と epoch の増加・古い epoch の操作の拒否・スコープ外の候補・宛先が違う候補。 |
| `rules.cases.json` | 規則ケース集。スコープフィルタ・名前衝突・正本検査・可視性評価順・凍結。 |

### 3.1.1 ファイルは 1 つ 1 台帳である

フィクスチャのファイルは 1 つにつき 1 つのリポジトリを持つ（2.2 の表と同じ規則）。`lease.golden.json` は `lease.mewmew` を持ち、`dequeue.golden.json` と台帳を共有しない。したがって、リース.depth のケースは dequeue のケースと同じ台帳の状態を観測しない。

この分離は意味を持つ。**既存のケースの意味を変えずに、新しい意味のケースを足す**には、既存ファイルに setup を足すのではなく新しいファイルを作らねばならない（setup を足すと候補の並びが変わり、既存ケースの「最古の項目」が別の項目になる）。

### 3.1 正規形（canonical form）

基本仕様第13章 項目1 は「payload の正規形の定義」が未決であった。TOWER-0 はこれを次の形で固定した。**この決定は 1.1.1 で確定した**（第7章）。C# 実装と突合して差分を仕様へ還元する運用は、確定した後も続ける。

正規形 ID: `tower-canonical-json-v1`

1. 前提となるものは payload の JSON 値 1 つ。
2. オブジェクトのメンバは、名前 ascend（Unicode 符号位置の昇順）に並べる。入れ子も同じ。
3. トークン間に空白を入れない。
4. 文字列は JSON の最小エスケープ。`"` `\` と C0 制御文字だけをエスケープする。制御文字は `\u00XX`（小文字 hex）。それ以外は UTF-8 のまま出力する。
5. 数値は整数のみ。小数点・指数・符号付き・先頭ゼロを認めない。
6. `true` / `false` / `null` は JSON のリテラル。
7. 配列の順序は意味を持つ。
8. 文字列に Unicode 正規化を加えない。
9. sha256 は、正規形の UTF-8 バイト列の SHA-256 を小文字 hex で表したもの。

**payload の正規形が同一性の根拠である**（基本仕様第2章 2.3）。正規形の異なる payload は別々のエントリとして扱う。

この規則は `entries.canonical.json` に「形式サンプル」として書き写し、`--self-test` が「記録された canonical_payload と sha256 が実際の規則と一致するか」を検査する。C# と PHP は同じ規則から同じ digest を出さなければならない。両実装の digest が食い違えば、どちらかの正規形実装が誤っている。

### 3.2 アサーションの演算子

golden は `expect` ブロックを持つ。

```json
"expect": {
  "status": 200,
  "headers": { "x-tower-protocol-version": "v1" },
  "assertions": [
    { "path": "$.results[0].status", "op": "equals", "value": "accepted" },
    { "path": "$.head_watermark", "op": "watermark_increased" }
  ]
}
```

`path` は `$.a.b[0].c` 形式。`value` は、値そのもの、`$` で始まる同じ応答内のパス、または `previous_head` / `same_as_previous_item` などの前ケース参照にできる。演算子の全体は `push.golden.json` の `assertion_operators` に列挙してあり、`--self-test` が未知の演算子を検出する。

### 3.3 時刻を比較する演算子

リースの期限は**時刻**である（基本仕様第3章 3.5／第4章 4.3）。文字列の辞書順では「動いた」ことを表せない（"…:00.900Z" と "…:00.000Z" は辞書順では後者が小さいが、時刻としては後者が先のときがある）。そこで、時刻を ISO 8601 の instant として読む演算子を用意した。

| 演算子 | 意味 |
|---|---|
| `timestamp_gt` | 観測した instant が、境界の instant より後である。 |
| `timestamp_ge` | 観測した instant が、境界の instant 以上である。 |
| `timestamp_lt` | 観測した instant が、境界の instant より前である。 |
| `timestamp_le` | 観測した instant が、境界の instant 以下である。 |

境界は値そのものでよい（`"2026-12-14T03:15:00.000Z"`）し、同じ応答内のパスでもよい（`"$.previous_expires_at"`）。instant として読めない値なら、そのアサーションは失敗する（比較はできない）。

この演算子で**意味を変えた既存演算子は無い**。既存ケースの判定は変わらない（3.2 の表の「既存のケースのアサーションの意味が変わる」に当たらない）。

---

## 4. ハーネス

`tests/conformance/ConformanceHarness/`（C# / .NET 10）。オニオン層で分ける。

| 層 | 中身 |
|---|---|
| Domain | `CanonicalJson`（正規形と sha256）、フィクスチャの型、アサーションの型 |
| Application | `FixtureSetLoader`（読むだけ）、`AssertionEvaluator`（評価）、`ConformanceRunner`（実行）、`FixtureConsistencyChecker`（自己検査）、`RuleOutcome`（規則ケースの判定） |
| Infrastructure | `HttpTowerTransport`（HTTP 送信）、`StubTower`（参照タワー） |
| Presentation | `Program`（CLI） |

ハーネスは **対象の HTTP API を叩くだけ** で、実装の内部構造に依存しない。したがって C# 実装と PHP 実装を同じハーネスで検証できる。

### 4.1 実行モード

| モード | 目的 | 必要なもの |
|---|---|---|
| `--self-test` | フィクスチャそれ自身の整合性を検査する。タワー不要。 | なし |
| `--verify-harness` | 参照タワーに対して走らせ、ハーネスが「正しい実装」を受け入れ「誤った実装」を検出できることを確かめる。 | なし |
| `--base-url <url>` | 対象実装の HTTP API に対して適合スイートを走らせる。 | 対象実装と actor トークン |

```sh
# フィクスチャの自己検査（タワー不要）
dotnet run --project tests/conformance/ConformanceHarness -- --self-test

# ハーネス自体の検証（参照タワーを使う）
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness

# C# 実装に対する適合実行
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:5080 --token "$TOKEN" \
  --scope-token emulator="$TOKEN_EMULATOR" --scope-token sound="$TOKEN_SOUND" \
  --report artifacts/conformance-cs.json --verbose

# PHP 実装に対する適合実行（同じフィクスチャ、同じハーネス）
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8080 --token "$TOKEN" \
  --scope-token emulator="$TOKEN_EMULATOR" --scope-token sound="$TOKEN_SOUND" \
  --report artifacts/conformance-php.json --verbose
```

### 4.2 スコープごとのトークン

フィクスチャは `scope` 名（`full` / `emulator` / `sound` / `external` / `frozen`）で要求を選ぶ。ハーネスは `--scope-token <name>=<token>` で名前とトークンを対応させる。`--token` は `scope` の指定がない要求のトークンである。

**必須**: 対象実装は、スコープの異なるノードが **異なるトークン** を持つ形でなければならない。1 つのトークンですべてのスコープ_tests を回すと、スコープフィルタの検査が意味を持たない。

### 4.3 終了コードと判定

- 0: 全ケース通過。
- 1: 1 つ以上のケースが失敗。
- 2: 実行環境の問題（フィクスチャが見つからない、接続できない等）。

ケースが失敗したときは、応答がどう違っていたかを `detail` に記す。失敗は **仕様への違反** として扱う。実装の意図が仕様と食い違うなら、実装ではなく仕様（またはフィクスチャ）を直す。手順は第7章。

---

## 5. フィクスチャの版管理規則

### 5.1 フィクスチャの変更は仕様変更である

フィクスチャは物差しである。物差しを動かして実装を通すことは、規格適合の証拠を偽ることになる。したがって:

- フィクスチャの変更は **仕様変更として扱う**。基本仕様・ドメイン設計・この文書のいずれかに反映し、版を上げる。
- 実装が仕様を満たさないためにフィクスチャを緩めるのは禁止する。仕様を満たさない実装は直さない。
- 逆に、仕様が誤りだった場合は仕様を直し、その差分をこの文書に記録してからフィクスチャを直す。

### 5.2 版番号

フィクスチャセットの版は `MAJOR.MINOR.PATCH`（セマンティック versioning）。

| 変更 | 版 |
|---|---|
| ケースの追加。既存のケースの意味が変わらない。 | PATCH を上げる |
| 既存ケースのアサーションの意味が変わる（許容値の広狭、意味の広い演算子への変更）。 | MINOR を上げる |
| 正規形の規則が変わる。アサーション演算子の意味が変わる。ケースの削除。プローブの形式が変わる。 | MAJOR を上げる |

版は `manifest.json` の `conformance_version` と全フィクスチャファイルの `conformance_version` に写在する。両者は常に一致していなければならない。

### 5.3 変更の手続き

1. **影響の特定**: 変更が基本仕様・ドメイン設計のどれに対応するかを `spec_refs` に書く。該当なしは不可（該当なしは仕様化の不足を意味する）。
2. **版の決定**: 5.2 の表に従う。
3. **決定の記録**: この文書の「改訂履歴」に、版・日付・変更内容・理由・対応する仕様の節を書く。
4. **正本の更新**: 仕様文書を更新する（TOWER-0 の場合、その差分は M1 の仕様改正チケット 起票の対象）。
5. **フィクスチャの更新**: ケースと manifest を更新し、`manifest.json` の各ファイルの sha256 を再計算する。
6. **自己検査**: `--self-test` が通ることを確認する（manifest の digest、正規形、アサーションの妥当性）。
7. **回帰**: `--verify-harness` が通ることを確認する（参照タワーは引き続き全ケースを通し、欠陥検出zure continues to work）。
8. **レビュー**: 監査者が差分を確認し、承認する。

### 5.4 manifest

`manifest.json` は、各フィクスチャファイルの sha256 を固定する。ハーネスの `--self-test` はこの digest を検査する。**フィクスチャファイルを変更したら manifest の digest を必ず更新する**。digest を更新せずにフィクスチャを変えると、`--self-test` が失敗する。

manifest が固定するものは「ファイルの内容」であって「意味」ではない。意味が変わったときは版を上げることで、その変更が明示される。

---

## 6. 二重実装の運用

ドメイン設計第9章 9.2 の定めどおり、タワーは C# と PHP の両方で実装し、同一の適合スイートを通ることが合格条件である。

1. **順序**: 「フィクスチャ確定 → PHP 実装 → C# 実装」。片方だけ先行して仕様解釈が乖離することを防ぐ。C# と PHP の同一ステージの遅れは 1 ステージ以内。
2. **同じフィクスチャ**: 両実装は `tests/conformance/v1/` の同じフィクスチャを使う。実装ごとのフィクスチャを作らない（作ると物差しが二重になる）。
3. **判定の記録**: 実装ごとの実行結果を `--report` で JSON に出し、台帳（report エントリ＋claims）へ記録する。
4. **差異の扱い**: 両実装の判定が食い違う場合、まず **仕様かフィクスチャの不備** を疑う。実装の片方だけ 通るなら、その実装か仕様かフィクスチャのどれかが誤っている。C# が基準だが、C# が常に正しいとは限らない（TOWER-0 のフィクスチャが仕様と食い違っている可能性を含む）。

### 6.1 生成物との突合（推奨 (c) ハイブリッドの運用）

ドメイン設計第10章 項目8 は適合フィクスチャの生成方法として (c) ハイブリッドを推奨し、次の運用を定めている。

- **TOWER-0 の初版フィクスチャは仕様からの手書き**（本チケット做的事情）。PHP 先行の順序と矛盾しない。
- **C# 実装ができた段階で、生成物と突合する**。C# 実装が「仕様どおりに動いたときに何が起きるか」を代表する実装として、その出力をフィクスチャの候補とする。
- 突合で差分が出た場合、**差分を仕様へ還元**する。仕様を直してからフィクスチャを直す。実装が誤っている場合は実装を直す。順序は「仕様 → フィクスチャ」で、逆はしない。
- この運用の記録は `docs/tower/conformance.md` の改訂履歴に残す。

---

## 7. 確定した事項

フィクスチャは、仕様が未決の箇所に **決め方** を置いてきた。TOWER-1（PHP 実装）がそのすべてを実装し，適合スイートを PHP 実装に通した，因而，次の 7 項目は **確定** した（暫定ではない）。C# 実装は第6章の順序に従い同じフィクスチャを使うので，確定は両実装に共通する物差しとして効く。

| ID | 項目 | 確定した決め方 | 根拠 | 対応する仕様の節 |
|---|---|---|---|---|
| `tower-canonical-json-v1` | payload の正規形 | 3.1 の規則。オブジェクトのメンバは名前 ascend、空白なし、文字列は最小エスケープ、数値は整数のみ | 基本仕様第13章 項目1 の規範建议 (a)「JSON の正規化形式を定めて採用する」に相当 | 基本仕様第2章 2.3（payload の正規形が同一性の根拠）／ 第13章 項目1 |
| `tower-error-envelope-v1` | 応答のエラー形式 | `{"code": ..., "detail": ..., "status": "error"}`。code は snake_case | 基本仕様第13章 項目3。MeOwVERsE の既存のエラー DTO（`{code, kind, message, details}`）に寄せた | 基本仕様第3章 3.7（エラー形式）／ 第13章 項目3 |
| `tower-version-header-v1` | 応答ヘッダの版名 | `x-tower-protocol-version` | 基本仕様第3章 1 は「パスと応答ヘッダの両方に版コードを入れる」とだけ決めている。名称をこの名前に決めた | 基本仕様第3章 1 |
| `tower-queue-endpoint-v1` | Queue のエンドポイント | `POST /{name}.mewmew/api/v1/queue`（.Push の別経路ではなく、同義の入口） | 基本仕様第3章 3.4 は「実体は queue-item エントリの Push であり、別経路は作らない」と決定している。別経路を作らない以上、入口は Push と同じ結果を返す | 基本仕様第3章 3.4 |
| `tower-visibility-probe-v1` | 可視性評価のプローブ | `GET /{name}.mewmew/api/v1/visibility`。評価対象 ticket・label・milestone・domain と，比較対象のルール集合を渡す | 基本仕様第9章 9.3 は評価順と private 優先を決めるが，API の形をこの形にはじめた | 基本仕様第9章 9.3 |
| `tower-lease-expiry-hook-v1` | リース期限切れの起こし方 | タワーのテストフック（`POST .../api/v1/test/expire-leases`） | 基本仕様第3章 3.5 は「タワーの時計を正とする」と決めるが，時計を進める手段をこのフックに定めた。実運用に害のないテスト用入口である | 基本仕様第3章 3.5／ 4.3 |
| `tower-claim-payload-v1` | claim の形式 | `payload: {claim_epoch, queue_item_id}`。`claim-evidence` は別 kind | 基本仕様第2章 2.2 は kind の一覧だけを決める。payload の内部形状をこの形にはじめた | 基本仕様第2章 2.2／ 第3章 3.5 |

各 ID は，それを体現するフィクスチャファイルの `decided_items.items[].id` に同じ名前で記す。フィクスチャ側と本文の ID は必ず一致させる。

### 7.1 確定の根拠と，残る不確定

- 確定の根拠は **適合スイート** である。7 項目は PHP 実装（TOWER-1）がすべて実装し，同じフィクスチャで適合スイートを通った。したがってこれらは「片方の実装でしか通らない決め方」ではない。C# 実装が同じフィクスチャで通れば，確定は両実装に共通する物差しになる。
- 7 項目は **応答の形**（正規形・エラー形式・ヘッダ名・入口のパス・payload の内部形状）に限られる。**規則そのもの**（スコープの包含関係，正本規則，名前衝突禁止，評価順，リースDuration）は基本仕様とドメイン設計が正本であり，本章はそれらを置き換えない。
- 残る不確定は次のとおりである。いずれも基本仕様／ドメイン設計側の未決事項であり，フィクスチャは「仮の決め方」を置いていない。
  - lease-extend 操作のパスと引数（基本仕様第13章 項目4）。
  - ロールごとの遷移可否など権限表の細部（基本仕様第13章 項目6）。
  - ファイル名など，値の粒度に関する未決項目。

### 7.2 TOWER-2（PHP 実装）で新たに決めたこと（1.2.0）

TOWER-2-PHP が Push の検査を仕様どおりに実装した結果，新しく形を決めなければならなかった部分がある。いずれも **応答の形**（却下理由の名前と，応答が持つ項目の意味）であり，規則そのものは基本仕様とドメイン設計が正本である。

| ID | 項目 | 確定した決め方 | 根拠 | 対応する仕様の節 |
|---|---|---|---|---|
| `tower-ticket-version-v1` | チケットの版の意味 | チケットは版 1 から始まる。タワーが受理した **状態遷移**ごとに版が 1 増える。版は前にしか動かない | 基本仕様第3章 3.6 は「タワー側の現行版と違えば明示エラーで返す」と決めるが，「版が幾つから始まり，誰が動かすか」を決めていなかった。タワーが正本である以上（基本仕様第4章 4.1），**タワーが受理した遷移が版を動かす** | 基本仕様第3章 3.6／ 第4章 4.1 |
| `tower-expected-version-required-v1` | 状態遷移の expected-version の必須 | 状態遷移エントリは expected_version を **必ず** 持つ。持たない場合は理由 `missing_expected_version` で却下 | 基本仕様第3章 3.6 は「状態遷移系の要求には expected-version を付ける」と決める。検査せず通過させると検査を無意味化するため，理由コードを用意した | 基本仕様第3章 3.6／ 第3章 3.7（版不一致は明示エラー） |
| `tower-invalid-entry-v1` | 壊れたエントリの扱い | id・kind・sha256 の欠落，タワーが知らない kind，JSON object でない payload は理由 `invalid_entry` で却下。**エントリ単位**の却下であり，バッチ全体を落とさない | 基本仕様第2章 2.1（id は UUID）・2.2（kind の一覧）はエントリの形を定める。形が崩れたエントリは台帳に記録できない | 基本仕様第2章 2.1／ 2.2／ 第3章 3.3（受理・却下はエントリ単位） |

この 3 項目は `push.golden.json` の `decided_items.items[].id` に同じ名前で記した。

**検査順序について**：検査の順序そのものは基本仕様第3章 3.3（認証 → 冪等 → ハッシュ → 状態）とドメイン設計第4章 4.2（スコープ → 正本の挿入位置）が決めており，フィクスチャはこれを固定するにとどまる。本章は順序を変えない。1.2.0 で追加したケースは，**複数の検査に同時に違反するエントリが，早い検査の理由を報告する**ことを固定する（hash 対 scope、scope 対 authority）。

### 7.3 TOWER-3（PHP 実装）で新たに決めたこと（1.3.0）

基本仕様第13章 項目4 は「lease-extend 操作は専用操作である」ことだけを決定し，**パス・引数・応答の形式**を未決のままにした。TOWER-3-PHP がリースの扱いを仕様どおりに実装した結果，この未決の部分を形として決める必要が生じた。下記の 4 項目は**応答の形**（入口のパス，要求の項目，応答の項目，拒否の理由コード）であり，**規則そのもの**（15 分の期限，claim_epoch によるフェンシング，期限切れの自動回収，スコープによる候補の絞り込み，宛先による絞り込み）は基本仕様とドメイン設計が正本である。

| ID | 項目 | 確定した決め方 | 根拠 | 対応する仕様の節 |
|---|---|---|---|---|
| `tower-lease-extend-endpoint-v1` | lease-extend の入口 | `POST /{name}.mewmew/api/v1/lease-extend` | 基本仕様第3章 3.5 は「延長は heartbeat 的な再 Dequeue ではなく，専用の lease-extend 操作で行う」と決めるが，その入口を決めなかった。入口は版コードの下にあり，其余の動詞と同じ形（`/{name}.mewmew/api/v1/…`）に取る | 基本仕様第3章 3.5／第3章 3.1 |
| `tower-lease-extend-request-v1` | lease-extend の要求の形 | 要求は `queue_item_id`（延長するリースが持つ項目）と `claim_epoch`（クライアントが現在と信じている epoch）の 2 つを持つ | 基本仕様第3章 3.5 は「フェンシングは claim_epoch」と決める。どの操作が epoch を持つかは仕様が列挙していないため，要求の形で明示する | 基本仕様第3章 3.5／第13章 項目4 |
| `tower-lease-extend-keeps-epoch-v1` | 延長が epoch を動かすか | **延長は期限を先へ動かすだけで，claim_epoch は動かさない。** 延長は新しい claim ではないからである | 基本仕様第3章 3.5 は「claim のたびに単調増加し，古い epoch の報告は受理しない」と決める。増えるのは claim の回数であって延長操作の回数ではない，故に延長では増えない | 基本仕様第3章 3.5／第1章 1.2（claim_epoch の定義） |
| `tower-lease-extend-fencing-v1` | 延長へのフェンシング | 要求は epoch を**必ず**持つ。epoch を欠く要求は `lease_epoch_required`，リースを持たない項目は `lease_not_found`，他の actor が持つリースは `lease_not_held`，リースの epoch と違う epoch は `stale_claim_epoch` で拒否する。拒否は HTTP **409** とエラー封筒 `{code, detail, status}` で返す | 基本仕様第3章 3.5 は claim_epoch をフェンシングの手段とする。どの操作が epoch を持つかは仕様が列挙していないため，「epoch を持たない要求は現行の claim であることを示せない」という理由で 4 つの理由コードを用意した | 基本仕様第3章 3.5／第3章 3.7／第13章 項目4 |

この 4 項目は `lease.golden.json` の `decided_items.items[].id` に同じ名前で記した。

**規則そのものは決めていない。** 上の表は形だけを決める。規則の側で生じた論点は 7.4 に記す。

### 7.4 TOWER-3（PHP 実装）の実装中に生じた、規則の側の論点

- **延長は期限を短くしてはならない。** 延長は期限を先へ動かす操作である。実装は新しい期限を「現行の期限と現在の時刻の大きい方に 1 リース期間を足したもの」とした。これにより，延長が期限を短くすることはない。
- **複数のリースを同時に持てる actor。** 1 つの actor が複数の作業項目に同時にリースを持てる（基本仕様第3章 3.5 はそれを禁じていない）。このとき dequeue の答えは「要求の宛先に合うリース」であり，「actor が持つ最も新しいリース」ではない。
- **期限切れを発生させる手段。** タワーの時計は宿主の時計であり，テストでは動かせない。`tower-lease-expiry-hook-v1`（第7章）はその手段として「時刻を進める」フック だが，延長されたリースは 1 リース期間より先まで伸びるので，「1 リース期間だけ進めた」フック ではそのリースを期限切れにできない。1.3.0 ではフック に「保持しているリースをすべて期限切れにする」という意味を与えた。

---

## 8. 改訂履歴

| 版 | 日付 | 変更 | 理由 |
|---|---|---|---|
| 1.3.0 | 2026-12-15 | **新しいフィクスチャファイル `lease.golden.json` を追加**（11 件のケース）。リース延長（成功・古い epoch・epoch 無し・リース無し）、期限切れ後の再 claim と epoch の増加、古い epoch の操作の拒否（Push と lease-extend）、スコープ外の候補、宛先が違う候補。第7章に **7.3 節（新たな決定 4 項目）と 7.4 節（規則の側の論点）** を追加。**アサーション演算子に `timestamp_gt` / `timestamp_ge` / `timestamp_lt` / `timestamp_le` を追加**（instant として比較する）。既存 6 ファイルの**ケースとアサーションは 1 文字も変えていない**（`conformance_version` の値のみ 1.2.0 → 1.3.0）。`manifest.json` の sha256 を再計算し、新ファイルのエントリを追加。 | TOWER-3-PHP がリースの扱いを仕様どおりに実装し、仕様と実装の乖離が「lease-extend 操作が存在しない」「select-and-lease が原子的でない」「宛先の絞り込みが lease 短絡で迂回される」「フェンシングが 1 操作にだけ効く」の 4 点で見つかったため、それを物差しとして固定する必要がある。5.2 の表の「ケースの追加。既存のケースの意味が変わらない」に該当するため PATCH 候補だが、**新しい演算子 `timestamp_*` を追加した**（「プローブの形式が変わる」に相当する要素がある）ため、**MINOR** を上げた。 |
| 1.2.0 | 2026-12-15 | `push.golden.json` に **10 件の Push ケース**を追加した（expected-version の一致／陳腐／欠落、hash 不一致、scope と authority の優先順位、受理済みエントリの冪等再送、却下済みエントリの再送、状態遷移を含む混在バッチ、hash 不一致を含む混在バッチ）。`push.golden.json` の `rejection_reasons` に `missing_expected_version` と `invalid_entry` を足し、第7章に 7.2 節（新たな決定 3 項目）を追加した。既存ケースの意味は変更していない。 | TOWER-2-PHP が Push の検査を仕様どおりに実装し，仕様と実装の乖離が検査順序・冪等性・楽観的並行制御の 3 点で見つかったため，それを物差しとして固定する必要がある。5.2 の表の「ケースの追加。既存のケースの意味が変わらない」に該当するため，**MINOR** を上げた（少数だが新しい意味を決めるアサーションを 1 件追加したため PATCH ではない）。 |
| 1.1.1 | 2026-12-15 | 第7章の7項目を**暫定から確定へ**書き換えた。各フィクスチャファイルに `decided_items` を足し、該当する ID を記した。ケースとアサーションは変更していない。 | TOWER-1（PHP 実装）が7項目すべてを実装し、同じフィクスチャで適合スイートを通した，因而、これらは両実装に共通する物差しになったため。5.2 の表に従い PATCH を上げた。 |
| 1.1.0 | 2026-12-14 | フィクスチャセットを 1.1.0 へ。golden を「絶対的な応答記録」から「アサーション」へ変更し、リポジトリ単位の `setup` とシーケンスを導入。`manifest.json` を追加。 | 絶対 watermark と絶対的な台帳は実装ごとの履歴に依存し、二重実装の物差しにならないことが分かったため。 |
| 1.0.0 | 2026-12-14 | 初版。`entries.canonical.json` / `push` / `pull` / `queue` / `dequeue` / `rules.cases` とハーネスの骨格。 | TOWER-0 の初版フィクスチャ（仕様からの手書き）。 |

---

## 9. 参照

- [基本仕様 v1.0](TOWER_spec.md)
- [ドメイン設計 companion](TOWER_domain_design.md)
- フィクスチャ置き場: `tests/conformance/v1/`
- ハーネス: `tests/conformance/ConformanceHarness/`
- PHP 実装: `src/TowerPhp/`（第7章の確定を実装したもの）
- 指示書: `docs/instructions/TOWER-0_instruction.md`、`docs/instructions/TOWER-1-PHP_instruction.md`、`docs/instructions/TOWER-1-PHP_fix1_instruction.md`、`docs/instructions/TOWER-2-PHP_instruction.md`、`docs/instructions/TOWER-3-PHP_instruction.md`
- 作業報告: `docs/instructions/TOWER-0_worker-report.md`、`docs/instructions/TOWER-1-PHP_worker-report.md`、`docs/instructions/TOWER-2-PHP_worker-report.md`、`docs/instructions/TOWER-3-PHP_worker-report.md`

以上。

