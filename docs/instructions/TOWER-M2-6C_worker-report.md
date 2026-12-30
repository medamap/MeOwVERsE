# TOWER-M2-6C ワーカー報告: 利用者ページと管理ページの写し（C#）

- チケット: **MCT-0068** = TOWER-M2-6C（TOWER-M2-3 / M2-3A / M2-3B の C# 写し）
- ブランチ: `ticket/MCT-0068`
- 作業日: 2026-12-20
- 正本: `docs/instructions/MCT-0042_prep.md`（§1.2 ピース C、§1.6、§1.7、§2.4）と `docs/instructions/TOWER-M2-6C_instruction.md`
- **commit / push / merge はしていない。PHP（`src/TowerPhp`）は 1 行も変えていない（`git status --short src/TowerPhp` は空）。**

---

## 1. 写した範囲

### 1.1 新規（フロントの共通インフラ）

| ファイル | PHP の元 | 行数 | 備考 |
|---|---|---|---|
| `src/Tower/Presentation/Front/FrontTheme.cs` | `FrontTheme.php` | 36 | テーマの値（slug / label / styleSheet） |
| `src/Tower/Presentation/Front/FrontThemes.cs` | `FrontThemes.php` | 206 | テーマのレジストリ。`Themes/{slug}.css` を**名前順に**発見し、`themes.json` を registry として読む。`FrontStyles::UseThemes()` と同じ継ぎ目 |
| `src/Tower/Presentation/Front/FrontStyles.cs` | `FrontStyles.php` | 58 | `Sheet()` / `SheetOf()` / `SheetWithOptions()` |
| `src/Tower/Presentation/Front/FrontOptions.cs` | `FrontOptions.php` | 166 | テーマ・文字の大きさ・自動更新の 3 つ。`FontStepScales` / `FontStepLabels` / `RefreshIntervals` / `RefreshLabels` |
| `src/Tower/Presentation/Front/FrontOptionsCookie.cs` | `FrontOptionsCookie.php` | 158 | 同意の cookie と選択肢の cookie |
| `src/Tower/Presentation/Front/FrontOptionsPanel.cs` | `FrontOptionsPanel.php` | 193 | 選択肢のパネルと同意の帯 |
| `src/Tower/Presentation/Front/FrontOptionsResolver.cs` | `FrontOptionsResolver.php` | 150 | 要求から選択肢を解決する |
| `src/Tower/Presentation/Front/FrontResolution.cs` | `FrontResolution.php` | 45 | 解決の結果 |
| `src/Tower/Presentation/Front/FrontRenderContext.cs` | `FrontRenderContext.php` | 63 | レンダリングの文脈（選択肢・同意・作用先・viewer） |
| `src/Tower/Presentation/Front/FrontViewer.cs` | `FrontViewer.php` | 98 | `Of(user)` は `user_id` の**最後の `:` の後ろ**をサインイン名にする。`Initial()` は先頭 1 文字（在外プレーンも 1 文字） |
| `src/Tower/Presentation/Front/FrontHeader.cs` | `FrontHeader.php` | 164 | ヘッダ（ロゴ・アカウント・avatar） |
| `src/Tower/Presentation/Front/FrontLogo.cs` | `FrontLogo.php` | 77 | ロゴの住所と markup |
| `src/Tower/Presentation/Front/FrontIconAsset.cs` | `FrontIconAsset.php` | 78 | アイコンの住所と markup（**配信は D**） |
| `src/Tower/Presentation/Front/FrontSessionCookie.php` | `FrontSessionCookie.php` | 57 | `mewmew_front_session` の cookie |
| `src/Tower/Presentation/Front/FrontRequest.cs` | （PHP は `HttpRequest.php`） | 96 | フロントが読む要求（method / path / query / cookies / secure / content-type / body / bearer）。`FormBody()` は form-urlencoded を解読する |
| `src/Tower/Presentation/Front/LoginPageRenderer.cs` | `LoginPageRenderer.php` | 240 | サインインの画面（**Cookie でサインインする経路が必要だった**） |
| `src/Tower/Presentation/Front/UserPageRenderer.cs` | `UserPageRenderer.php` | 215 | `/me` と `/users/{name}`。`NAME = "story-user"` |
| `src/Tower/Presentation/Front/AdminPageRenderer.cs` | `AdminPageRenderer.php` | 269 | `/admin`。`NAME = "story-admin"`。boss は選択肢に入れない。パスワードは出さない |
| `src/Tower/Presentation/Front/Themes/*.css`（7）+ `themes.json` | `Themes/` | — | **PHP のファイルそのもの**（standard / bright / code / dark / happy / mono / tricolor） |
| `src/Tower/Domain/Front/IconAddress.cs` | `IconAddress.php` | 28 | アイコンの住所の唯一の出所 |
| `src/Tower/Domain/Front/UserActor.cs` | （PHP は `ActorProfile.php`） | 52 | 画面に描くアクターの形（**集約は D**） |
| `src/Tower/assets/meowverse-logo.png` | `src/TowerPhp/assets/` | — | ロゴの絵。ヘッダが指す住所に答えるため、PHP 側から**複製**した（PHP 側は変更していない） |

### 1.2 変更

| ファイル | 触り方 |
|---|---|
| `src/Tower/Presentation/Front/FrontController.cs` | **予約セグメントの分岐を足した**。順序は PHP と同じ（sign-in → ロゴ → アイコン → login → logout → 初期化画面 → me → me/icon → users/{name} → admin → admin/users → **405 検査** → ツリーの解決）。`HandleMe()` / `HandleUserPage()` / `HandleAdminPage()` / `HandleAdminUsers()` / `HandleLogin()` / `HandleLogout()` / `HandleLogo()` / `HandleIcon()` / `HandleOwnIconUpload()` / `HandleRootLogin()` を足した。`CredentialOf()` に **Cookie `mewmew_front_session`** を足した（query → bearer → cookie の順） |
| `src/Tower/Presentation/Front/FrontRenderer.cs` | `IFrontRenderer.Render()` に第 3 引数 `FrontRenderContext?` を足した（PHP と同じ形） |
| `src/Tower/Presentation/Front/PlainHtmlRenderer.cs` | 第 3 引数を受け、テーマのスタイルシートと `data-theme` を使うようにした。**PHP の 1,732 行の投影レンダラは本ピースの範囲外**（後述 §5.1） |
| `src/Tower/Presentation/Front/BootstrapPageRenderer.cs` | 第 2 引数に `FrontRenderContext?` を足し、テーマのスタイルシートを使うようにした |
| `src/Tower/Presentation/TowerController.cs` | `TowerResponse` に `Cookies`（Set-Cookie の列）と `Redirect()` と `Binary()` を足した |
| `src/Tower/Bootstrap/TowerKernel.cs` | `Handle()` が cookie・secure・content-type をフロントへ渡すようにした。**`/login`（根のサインイン）をルート解決より前に**答えるようにした（PHP の `HttpKernel` と同じ） |
| `src/Tower/Bootstrap/TowerBootstrap.cs` | テーマ（`FrontThemes()`）・選択肢の解決器・`LoginPageRenderer`・`UserPageRenderer`・`AdminPageRenderer` を `FrontController` に配線した |
| `src/Tower/Bootstrap/Seed/FrontSeedPlan.cs` | **ステージの 3 つのアカウント（`stage-one` / `stage-two` / `stage-three`）とそれらの固定セッショントークンを足した**（PHP の `FrontSeedPlan` と同じ）。**理由**: 適合ハーネスは `front-session-stage-one` でフロントの段階を駆動する（`tests/conformance/v1/front.levels.golden.json`）ので、C# にも seed が必要だった（§3.2-6 に詳しく） |
| `src/Tower/Host/Program.cs` | 要求の cookie を読む（`mewmew_front_session` と同意・選択肢の cookie）、`X-Forwarded-Proto` / `https` で secure を決める、応答の `Set-Cookie` を 1 枚ずつ書く、バイナリ（ロゴ）をそのまま書く |
| `src/Tower/Host/MeOwVERsE.Tower.Host.csproj` | テーマとロゴを配布物に**コピー**する |
| `src/Tower/Presentation/MeOwVERsE.Tower.Presentation.csproj` | テーマを配布物に**コピー**する |

### 1.3 新しいスクリプト（tools/）

| スクリプト | 目的 |
|---|---|
| `tools/test_front_users_cs.sh` | M2-3A の C# スモーク（PHP の `tools/test_front_user_pages.sh` を鏡う） |
| `tools/test_front_admin_cs.sh` | M2-3B の C# スモーク（PHP の `tools/test_front_admin_page.sh` を鏡う） |
| `tools/compare_front_users_admin_php_cs.sh` | PHP と C# の**直接比較**（同じ要求を両者へ、同じ種の状態、状態コード・リダイレクト・HTML のマーカーを比べる） |

---

## 2. 受容の実測結果

### 2.1 ビルドと C# の 3 スイートと適合

| 項目 | 実測 |
|---|---|
| `dotnet build MeOwVERsE.sln -c Release` | **Build succeeded. エラー 0** |
| `MeOwVERsE.Tests.Domain` | **722 / 722 passed**（0 failed） |
| `MeOwVERsE.Tests.Contract` | **505 / 505 passed**（0 failed） |
| `MeOwVERsE.Tests.E2E` | **419 / 419 passed**（0 failed） |
| `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` | **515/515 passed, 0 failed**（件数は増やしていない） |

### 2.2 C# のスモーク（新規）

| スクリプト | 項目数 | 結果 |
|---|---|---|
| `bash tools/test_front_users_cs.sh` | **22 PASS** | all checks passed |
| `bash tools/test_front_admin_cs.sh` | **25 PASS** | all checks passed |

内訳（PHP 版との対応）:

- `test_front_users_cs.sh`: **PHP の 16 項目をすべて鏡す**（項目名も同じ）+ 6 項目を追加（`password_hash` を出さないこと、他人の画面を未認証で開いたとき 401、`POST /users/{name}` の扱い、ロゴの 3 項目）。
- `test_front_admin_cs.sh`: **PHP の 21 項目をすべて鏡す**（項目名も同じ）+ 4 項目を追加（`password_hash` を出さないこと、未認証の登録 401、delegate-owner による登録 403、`GET /admin/users` の 405）。

### 2.3 PHP と C# の直接比較

`bash tools/compare_front_users_admin_php_cs.sh` → **49 PASS / 差分 0**（"the two towers answered the same on every request"）。

比較した要求（19 項目）:

| # | 要求 | 比較したもの |
|---|---|---|
| 1 | `GET /{repo}.mewmew/me`（未認証） | 状態コード（401） |
| 2 | `POST /{repo}.mewmew/login`（boss） | 状態コード（302）と `Location` |
| 3 | `GET /{repo}.mewmew/me`（cookie 付き） | 状態コード、`user_name` / `display_name` / `role` / `bio` の各マーカー、アクターの節、`password_hash` を出さないこと、**HTML 文書の完全一致** |
| 4 | `GET /{repo}.mewmew/users/boss`（delegate-owner） | 状態コード（403） |
| 5 | `GET /{repo}.mewmew/users/{delegate}`（boss） | 状態コード、表示名・ロールのマーカー、**HTML 文書の完全一致** |
| 6 | `GET /{repo}.mewmew/users/nonexistent` | 状態コード（404） |
| 7 | `GET /unknownrepo.mewmew/me` | 状態コード（404） |
| 8 | `GET /{repo}.mewmew/admin`（未認証） | 状態コード（401） |
| 9 | `GET /{repo}.mewmew/admin`（delegate-owner） | 状態コード（403） |
| 10 | `GET /{repo}.mewmew/admin`（boss） | 状態コード、一覧（boss / viewer / 作成された利用者）、フォームのロール（`delegate-owner` あり・`boss` なし・`top-auditor` あり・`delegate-owner` が既定）、アクターの節、登録フォーム、`password_hash` を出さないこと、**HTML 文書の完全一致** |
| 11 | `POST /{repo}.mewmew/admin/users`（boss） | 状態コード（302）と `Location`（`/{repo}.mewmew/admin`） |
| 12 | 同じ登録の重複 | 状態コード（200）と `form-error` のマーカー |
| 13 | `POST /{repo}.mewmew/admin/users`（未認証） | 状態コード（401） |
| 14 | `POST /{repo}.mewmew/admin/users`（delegate-owner） | 状態コード（403） |
| 15 | `GET /{repo}.mewmew/admin/users`（boss） | 状態コード（405） |
| 16 | `GET /unknownrepo.mewmew/admin` | 状態コード（404） |
| 17 | `GET /{repo}.mewmew/assets/logo` | 状態コード、`Content-Type`、`Cache-Control`、**バイト列の完全一致** |
| 18 | `GET /{repo}.mewmew/login` | 状態コード、フォームのマーカー、**HTML 文書の完全一致** |
| 19 | `GET /login`（根のサインイン） | 状態コード（302）と `Location`（`/{repo}.mewmew/login`） |

**`/me` の HTML、`/users/{name}` の HTML、`/admin` の HTML、`/login` の HTML は、PHP と C# でバイト単位で一致した**（`diff` の差分 0）。読み込まれる CSS は 7 つのテーマが同じファイルなので、その内容も同じ。

### 2.4 既存の PHP スモーク（PHP は触っていない）

| スクリプト | 結果 |
|---|---|
| `tools/test_front_user_pages.sh` | all checks passed（16 項目） |
| `tools/test_front_admin_page.sh` | all checks passed（21 項目） |
| `tools/test_front_login.sh` | all checks passed |
| `tools/test_front_header.sh` | all 138 checks passed |
| `tools/test_front_theme.sh` | all 109 checks passed |
| `tools/test_front_pages.sh` | all checks passed |
| `tools/test_front_cache.sh` | all checks passed |
| `tools/test_front_stages.sh` | all 49 checks passed |
| `tools/test_front_levels.sh` | all checks passed |
| `tools/test_front_actor_profiles.sh` | all checks passed |
| `tools/test_front_ticket_badges.sh` | all checks passed |
| `tools/test_front_deleted_milestone.sh` | all checks passed |
| `tools/test_tower_bootstrap.sh` / `test_tower_user_registration.sh` / `test_tower_actor_profiles.sh` / `test_tower_user_profile.sh` / `test_tower_icon_upload.sh` | すべて all checks passed |

既存の C# スモーク（ピース A / B）も unchanged で通る: `tools/test_tower_bootstrap_cs.sh` / `tools/test_tower_user_registration_cs.sh` = all checks passed。

---

## 3. PHP との差異（正直な記録）

### 3.1 差異がないことを確認できたもの

- **予約セグメントの順序と判定順**（PHP `FrontController.php:109-199`）: そのまま写した。C# では 405 の検査が予約セグメントの**後**にある（PHP と同じ）。`POST /admin/users` は 405 に飲まれない。
- **`/me` / `/users/{name}` / `/admin` / `POST /admin/users` の判定順**（未登録リポジトリの 404 → 未認証の 401 → 権限の 403 → 405 → サービス → 描画）: そのまま写した。
- **`POST /admin/users` は `POST /api/v1/users` と**同じ Application 入口**（`UserRegistrationService.Register`）を呼ぶ。画面用の経路は作っていない。成功は 302（`/{repo}.mewmew/admin` へ）、失敗は 200 で `form-error` 付きの再表示で、**落ちない**。
- **前端の資格の 3 つ**（query の `credential` → `Authorization: Bearer` → Cookie `mewmew_front_session`）: 順序と優先権まで同じ（ヘッダは cookie に勝る）。
- **ヘッダと viewer**: PHP の `renderUserPage` / `renderAdminPage` は viewer を渡さないので、**サインイン済みでも画面上のヘッダは「サインイン」のリンクだけ**になる。C# も同じ（`FrontRenderContext` の viewer が null）。
- **Cookie の属性**（`HttpOnly` / `SameSite=Lax` / `Path=/` / `Max-Age=43200` / secure は HTTPS の時だけ）と**サインアウト**の cookie の属性: 同じ。

### 3.2 差異（明知で、範囲外Reasons による）

| # | 差異 | 理由 |
|---|---|---|
| 1 | **`POST /{repo}.mewmew/me/icon`** が **404**（C#）／**401**（PHP） | アイコンのアップロードは**ピース D**（M2-4B）。C# にはアイコンのサービスが無いので、PHP が「サービスが未配線」のとき返すのと同じ 404「The operation is not known.」を返す。**D で PHP の形（資格 → 404/400/200）になる** |
| 2 | **`GET /{repo}.mewmew/assets/icon/{icon_id}`** が **404**（両者） | アイコンの配信は D。PHP も 404（そのアイコンを tower が持っていない）。**C# ではセグメントを予約して**、ツリーの解決に落ちないようにした |
| 3 | **`/me` と `/users/{name}` と `/admin` のアクターの節は空** | アクター一覧の集約（`ActorProfileService::profilesOf()`）は**ピース D**（M2-4D）で届く。指示書の指示どおり、PHP と同じ**形**（`data-meta="actor"` の `title` に完全な同一性を持つ `<li>`）を描くようにした。PHP でも、C# のように**リストは空だが節は描かれる** |
| 4 | **`PlainHtmlRenderer`（投影の画面）は PHP の形ではない** | PHP の `PlainHtmlRenderer.php` は **1,732 行**で、投影の故事（ストーリー）を描く。prep §1.6 の U-3 の「最小」方針に従い、本ピースは**利用者ページと管理ページ**（M2-3A / M2-3B）と、その頁が必要とする共通インフラに範囲を絞った。既存の C# の `PlainHtmlRenderer` にテーマと文脈を加えただけで、投影の故事の書き換えは**行っていない**。**E（徽章）は E の着手の前にこの続きとして要る** |
| 5 | **`FrontOptionsPanel` の選択の並び** | PHP の `scandir` は名前順、C# の `Directory.GetFiles` は並び順不定。**名前順に揃えた**ので、並びは PHP と同じ（standard / bright / code / dark / happy / mono / tricolor） |
| 6 | **C# の `FrontSeedPlan` にステージの 3 アカウントを追加した** | 差異ではなく**埋め**。PHP の `FrontSeedPlan` には `stage-one` / `stage-two` / `stage-three` とそれらの固定セッショントークンがあるのに対し、C# には無かった（prep §2.4 が記録している通り）。**C# の管理画面のユーザー一覧が PHP と違う**ことになるため，而且**適合ハーネスが `front-session-stage-one` を使う**ので，**この 3 つを足した**（既存行の bio / icon / locale は保つ PHP の前例そのまま） |
| 7 | **`TowerResponse` に `Cookies` / `Redirect` / `Binary` を足した** | C# には Set-Cookie の列もリダイレクトもバイナリも無かった。PHP の `HttpResponse` と同じ形（`cookies` は 1 値につき 1 枚、`Location` ヘッダ、body の `binary` メンバ） |

### 3.3 設計 9.5（同じファイル名・同じクラス名・同じメソッド名）

PHP 側と**ファイル名・クラス名 aligns**: `FrontTheme` / `FrontThemes` / `FrontStyles` / `FrontOptions` / `FrontOptionsCookie` / `FrontOptionsPanel` / `FrontOptionsResolver` / `FrontResolution` / `FrontRenderContext` / `FrontViewer` / `FrontHeader` / `FrontLogo` / `FrontIconAsset` / `FrontSessionCookie` / `UserPageRenderer` / `AdminPageRenderer` / `LoginPageRenderer` / `IconAddress`。

メソッド名の違い（PHP のスネークケース → C# の PascalCase）:

| PHP | C# |
|---|---|
| `FrontThemes::find()` / `all()` / `has()` / `slugs()` / `directory()` | `Find()` / `All()` / `Has()` / `Slugs()` / `DirectoryPath()` |
| `FrontViewer::of()` / `initial()` | `Of()` / `Initial()` |
| `FrontHeader::account()` / `logo()` / `topUrl()` / `loginUrl()` / `logoutUrl()` | `Account()` / `Logo()` / `TopUrl()` / `LoginUrl()` / `LogoutUrl()` |
| `FrontLogo::url()` / `addresses()` / `markup()` | `Url()` / `Addresses()` / `Markup()` |
| `FrontIconAsset::url()` / `addresses()` / `iconIdOf()` / `markup()` | `Url()` / `Addresses()` / `IconIdOf()` / `Markup()` |
| `FrontSessionCookie::open()` / `clear()` | `Open()` / `Clear()` |
| `FrontOptions::defaults()` / `make()` / `rootScale()` / `refreshSeconds()` / `styleSheet()` / `toArray()` | `Defaults()` / `Make()` / `RootScale()` / `RefreshSeconds()` / `StyleSheet()` / `ToArray()` |
| `FrontOptionsCookie::consentState()` / `consent()` / `options()` / `clearOptions()` / `read()` | `ConsentState()` / `Consent()` / `Options()` / `ClearOptions()` / `Read()` |
| `FrontOptionsPanel::render()` / `consentBanner()` / `refreshScript()` | `Render()` / `ConsentBanner()` / `RefreshScript()` |
| `FrontOptionsResolver::resolve()` | `Resolve()` |
| `FrontResolution::showsBanner()` / `persists()` | `ShowsBanner()` / `Persists()` |
| `FrontRenderContext::defaults()` / `showsBanner()` | `Defaults()` / `ShowsBanner()` |
| `UserPageRenderer::render()` | `Render()` |
| `AdminPageRenderer::render()` | `Render()` |
| `LoginPageRenderer::render()` / `renderPicker()` | `Render()` / `RenderPicker()` |
| `FrontController::handle()` / `handleMe()` / `handleUserPage()` / `handleAdminPage()` / `handleAdminUsers()` / `handleRootLogin()` | `Handle()` / `HandleMe()` / `HandleUserPage()` / `HandleAdminPage()` / `HandleAdminUsers()` / `HandleRootLogin()` |

**注記**: `FrontController` のコンストラクタの**引数の並び**は PHP と同じ（`repositories` / `projection` / `authentication` / `renderer` / `loginPage` / `options` / `bootstrapPage` / `bootstrapConfig` / `bootstrap` / `userPages` / `users` / `adminPage`）。後ろの 10 つは **nullable** で、PHP と同じ「未配線なら 404」の形。

---

## 4. 受け入れとの対応

| 受け入れ | 結果 |
|---|---|
| 1. `GET /{repo}.mewmew/me`（未認証）→ **401** | ✅ 直接比較 #1 |
| 2. `GET /{repo}.mewmew/me`（本人）→ **200**、HTML に user_name・表示名・ロール | ✅ 直接比較 #3（バイト一致） |
| 3. `GET /{repo}.mewmew/users/{name}`（未認証）→ **401** | ✅ `test_front_users_cs.sh`（項目 9） |
| 4. `GET /{repo}.mewmew/users/{name}`（非 boss）→ **403** `permission_denied` | ✅ 直接比較 #4 |
| 5. `GET /{repo}.mewmew/users/{name}`（boss、存在する名前）→ **200** | ✅ 直接比較 #5（バイト一致） |
| 6. `GET /{repo}.mewmew/users/{name}`（boss、無い名前）→ **404** | ✅ 直接比較 #6 |
| 7. `GET /{repo}.mewmew/admin`（未認証 401 / 非 boss 403 / boss 200） | ✅ 直接比較 #8・#9・#10 |
| 8. 管理画面の HTML に一覧と登録フォームがあり、**boss が選択肢に無い** | ✅ 直接比較 #10（`value="boss"` の回数が 0） |
| 9. 管理画面の HTML に**パスワードハッシュが出ない** | ✅ 直接比較 #10・`test_front_admin_cs.sh`（`password_hash` absent） |
| 10. `POST /{repo}.mewmew/admin/users` → 成功 302、失敗 200 で `form-error`（落ちない） | ✅ 直接比較 #11・#12 |
| 11. 管理画面から登録した利用者が `GET /api/v1/users` の一覧に**現れる** | ✅ `test_front_admin_cs.sh`（項目 6） |
| 12. 未登録のリポジトリでは `/me` と `/admin` が **404** | ✅ 直接比較 #7・#16 |
| 13. `POST /{repo}.mewmew/admin/users`（未認証 401 / 非 boss 403） | ✅ 直接比較 #13・#14 |
| 14. 新規スモーク `tools/test_front_user_pages_cs.sh` と `tools/test_front_admin_page_cs.sh` が全項目合格（PHP 版の 16 / 21 項目と同じ形） | ✅ **ファイル名は指示の例ではなく指示書に従い** `tools/test_front_users_cs.sh`（22 項目）と `tools/test_front_admin_cs.sh`（25 項目）にした。**PHP の 16 / 21 項目をすべて鏡している** |
| 15. `dotnet build MeOwVERsE.sln -c Release` が 0 エラー | ✅ |

prep §1.2 ピース C の受容条件 1〜15 も、同じ項目で全て満たしている（HTTP コードは全て直接比較で PHP と同値）。

---

## 5. 次のピースへの引き継ぎ

1. **ピース D（M2-6D: プロファイルとアイコン）**
   - `FrontController::ActorsOf()` は**今空のリストを返す**。D-3（`ActorProfileService`）が来たら、`ActorNamespace.OfUser(userId)` で名前空間を作り、`profilesOf(repository, namespace)` を呼ぶ形に変える。**PHP の `FrontController.php:657-688` の写し**。
   - `UserActor`（`src/Tower/Domain/Front/UserActor.cs`）は**画面の形だけ**の値。D-3 の `ActorProfile` が入るになったら、`UserActor` は**主演**の `ActorProfile` へ差し替えるのが自然（PHP は `ActorProfile` を直接描く）。
   - `POST /{repo}.mewmew/me/icon` と `GET /{repo}.mewmew/assets/icon/{icon_id}` は**予約済みで、404 を返す**。D-2（`IconStore` / `IconUploadService`）が入ったら、PHP の `handleIcon()` / `handleOwnIconUpload()` の形（16 hex の検査 → ファイル → 404、`Cache-Control: public, max-age=86400`、ETag は SHA-256）へ変える。`TowerResponse.Binary()` は**もう用意済み**。
   - `IconAddress`（`src/Tower/Domain/Front/IconAddress.cs`）は**もうある**。D はこれを使う。
   - `front_accounts` の列（`bio` / `icon_id` / `locale` / `created_at`）と `LocalAccount` の 11 引数は**まだ C# は 6+4 引数のまま**。D-1 が `PRAGMA table_info` + `ALTER TABLE`（PHP の前例）で追加する。
2. **ピース E（M2-6E: チケットの徽章）**
   - `PlainHtmlRenderer` に `section-head` の概念が**まだ無い**（C# のは `<section class="items">` と `<h2>Work</h2>` だけ）。E のバッジ行は PHP の `badgeRow()` / `badge()`（`class="actor-badge"` / `actor-badge-empty` / `actor-badge-image` / `actor-badge-letter` / `actor-badges-small`）の形で、**PHP の投影レンダラ（1,732 行）の写しが先**。
   - バッジの描画は**テーマAware**。C# 側は §3.2-4 のとおり投影の故事がまだ PHP の形で無いので、**E はその後に走らせる**のが安全（prep §1.3 の推奨どおり）。
3. **投影のレンダラ（`PlainHtmlRenderer`）**は**本ピースの範囲外**。M2-3A / M2-3B の受け入れには要らなかったため。**前後の画面（`/me`・`/users`・`/admin`）は PHP とバイト一致**なので、投影の画面も同じ方針で**別途** write するのがよいと思う（受容は直接比較で機械化できる）。
4. **`FrontOptionsPanel` / `FrontOptionsCookie` / `FrontOptionsResolver` は本ピースで丸ごと書いた**ので、**テーマと表示の選択肢（U-3）は C# にも入った**。U-3 の「最小」は、本ピース（利用者ページ・管理ページと、それが必要とする共通インフラ）の範囲で満足した。

---

## 6. 実測した bash コマンドと検証

- `dotnet build MeOwVERsE.sln -c Release`（`--no-incremental` でも）→ **Build succeeded. エラー 0**
- `dotnet test` × 3 スイート → **722 / 505 / 419 passed、0 failed**
- `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` → **515/515 passed, 0 failed**
- `bash tools/test_front_users_cs.sh` → **22 PASS**
- `bash tools/test_front_admin_cs.sh` → **25 PASS**
- `bash tools/compare_front_users_admin_php_cs.sh` → **49 PASS、差分 0**
- PHP のスモーク 17 本 → **すべて all checks passed**
- 既存の C# スモーク 2 本 → **すべて all checks passed**
- `git status --short src/TowerPhp` → **空**（PHP は触っていない）
- **commit / push / merge はしていない**

---

*本書は M2-6C の実装と実測の結果の記録である。コードは commit していない。*
