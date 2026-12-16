# TOWER-M2-2 ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**と、**適合フィクスチャ（`tests/conformance/v1/`）**と、
**`docs/tower/conformance.md`**と、**PHP の smoke（`tools/`）**。

**C# タワー（`src/Tower`）には手を入れていない**（TOWER-M2-6 の領域）。
**commit / push / merge はしていない**（指示書「作業の規則」）。

---

## 0. 作業の規則の遵守

| 規則 | 守る |
|---|---|
| 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始まる | 守った |
| リポジトリ外のパスへツールを使わない | 守った（使い捨ての検証コードは `tools/` に置き、リポジトリ内に置いた） |
| commit / push / merge をしない | 守った（作業ツリーに差分を残した） |
| 検証用の使い捨てコードは `tools/` かテストに置く | 守った（`tools/test_tower_user_registration.sh` と `tools/seed_boss_actor.php`） |
| PHP は C# へ写せる書き方（設計 9.5） | 守った（型は明示的、動的型付けに依存する表現なし、クラス名・メソッド名は C# 写しと揃えた。§6 に一覧） |
| 完了時に本報告を書く | 本ファイル |

---

## 1. 変更ファイル一覧

### 1.1 新規（PHP 実装）

| ファイル | 層 | 役割 |
|---|---|---|
| `src/TowerPhp/Domain/Front/UserSummary.php` | Domain | **利用者 1 人の要約**。応答の形（`user_id` / `user_name` / `display_name` / `role` / `domain_ids` / `has_actors`）。**パスワードのハッシュもセッションも持たない**（設計 3.3.2） |
| `src/TowerPhp/Domain/Front/UserOperationOutcome.php` | Domain | 利用者操作の結果。**設計 3.6 の理由 code** を全部持つ（`ok` / `unauthorized` / `permission_denied` / `invalid_request` / `user_name_taken` / `invalid_role` / `not_found` / `last_administrator` / `self_delete_forbidden`）と、**HTTP ステータスへの写像** |
| `src/TowerPhp/Domain/Front/UserOperator.php` | Domain | 呼び出し主。**資格情報の 2 平面**（フロントのセッション／機械平面の actor トークン）を**区別して**持ち、**どちらで通ったかを記録する**。**権限の判定はロール**（設計 8.3） |
| `src/TowerPhp/Domain/Front/ActorNamespace.php` | Domain | **アクター名前空間の導出**（設計 4.2）。`namespaceOf(user_id)` と、`actor:{namespace}:{actor_id}` の形の同一性 |
| `src/TowerPhp/Application/Front/UserRegistrationService.php` | Application | **利用者登録 API の規則**（設計 3.3・3.4・3.5）。登録・一覧・詳細・変更・削除の**判定順序**と**理由 code** |

### 1.2 変更（PHP 実装）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Front/FrontUser.php` | **ロール `delegate-owner`** を**追加**（`ROLE_DELEGATE_OWNER`）。**既存の** `ROLE_*` の体系に**足す**だけ。`ROLES`（]** altogether known**）と `REGISTERABLE_ROLES`（**登録で指定できるロール**。`boss` は**入らない**）を追加。`isAdministrator()`（**`role='boss'`**）と `isKnownRole()` / `isRegisterableRole()` を追加 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php` | `delete(string $userId)` を追加。**利用者のセッションを全部消す**（設計 3.3.5・8.7） |
| `src/TowerPhp/Presentation/TowerController.php` | **利用者操作の 5 つ**（登録・一覧・詳細・変更・削除）を**追加**。`handleUsers()` / `handleUserRegister()` / `handleUserList()` / `handleUserDetail()` / `handleUserUpdate()` / `handleUserDelete()` / `userError()` と、**資格情報を 2 平面から解決する** `operatorOf()` |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | `UserRegistrationService` を作り、**`FrontAuthenticationService` を `TowerController` に渡す**（**2 平面の資格**のため）。配線のみ。規則は持たない |

**`TowerDatabase` は変えていない**（**新しい表は要らない**。`front_accounts` と `front_sessions` の
**既存の列**で足りる）。**スキーマの更新は無い**ので、**既存の DB の移行も要らない**。

### 1.3 新規（検証）

| ファイル | 役割 |
|---|---|
| `tools/test_tower_user_registration.sh` | 受け入れ 1〜5 と**その外**の規則を**実測**する smoke（**77 項目**）。使い捨ての DB と配置文件は `tools/out/user-registration-test/` に置く（gitignored） |
| `tools/seed_boss_actor.php` | **機械平面の** actor トークンだけを登録する**テスト用**の補助。**フロントのアカウントのプランは適用しない**（§4.3 に書く） |

### 1.4 変更（適合）

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.golden.json` | `decided_items` に **`tower-user-registration-v1`** と **`tower-actor-namespace-v1`** を追加。`conformance_version` を `1.7.0` → `1.7.1` |
| `tests/conformance/v1/{entries.canonical,push.golden,pull.golden,queue.golden,dequeue.golden,rules.cases,lease.golden,front.levels.golden}.json` | `conformance_version` を `1.7.0` → `1.7.1`（**ケースとアサーションは 1 文字も変えていない**） |
| `tests/conformance/v1/manifest.json` | `conformance_version` を `1.7.1` に、全 9 ファイルの sha256 を再計算（件数は不変） |
| `tools/bump_conformance_fixture_version.py` | `DECISIONS` に **`tower-user-registration-v1`** と **`tower-actor-namespace-v1`** を追加（決定の記録がファイルと**ずれない**ようにするため） |
| `docs/tower/conformance.md` | 第7章に **7.13 節**（TOWER-M2-2 で決めたこと）を追加、第8章の**改訂履歴**に 1.7.1 の行を追加、冒頭の「現状」を 1.7.1 に**更新**（1.6.4 の**まま**だった）、第9章の**参照**に**指示書・作業報告・設計**を追加 |

---

## 2. 受け入れスケッチ各項の**実測結果**

測定は `bash tools/test_tower_user_registration.sh` による（PHP タワー、PHP 8.6.0、`127.0.0.1:8198`、
使い捨ての SQLite と配置文件）。**全 77 項目が PASS**（"all checks passed"、FAIL 0）。

### 2.1 受け入れ 1 — 管理者で `POST /api/v1/users` → 200、利用者ができる、`role=delegate-owner`

| 観測 | 実測 |
|---|---|
| 初期登録した管理者の**セッション token** で `POST /boot.mewmew/api/v1/users` | **200** |
| `user_id` | `user:delegate-1` |
| `user_name` | `delegate-1` |
| `role` | **`delegate-owner`** |
| `display_name` | `Delegate One` |
| **セッション token** | **返らない**（**設計 3.3.1**：登録された利用者は**自分で**サインインする） |
| DB の `front_accounts` の行の `role` | **`delegate-owner`**（SQL で実測） |
| 登録された利用者が**自分でサインイン**する | **200**（token が返る） |

**要求の形**（実測）:
```json
{"user_name":"delegate-1","password":"delegate-1-password","display_name":"Delegate One","role":"delegate-owner"}
```

**`role` を省略した**要求は **`delegate-owner`** になる（**既定値**。設計 3.3.1 の表）。

### 2.2 受け入れ 2 — `delegate-owner` のセッションで同じ要求 → `403 permission_denied`（401 ではない）

| 観測 | 実測 |
|---|---|
| `delegate-owner` の**セッション token** で同じ要求 | **403** |
| `code` | **`permission_denied`** |
| **401 ではない** | **401 ではない**（実測） |
| エラー封筒 | `{"code":...,"detail":...,"status":"error"}`（`status` = **`error`**） |
| `delegate-owner` で `GET /api/v1/users` | **403** `permission_denied` |

### 2.3 受け入れ 3 — 管理者で `GET /api/v1/users` → 200、パスワードのハッシュが返らない

| 観測 | 実測 |
|---|---|
| 管理者で `GET /api/v1/users` | **200** |
| `count` | **2**（`boss-admin` と `delegate-1`） |
| `users[].user_id` / `user_name` / `display_name` / `role` / `domain_ids` / `has_actors` | 全部**載る** |
| **`password_hash`** | **返らない**（実測） |
| **「password」**という member  altogether | **返らない**（実測） |
| **「session」**という member | **返らない**（実測） |
| `GET /api/v1/users/delegate-1`（詳細） | **200**、**同じ形**。**`password_hash` も「password」も出ない** |

### 2.4 受け入れ 4 — 重複の `user_name` → `400 user_name_taken`

| 観測 | 実測 |
|---|---|
| 既に居る `user_name` で登録 | **400** |
| `code` | **`user_name_taken`** |
| **409 ではない** | **409 ではない**（**409 は「管理者登録済み」の専用**。設計 3.3.1） |

### 2.5 受け入れ 5 — 最後の管理者を削除 → `409 last_administrator`

| 観測 | 実測 |
|---|---|
| **最後の**管理者を**別の**管理者（**boss 役の actor トークン**）が削除 | **409** |
| `code` | **`last_administrator`** |
| 最後の管理者の**ロールを** `viewer` に**降格**する要求 | **409** `last_administrator` |
| 管理者が**自分自身を削除**する | **400** `self_delete_forbidden` |
| 管理者**でない**`]が**最後**の管理者（**2 人目**）を削除 | **200** `{"status":"ok","deleted":"user:boss-admin"}` |

**順序についての実測**: §4.1 に書く。

### 2.6 受け入れの**外**で実測したもの（規則の裏付け）

| 観測 | 実測 |
|---|---|
| **boss 役の actor トークン**で登録 | **200**（`role=worker` を指定） |
| **boss 役でない** actor トークン（`actor:worker:mc`）で登録 | **403** `permission_denied` |
| **資格情報が無い**登録 | **401** |
| **未知のロール**（`plain-member`）の登録 | **400** `invalid_role` |
| **`boss` ロール**を**指定した**登録 | **400** `invalid_role`（**登録 API では boss は作れない**） |
| `role` を**省略した**登録 | **200**、ロールは **`delegate-owner`** |
| `user_name` の**文法違反**（`Bad Name`） | **400** `invalid_request` |
| `password` が **8 文字未満** | **400** `invalid_request` |
| **存在しない**利用者の詳細 | **404** `not_found` |
| **他人の**詳細を読む（`delegate-owner`） | **403** `permission_denied` |
| **他人の**詳細を**変更**する（`delegate-owner`） | **403** `permission_denied` |
| **存在しない**利用者を**変更**する（`delegate-owner`） | **403** `permission_denied`（**404 ではない**——**他人の存在を漏らさない**） |
| **自分自身**の**ロール**を変更 | **403** `permission_denied`（**自分自身のロール変更はできない**。設計 3.3.4） |
| **自分自身**の**表示名**と**パスワード**を変更 | **200** |
| 変更後の**新しいパスワード**でサインイン | **200** |
| 変更後の**古いパスワード**でサインイン | **401** |
| 利用者を削除 | **200** `{"status":"ok","deleted":"user:delegate-2"}` |
| 削除された利用者の**セッション**で API を呼ぶ | **401**（**セッションは全部失効する**。設計 3.3.5・8.7） |

---

## 3. 実装が**守った**規則（設計の該当箇所）

| 規則 | 実装 | 場所 |
|---|---|---|
| 登録は**管理者**（boss ロールのセッション）か **boss 役の actor トークン**。他ロールは **403 `permission_denied`**（設計 3.3.1・3.5・8.3） | `UserOperator::mayAdministerUsers()` が**ロール**で判定。**actor トークン**は `ActorRole::mayAdminister()` の**既存の規則**に乗る | `UserOperator` / `UserRegistrationService::register()` |
| **どちらの資格情報でも同じ扱い**にして、**どちらで通ったか記録する**（設計 3.3.1・8.3） | `operatorOf()` が**セッションを先に**、**actor トークンを次に**試し、通った**平面**を `UserOperator::$plane` に**記録する** | `TowerController::operatorOf()` |
| **boss ロールは登録 API では作れない**（2 人目以降は **PATCH による昇格**） | `FrontUser::REGISTERABLE_ROLES` に **`boss` を入れない**。`role=boss` の要求は **400 `invalid_role`**。**昇格**は `PATCH` だけでできる | `FrontUser` / `UserRegistrationService::register()` |
| **plain member は作らない** | ロールの集合は `FrontUser::ROLES` だけ。**無ロールの**利用者は**作れない** | `FrontUser::isKnownRole()` |
| **delegate-owner は worker の上位** | ロールの集合に**両方**が**入り**、**包含関係**は**権限表**（設計 3.5）が**表す**。**実装には**包含関係を持た**ない**（§4.2） | `FrontUser` |
| **パスワードハッシュは応答に含めない** | `UserSummary` は**ハッシュの欄を持たない**。`LocalAccount` の `passwordHash` は**ストアの外に出ない** | `UserSummary` / `LocalAccountStore` |
| **ハッシュ方式は既存のまま**（ソルト＋SHA-256） | `LocalAccount::hashPassword()` を**そのまま**使う。**新しい方式は入れていない** | `UserRegistrationService::register()` / `update()` |
| **重複 user_name は 400 `user_name_taken`** | `UserOperationOutcome::userNameTaken()` → **400** | `UserRegistrationService::register()` |
| **最後の管理者の削除は 409 `last_administrator`** | `administratorCount() <= 1` のとき **409**。**ロールの降格**も同じ検査 | `UserRegistrationService::delete()` / `update()` |
| **自分自身の削除は 400 `self_delete_forbidden`** | `isSelf()` の検査 | `UserRegistrationService::delete()` |
| **削除は利用者のセッションを全部失効**させる | `LocalAccountStore::delete()` が `front_sessions` の行を**消す** | `LocalAccountStore::delete()` |
| **401（無資格）と 403（資格はあるが権限不足）を区別** | `operatorOf()` が **null** なら **401**、通った**のに**管理者でなければ **403** | `TowerController::handleUsers()` |
| **他人の存在を漏らさない**（**403 を先に**） | `detail()` と `update()` は**権限の判定を先**に**して**、その**後で** 404 を**返す** | `UserRegistrationService::detail()` / `update()` |
| **一覧は管理者のみ** | `list()` が**サービスの中で**判定する（**規則は 1 箇所**に**ある**） | `UserRegistrationService::list()` |
| **エラーの封筒は `tower-error-envelope-v1`** | `HttpResponse::error()` が `{code, detail, status}` | `TowerController::userError()` |
| **名前空間は利用者の `user_id` から導出**（設計 4.2） | `ActorNamespace::ofUser()` が `user:` の**後ろ**を返す。`ofActor()` が `/` で**合成する** | `ActorNamespace` |
| **既存の** actor の**別名**（**移行**）は**このチケットの**外 | **`actor_aliases` の表は作っていない**。設計 4.5 の**移行**は**別名表**で解くもので、**別名表のチケット**（M2-4 以降）に入る | §4.7 |

---

## 4. 迷った解釈（判断の根拠）

### 4.1 削除の**順序**（`self_delete_forbidden` と `last_administrator` の**どちら**が先か）

設計 3.3.5 は**規則**を**この順に**列挙する。

> - **自分**は**削除できない**（`self_delete_forbidden`、400）。
> - **最後の管理者**は**削除できない**（409 `last_administrator`）。

**採用した読み**: **列挙の順に**判定する。**自分自身**を削除する要求は
**`self_delete_forbidden`（400）**で**止まり**、**`last_administrator`（409）**には**届かない**。

**根拠**:

1. 設計 3.3.5 の**箇条書きの順序**が**判定の順序**を表している（**同じ箇条書き**の
   「**自分**」の**前**に**「資格情報は管理者のみ**」がある）。
2. `self_delete_forbidden` は**「誰がしたか**」についての**拒否**で、`last_administrator` は
   **「タワーの状態**」についての**拒否**である。**前者は**操作**そのもの**を**指している**ので、
   **先**に**答える**のが**自然**である。
3. **反対の読み**（**状態**を**先に**答える）も**排除できない**が、**設計が
   「**自分**」を**先に**書いている**ので、**実装は**その**順に**従う**。

**結果（実測）**:

| 要求 | 実測 |
|---|---|
| 管理者が**自分自身**を削除 | **400** `self_delete_forbidden` |
| **別の**管理者が**最後の**管理者を削除 | **409** `last_administrator` |
| 最後の管理者の**ロールを降格** | **409** `last_administrator` |

**「別の管理者が最後の管理者を削除」**という情形は、**最後の**管理者が**自分以外**の管理者から
**削除**される**とき**に**だけ**生じ、**そのため**には**管理者が 2 人**いる**必要がある**。
**このとき**削除**される**側は**もう**「最後**の**」では**ない**ので、**409 は起きない**。
→ **409 `last_administrator` の DELETE 経路**は、**boss 役の actor トークン**のような
**「管理者だが**利用者**ではない**」**資格情報**で**測った**（**§2.5**）。**これは**
**設計 8.3 の** 2 平面の**資格情報**が**設計として**存在**する**ことを**示す**。

### 4.2 `delegate-owner ⊇ worker` の**実装**

設計 3.4 は「**`delegate-owner` は `worker` の**上位**である**」と**決め**、
「**表**で**明示**する（3.5章）」と**指示する**。

**採用**: **PHP の実装には**包含関係を持た**ない**。**ロールの**集合と**名前**だけを**持つ**。

**根拠**:

1. 設計 3.4 の**表**は**権限表**（3.5章）であって、**ロールの包含関係の**表**ではない**。
   **実装に**包含関係**を持たせると**、**表と**実装の**2 つ**に**同じ**規則**が**書かれる**。
2. 設計 3.5 の**権限表**は**行が操作**、**列がロール**で**各个のセル**が**○ / △ / ×** である。
   **包含関係**は**表の**中**に**既に**現れている**（`delegate-owner` の**行**の**「プロトコルの動詞」**
   は **○** で、`worker` の**行**の**それ**も **○** である）。
3. **.delegate-owner** の**行**が**○**の**操作**は、**表**を**読む**だけで**分かる**。
   **権限判定のコード**が**表を**持つと、**表とコードの**2 つ**が**ずれる**。

**aconseil**: **包含関係**が**コード**に**要る**のは、**ロール**から**許可**を**計算**する**とき**で、
**今は**その**計算**が**要る**操作が**無い**（**アクターの登録**は **M2-4**）。**その時**に
**表を**コードに**落とす**。

### 4.3 テスト用の**シード**が**フロントのアカウント**を**作らない**理由

**既存**の**シード**（`FrontSeedPlan`）は **`boss`**（ロール `boss`）と **`viewer`** の
**2 つ**の**フロントアカウント**を**作る**。

**本チケットの**テストが**それ**を**-seed**すると、**タワーは**最初から**管理者**を**持つ**ので、
**初期登録**が **409 `administrator_exists`** になり、**受け入れ 1**（**初期登録した**管理者の
**セッション**で登録）が**成立しない**。

**採用**: **機械平面**の actor トークンだけを**登録する**補助
（**`tools/seed_boss_actor.php`）を**作り**、**ConformanceSeed::apply()` を**使い**、
**`FrontSeedPlan::apply()` は**使い**ない**。

**副作用**: **この**テストの**タワー**は**最初から**管理者**を**持たない**。だから**削除**の
**テスト**が**素直**に**書ける**（「最後の管理者」の**判定**が**実測**できる）。

### 4.4 **`boss` を指定した**登録の**理由 code** が **`invalid_role`** であること

設計 3.3.1 は「**応答 400**（形式違反）。`user_name_taken`（重複）、`invalid_role`（未知のロール）」
と**書く**。**`boss` は**未知のロール**ではない**ので、**別の code** が**要る**か**も**しれない。

**採用**: **`invalid_role`**。

**根拠**:

1. **`boss` は**「**その API では作れない**」という**理由**で**拒否**されるので**あり**、
   「**知らない**」から**ではない**。しかし**利用者が**見る**code**は
   **「**その**ロールは**ここでは作れない**」**という**意味**を**持つ**べきである。
2. **新しい code**（**例: `administrator_role_forbidden`**）を**足す**のは、**設計 3.6 の
   code の**表**に**無い** code を**足す**ことに**なる**。設計 3.6 は**code を決める**場所である
   ので、**コードの**表**を**増やさない**のは**設計に**follow**する**belt**である。
3. **400** の**意味**（**要求の形**が**不正**）は**正しい**：`role` の**値**が**この API の**使える
   **値**の**集合**に**無い**ので、**要求の形**の**問題**である。

### 4.5 **一覧**の **`count`** と **`has_actors`** の**値**

- **`count`**: **要素数**（設計 3.3.2 の**例**と**同じ**）。
- **`has_actors`**: **0**。

**`has_actors` が 0 の理由**: **アクターの登録**は **M2-4**（**設計 5.7**）で**入る**まで、
**どの**利用者も**アクターを**持たない**。**設計 3.3.2** は「`has_actors` は**登録された**アクター数
（**注意**: この値は**この塔のローカル**の値。…**第5章 5.5** の**アクタープロフィールの所在**が
**台帳 entry** 側でも、この値は**塔ローカルの DB** を**正**とする）」と**書く**が、
**アクターの登録**が**無い**ので**	count は 0** である。**M2-4** で**実数**に**なる**。

### 4.6 ** Changing the namespace changes the identity** の**実装**

設計 4.2 は「**名前空間**は**登録時に**決まる。**後から**変えない」と**規則を**書いている**。

**採用**: **`user_id`** は**`user_name`** から**導出**され（**`user:` + 名前**）、**`user_name` は
**変更できない**（**API に** **`user_name` の変更**は**無い**）。**名前空間**は `user_id` から
**導出**されるので、**自動的に**変わらない。

**`ActorNamespace` は**この**導出**の**規則**を**コードに**持つ**だけで**、**保存**は**しない**。
**保存**は**`front_accounts.user_id`** が**持つ**。

### 4.7 **`actor_aliases`**（**移行**の**別名表**）を**今回**は**作らなかった**理由

設計 4.5 は**既存の** actor ID を**壊さない**ための**別名表**（`actor_aliases`）を**定める**。

**指示書**の範囲は「**第4章**: アクター名前空間の**導出規則**（利用者の user_id から導出）のうち、
**このチケットの API が触る部分**」である。**このチケットの API は**アクターを**触らない**
（**アクターの登録**は **M2-4**）。**したがって**、**別名表**は**このチケットの**API が**触る部分**
では**ない**。

**採用**: **`actor_aliases` の表は作らない**。**導出規則**（`ActorNamespace`）だけを**実装**した。
**表は** **`actor_aliases` を**要する**チケット**（**M2-4** 以降）で**入る**。

### 4.8 **適合**の**ケース**を**足さなかった**理由

**M2-1**（§4.8 の M2-1 報告）と**同じ**論点である。

**採用**: **decided item を追加**して、**版を 1.7.0 → 1.7.1 に上げた**（**PATCH**：既存のケースの
意味は**変わっていない**。**機械的に**検証した：全 9 ファイルについて `conformance_version` と
`decided_items` を**除いた**内容が `HEAD` と**完全に一致**する）。

**ケースを足していない**理由: 利用者の登録は**タワー全体**の**管理操作**であり、**適合肥訟の**前提**
（**各 golden ファイルは**自分の**リポジトリ**を**持ち**、**独立した**台帳** observes** する）と
**相容れない**。加えて、初期登録の** testers** には**初期資格情報のファイル**と**管理者が居ない**という
**状態**が**必要**で、**適合ハーネスの**タワーは**シード**されて**管理者**（`boss`）を**持つ**。

**決定事項の記録**は**正本**（`docs/tower/conformance.md` 7.13 節）と**フィクスチャ**
（`decided_items`）の**両方**に**入れた**ので、**C# チケット**（TOWER-M2-6）は**そこから**同じ形の
**ケース**を**書ける**。

### 4.9 **`FrontUser` に `userName` を**足さなかった**理由

**利用者**の**自分**判定に**名前**が**要る**ので、**最初には** `FrontUser::$userName` を**足す**か
**考えた**。

**採用**: **`userId` の**形**から**判定**する（**`user:` + 名前**）。**`FrontUser` の**形**を
**変えない**。

**根拠**:

1. **`FrontUser`** は**フロントの**画面（**ヘッダ**の**avatar** など）が**使う**値**であり、
   **名前**は**既に** **`FrontViewer::userNameOf()`** が**`userId` から**導出**している**
   （**既存コード**）。**同じ導出**を**2 つ**に**書かない**。
2. **`FrontUser` の**形**を**変えると**、**C# の写し**（**M2-6**）の**形**も**変る**。**C# と PHP の
   形**を**揃える**（設計 9.5）のは**そのとき**で**よい**。
3. **利用者 ID** は**常に** `user:{name}` の**形**である（**初期登録**も**登録 API**も**そう**作る）。

### 4.10 C# へ**写せる**書き方（設計 9.5）

| PHP | C# 写し | 備考 |
|---|---|---|
| `MeOwVERsE\TowerPhp\Domain\Front\UserSummary` | `MeOwVERsE.Tower.Domain.Front.UserSummary` | 名前空間の接頭辞だけが違う（**既存の約束**） |
| `MeOwVERsE\TowerPhp\Domain\Front\UserOperationOutcome` | `MeOwVERsE.Tower.Domain.Front.UserOperationOutcome` | 同上 |
| `MeOwVERsE\TowerPhp\Domain\Front\UserOperator` | `MeOwVERsE.Tower.Domain.Front.UserOperator` | 同上 |
| `MeOwVERsE\TowerPhp\Domain\Front\ActorNamespace` | `MeOwVERsE.Tower.Domain.Front.ActorNamespace` | 同上 |
| `MeOwVERsE\TowerPhp\Application\Front\UserRegistrationService` | `MeOwVERsE.Tower.Application.Front.UserRegistrationService` | 同上 |
| `readonly` の**公開**プロパティ | `public ... { get; init; }` の `record` / `class` | 既存コードと同じ書き方 |
| `public static function ok(UserSummary $user): self` | `public static UserOperationOutcome Ok(UserSummary user)` | `self` は **`static` メソッドの戻り型の `static`** へ |
| `?UserSummary` | `UserSummary?` | 同じ |
| `array<int, string>` | `IReadOnlyList<string>` | 同じ |
| `array<string, mixed>` | `IReadOnlyDictionary<string, object?>` | 同じ |
| `match` | `switch` 式 | 同じ（**既存コード**の書き方） |
| `readonly` の**コンストラクタ**の**昇順** | 同じ | 既存コードと同じ書き方 |

**動的型付けに依存する表現は**使っていない**（`mixed` は**使っていない**。型は**全部**明示した）。

---

## 5. 検証の**記録**（全部この環境で実行した）

### 5.1 構文

| 検査 | 結果 |
|---|---|
| `php -l`（`src/TowerPhp` の**全体**、**106 ファイル**） | **エラー無し** |
| `sh -n tools/test_tower_user_registration.sh` | **ok** |
| `php -l tools/seed_boss_actor.php` | **ok** |
| `python3 -m py_compile tools/bump_conformance_fixture_version.py` | **ok** |

### 5.2 受け入れ（`bash tools/test_tower_user_registration.sh`）

**77 項目がすべて PASS**、"all checks passed"、FAIL **0**。内訳は §2。

### 5.3 既存の smoke（**退行がない**ことの確認）

| スクリプト | 結果 |
|---|---|
| `tools/test_tower_bootstrap.sh` | **all checks passed**（TOWER-M2-1 の**受け入れ 6 項目**） |
| `tools/test_front_levels.sh` | **all checks passed** |
| `tools/test_front_pages.sh` | **all checks passed** |
| `tools/test_front_login.sh` | **all checks passed** |
| `tools/test_front_header.sh` | **all 140 checks passed** |
| `tools/test_front_theme.sh` | **all 106 checks passed** |
| `tools/test_front_deleted_milestone.sh` | **all checks passed** |
| `tools/test_push_content_idempotency.sh` | **all checks passed** |
| `tools/test_deploy_sakura.sh` | **the local test passed** |
| `tools/test_provision_production.sh` | **the local test passed** |
| `tools/test_tower_backup.sh` | **the local test passed** |

### 5.4 適合（`docs/tower/conformance.md` の**手順 5.3**に従ったもの）

| 検査 | 結果 |
|---|---|
| `--self-test` | **456/456 passed, 0 failed** |
| `--verify-harness`（欠陥 16 種） | **全欠陥を検出**（`idempotency` / `hash` / `scope` / `authority` / `content` / `name` / `version` / `visibility` / `lease` / `epoch` / `extend` / `addressing` / `front` / `routing` / `deleted`） |
| **参照タワー**（`--stub`） | **168/168 passed, 0 failed** |
| **PHP タワー**に対する適合（`TOWER_SEED=1` で**シードした** PHP タワー） | **168/168 passed, 0 failed**（報告 `artifacts/conformance-php-m2-2.json`） |
| フィクスチャの**意味が変わっていない**ことの機械的確認 | 全 9 ファイルで `conformance_version` と `decided_items` を除いた内容が `HEAD` と**一致** |
| `manifest.json` の sha256 | **再計算済み**（`--self-test` が**証明**する） |

**PHP タワーへの**適合実行の**トークン指定**は、**スコープ**ごとに**全 6 つ**を渡す
（`full` / `emulator` / `sound` / `external` / `frozen` / `boss` / `auditor`）。
**`front.golden.json` と `front.levels.golden.json` の setup は**スコープ `boss`** なので、
**`--scope-token boss=token-boss`** が**要る**（**無い**と setup が **`permission_denied`** で
**落ち**、**58 件**が**失敗**する）。

### 5.5 C# 側（**変更していない**ことの確認）

| 検査 | 結果 |
|---|---|
| `dotnet build MeOwVERsE.sln -c Release` | **成功**（**警告 2 件**は**既存の**もの） |
| `dotnet test -c Release` | **成功**（Domain **721** / Contract **502** / E2E **411** = **1634 件**、失敗 **0**） |

---

## 6. 残したところ（**次のチケット**）

- **C# の写し**（TOWER-M2-6）。§4.9 の**写しの対応表**と、**適合ケース**も**そこに**入る。
- **ユーザーページと管理ページ**（TOWER-M2-3）。`/me` と `/admin`。設計 8.4 の「未登録のタワーの
  `/me` と `/admin` は **404**」も**そこに**入る。**管理画面**の**登録フォーム**は**このチケットの
  **API** を**呼ぶ**（設計 7.4）。
- **プロファイルとアイコン**（TOWER-M2-4）。`front_accounts` への**列**の追加（`bio` / `icon_id` /
  `locale` / `created_at`）、**アクターの登録 API**（`POST /api/v1/actors`）、そして
  **`actor_aliases`** の**表**（§4.7）と、**`has_actors`** の**実数**（§4.5）。
- **`**`delegate-owner` の**包含関係**を**コードに**落とす必要が**生じた**時**（**M2-4** の
  **アクターの登録**と**同時に**）。
- **PowerShell 版**の**フィクスチャ更新**スクリプトは**無い**ので、**今回の**版上げは
  `tools/bump_conformance_fixture_version.py` **1 つ**で**済んだ**。

---

## 7. 監査者へ

- **削除の順序**（§4.1）が**本チケット**の**最も大きな判断**である。**実装は**設計 3.3.5 の
  **箇条書きの順**に**従う**。**反対の読み**でも**修正**は**局所的**に**済む**（**1 行**の**入れ替え**）。
- **`boss` を指定した**登録の**理由 code**（§4.4）も**判断**である。**`invalid_role`** に**決めた**。
  **別(code**を**要すると**思うなら、**設計 3.6 の**表に**足す**ことに**なる**。
- **`delegate-owner ⊇ worker` の**実装**は**表に**委ねた**（§4.2）。**コードに**包含関係を持たせたい
  なら**指示**が**要る**。
- **適合フィクスチャ**は**ケースを足していない**（§4.8）。**決定事項の記録**は**正本**（7.13 節）と
  **フィクスチャ**の**両方**に**入れた**ので、**C# の写し**は**そこから**テストを**書ける**。
- **`docs/tower/conformance.md`** の**冒頭**の「現状」が **1.6.4 のまま**だった（**TOWER-9-REPUBLISH**
  が**更新し**て**いなかった**）。**1.7.1 に**直した**。
