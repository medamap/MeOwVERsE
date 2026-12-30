# TOWER-9-FIXTURE ワーカー報告（適合フィクスチャ 1.7.0 と仕様更新）

- 指示書: `docs/instructions/TOWER-9-FIXTURE_instruction.md`
- 設計の正本: `docs/tower/TOWER-9-REPUBLISH_design.md`（第7章・第8章）
- 対象: 適合フィクスチャ（`tests/conformance/v1/`）、参照タワー（`tests/conformance/ConformanceHarness/`）、仕様文書（`docs/tower/`）
- 状態: **完了。** フィクスチャ 1.7.0 が入り、参照タワーは新ケースを全て通る。**製品実装（`src/TowerPhp`・`src/Tower`）は変更していない。**
- 日付: 2026-12-16

---

## 1. 変更ファイル

### 1.1 適合フィクスチャ（`tests/conformance/v1/`）

| ファイル | 変更 |
|---|---|
| `push.golden.json` | **9 件追加**（新しいグループ `push_content_idempotency`、新しいシーケンス `push_content_idempotency`）。`response_envelope.result_fields` に `duplicate_of` の説明を追加、`inspection_order` に内容単位の冪等を追加（正本の検査の後、名前衝突の前）。**setup の登録エントリ 1 件の title を変更**（4 章の未決参照）。`conformance_version` → 1.7.0 |
| `front.levels.golden.json` | **9 件追加**（新しいグループ `deleted`）。**setup に 6 エントリ追加**（ドメイン `deleted`、マイルストーン `dm1`（deleted: true）／`dm2`（印なし）、チケット `LEVELS-0011`／`LEVELS-0012`、`full_open` の規則）。`conformance_version` → 1.7.0 |
| `entries.canonical.json` | **1 件追加**（`entry.milestone.deleted`）。`conformance_version` → 1.7.0 |
| `pull.golden.json` / `queue.golden.json` / `dequeue.golden.json` / `lease.golden.json` / `rules.cases.json` / `front.golden.json` | `conformance_version` → 1.7.0 と `decided_items` のみ（**ケースもアサーションも 1 文字も変えていない**） |
| `manifest.json` | `conformance_version` → 1.7.0。全 9 ファイルの sha256 を再計算。件数を更新（`push.golden` 23→32、`front.levels.golden` 47→56、`entries.canonical` 32→33） |

### 1.2 参照タワーとハーネス（`tests/conformance/ConformanceHarness/`）

| ファイル | 変更 |
|---|---|
| `Infrastructure/StubTower.cs` | **内容単位の冪等**（同一性キーの導出＋content hash の照合。検査順 1 → 2 → 3 → 4 → 5 → **3'** → 6 → 7）、**deleted マイルストーンの射影**（カード・一覧・集計・未割当の節・ページの除外）、`LedgerIdentity.BoolOf()`（boolean の解決）、欠陥 `content` と `deleted` の追加 |
| `Presentation/Program.cs` | 欠陥行列に `content` と `deleted` を追加（`--verify-harness` が 15 欠陥を検出する） |

### 1.3 仕様文書（`docs/tower/`）

| ファイル | 変更 |
|---|---|
| `TOWER_spec.md` | 2.1（`deleted` の位置づけ、sha256 = content hash の明記）、2.3（内容単位の冪等・同一性キー表・同一性の集約・削除）、3.3（検査順に内容単位の冪等、応答の `duplicate_of`）、9.1（deleted は配下チケットごと隠す・可視性とは別系統） |
| `TOWER_domain_design.md` | 2.2（milestone payload の `deleted`）、4.2（検査順に内容単位の冪等） |
| `conformance.md` | 3.2（新演算子は不要の明記）、**7.12 新設**（decided item 4 件）、第8章に 1.7.0 の改訂履歴、第9章に指示書・作業報告・設計の参照 |

### 1.4 検証用コード（`tools/`）

| ファイル | 変更 |
|---|---|
| `tools/add_tower9_republish_fixture_cases.py` | **新規**。新ケース・setup・正規形サンプルの追加と、正規形 digest の算出（`tools/` の既存の慣習に従う） |
| `tools/bump_conformance_fixture_version.py` | decided item 4 件（`tower-push-content-idempotency-v1` / `tower-push-identity-key-v1` / `tower-front-milestone-deleted-v1` / `tower-milestone-deleted-mark-v1`）を `DECISIONS` に追加 |

---

## 2. ケース件数

| フィクスチャ | 1.6.4 | 1.7.0 | 増減 |
|---|---|---|---|
| `push.golden` | 23 | **32** | +9（`push_content_idempotency` 群） |
| `front.levels.golden` | 47 | **56** | +9（`deleted` 群） |
| `entries.canonical` | 32 | **33** | +1（`entry.milestone.deleted`） |
| `pull.golden` | 8 | 8 | 0 |
| `queue.golden` | 7 | 7 | 0 |
| `dequeue.golden` | 8 | 8 | 0 |
| `rules.cases` | 24 | 24 | 0 |
| `lease.golden` | 11 | 11 | 0 |
| `front.golden` | 22 | 22 | 0 |
| 合計 | 182 | **201** | +19 |

### 2.1 追加した push ケース（グループ `push_content_idempotency`、シーケンス `push_content_idempotency`）

| case_id | 固定すること |
|---|---|
| `push.content_idempotency.the_same_ticket_content_is_taken_once` | 1 回目の push は `accepted`、`watermark_assigned` |
| `push.content_idempotency.the_same_ticket_content_again_is_a_duplicate` | 別 id・同じ kind・同じ `ticket_id`・同じ payload → `duplicate`、`duplicate_of` = 1 回目のエントリ id、`watermark` = 1 回目の watermark（`previous_head` 照合）、head は動かない、`$.results` の長さは 1 |
| `push.content_idempotency.the_same_milestone_content_again_is_a_duplicate` | 同一バッチでマイルストーンを 2 回 → 1 回目 `accepted`、2 回目 `duplicate`（`duplicate_of` = `$.results[0].id`、`watermark` = `$.results[0].watermark`） |
| `push.content_idempotency.a_changed_ticket_content_is_accepted_as_history` | 同一 `ticket_id`・内容変更 → `accepted`、head は増える |
| `push.content_idempotency.a_changed_ticket_content_keeps_the_identity_once` | さらに変えた内容 → `accepted`（同一性が 1 つのままのことはフロント側の `identities` 群が固定する） |
| `push.content_idempotency.a_different_ticket_with_the_same_payload_is_accepted` | **別 `ticket_id`**・同じ payload（同じ content hash）→ `accepted`（同一性キーが違えば重複ではない） |
| `push.content_idempotency.a_different_milestone_slug_with_the_same_payload_is_accepted` | 別 slug のマイルストーン → `accepted` |
| `push.content_idempotency.the_content_idempotency_is_checked_after_the_scope` | 同一内容だがスコープ外 → `rejected` / `out_of_scope`（`duplicate` ではない。同一性鍵の存在を漏らさない） |
| `push.content_idempotency.the_content_idempotency_is_checked_after_the_hash` | 宣言 sha256 が既存内容の digest で payload は別 → `rejected` / `hash_mismatch`（同一性照合より前） |

### 2.2 追加した front.levels ケース（グループ `deleted`）

| case_id | 固定すること |
|---|---|
| `front.levels.deleted.the_deleted_milestone_is_not_listed` | `$.milestones` に `dm1` が無い。`dm2` は有る（要素数 1） |
| `front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_listed` | `$.items` に `LEVELS-0011` が無い。`LEVELS-0012` は有る |
| `front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_counted` | `$.totals.total` = 1（削除されたマイルストーンの配下は数えない） |
| `front.levels.deleted.the_ticket_page_is_not_found` | 配下チケットの直接 URL → 404 |
| `front.levels.deleted.the_deleted_milestone_page_is_not_found` | deleted マイルストーンのページ → 404 |
| `front.levels.deleted.the_undeleted_milestone_is_listed` | 対照。`dm2` のカード・チケット・集計は出ている |
| `front.levels.deleted.the_deletion_is_reversible` | 後続エントリで **`deleted: false` を明示** → カード・一覧・集計・ページが戻る |
| `front.levels.deleted.a_milestone_without_the_mark_is_not_deleted` | `deleted` キーの無いマイルストーンは削除されていない（後方互換）。ページは 200 |
| `front.levels.deleted.the_deletion_hides_the_tickets_for_the_authenticated_viewer_too` | 認証済みでも隠れる（deleted は可視性とは別系統）。404 |

### 2.3 追加した正規形サンプル

| case_id | 内容 |
|---|---|
| `entry.milestone.deleted` | `deleted: true` を持つ `milestone` の payload の正規形と sha256 |

---

## 3. 実行結果

### 3.1 フィクスチャの自己検査（タワー不要）

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --self-test
conformance: 456/456 passed, 0 failed (target self-test)
```

**456 件全件通過**（manifest の digest、正規形、アサーションの妥当性を含む。1.6.4 の時は 389 件）。

### 3.2 参照タワーでの適合実行

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --stub
conformance: 168/168 passed, 0 failed (target http://127.0.0.1:62357/)
```

**168 件全件通過**（201 件のフィクスチャケースのうち、参照タワーが直接つかむ 168 件が実行される）。

### 3.3 ハーネス自体の検証（欠陥行列）

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
defect none        : all cases pass
defect idempotency : detected
defect hash        : detected
defect scope       : detected
defect authority   : detected
defect content     : detected
defect name        : detected
defect version     : detected
defect visibility  : detected
defect lease       : detected
defect epoch       : detected
defect extend      : detected
defect addressing  : detected
defect front       : detected
defect routing     : detected
defect deleted     : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

**15 欠陥すべて検出**。今回追加した `content`（内容単位の冪等を無視するタワー）と `deleted`（削除を無視するフロント）は、**それぞれ新グループのケースだけを失敗させる**ことを確認した:

- `--defect content` → `push.content_idempotency.the_same_ticket_content_again_is_a_duplicate` などが失敗
- `--defect deleted` → `front.levels.deleted.*` の 6 件が失敗

### 3.4 既存ケースの意味が変わっていないことの確認

既存ケースの JSON オブジェクトを **HEAD 版と 1 文字ずつ**突き合わせた（`git show HEAD:<file>` と比較）:

| ファイル | 既存ケース | 既存 setup エントリ |
|---|---|---|
| `push.golden.json` | 23 件すべて**一致**（差分 0） | 13 件のうち **1 件だけ変更**（4 章の未決参照） |
| `front.levels.golden.json` | 47 件すべて**一致** | 42 件すべて**一致**（6 件は**追加**） |
| `entries.canonical.json` | 32 件すべて**一致** | — |
| 他 6 ファイル | 全て**一致**（`conformance_version` と `decided_items` のみ差分） | — |

### 3.5 補助の確認

- `php tools/render_front_sample.php`（`front.golden.json` の setup を読む道具）が従来どおり動作することを確認した。
- 製品実装（`src/TowerPhp`・`src/Tower`）は**変更していない**。既存の C#／PHP スイートはこのチケットの対象外（別チケット）。

---

## 4. 未決・注意（設計に無い判断）

### 4.1 設計の前提の訂正: `push.golden.json` の setup の 1 件（**要レビュー**）

**これが本チケットで唯一「既存ファイルの変更」であり、指示書の「既存ファイルの差分は追加と版上げのみ」に対する逸脱である。事情を記す。**

- 設計 第3章 3.2 は「**既存ケースはいずれも新しい検査に引っかからない**」と述べているが、**1 件だけ当たっていた**。
- `push.golden.json` の setup は**チケット `TOWER-0001` を `push.accept.batch_mixed` が publish する payload と同一の payload で登録していた**。内容単位の冪等（検査 3'）が入ると、そのケースは `accepted` ではなく `duplicate` を返し、**既存ケースの意味が変わる**（`$.results[0].status` のアサーションが落ちる）。
- 比較の集合は**台帳全体**（設計 第10章 D-8「窓は全履歴」）なので、setup のエントリを**除外**する仕組みは**仕様上あり得ない**。同一性キー（`ticket_id`）・content hash・kind・actor・created_at のどれで setups のエントリと区別しても、新グループの「2 回目を duplicate」ケースまで区別できなくなる。
- 採った処置: **物差し（フィクスチャ）側を直した**（conformance.md 5.1「仕様が正しいときはフィクスチャを直す」の順序）。setup の**登録エントリ**の title を `Implement the pull endpoint (registered)` にし、sha256 を再計算した。**既存ケース・既存シーケンスは 1 文字も変えていない**（`push.accept.batch_mixed` は 2 件とも `accepted` のまま）。**setup の他の部分（チケット `TOWER-0001` の存在と版 1）は変わらない**ので、状態遷移系の既存ケース（`push.accept.expected_version_match` など）も影響を受けない。
- **代替案（採らなかったもの）と理由**:
  - **(a) 既存のケースのアサーションを書き換える** — 指示書が禁じている（既存ケースは 1 文字も変えない）。
  - **(b) setup のエントリではなく、既存のケースの payload を変える** — 同じく既存ケースの変更にあたる。
  - **(c) 比較の集合を「その同一性の最新エントリ」に狭める**（設計 D-8 の「全履歴」と食い違い、内容 A → B → A の再 publish が重複として潰れない穴が残る）— **設計が正本**であり、PHP／C# の実装チケット（TOWER-9-REPUBLISH-PHP／-CS）が設計に従って実装すればフィクスチャが通らない。**規則そのものは動かさない**方を選んだ。
  - **(d) 新しいフィクスチャファイル（別リポジトリ）を作る** — 規則は全球台帳に効くので、setup と既存ケースの衝突は解決しない。
- 次のチケット（TOWER-9-REPUBLISH-PHP／-CS）へ: **規則は設計どおり（台帳全体と比較）でよい**。フィクスチャ側の衝突は 4.1 の処置で解消済みなので、**実装側は追加の配慮を要しない**。
- 再現手順: `tools/add_tower9_republish_fixture_cases.py` の `fix_setup_collision()`。

### 4.2 `front.levels` の `deleted` グループ: 順序と 2 つの `before`

- 設計 7.3.2 の**ケースの並び**（1→9）をそのまま採った。しかし**ケースは記録された順に同じタワーに対して走る**ため、**可逆性のケース（7）が `deleted` を解除してから**、最後のケース（9、認証済みでも隠れる）が**削除されたマイルストーン**を観測できなくなる。
- 採った処置: 最後のケースの `before` で **deleted を付け直した**エントリを push する（`deleted: true`・**別 title** なので新しいエントリとして記録される）。これにより 9 件の並びは設計どおりで、各ケースが観測する状態も設計の記述どおりになる。
- **可逆性のケースの「戻す」操作は `deleted: false` の明示**である（`deleted` を省略しただけの再公表では戻らない）。7.12 節と仕様 2.3・9.1 にこの形を明記した。

### 4.3 `deleted` の型違反（文字列 `"true"` など）

- 設計 第10章 D-3 は「型違反は `invalid_entry` で却下か、false として扱うか」を**未決**とし、**フィクスチャでは固定していない**。本チケットも**固定していない**。
- 参照タワーの `LedgerIdentity.BoolOf()` は **boolean だけ**を有効とし、boolean 以外の型は **false** として扱う（安全側）。**これは実装の粒度**であり、仕様の一部ではない。

### 4.4 同一性キーの内部書式

- 設計 第10章 D-6 のとおり、**同一性キーの区切りやエスケープは仕様化していない**。参照タワーは `domain_id + "\0" + slug`（マイルストーン）と `kind + "\0" + 値`（その他）を使っており、**応答には露出しない**。C# と PHP が同じ結果を出すことだけが要求される。

### 4.5 `front.levels` の setup に追加したドメイン `deleted` の位置づけ

- 新ドメイン `deleted` は `full_open`（一覧と集計が出る）。**削除された対象は `full_open` のドメインの中**にあるので、**そのドメイン自身のページは残る**（親が消えるわけではない）。ケース `the_undeleted_milestone_is_listed` と `the_deletion_is_reversible` がこれを固定する。

### 4.6 参考（決まっていないが記録しておくもの）

- 設計 第10章 D-1（冪等化の対象 kind を `domain`／`milestone`／`ticket` の 3 つに限定）は本チケットで**そのまま採用**した。他 kind は「キーなし（毎回新規）」として扱う。
- 設計 第12章の索引（`entries` の `(repository, kind, domain_id, ticket_id, sha256)`）は**実装チケットの作業**であり、本チケットでは入れていない。

---

## 5. 確認相手への引き継ぎ

| 相手 | 引き継ぐもの |
|---|---|
| **TOWER-9-REPUBLISH-PHP** | フィクスチャ 1.7.0（push 32 件・全 201 件）。規則は設計どおり。**`duplicate_of` は内容単位の重複にだけ付け、id 単位の冪等には付けない**。検査順は 1 → 2 → 3 → 4 → 5 → **3'** → 6 → 7。比較の集合は**台帳全体**（D-8）。4.1 の衝突はフィクスチャ側で解消済み |
| **TOWER-9-DELETED-PHP** | `front.levels` の `deleted` 群 9 件。`deleted` の解決は**その欄を持つ最新のエントリ**、欠落は false。配下チケットごとの非表示（カード・一覧・集計・未割当・ページ 404）。認証済みでも隠れる。`deleted: false` の明示で戻る |
| **TOWER-9-REPUBLISH-CS** | 同じフィクスチャ。PHP 側と**同じ意味**で実装すること |
| **TOWER-9-SPEC**（次チケット） | 仕様文書の更新は本チケットで**済んでいる**（`TOWER_spec.md` 2.1／2.3／3.3／9.1、`TOWER_domain_design.md` 2.2／4.2、`conformance.md` 3.2／7.12／8／9）。設計 第8章の指示どおり |

---

以上。
