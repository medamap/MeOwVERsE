# TOWER-M2-3A (PHP): ユーザー画面（/me と /users/{user_name}）— 指示書

MCT-0039（TOWER-M2-3）を MCT-0053 級に分解した前半。設計正本は `docs/tower/TOWER-M2_design.md` 第7章（7.1／7.3／7.5／7.6）。この指示書に書いた規則が要点の全てで、設計の該当章も併せて読むこと。

## 前提（実測済みの事実）

- TOWER-M2-1（初期化と初期登録）と TOWER-M2-2（利用者登録 API とロール）は完了済み。フロントのセッション認証（Cookie `mewmew_front_session`）と利用者 API（`POST/GET /api/v1/users` 等）が動いている。
- フロントの入口は `src/TowerPhp/Presentation/Front/FrontController.php`。画面の追加はここに経路を足す形で、先行例は初期化画面（handleBootstrapScreen）とロゴ配信（handleLogo）。
- 認証済み利用者は FrontAuthenticationService がセッションから解決し、FrontUser（user_name／display_name／role）として得られる。ロールは boss／top-auditor／auditor／worker／delegate-owner。
- 利用者のデータは Application 層の `src/TowerPhp/Application/Front/UserRegistrationService.php` 経由で得る。Presentation 層から DB を直接触らない（DDD + Onion の作法）。
- 描画は既存のレンダラとテーマの仕組みに乗せる。CSS クラスは既存のもの（`page`, `page-narrow`, `section`, `section-head`, `section-title`, `meta-list`, `meta-item`, `meta-label`, `meta-value`, `form-card`, `form-error` 等）を使い、新しい CSS の概念を作らない。ヘッダは既存の FrontHeader を使う。

## 範囲（このチケットでやること）

1. `GET /{repo}.mewmew/me`（自分の画面、表示のみ）
   - 未認証は **401**。
   - 認証済みは 200 で、自分のプロフィール（user_name・表示名・ロール）を表示する。
   - プロフィールの編集、bio、アイコン、自分のアクターの表示は **TOWER-M2-4 の範囲なので、このチケットでは実装しない**（設計 9.2: M2-4 が「利用者画面への反映」を担う）。
2. `GET /{repo}.mewmew/users/{user_name}`（他人の画面）
   - 未認証は **401**。認証済みで boss でない利用者は **403**（画面を見せない）。
   - boss は 200 で、対象利用者のプロフィール（user_name・表示名・ロール）だけを表示する。アクターの一覧は見せない。
   - 存在しない user_name は boss でも **404**。
3. 未登録のリポジトリ（タワーが知らない `{repo}`）では、どちらの経路も **404**。
4. 新規スモーク `tools/test_front_user_pages.sh`（bash で実行する形）で上記の全てを検証する。タワーの起動とサインインの流儀は `tools/test_front_login.sh` に倣う（シード済み boss の資格情報でフォームからサインインし Cookie を使う）。非 boss の利用者は boss セッションの API（`POST /api/v1/users`）で用意する。
5. ワーカー報告を `docs/instructions/TOWER-M2-3A_worker-report.md` に書く（変更ファイル・スモーク結果・回帰確認の結果）。このファイルの作成が完了条件。

## 範囲外（やらないこと）

- `/admin` 画面（後半チケット TOWER-M2-3B の範囲）。
- プロフィール編集・アイコンのアップロード・アクター登録 API・徽章（いずれも M2-4／M2-5）。
- 適合フィクスチャの変更（M2-1 の前例どおり、画面の追加はスモークで担保する。射影 JSON の形は変えない）。
- C# タワー（src/Tower/）の変更。

## 受け入れ条件（機械判定）

- 新規スモーク `tools/test_front_user_pages.sh` が全項目合格。
- 既存スモークが全て合格: test_front_pages／test_front_login／test_front_levels／test_front_header／test_front_theme／test_front_stages／test_front_cache／test_front_deleted_milestone／test_tower_bootstrap／test_tower_user_registration（フロント系は bash で実行）。
- 適合: self-test 515/515、新規 DB の PHP タワーで 192/192。
- C# スイート3種（Domain 721／Contract 502／E2E 411）が全緑。
- 変更した PHP ファイル全てが `php -l` で clean。

## 作業規則（厳守）

- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへは一切ツールを使わないこと。
- 検証用コードはリポジトリ内の tools/ か tests/ に置くこと。リポジトリ外に調査用コードを作らないこと。
- commit / push / merge はしないこと。`~/.local/bin` への再デプロイもしないこと。
- PHP は C# へ写せる書き方で書くこと（設計 9.5）。
- 設計に無い判断が要る場合は、推測で進めずワーカー報告に未決として書くこと。
- 作業が終わるまでターンを終えないこと。
