# TOWER-11-DISCLOSURE-STAGES ワーカー報告

対象: **設計のみ**。成果物は **`docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md`** の 1 ファイル（869 行）。
**製品コード（`src/`）も適合フィクスチャ（`tests/conformance/`）も 1 行も変更していない**（`git status` で確認済み。作業ツリーに残したのは本報告書と設計書の 2 ファイルのみ）。**commit も push も merge もしていない**。

---

## 1. 読んだもの

### 1.1 指示と正本

| ファイル | 読んだところ |
|---|---|
| `docs/instructions/TOWER-11-DISCLOSURE-STAGES_instruction.md` | 全 30 行。背景（5〜10 行）、設計で決めること 6 項（13〜19 行）、成果物と完了条件（21〜24 行）、作業規則（26〜30 行） |
| `docs/tower/TOWER_spec.md` | **第2章 2.1／2.3**、**第3章 3.3／3.7**、**第4章 4.1／4.2**、**第5章 5.5**、**第9章 9.1／9.2／9.3／9.5**、**第13章** |
| `docs/tower/TOWER_domain_design.md` | 第2章（エントリ表現・帰属）、第4章（Push の受理規則）、第5章（フロント）、第9章 9.1〜9.3（二重実装の作法） |
| `docs/tower/TOWER-M2_design.md` | 全 860 行。特に **第2章**（初期化）、**第3章 3.3〜3.6**（利用者登録 API・ロール・権限表・エラー code）、**第4章**（名前空間）、**第5章 5.2／5.5**（利用者プロファイルの項目）、**第7章**（画面）、**第8章**（セキュリティ）、**第9章**（実装のチケット分解）、**第10章**（未決） |
| `docs/tower/TOWER-9-REPUBLISH_design.md` | 全 640 行。**粒度**の**見本**（章立て・表・未決の書き方・起票案の書き方） |
| `docs/tower/conformance.md` | 全 583 行。特に **第2章**（フィクスチャの独立性）、**3.1／3.2**（正規形・演算子）、**第5章 5.1〜5.4**（版管理規則）、**第6章**（二重実装）、**第7章 7.1〜7.13**（decided items の書き方）、**第8章**（改訂履歴の書式） |
| `docs/guide/progress-viewer.md` | 13 行。**クリア率の定義**「進捗率は『完了 ÷（総数 − 中止）』で計算します」 |

### 1.2 実装（PHP タワー）

| ファイル | 見るもの |
|---|---|
| `src/TowerPhp/Domain/Visibility/DisclosureLevel.php` | 全 191 行。**5 段の階段**（`private`／`full_closed`／`progress_open`／`summary_open`／`full_open`）、`LADDER`、`anonymousCap()`（**現状 `summary_open`**）、`showsRates()` / `showsLists()` / `showsFullText()`、`cappedBy()`、旧値（`public` → `summary_open`）の互換 |
| `src/TowerPhp/Application/Front/ProjectionService.php` | 全 1420 行。`project()`、`ticketProjection()`、`nodes()`（**585〜593**）、`milestones()`（**657〜679**）、`items()`（**735〜742**）、`unassigned()`（**802**）、`totals()`（**910〜981**）、`levelOfTarget()`、`effectiveLevel()`（**1162〜1171**）、`instructionOf()` / `noteOf()` の**門**、`deletedMilestones()` |
| `src/TowerPhp/Domain/Front/Projection.php` | `toWire()`（`target.level` は**実効段階**）、`fromWire()`（キャッシュの**往復**） |
| `src/TowerPhp/Domain/Front/ProjectionItem.php` / `ProjectionMilestone.php` | `toWire()` の**形**（`instruction` / `note` は**条件付き**で**載る**） |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | `overviewSection()`（**328〜393**：率と `vitals` の枝）、`milestoneIndex()`（**405〜487**：カードと率）、`rootDomains()`（**499〜**）、`storyOf()` |
| `src/TowerPhp/Presentation/Front/FrontController.php` | `handle()`（**81〜198**）、`projectionOf()`、**`viewerKey()`（244〜252）**（キャッシュの**閲覧者キー**）、`credentialOf()` |
| `src/TowerPhp/Application/Front/CachedProjectionService.php` | `project()` の**鍵**の作り方（**42〜73**） |
| `src/TowerPhp/Infrastructure/Front/ProjectionCache.php` | `key()`（**90〜130**）。「**閲覧レベルを決める入力**を**鍵に**含める」原則と、**「匿名の viewing の鍵**は `authenticated=0`」**の記述 |
| `src/TowerPhp/Domain/Front/FrontUser.php` | 全 136 行。`ROLE_*` の体系、`ROLES` / `REGISTERABLE_ROLES`、`maySetVisibility()` / `mayAdminister()` / `isAdministrator()` |
| `src/TowerPhp/Infrastructure/Front/LocalAccount.php` / `LocalAccountStore.php` / `LocalAccountProvider.php` | `front_accounts` の**読み書き**（6 列）、`save()`（**67〜84**）、`authenticate()`（**41〜62**、**`stage` の**素通し**の**必要位置**） |
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | **228〜235**：`front_accounts` の**スキーマ**（**6 列**。`stage` の**追加位置**と **`ALTER TABLE` の必要性**） |
| `src/TowerPhp/Application/Front/UserRegistrationService.php` | 全 443 行。`register()`（**85〜141**）、`update()`（**202〜271**）、`summaryOf()`（**354〜368**）、`text()` / `textList()` の**要求メンバの読み方**、**理由 code** の持ち方 |
| `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php` | `boss`（`front-session-boss`）と `viewer` の**シード**。**ハーネスが使う固定トークン** |

### 1.3 C# タワー（`src/Tower/`）

| ファイル | 見るもの |
|---|---|
| `src/Tower/Application/Front/ProjectionService.cs` | **MCT-0028 のまま**。`Project(repository, target, bool complete)`——**`DisclosureLevel` が無い**。**開示段階**の**写しが**未実装**である**ことの**証拠** |
| `src/Tower/Domain/Front/FrontUser.cs` | `FrontUser` の**形**（`Attributes` が**ある**が**使われていない**） |

### 1.4 適合フィクスチャ（`tests/conformance/v1/`）

| ファイル | 見るもの |
|---|---|
| `manifest.json` | **`conformance_version: 1.7.1`**、9 ファイルの sha256 と**件数**（`front.levels.golden` **56**、`front.golden` **22**、`entries.canonical` 33、`push.golden` 32） |
| `front.levels.golden.json` | 全 56 ケース。`decided_items` 5 項目、**`full_closed` 群 5 件**、`summary_open` 群 2 件、`progress_open` 群 1 件、`full_open` 群 2 件、`resetting` 群 8 件、`text` 群 9 件、`identities` 群 8 件、`unassigned` 群 8 件、`legacy` 群 3 件、`deleted` 群 9 件。**`before` ブロック**（push してから観測する）の**書き方** |
| `front.golden.json` | 全 22 ケース。`routing` 群 8 件（**うち 7 件が匿名**）、`projection` 群 8 件（**全件が匿名**）、`mount` 群 1 件（**認証済み**）、`authentication` 群 4 件（**2 件が匿名**） |
| `entries.canonical.json` / `push.golden.json` / 他 | **変更が要らない**ことの**確認**（段階は**台帳のエントリ**ではない） |

### 1.5 周辺

- `docs/instructions/TOWER-7-DISCLOSURE_instruction.md`（MCT-0030）— 開示段階の**元の裁定**。
- `docs/instructions/TOWER-7-DISCLOSURE-2_instruction.md`（MCT-0031）— **同一対象は最新勝ち**。
- `docs/instructions/TOWER-10-FRONT-CACHE_instruction.md` および**ワーカー報告** — **キャッシュの鍵**の**原則**。
- `docs/instructions/TOWER-9-REPUBLISH_worker-report.md` — **報告書の粒度**の見本。
- `git log` / `git status`（**MCT-0030 / 0031 / 0033 / 0037 / 0038 / 0049** の**実装状況**の確認）。

---

## 2. 設計の要点（要約。理由と根拠は設計書にある）

| # | 決定 | 理由の要旨 |
|---|---|---|
| 1 | **匿名の上限は `full_closed`（バイタル）に置き換える**（`DisclosureLevel::anonymousCap()` の 1 行の変更） | boss 確定①③。**規則**の**変更ではなく**、**閲覧者の天井**の**変更**である |
| 2 | **規則が `full_open` でも匿名はバイタル**。**規則**＝**公開状態**、**段階**＝**誰がどこまで見るか**——**別物** | 指示書 15 行の**明示**。**合成**は**より閉じた側が勝つ** |
| 3 | **バイタル**＝ **全体チケット数・完了数・中止数・クリア率**の 4 つ。**マイルストーンは出さない**（**カードも `by_milestone` も**）。**ドメインツリーも出さない** | boss 確定①「**マイルストンは見せない**」。指示書 14 行の**問い**に**回答**（**リポジトリ名とパスは出す**／**マイルストンの件数は出さない**） |
| 4 | **クリア率 = 完了 ÷（総数 − 中止）**（**家の定義**）。**JSON の `totals.clear_rate`**（**0〜1 の実数**、**丸めない**、**分母 0 で 0.0**） | `docs/guide/progress-viewer.md` 13 行。**HTML** の**パーセンテージ**表示は**既存の式**の**まま** |
| 5 | **段階は `front_accounts` の属性**（`stage` 列、**`'1'`/`'2'`/`'3'`**、**`NULL` は段階 1**）。**M2 の利用者管理**で**管理者が**付け替える。**`invalid_stage`**（400）を**追加** | 指示書 16 行の**明示**。M2 設計 5.2 の「**既存表に列を足す**」の**作法** |
| 6 | **管理側のロール（`boss` / `top-auditor`）は**段階の**対象外**。**規則の上限**で見る | 指示書 16 行の**明示**。**規則が `full_open` が見えない**管理者が**生まなくなる** |
| 7 | **段階 1 の天井は `summary_open`**（**現状と同じ**）。**段階 2 は `progress_open`**、**段階 3 は `full_open`** | 互換（**段階 1 = 現状**）。**D-1** は **U（`progress_open`）を推奨** |
| 8 | **段階 2** は**率**まで。**一覧は出さない**（**チケットの題名と状態は見えない**）。**マイルストーン毎の率**を出すために **`by_milestone` の集約**を**段階 2 にも**載せる | 指示書 18 行の**明示**。**カード-less** |
| 9 | **`private` は段階 3 でも超えない** | 指示書 17 行。**`private` は**可視性ルール側の**別系統** |
| 10 | **本番 CSCP はデータ変更不要**。**規則 `full_open` のまま**、**コードの更新**と**段階のアカウントの登録**だけで**匿名がバイタルになる** | 第5章 5.3。**制限の場所**が**匿名側**に**移った** 것이 boss の指示の**核心** |
| 11 | **現状の `full_closed` は「バイタルのみ」ではない**（**マイルストーンのカード**と**ドメイン木**が**出る**）。**追加の切断**が要る | **測定した事実**（`milestones()` 657 行・`nodes()` 589 行／**フィクスチャ** `front.levels.full_closed.shows_the_vitals_only` が **`$.milestones` に `cm1` を含む**ことを**アサート**している） |
| 12 | **キャッシュの鍵に段階を入れる**（`FrontController::viewerKey()` に 1 行） | **段階 3 の射影が段階 1 の閲覧者に返る**事故を防ぐ（TOWER-10-FRONT-CACHE の**同じ原則**） |
| 13 | **フィクスチャは 1.7.1 → 1.8.0（MINOR）**。**期待値が変わるのは「匿名」のケースだけ** | `conformance.md` 5.2 の表。**認証済み（boss）は一切変わらない**——**boss は**段階の**対象外** |
| 14 | **PHP 先行、C# 写しは別枠**。ただし **C# には開示段階そのものが無い**ので、**「段階」だけ先に書いても通らない** | **測定した事実**：`src/Tower/` に `DisclosureLevel` / `full_closed` は**検索 0 件** |

---

## 3. 設計で**決めた** 6 項（指示書 13〜19 行）への回答

| 指示書の項目 | 回答の所在 | 摘要 |
|---|---|---|
| **1. バイタル射影の形**（14 行） | 設計 第4章 | **4.1**（HTML の**表**）／**4.2**（**JSON の正確な形**・表 4.2-1・`clear_rate` の定義）／**4.3**（段階 2）／**4.4**（段階 3 と `private`）／**4.5**（`target.level`）／**4.6**（**ドメインツリーとカードの扱い**） |
| **2. 匿名キャップの意味論**（15 行） | 設計 第5章 | **5.1**（`full_closed` へ）／**5.2**（**規則が `full_open` でも**）／**5.3**（**本番規則はデータ変更不要**）／**5.4**（`complete`） |
| **3. アカウント段階の所在と意味論**（16 行） | 設計 第3章 | **3.1**（**所在**・型・既定）／**3.2**（**ロールとの関係**）／**3.3**（**開示レベルとの対応表**）／**3.4**（**段階 2 の解釈 U**）／**3.5**（**管理 API** と `invalid_stage`）／**3.6**（**FANBOX**） |
| **4. 段階の射影への効き方**（17 行） | 設計 4.3／4.4／4.5 | **段階 2** は**率だけ**（`by_milestone` の各グループに `clear_rate`）／**段階 3** は**指示書と所感**（**自身のページ**にのみ） |
| **5. 適合フィクスチャへの影響**（18 行） | 設計 第9章 | **9.1**（版）／**9.2**（**decided items 4 個**）／**9.3**（**期待値が変わるケースの列挙 15 項目**＋ `front.golden.json` の**表**）／**9.4**（**新ケース 20 件**）／**9.5**（manifest）／**9.6**（**参照タワー**） |
| **6. 実装の分割**（19 行） | 設計 第11章・第13章 | **13.2**（**5 チケットの起票案**）／**13.3**（**C# の現状**）／**第11章**（**本番 CSCP への適用手順 11 歩**と**実測の観点 10 項目**） |

---

## 4. 未決事項（15 項目。各々に推奨を付している）

| ID | 未決 | 推奨 |
|---|---|---|
| **D-1** | **段階 2 の天井**（`progress_open` か `summary_open` か） | **`progress_open`（U）**。指示書 18 行「チケットの状態や題名は見えない」に**明示的**に反する案は採らない |
| **D-2** | **段階 2 に `by_milestone` を出してよいか** | **出す**（個数の**漏洩**は**受容**）。**D-6** と同じ論点 |
| **D-3** | **`by_milestone` の各グループに `clear_rate` を足すか** | **足す**（各グループが**自立**して**率**を持つ） |
| **D-4** | **段階 1 の天井を `summary_open` のままにしてよいか** | **よい**（**現状と同じ**。**互換**の要点） |
| **D-5** | **段階の管理を管理者だけにするか**（本人の**自己変更**を許すか） | **管理者のみ**（**新しい攻撃面**を作らない） |
| **D-6** | **`by_milestone` を段階 2 に出すと**マイルストーンの**個数**が漏れる | **(a) 出す**（「段階2＝マイルストーン毎の率まで」は**明示要求**。**「見せない」**は**匿名**についての指示） |
| **D-7** | **段階 3 で `private` を超えないことの実装の注意** | **現状のまま**（`private` 枝を**先に**評価してから**天井**を掛ける**順序**を維持） |
| **D-8** | **段階の値**を**数値**か**文字列**か | **文字列**（**列の追加**が**型**を**変えない**。**C# への写し**が**簡単**） |
| **D-9** | **段階のあるアカウントを削除**したとき**セッション**は失効するか | **失効**する（**既存**の挙動。**段階**は**セッションと同じ寿命**） |
| **D-10** | **段階 2 の HTML**（率だけのセクション）の**見た目** | **既存の `index` の CSS を流用**。**新しい視覚言語は作らない** |
| **D-11** | **段階がキャッシュの鍵の一部になるか** | **なる（必須）**。`viewerKey()` に 1 行 |
| **D-12** | **段階 3** で指示書・所感が**自身のページ**にのみ出るのは**変わらない**か | **変わらない**（**既存の門**。**段階は門を緩めない**） |
| **D-13** | **段階の日本語ラベル** | **指示書 9 行の「支援者」**に沿う。**最終ラベルは boss に確認**（**M2 設計 10.7 と同型**） |
| **D-14** | **`clear_rate` を JSON に出すことが「バイタル」に反するか** | **反しない**（boss 確定①が**明示**している） |
| **D-15** | **C# の追随**はどの**チケット**か | **`TOWER-11-CS-LEVELS`（MCT-0030/0031/0034/0035/TOWER-9 の C# 写し）を先に**、その上に**段階** |

**boss の確認が特に要るのは D-1 と D-6**（**段階 2 の天井**と**マイルストーンの個数の漏洩**）。

---

## 5. 発見（設計过程中に**測定**したこと）

1. **`full_closed` の現状は「バイタルのみ」ではない**。`ProjectionService::milestones()`（657 行）と `nodes()`（589 行）は `isHidden()` しか見て**おらず**、`showsLists()` を見ない。**したがって規則 `full_closed` のノードでもマイルストーンのカードとドメイン木は射影に入る**。**フィクスチャ `front.levels.full_closed.shows_the_vitals_only` が `$.milestones` に `cm1` を含むことをアサートしている**ので、**これが固定済みの挙動**である。→ boss 確定①の**実装には追加の切断が要る**（設計 4.6）。**この発見は指示書には書かれていなかった**。

2. **`totals` の内訳（`by_status` / `by_milestone` / `by_domain`）は `full_closed` でも計算される**（`totals()` 948〜971 行は `_private` でないノードを全部数え、**内訳のキーも全部出す**）。バイタルでは**落とす**必要がある（設計 4.2）。

3. **クリア率（`clear_rate`）は JSON に無い**。率は**レンダラ**（`PlainHtmlRenderer.php:336`）で `floor($accepted * 100 / $living)` として計算されている。JSON に出す**新項目**が必要（設計 4.2）。

4. **`total` は HTML の `overview-head` に既にある**ので、バイタルの `vitals`（完了・中止の 2 つ）に**重複して足す必要は無い**（設計 6.5）。

5. **`target.level` は既に「実効段階」**である（`Projection::toWire()` が `levelOfTarget()` の**結果を**入れる）。匿名の上限が下がれば、**値が `summary_open` → `full_closed` に変わるだけ**で、**形は変わらない**（設計 4.5）。

6. **C# タワーには開示段階が全く無い**。`src/Tower/` に `DisclosureLevel` / `full_closed` / `progress_open` の**検索結果は 0 件**。C# の `ProjectionService` は `bool complete` で**公開/全量**を分ける**古い形**（MCT-0028 のまま）。→ **「段階」だけを先に C# に書いても通らない**（設計 13.3）。

7. **`front.golden.json` の `front.projection.*` 群 8 件は「公開射影」という存在そのものを検査している**。匿名の上限が下がると**公開射影はバイタルになる**ので、**この 8 件は意味が変わる**（設計 9.3 #15）。**認証済み（boss）に移す**のを**推奨**した。

8. **ハーネスに「利用者を作って段階を付け替えてサインインする」手段が無い**。段階は `front_accounts` の属性であり**台帳のエントリではない**ので、`StubTower` の Push 方式では作れない。**`HttpTowerTransport` 経由の HTTP API 操作**（`POST /api/v1/users` → `PATCH` → sign-in）が**要る**可能性がある（設計 9.4.2 の注意、第13章 13.2 #1）。

9. **`front_accounts` は `CREATE TABLE IF NOT EXISTS`** なので、**既存の DB には `stage` 列が足らない**。**明示的な `ALTER TABLE` が必要**（設計 11.2 手順 2）。

10. **段階は**閲覧者の属性**であって**公開状態**ではない**ので、`entries.canonical.json` と**プロトコルの動詞**のフィクスチャ（`push` / `pull` / `queue` / `dequeue` / `lease` / `rules`）は**変更が要らない**（設計 9.5）。

---

## 6. 未着手・今回**できなかった**こと（指示書の作業規則による）

- **製品コード（`src/`）の実装** — 指示書 29 行「本チケットは**設計のみ**。製品コード（`src/）と適合フィクスチャは変更しない」。
- **適合フィクスチャの更新** — 同上。**設計書の第9章**に**版上げ・新規 decided items・新規ケース・期待値が変わるケースの列挙**を**書き下した**ので、**TOWER-11-FIXTURE** の**物差し**は**ここで**用意**できた**。
- **commit / push / merge** — 指示書 30 行。

---

## 7. 作業の記録

- **bash** は**すべて** `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で**始めた**（指示書 28 行）。
- **リポジトリ外**のファイルは**読みもし、書きもし**していない。
- **教訓**: `grep -rl` の**全体走査**は**このリポジトリ**では**数分かかる**（**`grep` が**タイムアウト**した）。**ファイル名**が**分かっている**ときは **glob** か**直接パス**を**使う**べき**である。
- **検証**（**スモーク**や**適合スイート**の**実行**）は**行っていない**（**実装が**無いので**実行する意味がない**。**設計**の**正しさ**は**コードとフィクスチャの**実測**に**基づいて**ある）。
- **ドキュメントの**書式**は**既存の `TOWER-9-REPUBLISH_design.md` に**合わせた**（**章番号**・**表**・**未決の書き方**・**起票案**の**書き方**）。**日本語**で**書いた**。

---

## 8. 成果物

| ファイル | 内容 |
|---|---|
| `docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md` | **設計書**（869 行・15 章）。**第1章**（結論の要約表）／**第2章**（用語と**測定した前提**）／**第3章**（**段階の所在と意味論**）／**第4章**（**バイタル射影の形**）／**第5章**（**匿名キャップの意味論**）／**第6章**（**PHP 実装の形**）／**第7章**（**語彙**）／**第8章**（**見え方のまとめ**）／**第9章**（**適合フィクスチャへの影響**）／**第10章**（**仕様文書の変更**）／**第11章**（**本番 CSCP への適用手順**）／**第12章**（**未決 15 項目**）／**第13章**（**実装の分割**）／**第14章**（**受け入れへの対応**）／**第15章**（**まとめ**） |
| `docs/instructions/TOWER-11-DISCLOSURE-STAGES_worker-report.md` | **本報告書** |

---

以上。
