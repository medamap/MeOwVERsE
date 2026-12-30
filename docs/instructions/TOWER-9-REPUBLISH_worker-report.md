# TOWER-9-REPUBLISH ワーカー報告

対象: **設計のみ**。成果物は **`docs/tower/TOWER-9-REPUBLISH_design.md`** の 1 ファイル。
**実装コードは 1 行も変更していない**（`src/` にも `tests/` にも触っていない）。**commit も push もしていない**。

---

## 1. 読んだもの

### 1.1 指示と正本

| ファイル | 読んだところ |
|---|---|
X（21 行）、方針決定（13〜17 行）、設計で決めること 4 項（19〜24 行）、追加の論点（26〜33 行）、受け入れのスケッチ（36〜39 行） |
| `docs/tower/TOWER_spec.md` | 全 481 行。特に **第2章 2.1**（共通フィールド・sha256 が同一性の根拠）、**2.2**（kind の一覧）、**2.3**（冪等性と追記型の規則）、**第3章 3.3**（Push の検査順）、**3.6**（expected-version）、**第4章 4.1**（正本規則）、**第9章 9.1**（公開射影）、**9.2**（URL 構造）、**9.3**（可視性ルール）、**第13章**（未決事項 20 項目） |
| `docs/tower/TOWER_domain_design.md` | 第2章 2.1〜2.3（エントリ表現・ドメイン帰属）、第3章 3.1〜3.4（URL ルーティング・名前衝突）、**第4章 4.1〜4.3**（Pull/Push の受理規則）、第9章 9.1〜9.3（二重実装の作法）、第10章 |
| `docs/tower/conformance.md` | 全 528 行。特に **第2章**（フィクスチャが language independent であること・相対値・1 ファイル 1 台帳）、**3.1**（正規形 `tower-canonical-json-v1`）、**3.1.1**（ファイルは 1 つ 1 台帳）、**3.2/3.3**（演算子）、**第5章**（版管理規則 5.1〜5.4）、**第6章**（二重実装の運用）、**第7章 7.1〜7.11**（決定済みの decided items とその書き方）、**第8章**（改訂履歴の書式） |

### 1.2 実装（PHP タワー）

| ファイル | 見るもの |
|---|---|
| `src/TowerPhp/Application/Push/PushService.php` | **検査順そのもの**。`inspect()` の 1 認証 → 2 id の重複 → 3 sha256 → 4 スコープ → 5 正本 →（名前衝突・凍結）→ 6 状態遷移。`findById()` による**エントリ単位の冪等**が 109〜119 行。**新しい検査の差し込み位置の判断の土台** |
| `src/TowerPhp/Application/Push/PushResult.php` | 応答の形。`STATUS_ACCEPTED` / `STATUS_DUPLICATE` / `STATUS_REJECTED` の 3 値。`toWire()` の項目（id・status・sha256・watermark・reason・detail・authority_repository・expected_version・current_version）。**`duplicate_of` の追加位置** |
| `src/TowerPhp/Domain/Entries/Entry.php` | エントリの形。`malformation()`、`expectedVersion()`、`claimEpoch()`、`declaredSlug()`／`declaredDomainId()`。**同一性キーの導出元**（payload の `domain_id`／`slug` と wire の `ticket_id`） |
| `src/TowerPhp/Domain/Entries/CanonicalJson.php` | `tower-canonical-json-v1` の実装。`FORM_ID`、メンバのバイト比較ソート、最小エスケープ、整数のみ。**content hash をそのまま使う根拠** |
| `src/TowerPhp/Domain/Entries/EntryKind.php` | 15 kind の一覧。`ticketDependent()`／`stateTransition()` |
| `src/TowerPhp/Domain/Entries/RejectionReason.php` | 12 の理由コード。**新しい検査が `hash_mismatch` と `out_of_scope` の**どちら**の**間に**入るかの判断材料** |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | 読み取り面の約束。`milestoneIdentities()`（同一性 = `domain_id`＋`slug`）、`ticketIdentities()`（同一性 = `ticket_id`）、`milestoneOfTicket()`（**現在の**束縛 = **.milestone を持つ最新の**エントリ）、`stateOfTicket()`／`instructionOfTicket()`（**持ち回るフィールド**の読み方）、`entriesOfTicket()` |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `findById()`、`append()`（トランザクション内で watermark を採番）、`milestoneIdentities()`（`domain_id . "\0" . slug` を鍵にする）、`ticketIdentities()` |
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | スキーマ。`entries` 表の主キー `(repository, id)`、索引 `entries_by_watermark`。**同一性索引の要否**の判断材料** |
| `src/TowerPhp/Application/Front/ProjectionService.php` | 射影の全体。`milestones()`／`items()`／`totals()`／`unassigned()` が**すべて `*Identities()` を読む**こと（= MCT-0035 の畳み込み）、`ticketProjection()` の 404 経路、`instructionOf()` の門、**「公開されないノードは 404（403 ではない）」**という既存の規則 |
| `src/TowerPhp/Domain/Front/FrontResolver.php` | URL 解決。貪欲解決、sigil 形式、`!{number}` のルートアドレス、**404 の出し分け** |
| `src/TowerPhp/Domain/Repositories/LedgerIdentity.php` | 畳み込みの実体。`textOf()`（** newest が勝つ・欄を持たないエントリは欄を消さない**）、`labels()`、`createdAt()`（**最古**）、`watermark()`（**最新**）。**`deleted` を boolean で読む改造の予備地** |
| `src/Tower/Domain/Entries/CanonicalJson.cs` ほか | **C# 側**。`src/Tower/Application/Push/PushService.cs` は PHP 版と**同じ検査順**（91〜102 行の id 重複判定）。**C# 側の追従作業の実況** |

### 1.3 適合フィクスチャ

| ファイル | 見るもの |
|---|---|
| `tests/conformance/v1/push.golden.json` | 23 ケース。`decided_items`（5 項目）、`rejection_reasons`（12 項目）、`assertion_operators`（17 演算子）、`inspection_order`、`sequence` の仕組み。**`push.idempotent.resend`**（既存の冪等ケース——壊してはいけない）、**`push.reject.id_conflict`**、`push.reject.hash_mismatch`、`push.reject.expected_version_mismatch` |
| `tests/conformance/v1/front.levels.golden.json` | 47 ケース。`identities` 群 8 件（MCT-0035 の畳み込みの固定）、`unassigned` 群 8 件（TOWER-8-UNASSIGNED）、`text` 群 5 件。**`before` ブロックで push してから観測する**書式（reversible のケースの書き方の見本） |
| `tests/conformance/v1/entries.canonical.json` | 32 ケース。`canonical_payload` と `sha256` の記録の書式。**`deleted` の正規形サンプルの追加先** |
| `tests/conformance/v1/manifest.json` | `conformance_version: 1.6.4`、ファイルごとの sha256 と**件数**。**版上げと digest 再計算の手順** |
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | 参照タワー。`HandlePush()` は**入口の id** で重複判定（204 行）、`TicketIdentities()` / `MilestoneIdentities()` / `InstructionOf()`。**参照タワーの追随作業** |

### 1.4 周辺

- `docs/instructions/TOWER-7-DISCLOSURE-3_worker-report.md` — **本番の形**（再公表された `ticket` のエントリが `instruction` を運ぶ）と **`kk tower hold ticket`** の書き方。
- `docs/instructions/TOWER-7-DISCLOSURE-4_worker-report.md` — **本番 872 エントリ / 836 チケットエントリ / 413 チケット / 33 マイルストーンエントリ / 16 マイルストーン**の実測。
- `src/KittenKitten/Tower/Application/TowerClientService.cs` — クライアント側の push（`accepted` か `duplicate` で保持を解放、却下は保持に残す）。**クライアント側で判定しなくてよいことの根拠**。
- `src/Cli/Program.cs` の `tower hold` / `tower push` / `tower pull` / `tower state` — kk の publish 経路（**汎用の kind + payload**）。
- `docs/tower/TOWER-M2_design.md` の該当箇所、`docs/tower/deploy-sakura.md` の該当箇所（**本番 DB とバックアップの所在**）。
- `git log` / `git status`（**作業ツリーに残した変更はこの 2 ファイルだけ**）。

---

## 2. 決めたこと（要約。理由は設計書にある）

| # | 決定 | 理由の要旨 |
|---|---|---|
| 1 | **判定はタワーの push 受理側**（`PushService::inspect()`）。クライアント側は判定しない | クライアントのローカル状態はタワーと**一致しない**ので保証にならない。指示書 21 行が明示 |
| 2 | **「同一」= kind ＋ 同一性キー ＋ 正規化 content hash** の 3 つ組 | 指示書 21 行の指定をそのまま 3 成分に分解。1 つでも違えば別物 |
| 3 | **content hash は既存のまま** `tower-canonical-json-v1` の sha256 | 既に C#／PHP／参照タワーの 3 実装が同じ digest を出している。**新しいハッシュ定義は作らない** |
| 4 | **同一性キーは kind ごとに明示的に定義**。`milestone` = `domain_id`＋`slug`、`ticket` = `ticket_id`、`domain` = `domain_id` | **フロントの畳み込み（MCT-0035）と同一の同一性**を使う。「一致する同一性」の方が、数量・ページ・集約が**すべて**同じ 1 件になる |
| 5 | **新検査は検査 3（sha256 照合）の直後**、検査 4（スコープ）**より前** | hash 不一致は内容比較より前（比較できない）。スコープ外を「重複」と答えると**同一性鍵を漏らす** |
| 6 | **同一内容の再 publish は `status: "duplicate"` を返す**。`watermark` は一致した既存エントリのもの、**`duplicate_of` を新設**。**head watermark は動かない**。**新しい status 値は作らない** | 既存の `push.idempotent.resend` の意味を壊さない形。`duplicate_of` が**どの既存エントリに畳み込まれたか**を**応答に現す**ため |
| 7 | **内容が変わった再 publish は新しいエントリとして受理**（履歴に積む） | boss 決定（指示書 16 行）。**同一性の現在状態は常に 1 つ**であることを基本仕様 2.3 に**明文化**する（規則自体は変えない。**MCT-0035 が既に実装済み**） |
| 8 | **「1 同一性 1 エントリへ組み替え」は採らない**。trade-off を明示 | 台帳の**監査証跡**（誰が・いつ・何を）が**失われる**。画面の重複は**読み取り側の集約**で**既に解けている**。組み替えは**レプリカとの整合**も**追記型の差分バックアップ**も壊す |
| 9 | **deleted は payload 直下の boolean**、**欠落は false**（後方互換）。根拠は CSCP publish 側の `MewMew/tower-milestone-deleted.json` | 指示書 31 行の CSCP 側合意。**kk の closed 状態そのものは根拠にしない**（M1〜M5 は歴史として残す）。**指定集合は CSCP 側が持ち、タワーは印の有無だけを見る** |
| 10 | **deleted なマイルストーンは配下チケットごと隠す**（カード・一覧・集計・チケットページすべて）。**チケットページは 404**。**認証済みでも隠れる** | 指示書 32 行。**「親だけ消して子が浮く形は不整合」**。404 は既存の「公開されないノードは 403 ではなく 404」という規則に**揃える** |
| 11 | **削除は物理削除ではない**。`deleted` は**状態**として追記で表し、**最新勝ち**で読む | 指示書 33 行。**可逆**（新しいエントリで戻せる）。**同一性集約の既存規則**で読める |
| 12 | **戻すのは `deleted: false` を明示すること**。`deleted` を省略しただけの再公表では戻らない | 「欄を持たないエントリは欄を消さない」（MCT-0035）から**自然に**導かれる。**CSCP 側に伝達が必要** |
| 13 | **フィクスチャは 1.6.4 → 1.7.0（MINOR）** | 新しい decided item 4 個 ＋ **`duplicate` 応答の形の追加** ＋ 新しい payload の意味。**既存ケースの意味は変えない**ので MAJOR ではない |
| 14 | **新しい decided item 4 個**: `tower-push-content-idempotency-v1` / `tower-push-identity-key-v1` / `tower-front-milestone-deleted-v1` / `tower-milestone-deleted-mark-v1` | 既存の 7.1〜7.11 と同じ形（ID・項目・決定・根拠・対応する仕様の節）で conformance.md 7.12 に**記す** |
| 15 | **新ケースは push 9 件・front 9 件・正規形 1 件**。**新しいアサーション演算子は要らない** | 既存の `equals`／`present`／`absent`／`array_length`／`watermark_*`／`array_contains_*`／`array_excludes_*` で**足りる** |
| 16 | **仕様変更**: `TOWER_spec.md`（2.1 / 2.3 / 3.3 / 9.1）、`TOWER_domain_design.md`（2.2 / 4.2）、`conformance.md`（3.2 / 7.12 新設 / 8 改訂履歴） | **規則の追加**であって**互換を壊す変更ではない** |
| 17 | **C# タワーの追従は別チケット**（`TOWER-9-REPUBLISH-CS`） | ドメイン設計 9.2 の二重実装の作法（**C# が基準**だが、**片方だけ通るなら**仕様か実装かフィクスチャのどれかが誤っている、として**疑い直す**）。**本チケットは PHP 側** |
| 18 | **既存本番台帳（872 エントリ）は消さない。移行不要** | 読み取り側は**同一性集約済み**（MCT-0035）。消すと**監査証跡**と**レプリカとの整合**が壊れる。**今後の蓄積**は**今回の冪等で止まる** |
| 19 | **実装チケット分解案 6 件**（PHP 冪等 / PHP deleted / C# 追従 / フィクスチャ / 仕様 / CSCP 側 publish） | 設計書第12章 |

---

## 3. 残した未決（11 件。各々に推奨を付した）

| ID | 未決 | 推奨 |
|---|---|---|
| D-1 | 冪等化する kind の範囲 | **`domain`／`milestone`／`ticket` の 3 つに絞る**。他 kind の同一性キーは表に書いておくが実装・フィクスチャの対象にしない |
| D-2 | 「戻す」操作の形 | **`deleted: false` を明示**する形に**確定**し、**CSCP 側に伝達**する |
| D-3 | `deleted` の型違反の扱い | **`invalid_entry` で却下**（原因を追える） |
| D-4 | id 単位の冪等にも `duplicate_of` を付けるか | **付けない**（区別は `duplicate_of` の有無） |
| D-5 | 冪等な push の HTTP 応答 | **現状維持**（両方 200） |
| D-6 | 同一性キーの内部書式 | **仕様化しない**（C# と PHP が同じ結果を出すことだけを要求） |
| D-7 | kk クライアント側の補助 | **任意**。**保証ではない**ので**仕様には入れない**。実装スコープにも**含めない** |
| D-8 | 冪等判定の比較窓 | **全履歴**（SQLite の索引で足りる）。「直近 N 件だけ」は**誤り** |
| D-9 | deleted マイルストーンの URL | **404**（存在を教えない） |
| D-10 | チケットにも `deleted` 印が要るか | **今回不要**（対象はマイルストーンのみ）。将来必要になったら**同じ規則**で |
| D-11 | content hash を応答にさらに載せるか | **増やさない**（既存の `sha256` が既に公開している） |

---

## 4. 実装しなかったこと（指示どおり）

- **実装コードは一切変更していない**（`src/`・`tests/` とも無変更）。
- **フィクスチャは作っていない**（`tests/conformance/v1/` は無変更）。設計書第7章に**計画**として書いた。
- **仕様文書も書き換えていない**（`docs/tower/TOWER_spec.md`・`conformance.md`・`TOWER_domain_design.md` は無変更）。変更の**内容は**設計書第8章に書いた。
- **commit も push も merge もしていない**。作業ツリーに残したのは**この報告と設計書の 2 ファイルだけ**。

---

## 5. 注意（作業者への申し送り）

1. **「戻す」は `deleted: false` の明示**である。`deleted` を**省略**した再公表では**削除は解けない**（MCT-0035 の「欄を持たないエントリは欄を消さない」から導かれる）。**CSCP 側の publish 実装（`MewMew/tower-milestone-deleted.json` を根拠に `deleted: false` を載せる）**が**この可逆性の実装**になる。**CSCP 側への伝達が必要**。
2. **`duplicate_of` を**、**id 単位の冪等にも**付けるかは**付けない**方針だが、**既存 `push.idempotent.resend` ケースの `duplicate_of` の有無**を**フィクスチャ側で明確にする**（無いこと）のがよい。
3. **`StubTower`（参照タワー）を先に直す**こと（ドメイン設計 9.2 の順序）。`HandlePush()` は**入口の id** で重複判定している（`StubTower.cs:204`）ので、**内容単位の冪等**を**実装**しないと**新ケースが**通らない。**参照タワーは「正しい実装」の参照**なので、**実装の写し**にしてはならない。
4. **フィクスチャは `front.levels.golden.json` に setup を足す**が、3.1.1 の分離原則（1 ファイル 1 台帳）は**抵触しない**（あの原則が問題にしているのは**dequeue／queue の候補の並び**で、`front.levels` は候補を持たない）。**ただし**、**既存ドメインと新規ドメインは独立**であることに注意。
5. **新しい索引**が**要る**かもしれない（`entries` の `(repository, kind, domain_id, ticket_id, sha256)`）。これは**インデックス追加のみ**で、**データ変換は不要**。**本番 DB への適用手順**は `docs/tower/deploy-sakura.md` に**追記**が要る（**移行**ではない）。

---

## 6. 追記（2026-12-16・監査指摘 3 件の是正）

設計書 `docs/tower/TOWER-9-REPUBLISH_design.md` に**監査の指摘 3 件**があった。**他の決定は変えず**、**矛盾していた記述だけ**を是正した。**実装コード・フィクスチャ・仕様文書は依然として無変更**（**commit も push も merge もしていない**）。

| # | 指摘 | 是正 | 主な該当箇所 |
|---|---|---|---|
| 1 | **検査順の意味の矛盾**。第3章 3.2 の図・第8章 8.1・第8章 8.3・第14章 2 は**検査 3' をスコープ検査の前**に置いていたが、**3.2 の理由づけ**と**フィクスチャ `the_content_idempotency_is_checked_after_the_scope`** は「スコープの後」**を述べていた | **検査 3' は 4（スコープ検査）・5（正本検査）の後、6（名前衝突・凍結）・7（状態遷移）の前**に置く。**同一性照合は回答が漏洩しない検査の後**でなければならない（スコープ外の push に「重複」と答えると**同一性鍵を持つ既存エントリの存在が漏れる**）。**対象 kind（domain/milestone/ticket）は状態遷移 kind ではないのでこの位置は安全** | 第3章 3.2（図・理由づけ）、第7章 7.3.1（検査順固定の説明）、第8章 8.1、第8章 8.3、第14章 2 |
| 2 | **deleted マークの可逆性の意味の矛盾**。第9章 9.2 と D-2 は「戻すには `deleted: false` の**明示**が必要。省略だけでは戻らない」と述べていたが、**フィクスチャ `front.levels.deleted.the_deletion_is_reversible`** は「`deleted` を**落として**再 publish」**と記しており真逆**であった | **戻す操作は `deleted: false` の明示**に統一。**第7章 7.3.2** のケースを**後続エントリで `deleted: false` を載せる**形へ書き換え、**第7章 7.2** の decided item `tower-front-milestone-deleted-v1` の文言を**「deleted が外れれば」から明示 false の形**へ | 第7章 7.3.2、第7章 7.2 |
| 3 | **本番台帳の数の陳腐化**。第11章 11.1 は**「872 エントリ / 413 チケット」**を**現在**の状態として記していたが、**これは 2026-12-16 のリセット前**の状態**であった | **現在の本番台帳は 570 エントリ / 547 の異なるチケット / 19 マイルストーン**（2026-12-16 実測）。**872 エントリという状態は「リセット前」の歴史例**として示す。**結論（移行不要・過去は消さない）は変えない** | 第11章 11.1、11.2、11.3、第1章、第5章 5.1、第6章 6.3、第14章 9 |

**フィクスチャの `the_content_idempotency_is_checked_after_the_scope` は変更していない**——**すでに裁定（スコープの後）と一致していた**ため。

**注意（実装チケットへ）**: 検査 3' の**位置**は「**4 と 5 の後、6 と 7 の前**」である。番号「3'」は**意味上の順序ではなく識別用のラベル**として使う（**意味上の順序は 1 → 2 → 3 → 4 → 5 → 3' → 6 → 7**）。**基本仕様 3.3・companion 4.2・`conformance.md` の検査順序の記述**も**この順に更新**すること（第8章）。

---

以上。
