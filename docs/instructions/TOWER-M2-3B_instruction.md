# TOWER-M2-3B (PHP): 管理画面（/admin）— 指示書

MCT-0039（TOWER-M2-3）を MCT-0053 級に分解した後半。設計正本は `docs/tower/TOWER-M2_design.md` 第7章（7.1／7.4／7.6）。前提として TOWER-M2-3A（/me と /users/{user_name}）が完了していること。

## 前提（実測済みの事実）

- 利用者登録 API（`POST /api/v1/users`、`GET /api/v1/users`）は TOWER-M2-2 で実装済み。登録できるロールは delegate-owner／top-auditor／auditor／worker で、**boss は登録 API では作れない**。
- フロントの入口は `src/TowerPhp/Presentation/Front/FrontController.php`。認証は FrontAuthenticationService（セッション Cookie `mewmew_front_session` → FrontUser）。
- 利用者の操作は Application 層の `src/TowerPhp/Application/Front/UserRegistrationService.php` が担う。画面の POST は API と同じ Application の入口を呼ぶこと（画面専用の状態変更経路を作らない）。

## 範囲（このチケットでやること）

1. `GET /{repo}.mewmew/admin`（管理画面）
   - 未認証は **401**。認証済みで boss でない利用者は **403**（画面を見せない）。
   - boss は 200 で、(a) 利用者の一覧（user_name・表示名・ロール）と (b) 登録フォーム（user_name・パスワード・表示名・ロール選択。ロールの既定は delegate-owner、boss は選択肢に入れない）を表示する。
   - パスワードは画面に表示しない（登録フォームの入力欄だけ）。
2. `POST /{repo}.mewmew/admin/users`（登録フォームの投稿）
   - boss のセッションでのみ受け付ける（他は 403、未認証は 401）。
   - 処理は `POST /api/v1/users` と同じ Application の入口を使い、結果は同じになること。
   - 成功したら `/admin` へリダイレクトする。失敗（重複 user_name 等）したらフォームをエラー表示（`form-error`）付きで再表示し、落ちないこと。
3. 未登録のリポジトリでは **404**。
4. 新規スモーク `tools/test_front_admin_page.sh`（bash）で上記を検証する。特に「管理画面のフォームから登録した利用者が `GET /api/v1/users` の一覧に現れる」ことを含める。起動とサインインの流儀は `tools/test_front_login.sh` に倣う。
5. ワーカー報告を `docs/instructions/TOWER-M2-3B_worker-report.md` に書く。このファイルの作成が完了条件。

## 範囲外（やらないこと）

- アクターの一覧とアクター登録フォーム（アクター登録 API は TOWER-M2-4 の範囲。設計 7.4 のアクター節は M2-4 で反映する）。
- 利用者の編集・削除の画面（API は既にあるが、画面は設計の範囲外）。
- 適合フィクスチャの変更、C# タワー（src/Tower/）の変更。

## 受け入れ条件（機械判定）

- 新規スモーク `tools/test_front_admin_page.sh` が全項目合格。
- 既存スモークが全て合格（フロント系と test_tower_bootstrap／test_tower_user_registration、bash で実行）。
- 適合: self-test 515/515、新規 DB の PHP タワーで 192/192。
- C# スイート3種（Domain 721／Contract 502／E2E 411）が全緑。
- 変更した PHP ファイル全てが `php -l` で clean。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへは一切ツールを使わないこと。
- 検証用コードはリポジトリ内の tools/ か tests/ に置くこと。
- commit / push / merge はしないこと。`~/.local/bin` への再デプロイもしないこと。
- PHP は C# へ写せる書き方で書くこと（設計 9.5）。
- 設計に無い判断が要る場合は、推測で進めずワーカー報告に未決として書くこと。
- 作業が終わるまでターンを終えないこと。
