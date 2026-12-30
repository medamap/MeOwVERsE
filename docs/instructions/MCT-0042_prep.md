# MCT-0042 下ごしらえ: TOWER-M2-6（C# タワーへの写し）の分割案と事前調査 digest

- 対象チケット: **MCT-0042** = TOWER-M2-6（C#: TOWER-M2-1〜5 の C# タワーへの写し）
- 正本: `docs/tower/TOWER-M2_design.md`（第2〜7章・9.2・9.3・9.4・9.5・第10章）と `docs/instructions/TOWER-M2-6_instruction.md`
- 本書は**調査のみ**の結果である。**コードは変更していない。commit / push / merge もしていない。**
- 作業日: 2026-12-20 ／ ブランチ: `ticket/MCT-0042`

---

## 0. 結論（先に読む部分）

**MCT-0042 は 5 ピースに分割できる。** 分割の切れ目は **PHP のチケット境界**そのもの（設計 9.2 の M2-1 / M2-2 / M2-3 / M2-4 / M2-5）であり、各境界は既に PHP 側で 1 チケット 1 セッションで実装し終えた**実績のある大きさ**（ワーカー報告に実測値がある）である。

| ピース | 略称 | 対応する PHP チケット | 大きさの見立て | 依存 |
|---|---|---|---|---|
| A | **M2-6A: 初期化と初期登録** | TOWER-M2-1 | 中 | なし |
| B | **M2-6B: 利用者登録 API とロール** | TOWER-M2-2 | 中 | A（管理者のセッションを要する） |
| C | **M2-6C: 利用者ページと管理ページ** | TOWER-M2-3 / 3A / 3B | **大** | B |
| D | **M2-6D: プロファイルとアイコン** | TOWER-M2-4 / 4A〜4D | **大** | B |
| E | **M2-6E: チケットの徽章** | TOWER-M2-5 | 中〜大 | D（`IconAddress` に依存） |

推奨の駆動順は **A → B → C → D → E**。設計 9.1 の順序（登録 → プロファイル → 徽章）に従う。

**重要な measurement（この分割の前提）**: 指示書 TOWER-M2-6 の受け入れ 1 は「C# の適合スイートが PHP と同じフィクスチャ（版を上げたもの）で通る」と書くが、**実測すると、PHP 側で M2-1〜5 が完了したにもかかわらず、適合フィクスチャには M2-1〜5 の API を叩くケースが 1 件も存在しない**（§2.4-(4) に実測）。M2-1〜5 が追加したのは **decided item（決定事項のテキスト）だけ**である。したがって **C# 側の実装を検出する適合ケースはない**。

このため **受容ゲートは「適合ハーネス」ではなく「スモーク」＋「PHP と C# の応答の直接比較」＋「StubTower への拡張」で組む必要がある**（§1.6「受容ゲートの現実」）。

**推奨するレーン**: ピース A / B は 1 プロンプトに収まる見込みで **Qwen4（64K コンテキストワーカー）**向き。ピース C と D は **PHP の写しに 1,732 行の HTML レンダラ差分**と **Push 経路の差分**が同時に含まれ、**MiniMax / テトラ / Cue / Muse Code**向き（§0.3）。

---

### 0.1 分割できない部分（不可分として同じピースに残すもの）

| 不可分なまとまり | 理由（実測） |
|---|---|
| **`actor-profile` kind の追加 と `IdentityKey` の追加** | PHP の `IdentityKey::of()`（`src/TowerPhp/Domain/Entries/IdentityKey.php:33-41`）は `MILESTONE`/`TICKET`/`DOMAIN` の 3 種類だけで、**内部形（kind\0domainId\0slug の 3 要素固定）**。`SqliteLedgerRepository::splitIdentityKey()`（`src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:212-219`）も 3 要素固定。kind と同一性キーは同時に変わる。 |
| **`actor-profile` の Push と `POST /api/v1/actors`** | 設計 5.7:「**登録は Push を通す**。**API はその Push の結果を返す**」。PHP は `ActorProfileService::pushProfile()`（`src/TowerPhp/Application/Front/ActorProfileService.php:430-458`）で `PushService::push()` を呼び、拒絶された結果を `invalid_request` に写している。受付と Push を分けると「Push の結果を返す」意味が失われる。 |
| **アイコンの検証・保存・配信** | 設計 5.4: `icon_id` = sha256 の先頭 16 hex、**ファイルは `data/icons/{icon_id}.{ext}`**（`src/TowerPhp/Infrastructure/Front/IconStore.php:66-72`）、**DB はパスを持たない**。導出規則が検証（16 hex 検査）と配信（拡張子判定）を直結させる。 |
| **利用プロファイルの列追加と `LocalAccount` の型変更** | 設計 5.2:「既存の表に列を足す。**新しい表を作らない**」。`LocalAccount` のコンストラクタは PHP で 11 引数（`src/TowerPhp/Application/Front/UserRegistrationService.php:158-170`）。列と型の変更は 1 単位。 |
| **`badges` の射影と `ProjectionItem` / `Projection` の往復** | 設計 6.3: `badges` は**認証済み閲覧者にだけ**付き、**キー自体**を出す。「認証済みの門」は `ProjectionService` の中にあり、**同じ射影の Cliff**で匿名と認証済みを分ける。門とデータの往復は分けると**鍵だけ出た空配列**のような中間状態が生まれる。 |

### 0.2 PHP 側の境界が既に持つ「不可分」

M2-4 は PHP 側で既に **4A / 4B / 4C / 4D** に分割済み（`docs/instructions/MCT-0040_prep.md:14-19`）。C# への写しは**その分割を尊重**するのが最小の偏差なので、本書も D を 4 個のサブピースに分ける（§1.5）。

### 0.3 レーン推奨（要約）

| ピース | 推奨レーン | 理由（実測） |
|---|---|---|
| A | **Qwen4** | PHP 側の M2-1 は新規 7 ファイル + 変更 4 ファイル（`docs/instructions/TOWER-M2-1_worker-report.md` §1.1-1.2）。写しは**同型**。 |
| B | **Qwen4** | PHP 側の M2-2 は新規 5 ファイル + 変更 4 ファイル（`docs/instructions/TOWER-M2-2_worker-report.md` §1.1-1.2）。写しは**同型**。 |
| C | **MiniMax / テトラ / Cue / Muse Code** | PHP のフロントは `PlainHtmlRenderer` **1,732 行** + テーマ 7 ファイル + `FrontHeader` + `FrontOptions*` + `FrontThemes` + `FrontStyles`（`src/TowerPhp/Presentation/Front/`）。C# 側は `PlainHtmlRenderer` **168 行**で、`FrontHeader`/`FrontViewer`/`FrontRenderContext`/`FrontOptions*`/`FrontThemes`/`FrontStyles`/`LoginPageRenderer`/`BootstrapPageRenderer`/`FrontLogo`/`FrontIconAsset` が**存在しない**。差分が**uralに大きい**（§2.4-(3)）。 |
| D | **MiniMax / テトラ / Cue / Muse Code** | 上記に加え、**multipart 解析の層が C# 側に無い**（`src/Tower/Host/Program.cs:87-92` は body を UTF-8 文字列で読むだけ）と、**Push の内容冪等性の検査が C# 側に無い**（C# に `src/Tower/Domain/Entries/IdentityKey.cs` が**存在しない**）。 |
| E | **Qwen4**（C と D の後） | PHP の M2-5 は新規 3 ファイル + 変更 26 ファイル（`docs/instructions/TOWER-M2-5_worker-report.md` §2.1-2.2）。**変更 26 は C# 側のレンダラ差分が主**なので、**C と D が終わってから**でよい。 |

---

## 1. 分割案

### 1.1 分割の根拠（何が不可分か）

§0.1 の表に加え、**測定済みの事実**：

1. **PHP 側の各 M2 チケットは既に 1 セッションで実装済み**である。ワーカー報告に実測値がある：
   - M2-1: `tools/test_tower_bootstrap.sh` **47 項目 PASS**（`TOWER-M2-1_worker-report.md` §2 冒頭）
   - M2-2: `tools/test_tower_user_registration.sh` **77 項目 PASS**（`TOWER-M2-2_worker-report.md` §3.1）
   - M2-4: `tools/test_tower_icon_upload.sh` **38 項目**、`tools/test_tower_actor_profiles.sh` **82 項目**、`tools/test_front_actor_profiles.sh` **44 項目**、`tools/test_tower_user_profile.sh` **22 項目**（`TOWER-M2-5_worker-report.md` §3.2-3.3）
   - M2-5: `tools/test_front_ticket_badges.sh` **63 項目 PASS**（同 §3.1）
   これらの**項目数がそのまま C# 側の受容期待値**になる（§1.6）。
2. **C# 側との差分が大きいため**、**PHP の境界 1 つ = C# のピース 1 つ**では C が肥大する。C は §1.5 の 4 分割を推奨する。
3. **設計 9.3 の規則**「C# の遅れが 1 ステージを超えないように、M2-1〜5 のどれかが進むごとに追従し、次のステージを始める前に追従させる」は、**A→B→C→D→E の順で 1 ピースずつ進める**ことで満たせる。**この順序を崩さない**（D は B の後、E は D の後）。

### 1.2 ピース一覧（推奨の駆動順）

---

#### ピース A — M2-6A: 初期化と初期登録（C# 写し）

**やること**

1. **Domain 層**（PHP の写し）:
   - `src/Tower/Domain/Bootstrap/BootstrapConfig.cs`（**新**）: ini 形式の読み（キー `bootstrap_user` / `bootstrap_password` / `bootstrap_enabled`）。**ファイル不在のときは既定値（boss/boss）を発動させない**（PHP `BootstrapConfig::holdsCredential()`、`src/TowerPhp/Domain/Bootstrap/BootstrapConfig.php:138`）。
   - `src/Tower/Domain/Bootstrap/BootstrapState.cs`（**新**）: `administrator_registered_at` / `bootstrap_used_at` の 1 行。
   - `src/Tower/Domain/Bootstrap/BootstrapStatus.cs`（**新**）: `bootstrap_available` / `administrator_registered` の 2 つだけ。
   - `src/Tower/Domain/Bootstrap/BootstrapRegistration.cs`（**新**）: 4 つの結果（`registered` / `administrator_exists` / `bootstrap_unavailable` / `invalid_request`）と理由 code。
2. **Application 層**: `src/Tower/Application/Bootstrap/BootstrapService.cs`（**新**）。PHP は `src/TowerPhp/Application/Bootstrap/BootstrapService.php:50-70` の 4 引数（`BootstrapStateStore` / `LocalAccountStore` / `IClock` / 設定の供給）。
3. **Infrastructure 層**:
   - `src/Tower/Infrastructure/Bootstrap/BootstrapStateStore.cs`（**新**）。**行は削除しない**（`administrator_registered_at` は COALESCE で最初の値を保つ。PHP `src/TowerPhp/Infrastructure/Bootstrap/BootstrapStateStore.php:57`）。
   - `src/Tower/Infrastructure/Bootstrap/BootstrapConfigProvider.cs`（**新**）。置き場所の解決順: 環境変数 `TOWER_BOOTSTRAP_CONFIG` → `src/TowerPhp/config/` → 実行時の作業ディレクトリの `./tower/`。**ウェブルートの下は絶対に見ない**（PHP `src/TowerPhp/Infrastructure/Bootstrap/BootstrapConfigProvider.php:26-32, 81`）。
4. **永続化**: `src/Tower/Infrastructure/Persistence/TowerDatabase.cs` の `Migrate()` に `tower_bootstrap_state` の `CREATE TABLE IF NOT EXISTS` を追加（`src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226` の末尾）。
5. **Presentation 層**:
   - `src/Tower/Presentation/TowerController.cs`: `bootstrap/register` と `bootstrap/status` を**認証より前**の分岐として追加（PHP `src/TowerPhp/Presentation/TowerController.php:114-117`）。C# の `Dispatch()` は `src/Tower/Presentation/TowerController.cs:83-107`。
   - `src/Tower/Presentation/Front/BootstrapPageRenderer.cs`（**新**）: 初期化画面（手順 3 項目と API 例）と未初期化画面。**登録フォームは置かない**（PHP `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php`、278 行）。
   - `src/Tower/Presentation/Front/FrontController.cs`: 初期化画面の分岐を追加（PHP `src/TowerPhp/Presentation/Front/FrontController.php:149-152`）。C# の `Handle()` は `src/Tower/Presentation/Front/FrontController.cs:66-130`。
6. **配線**: `src/Tower/Bootstrap/TowerBootstrap.cs` の `Build()`（`src/Tower/Bootstrap/TowerBootstrap.cs:64-91`）で `BootstrapConfigProvider` と `BootstrapService` を作り、`TowerController` と `FrontController` に渡す。

**やらないこと（範囲外）**

- 利用者登録 API（→ B）。
- 利用者ページ・管理ページ（→ C）。
- `front_accounts` の列追加（→ D）。

**触る C# ファイル**

| ファイル | 触り方 |
|---|---|
| `src/Tower/Infrastructure/Persistence/TowerDatabase.cs` | `Migrate()` の `CREATE TABLE IF NOT EXISTS tower_bootstrap_state (id INTEGER PRIMARY KEY, administrator_registered_at TEXT, bootstrap_used_at TEXT)`（`:110-226`）。**C# の `Migrate()` は冪等な `CREATE TABLE IF NOT EXISTS` の塊**なので追記だけで足りる。 |
| `src/Tower/Presentation/TowerController.cs` | `Dispatch()`（`:83-107`）の先頭に bootstrap の 2 操作の分岐。コンストラクタ（`:39-51`）に `?BootstrapService` と `?BootstrapConfigProvider` を**末尾に nullable で**足す（PHP `src/TowerPhp/Presentation/TowerController.php:70-71` と同じ形）。 |
| `src/Tower/Presentation/Front/FrontController.cs` | `Handle()`（`:66-130`）に初期化画面の分岐。コンストラクタ（`:49-56`）に `?BootstrapPageRenderer` / `?BootstrapConfigProvider` / `?BootstrapService` を nullable で追加。 |
| `src/Tower/Bootstrap/TowerBootstrap.cs` | `Build()`（`:64-91`）の配線。 |
| `src/Tower/Domain/Bootstrap/*.cs`（**4 新規**） | 上記 1. |
| `src/Tower/Application/Bootstrap/BootstrapService.cs`（**新**） | 上記 2. |
| `src/Tower/Infrastructure/Bootstrap/*.cs`（**2 新規**） | 上記 3. |
| `src/Tower/Presentation/Front/BootstrapPageRenderer.cs`（**新**） | 上記 5. |

**受容条件（機械判定できる形）**

1. `tower-bootstrap.ini` が無い状態で `GET /{repo}.mewmew` → **200**、HTML に手順 3 項目と API 例が含まれ、**登録フォーム（`<form>`）が無い**。
2. `POST /{repo}.mewmew/api/v1/bootstrap/register` に `bootstrap_user=boss` / `bootstrap_password=boss` / `user_name=boss-admin` → **200**、`front_accounts` に `role=boss` の行が**1 つ**できる、応答に `session_token` がある。
3. 同じ要求をもう一度 → **409** `administrator_exists`（**401 ではない**）。
4. ini ファイルを削除してから同じ要求 → **401** `bootstrap_unavailable`。
5. 管理者の行を削除してから同じ要求 → **401**（`administrator_registered_at` が立っている）。
6. `GET /{repo}.mewmew/api/v1/bootstrap/status` → 登録前 `{"bootstrap_available":true,"administrator_registered":false}`、登録後 `{"bootstrap_available":false,"administrator_registered":true}`。
7. **認証なしで** `POST .../bootstrap/register` → **401**（認証分岐より**前**に処理されるので、資格情報の不一致は 401）。
8. `PRAGMA table_info('tower_bootstrap_state')` に 3 列が現れる。
9. 新規スモーク `tools/test_tower_bootstrap_cs.sh` が全項目合格（**PHP 版の `tools/test_tower_bootstrap.sh` の 47 項目と同じ形**）。
10. `dotnet build MeOwVERsE.sln -c Release` が 0 エラー。

---

#### ピース B — M2-6B: 利用者登録 API とロール（C# 写し）

**やること**

1. **Domain 層**（PHP の写し）:
   - `src/Tower/Domain/Front/UserSummary.cs`（**新**）: `user_id` / `user_name` / `display_name` / `role` / `domain_ids` / `has_actors` / `stage` / `bio` の 8 メンバ。**ハッシュもセッションも持たない**（PHP `src/TowerPhp/Domain/Front/UserSummary.php:45-56`）。
   - `src/Tower/Domain/Front/UserOperationOutcome.cs`（**新**）: 理由 code 一式（`ok` / `unauthorized` / `permission_denied` / `invalid_request` / `user_name_taken` / `invalid_role` / `invalid_stage` / `not_found` / `last_administrator` / `self_delete_forbidden`）+ **HTTP ステータスへの写像**。
   - `src/Tower/Domain/Front/UserOperator.cs`（**新**）: **資格情報の 2 平面**（`PLANE_FRONT` / `PLANE_ACTOR`）。`ofUser()` / `ofActor()` / `userId()` / `role()` / `mayAdministerUsers()`（PHP `src/TowerPhp/Domain/Front/UserOperator.php:23-102`）。
   - `src/Tower/Domain/Front/ActorNamespace.cs`（**新**）: `ofUser()` / `ofActor()` / `ofActorIdentity()` / `identityOf()` / `isValid()` / `isValidActorId()`（PHP `src/TowerPhp/Domain/Front/ActorNamespace.php:18-138`）。**C# 側に同名クラスは無い**。
2. **ロール**: `src/Tower/Domain/Front/FrontUser.cs` に `RoleDelegateOwner = "delegate-owner"` を追加し、`ROLES`（既知のロール）と `REGISTERABLE_ROLES`（登録で指定できるロール。**`boss` は入らない**）と `IsAdministrator()`（`role == "boss"`）と `IsKnownRole()` / `IsRegisterableRole()` を足す。現状の C# は `RoleBoss`/`RoleTopAuditor`/`RoleAuditor`/`RoleOperator`/`RoleWorker`/`RoleViewer` の 6 個のみ（`src/Tower/Domain/Front/FrontUser.cs:14-29`）。
3. **Application 層**: `src/Tower/Application/Front/UserRegistrationService.cs`（**新**）。`register()` / `list()` / `detail()` / `update()` / `delete()` と定数（`PASSWORD_MINIMUM=8` / `PASSWORD_MAXIMUM=128` / `USER_NAME_MINIMUM=3` / `USER_NAME_MAXIMUM=32` / `DEFAULT_ROLE=delegate-owner`）と静的 `IsValidUserName()`（`^[a-z0-9][a-z0-9_-]*$`）と `IsValidPassword()`（PHP `src/TowerPhp/Application/Front/UserRegistrationService.php:37-68, 518-536`）。
   - **判定の順序**は docblock にある通り（PHP `:78-95`）: ①権限（403）②要求の形 ③user_name の重複 ④書き込み。
   - **権限の拒否は 403 `permission_denied`（401 ではない）**。
   - **重複 user_name は 400 `user_name_taken`**（409 ではない）。
   - **最後の管理者の削除は 409 `last_administrator`**。
   - `user_id` は `'user:' + $userName`（PHP `:157`）。
   - **応答にハッシュもセッションも入れない**（登録の応答は `session_token` を持たない。PHP `:172` → `summaryOf()`）。
4. **永続化**: `src/Tower/Infrastructure/Front/LocalAccountStore.cs` に `Delete(string userId)` を追加し、**その利用者のセッションを全部消す**（PHP `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php` の `delete()`。設計 3.3.5・8.7）。
   - 既存の `All()`（`:36-55`）/ `Find()`（`:61-65`）/ `Save()`（`:71-91`）はそのまま使う。
5. **Presentation 層**: `src/Tower/Presentation/TowerController.cs` に `handleUsers()` / `handleUserRegister()` / `handleUserList()` / `handleUserDetail()` / `handleUserUpdate()` / `handleUserDelete()` / `userError()` と、**資格情報を 2 平面から解決する** `operatorOf()` を追加。
   - C# の `Dispatch()`（`src/Tower/Presentation/TowerController.cs:83-107`）は**現状 always 機械平面の `Authenticate(bearer)` を先に呼ぶ**ので、users の分岐は**認証より前**に置く必要がある（PHP `src/TowerPhp/Presentation/TowerController.php:123-126`）。
   - `TowerController` のコンストラクタ（`:39-51`）に `?UserRegistrationService` と `?FrontAuthenticationService` を nullable で追加。
6. **配線**: `src/Tower/Bootstrap/TowerBootstrap.cs` の `Build()` で `UserRegistrationService` を作り、`TowerController` に渡す。**`FrontAuthenticationService` も渡す**（2 平面の資格のため。PHP `src/TowerPhp/Bootstrap/TowerBootstrap.php:146-160`）。

**やらないこと（範囲外）**

- `front_accounts` の列追加と `LocalAccount` の型変更（→ D）。
- 利用者ページ・管理ページ（→ C）。
- `actor-profile` の Push（→ D）。

**触る C# ファイル**

| ファイル | 触り方 |
|---|---|
| `src/Tower/Domain/Front/UserSummary.cs`（**新**） | 上記 1. |
| `src/Tower/Domain/Front/UserOperationOutcome.cs`（**新**） | 上記 1. |
| `src/Tower/Domain/Front/UserOperator.cs`（**新**） | 上記 1. |
| `src/Tower/Domain/Front/ActorNamespace.cs`（**新**） | 上記 1. |
| `src/Tower/Domain/Front/FrontUser.cs` | ロールの追加（`:14-29`）と `IsAdministrator()` / `IsKnownRole()` / `IsRegisterableRole()`。 |
| `src/Tower/Application/Front/UserRegistrationService.cs`（**新**） | 上記 3. |
| `src/Tower/Infrastructure/Front/LocalAccountStore.cs` | `Delete()` の追加（`:36-91` の末尾）。 |
| `src/Tower/Presentation/TowerController.cs` | `Dispatch()` の users 分岐（`:83-107`）+ ハンドラ群 + `operatorOf()`。コンストラクタ（`:39-51`）。 |
| `src/Tower/Bootstrap/TowerBootstrap.cs` | 配線（`:64-91`）。 |

**受容条件（機械判定できる形）**

1. 初期登録した管理者のセッションで `POST /{repo}.mewmew/api/v1/users`（`{"user_name":"u1","password":"...","role":"delegate-owner"}`）→ **200**、`front_accounts` に 1 行できる、`role=delegate-owner`。
2. `delegate-owner` のセッションで同じ要求 → **403** `permission_denied`（**401 ではない**）。
3. 管理者で `GET /{repo}.mewmew/api/v1/users` → **200**、応答の各要素に**パスワードハッシュのキーが無い**（`password_hash` / `password` の不在を確認）。
4. 重複の `user_name` → **400** `user_name_taken`。
5. 最後の管理者を `DELETE /{repo}.mewmew/api/v1/users/{name}` → **409** `last_administrator`。
6. `role: "boss"` を指定した登録 → **400** `invalid_role`（**boss は登録 API では作れない**）。
7. `user_name` の文法違反（"A" / 33 文字以上 / "a/b"）→ **400** `invalid_request`。
8. **認証なしで** `POST /api/v1/users` → **401**。
9. `DELETE` で**自分のセッション**を消す → **409** `self_delete_forbidden`。
10. `DELETE` した利用者の**セッション**で `GET /api/v1/users` → **401**（セッションも一緒に消える）。
11. 新規スモーク `tools/test_tower_user_registration_cs.sh` が全項目合格（**PHP 版の 77 項目と同じ形**）。
12. `dotnet build MeOwVERsE.sln -c Release` が 0 エラー。

---

#### ピース C — M2-6C: 利用者ページと管理ページ（C# 写し）

> **このピースは PHP の M2-3 / 3A / 3B に相当するが、PHP 側との差分が最も大きい**。§0.3 の通り強いレーン向き。

**やること**

1. **フロントの共通インフラを C# に**:

   | PHP のファイル | C# 做的事 | 備考 |
   |---|---|---|
   | `src/TowerPhp/Presentation/Front/FrontHeader.php`（181 行） | `src/Tower/Presentation/Front/FrontHeader.cs`（**新**） | **C# 側に存在しない**。ヘッダ（avatar・viewer 名）は C# の `PlainHtmlRenderer` に**まだ無い**。 |
   | `src/TowerPhp/Presentation/Front/FrontViewer.php` | `src/Tower/Presentation/Front/FrontViewer.cs`（**新**） | **C# 側に存在しない**。`iconId` は D-2 / D-4 で使う。 |
   | `src/TowerPhp/Presentation/Front/FrontRenderContext.php` | `src/Tower/Presentation/Front/FrontRenderContext.cs`（**新**） | **C# 側に存在しない**。レンダラの第 3 引数。 |
   | `src/TowerPhp/Presentation/Front/FrontThemes.php` + `FrontStyles.php` + `Themes/*.css`（7 ファイル） | **要判断**（U-3） | テーマ機構の**丸ごと**移植は C の値をuphugabyte 超える。 |
   | `src/TowerPhp/Presentation/Front/FrontOptions*.php`（4 ファイル）+ `LoginPageRenderer.php` + `PlainHtmlRenderer.php`（1,732 行） | **要判断**（U-3） | 同上。 |

2. **画面**:
   - `src/Tower/Presentation/Front/UserPageRenderer.cs`（**新**）: `/me` と `/users/{user_name}`。**既存 CSS クラスだけ**（`page` / `page-narrow` / `section` / `section-head` / `section-title` / `meta-list` / `meta-item` / `meta-label` / `meta-value` / `form-card` / `form-error`）。
   - `src/Tower/Presentation/Front/AdminPageRenderer.cs`（**新**）: `/admin`（利用者の一覧 + 登録フォーム）。**パスワードは画面に出さない**。
   - `src/Tower/Presentation/Front/FrontController.cs`: `handleMe()` / `handleUserPage()` / `handleAdminPage()` / `handleAdminUsers()` と、`/me`・`/users/{name}`・`/admin`・`/admin/users` の**予約セグメント分岐**（PHP `src/TowerPhp/Presentation/Front/FrontController.php:157-180`）。
     - **分岐は木称作前**に置く（C# の `Handle()` は `src/Tower/Presentation/Front/FrontController.cs:84-92` で先に `FrontResolver.Resolve()` を呼ぶ）。
     - **`GET` 以外は 405** の検査は**予約セグメントの処理のあと**（PHP `:182-184`）。C# の現状は**逆**（`:76-79`）。
   - **POST `/admin/users` は `POST /api/v1/users` と同じ Application 入口を呼ぶ**（画面専用の状態変更経路を作らない。設計 7.4 / M2-3B 指示書）。
3. **C# の `PlainHtmlRenderer` の拡張**: `IFrontRenderer`（`src/Tower/Presentation/Front/FrontRenderer.cs:12-27`）の**シグネチャが変わる**（PHP は `render(array $projection, string $title, ?FrontRenderContext $context = null)`、C# は `Render(IReadOnlyDictionary<string, object?> projection, string title)`）。
4. **配線**: `src/Tower/Bootstrap/TowerBootstrap.cs` の `FrontRenderer()`（`:109`）と `Build()`（`:87-88`）。

**やらないこと（範囲外）**

- `front_accounts` の列追加（→ D-1）。
- アイコン・アクタープロファイル（→ D-2 / D-3）。
- 徽章（→ E）。
- **PHP のテーマ 7 色・表示オプション Cookie・`FrontOptionsPanel` の丸ごと移植**（→ U-3 の判断）。

**受容条件（機械判定できる形）**

1. `GET /{repo}.mewmew/me`（**未認証**）→ **401**。
2. `GET /{repo}.mewmew/me`（本人セッション）→ **200**、HTML に `user_name`・表示名・ロールが出る。
3. `GET /{repo}.mewmew/users/{name}`（**未認証**）→ **401**。
4. `GET /{repo}.mewmew/users/{name}`（**非 boss**）→ **403** `permission_denied`。
5. `GET /{repo}.mewmew/users/{name}`（**boss**、存在する名前）→ **200**。
6. `GET /{repo}.mewmew/users/{name}`（**boss**、**存在しない**名前）→ **404**。
7. `GET /{repo}.mewmew/admin`（**未認証**）→ **401**、（**非 boss**）→ **403**、（**boss**）→ **200**。
8. `GET /{repo}.mewmew/admin`（boss）の HTML に**利用者の一覧**と**登録フォーム**があり、フォームのロールの選択肢に **`boss` が無い**。
9. `GET /{repo}.mewmew/admin` の HTML に**パスワードハッシュ**が出ない（`password_hash` の不在）。
10. `POST /{repo}.mewmew/admin/users`（boss、フォーム投稿）→ 成功なら **302**（`/admin` へリダイレクト）、失敗なら **200** で `form-error` を含む HTML（**落ちない**）。
11. 管理画面から登録した利用者が `GET /api/v1/users` の一覧に**現れる**（画面と API が同じ結果）。
12. **未登録のリポジトリ**では `/me` と `/admin` が **404**。
13. `POST /{repo}.mewmew/admin/users`（**未認証**）→ **401**、（**非 boss**）→ **403**。
14. 新規スモーク `tools/test_front_user_pages_cs.sh` と `tools/test_front_admin_page_cs.sh` が全項目合格（**PHP 版の `test_front_user_pages.sh` 16 項目 / `test_front_admin_page.sh` 21 項目と同じ形**）。
15. `dotnet build MeOwVERsE.sln -c Release` が 0 エラー。

---

#### ピース D — M2-6D: プロファイルとアイコン（C# 写し）

> **MCT-0040 の分割（M2-4A〜4D）を尊重して 4 つのサブピースに分ける**。各サブピースは §0.1 の不可分条件を満たす。

##### D-1（M2-4A 相当）: 利用者プロファイルの列

- `src/Tower/Infrastructure/Persistence/TowerDatabase.cs`: `front_accounts` の CREATE 定義（`:211-218`）に `bio` / `icon_id` / `locale` / `created_at` を追加。**既存 DB への不足分だけの追加**が必要（C# の `Migrate()` は `CREATE TABLE IF NOT EXISTS` だけなので、`PRAGMA table_info` による追加が要る。PHP の前例 `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:265-279`）。
- `src/Tower/Infrastructure/Front/LocalAccount.cs`: コンストラクタ（`:24-33`）に `bio` / `iconId` / `locale` / `createdAt` を追加。
- `src/Tower/Infrastructure/Front/LocalAccountStore.cs`: `All()`（`:36-55`）の SELECT → `LocalAccount` 映射、`Save()`（`:71-91`）の INSERT/ON CONFLICT の列挙。
- `src/Tower/Domain/Front/UserSummary.cs`（B で新規）と `src/Tower/Application/Front/UserRegistrationService.cs`（B で新規）に `bio` を運ぶ。**`bio` の上限は 500 文字**（PHP `src/TowerPhp/Application/Front/UserRegistrationService.php:65, 138-145, 303-310`）。**超えたときの拒否は `invalid_request`**（PHP の実測値。設計に reason code は無いが PHP が `invalid_request` を使っている）。
- `src/Tower/Presentation/Front/UserPageRenderer.cs`（C で新規）に `bio` の行。
- **受容**: `PRAGMA table_info('front_accounts')` に 4 列が現れる／既存行の値が変わらない／`POST /api/v1/users` に `bio` を載せると `GET /api/v1/users/{name}` の応答に載る／`PATCH /api/v1/users/{name}` で `bio` が変わる／`/me` の HTML に `bio` が出る／`bio` が 501 文字なら **400 `invalid_request`**。

##### D-2（M2-4B 相当）: アイコンのアップロードと配信

- **C# に multipart 解析の層が無い**（`src/Tower/Host/Program.cs:87-92` は body を UTF-8 文字列で読むだけ）。**ASP.NET Core の `Request.Form` を使えるか、宿主の管を触るか**は要判断（U-2）。
- `src/Tower/Domain/Front/FrontIcon.cs`（**新**）: `FormatPng` / `FormatJpeg` / `PngMagic` / `JpegMagic` / `MaximumBytes=524288` / `MaximumWidth=512` / `MaximumHeight=512` / `IdLength=16` / `IdOf()` / `Extension()` / `ContentType()` / `IsAcceptable()` / `Of()` / `FormatOf()` / `HasKnownMagic()` / `IsValidId()`（PHP `src/TowerPhp/Domain/Front/FrontIcon.php:20-185`）。
  - **C# には `getimagesizefromstring` の等価物がない**。`System.Drawing` / `SkiaSharp` / 手書きのヘッダパーサの**どれを使うか**は要判断（U-2）。
- `src/Tower/Infrastructure/Front/IconStore.cs`（**新**）: `DirectoryName="icons"` / `PngExtension="png"` / `JpegExtension="jpg"` / `PathOf()` / `Write()` / `Read()`（PHP `src/TowerPhp/Infrastructure/Front/IconStore.php:22-118`）。**置き場所は `data/icons/{icon_id}.{ext}`**。
- `src/Tower/Application/Front/IconUploadService.cs`（**新**）: `ReasonInvalidIcon="invalid_icon"` / `FieldName="icon"` / `Upload()` / `UploadActor()`（PHP `src/TowerPhp/Application/Front/IconUploadService.php:35-135`）。
- `src/Tower/Domain/Front/IconUploadOutcome.cs`（**新**）: `ok` / `permissionDenied` / `notFound` / `invalidIcon`。
- `src/Tower/Domain/Front/IconAddress.cs`（**新**）: **アイコンの住所の唯一の出所**（PHP `src/TowerPhp/Domain/Front/IconAddress.php`）。射影と配信がずれないようにするためのもの（E も依存する）。
- `src/Tower/Presentation/Front/FrontIconAsset.cs`（**新**）: `AssetSegment` / `IconSegment` / `MaxAge=86400` / `Url()` / `Addresses()` / `IconIdOf()` / `Markup()`（PHP `src/TowerPhp/Presentation/Front/FrontIconAsset.php:23-94`）。
- `src/Tower/Presentation/Front/FrontController.cs`: `assets/icon/{icon_id}` の経路追加（PHP `src/TowerPhp/Presentation/Front/FrontController.php:127-129`）。**PATH は 3 セグメント**（`assets` / `icon` / `{icon_id}`）。
- **C# の `TowerResponse` にバイナリ输出的形が無い**（`src/Tower/Presentation/TowerController.cs:444-498` は `Dictionary<string, object?>` の body だけ）。**PHP の `HttpResponse::binary()`（`src/TowerPhp/Infrastructure/Http/HttpResponse.php:41-44`）に相当する形が要る**（U-2）。
- **受容**: `POST /{repo}.mewmew/api/v1/users/{name}/icon` に 512 KiB 以下の PNG → **200** + `icon_id` が `^[0-9a-f]{16}$`／512 KiB 超・非 PNG・GIF・SVG・512×512 超 → **400 `invalid_icon`**／`GET /{repo}.mewmew/assets/icon/{icon_id}` → **200**・bytes 一致・`Content-Type: image/png`・`Cache-Control: public, max-age=86400`・**ETag あり**／**認証なしで** 200／16 hex でない `icon_id` → **404**（**ファイルを開かない**）／`data/icons/` にファイルが**1 つ**できる／`front_accounts` に**パス列が無い**（`PRAGMA table_info` で確認）。

##### D-3（M2-4C 相当）: アクタープロファイル（`actor-profile` kind と Push、`POST /api/v1/actors`）

- `src/Tower/Domain/Entries/EntryKind.cs`: `ActorProfile = "actor-profile"` を追加し、`Known`（`:28-32`）にも追加。
- **C# に `IdentityKey` が無い**（`src/Tower/Domain/Entries/IdentityKey.cs` は存在しない）。PHP の `IdentityKey`（`src/TowerPhp/Domain/Entries/IdentityKey.php:33-41`）を**そのまま写す**（`ofMilestone` / `ofTicket` / `ofDomain` + `actor-profile` の第 4 型）。
  - **`actor-profile` の同一性は `namespace` + `actor_id` の組**（設計 5.5）。**内部形は 3 要素固定**なので、**4 要素に拡張するか**、**identity key を持たない**（毎 Push が新エントリ）にするかは**未決**（U-4）。
- `src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs`: `DomainOfEntry()`（`:227-244`）に `actor-profile` の**帰属なし**（`domain_id = null`）の規則を追加。現状は `Node` / `Event` だけが帰属なし（`:243`）。
- **`src/Tower/Application/Push/PushService.cs` に内容冪等性の検査が無い**（PHP の `PushService::inspect()` は `IdentityKey::of()` による内容冪等性を持つ。`src/TowerPhp/Application/Push/PushService.php:186-189`）。**C# 側の PushService を PHP と同じ検査の順に揃える必要**がある（U-5 と直結）。
- `src/Tower/Domain/Front/ActorProfile.cs`（**新**）: `namespace` / `actorId` / `displayName` / `bio` / `iconId` / `kind` / `ownerUserId` / `createdAt` / `updatedAt` と `Identity()` / `ToWire()` / `ToPayload()` / `OfEntry()`（PHP `src/TowerPhp/Domain/Front/ActorProfile.php:25-147`）。
- `src/Tower/Domain/Front/ActorProfileOutcome.cs`（**新**）: `ok` / `permissionDenied` / `invalidRequest` / `notFound`。
- `src/Tower/Application/Front/ActorProfileService.cs`（**新**）: `Register()` / `Update()` / `List()` / `ProfileOf()` / `ProfilesOf()` と**同一性集約**（PHP `src/TowerPhp/Application/Front/ActorProfileService.php:44-538`）。
  - **Push を通す**（PHP `:430-458`）。**C# の `PushService.Push()` の引数は `ILedgerRepository` + `AuthenticatedCaller` + `IReadOnlyList<Entry>`**（`src/Tower/Application/Push/PushService.cs:33-34`）。`AuthenticatedCaller` は `nodeId` / `actorId` / `scopeDomainIds`（`src/Tower/Domain/Auth/AuthenticatedCaller.cs:16-21`）。
  - **エントリの id は `actor-profile:{namespace}:{actor_id}:{moment}:{nonce}`**（PHP `:516-522`）。
- `src/Tower/Presentation/TowerController.cs`: `ACTORS` 定数と `dispatch()` の分岐、`handleActors()` / `handleActorRegister()` / `handleActorUpdate()` / `handleActorDetail()` / `handleActorList()` / `actorError()`（PHP `src/TowerPhp/Presentation/TowerController.php:59, 150-153, 620-826`）。
- `src/Tower/Domain/Front/ActorNamespace.cs`（B で新規）に `IsValidActorId()`（1〜32 文字）を**必ず**入れる。
- **受容**: `POST /{repo}.mewmew/api/v1/actors`（boss セッション、`{"actor_id":"writer","display_name":"Writer"}`）→ **200**、応答が `{"status":"ok","actor_id":"actor:{ns}:writer","namespace":"...","display_name":"Writer"}` の形／`GET /{repo}.mewmew/api/v1/pull?since=0` の `entries` に **kind `actor-profile`** が**見える**／payload が `namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` / `owner_user_id` の形／**別の所有者**が同じ `actor_id` を登録 → **別のアクター**（`actor_id` 列が違う）／**自分の名前空間の外** → **403 `permission_denied`**／`actor_id` の文法違反 → **400 `invalid_request`**／**認証なしで** → **401**／`PATCH /{repo}.mewmew/api/v1/actors/{ns}/{id}` → **200** で**新しいエントリが積まれる**（旧エントリは消えない）／`POST /{repo}.mewmew/api/v1/actors/{ns}/{id}/icon` → **200** + `icon_id`。

##### D-4（M2-4D 相当）: 利用者画面と所有者画面への反映

- `src/Tower/Presentation/Front/UserPageRenderer.cs`（C で新規）に**自分のアクターの一覧**（`/me`）と**所有者のアクターの一覧**（`/users/{name}`）。表示は `writer`（`delegate-1`）の形、ツールチップ（`title` 属性）に完全な同一性（設計 4.3）。
- `src/Tower/Application/Front/UserRegistrationService.cs`（B で新規）の `summaryOf()` の `actorCount` を**実数**にする（PHP は M2-4D で 0 固定から実数に変わった。`src/TowerPhp/Application/Front/UserRegistrationService.php:437, 452-470`）。
- **受容**: `/me`（本人）の HTML に自分のアクターの `writer` と `delegate-1` が載り `title` に `actor:{ns}:writer` が載る／`/users/{name}`（boss）に所有者のアクターが載る／**他人のアクターは `/me` に出ない**／`user_name` の**完全一致**でない表示は無い。

---

#### ピース E — M2-6E: チケットの徽章（C# 写し）

**やること**

1. `src/Tower/Domain/Front/ProjectionBadge.cs`（**新**）: `RoleCreator="creator"` / `RoleOperator="operator"` / `RoleWorker="worker"` / `RoleAuditor="auditor"` / `RoleTopAuditor="top-auditor"`、`ROLES`（順序固定）、日本語の `LABELS`、`Label()` / `IsEmpty()` / `ToWire()` / `FromWire()`（PHP `src/TowerPhp/Domain/Front/ProjectionBadge.php:23-140`）。
2. `src/Tower/Application/Front/TicketBadgeService.cs`（**新**）: `BadgesOf()` / `BadgesOfIdentity()`。**最新勝ち**で読む（PHP `src/TowerPhp/Application/Front/TicketBadgeService.php:39-215`）。
   - **起票者** = 最新の `ticket` エントリの `actor_id`。
   - **オペレータ** = その payload の `operator`。
   - **ワーカー** = その payload の `report` オブジェクトの `actor`。
   - **監査者** = `verdicts` 配列のうち `stage != final_audit` の**最新**の verdict の `actor`。
   - **トップ監査者** = `verdicts` 配列のうち `stage == final_audit` かつ `decision == accept` の**最新**の verdict の `actor`。
   - **表示名とアイコンは `ActorProfileService::ProfilesOf()` から**（完全同一性で引く）。
3. `src/Tower/Domain/Front/ProjectionItem.cs`: `badges` メンバと `ToWire()` の**往復**。**`badges` は空配列ならキー自体を出さない**（PHP `src/TowerPhp/Domain/Front/ProjectionItem.php:113-120`）。
4. `src/Tower/Domain/Front/Projection.cs`: **トップレベル**の `badges` メンバ。**チケットの射影にだけ**載る（PHP `src/TowerPhp/Domain/Front/Projection.php`）。
5. `src/Tower/Application/Front/ProjectionService.cs`: バッジサービスの注入と、**認証済みの門**（匿名にはキー自体を出さない）。
6. `src/Tower/Presentation/Front/PlainHtmlRenderer.cs`: **チケットのページ**の `section-head` の直後と、**一覧の行**の**縮小版**の行にバッジを描く。CSS クラスは `.actor-badge` / `.actor-badges`（`.badge` は**既存**の公開ビュー／認証ビューのクラスとして**既に使われている**ので使わない。PHP `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php:221`）。
7. **テーマ**: PHP は 7 テーマ全部に色を与えている（`src/TowerPhp/Presentation/Front/Themes/standard.css:117-152` に `actor-badges` / `actor-badge` / `actor-badge-letter` / `actor-badge-image` / `actor-badge-empty` / `actor-badges-small`）。**C# にテーマ機構が無い**ので、C の判断（U-3）に依存。
8. **受容**: 射影の `badges` が 5 個で順序が `creator,operator,worker,auditor,top-auditor`／**匿名**の射影に `badges` キーが**無い**（`items[]` / `unassigned[]` も）／**認証済み**には在る／`report` が無いとき**ワーカーのバッジが空**（`actor_id` が null）／`verdicts` に `stage: final_audit`・`decision: accept` があるとき**トップ監査者**のバッジが点く／payload に `operator` があるとき**オペレータ**のバッジが点く／**同じ actor が起票者とトップ監査者ならバッジは 2 つ**／**バッジの行の HTML** に `actor-badge` と `actor-badge-empty` が出る／**一覧の行**にも縮小版が出る。

---

### 1.3 分割の最終形（推奨）

```
MCT-0042 (TOWER-M2-6)
├── A: M2-6A 初期化と初期登録          （PHP: TOWER-M2-1）      小〜中   依存なし
├── B: M2-6B 利用者登録 API とロール   （PHP: TOWER-M2-2）      中       依存: A
├── C: M2-6C 利用者ページと管理ページ   （PHP: TOWER-M2-3A/3B）  大       依存: B
├── D: M2-6D プロファイルとアイコン     （PHP: TOWER-M2-4A〜4D）  大       依存: B
│   ├── D-1: 利用者プロファイルの列
│   ├── D-2: アイコンのアップロードと配信
│   ├── D-3: アクタープロファイル（kind と Push、POST /api/v1/actors）
│   └── D-4: 利用者画面と所有者画面への反映
└── E: M2-6E チケットの徽章             （PHP: TOWER-M2-5）      中〜大   依存: D（IconAddress）
```

**C と D の並列可否**: C と D は**どちらも B に依存するが互いに依存しない**。ただし **C# のコードは両方に `PlainHtmlRenderer` と `FrontController` を触る**（C がレンダラの拡張、D-4 がレンダラへのアクター一覧の追加）ので、**同一ファイルへの同時編集は衝突する**。**推奨は C → D の直列**（D-4 が C のレンダラを前提にする）。

**サブピースの推奨レーン**: D-1 / D-2 / D-4 は 1 プロンプトに収まる見込み（**Qwen4**向き）。**D-3 だけ**が Push 経路・同一性集約・未決 U-4 を抱えて**大きい**ので、**強いレーン**（MiniMax / テトラ / Cue / Muse Code）が妥当。

### 1.4 分割の代替案（記録する）

| 案 | 評価 |
|---|---|
| **X1: PHP の 5 チケットそのまま 5 ピース**（A/B/C/D/E） | **採用**。MCT-0040 の分割（MCT-0040 は M2-4 を 4 ピースに割った）と違い、**M2-6 の方が分割粒度は大きい**ので、**M2-4 の 4 分割は D の中だけに効かせる**。 |
| **X2: PHP の 5 チケットを 1 ピースにまとめる** | **却下**。設計 9.3 の「C# の遅れが 1 ステージを超えない」規則に**反する**。**A だけ**を先行させる案は**妥当**（§1.5）。 |
| **X3: 「受容ゲート」を作るピース」を独立させる** | **採用しない**。§1.6 の受容ゲートは**スモーク**で足りるため、コードのピースを割らない。 |
| **X4: C# 側を「棱」ごとに切る**（投影 / API / 画面） | **却下**。**同じファイル・同じ型**が **M2 の 3 つの段にまたがる**（例: `ProjectionItem` は M2-4 の `badges` と M2-5 の `badges` の**両方**に、**M2-3 の `Projection` の形**にも関与する）。割ると**型の変更が複数ピースに分散**する（設計 9.5「同じファイル名・同じクラス名・同じメソッド名」を C# へ写す前提でも不利）。 |

### 1.5 「先行させる」案（設計 9.3 の追従規則）

MCT-0042 は **PHP 側が M2-1〜5 まで完了した状態**の写しなので、**「M2-1〜5 のどれかが進むごとに追従する」**という設計 9.3 の規則は、**本チケットの内部で A→B→C→D→E の直列**になる。ただし**監査者が PHP 側で新しい M2 チケットを進めた場合**は、本チケットの該当ピースを**割り込んで**先に走らせる必要がある。**この割り込みの順序を監査者が決められるように、各ピースは他ピースから独立にビルド可能**にしておく（= **1 ピース = 1 ブランチ**）。

### 1.6 受容ゲート（指示書の受け入れ 1 の現実）

**測定した事実**:

1. 適合フィクスチャ `tests/conformance/v1/front.golden.json` の `decided_items` には **M2-1〜5 の decided item が 6 個 already ある**（`:37` bootstrap-registration / `:42` user-registration / `:47` actor-namespace / `:73` icon-upload / `:78` actor-profile-entry / `:82` ticket-badges）。
2. **しかし**、フィクスチャ 9 ファイルの**ケース**の中に、**M2-1〜5 の API を叩くものが 1 件も無い**（`api/v1/users` / `api/v1/bootstrap` / `api/v1/actors` / `me/icon` / `assets/icon` / `badges` の**リテラル**を検索して確認。§2.4-(4)）。**`badges` は `front.golden.json` の `decided_items` のテキストの中にしか無い**（`:83`）。
3. `--self-test` の実測は **515/515 passed**（§2.4-(4)）。
4. `StubTower` は**バッジを持たない**（`tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs:933-949` の projection 構築に `badges` が無い）。`--verify-harness` の defect 一覧（`tests/conformance/ConformanceHarness/Presentation/Program.cs:94`）に **badges の defect が無い**。
5. `StubTower` の `KnownKinds`（`:748-753`）に **`actor-profile` が無い**。`MalformationOf()`（`:702-710`）は `KnownKinds` に無い kind を**拒否**する（`:706`）。

**帰結**:

- **指示書の受け入れ 1**（「C# の適合スイートが PHP と同じフィクスチャ（版を上げたもの）で通る」）は、**既に今通っている**（515/515 で、**PHP と C# のどちらに対しても**）。**C# の実装を検出しない**。
- **指示書の受け入れ 2**（「TOWER-M2-1 の受け入れ 1〜6 が C# で同じ結果を出す」）は、**スモークで判定する**必要がある。
- **受容ゲートは 3 つ**:
  1. **PHP と C# の**応答の**直接比較**（同じ要求を両者に当てて**同じ応答**を比べる）。これが**唯一の**意味のある受容判定になる（U-15）。
  2. **C# 用の bash スモーク**（`tools/test_*_cs.sh`）。PHP 版のスクリプトの**項目を鏡う**。
  3. **C# の適合スイート**（`--self-test`）は**回帰ゲート**（壊していないことの確認）として使う。**件数は増やさない**（`tools/bump_conformance_fixture_version.py` を使う必要なし）。

### 1.7 全体共通の受容条件

- 各ピース: **新規 C# スモーク `tools/test_<name>_cs.sh`（bash）が全項目合格**（§1.2 の項目数を**PHP 版と鏡う**）。
- **PHP と C# の応答の直接比較**が**受容の核心**（§1.6）。
- 既存 PHP スモークが**全て合格**（コードは PHP を触らないので**当然**。ただし `src/Tower/` を触るので `tools/test_front_cache.sh` を見る）。
- 適合: `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` が **515/515**（**件数は増やさない**）。
- `dotnet build MeOwVERsE.sln -c Release` が **0 エラー**。
- C# の既存 3 スイート（Domain / Contract / E2E）が**全緑**（M2-3A / M2-3B / M2-5 の指示書が要求している。`docs/instructions/TOWER-M2-3A_instruction.md:44-48`）。
- **PHP は触らない**（M2-6 は C# のみ。`docs/instructions/TOWER-M2-6_instruction.md:12`）。
- **同じファイル名・同じクラス名・同じメソッド名**（設計 9.5）。

---

## 2. ピースごとの事前調査 digest

> **確度についての注意**: 以下は `grep` と実読で**確認した**事実のみ。**推測は 1 つも書いていない**。確認できなかったものは §4 の未決に列挙した。

### 2.1 全体（5 ピース共通）

#### (1) 指示書と設計の要点（圧縮）

- **指示書**（`docs/instructions/TOWER-M2-6_instruction.md`、26 行）:
  - 範囲: `src/Tower/` へ M2-1〜5 の全機能を写す（**ブートストラップと初期登録、利用者登録 API とロール、ユーザーページと管理ページ、プロフィールとアイコン、チケットの徽章**）。
  - **ファイル名・クラス名・メソッド名は PHP 側と揃える**（設計 9.5）。
  - 受け入れ 1: 「C# の適合スイートが PHP と同じフィクスチャ（版を上げたもの）で通る」。受け入れ 2: 「TOWER-M2-1 の受け入れ 1〜6 が C# で同じ結果を出す」。
  - 規則: bash コマンドは `cd ... &&` で始める／dotnet は `zsh -lc` で包み `NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US` を付ける／使い捨てコードは `tools/` かテストに置く／**commit / push / merge しない**／完了時は `docs/instructions/TOWER-M2-6_worker-report.md` に報告。
- **設計 9.3**: 「**TOWER-M2-1〜5 は PHP、TOWER-M2-6 は C# の写し（5 つをまとめて）とする**。→ ただし、C# の遅れが 1 ステージを超えないようにするため、TOWER-M2-6 は M2-1〜5 のどれかが進むごとに追従する。次のステージを始める前に追従させる」。
- **設計 9.5**: 「PHP 側で C# に写せない書き方（動的な型付けに依存する表現等）を使わない。**同じファイル名、同じクラス名、同じメソッド名**を使う」。
- **設計 9.4**: M2-1〜5 が追加する decided item は **6 個**（bootstrap-registration / user-registration / actor-namespace / actor-profile-entry / icon-upload / ticket-badges）。**すべて既に `front.golden.json` にある**（§1.6）。
- **設計 第10章 の未決**: 1（ハッシュ方式 → (a) 既存のまま）、2（payload 内の actor 参照の書き換え → (a) 書き換えない）、3（アイコンの移動 → (a) 塔ローカルのまま）、4（`actor:boss` の特別扱い → (a) `actor:boss` だけ）、5（repository 分割時のプロファイルの所属 → (a) owner が居る repository が正本）、6（`/me` の未認証 → **(a) 401**）、7（`delegate-owner` の呼称）。

#### (2) PHP 側（写しの元）の全体構造

| 事実 | 位置 |
|---|---|
| PHP タワーは `Application` / `Bootstrap` / `Domain` / `Infrastructure` / `Presentation` の**5 層**、C# も同じ構成を持つ | `src/TowerPhp/`（113 ファイル）vs `src/Tower/`（obj を除いて 65 ファイル） |
| PHP の `TowerBootstrap::kernel()` が composition root | `src/TowerPhp/Bootstrap/TowerBootstrap.php:89-175` |
| C# の `TowerBootstrap::Build()` が composition root | `src/Tower/Bootstrap/TowerBootstrap.cs:64-91` |
| PHP の `TowerController::__construct` は**後ろ 6 つが nullable** | `src/TowerPhp/Presentation/TowerController.php:70-75` |
| C# の `TowerController::__construct` は**全部必須**（nullable なし） | `src/Tower/Presentation/TowerController.cs:39-51` |
| PHP の `FrontController::__construct` は**後ろ 10 つが nullable** | `src/TowerPhp/Presentation/Front/FrontController.php:84-99` |
| C# の `FrontController::__construct` は**全部必須**（4 引数） | `src/Tower/Presentation/Front/FrontController.cs:49-56` |

#### (3) C# 側の現状（何が無いのか）

| 事実 | 位置 |
|---|---|
| **C# に `IdentityKey` が無い**（`src/Tower/Domain/Entries/IdentityKey.cs` は存在しない）。PHP にはある | `src/TowerPhp/Domain/Entries/IdentityKey.php:33-41` |
| **C# の `PushService` に内容冪等性の検査が無い**。検査順は ①形 ②可視性の権限 ③id の重複 ④sha256 ⑤スコープ ⑥権限 ⑦名前衝突 ⑧凍結 ⑨状態遷移 ⑩claim epoch → `Append()` | `src/Tower/Application/Push/PushService.cs:70-186` |
| **PHP の `PushService::inspect()` は内容冪等性（`IdentityKey`）の検査を**持つ**（検査順は docblock `src/TowerPhp/Application/Push/PushService.php:71-90`） | 同 `:186-189`, `:253-260` |
| **C# の `ILedgerRepository` に `TicketIdentity` / `LedgerIdentity` が無い**。PHP には `ticketIdentity()` / `ticketIdentities()` / `milestoneIdentities()` / `milestoneIdentity()` / `entriesOfTicket()` がある | C#: `src/Tower/Domain/Repositories/ILedgerRepository.cs`（`Milestones()` `:85` / `Tickets()` `:92` / `StateOfTicket()` `:99` / `MilestoneOfTicket()` `:106` / `LabelsOfTicket()` `:113` のみ）。PHP: `src/TowerPhp/Domain/Repositories/ILedgerRepository.php:138, 155, 186, 203, 213` |
| **C# の `ILedgerRepository` に `findByIdentityKey()` が無い**。PHP にはある | PHP: `src/TowerPhp/Domain/Repositories/ILedgerRepository.php:50` |
| **C# の `Entry` は `JsonElement` の payload を持つ**（PHP は `array`）。`CanonicalJson.Sha256(JsonElement)` がある | `src/Tower/Domain/Entries/Entry.cs:28-40`, `src/Tower/Domain/Entries/CanonicalJson.cs:32-33` |
| **C# の `ProjectionItem` に `badges` が無い**。`level` / `instruction` も無い | `src/Tower/Domain/Front/ProjectionItem.cs:28-44` |
| **C# の `ProjectionService` は PHP より著しく単純**。PHP は 1,600 行超（`ticketProjection()` / `history()` / `totals()` / `levelOfTarget()` / `effectiveLevel()` / `capOfStage()` / `unassigned()` / `badgesOfItem()` 他有）、C# は 244 行で `Nodes()` / `Milestones()` / `Items()` のみ | C#: `src/Tower/Application/Front/ProjectionService.cs:23-244`。PHP: `src/TowerPhp/Application/Front/ProjectionService.php`（`project()` `:90` / `cutsNothing()` `:181` / `ticketProjection()` `:324` / `totals()` `:1042` / `badgesOfItem()` `:979`） |
| **C# の `FrontController` に予約セグメントが無い**（`sign-in` だけ）。PHP には `login` / `logout` / `me` / `users` / `admin` / `icon` がある | C#: `src/Tower/Presentation/Front/FrontController.cs:35`（`SignInSegment` のみ）、`:71-79`。PHP: `src/TowerPhp/Presentation/Front/FrontController.php:64-82` |
| **C# の `FrontController.Handle()` は予約セグメントを処理する前に** `method != "GET"` で 405 を返す**。PHP は**予約セグメントの処理のあとに** 405 を検査する（`POST /admin/users` を通すため） | C#: `src/Tower/Presentation/Front/FrontController.cs:76-79`。PHP: `src/TowerPhp/Presentation/Front/FrontController.php:157-184` |
| **C# の `TowerResponse` にバイナリの形が無い**。body は `Dictionary<string, object?>` で、PHP には `HttpResponse::binary()` がある | C#: `src/Tower/Presentation/TowerController.cs:444-498`。PHP: `src/TowerPhp/Infrastructure/Http/HttpResponse.php:41-44` |
| **C# の `TowerResponse` にリダイレクトの形が無い**。PHP には `HttpResponse::redirect()` がある | PHP: `src/TowerPhp/Infrastructure/Http/HttpResponse.php:64` |
| **C# の Host は body を UTF-8 文字列として読む**。**multipart を解釈する層が無い** | `src/Tower/Host/Program.cs:87-92`（`ReadBody`） |
| **C# の `TowerDatabase.Migrate()` は `CREATE TABLE IF NOT EXISTS` の塊**で、**既存 DB への列追加の機構が無い** | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226` |
| C# の `front_accounts` の CREATE 定義は `user_id` / `user_name` / `password_hash` / `display_name` / `role` / `domain_ids` の 6 列（**`stage` が無い**） | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:211-218` |
| **C# の `LocalAccountStore` に `Delete()` が無い**（PHP にはある） | C#: `src/Tower/Infrastructure/Front/LocalAccountStore.cs`（`All` `:36` / `Find` `:61` / `Save` `:71` / `OpenSession` `:102` / `OpenSessionWithToken` `:118` / `UserOfSession` `:145`） |
| **C# の `LocalAccount` は 6 引数**（PHP は 11） | C#: `src/Tower/Infrastructure/Front/LocalAccount.cs:24-33` |
| **C# の `FrontUser` に `delegate-owner` が無い**。`ROLES` 相当も無い | `src/Tower/Domain/Front/FrontUser.cs:14-29`（`RoleBoss` / `RoleTopAuditor` / `RoleAuditor` / `RoleOperator` / `RoleWorker` / `RoleViewer` のみ） |
| **C# の `FrontUser` に `IsAdministrator()` が無い**（`MayAdminister()` は `MaySetVisibility()` の別名） | `src/Tower/Domain/Front/FrontUser.cs:70-73` |
| **C# の `FrontUser` に `stage` / `iconId` が無い** | 同 `:41-49` |
| **C# の `FrontSeedPlan` は boss と viewer の 2 アカウントだけ**（PHP は boss / viewer + 3 つの stage アカウント） | `src/Tower/Bootstrap/Seed/FrontSeedPlan.cs:60-79`。PHP: `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php:96-137` |
| C# の `LocalAccountProvider` は**セッショントークン**で認証する | `src/Tower/Infrastructure/Front/LocalAccountProvider.cs:45-56` |
| **C# の `FrontController.CredentialOf()` はクエリの `credential` → bearer の 2 つ**。PHP は**3 つ**（クエリ → `Authorization: Bearer` → Cookie `mewmew_front_session`） | C#: `src/Tower/Presentation/Front/FrontController.cs:182-190`。PHP: `src/TowerPhp/Presentation/Front/FrontController.php:1192-1210` |
| **C# の `PlainHtmlRenderer` は 168 行**で、**`<html>` だけの素の HTML**。ヘッダ・フッタ・テーマ・バッジが無い | `src/Tower/Presentation/Front/PlainHtmlRenderer.cs:18-127` |
| **C# に `FrontHeader` / `FrontViewer` / `FrontRenderContext` / `FrontOptions*` / `FrontThemes` / `FrontStyles` / `LoginPageRenderer` / `BootstrapPageRenderer` / `FrontSessionCookie` / `FrontIconAsset` / `FrontLogo` が無い** | `src/Tower/Presentation/Front/`（`FrontController.cs` / `FrontRenderer.cs` / `PlainHtmlRenderer.cs` / `FrontRoute.cs` のみ） |
| **C# の `TowerKernel.Handle()` は `/api` を含むパスは API へ、それ以外はフロントへ** | `src/Tower/Bootstrap/TowerKernel.cs:42-52`, `:58-64` |
| C# の `Route.Parse()` が **API の operation 名**を返す | `src/Tower/Presentation/Route.cs`（`TowerController.Handle()` `:64` が使う） |

#### (4) 適合ハーネスとフィクスチャ（実測）

| 事実 | 位置 |
|---|---|
| **`--self-test` の実測値は 515/515 passed** | 実測（`zsh -lc 'NUGET_PACKAGES=... dotnet run --project tests/conformance/ConformanceHarness -- --self-test'` → `conformance: 515/515 passed, 0 failed (target self-test)`） |
| フィクスチャの版は **1.8.3** | `tests/conformance/v1/manifest.json:2` |
| manifest は **9 ファイル**、`cases` 分别是 33 / 32 / 8 / 7 / 8 / 24 / 11 / 26 / 76 | `tests/conformance/v1/manifest.json:12-67` |
| **`front.golden.json` の `decided_items` は 14 個**。M2 系の 6 個は `:37`（bootstrap-registration）/ `:42`（user-registration）/ `:47`（actor-namespace）/ `:73`（icon-upload）/ `:78`（actor-profile-entry）/ `:82`（ticket-badges） | `tests/conformance/v1/front.golden.json:13-16`（`decided_items` 始まり）、各 ID の行 |
| **`decided_items` のテキストは具体的**（例 `tower-icon-upload-v1` は「`data/icons/{icon_id}.{ext}`」「16 hex」「`Cache-Control: public, max-age=86400`」「ETag は SHA-256」「16 hex でないなら 404 でファイルを開かない」を**明文で**決めている） | `tests/conformance/v1/front.golden.json:73` |
| **`tower-actor-profile-entry-v1` も具体的**（「`actor-profile` の kind」「帰属なし」「payload の 7 メンバ」「namespace は要求が名指ししない」「actor id は 1〜32 文字」「`permission_denied` 403」「`unauthorized` 401」「`invalid_request` 400」「PATCH は追記」「actor のアイコンの POST」） | `tests/conformance/v1/front.golden.json:78` |
| **`tower-ticket-badges-v1` も具体的**（「5 つの badge」「順序」「`role`/`actor_id`/`label`/`display_name`/`icon_url`」「空の役も badge」「**認証者にだけ** `badges` キー」「匿名にはキー自体が無い」） | `tests/conformance/v1/front.golden.json:83` |
| **M2-1〜5 の API を叩くケースは無い**。`front.golden.json` の 26 ケースは全て `GET /front.mewmew...`（ルーティングと射影） | `tests/conformance/v1/front.golden.json`（`cases`） |
| `front.levels.golden.json` の 76 ケースも**開示レベルの射影**で、M2 の API を叩かない | `tests/conformance/v1/front.levels.golden.json` |
| `StubTower` は**バッジを持たない**。射影の構築（`:933-949`）に `badges` が無い | `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs:933-949` |
| `StubTower` の `KnownKinds`（`:748-753`）に **`actor-profile` が無い**。`MalformationOf()`（`:702-710`）は `KnownKinds` に無い kind を**拒否**する（`:706`） | 同 `:748-753`, `:706` |
| `StubTower` の `IdentityKeyOf()`（`:719-742`）は `milestone` / `ticket` / `domain` の 3 種類だけ | `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs:719-742` |
| `StubTower` は **`/api/` を含むパスに 404 を返す**（`:126-130`）。front のページ（`/me` 等）は `HandleFront()` に落ちるが、`ResolveTarget()` は `segments[0] == "api"` だけを弾く（`:1374`）ので、`/me` は**ツリーの解決で 404** になる | `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs:126-130`, `:1374` |
| `--verify-harness` の defect 一覧は **15 個**。badges / icons / users / actors / bootstrap の defect は**無い** | `tests/conformance/ConformanceHarness/Presentation/Program.cs:94` |
| ハーネスの**層構造**: Domain（正規形・フィクスチャの型）／Application（読み込み・評価・実行・自己検査）／Infrastructure（HTTP 送信・参照タワー）／Presentation（CLI） | `tests/conformance/README.md`（「層構造」の節） |
| ハーネスの入口は `Program.Main()`。`--stub` は `StubTower` を立てて**同じハーネスを**実行する | `tests/conformance/ConformanceHarness/Presentation/Program.cs:53, 115-160` |
| `ConformanceRunner` は**各 golden ファイルが自分のリポジトリを持つ**前提で、**setup エントリを先に push してから**ケースを流す | `tests/conformance/ConformanceHarness/Application/ConformanceRunner.cs:29-83` |
| 適合の走らせ方（README）: `--self-test` / `--verify-harness` / `--base-url http://127.0.0.1:5080 --token ... --scope-token ...`。**終了コード** 0=全件通過、1=失敗、2=環境の問題 | `tests/conformance/README.md`（「実行」の節） |

#### (5) PHP 側のスモーク（写しの受容期待値）

| スモーク | 項目数（実測: M2-5 ワーカー報告 §3.2-3.3） | 場所 |
|---|---|---|
| `tools/test_tower_bootstrap.sh` | **47** | `docs/instructions/TOWER-M2-1_worker-report.md` §2 |
| `tools/test_tower_user_registration.sh` | **77** | `docs/instructions/TOWER-M2-2_worker-report.md` §3.1 |
| `tools/test_front_user_pages.sh` | **16** | `docs/instructions/TOWER-M2-5_worker-report.md` §3.2 |
| `tools/test_front_admin_page.sh` | **21** | 同 |
| `tools/test_tower_user_profile.sh` | **22** | 同 §3.3 |
| `tools/test_tower_icon_upload.sh` | **38** | 同 |
| `tools/test_tower_actor_profiles.sh` | **82** | 同 |
| `tools/test_front_actor_profiles.sh` | **44** | 同 §3.2 |
| `tools/test_front_ticket_badges.sh` | **63** | 同 §3.1 |
| フロント系 12 本の合計 | **701** | 同 §3.2 |
| スモークの**共通の形**: `set -eu` / `REPOSITORY_ROOT` / `OUT="${REPOSITORY_ROOT}/tools/out/<name>"` / `PORT="${TOWER_..._PORT:-8198}"` / `rm -rf "${OUT}"; mkdir -p "${OUT}"` / `DB="${OUT}/tower.sqlite"` / `cleanup()` + `trap` / 判定関数 `check` / `contains` / `absent` / `json` / `status` / `header_of` | `tools/test_tower_icon_upload.sh:31-56`, `:59-107` |
| **C# 用のスモークは PHP 版と分離した名前**が要る（`tools/test_*_cs.sh`）。C# の起動は `dotnet run --project src/Tower/Host -- --port ${PORT}` 相当になる（M2-6 の指示書は dotnet の実行条件を規定している） | `docs/instructions/TOWER-M2-6_instruction.md:24` |
| C# の Host は `TOWER_DATABASE_PATH`（`TowerBootstrap.DatabasePathVariable`）と `TOWER_SEED`（`SeedVariable`）と `TOWER_PORT` を読む | `src/Tower/Bootstrap/TowerBootstrap.cs:31, 34, 220`、`src/Tower/Host/Program.cs:128` |
| **PHP の `bootstrap` スモークは `tower-bootstrap.ini` を `TOWER_BOOTSTRAP_CONFIG` で渡す** | `docs/instructions/TOWER-M2-1_worker-report.md` §1.3 |

#### (6) 其它の実測事実（断片）

| 事実 | 位置 |
|---|---|
| **PHP の `LocalAccount::hashPassword()`** は**ソルト16byte hex + SHA-256**。C# の `LocalAccount.HashPassword()` は**同じ形**（`salt + ":" + Digest(salt, password + salt)`） | PHP: `src/TowerPhp/Infrastructure/Front/LocalAccount.php`。C#: `src/Tower/Infrastructure/Front/LocalAccount.cs:60-73, 93-97` |
| C# は `HashPasswordWithSalt()` を持つ（**シード用の固定ソルト**）。PHP の `FrontSeedPlan` も固定ソルトを使う | C#: `src/Tower/Infrastructure/Front/LocalAccount.cs:73`、`src/Tower/Bootstrap/Seed/FrontSeedPlan.cs:52` |
| **PHP の `FrontUser::ROLES`** = boss / top-auditor / **delegate-owner** / auditor / operator / worker / viewer。`REGISTERABLE_ROLES` = top-auditor / delegate-owner / auditor / operator / worker / viewer（**boss は入らない**） | `src/TowerPhp/Domain/Front/FrontUser.php:42-51`, `:58-65` |
| **PHP の `ActorNamespace::isValidActorId()`** は `^[a-z0-9][a-z0-9_-]*$` で**1〜32 文字**。`isValid()`（namespace 用）は**長さ制限なし**、区切りは `/` | `src/TowerPhp/Domain/Front/ActorNamespace.php:110-121`, `:129-138` |
| **PHP の `ActorProfileService::merge()`** は**最新勝ち**（`newest()` から順にフィールドを取る）。`createdAt` は**最古**のエントリの時刻、`updatedAt` は**最新**のエントリの時刻 | `src/TowerPhp/Application/Front/ActorProfileService.php:347-416`（`:392-396`, `:412-414`） |
| **PHP の `ActorProfileService::profilesOf()`** は namespace で**絞り込める**。`UserRegistrationService::actorCountOf()` は**リポジトリレジストリAcross** の**全リポジトリ**を跨いで**同一性を数える** | `src/TowerPhp/Application/Front/ActorProfileService.php:276`、`src/TowerPhp/Application/Front/UserRegistrationService.php:452-470` |
| **PHP の `FrontIcon::isAcceptable()`** は ①サイズ ②**magic number** ③`getimagesizefromstring` の 3 つ。**拡張子で判断しない** | `src/TowerPhp/Domain/Front/FrontIcon.php:110-128` |
| **PHP の `IconStore::pathOf()`** は**16 hex を先に検査**してから `.png` / `.jpg` を試す | `src/TowerPhp/Infrastructure/Front/IconStore.php:61-73` |
| **PHP の `FrontIconAsset::addresses()`** は**セグメントが 3 個**（`assets` / `icon` / `{icon_id}`）。**ロゴは 2 個**なので**形が違う** | `src/TowerPhp/Presentation/Front/FrontIconAsset.php:53-58` |
| **PHP の `FrontIconAsset::MAX_AGE` = 86400**。**ETag は SHA-256**（M2-4 の受容 3 に書く） | `src/TowerPhp/Presentation/Front/FrontIconAsset.php:32`、受容は `docs/instructions/TOWER-M2-4_instruction.md:16` |
| **PHP の `FrontViewer::initial()`** は `mb_substr($source, 0, 1, 'UTF-8')` の**先頭 1 文字**（日本語対応） | `src/TowerPhp/Presentation/Front/FrontViewer.php:75-83` |
| **PHP の `FrontHeader::avatar()`** は `<span class="header-avatar" data-avatar="viewer" aria-hidden="true">` の**中に** `<span class="header-avatar-letter">` または `<img class="header-avatar-image">` を**1 つだけ**置く（**両方同時に描かない**） | `src/TowerPhp/Presentation/Front/FrontHeader.php:101-111` |
| **PHP の `PlainHtmlRenderer` のバッジ行**は `class="actor-badges"`（縮小版は `actor-badges-small`）、バッジは `class="actor-badge"`、空は `actor-badge-empty`、画像は `actor-badge-image`、文字は `actor-badge-letter`、`role="list"` / `role="listitem"`、`title="起票者：Creator"` | `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php:1602-1660`（`badgeRow()` `:1602` / `badge()` `:1634`） |
| **PHP の 7 テーマ**の `standard.css` に `actor-badges` / `actor-badge` / `actor-badge-letter` / `actor-badge-image` / `actor-badge-empty` / `actor-badges-small` がある。`.badge` は**別物**（公開ビュー／認証ビュー） | `src/TowerPhp/Presentation/Front/Themes/standard.css:117-152`、`src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php:221` |
| **PHP の `IconAddress`** は**アイコンの住所の唯一の出所**で、`FrontIconAsset::url()` は**それに委譲**する。**射影（バッジ）と配信がずれない**ようにするため | `src/TowerPhp/Domain/Front/IconAddress.php`（36 行）、`src/TowerPhp/Presentation/Front/FrontIconAsset.php:40-43` |
| **PHP の `TicketBadgeService` は `ActorProfileService` を注入**して、表示名とアイコンを取る | `src/TowerPhp/Application/Front/TicketBadgeService.php:52` |
| **PHP の `PushService` の `domainOfEntry()` が null を返すと**、スコープ検査・正本検査・凍結検査を**素通り**する | `src/TowerPhp/Application/Push/PushService.php:142-149, 151-175, 200-209`（MCT-0040_prep.md §2.2 (5) にも同じ記録がある） |
| **PHP の `SqliteLedgerRepository::domainOfEntry()`** の帰属表: `DOMAIN` → payload の `domain_id`／`BOUNDARY` → `source_domain_id`／**`NODE` と `EVENT` → null**／**それ以外 → null** | `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:313-336`（特に `:329-331`） |
| **C# の `SqliteLedgerRepository::DomainOfEntry()`** も**同じ形**（`Node` / `Event` が null、**それ以外は null**） | `src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs:227-244`（`:243`） |
| **PHP の `ActorProfileService::pushProfile()`** は `Entry` を**手で**組み立てて `PushService::push()` に渡す。`callerOf()` は `AuthenticatedCaller('node:' . $actorId, $actorId, [])`（**スコープは空**） | `src/TowerPhp/Application/Front/ActorProfileService.php:430-458`, `:472-483` |
| **C# の `PushService.Push()`** の第 1 引数は `ILedgerRepository`。**`AuthenticatedCaller` は `nodeId` / `actorId` / `scopeDomainIds`** | `src/Tower/Application/Push/PushService.cs:33-34`、`src/Tower/Domain/Auth/AuthenticatedCaller.cs:16-21` |
| **PHP の `ProjectionItem::toWire()`** は `badges` を**空なら出さない**。`fromWire()` も**往復**する | `src/TowerPhp/Domain/Front/ProjectionItem.php:113-120`, `:161-178` |
| **PHP の `Projection`** は**トップレベル**の `badges` を持つ（**チケットの射影にだけ**載る） | `src/TowerPhp/Domain/Front/Projection.php` |

---

### 2.2 ピース A の digest（初期化と初期登録）

| 事実 | 位置 |
|---|---|
| PHP の `BootstrapConfig` は `FILE_NAME='tower-bootstrap.ini'` / `KEY_USER='bootstrap_user'` / `KEY_PASSWORD='bootstrap_password'` / `KEY_ENABLED='bootstrap_enabled'` / `DEFAULT_USER='boss'` / `DEFAULT_PASSWORD='boss'` / `DEFAULT_ENABLED=true` を持つ。**既定値の発動は `holdsCredential()`（`:138`）が制御** | `src/TowerPhp/Domain/Bootstrap/BootstrapConfig.php:36-54`, `:138` |
| PHP の `BootstrapRegistration` の outcome は `registered` / `administrator_exists` / `bootstrap_unavailable` / `invalid_request`、理由 code は `user_name_taken` | `src/TowerPhp/Domain/Bootstrap/BootstrapRegistration.php:26-38` |
| PHP の `BootstrapStatus::toWire()` は `bootstrap_available` と `administrator_registered` の 2 つだけ | `src/TowerPhp/Domain/Bootstrap/BootstrapStatus.php:29` |
| PHP の `BootstrapState` は `administrator_registered_at` と `bootstrap_used_at` | `src/TowerPhp/Domain/Bootstrap/BootstrapState.php:27-40` |
| PHP の `BootstrapService` の `status()` / `administratorRegistered()` / `administratorExists()` / `state()` / `register()`。**`register()` は 4 つの結果を返す** | `src/TowerPhp/Application/Bootstrap/BootstrapService.php:71-215` |
| PHP の `BootstrapService` は **`LocalAccountStore` を注入**して、`role=boss` の行を作る | `src/TowerPhp/Application/Bootstrap/BootstrapService.php:50-70` |
| PHP の `BootstrapStateStore::recordRegistration()` は**行を削除しない**（COALESCE で最初の値を保つ） | `src/TowerPhp/Infrastructure/Bootstrap/BootstrapStateStore.php:57` |
| PHP の `BootstrapConfigProvider` の置き場所: `TOWER_BOOTSTRAP_CONFIG` → `src/TowerPhp/config/` → `./tower/`。**ウェブルートの下は絶対に見ない** | `src/TowerPhp/Infrastructure/Bootstrap/BootstrapConfigProvider.php:26-32`, `:81` |
| PHP の `TowerDatabase::migrate()` に `tower_bootstrap_state` の `CREATE TABLE IF NOT EXISTS` がある | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php`（`migrate()` の中） |
| PHP の `TowerController::dispatch()` は **bootstrap の 2 操作を認証より前**に処理する | `src/TowerPhp/Presentation/TowerController.php:109-117` |
| PHP の `handleBootstrapRegister()` は `administrator_exists` → **409**、`bootstrap_unavailable` → **401**、それ以外 → **400** | `src/TowerPhp/Presentation/TowerController.php:493-534` |
| PHP の `FrontController::bootstrapScreen()` は**管理者が 1 人も居ないときだけ**画面を出す（**設定ファイルではなく状態**で決める） | `src/TowerPhp/Presentation/Front/FrontController.php:347-380`, `:149-152` |
| PHP の `BootstrapPageRenderer` は**手順 3 項目と API 例**を書き、**登録フォームを置かない** | `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php`（278 行）、`:52`, `:59` |
| C# の `TowerDatabase.Migrate()` は**冪等な `CREATE TABLE IF NOT EXISTS` の塊**で、**既存 DB への不足分追加の機構が無い** | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226` |
| C# の `TowerController.Dispatch()` は**常に**機械平面の `Authenticate(bearer)` を**先に**呼ぶ。bootstrap を**前**に置くには**分岐の追加**が要る | `src/Tower/Presentation/TowerController.cs:83-107` |
| C# の `TowerBootstrap.DatabasePath()` は `TOWER_DATABASE_PATH` → `RepositoryRoot()/data/tower.sqlite`。`RepositoryRoot()` は `MeOwVERsE.sln` を**上に歩いて**探す | `src/Tower/Bootstrap/TowerBootstrap.cs:184-211` |
| C# の `TowerBootstrap` に**環境変数を 3 つ**しか読まない（`TOWER_DATABASE_PATH` / `TOWER_SEED` / `TOWER_PORT`）。**`TOWER_BOOTSTRAP_CONFIG` の受け皿が無い** | `src/Tower/Bootstrap/TowerBootstrap.cs:31, 34, 220`、`src/Tower/Host/Program.cs:128` |

**このピースで既存 C# パターンから真似るべきもの**: ほぼ無し（**全部が新規**）。**唯一の型**: C# の `TowerDatabase.Migrate()` への `CREATE TABLE IF NOT EXISTS` の追記（`:110-226`）。**注意**: `TOWER_BOOTSTRAP_CONFIG` を読む**場所は C# 側に無い**ので、`BootstrapConfigProvider` を**新に**作る必要がある（**PHP の `BootstrapConfigProvider` は `baseDirectory` と `getcwd()` の 2 引数**。`:38`）。

---

### 2.3 ピース B の digest（利用者登録 API とロール）

| 事実 | 位置 |
|---|---|
| PHP の `UserRegistrationService::register()` の**判定順序**（docblock）: ①権限 ②要求の形 ③user_name の重複 ④書き込み。**権限の拒否は 403 `permission_denied`（401 ではない）** | `src/TowerPhp/Application/Front/UserRegistrationService.php:78-95`, `:98-102` |
| PHP の `register()` の**重複 user_name は 400 `user_name_taken`**（409 ではない） | 同 `:153-155` |
| PHP の `register()` は **`$role === null` のとき `DEFAULT_ROLE`（= `delegate-owner`）**。`FrontUser::isRegisterableRole()` が false なら `invalid_role` | 同 `:126-133` |
| PHP の `register()` は **`user_id = 'user:' . $userName`** で `LocalAccount` を作る。**`display_name` が空なら `user_name` を入れる** | 同 `:146-170` |
| PHP の `register()` は**応答にセッショントークンを入れない**（`summaryOf()` を返すだけ） | 同 `:172` |
| PHP の `list()` は**管理者にだけ**。**ハッシュもセッションも出さない** | 同 `:183-195` |
| PHP の `detail()` は**管理者**か**本人**。**他人の存在を漏らさないよう、403 が 404 より先** | 同 `:207-218` |
| PHP の `update()` は**部分変更**（`display_name` / `password` / `role` / `domain_ids` / `stage` / `bio`）。**非管理者は `role` / `domain_ids` / `stage` を変えられない** | 同 `:234-343` |
| PHP の `delete()` は**管理者にだけ**、**自分は消せない**（`self_delete_forbidden`）、**最後の管理者は消せない**（`last_administrator`）。**セッションも一緒に消す** | 同 `:358-382` |
| PHP の `isSelf()` は**名前ではなく** `user:{$userName}` と**同一性**で比べる | 同 `:393-399` |
| PHP の `administratorCount()` は `role === ROLE_BOSS` の数を数える | 同 `:404-413` |
| PHP の `summaryOf()` は `UserSummary` を**組む**。`actorCount` は M2-4D で**実数**に変わった | 同 `:425-441`、`:437` |
| PHP の `isValidUserName()` は **`^[a-z0-9][a-z0-9_-]*$`、3〜32 文字** | 同 `:518-525` |
| PHP の `isValidPassword()` は **8〜128 文字** | 同 `:532-536` |
| PHP の `text()` は**文字列以外は null**（不在と同じ扱い）。`textList()` は**不在なら null**、**配列でなければ空** | 同 `:547-581` |
| PHP の `UserSummary::toWire()` は 8 メンバ | `src/TowerPhp/Domain/Front/UserSummary.php:45-56` |
| PHP の `UserOperator` の 2 平面: `PLANE_FRONT='front'` / `PLANE_ACTOR='actor'`。`role()` は actor のとき `ActorRole::of($actorId)`。`mayAdministerUsers()` は**人間なら `role === 'boss'`**、**actor なら `ActorRole::mayAdminister()`** | `src/TowerPhp/Domain/Front/UserOperator.php:23-102` |
| PHP の `TowerController::operatorOf()` は**フロントのセッション**と**機械平面の actor トークン**を**順に**試し、**通った方**を記録する | `src/TowerPhp/Presentation/TowerController.php:828-859` |
| PHP の `TowerController::dispatch()` は **`users` を `USERS` または `USERS . '/'` で**特別扱いして、**認証より先に**回す | `src/TowerPhp/Presentation/TowerController.php:119-126` |
| PHP の `handleUsers()` は `segments[1]` で分岐（`users` / `users/{name}`） | `src/TowerPhp/Presentation/TowerController.php:557-618` |
| PHP の `userError()` は outcome の**ステータスと reason code**を**そのまま** HTTP にする | `src/TowerPhp/Presentation/TowerController.php:968-1004` |
| **C# 側の `Route.Parse()`** は operation 名を返すので、`users` / `users/{name}` は**`operation` の中に残る** | `src/Tower/Presentation/Route.cs` |
| C# の `TowerController.Handle()` は `route.Operation` を `switch` で**平坦に**分岐する（`:96-106`）。PHP のような「`operation` の**前方一致**」の分岐が要る | `src/Tower/Presentation/TowerController.cs:96-106` |
| C# の `LocalAccountStore.Save()` は **UPSERT**（`ON CONFLICT (user_name) DO UPDATE SET`）。**PHP も同じ** | C#: `src/Tower/Infrastructure/Front/LocalAccountStore.cs:71-91` |
| C# の `FrontAuthenticationService.Authenticate()` は**引数が null / 空**なら null を返す。**この実装で OK** | `src/Tower/Application/Front/FrontAuthenticationService.cs:32-36` |
| C# の `FrontAuthenticationService` は `IFrontAuthProvider` の**裏**に隠している。`LocalAccountProvider` が**セッション**を引く | `src/Tower/Application/Front/FrontAuthenticationService.cs:22-36`、`src/Tower/Infrastructure/Front/LocalAccountProvider.cs:45-56` |
| C# の機械平面の認証は `src/Tower/Application/Auth/AuthenticationService.cs`（67 行、**別クラス**）。PHP の `TowerController` は**同じ** `AuthenticationService` を**機械平面**に使っている | C#: `src/Tower/Application/Auth/AuthenticationService.cs`。PHP: `src/TowerPhp/Application/Auth/AuthenticationService.php` |

---

### 2.4 ピース C の digest（利用者ページと管理ページ）

| 事実 | 位置 |
|---|---|
| PHP の `FrontController::handle()` の**予約セグメントの順序**: `sign-in`（`:113`）→ **ロゴ**（`:119`）→ **アイコン**（`:127`）→ `login`（`:134`）→ `logout`（`:137`）→ **初期化画面**（`:149`）→ **`me`**（`:157`）→ **`me/icon`**（`:160`）→ **`users/{name}`**（`:165`）→ **`admin`**（`:173`）→ **`admin/users`**（`:176`）→ **405 検査**（`:182`）→ ツリーの解決（`:186`） | `src/TowerPhp/Presentation/Front/FrontController.php:109-199` |
| PHP の `handleMe()` は **未登録リポジトリで 404** → **未認証で 401 `unauthenticated`** → `users->detail()` → `actorsOf()` → `renderUserPage()` | 同 `:449-476` |
| PHP の `handleUserPage()` は **未認証で 401** → **非 boss で 403 `permission_denied`** → `users->detail()` → `renderUserPage()` | 同 `:489-521` |
| PHP の `handleAdminPage()` は **未登録リポジトリで 404** → **未認証で 401** → **非 boss で 403** → **GET でなければ 405** → `users->list()` → `renderAdminPage()` | 同 `:533-569` |
| PHP の `handleAdminUsers()` は **未認証で 401** → **非 boss で 403** → **POST でなければ 405** → **`$request->formBody()`** → **`$this->users->register()`（API と同じ入口）** → 成功で **`HttpResponse::redirect('/{repo}.mewmew/admin')`**、失敗で**エラー付きの再表示** | 同 `:582-628` |
| PHP の `userScreensMissing()` / `adminScreenMissing()` は**依存が未配線なら 404** | 同 `:636-661`, `:744-761` |
| PHP の `actorsOf()` は**リポジトリ**を渡して**アクターの一覧**を取る（M2-4D で追加） | 同 `:657-688` |
| PHP の `UserPageRenderer` は `render(string $repository, UserSummary $user, ?FrontRenderContext $context = null): string`、`NAME='story-user'`。**既存 CSS クラス**（`page` / `page-narrow` / `section` / `section-head` / `section-title` / `meta-list` / `meta-item` / `meta-label` / `meta-value`）を使う | `src/TowerPhp/Presentation/Front/UserPageRenderer.php:21-115`（MCT-0040_prep.md §2.2 (7) にも記録） |
| PHP の `AdminPageRenderer`（322 行）は**利用者の一覧**と**登録フォーム**（ロール選択、既定は delegate-owner、**boss は選択肢に入れない**）、**パスワードは表示しない** | `src/TowerPhp/Presentation/Front/AdminPageRenderer.php` |
| **C# の `PlainHtmlRenderer` は素の HTML**で、**ヘッダもフッタのテーマも無い**。`IFrontRenderer` の `Render()` は**第 3 引数（context）を持たない** | `src/Tower/Presentation/Front/PlainHtmlRenderer.cs:28-127`、`src/Tower/Presentation/Front/FrontRenderer.cs:20` |
| **C# に `FrontHeader` が無い**ので、**ヘッダ（avatar・viewer 名）は C# のフロントに存在しない** | `src/Tower/Presentation/Front/`（`FrontController.cs` / `FrontRenderer.cs` / `PlainHtmlRenderer.cs` のみ） |
| **C# の `FrontController` の `Handle()` は予約セグメントの処理が無い**ので、`sign-in` 以外は**全てツリーの解決に落ちる** | `src/Tower/Presentation/Front/FrontController.cs:66-130` |
| **C# の `FrontController.Handle()` の 405 検査は予約セグメントの前にある**（`sign-in` だけ例外） | 同 `:71-79` |
| PHP の `FrontRenderContext` は**オプション・同意・パス・ビューア**を持つ | `src/TowerPhp/Presentation/Front/FrontRenderContext.php` |
| PHP の `FrontViewer::of()` は `user_id` の**最後の `:` の後ろ**を**サインイン名**にする | `src/TowerPhp/Presentation/Front/FrontViewer.php:47-66` |
| PHP の**テーマ**は**ディレクトリから発見**され、`FrontStyles::useThemes()` で**登録**される。7 ファイル（`standard` / `bright` / `code` / `dark` / `happy` / `mono` / `tricolor`） | `src/TowerPhp/Bootstrap/TowerBootstrap.php:246-260`、`src/TowerPhp/Presentation/Front/Themes/themes.json` |
| C# の `TowerBootstrap.FrontRenderer()` は**`new PlainHtmlRenderer()` を返すだけ** | `src/Tower/Bootstrap/TowerBootstrap.cs:109` |
| C# の `FrontController.CredentialOf()` は**2 つ**（クエリ → bearer）。**Cookie が無い** → C# のフロントは**現状 Cookie でサインインできない** | `src/Tower/Presentation/Front/FrontController.cs:182-190` |
| C# の `FrontRoute` は**セグメント列**を持つ（`Repository` + `Segments`）。PHP と同じ形 | `src/Tower/Presentation/FrontRoute.cs:13-52` |

---

### 2.5 ピース D の digest（プロファイルとアイコン）

| 事実 | 位置 |
|---|---|
| **PHP の `front_accounts` の CREATE 定義**の列は `user_id`（PK）/ `user_name`（UNIQUE）/ `password_hash` / `display_name` / `role` / `domain_ids`（NOT NULL DEFAULT `'[]'`）/ `stage`（TEXT, NULL 可） | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:228-236` |
| **PHP の列追加の前例**: `addStageColumnToTheFrontAccounts()` が `PRAGMA table_info('front_accounts')`（`:267`）で列名を集め、`stage` が無ければ `ALTER TABLE front_accounts ADD COLUMN stage TEXT`（`:278`）。**表が無ければ return**（`:273`）、**既にあれば return**。**既存行は書き換えない** | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:252`, `:265-279` |
| **C# の `front_accounts` の CREATE 定義**は 6 列（`stage` が無い） | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:211-218` |
| **C# の `Migrate()` に列追加の機構が無い**（`CREATE TABLE IF NOT EXISTS` だけ）。**`PRAGMA table_info` による追加を新たに書く**必要がある | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226` |
| **PHP の `LocalAccount` のコンストラクタ**は 11 引数（`userId` / `userName` / `passwordHash` / `displayName` / `role` / `domainIds` / `stage` / `bio` / `iconId` / `locale` / `createdAt`） | `src/TowerPhp/Infrastructure/Front/LocalAccount.php`（72 行） |
| **C# の `LocalAccount` のコンストラクタ**は 6 引数 | `src/Tower/Infrastructure/Front/LocalAccount.cs:24-33` |
| **PHP の `LocalAccountStore::all()`** は `SELECT *` で**全部**を `LocalAccount` に映射。`save()` は `INSERT ... ON CONFLICT (user_name) DO UPDATE SET ...`（UPSERT）。`stageOf()` は「**無い列は null として読む**」写法 | `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php:31-51`, `:66-88`, `:185-196` |
| **C# の `LocalAccountStore.All()`** は `SELECT *` で**全部**を `LocalAccount` に映射（`stage` 等を読む列为無い）。`Save()` は UPSERT | `src/Tower/Infrastructure/Front/LocalAccountStore.cs:36-55`, `:71-91` |
| **PHP の `bio` の上限は 500**（`BIO_MAXIMUM`）。**超えたら `invalid_request`** | `src/TowerPhp/Application/Front/UserRegistrationService.php:65`, `:138-145`, `:303-310` |
| **PHP の `ActorProfileService::BIO_MAXIMUM` も 500** | `src/TowerPhp/Application/Front/ActorProfileService.php:50` |
| **PHP の `FrontIcon`** は `FORMAT_PNG='png'` / `FORMAT_JPEG='jpeg'` / `PNG_MAGIC` / `JPEG_MAGIC` / `MAXIMUM_BYTES=524288` / `MAXIMUM_WIDTH=512` / `MAXIMUM_HEIGHT=512` / `ID_LENGTH=16`。`idOf()` は `substr(hash('sha256', $bytes), 0, 16)`。`extension()` は **`png` / `jpg`**（`jpeg` ではない）。`contentType()` は `image/png` / `image/jpeg`。`isValidId()` は `^[0-9a-f]{16}$` | `src/TowerPhp/Domain/Front/FrontIcon.php:20-185` |
| **PHP の `IconStore`** は `DIRECTORY_NAME='icons'` / `PNG_EXTENSION='png'` / `JPEG_EXTENSION='jpg'`。`pathOf()` は**16 hex を先に検査**してから `.png` / `.jpg` を試す。`write()` は**ディレクトリが無ければ作る**。`read()` は `pathinfo` で**拡張子から** `contentType` を決める | `src/TowerPhp/Infrastructure/Front/IconStore.php:22-118` |
| **PHP の `IconUploadService`** は `REASON_INVALID_ICON='invalid_icon'` / `FIELD_NAME='icon'`。`upload()` は**管理者か本人**のみ。`uploadActor()` は**権限チェック無し**で**アイコンのバイトだけ**を返す | `src/TowerPhp/Application/Front/IconUploadService.php:35-135` |
| **PHP の `IconUploadOutcome`** は `ok` / `permissionDenied` / `notFound` / `invalidIcon` | `src/TowerPhp/Application/Front/IconUploadOutcome.php`（44 行） |
| **PHP の `FrontIconAsset`** は `ASSET_SEGMENT` / `ICON_SEGMENT`（**`IconAddress` に委譲**）/ `MAX_AGE=86400` / `Url()` / `Addresses()`（**3 セグメント**）/ `IconIdOf()` / `Markup()`（`<img class="header-avatar-image" ... width="32" height="32" loading="lazy" decoding="async">`） | `src/TowerPhp/Presentation/Front/FrontIconAsset.php:23-94` |
| **PHP の `IconAddress`** は**アイコンの住所の唯一の出所**（`ASSET_SEGMENT` / `ICON_SEGMENT` / `url()`）。**射影と配信がずれない**ようにするためのもの | `src/TowerPhp/Domain/Front/IconAddress.php`（36 行） |
| **PHP の `FrontController::handleIcon()`** は**認証なしで**答える。**不正な `icon_id` は 404**（**ファイルシステム走査は出ない**） | `src/TowerPhp/Presentation/Front/FrontController.php:848-880` |
| **PHP の `handleOwnIconUpload()`** は `POST /me/icon` を**同じ Application 入口**（`IconUploadService::upload()`）に飛ばす | 同 `:882-928` |
| **PHP の `HttpUploadedFile`** は `name` / `type` / `size` / `temporaryPath` / `error` と `arrived()` / `bytes()`。**PHP の `$_FILES` を使っていない**（`HttpRequest::files()` が別） | `src/TowerPhp/Infrastructure/Http/HttpUploadedFile.php:18-59` |
| **PHP の `HttpRequest::files()`** が `$_FILES` を読む | `src/TowerPhp/Infrastructure/Http/HttpRequest.php:162` |
| **C# の Host は multipart を解釈しない**（body を UTF-8 文字列で読む） | `src/Tower/Host/Program.cs:87-92` |
| **C# の `TowerResponse` にバイナリの形が無い** | `src/Tower/Presentation/TowerController.cs:444-498` |
| **PHP の `ActorProfileService::register()`** の**判定順序**: ①namespace が**所有者に属するか**（空なら 403）②**要求が namespace を名指ししたら 403**（namespace は所有者が決める）③`actor_id` の文法（`isValidActorId`）④`display_name` が**必須**⑤`bio` の長さ。**そのあと `pushProfile()`** | `src/TowerPhp/Application/Front/ActorProfileService.php:83-143` |
| **PHP の `ActorProfileService::update()`** の**判定順序**: ①`actor_id` の文法 ②`namespace` の文法 ③**変更権限**（**台帳を読む前に 403**）④**プロファイルが無ければ 404**⑤`display_name` / `bio` の検査。**全てのフィールドは部分変更** | 同 `:165-240` |
| **PHP の `mayChange()`** は**管理者**か**その namespace の所有者** | 同 `:496-505` |
| **PHP の `ActorProfile::toPayload()`** は **7 メンバ**（`namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` / `owner_user_id`） | `src/TowerPhp/Domain/Front/ActorProfile.php:94-105` |
| **PHP の `ActorProfile::ofEntry()`** は `namespace` と `actor_id` が**空**なら **null**（**プロファイルを持たない**） | 同 `:116-135` |
| **PHP の `ActorProfileService::merge()`** は**最新勝ち**、**`createdAt` は最古**、`updatedAt` は最新 | `src/TowerPhp/Application/Front/ActorProfileService.php:347-416` |
| **PHP の `ActorProfileService::newEntryId()`** は `actor-profile:{namespace}:{actorId}:{moment}:{nonce}`（`nonce` は 8 byte の hex） | 同 `:516-522` |
| **C# の `SqliteLedgerRepository.DomainOfEntry()`** は `Node` / `Event` だけが null、**それ以外は null**（`actor-profile` を足すなら**明示が要る**） | `src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs:227-244` |
| **C# に `IdentityKey` が無い** → `actor-profile` の**同一性集約**を**どこで実装するか**が U-4 | （C# にファイルが無い） |
| **C# の `Entry` のコンストラクタ**は `JsonElement payload`。**PHP の `array` から `JsonElement` への変換**が要る（`Entry.ParseObject("{}")` はある。`src/Tower/Domain/Entries/Entry.cs:196`） | `src/Tower/Domain/Entries/Entry.cs:28-40, 196` |

---

### 2.6 ピース E の digest（チケットの徽章）

| 事実 | 位置 |
|---|---|
| **PHP の `ProjectionBadge`** の 5 役の定数と `ROLES` の**順序**、日本語の `LABELS`、`label()` / `isEmpty()` / `toWire()` / `fromWire()` | `src/TowerPhp/Domain/Front/ProjectionBadge.php:23-140` |
| `ProjectionBadge::toWire()` は **`role` / `actor_id` / `label` / `display_name` / `icon_url`** の 5 メンバ。**`icon_url` はアクターがアイコンを持つ時だけ**（それ以外は null） | 同 `:107-116` |
| `ProjectionBadge::isEmpty()` は `actor_id === null \|\| actor_id === ''` | 同 `:93-96` |
| **PHP の `TicketBadgeService`** の定数: `FINAL_AUDIT_STAGE='final_audit'` / `ACCEPT_DECISION='accept'` | `src/TowerPhp/Application/Front/TicketBadgeService.php:42-45` |
| `badgesOf()` は `repository->ticketIdentity($ticketId)` を取り、`badgesOfIdentity()` に渡す。**identity が無ければ空** | 同 `:65-75` |
| `badgesOfIdentity()` は**最新の `ticket` エントリ**（`identity->newest()`）の `actorId` と `payload` から読む。**`profilesByIdentity()`** で**表示名とアイコン**を取る | 同 `:86-126` |
| `actorOfReport()` は `payload['report']['actor']`。`report` が無ければ null | 同 `:136-143` |
| `actorOfVerdicts()` は **`verdicts` 配列を後ろから歩く**（**最新勝ち**）。`final=true` のときは `stage == 'final_audit'` **かつ** `decision == 'accept'`、無ければ `stage != 'final_audit'` | 同 `:159-187` |
| **C# に `TicketIdentity` / `LedgerIdentity` が無い**。C# の `ILedgerRepository` は `Tickets()`（**生のエントリ**）と `StateOfTicket()` / `MilestoneOfTicket()` / `LabelsOfTicket()` しか無い。**「最新の `ticket` エントリ」を取り出す方法**が要る | `src/Tower/Domain/Repositories/ILedgerRepository.cs:92-113` |
| **PHP の `ProjectionItem`** は `badges` を**メンバに持ち**、`toWire()` は**空ならキー自体を出さない**。`fromWire()` も**往復**する | `src/TowerPhp/Domain/Front/ProjectionItem.php:113-120`, `:161-178` |
| **C# の `ProjectionItem`** に `badges` が無い。`ToWire()` も `level` / `instruction` が無い | `src/Tower/Domain/Front/ProjectionItem.cs:28-44`, `:82-99` |
| **C# の `ProjectionService.Items()`** は `repository.Tickets()` を**そのまま** 1 エントリ → 1 アイテムに写す（**集約が無い**）。PHP は `ticketIdentities()` で**集約**してから書く | C#: `src/Tower/Application/Front/ProjectionService.cs:116-153`。PHP: `src/TowerPhp/Application/Front/ProjectionService.php:789-883` |
| **PHP の `Projection`** は**トップレベル**の `badges` を持つ（**チケットの射影にだけ**載る） | `src/TowerPhp/Domain/Front/Projection.php` |
| **C# の `Projection`** に `badges` が無い | `src/Tower/Domain/Front/Projection.cs`（72 行） |
| **PHP の `PlainHtmlRenderer` のバッジ行**は `class="actor-badges"`（縮小版は `actor-badges-small`）、`role="list"`、`data-badges="ticket"`。バッジは `class="actor-badge"`、空は `actor-badge-empty` | `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php:1602-1660` |
| **PHP の `PlainHtmlRenderer` のバッジの `title`** は `title="起票者：Creator"`（**役名：表示名**） | 同 `:1634` 付近 |
| **C# の `PlainHtmlRenderer`** に**バッジの描画が無い**。**`section-head` という概念も無い**（`<section class="items">` と `<h2>Work</h2>` だけ） | `src/Tower/Presentation/Front/PlainHtmlRenderer.cs:92-115` |
| **PHP の 7 テーマ**の `standard.css` に `.actor-badges` / `.actor-badge` / `.actor-badge-letter` / `.actor-badge-image` / `.actor-badge-empty` / `.actor-badges-small` がある | `src/TowerPhp/Presentation/Front/Themes/standard.css:117-152` |
| **C# にテーマの CSS が無い**（`src/Tower/Presentation/Front/` に `Themes/` が無い） | — |
| **PHP の `TicketBadgeService`** は **`ActorProfileService` を注入**する（**表示名とアイコン**のため）。**C# 側の D-3 が終わっていないと E は書けない** | `src/TowerPhp/Application/Front/TicketBadgeService.php:52` |
| **M2-5 のワーカー報告が記録した未了事項**: `report` / `verdicts` は**最新 `ticket` エントリの payload** から読む（MCT-0043／TEM-0547 の publish 拡張の実形）。**別 kind のエントリとしては読んでいない** | `docs/instructions/TOWER-M2-5_worker-report.md` §5 の 6 |

---

### 2.7 ワーカーが読むべきファイルと行範囲（読む範囲の上限）

**全ピース共通（必読）**

- `docs/instructions/TOWER-M2-6_instruction.md:1-26`（全体）
- `docs/tower/TOWER-M2_design.md:42-131`（第2章）、`:131-319`（第3章）、`:319-409`（第4章）、`:409-532`（第5章）、`:532-609`（第6章）、`:609-677`（第7章）、`:737-838`（9.1〜9.5）、`:838-872`（第10章）
- `docs/instructions/TOWER-M2-{1,2,3,3A,3B,4,5}_instruction.md`（各チケットの**範囲と受け入れ**）
- `docs/instructions/TOWER-M2-{1,2,5}_worker-report.md`（**PHP 側でどう実装したかの実測**）
- `docs/tower/conformance.md:205-242`（第5章の版管理）

**A 必読**: 上記 ＋ `src/TowerPhp/Domain/Bootstrap/*.php`（4 ファイル、計 423 行）＋ `src/TowerPhp/Application/Bootstrap/BootstrapService.php:30-215` ＋ `src/TowerPhp/Infrastructure/Bootstrap/*.php`（175 行）＋ `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php`（278 行）
**A 参照**: `src/Tower/Presentation/TowerController.cs:83-107`、`:439-499`（`TowerResponse`）＋ `src/Tower/Presentation/Front/FrontController.cs:66-130` ＋ `src/Tower/Bootstrap/TowerBootstrap.cs:64-91` ＋ `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226`

**B 必読**: 上記 ＋ `src/TowerPhp/Domain/Front/{UserSummary,UserOperationOutcome,UserOperator,ActorNamespace}.php`（4 ファイル、計 550 行）＋ `src/TowerPhp/Application/Front/UserRegistrationService.php:30-120`、`:160-220`、`:380-560`
**B 参照**: `src/Tower/Domain/Front/FrontUser.cs:1-74` ＋ `src/Tower/Infrastructure/Front/LocalAccountStore.cs:1-167` ＋ `src/Tower/Presentation/Route.cs` ＋ `src/TowerPhp/Presentation/TowerController.php:100-180`、`:555-620`、`:820-1010`

**C 必読**: 上記 ＋ `src/TowerPhp/Presentation/Front/FrontController.php:100-200, 440-800` ＋ `src/TowerPhp/Presentation/Front/{UserPageRenderer.php, AdminPageRenderer.php, FrontHeader.php, FrontViewer.php, FrontRenderContext.php, FrontRenderer.php, PlainHtmlRenderer.php:1-200}`
**C 参照**: `src/Tower/Presentation/Front/{FrontController.cs, FrontRenderer.cs, PlainHtmlRenderer.cs}` ＋ `src/Tower/Presentation/FrontRoute.cs` ＋ `src/Tower/Bootstrap/TowerBootstrap.cs:64-110` ＋ `src/TowerPhp/Presentation/Front/Themes/standard.css:70-160`

**D 必読**: 上記 ＋ `src/TowerPhp/Domain/Front/{FrontIcon.php, IconAddress.php, ActorProfile.php, ActorProfileOutcome.php}` ＋ `src/TowerPhp/Application/Front/{IconUploadService.php, ActorProfileService.php}` ＋ `src/TowerPhp/Infrastructure/Front/IconStore.php` ＋ `src/TowerPhp/Presentation/Front/FrontIconAsset.php`
**D 参照**: `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226` ＋ `src/Tower/Infrastructure/Front/{LocalAccount.cs, LocalAccountStore.cs}` ＋ `src/Tower/Domain/Entries/{EntryKind.cs, Entry.cs}` ＋ `src/Tower/Application/Push/PushService.cs:24-190` ＋ `src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs:220-250` ＋ `src/Tower/Host/Program.cs:42-95`

**E 必読**: 上記 ＋ `src/TowerPhp/Domain/Front/{ProjectionBadge.php, ProjectionItem.php, Projection.php}` ＋ `src/TowerPhp/Application/Front/TicketBadgeService.php` ＋ `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php:900-1000`、`:1540-1670`
**E 参照**: `src/Tower/Domain/Front/{Projection.cs, ProjectionItem.cs}` ＋ `src/Tower/Application/Front/ProjectionService.cs:116-153` ＋ `src/Tower/Domain/Repositories/ILedgerRepository.cs:80-120` ＋ `src/Tower/Presentation/Front/PlainHtmlRenderer.cs:92-115`

---

## 3. 受け入れ条件（全体の共通部分）

- 各ピース: **新規 C# スモーク `tools/test_<name>_cs.sh`（bash）が全項目合格**（§1.2 の項目数を**PHP 版と鏡う**）。
- **PHP と C# の応答の直接比較**が**受容の核心**（§1.6）。
- 既存 PHP スモークが**全て合格**（コードは PHP を触らないので**当然**。ただし `src/Tower/` を触るので `tools/test_front_cache.sh` を見る）。
- 適合: `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` が **515/515**（**件数は増やさない**）。
- `dotnet build MeOwVERsE.sln -c Release` が **0 エラー**。
- C# の既存 3 スイート（Domain / Contract / E2E）が**全緑**。
- **PHP は触らない**（M2-6 は C# のみ。`docs/instructions/TOWER-M2-6_instruction.md:12`）。
- **同じファイル名・同じクラス名・同じメソッド名**（設計 9.5）。

---

## 4. 未決（推測で埋めず列挙）

| ID | 未決 | 影響するピース | 取り扱い |
|---|---|---|---|
| **U-1** | **受容ゲートが「適合ハーネス」ではない**。測定の結果、M2-1〜5 の API を叩く適合**ケースが 1 件も無い**（`decided_items` のテキストだけがある）。指示書の受け入れ 1 は**既に今通っている**（515/515 で、PHP でも C# でも）。**C# の実装を検出する適合ケースを足すか**は決定が要る | 全 | **推奨: 足さない**。**スモーク**と**PHP vs C# の直接比較**を受容に使う（§1.6）。**StubTower に `actor-profile` を足す**のは **D-3 のとき**（`KnownKinds` `:748-753` と `MalformationOf()` `:706` が `actor-profile` を拒否するため）。**受容の判定に要用**なので、**別チケット**でも可 |
| **U-2** | **C# の multipart と画像寸法とバイナリ応答の実装手段**。測定: C# の Host は body を **UTF-8 文字列**で読む（`src/Tower/Host/Program.cs:87-92`）。**`TowerResponse` にバイナリの形が無い**（`src/Tower/Presentation/TowerController.cs:444-498`）。**`getimagesizefromstring` の等価物が無い**。**ASP.NET Core の `Request.Form` を使うか**、**自前の multipart パーサを書くか**、**画像ヘッダを手でパースするか**（`System.Drawing` / `SkiaSharp` / 手書き）が未決 | D-2 | **ワーカーに判断させる**（D-2 は 1 プロンプトに収まる）。**3 つの決定**：①multipart の読み ②画像寸法の判定 ③バイナリ応答の形。**PHP の `IconStore` の「16 hex を**先に**検査してからファイルを開く」**規則**は**必ず**保つこと |
| **U-3** | **C# のフロントの見た目**。測定: PHP のフロントは**テーマ 7 色**・**表示オプション（Cookie）**・**`FrontOptionsPanel`**・**`FrontHeader`**・**`LoginPageRenderer`** を持ち、`PlainHtmlRenderer` は **1,732 行**。C# の `PlainHtmlRenderer` は **168 行**の素の HTML で、**それらは存在しない**。**M2-6C が「PHP のフロントを**全部**写す」のか**、**「M2-1〜5 の**受け入れ**に**必要な**最小だけ**を作る**のか**は決まっていない | C（E に波及） | **推奨: 最小**（M2-1〜5 の**受け入れ**に**必要**な形だけ）。**テーマ**と**表示オプション**は**別のチケット**。**ただし** E の**バッジの描画**は**テーマAware**なので、**E は C の U-3 の答えの後**に走らせる |
| **U-4** | **`actor-profile` の同一性集約**。測定: PHP の `IdentityKey::of()`（`src/TowerPhp/Domain/Entries/IdentityKey.php:33-41`）は **3 種類**、`SqliteLedgerRepository::splitIdentityKey()`（`:212-219`）も**3 要素固定**。**C# には `IdentityKey` が無い**。**C# の `PushService` に内容冪等性の検査が無い**。設計 5.5 は「**最新**のエントリが**各フィールド**を**勝つ**」と書くが、**集約**の**置き場所**（Push 側か Read 側か）が決まっていない | D-3 | **D-3 のワーカーに判断させる**（64K に収まる）。**2 つの道**: (a) `IdentityKey` を**4 要素**に拡張して `actor-profile` の**型**を足す（**Push 側の冪等性が PHP と揃う**）、(b) **identity key を持たない**（毎 Push が新エントリ）にして**集約**を**Read 側**で作る。**PHP の実測は両方**（`IdentityKey::of()` が 3 種類 + `ActorProfileService::merge()` が **Read 側**で**最新勝ち**集約をしている）。→ **PHP の実測に忠実なのは (a) + (b) の両方** |
| **U-5** | **C# の `PushService` を PHP と同じ**検査の順**に**揃えるか**。測定: C# の `PushService.Inspect()`（`src/Tower/Application/Push/PushService.cs:70-186`）は ①形 ②可視性権限 ③id 重複 ④sha256 ⑤スコープ ⑥権限 ⑦名前衝突 ⑧凍結 ⑨状態遷移 ⑩claim epoch。PHP は**これに**「**内容冪等**」が**⑥正本検査の後**に入る。**C# の Push を PHP と厳密に揃えないと**、**同じ入力**に対する**応答**が**違う**（受容の直接比較が壊れる） | D-3（全体に影響） | **D-3 の前提**として**明示的に**扱う。C# の `PushService` に**内容冪等性**の検査を**足す**か、**PHP の Push と C# の Push を同じ順序に揃える**かは**監査者の判断**。**揃えない**なら、**受容の直接比較**は **M2 の API だけ**に**限定**する（push/pull の応答は**比較しない**） |
| **U-6** | **`actor_aliases`（既存アクターの移行）**。設計 4.5 は**塔ローカルの新表**と**別名**を**明示**すると書くが、設計 9.2 の M2-4 の**範囲列挙**には**入っていない**。**PHP 側で**実装されているか**は**本次調査で**確認していない**（`src/TowerPhp/` に `actor_aliases` の**ファイル**が見当たらない） | D-3 | **PHP 側の実装をまず確認**する。**PHP に無いなら**、C# 側にも**要らない**（＝**範囲外**） |
| **U-7** | **C# の `Route` の形が PHP と違う**。測定: C# の `TowerController.Handle()` は `route.Operation` を**平坦な switch** で**分岐**する（`src/Tower/Presentation/TowerController.cs:96-106`）。PHP は `str_starts_with($route->operation, self::USERS . '/')` の**前方一致**で `users/{name}` を**同じ分岐**に**入れ**、**`actors/{ns}/{id}/icon`** を**さらに前**に**特別扱い**している（`src/TowerPhp/Presentation/TowerController.php:123-153`）。C# で**同じ**分岐を**どう書くか** | B, D-3 | **B のワーカーに判断させる**。**推奨**: `Route` を**拡張**して**operation のセグメント**を**分解**させる（`Route.Parse()` は既に**パス**を**読む**ので、`src/Tower/Presentation/Route.cs` の中**だけ**で**済む**）。**PHP の `Route` の実装**を**参照**する（`src/TowerPhp/Presentation/Route.php`） |
| **U-8** | **C# の 2 平面の資格**。測定: C# の `FrontAuthenticationService` は**フロントのセッションだけ**を引く（`src/Tower/Application/Front/FrontAuthenticationService.cs:32-36`）。PHP の `TowerController::operatorOf()` は**フロントのセッション**と**機械平面の actor トークン**を**順に**試す（`src/TowerPhp/Presentation/TowerController.php:828-859`）。C# の `AuthenticationService`（機械平面）は**別クラス**（`src/Tower/Application/Auth/AuthenticationService.cs`、67 行） | B | **B のワーカーに判断させる**。**推奨**: `TowerController` が**両方の**サービスを**注入**して**順に**試す（PHP の形）。**C# の `AuthenticationService` の API**を**実読**して**どう**呼ぶ**か**を**決める** |
| **U-9** | **C# のフロントの資格に Cookie `mewmew_front_session` が要るか**。測定: C# の `FrontController.CredentialOf()` は**クエリの `credential` → bearer** の**2 つ**（`src/Tower/Presentation/Front/FrontController.cs:182-190`）。PHP は**3 つ**（**Cookie** を含む）。C# の `LocalAccountProvider` は**セッショントークン**を**引く**ので** Cookie** 只要**すれば**動く | C | **C のワーカーに判断させる**。**M2-3A/3B の受け入れ**は **Cookie を使わない**方法（bearer でも**良い**）で**成立**するなら**追加不要**。**ただし**「ブラウザでサインインしてから画面を見る」**という UX** は Cookie が要る |
| **U-10** | **C# の `front_accounts` の列追加の方式**。測定: C# の `TowerDatabase.Migrate()` は `CREATE TABLE IF NOT EXISTS` の**塊**で、**列追加の機構が無い**（`src/Tower/Infrastructure/Persistence/TowerDatabase.cs:110-226`）。PHP は `PRAGMA table_info` + `ALTER TABLE` の**前例**がある（`src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:265-279`） | D-1 | **D-1 のワーカーが PHP の前例をそのまま写す**こと（**既存行の値が変わらない**ことを**受容**に**入れる**）。**C# の `Migrate()` はコンストラクタから**毎回**呼ばれる**ので**、この方式で**安全** |
| **U-11** | **`locale` 列の実際の用途**。設計 5.2 は**列の存在**のみを定める。**多言語表示**は本研究の範囲外 | D-1 | **列の存在だけ**を満たす |
| **U-12** | **`bio` が 500 文字超**のときの**拒否の形**。設計に reason code が無い。**PHP の実測は `invalid_request`**（`src/TowerPhp/Application/Front/UserRegistrationService.php:138-145`） | D-1 | **PHP に忠実に `invalid_request` を**使う**（**受容の直接比較**で**一致**する） |
| **U-13** | **M2-5 の `report` / `verdicts` の読み**が「**最新 `ticket` エントリの payload** から」か「**別 kind のエントリ**から」か。**指示書 TOWER-M2-5 は前者**を指示し、**ワーカー報告 §5 の 6** も前者**を報告している**（**MCT-0043／TEM-0547 の publish 拡張の実形**）。**設計 6.5** は `latestReportOfTicket()` 等の**別読み**を**列挙**している | E | **指示書とワーカー報告に従う**（**最新 `ticket` エントリの payload**）。**設計 6.5 の読み**は**使わない**（**ワーカー報告 §5 の 6** がその理由を書く） |
| **U-14** | **M2-7（CSCP 側の publish 拡張）が入っていない場合の後方互換**。**ワーカー報告 §5 の 2** が「**本番**での**実測**は M2-7 が**入ってから**になる」と報告している | E | **E の受容は M2-7 なし**でも**成立**する（**空のバッジ**が**残る**ことを**確認**すれば**良い**） |
| **U-15** | **受容の直接比較の方法**。**同じ要求**を PHP タワーと C# タワーに**当て**て**応答**を**比べる**。**PHP タワーは `php -S` で**起動**し、C# タワーは `dotnet run` で**起動**する。**2 つを同時に起動**する**必要**がある（**ポート**を**分ける**）。**ツール**を**作る**か、**手動**で**比べる**か | 全 | **推奨: `tools/` に**スクリプト**を**作る**（**使い捨て**コードは `tools/` に置く規則）。**受容の核心**なので**機械化**する価値がある |
| **U-16** | **C# の `LocalAccount` の**引数順**。PHP は 11 引数（`userId` / `userName` / `passwordHash` / `displayName` / `role` / `domainIds` / `stage` / `bio` / `iconId` / `locale` / `createdAt`）。**設計 9.5 は「同じファイル名・同じクラス名・同じメソッド名」**を要求するが、**引数順**の指定は**無い**。**C# の `LocalAccount` は 6 引数**で、`domainIds` が**任意引数**（`= null`） | B, D-1 | **PHP の引数順に揃える**のが**「写し」**として自然。ただし**既存の C# 呼び出し 2 箇所**（`src/Tower/Bootstrap/Seed/FrontSeedPlan.cs:62-73`）を**直す**必要がある。**B のワーカーに判断させる** |

---

## 5. 下ごしらえ自体の所要と根拠

| 指標 | 数 |
|---|---|
| **bash コマンド** | 34 |
| **read ツール**（実読したファイル） | 20 |
| **grep ツール**（内容検索） | 3 |
| **glob / task ツール** | 0 |
| **write ツール** | 3（本書 1 回 + 一時ファイル 2 回。**一時ファイルは最終形に合流済み・削除済み**） |
| **実読したファイル** | 24（下記） |
| **read した行数（概算）** | 約 4,600 行 |
| **実行した検証コマンド** | 1（`dotnet run --project tests/conformance/ConformanceHarness -- --self-test` → **515/515 passed**） |

**実読したファイル（24 本）**

1. `docs/instructions/TOWER-M2-6_instruction.md`（26 行）— 指示書
2. `docs/instructions/MCT-0040_prep.md`（580 行）— **書式の前例**
3. `docs/instructions/MCT-0040-PREP_instruction.md`（31 行）— 前例の指示書
4. `docs/instructions/TOWER-M2-{1,2,3,3A,3B,4,5}_instruction.md`（7 本、計 300 行）— 対象範囲と受け入れ
5. `docs/instructions/TOWER-M2-1_worker-report.md`（冒頭 70 行）— PHP 側の M2-1 の実測
6. `docs/instructions/TOWER-M2-2_worker-report.md`（冒頭 60 行）— PHP 側の M2-2 の実測
7. `docs/instructions/TOWER-M2-5_worker-report.md`（全体 200 行超）— PHP 側の M2-5 の実測と**受容期待値**
8. `docs/tower/TOWER-M2_design.md:737-870`（9.1〜第10章）— 設計のチケット分解と裁定
9. `src/TowerPhp/Application/Front/UserRegistrationService.php`（582 行）— M2-2 / M2-4A の本体
10. `src/TowerPhp/Application/Front/ActorProfileService.php:40-538`（498 行）— M2-4C の本体
11. `src/TowerPhp/Application/Front/IconUploadService.php`（153 行）— M2-4B の本体
12. `src/TowerPhp/Application/Front/TicketBadgeService.php`（216 行）— M2-5 の本体
13. `src/TowerPhp/Domain/Front/ActorProfile.php`（148 行）— M2-4C の値
14. `src/TowerPhp/Domain/Front/FrontIcon.php`（186 行）— M2-4B の値
15. `src/TowerPhp/Domain/Front/{UserSummary.php, UserOperator.php, ActorNamespace.php, ProjectionBadge.php, ProjectionItem.php}`（5 本、計 700 行超）— M2-2 / M2-4C / M2-5 の値
16. `src/TowerPhp/Presentation/TowerController.php:40-220`、`:440-830`（600 行）— API 側の振り分け
17. `src/TowerPhp/Presentation/Front/FrontController.php:100-280`、`:440-640`（380 行）— 経路振り分けと画面
18. `src/TowerPhp/Presentation/Front/{FrontIconAsset.php, FrontViewer.php, PlainHtmlRenderer.php（構造）, UserPageRenderer.php（構造）}`（4 本）— M2-3 / M2-4 / M2-5 の描画
19. `src/TowerPhp/Infrastructure/Front/IconStore.php`（119 行）— M2-4B の保存
20. `src/TowerPhp/Infrastructure/Http/HttpUploadedFile.php`（60 行）— M2-4B の multipart
21. `src/TowerPhp/Bootstrap/TowerBootstrap.php:85-180`（95 行）— PHP の配線
22. `src/Tower/Domain/Entries/EntryKind.cs`（60 行）・`Entry.cs`（201 行）・`CanonicalJson.cs`（114 行）＋ `src/Tower/Domain/Entries/IdentityKey.php`（不在の確認）— C# のエントリの形
23. `src/Tower/Application/Push/PushService.cs`（321 行）・`src/Tower/Application/Front/ProjectionService.cs`（244 行）＋ `src/Tower/Domain/Repositories/ILedgerRepository.cs` — C# の Push と射影
24. `src/Tower/Presentation/{TowerController.cs（499 行）, FrontRoute.cs, Route.cs}` ＋ `src/Tower/Presentation/Front/{FrontController.cs（243 行）, FrontRenderer.cs, PlainHtmlRenderer.cs（168 行）}` ＋ `src/Tower/Bootstrap/{TowerBootstrap.cs（225 行）, TowerKernel.cs, Seed/FrontSeedPlan.cs}` ＋ `src/Tower/Infrastructure/{Front/LocalAccount.cs, Front/LocalAccountStore.cs, Front/LocalAccountProvider.cs, Persistence/TowerDatabase.cs, Persistence/SqliteLedgerRepository.cs（部分）}` ＋ `src/Tower/Domain/Front/{FrontUser.cs, Projection.cs, ProjectionItem.cs}` ＋ `src/Tower/Host/Program.cs` — C# 側の現状
25. `tests/conformance/ConformanceHarness/{Infrastructure/StubTower.cs（2238 行）, Presentation/Program.cs（317 行）, Application/ConformanceRunner.cs（265 行）, Application/FixtureSetLoader.cs（83 行）}` ＋ `tests/conformance/v1/{manifest.json, front.golden.json}` ＋ `tests/conformance/README.md` — 適合ハーネスとフィクスチャ

**使わなかった手段**: Web 検索・外部ネットワーク・リポジトリ外のパス・`git` の変更（`git status` / `git log` の**読み取り**のみ）。**コードの変更は一切していない**。

**下ごしらえの限界（正直な記述）**

- **PHP の全ファイルを読み込んだわけではない**。指示書どおり「PHP は鏡のソース」なので**シグネチャと構造**を読み、**全行を読み込んではいない**。Specifically 未読に近い: `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php`（1,732 行）は**構造とバッジの箇所の断片だけ**、`src/TowerPhp/Presentation/Front/AdminPageRenderer.php`（322 行）は**ファイル一覧と役割だけ**、`src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php`（278 行）は**定数と役割だけ**、`src/TowerPhp/Presentation/Front/FrontHeader.php` は**avatar だけ**、`src/TowerPhp/Application/Bootstrap/BootstrapService.php` は**メソッド一覧と register の骨格だけ**、`src/TowerPhp/Infrastructure/Bootstrap/*.php` は**メソッド一覧だけ**。**これらを読むのは各ピースのワーカー**（§2.7 に範囲を書いた）。
- **PHP の**各 piece の**実装事実の完全性は保障できない**。MCT-0040 の前例が**測定済みの事実と推測を分ける**ようにしているのShared方針を**そのまま踏襲**した。
- **適合ハーネスの `--verify-harness` は走らせていない**（`--self-test` のみ）。**PHP タワーに対する適合実行**も**走らせていない**（PHP の M2-5 ワーカー報告の **190/192**（既知の 2 件の失敗あり）は**転記**であり、**今回実測したものではない**）。
- **C# の 3 スイート（Domain / Contract / E2E）を走らせていない**。**C# のビルドも走らせていない**（`dotnet build` は未実行。`--self-test` のみ実測）。
- **PHP のコードは**一切**変更していない**ので、**受容条件は「PHP の実測値から導いた期待値」**であり、**C# 側で通るかどうかは未検証**。
- **C# の `AuthenticationService`（機械平面）と `Route.cs` の内部は**実読していない**。U-7 / U-8 の判断材料が**不完全**である。

---

## 6. 監査者（堂島）へ未尽の引き継ぎ

1. **分割の承認**: 5 ピース（A/B/C/D/E、D は 4 サブピース）案で良いか。**推奨の駆動順は A → B → C → D → E**。
2. **C と D の担当レーン**: **MiniMax / テトラ / Cue / Muse Code** を推す（C# と PHP の**フロントの差分が 1,732 行**、**multipart と Push の冪等性の差**が同居）。**Qwen4** は A / B / D-1 / D-2 / D-4 / E。
3. **U-3（フロントの見 た目をどこまで写すか）**は**C の大きさを決める**。**最小（受け入れに必要な形だけ）**を推す。**テーマと表示オプションは別チケット**。
4. **U-1（受容ゲート）**: **適合ケースを足さない**（足すなら別チケット）。**PHP と C# の直接比較**を**機械化**することを推す（U-15）。
5. **U-5（C# の Push を PHP と揃えるか）**は**受容の直接比較の前提**。**揃えない**なら比較範囲を**限定**する。
6. **ピース名の付け方**: 先行例（`TOWER-M2-3A` / `-3B`、`TOWER-M2-4A`〜`-4D`）に倣って **TOWER-M2-6A / 6B / 6C / 6D / 6E** を提案する。**チケット番号**は **MCT-0042** から**新しい番号**を**採番**する必要（既存は MCT-0063 まで**採番済み**）。

---

*本書は調査の結果のみを記す。コードは変更していない。commit / push / merge はしていない。*
