# TOWER-M2-4B: アイコンのアップロードと配信

- 親: MCT-0040（TOWER-M2-4）。本書はそのピース B。前提: ピース A（`front_accounts.icon_id` 列）が着地済み。
- 正本: `docs/tower/TOWER-M2_design.md` 5.4、5.6、5.7。
- 事前調査: `docs/instructions/MCT-0040_prep.md` の 1.2 ピース B と 2.2 (2)(8)。本書の裁定が prep の未決に優先する。

## 監査者裁定（2026-12-20、prep 未決 U-9 / U-10 / U-3 への確定）

- **ファイルの置き場所は `data/icons/{icon_id}.{ext}` とする。** 設計 5.4 の規範規則は「DB はパスを持たない。パスは icon_id から導出する」であり、導出は icon_id だけの純関数でなければならない。設計の例示レイアウト `data/icons/{namespace}/{actor_id}.{ext}` は icon_id（sha256 先頭 16 hex）から逆算できないため採用しない。ファイル名 = icon_id そのもの。
- 同じバイトの再アップロードは同じ icon_id・同じファイルになる（内容が同一なので共有してよい。アイコンは無認証で公開配信される前提）。所有者ごとの分離はしない。
- **アップロード入口は2つとも実装する**: (1) `POST /{repository}.mewmew/api/v1/users/{user_name}/icon`（設計 5.7、API 平面）、(2) `POST /{repository}.mewmew/me/icon`（指示書の受け入れ 1、フロント平面・セッション認証）。両方とも同じ Application 入口を呼ぶ。アクター用 `POST /api/v1/actors/{ns}/{id}/icon` はピース C の API と同じ入口を使う形にし、本ピースでは入口の配線だけ用意する（actor-profile の Push は C）。

## やること

1. 検証（設計 5.4）: PNG / JPEG のみ（GIF・SVG は拒否）。512 KiB 以下。512×512 以下。magic number（PNG `89 50 4E 47 0D 0A 1A 0A`、JPEG `FF D8 FF`）と `getimagesize` で読めることの両方。不正は全て `400 invalid_icon`。拡張子で判断しない。
2. 保存: `icon_id` = バイト列の sha256 の先頭 16 hex。ファイルは `data/icons/{icon_id}.{ext}`（ext は検証で確定した形式から png / jpg）。置き場所の導出は `TowerBootstrap::repositoryRoot()`（360-364 行）の方式に倣う。DB はパスを持たない（`front_accounts` には `icon_id` だけを書く）。
3. アップロード成功時: 利用者の場合は `front_accounts.icon_id` を更新する。応答は `{"status":"ok","icon_id":"<16 hex>"}`。
4. 配信: `GET /{repository}.mewmew/assets/icon/{icon_id}`。icon_id が `^[0-9a-f]{16}$` に合わない場合はファイルを開かず 404。存在しなければ 404。応答は bytes そのもの、`Content-Type: image/png` または `image/jpeg`、`Cache-Control: public, max-age=86400`、ETag は sha256。無認証可。
   - 経路の形は既存のロゴ配信（`FrontLogo::addresses()` → `FrontController::handleLogo()` 708-724 行 → `HttpResponse::binary()`）に倣う。ただしセグメントは3つ（assets / icon / {icon_id}）なので別判定にする。
5. multipart の読み出し: `HttpRequest` には multipart の受け皿が無い（`formBody()` は urlencoded のみ、115-133 行、`$_FILES` 未使用）。PHP の `$_FILES` から読む形で最小限に追加する（フレームワークは使わない）。
6. ヘッダのアバター: `FrontHeader::avatar()`（101-111 行）に、アイコンがある場合は `<img class="header-avatar-image">` を出し、初期文字と重ねない（設計 5.6）。`FrontViewer` に `iconId` を持たせ、`initial()`（75-83 行）のフォールバックはそのまま。7 テーマの CSS に `.header-avatar-image` の規則を足す（既存の `.header-avatar` の形に合わせる）。

## やらないこと

- actor-profile エントリの Push（ピース C）。アクターのアイコンはバイトと icon_id の受け渡しまで。
- バッジ描画（M2-5）。C# は触らない。適合フィクスチャの decided item `tower-icon-upload-v1` の追加と版上げは本ピースで行う（下記）。

## 適合フィクスチャ

- `front.golden.json` の decided_items に `tower-icon-upload-v1` を追加し、版を上げる（ケース追加は PATCH、手続きは `docs/tower/conformance.md` 5.2/5.3、既存ツール `tools/bump_conformance_fixture_version.py` を使う）。版上げ後の self-test 件数をワーカー報告に記す。ケース自体の追加は M2-2 の前例どおり任意（decided item の記録が必須）。

## 受け入れ条件（機械判定）

1. `POST .../api/v1/users/{user_name}/icon` に 512 KiB 以下の PNG → 200、応答の `icon_id` が `^[0-9a-f]{16}$`。`POST .../me/icon`（セッション）でも同じ。
2. 512 KiB 超 → 400 `invalid_icon`。非画像バイト・GIF・SVG → 400 `invalid_icon`。512×512 超の PNG → 400 `invalid_icon`。
3. `GET .../assets/icon/{icon_id}` → 200、bytes 一致、`Content-Type: image/png`、`Cache-Control: public, max-age=86400`、ETag あり。認証なしでも 200。
4. `GET .../assets/icon/ZZZZ` → 404。16 hex で存在しない → 404。
5. アップロード後に `data/icons/` 配下にファイルが1つでき、`front_accounts.icon_id` に 16 hex が入る。`front_accounts` にパス列は無い。
6. ヘッダの HTML が `header-avatar-image` の img を持ち、初期文字と重ならない。
7. 新規スモーク `tools/test_tower_icon_upload.sh`（bash）全項目合格。既存スモーク（A の受け入れ 6 と同じ集合＋test_tower_user_profile）が全合格。
8. 適合: 版上げ後の `--self-test` 全件合格、PHP タワー適合 192/192。変更 PHP は全て `php -l` clean。
9. ワーカー報告を `docs/instructions/TOWER-M2-4B_worker-report.md` に書く。

## 作業規則

- 全ての bash は対象 repo の絶対パスへの `cd` で始める。repo 外へツールを使わない。
- commit / push / merge はしない。検証コードは repo 内に置く。
- PHP は C# へ写せる書き方で（設計 9.5）。
