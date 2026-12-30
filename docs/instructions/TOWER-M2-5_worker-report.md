# TOWER-M2-5 (PHP): チケットの徽章 — 作業報告

- チケット: MCT-0041（TOWER-M2-5）
- ブランチ: `ticket/MCT-0041`
- 実施日: 2026-12-20
- 指示書: `docs/instructions/TOWER-M2-5_instruction.md`
- 設計正本: `docs/tower/TOWER-M2_design.md` 第6章（6.1／6.2／6.3／6.4）

---

## 1. 何を作ったか

**チケットの 5 役の徽章**（actor badges）を PHP タワー（`src/TowerPhp`）に実装した。

### 1.1 データ層

| クラス | 場所 | 役割 |
|---|---|---|
| `ProjectionBadge` | `src/TowerPhp/Domain/Front/ProjectionBadge.php`（新規） | **バッジ** 1 個。**役**（`role`）・**完全同一性**（`actor_id`）・**役名**（`label`）・**表示名**（`display_name`）・**アイコンの住所**（`icon_url`）を持つ。**役の定数**と**順序**（`ROLES`）と**日本語のラベル**を持つ。**未設定**の役も**バッジ**（`actor_id` が `null`）。 |
| `IconAddress` | `src/TowerPhp/Domain/Front/IconAddress.php`（新規） | **アイコンの住所**の**唯一の出所**（`/{repository}.mewmew/assets/icon/{icon_id}`）。`FrontIconAsset::url()` は**これ**に**委譲**する。**射影**と**配信**が**ずれない**ようにするため。 |
| `TicketBadgeService` | `src/TowerPhp/Application/Front/TicketBadgeService.php`（新規） | **5 役**を**台帳**から**読む**。**最新の** `ticket` エントリ（`LedgerIdentity::newest()`）の**エントリの属性**と**payload**から**読む**。 |

`TicketBadgeService` の**読み出し方**（**最新勝ち**の原則。設計 6.1・6.2 と MCT-0043／TEM-0547 の publish 拡張の**実形**に従う）:

| 役 | `role` | `label` | 読み出し先 |
|---|---|---|---|
| 起票者 | `creator` | 起票者 | **最新の** `ticket` エントリの **`actor_id`**（エントリの属性） |
| オペレータ | `operator` | オペレータ | その payload の **`operator`**（文字列） |
| ワーカー | `worker` | ワーカー | その payload の **`report` オブジェクト**の **`actor`** |
| 監査者 | `auditor` | 監査者 | その payload の **`verdicts` 配列**のうち、**stage が `final_audit` 以外**の**最新**の verdict の **`actor`** |
| トップ監査者 | `top-auditor` | トップ監査者 | その payload の **`verdicts` 配列**のうち、**stage が `final_audit`** かつ **`decision: accept`** の**最新**の verdict の **`actor`** |

**表示名**と**アイコン**は**アクタープロファイル**（M2-4 の `ActorProfileService::profilesOf()`）から**取る**（**完全同一性**で**引く**）。

### 1.2 射影への載せ方（設計 6.3）

- `Projection` に**新しいメンバ** `$badges` を**追加**した。**トップレベル**の **`badges`** は**チケット**の**射影**に**だけ**載る（**ドメイン／マイルストーン／リポジトリ**には**載らない**）。
- `ProjectionItem` に**新しいメンバ** `$badges` を**追加**した。**一覧の行**は**各行の項目**が**自分のバッジ**を持つ（設計 6.4）。
- **認証の門**は**既存の** TOWER-11 の**パターン**（`instructionOf()`／`noteOf()`）に**倣った**。**キー**は**認証済みの閲覧者にだけ**載り、**匿名**には**キー自体**が**無い**（**空の配列**でも**無い**）。`toWire()` は**空**なら**キーを出さない**。
- `fromWire()` も**同じ**形を**往復**する（**キャッシュ**の**往復**が**厳密**であること）。

### 1.3 描画（設計 6.4）

- **チケットのページ**：`section-head` の**直後**に**バッジの行**を**描く**（`PlainHtmlRenderer::ticketPage()`）。
- **一覧の行**（**マイルストーンの頁**と**未割当の節**）：**状態 chip の隣**に**縮小版**の**行**を**描く**（`PlainHtmlRenderer::ticketRow()`）。
- **順序**は**固定**。**同じ** actor の**複数**の役は**統合しない**（**役ごと**に**バッジ**が 1 つ）。
- **欠けた**役は**省かない**。**灰色の空の円**（`actor-badge-empty`）で**残る**。**ラベル**は**役名のみ**。
- **アイコン**が**あれば** `<img class="actor-badge-image">`、**無ければ** **初期文字の円**（`actor-badge-letter`）。**両方**は**同時に**描かない（設計 5.6 と同じ流儀）。**初期文字**は**表示名**の**先頭 1 文字**、**表示名**が**空**なら**完全同一性**の**区切りの後ろ**の**先頭 1 文字**（設計 6.4）。
- **バッジ**は**標的のタイトル**に**紐づく**（`title` 属性に**役名**と**表示名**）。**読み上げ**の**役**も**持つ**（`role="list"` / `role="listitem"`）。
- **CSS クラス**は **`.badge`** ではなく **`.actor-badge`** / **`.actor-badges`** を**使った**。`.badge` は**既に**フロントの**ビューのバッジ**（`公開ビュー`／`認証ビュー`）の**クラス**として**使われて**いるから。
- **7 つ**の**テーマ**の**全部**に**色**を**与えた**（**`--avatar-bg`** / **`--avatar-ink`** / **`--line`** / **`--ink-soft`** の**CSS 変数**で**分ける**。設計 7.1 の**作法**）。

### 1.4 適合フィクスチャ

- `tests/conformance/v1/front.golden.json` の `decided_items` に **`tower-ticket-badges-v1`** を**追加**した。
- `tools/bump_conformance_fixture_version.py` で**版**を **1.8.2 → 1.8.3** に**上げ**た（**既定の版**も **1.8.3** に**直した**）。
- `docs/tower/conformance.md` に **7.17 節**と **改訂履歴の 1.8.3 の行**を**追加**した。
- **ケースとアサーションは 1 件も追加していない**（指示書は** decided item** を**最小**と**している**）。

---

## 2. 変更したファイル

### 2.1 新規（6 件）

| ファイル | 内容 |
|---|---|
| `src/TowerPhp/Domain/Front/ProjectionBadge.php` | バッジの**値**（**役**・**同一性**・**表示名**・**アイコンの住所**）と**役の定数**と**順序**と**ラベル**。 |
| `src/TowerPhp/Domain/Front/IconAddress.php` | **アイコンの住所**の**導出**。**射影**と**配信**の**唯一の出所**。 |
| `src/TowerPhp/Application/Front/TicketBadgeService.php` | **5 役**を**台帳**から**読む**サービス。 |
| `tools/build_front_ticket_badges_seed.php` | **スモークテストのシード**の**ビルダ**。**アイコンの識別子**は**引数**（**16 hex**）。 |
| `tools/test_front_ticket_badges.sh` | **新しい**フロントの**スモークテスト**（**63 項目**）。 |
| `tools/add_front_actor_badge_rules.py` | **7 つ**の**テーマ**に**バッジの CSS 規則**を**足す**道具（**一回限りの**投入。**以後の**実行は**noop**）。 |

### 2.2 変更（26 件）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Application/Front/ProjectionService.php` | **バッジサービス**の**注入**（**コンストラクタ**）。**チケットの射影**で**バッジ**を**Carrier**。**一覧**と**未割当**の**項目**に**バッジ**を**載せ**る。**匿名**には**載せ**ない**門**。 |
| `src/TowerPhp/Domain/Front/Projection.php` | **`$badges`** メンバと**ワイヤ形**と**往復**。 |
| `src/TowerPhp/Domain/Front/ProjectionItem.php` | **`$badges`** メンバと**ワイヤ形**と**往復**。 |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | **バッジの行**の**描画**（**ページ**と**一覧の行**）、**初期文字**の**規則**、**同一性**の**名**の**取り出し**。 |
| `src/TowerPhp/Presentation/Front/FrontIconAsset.php` | `url()` は `IconAddress::url()` に**委譲**する**よう**した（**定数**も**委譲**）。 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | **投影サービス**に**バッジサービス**を**渡す**配線。 |
| `src/TowerPhp/Presentation/Front/Themes/{standard,bright,code,dark,happy,mono,tricolor}.css` | **バッジの CSS 規則**（**7 つ**全部）。 |
| `tools/bump_conformance_fixture_version.py` | **`tower-ticket-badges-v1`** を** `front.golden.json` の decided items** に**追加**。**既定の版**を **1.8.3** に。 |
| `tools/test_front_cache.sh` | **射影の往復**の**検査**の**PHP** が**新しいコンストラクタ**に**合う**ようにした。 |
| `tests/conformance/v1/*.json`（**9 ファイル**）と `manifest.json` | **`conformance_version`** を **1.8.2 → 1.8.3** に。**`front.golden.json`** に** decided item** を**追加**。**`manifest.json`** の **sha256** を**再計算**。 |
| `docs/tower/conformance.md` | **7.17 節**と**改訂履歴の 1.8.3 の行**と**参照一覧**。 |

**触っていないもの**: `src/Tower/`（C# の実装）は**一切**触っていない。

---

## 3. 検証結果

### 3.1 新しいスモークテスト

```
bash tools/test_front_ticket_badges.sh
→ all checks passed （63 項目）
```

**内訳**: 0. テストアイコン → 1. タワー起動 → 2. アイコンのアップロード → 3. シードを push →
4. 匿名の射影に `badges` が無い → 5. 認証済みの射影が 5 個のバッジを持つ →
6. 受け入れ 1（起票者） → 7. 受け入れ 2（ワーカー／未設定） → 8. 受け入れ 3（トップ監査者） →
9. 受け入れ 4（オペレータ） → 10. 受け入れ 5（同じ actor が 2 役） → 11. アイコンと初期文字 →
12. ページの描画 → 13. 匿名のページ → 14. 一覧の行の描画 → 15. 7 つのテーマ →
16. バッジの順序。

### 3.2 既存のフロントのスモークテスト（**全部**）

| スモーク | 結果 | 項目数 |
|---|---|---|
| `bash tools/test_front_actor_profiles.sh` | **PASS** | 44 |
| `bash tools/test_front_admin_page.sh` | **PASS** | 21 |
| `bash tools/test_front_cache.sh` | **PASS** | 50 |
| `bash tools/test_front_deleted_milestone.sh` | **PASS** | 28 |
| `bash tools/test_front_header.sh` | **PASS** | 138 |
| `bash tools/test_front_levels.sh` | **PASS** | 118 |
| `bash tools/test_front_login.sh` | **PASS** | 24 |
| `bash tools/test_front_pages.sh` | **PASS** | 41 |
| `bash tools/test_front_stages.sh` | **PASS** | 49 |
| `bash tools/test_front_theme.sh` | **PASS** | 109 |
| `bash tools/test_front_user_pages.sh` | **PASS** | 16 |
| `bash tools/test_front_ticket_badges.sh`（**新規**） | **PASS** | 63 |
| **合計** | **12 本すべて PASS** | **701** |

### 3.3 タワー側のスモークテスト（**影響しうるもの**）

| スモーク | 結果 | 項目数 |
|---|---|---|
| `bash tools/test_tower_actor_profiles.sh` | **PASS** | 82 |
| `bash tools/test_tower_icon_upload.sh` | **PASS** | 38 |
| `bash tools/test_push_content_idempotency.sh` | **PASS** | 20 |
| `bash tools/test_tower_bootstrap.sh` | **PASS** | 51 |
| `bash tools/test_tower_user_registration.sh` | **PASS** | 77 |
| `bash tools/test_tower_user_profile.sh` | **PASS** | 22 |
| `bash tools/test_tower_backup.sh` | **PASS** | （別記書式） |

### 3.4 適合（conformance）

```
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
→ conformance: 515/515 passed, 0 failed
```

**フィクスチャセットの版**: **1.8.3**。**件数は 1 つも増やしていない**。

| ファイル | 件数 |
|---|---|
| `entries.canonical.json` | 33 |
| `push.golden.json` | 32 |
| `pull.golden.json` | 6 |
| `queue.golden.json` | 7 |
| `dequeue.golden.json` | 8 |
| `rules.cases.json` | 24 |
| `lease.golden.json` | 11 |
| `front.golden.json` | **26**（**変わらない**） |
| `front.levels.golden.json` | **76**（**変わらない**） |

**PHP 実装に対する適合実行**（**同じ**フィクスチャ、**同じ**ハーネス。**空の**データベースで）:

```
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8080 --token "token-boss" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --report tools/out/conformance-php.json --verbose
→ conformance: 190/192 passed, 2 failed
```

**失敗の 2 件**は **`dequeue` フィクスチャ**の `dequeue.scoped.out_of_scope_candidate` と
`dequeue.scoped.frozen_candidate`（**`$.item` が null でない**）。

**この 2 件は本次の変更とは無関係である**ことを**測った**: 変更を `git stash` して**同じ**空の
**データベース**で**同じ**ハーネスを**走らせ**た**ところ**、**baseline** も **190/192** で、**同じ**
2 件が**失敗**した（**`tools/out/conformance-php-baseline.json`**）。**フロントの射影**は**Neither**に
**関わっていない**。

### 3.5 ビルドと型検査と lint

```
php -l （変更した PHP ファイル 10 個）      → 全て syntax errors 無し
dotnet build MeOwVERsE.sln -c Release      → ビルドに成功しました（0 エラー・4 警告）
```

**警告の 4 件**は**既存**の** unrelated なテストファイル**のもの
（`ManualDisposalTests.cs` / `CorrectionCliTests.cs`）で、**本次の変更**とは**無関係**である。

```
dotnet test MeOwVERsE.sln -c Release --no-build
→ Domain 722 / Contract 505 / E2E 419 = 1646 合格・0 失敗
```

**PHP の linter**（`phpstan` / `psalm` / `phpcs` / `php-cs-fixer`）と **composer** はこの
リポジトリに**無い**ので、**lint** は **`php -l`** である。**型検査**の**代わり**は **.NET の build**
（**C# 側**）と **適合の自己検査**である。

---

## 4. 受け入れ項目（ひとつずつ）

指示書の受け入れ（設計 9.2 M2-5 のスケッチ）:

| # | 受け入れ | 判定 | どこで測ったか |
|---|---|---|---|
| 1 | **起票者の badge がチケットの登録エントリの actor_id を示す** | **PASS** | `badges.0.actor_id` = `actor:delegate-1:creator`、**表示名**は `Creator`。**バッジの `role` は `creator`**。 |
| 2 | **report エントリがあればワーカーの badge が出る、無ければ未設定の badge（灰色の円）** | **PASS** | `BADGES-0001`（`report` あり）: `badges.2.actor_id` = `actor:delegate-1:worker`。`BADGES-0002`（`report` なし）: `badges.2.actor_id` = **空**、**HTML** は `class="actor-badge actor-badge-empty"`（**灰色の空の円**、`title` は**役名のみ**）。 |
| 3 | **verdict の `decision: accept` があればトップ監査者の badge が出る** | **PASS** | `BADGES-0001`（`verdicts` に `stage: final_audit`・`decision: accept`）: `badges.4.actor_id` = `actor:delegate-1:chief`、`role` = `top-auditor`。 |
| 4 | **ticket payload に `operator` があればオペレータの badge が出る** | **PASS** | `BADGES-0001`（payload に `operator`）: `badges.1.actor_id` = `actor:delegate-1:operator`、`role` = `operator`。 |
| 5 | **同じ actor が起票者とトップ監査者なら badge は2つ（役割ごと）** | **PASS** | `BADGES-0003`: `badges.0.actor_id` = `badges.4.actor_id` = `actor:delegate-1:creator`、**かつ** `badges.0.role` = `creator`・`badges.4.role` = `top-auditor`（**統合していない**）。**バッジは 5 個のままである**。 |
| 6 | **匿名の JSON 射影に `badges` が無いこと、認証済みには在ること** | **PASS** | **匿名**の射影（リポジトリのルート頁）: `badges` **キー無し**、`items[0].badges` **キー無し**、`unassigned[0].badges` **キー無し**（**空の配列**でも**無い**）。**認証済み**のチケットの射影: `badges` **に 5 個**ある。**匿名の HTML** にも**バッジの行**は**無い**。 |

**設計 6.4 の残りの規則**:

| 規則 | 判定 | どこで測ったか |
|---|---|---|
| **順序**は 起票者→オペレータ→ワーカー→監査者→トップ監査者 で**固定** | **PASS** | `badges` の `role` の並びが `creator,operator,worker,auditor,top-auditor`。 |
| **欠けた**役割は**灰色**の**空**の**円**で**「未設定」**と**残る** | **PASS** | `BADGES-0002` の 4 役が `actor-badge-empty`。 |
| **アイコン**が**登録**されていれば**登録アイコン**、無ければ**頭文字円** | **PASS** | `chief`（**アイコン**あり）: `<img class="actor-badge-image" src="/front.mewmew/assets/icon/97a3a410c9bca540">`、**文字**は**無い**。`creator`（**アイコン**なし）: `actor-badge-letter` の **C**、**画像は**無い。 |
| **バッジ**は**標的のタイトル**に**紐づく**（`title` に**役名**と**表示名**）、**読み上げ**の**役**も**持つ** | **PASS** | `title="起票者：Creator"`、`role="list"` / `role="listitem"`。 |
| **一覧の行**（**縮小版**）にも**バッジ**が**出る** | **PASS** | マイルストーンの頁の行に `actor-badges actor-badges-small`。 |
| **ドメイン／マイルストーン／リポジトリ**の**ページ**には**バッジ**を**出さない**（**集合**のページ） | **PASS** | トップレベルの `badges` は**チケット**の射影に**だけ**載る（**Projection::$badges** は**チケットの分岐**で**だけ**埋める）。**一覧の行**の**バッジ**は**項目**が**持つ**ので、**集合**のページに**バッジの行**は**出ない**。 |

**後方互換**（設計 6.2）: `operator` / `report` / `verdicts` の**無い** payload は**受理**される。
**`BADGES-0002`** が**それ**であり、**push は 0 件却下**、**バッジ**は**起票者だけ**が**点く**。

---

## 5. 未了の事項（open items）

1. **C# 側の写し（TOWER-M2-6）は本チケットの**範囲外**である。**C# の実装**は**一切**触っていない。
   `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` は**バッジを持たない**ので、
   **参照タワー**は**バッジの**射影を**出さない**。**C# の写し**は**この**報告と
   **`docs/tower/conformance.md` の 7.17 節**と**フィクスチャ**の `decided_items`
   （**`tower-ticket-badges-v1`**）から**テストを**書ける**。
2. **CSCP 側の publish 拡張（TOWER-M2-7）が**入っていない**本番では、**ワーカー**・**監査者**・
   **トップ監査者**・**オペレータ**の**バッジ**は**未設定**の**まま**である（**後方互換**）。
   **本番**での**実測**は **TOWER-M2-7** が**入ってから**になる。
3. **適合肥訟の**ケース**は 1 件も**足していない**（指示書の**最小**に**従った**）。**必要に**なれば
   `front.golden.json` に** `badges` の**アサーション**を**足す**のが**次**の**段階**である。
   **`StubTower` にも**バッジ**が**要る**ので、**ハーネス**の** `--verify-harness`** は
   **バッジの**ケースを**足す**まで**中性**の**まま**である。
4. **PHP の linter**（`phpstan` / `psalm`）が**リポジトリに無い**ので、**静的解析**は**하지**ていない。
   ** lint** は **`php -l`**（**変更した 10 個の** PHP ファイル）に**尽きる**。
5. **設計 6.5** が**挙げる**読み (`latestReportOfTicket()` / `latestVerdictOfTicket()` /
   `acceptingVerdictOfTicket()` / `ticketOperatorOf()`) を **`ILedgerRepository`** に**足していない**。
   指示書が**指定した**読み出し方は**最新**の `ticket` エントリの **payload** からの**読み**であり、
   **既存の** `ticketIdentity()` と `entriesOfTicket()` で**足りる**からである（設計 6.5 の
   「**既存**の `entriesOfTicket()` で**足りる**なら、**それで**よい」の**枝**）。
   **C# へ**写す**時**に**repository の**メソッドが**要る**なら、**TOWER-M2-6** で**足す**のが**妥当**である。
6. **`report` / `verdicts`** は**台帳の**別 **kind のエントリ**（`EntryKind::REPORT` / `EntryKind::VERDICT`）として
   は**読んでいない**。指示書が**指定した**のは**最新**の `ticket` エントリの **payload** の**中**の
   `report` オブジェクトと `verdicts` 配列**だから**である（**MCT-0043／TEM-0547 の publish 拡張**の
   **実形**）。**M2-7** が**別 kind** の**エントリ**として**publish** する**方針**に**変わった**ら、
   **`TicketBadgeService` の**読み**を**それ**に**合わせる**必要がある。
7. ** conformance の** 2 件の**失敗**（`dequeue.scoped.*`）は**既存**の**問題**であり、**本変更**の
   **範囲外**である（**baseline** で**同じ** 2 件が**失敗**することを**測った**）。
