# TOWER-M2-4A: 利用者プロファイルの列（bio / icon_id / locale / created_at）

- 親: MCT-0040（TOWER-M2-4）。本書はそのピース A。
- 正本: `docs/tower/TOWER-M2_design.md` 第5章（特に 5.2、5.7）。
- 事前調査: `docs/instructions/MCT-0040_prep.md` の 1.2 ピース A と 2.2 (1)(3)(4)。実装事実はそこで実測済み。本書の裁定が prep の未決に優先する。

## やること

1. `front_accounts` に列を足す: `bio`（TEXT、既定 `''`）、`icon_id`（TEXT、既定 NULL）、`locale`（TEXT、既定 `'ja'`）、`created_at`（TEXT、登録時刻）。
   - 置き場: `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` の CREATE 定義（228-236 行）と、既存 DB への不足分追加。追加の形は `addStageColumnToTheFrontAccounts()`（265-279 行）の `PRAGMA table_info` パターンをそのまま使う。既存行の値は変えない。
2. `LocalAccount`（コンストラクタ 29-38 行）に `bio` / `iconId` / `locale` / `createdAt` を追加し、`LocalAccountStore` の `all()`（31-51 行）/`save()`（66-88 行）が読み書きする。無い列は `stageOf()`（185-196 行）と同じ「null として読む」写法。
3. `UserSummary::toWire()`（45-56 行）に `bio` を追加。`UserRegistrationService` の `register()`（88-150 行）/`update()`（211-302 行）/`summaryOf()`（385-400 行）が `bio` を運ぶ。
   - `POST /users` の要求で `bio` を受け付け、`PATCH /api/v1/users/{user_name}` で `bio` を更新できる（設計 5.7「利用者の更新とプロファイルの更新は同じ操作」）。
   - **`bio` の上限は 500 文字。超えたら既存の reason code `invalid_request` で拒否する**（監査者裁定 2026-12-20、prep 未決 U-1。新規 reason code は作らない）。
4. `UserPageRenderer::render()`（55 行〜）に `bio` の行を追加する（既存クラス `meta-list` / `meta-item` / `meta-label` / `meta-value`、`data-meta="bio"`）。
5. `FrontSeedPlan` の `LocalAccount` 生成（100-129 行）に新引数の既定値を渡す。`LocalAccountProvider` / `FrontUser` へ `bio` を載せるかは任意（載せるなら両方に一貫して）。

## やらないこと

- アイコンのアップロード・配信・`icon_id` への値の書き込み（ピース B。ここでは列の用意だけ）。
- アクタープロファイル（ピース C）とアクター一覧（ピース D）。
- `locale` の表示への反映（列の存在のみ。監査者裁定、prep 未決 U-2）。
- C#（`src/Tower/`）は触らない。適合フィクスチャは変更しない（版を上げない）。

## 受け入れ条件（機械判定）

1. 新規 DB と既存 DB の両方で `PRAGMA table_info('front_accounts')` に 4 列が現れ、既存行の値は変わらない。
2. `POST /{repo}.mewmew/api/v1/users`（boss セッション）で `bio` 付き登録 → 200、`GET /{repo}.mewmew/api/v1/users/{name}` の応答に `bio` が載る。
3. `PATCH` で `bio` 更新 → 200、GET で新しい値。501 文字の `bio` → 拒否（reason `invalid_request`）。
4. `GET /{repo}.mewmew/me`（本人セッション）の HTML に `data-meta="bio"` の行と値が現れる。
5. 新規スモーク `tools/test_tower_user_profile.sh`（bash）が全項目合格。
6. 既存スモーク全合格: test_tower_user_registration / test_tower_bootstrap / test_front_user_pages / test_front_admin_page / test_front_login / test_front_pages / test_front_levels / test_front_header / test_front_theme / test_front_stages / test_front_cache / test_front_deleted_milestone（いずれも `bash tools/<name>.sh`）。
7. 適合は `--self-test` と PHP タワー適合が現行数（self-test 515 / 適合 192）で全件合格。変更 PHP は全て `php -l` clean。
8. ワーカー報告を `docs/instructions/TOWER-M2-4A_worker-report.md` に書く（変更ファイル、実測結果、未決）。

## 作業規則

- 全ての bash は対象 repo の絶対パスへの `cd` で始める。repo 外へツールを使わない。
- commit / push / merge はしない。検証コードは repo 内（tools/ かテスト）に置く。
- PHP は C# へ写せる書き方で（設計 9.5、同じファイル名・クラス名・メソッド名の対応を保つ）。
