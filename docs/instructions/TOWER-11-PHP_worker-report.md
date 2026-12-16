# TOWER-11-PHP ワーカー報告

- 対象: TOWER-11-PHP（PHP タワーの開示段階の実装）。
- 指示書: `docs/instructions/TOWER-11-PHP_instruction.md`。
- 設計の正本: `docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md`（MCT-0050）。
- 適合フィクスチャ: `tests/conformance/v1/` **1.8.0**（MCT-0051）。**変更していない**。
- 状態: **完了**。PHP タワーは適合フィクスチャ 1.8.0 に**全件適合**する（**192/192**）。
- commit / push / merge: **していない**。

---

## 1. 変更ファイルの一覧

### 1.1 製品コード（`src/TowerPhp/`）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | `front_accounts` に `stage TEXT`（NULL 許容）を追加。**既存 DB の移行**として `addStageColumnToTheFrontAccounts()` を `migrate()` の末尾に追加（`PRAGMA table_info('front_accounts')` を見て、無いときだけ `ALTER TABLE front_accounts ADD COLUMN stage TEXT`）。既存の行は**一切変わらない**。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccount.php` | コンストラクタの**末尾**に `?string $stage = null`（省略可なので**既存の呼び出しはそのまま動く**）。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php` | `all()` が `stage` を読み、`save()` が `stage` を書く。`stageOf()` ヘルパを追加（NULL/空文字は null = 段階 1）。 |
| `src/TowerPhp/Domain/Front/FrontUser.php` | コンストラクタの**末尾**に `?string $stage = null`。`STAGE_ONE`/`STAGE_TWO`/`STAGE_THREE`/`STAGES` の定数、`isKnownStage()`、`isOutsideTheStages()`、`stageCapOf()` を追加。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php` | `authenticate()` が `stage` を `FrontUser` に載せる。 |
| `src/TowerPhp/Domain/Front/UserSummary.php` | `stage` を持ち、`toWire()` が `"stage"` を出す。 |
| `src/TowerPhp/Domain/Front/UserOperationOutcome.php` | `OUTCOME_INVALID_STAGE` と `invalidStage()`（**400**）を追加。 |
| `src/TowerPhp/Application/Front/UserRegistrationService.php` | `register()` が `stage` を受け取って検証、`update()` が管理者に限って `stage` を**部分更新**できる（`null` で段階 1 に戻し、`"1"` で明示的に段階 1）、`list()`/`detail()` が `stage` を含む要約を返す。**本人による自己変更は 403 `permission_denied`**。不正な値は **400 `invalid_stage`**。 |
| `src/TowerPhp/Domain/Visibility/DisclosureLevel.php` | `anonymousCap()` を `summary_open` から **`full_closed`** に変更。`showsNames()`（`summary_open` 以上で真）を追加。 |
| `src/TowerPhp/Application/Front/ProjectionService.php` | 段階の**引き回し**（`project()` に `?string $stage = null`、すべての内部メソッドへ配り）、`effectiveLevel()` の段階天井、`capOfStage()`、バイタルの**絞り込み**（`totals.clear_rate` と内訳の落ち方）、段階 2 の `by_milestone` の率、`nodes()`/`milestones()` からの名前（カード・ドメインツリー）の除去、`levelOfTarget()` の**tree 走査**化、マイルストーン/チケットのページの 404 門。 |
| `src/TowerPhp/Application/Front/CachedProjectionService.php` | `project()` が `?string $stage = null` を受け取って投影サービスへ渡す。 |
| `src/TowerPhp/Presentation/Front/FrontController.php` | `viewerKey()` に**段階**を足す（`userId\0role\0domains\0stage`）。`projectionOf()` が `FrontUser::stageCapOf($role, $stage)` で**管理者は天井なし**に解決してから投影サービスへ渡す。 |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | バイタル（`full_closed`）にも**クリア率**を出す。段階 2 に `by_milestone` からの**率だけのセクション**（`data-index="milestone-rates"`）を足す。**既存の CSS（`.index-card` / `.chapter-progress` / `.bar` / `.vitals`）を流用**し、新しい視覚言語は作っていない。 |
| `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php` | 段階のアカウント 3 つ（`stage-one`/`stage-two`/`stage-three`）と、その**固定セッション**（`front-session-stage-one`/`-two`/`-three`）を追加。段階 1 のアカウントは `stage` を持たない（= 段階 1）。 |

### 1.2 道具（`tools/`）

| ファイル | 種別 | 内容 |
|---|---|---|
| `tools/test_front_stages.sh` | **新規** | **段階の付け替えと段階ごとの見え方**のスモーク（49 チェック）。 |
| `tools/build_front_stages_seed.php` | **新規** | 上記スモークのシード（`open`/`closed`/`hidden`/`rates` の 4 ドメイン + マイルストーン + チケット 2 つ + 規則 4 本）。 |
| `tools/test_front_levels.sh` | 変更 | 匿名の上限が下がったため、**一覧を見るチェック**を段階 2/3 のセッションに差し替えた。バイタルの**率**と**内訳の不在**のチェックを追加。 |
| `tools/test_front_header.sh` | 変更 | 匿名のページが 404 になるマイルストーン/チケットのパス を段階 3 に差し替え。JSON の**キー**と**項目数**の期待値を新しい形にした。 |
| `tools/test_front_theme.sh` | 変更 | 公開リポジトリの匿名ビューが**バイタル**になったので、期待値を書き直した（§9）。マイルストーン/チケットのページを段階 3 に差し替え。 |
| `tools/test_front_pages.sh` | 変更 | URI 文法の**一覧を持つパス**を段階 3 に差し替え。匿名と認証済みの**項目数の違い**（private チケットの扱い）を明示した。 |
| `tools/test_front_cache.sh` | 変更 | 段階 1/2/3 のセッションを足し、**段階ごとにキャッシュが混ざらない**ことを検査。 |
| `tools/test_front_deleted_milestone.sh` | 変更 | 削除されたマイルストーンのチェックを段階 3 に差し替え（`status()` の既定の資格）。 |
| `tools/test_push_content_idempotency.sh` | 変更 | 一覧を持つ読みを段階 3 に差し替え。 |

### 1.3 文書（`docs/tower/`）

| ファイル | 変更 |
|---|---|
| `docs/tower/deploy-sakura.md` | **§5.11「段階の列の追加」** を新設（`ALTER TABLE` の手順・確認・戻す手順・段階のアカウントの登録）。**§6.1.1「匿名のビューがバイタルであること」** を新設（実測用のコマンドと期待値）。キャッシュの節を §5.11 → **§5.12** へ繰り下げ（番号と参照を修正）。 |

### 1.4 **触っていない**もの（作業規則の遵守）

- `src/Tower/`、`src/Cli/` 等の **C# コード**：**変更なし**。
- `tests/conformance/v1/` の**適合フィクスチャ**：**変更なし**（`manifest.json` の 9 ファイルすべての sha256 が**一致**することを確認済み）。
- `docs/tower/TOWER_spec.md`、`docs/tower/TOWER-M2_design.md`、`docs/tower/conformance.md`：**変更なし**（これらは別チケット TOWER-11-SPEC の範囲）。
- commit / push / merge：**していない**。

---

## 2. 全バッテリの実測結果

### 2.1 適合テスト（フィクスチャ 1.8.0、**新規 DB**）

```
$ TOWER_DATABASE_PATH=.../tower.sqlite TOWER_SEED=1 TOWER_CACHE_PATH=off \
    php -S 127.0.0.1:8399 src/TowerPhp/public/router.php &
$ dotnet run --project tests/conformance/ConformanceHarness -- \
    --base-url http://127.0.0.1:8399 --token token-full \
    --scope-token full=token-full --scope-token emulator=token-emulator \
    --scope-token sound=token-sound --scope-token external=token-external \
    --scope-token frozen=token-frozen --scope-token boss=token-boss \
    --scope-token auditor=token-auditor --report report.json

conformance: 192/192 passed, 0 failed (target http://127.0.0.1:8399)
```

| 項目 | 実施前 | 実施後 |
|---|---|---|
| 適合（PHP タワー / フィクスチャ 1.8.0） | **138/192**（54 失敗） | **192/192**（0 失敗） |

**内訳（実施前の 54 失敗 → 0）**: `front.projection.*` 8 / `front.routing.*` 2 / `front.levels.*` 34 / `front.levels.vitals.*` 8 / `front.levels.stages.*` 10。

補助の Batteries:

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --self-test
conformance: 515/515 passed, 0 failed (target self-test)

$ dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
defect routing     : detected
defect deleted     : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

### 2.2 スモーク（`tools/`）

| スモーク | 結果 |
|---|---|
| `tools/test_tower_bootstrap.sh` | **PASS**（all checks passed） |
| `tools/test_tower_user_registration.sh` | **PASS**（all checks passed） |
| `tools/test_front_levels.sh` | **PASS**（all checks passed） |
| `tools/test_front_header.sh` | **PASS**（all 138 checks passed） |
| `tools/test_front_theme.sh` | **PASS**（all 109 checks passed） |
| `tools/test_front_pages.sh` | **PASS**（all checks passed） |
| `tools/test_front_login.sh` | **PASS**（all checks passed） |
| `tools/test_front_cache.sh` | **PASS**（all checks passed） |
| `tools/test_front_deleted_milestone.sh` | **PASS**（all checks passed） |
| `tools/test_push_content_idempotency.sh` | **PASS**（all checks passed） |
| `tools/test_front_stages.sh`（**新規**） | **PASS**（all 49 checks passed） |
| `tools/test_deploy_sakura.sh` | **PASS** |
| `tools/test_provision_production.sh` | **PASS** |
| `tools/test_tower_backup.sh` | **PASS** |

### 2.3 C# スイート（変更なし nevertheless 全緑）

```
$ dotnet test tests/MeOwVERsE.Tests.Domain/MeOwVERsE.Tests.Domain.csproj
成功! -失敗: 0、合格: 721、スキップ: 0、合計: 721 - MeOwVERsE.Tests.Domain.dll (net10.0)

$ dotnet test tests/MeOwVERsE.Tests.Contract/MeOwVERsE.Tests.Contract.csproj
成功! -失敗: 0、合格: 502、スキップ: 0、合計: 502 - MeOwVERsE.Tests.Contract.dll (net10.0)

$ dotnet test tests/MeOwVERsE.Tests.E2E/MeOwVERsE.Tests.E2E.csproj
成功! -失敗: 0、合格: 411、スキップ: 0、合計: 411 - MeOwVERsE.Tests.E2E.dll (net10.0)
```

**合計 1634 テスト、0 失敗**。

### 2.4 構文検査

```
$ php -l （変更した PHP ファイル全部）
No syntax errors detected （全ファイル）
```

### 2.5 既存 DB の移行の実測

`stage` 列の**無い**古い形の DB を作って塔を起動し、列が足ることと既存の行が残ることを実測した。

```
=== before ===
0|user_id|TEXT|0||1
...
5|domain_ids|TEXT|1|'[]'|0
old|viewer

=== after （塔が 1 リクエストに答えてから） ===
0|user_id|TEXT|0||1
...
6|stage|TEXT|0||0
old|viewer|(null)
```

既存の行は**無傷**で、`stage` は NULL（= 段階 1）である。

---

## 3. 実装の要点（boss の裁定への対応）

### 3.1 段階 1 の天井は `full_closed`（**指示書の裁定**。設計書 D-4 の「修正込み」）

指示書 5 行の裁定（**段階 1 = `full_closed`（バイタル）、匿名と同じ見え方**）を**実装した**。設計書 第3章 3.3 の表と第12章 D-4 は段階 1 を `summary_open` と書いているが、**指示書の裁定が優先**する。**フィクスチャ 1.8.0 の `front.levels.stages.the_account_without_a_stage_sees_the_vitals` が `full_closed` を要求している**ので、この裁定と一致する。

`FrontUser::stageCapOf($role, $stage)` が段階 1 → `'1'` を返し、`ProjectionService::capOfStage('1')` が `full_closed` を返す。**未知の段階は安全側（段階 1）へ落ちる**。

### 3.2 合成の規則

規則の段階と閲覧者の段階の**うち、より閉じた側が勝つ**。`DisclosureLevel::cappedBy()` がその合成である（既存の`private` は階段の**外側**なので、どの段階でも超えられない）。

### 3.3 管理側のロールは段階の対象外

`boss` / `top-auditor` は `FrontUser::stageCapOf()` が null を返す（**天井なし**）。`FrontController::projectionOf()` が**この解決を境界**で行うので、`ProjectionService` は「段階の文字列」だけを受け取る。

### 3.4 バイタルの形

`totals` は**バイタルでは 4 つのキーだけ**：`total` / `completed` / `cancelled` / `clear_rate`。`by_status` / `by_milestone` / `by_domain` は**キーごと無い**（空配列ではない）。`domains` / `milestones` / `items` は**空**。

`clear_rate` = **完了 ÷（総数 − 中止）**、0 以上 1 以下、**丸めない**、**分母 0 で `0.0`**（例外は投げない）。

### 3.5 段階 2 の形

`totals` は `total` / `completed` / `cancelled` / `clear_rate` と **`by_milestone`（各グループが `total`/`completed`/`cancelled`/`clear_rate` を持つ）**。`by_status` と `by_domain` は**無い**。`items` は**空**（題名も状態も見えない）。`milestones`（カード）も**空**（カードは名前を出すから）。

### 3.6 段階 3 の形

規則の段階どおりに**全部**。`instruction` と `note` は**そのノード自身のページ**に載る（既存の門はそのまま）。

### 3.7 キャッシュの鍵

`FrontController::viewerKey()` に `$user->stage` を足した（`userId\0role\0domains\0stage`）。段階 1 と段階 3 が**同じキャッシュエントリ**を，共有しない。管理者の段階は null で**空文字列**として入る（boss と段階 1 は別）。

### 3.8 HTML

- **バイタル**（`full_closed`）に**クリア率**を出す（`overviewSection()` の率/bar を `showsRates()` の条件を外した）。既存の `.chapter-progress` / `.bar` / `.bar-label` を**そのまま**使う。
- **段階 2** に `milestoneRates()` を足した（`data-index="milestone-rates"`）。**カード-less**で、**率だけ**を出す。既存の `.index-card` / `.chapter-progress` / `.vitals` の CSS を**流用**している（**新しい視覚言語は作っていない** — 設計書 D-10 の決定どおり）。

---

## 4. 未決として残した点

### 4.1 **設計書と実装が食い違う点（boss の確認が要る）**

**設計書 第3章 3.3 の表と 第12章 D-4 は「段階 1 の天井 = `summary_open`」と書いているが、指示書 5 行の裁定と適合フィクスチャ 1.8.0 は「段階 1 の天井 = `full_closed`」である。**

- 指示書 5 行: 「**D-4 は修正込み**——段階1（段階なしアカウント）の天井は `full_closed`（バイタル）で、匿名と同じ見え方にする」。
- フィクスチャ `front.levels.stages.the_account_without_a_stage_sees_the_vitals`: `$.target.level` = **`full_closed`**、`$.items` の長さ = 0。

したがって**指示書とフィクスチャに従って実装した**（`full_closed`）。**設計書 第3章 3.3 の表と 第12章 D-4 の記述だけが残っている**。**TOWER-11-SPEC**（別チケット）で設計書をこの裁定に合わせて更新する必要がある。

**D-4 の結論は「段階 1 の天井は `summary_open` のままでよいか」**という問いだった。裁定は「**.full_closed に変更**」なので、**D-4 は未決ではなく決着**している。設計書の記述だけが古い。

### 4.2 段階 1 の「一般の利用者」の見え方の互換性

**指示書の裁定は、認証済みの一般の利用者の見え方を変える**（`summary_open` → `full_closed`）。これは指示書 5 行が明示している**意図された変更**であり、**フィクスチャ 1.8.0 がそれを固定している**。**既存の認証済みアカウント（段階なし）は段階 1 として `full_closed` に見える**（= 匿名と同じ）。これは「互換」（設計書 D-4 の理由）と**衝突する**ので、**boss には承知の上**で確定している。

**運用上の影響**: 既存の認証済みアカウント（`viewer` を含む）は、**段階 1 に明示的に付け替える**（`PATCH /api/v1/users/{name}` で `stage: "1"`）と**同じ**に見える。差别化するには**段階 2**（`"2"`）に付け替える。**`deploy-sakura.md` §5.11** に手順を書いた。

### 4.3 `by_milestone` のキー数（設計書 D-2 / D-6）

**未決のまま**（指示書の範囲外）。段階 2 の `by_milestone` は**マイルストーンの個数をキー数から推測できてしまう**。設計書の推奨 (a)（出す）を採った。**boss の確認が要る**事項はここ。

### 4.4 匿名の上限が下がったことの**運用上の影響**

匿名（および段階 1）に**一覧が見えなくなった**。これは boss 確定①③の**意図された変更**であり、本番の CSCP は**規則のデータ変更なしで**この結果になる（設計書 第5章 5.3）。**`deploy-sakura.md` §6.1.1** に実測手順を書いた。

### 4.5 既存のスモークの**期待値の変更**（実施済み）

匿名の上限が下がったため、**既存のスモーク 7 本**（levels / header / theme / pages / cache / deleted-milestone / push-idempotency）の**期待値**を書き換えた。これは「数値的正确さのため」の書き換えであり、**検査項目を減らしてはいない**（検査項目は**増える**方向にも変更した: levels にバイタルの率と内訳の不在、cache に段階ごとの非混入、stages に 49 項目）。**一覧・本文を見る検査は、段階 2/3 のセッションに差し替えた**（匿名で検査できるものは検査できないため）。

### 4.6 実装上の判断（記録）

- **`levelOfTarget()` の改修**: リポジトリトップの**実効段階**を、**射影のメンバー**ではなく**ツリーを直接歩いて**計算する方に変更した（`nodes()` がバイタルで空になるため、射影のメンバーからでは段階が決まらない）。参照タワーの `StubTower::TargetLevel()` と同じ形にした（`conformance.md` 7.12 の「製品実装は参照タワーの写しにしてはならない」を守るため、**形だけを合わせた**）。
- **`private` の扱い**: `effectiveLevel()` の `private` 分岐は、**段階つき閲覧者には `private`（= 隠し）を返す**ようにした（管理者は `summary_open` = 全量ビュー）。参照タワーと**同じ結果**になる。
- **集計の扱い**: `private` のチケットは**認証済みの閲覧者には数えられる**（参照タワーと同じ）。匿名には**数えられない**。
- **`FrontController` で段階を解決**: 段階の**天井の解決**は `FrontController`（境界）で行い、`ProjectionService` は「段階の文字列」だけを受け取る。`ProjectionService` は**ロールを知る必要がない**。

---

## 5. 次のチケットへの申し送り

- **TOWER-11-SPEC**: 設計書 第3章 3.3 の表と 第12章 D-4 の記述を、指示書の裁定（**段階 1 = `full_closed`**）に合わせて更新すること。`docs/tower/TOWER_spec.md` 9.1/9.3、`docs/tower/TOWER-M2_design.md` 3.3〜3.6/5.2、`docs/tower/conformance.md` 7.14/8。
- **TOWER-11-CSCP**: FANBOX の利用者を段階 2/3 で登録する。**規則は変更しない**。手順は `deploy-sakura.md` §5.11。
- **TOWER-11-CS**: C# 側に同じことを実装する。**C# には開示段階そのもの（MCT-0030/0031）が無い**ので、**先に** `TOWER-11-CS-LEVELS` が必要（設計書 13.3）。
- **boss への確認事項**: (1) 設計書と裁定の食い違い（第4.1節）、(2) `by_milestone` のキー数（D-2/D-6、第4.3節）。

---

以上。
