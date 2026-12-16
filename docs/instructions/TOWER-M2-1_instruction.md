# TOWER-M2-1 (PHP): 初期化と初期登録 — 指示書

設計正本: `docs/tower/TOWER-M2_design.md`（MCT-0033 で受理済みの設計。以後はこのファイルを正本として読むこと）

## 範囲

- 第2章: `tower-bootstrap.ini` の読み（ini 形式、キー `bootstrap_user` / `bootstrap_password` / `bootstrap_enabled` の3つ）、新テーブル `tower_bootstrap_state`、初期資格情報の判定、初期化画面と未初期化画面。
- 第3.2章: `POST /{repository}.mewmew/api/v1/bootstrap/register` と `GET /{repository}.mewmew/api/v1/bootstrap/status`。
- 適合フィクスチャ: 設計 9.4 の decided item `tower-bootstrap-registration-v1` を追加し、フィクスチャの版を上げる。

## 確定している規則（設計の要約。詳細は正本）

- 初期資格情報は「管理者が1人も居ない」間だけ有効で、最初の管理者が登録された瞬間に恒久的に死ぬ（`tower_bootstrap_state.administrator_registered_at` で判定。管理者を削除しても復活しない。再有効化の経路は作らない）。
- ini ファイルが無い状態では既定値（boss/boss）を発動させない。DB には初期パスワードの平文・ハッシュとも保存しない。
- 登録 API: 管理者既存の判定は認証より前に行い `409 administrator_exists`。資格情報不一致は理由を区別せず `401`。ini 不在・無効時は `401 bootstrap_unavailable`。
- 初期化画面はフォーム無しの手順案内（curl 例つき）。管理者登録後は二度と出ない。
- パスワードハッシュは既存方式（ソルト16byte hex＋SHA-256）のまま。新方式を導入しない（設計 第10章 未決1 の推奨 (a)。boss の決定が違えば監査者が是正指示を出す）。

## 受け入れ（設計 9.2 M2-1 のスケッチ）

1. `tower-bootstrap.ini` が無い状態では `GET /{repo}.mewmew` が初期化画面（手順3項目と API 例を含む）を返し、登録フォームが無い。
2. `POST .../bootstrap/register` に boss/boss と `user_name=boss-admin` を載せる → 200、`role=boss` の行ができ、`session_token` が返る。
3. 同じ要求をもう一度 → `409 administrator_exists`（401 ではない）。
4. ファイル削除後 → 同じ要求が `401 bootstrap_unavailable`。
5. 管理者を削除しても 401 のまま（`administrator_registered_at` が立つ）。
6. `GET .../bootstrap/status` が登録前 `{"bootstrap_available":true,"administrator_registered":false}`、登録後 `false`/`true` を返す。

## 作業の規則（全 M2 チケット共通）

- 作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと（参照資料はリポジトリ内のコピーだけを使う）。
- 検証用の使い捨てコードはリポジトリ内の `tools/` かテストに置くこと。リポジトリ外に調査コードを作らないこと。
- PHP は C# へ写せる書き方で書くこと（設計 9.5: 動的型付けに依存する表現を使わない。ファイル名・クラス名・メソッド名は C# 写しと揃える前提で付ける）。
- 作業が終わるまでターンを終えないこと。完了時は `docs/instructions/TOWER-M2-1_worker-report.md` に報告（変更ファイル一覧、受け入れスケッチ各項の実測結果、迷った解釈）を書くこと。報告ファイルが出来ていない状態は未完了とみなす。
