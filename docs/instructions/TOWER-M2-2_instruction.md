# TOWER-M2-2 (PHP): 利用者の登録 API とロール — 指示書

設計正本: `docs/tower/TOWER-M2_design.md`（MCT-0033 で受理済みの設計）

## 前提

TOWER-M2-1（初期化と初期登録）が完了していること。

## 範囲

- 第3.3章: `POST /{repository}.mewmew/api/v1/users`、利用者の一覧・詳細・更新・削除。
- 第3.5章: 権限表。ロールの追加 `delegate-owner`（既存 FrontUser 定数の体系に足す。worker の上位として包含）。
- 第3.6章: エラー code の追加。
- 第4章: アクター名前空間の導出規則（利用者の user_id から導出）のうち、このチケットの API が触る部分。
- 適合フィクスチャ: decided item `tower-user-registration-v1` と `tower-actor-namespace-v1` を追加し、版を上げる。

## 確定している規則（設計の要約。詳細は正本）

- 利用者登録ができるのは管理者（boss ロールのセッション）または boss 役 actor トークン。他ロールは `403 permission_denied`。
- **boss ロールは登録 API では作れない**（2人目以降の boss は PATCH による昇格で作る）。
- plain member ロールは作らない。
- パスワードハッシュは応答に含めない。ハッシュ方式は既存（ソルト＋SHA-256）のまま変更しない。
- 重複 user_name は `400 user_name_taken`。最後の管理者の削除は `409 last_administrator`。

## 受け入れ（設計 9.2 M2-2 のスケッチ）

1. 初期登録した管理者のセッションで `POST /api/v1/users` → 200、利用者ができ、`role=delegate-owner` を指定できる。
2. `delegate-owner` のセッションで同じ要求 → `403 permission_denied`（401 ではない）。
3. 管理者で `GET /api/v1/users` → 200、パスワードのハッシュが返らない。
4. 重複の user_name → `400 user_name_taken`。
5. 最後の管理者を削除 → `409 last_administrator`。

## 作業の規則（全 M2 チケット共通）

- 作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと。
- 検証用の使い捨てコードはリポジトリ内の `tools/` かテストに置くこと。
- PHP は C# へ写せる書き方で書くこと（設計 9.5）。
- 作業が終わるまでターンを終えないこと。完了時は `docs/instructions/TOWER-M2-2_worker-report.md` に報告（変更ファイル一覧、受け入れ各項の実測結果、迷った解釈）を書くこと。報告が無い状態は未完了とみなす。
