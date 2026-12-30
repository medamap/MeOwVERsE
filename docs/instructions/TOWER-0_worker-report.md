# TOWER-0 作業報告: 適合フィクスチャとテストハーネス

- チケット: TOWER-0（適合フィクスチャとテストハーネス）
- マイルストーン: TOWER-M1（オンライン MeOwVERsE）
- 実施日: 2026-12-14
- 実施者: ワーカー
- 状態: **完了**（コミット・push・merge は行っていない。監査者が行う）

---

## 1. 指示書に対する達成状況

| 指示書の要求 | 状態 | 場所 |
|---|---|---|
| フィクスチャ置き場 `tests/conformance/`（版つき、JSON） | 達成 | `tests/conformance/v1/`（版 1.1.0） |
| エントリ正規形のサンプル（全 kind の最小例と代表例、sha256 つき） | 達成 | `tests/conformance/v1/entries.canonical.json`（32 ケース） |
| Push／Pull／Queue／Dequeue の要求・応答ゴールデン（正常系・冪等再送・expected-version 不一致・リース期限切れ） | 達成 | `push.golden.json`（13）／`pull.golden.json`（8）／`queue.golden.json`（7）／`dequeue.golden.json`（8） |
| 規則ケース集（スコープフィルタ、name_conflict、not_authoritative、可視性評価順） | 達成 | `tests/conformance/v1/rules.cases.json`（23 ケース） |
| フィクスチャを読み対象実装の HTTP API を叩いて応答を照合する実行器（実装言語は C#。PHP 実装にも同じハーネス） | 達成 | `tests/conformance/ConformanceHarness/`（C# / .NET 10） |
| フィクスチャの版管理規則（変更＝仕様変更として扱う手続き）を `docs/tower/conformance.md` に書く | 達成 | `docs/tower/conformance.md` |
| 初版フィクスチャは仕様からの手書き（C# 実装完成後に生成物と突合する運用を conformance.md に明記） | 達成 | 全ファイルが仕様からの手書き。突合運用は `docs/tower/conformance.md` 6.1 |
| コミット・push・merge をしない | 達成 | `git status` は未追加・未コミットのみ |

---

## 2. 作成したファイル

### 2.1 フィクスチャ（`tests/conformance/v1/`、版 1.1.0）

| ファイル | 役割 | ケース数 | setup エントリ数 |
|---|---|---|---|
| `manifest.json` | セットの版と各ファイルの sha256 | ― | ― |
| `entries.canonical.json` | エントリ正規形のサンプルと順序の例 | 32 + 3 | ― |
| `push.golden.json` | Push の要求・応答 | 13 | 13 |
| `pull.golden.json` | Pull の要求・応答 | 8 | 13 |
| `queue.golden.json` | Queue の要求・応答 | 7 | 14 |
| `dequeue.golden.json` | Dequeue の要求・応答 | 8 | 16 |
| `rules.cases.json` | 規則ケース集 | 23 | 13 |

### 2.2 ハーネス（`tests/conformance/ConformanceHarness/`、C# / .NET 10）

オニオン層で分けた（リポジトリの DDD オニオン設計方針に準拠）。

| 層 | ファイル | 責務 |
|---|---|---|
| Domain | `Domain/CanonicalJson.cs` | 正規形（`tower-canonical-json-v1`）と sha256 |
| Domain | `Domain/Fixtures.cs` | フィクスチャの型 |
| Domain | `Domain/Assertions.cs` | アサーションとシーケンス状態の型 |
| Application | `Application/FixtureSetLoader.cs` | フィクスチャの読み込み（読むだけ） |
| Application | `Application/AssertionEvaluator.cs` | アサーションの評価 |
| Application | `Application/ConformanceRunner.cs` | 実行の統括 |
| Application | `Application/RuleOutcome.cs` | 規則ケースの判定 |
| Application | `Application/FixtureConsistencyChecker.cs` | フィクスチャの自己検査 |
| Application | `Application/ComparisonResult.cs` / `ConformanceReport.cs` | 結果の型 |
| Infrastructure | `Infrastructure/HttpTowerTransport.cs` | 対象実装への HTTP 送信 |
| Infrastructure | `Infrastructure/StubTower.cs` | 参照タワー（ハーネス検証用） |
| Presentation | `Presentation/Program.cs` | CLI |

### 2.3 文書

| ファイル | 内容 |
|---|---|
| `docs/tower/conformance.md` | フィクスチャの版管理規則、実行手順、二重実装の運用、仮の決め方の明示 |
| `tests/conformance/README.md` | フィクスチャ置き場と実行器の案内 |
| `docs/README.md` | 変更（`## TOWER` 節を追加し、適合テスト文書を索引に追加） |
| `MeOwVERsE.sln` | 変更（`ConformanceHarness` プロジェクトを追加） |

### 2.4 変更しなかったもの

- `docs/tower/TOWER_spec.md`、`docs/tower/TOWER_domain_design.md`（指示のとおり仕様文書は変更していない）
- `src/` 配下の製品コード（既存のコードには一切手を入れていない）

---

## 3. 固定したフィクスチャ形式

### 3.1 全体

JSON。1 ファイル 1 フィクスチャ。共通の枠:

```
conformance_version   セットの版（manifest.json と必ず一致する）
fixture_id            フィクスチャの識別名
title / spec_refs     タイトルと、根拠となる仕様の節
repository            このフィクスチャが使うリポジトリ名
setup                 前提となる台帳の状態（エントリ列）
cases                 ケース列
```

### 3.2 golden の形（Push／Pull／Queue／Dequeue）

```
request   { method, path, headers?, body?, scope? }
expect    { status, headers?, assertions[] }
```

`assertions` は **関係** を書く。仕様が値を固定しているもの（ステータス、却下理由コード、原因リポジトリ名、sha256、リース秒数 900 など）は値を書き、履歴に依存するもの（watermark の絶対値、台帳の絶対的な内容）は関係で書く。

| 演算子 | 意味 |
|---|---|
| `equals` / `not_equals` | 値が等しい / 異なる |
| `present` / `absent` / `null` / `not_null` | パスの有無と値 |
| `integer_gt` / `integer_ge` / `integer_lt` / `integer_le` | 整数の大小 |
| `array_length` | 配列の要素数 |
| `array_contains_entry` / `array_excludes_entry` | 指定 id のエントリの有無 |
| `entries_ordered_by_watermark` | watermark の昇順 |
| `watermark_increased` / `watermark_unchanged` / `watermark_assigned` | 直前のケースとの watermark の関係 |
| `equals` の value として `$.a.b` | 同一応答内の他パスを参照 |
| `equals` の value として `previous_head` / `same_as_previous_item` / `same_as_previous_epoch` / `same_as_previous_expiry` | 同一シーケンスの直前のケースの観測値を参照 |

`sequence` を持つケースは記録された順に同じタワーへ送られる。`since=previous_head` は harness が直前の head watermark に置き換える。

### 3.3 規則ケースの形（`rules.cases.json`）

```
probe     push / pull / dequeue / visibility
request   { method, path, scope?, body?, rules?, subject? }
expected  期待する決定（includes/excludes の id 集合、reason、value、visible、item_is_null など）
```

`setup` が前提のドメインツリー・マイルストーン・チケット・キュー項目・ノード登録を宣言し、その `domain_tree` が規則ケースの参照先を示す。

### 3.4 エントリ正規形（`tower-canonical-json-v1`）

基本仕様第13章 項目1 は「payload の正規形の定義」が未決であったため、TOWER-0 が次の形で固定した（**暫定**。C# 実装完成後に突合し、差分を仕様へ還元する運用を `docs/tower/conformance.md` 6.1 に書いた）。

1. 前提は payload の JSON 値 1 つ。
2. オブジェクトのメンバは名前 ascend（Unicode 符号位置の昇順）に並べる。入れ子も同じ。
3. トークン間に空白を入れない。
4. 文字列は JSON の最小エスケープ（`"` `\` と C0 制御文字のみ）。制御文字は `\u00XX`（小文字 hex）。他は UTF-8 のまま。
5. 数値は整数のみ。
6. `true` / `false` / `null` は JSON のリテラル。
7. 配列の順序は意味を持つ。
8. Unicode 正規化を加えない。
9. sha256 は正規形の UTF-8 バイト列の SHA-256（小文字 hex）。

C# と PHP は同じ規則から同じ digest を出さなければならない。両実装の digest が食い違えば、どちらかの正規形実装が誤っている。

---

## 4. ハーネスの実行方法

### 4.1 フィクスチャの自己検査（タワー不要）

```sh
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

検査内容: manifest の各ファイルの sha256、記録された canonical_payload と sha256 が実際の規則と一致するか、setup と要求に含まれる全エントリの digest の一致、アサーションの演算子が既知か、アサーションに必要な値があるか。

### 4.2 ハーネス自体の検証（タワー不要）

```sh
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
```

参照タワーに対して全ケースを通し、さらに 9 種類の欠陥を意図的に入れて「必ず 1 ケース以上落到ちる」ことを確認する。**ハーネスが「正しい実装」を受け入れ「誤った実装」を検出できることを示すのがこのモードの目的**である。

### 4.3 対象実装に対する適合実行

```sh
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:5080 \
  --token "$TOKEN" \
  --scope-token emulator="$TOKEN_EMULATOR" \
  --scope-token sound="$TOKEN_SOUND" \
  --scope-token external="$TOKEN_EXTERNAL" \
  --report artifacts/conformance-cs.json --verbose
```

- C# 実装と PHP 実装で **同じハーネス・同じフィクスチャ** を使う。変わるのは `--base-url` とトークンだけ。
- **スコープごとに異なるトークンが必須**。1 つのトークンですべてのスコープを回すと、スコープフィルタの検査が意味を持たない。
- `--repository` で `cscp`（既定）を指定するが、各フィクスチャは自分の `repository` を使うため、通常は変更不要。

### 4.4 終了コード

| コード | 意味 |
|---|---|
| 0 | 全ケース通過 |
| 1 | 1 つ以上のケースが失敗 |
| 2 | 実行環境の問題（フィクスチャが見つからない、接続できない等） |

### 4.5 その他のオプション

| オプション | 用途 |
|---|---|
| `--fixtures <dir>` | フィクスチャ置き場の明示（既定 `tests/conformance/v1`） |
| `--stub` | 参照タワーに対して実行する |
| `--stub-only` / `--stub-port` / `--stub-seconds` | 参照タワーを単独で動かす |
| `--defect <name>` | 参照タワーに欠陥を入れる（ハーネス検証用） |
| `--timeout <seconds>` | HTTP タイムアウト（既定 30） |
| `--protocol-version <ver>` | 版コード（既定 v1） |
| `--verbose` | 全ケースを表示 |

---

## 5. 実行結果

### 5.1 ビルド

```
dotnet build MeOwVERsE.sln -c Release
ビルドに成功しました。   0 エラー
```

### 5.2 フィクスチャの自己検査

```
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
conformance: 153/153 passed, 0 failed (target self-test)
```

153 件の検査項目（manifest の digest 6 件、正規形サンプル 41 件、golden・規則の digest、アサーションの妥当性）。全件通過。

### 5.3 ハーネス自体の検証

```
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
defect none        : all cases pass
defect idempotency : detected
defect hash        : detected
defect scope       : detected
defect authority   : detected
defect name        : detected
defect version     : detected
defect visibility  : detected
defect lease       : detected
defect epoch       : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

意図的に入れた欠陥ごとの、落ちるケース:

| 欠陥 | 落入したケース |
|---|---|
| idempotency（冪等再送で二重登録する） | `push.idempotent.resend` |
| hash（sha256 の照合を省く） | `push.reject.hash_mismatch` |
| scope（スコープ検査を省く） | `push.reject.out_of_scope`、`rule.scope.push.out_of_scope_rejected` |
| authority（正本検査を省く） | `push.reject.not_authoritative`、`rule.not_authoritative.push_to_non_authority`、`rule.not_authoritative.after_mount` |
| name（名前衝突検査を省く） | `push.reject.name_conflict.domain_vs_milestone`、`push.reject.name_conflict.domain_vs_domain`、`push.reject.domain_frozen`、`rule.name_conflict.domain_vs_milestone`、`rule.name_conflict.reserved_slug_api` |
| version（expected-version 検査を省く） | `push.reject.expected_version_mismatch` |
| visibility（可視性の評価順を逆にする） | `rule.visibility.ticket_overrides_label`、`rule.visibility.label_over_milestone`、`rule.visibility.milestone_over_domain` |
| lease（再 Dequeue で別項目を出す） | `dequeue.idempotent.same_actor_same_item` |
| epoch（claim_epoch を進めない） | `dequeue.accept.oldest_candidate`、`dequeue.lease_expired.item_returns`、`dequeue.lease_expired.stale_epoch_report_rejected`、`dequeue.claim_epoch.monotonic` |

### 5.4 参照タワーに対する適合実行

```
dotnet run --project tests/conformance/ConformanceHarness -- --stub
conformance: 59/59 passed, 0 failed
```

59 件の適合ケースが全件通過した。

### 5.5 既存テストへの影響

```
dotnet test MeOwVERsE.sln -c Release --no-build
成功! -失敗: 0、合格: 721 - MeOwVERsE.Tests.Domain.dll
成功! -失敗: 0、合格: 502 - MeOwVERsE.Tests.Contract.dll
成功! -失敗: 0、合格: 411 - MeOwVERsE.Tests.E2E.dll
```

計 1634 件通過、0 失敗。

**注記**: 最初の全体実行では `MeOwVERsE.Tests.E2E` の `NyajestyTests.HttpManualOperationPropagatesToContextAndBannerWithLocalhostEnforced` が 1 件落ちた。単独実行では通り、E2E 全体を再実行すると 411 件すべて通った。ポート束縛の競合による既存の flake であり、本チケットの変更（製品コードへの変更なし）と無関係である。既存チケット TEST-FLAKE-1 が同じ原因の記録を残している。

---

## 6. 設計上の判断（監査者に見てほしい点）

### 6.1 golden を「絶対値」ではなく「関係」にした

初版は `"head_watermark": 10` のように絶対値を書いていた。しかし watermark はリポジトリごとの連番で、その値は **それまでに push された履歴** に依存する。C# 実装と PHP 実装は履歴が違えば同じフィクスチャを通らない。すなわち初版は二重実装の物差しとして成立しなかった。

そこで golden を関係（`watermark_increased` など）に改めた。同様に、台帳の絶対的な内容も改成 し、代わりに各フィクスチャが **自分のリポジトリ**（`push.mewmew` / `pull.mewmew` / `queue.mewmew` / `dequeue.mewmew` / `rules.mewmew`）を持ち、`setup` で前提状態を宣言する形にした。こうすると各フィクスチャの `setup` がその台帳の全体になり、ケースが観測するものはケース自身が決めたものだけになる。

この変更を版 1.0.0 → 1.1.0 として記録した（`docs/tower/conformance.md` 改訂履歴）。

### 6.2 正規形・応答形式・ヘッダ名などは「仮の決め方」

仕様が未決の箇所に仮の決め方を置いてある。**これらは仕様ではなく、TOWER-0 が置いた仮定である**。一覧は `docs/tower/conformance.md` 第7章にある。

| 項目 | 仮の決め方 |
|---|---|
| payload の正規形 | `tower-canonical-json-v1`（第3.4節） |
| 応答のエラー形式 | `{"code", "detail", "status"}`、code は snake_case |
| 応答ヘッダの版名 | `x-tower-protocol-version` |
| Queue の入口 | `POST /{name}.mewmew/api/v1/queue`（Push と同じ結果を返す） |
| 可視性評価のプローブ | `GET /{name}.mewmew/api/v1/visibility`（評価対象とルール集合を渡す） |
| リース期限切れの起こし方 | タワーのテストフック `POST .../api/v1/test/expire-leases` |
| claim の payload | `{claim_epoch, queue_item_id}` |

これらは **TOWER-1 の実装時に確定する**。確定時には `docs/tower/conformance.md` 第7章を書き換え、対応する仕様節を起票する。

### 6.3 参照タワー（`StubTower`）の位置づけ

`StubTower` は **タワー実装ではない**。ハーネス自身を検証するための参照実装である。過不足のない 9 種類の欠陥を意図的に仕込め Individually に「掉落するケース」を持ち、ハーネスが誤りを検出できることを証明する。Ruby 実装の合格判定には使われない（ハーネスは `--base-url` の対象だけを測る）。

### 6.4 未確定のまま残した項目

- **lease-extend の操作形式**（基本仕様第13章 項目4）は仕様が未決なので、フィクスチャでは触っていない。Dequeue の golden は「延長は専用操作で行う」ことを `lease_rules` に記録するにとどめる。
- **エントリ束ファイル（bundle）の形式**（基本仕様第13章 項目8）は M2 以降の射程であり、今回のフィクスチャの対象外。
- **境界エントリ・subclone の完全な手順**（ドメイン設計第7章）は M2 以降。`rules.cases.json` は `not_authoritative` と `mounted_elsewhere` の判断だけを扱う。
- **可視性のプローブ API** は仕様が決めていないため、仮の形を置いてある。TOWER-4（フロント）で公開射影の生成規則をフィクスチャ化するときに見直される可能性がある。

---

## 7. 残り作業（次のチケットへ）

1. **TOWER-1 の実装時に仮の決め方を確定する**。正規形、応答形式、ヘッダ名、可視性プローブ、リース期限切れのフックを仕様側に対応節を起票して確定する。
2. **C# 実装との突合**。`docs/tower/conformance.md` 6.1 の手順（ドメイン設計第10章 項目8 の推奨 (c)）に従い、C# 実装の出力と突合し、差分を仕様へ還元する。そのうえでフィクスチャを更新する。
3. **PHP 実装には同じハーネスを同じフィクスチャで通す**（順序は「フィクスチャ確定 → PHP → C#」）。
4. **TOWER-4 の公開射影**では、射影の生成規則もフィクスチャ化する（ドメイン設計第9章 9.2 3 項）。
5. **kk クライアント動詞（TOWER-2）** の push／pull CLI 面は C# のみ。プロトコル経由なので同じフィクスチャが使える。

---

## 8. 監査者へ

- コミット・push・merge は行っていない。作業ツリーには未追加ファイルと `MeOwVERsE.sln`・`docs/README.md` の変更がある。
- 仕様文書 2 点は変更していない。
- 製品コード（`src/`）には変更を加えていない。
- フィクスチャの版は 1.1.0。1.0.0 は本チケットの作業中に形式を変えたため記録に残っている（履歴は `docs/tower/conformance.md` 改訂履歴）。
- フィクスチャの編集は `manifest.json` の sha256 を再計算してから行うこと（`--self-test` が検査する）。

以上。
