# TOWER-M2-4D: 画面への反映（/me・/users/{name}・/admin のアクター節）

- 親: MCT-0040（TOWER-M2-4）。本書はそのピース D。前提: ピース A（bio 列）とピース C（アクタープロファイルの集約と一覧取得）が着地済み。
- 正本: `docs/tower/TOWER-M2_design.md` 4.3、5.5、5.6、7.4。
- 事前調査: `docs/instructions/MCT-0040_prep.md` の 1.2 ピース D と 2.2 (2)(3)。本書の裁定が prep の未決に優先する。

## 監査者裁定（2026-12-20、prep 未決 U-7 への確定）

- **`/admin` にもアクター節を入れる。** 根拠: M2-3B の指示書が「設計 7.4 のアクター節は M2-4 で反映する」と明記している。D の範囲は `/me`・`/users/{user_name}`・`/admin` の3画面。

## やること

1. `GET /{repo}.mewmew/me`（本人セッション）に自分のアクターの一覧を出す。データはピース C の `ActorProfileService` の一覧取得（同じ Application 入口）から取る。画面専用の状態変更経路は作らない。
2. `GET /{repo}.mewmew/users/{user_name}`（boss セッション）に、その利用者が所有するアクターの一覧を出す。
3. `GET /{repo}.mewmew/admin`（boss セッション）にアクター節（全利用者のアクター一覧）を出す。M2-3B の管理画面の形（meta-list 等）に倣う。
4. 表示形（設計 4.3）: 主表示は `writer`、名前空間は副次に `writer（delegate-1）` の形。完全な同一性 `actor:delegate-1:writer` はツールチップ（title 属性）に入れる。JSON 射影には触らない（射影は完全な同一性のまま）。
5. アイコン: 登録アイコンが当該塔にあればその画像、無ければ初期文字の円（`FrontViewer::initial()` の既存規則 75-83 行をそのまま使う。ピース B の `header-avatar-image` の形と揃える）。
6. `UserRegistrationService::summaryOf()`（385-400 行）の `actorCount` の 0 固定（397 行）を、C の集約から数えた実数に置き換える。
7. 置き場所: `UserPageRenderer::render()`（55 行〜）へアクター節を追加。既存 CSS クラス（`section` / `section-head` / `section-title` / `meta-list` / `meta-item` / `meta-label` / `meta-value`）だけを使う。新クラスが要る場合は最小限にし、7テーマ全てに同じ規則を足す。

## やらないこと

- バッジ（5役）の描画（M2-5）。アイコンのアップロード（B）と Push（C）。`actor_aliases`（別チケット）。C# は触らない。適合フィクスチャは変更しない。

## 受け入れ条件（機械判定）

1. `GET /me`（本人セッション）の HTML に自分のアクターの `writer` と名前空間 `delegate-1` が載り、title 属性に `actor:delegate-1:writer` が載る。
2. `GET /users/{user_name}`（boss セッション）の HTML にその利用者のアクターが載る。
3. `GET /admin`（boss セッション）の HTML にアクター節が載る。
4. 他人のアクターは `/me` に出ない。
5. アイコン未登録のアクターは初期文字の円で出る（画像の img が出ない）。
6. `GET /api/v1/users/{name}` の `actorCount`（has_actors の元）が実数になる。
7. 新規スモーク `tools/test_front_actor_profiles.sh`（bash）全項目合格。既存スモーク（フロント系一式＋test_tower_user_profile＋test_tower_actor_profiles）が全合格。
8. 適合は現行数（self-test 515 / 適合 192、ただし B / C の版上げが先行した場合はその後の件数）で全件合格。変更 PHP は全て `php -l` clean。
9. ワーカー報告を `docs/instructions/TOWER-M2-4D_worker-report.md` に書く。

## 作業規則

- 全ての bash は対象 repo の絶対パスへの `cd` で始める。repo 外へツールを使わない。
- commit / push / merge はしない。検証コードは repo 内に置く。
- PHP は C# へ写せる書き方で（設計 9.5）。
