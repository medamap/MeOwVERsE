# MCT-0040 下ごしらえ: TOWER-M2-4（PHP）の分割案と事前調査 digest

- 対象チケット: **MCT-0040** = TOWER-M2-4（PHP: プロファイルとアイコン）
- 正本: `docs/tower/TOWER-M2_design.md`（第4章・第5章・9.2・第10章）と `docs/instructions/TOWER-M2-4_instruction.md`
- 本書は**調査のみ**の結果である。コードは変更していない。commit / push / merge もしていない。
- 作業日: 2026-12-20 ／ ブランチ: `ticket/MCT-0040`（作業開始時 `git rev-parse --abbrev-ref HEAD`）

---

## 0. 結論（先に読む部分）

**MCT-0040 は 4 ピースに分割できる。** 分割の切れ目は「塔ローカル」（`front_accounts` の列とファイルシステム上のバイト）と「台帳」（append-only のエントリ）の境界である。設計 5.5 がアクタープロファイルを台帳エントリに置き、設計 5.4 がアイコンのバイトを塔ローカルに置くと決めているので、この境界は実装上も自然に出る。

| ピース | 略称 | 大きさの見立て | 依存 |
|---|---|---|---|
| A | **M2-4A: 利用者プロファイルの列**（`bio` / `icon_id` / `locale` / `created_at`） | 小〜中 | なし |
| B | **M2-4B: アイコンのアップロードと配信**（塔ローカルのバイト + `GET .../assets/icon/{icon_id}`） | 中 | A（`icon_id` 列） |
| C | **M2-4C: アクタープロファイル**（kind `actor-profile` の Push と `POST /api/v1/actors`） | 中〜大 | なし（台帳側のみ） |
| D | **M2-4D: 画面への反映**（`/me`・`/users/{user_name}` に bio とアイコン、アクター一覧） | 中 | A, C |

推奨の駆動順は **A → B → C → D**。ただし C は A/B と独立なので、A の待ち時間を縮めるなら **A → C → B → D** でもよい。設計 9.1 の順序（登録 → プロファイル → 徽章）を崩すものではない（プロファイルの中で分割しているだけ）。

**分割できない部分（不可分として同じピースに残すもの）**を 0.2 に列挙した。主因は「アクター登録 API は Push を通さなければならない（設計 5.7）」ため、**登録の受付と Push の実行は 1 ピースにまとめる**。icon の**検証**（magic number + `getimagesize`）と**保存**も 1 ピースに。

**直接担当させるべきレーン**: 本 4 ピースは PHP レーン（`src/TowerPhp/`）で、**Qwen4（64K コンテキストワーカー）**に 1 ピースずつ渡せる。分割後の各ピースは 1 プロンプト 1 セッションで駆動できる，见込み。とはいえ **ピース C は最も大きい**ため、C の中にも**さらに分割**の余地があるため、1.3 に記録する。

---

## 1. 分割案

### 1.1 分割の根拠（何が不可分か）

以下は**同一ピースに閉じ込める**。これらを割ると「1 ピースが自己完結しない」:

| 不可分なまとまり | 理由（設計の該当節） |
|---|---|
| **利用者プロファイルの列の追加**（`front_accounts` への `bio`/`icon_id`/`locale`/`created_at` の追加）と **その読み書き** | 設計 5.2 は「既存の表に列を足す。**新しい表を作らない**」と明記。列の追加と、それを使う表示・保存は 1 つの単位。 |
| **アイコンの検証と保存と配信** | 設計 5.4:「検証（magic number と getimagesize の両方）と、塔ローカルへの保存と、`GET .../assets/icon/{icon_id}` の配信」。**icon_id → ファイル名**の導出規則（5.4「パスは導出する。DB はパスを持たない」）が保存と配信を直結させる。 |
| **アクターの登録受付と台帳への Push** | 設計 5.7:「**アクターの登録は Push を通す**（台帳 entry として積む）。**API はその Push の結果を返す**」。登録の受付（検証・名前空間決定）と Push の実行は分けると「Push の結果」を返す意味が失われる。 |
| **actor-profile エントリの kind 定義と帰属規則** | 設計 5.5 の実装の形:「新しい kind `actor-profile` を追加する（`EntryKind::ACTOR_PROFILE`）」+ ドメイン設計 2.3 の「node / actor 登録簿等の共通エントリ | **帰属なし**（domain_id = null）」。kind の追加と `domainOfEntry()` の帰属規則は同時にく.parameters。 |
| **利用プロファイル editing（PATCH /api/v1/users/{user_name}）** | 設計 5.7:「利用者の更新とプロファイルの更新は**同じ操作**である」。既存の `PATCH /api/v1/users/{user_name}`（`UserRegistrationService::update()`）に `bio` を載せる形になるため、A の実装に同居する。 |

### 1.2 ピース一覧

---

#### ピース A — M2-4A: 利用者プロファイルの列（`bio` / `icon_id` / `locale` / `created_at`）

**やること**

1. `front_accounts` に列を足す: `bio`（TEXT, 既定 `''`）、`icon_id`（TEXT, 既定 NULL）、`locale`（TEXT, 既定 `'ja'`）、`created_at`（TEXT, 登録の時刻）。
   - 既存 DB への**不足分だけの追加**（`stage` 列の時の前例どおり `PRAGMA table_info('front_accounts')` を見て、無いときだけ `ALTER TABLE`）。
   - `CREATE TABLE IF NOT EXISTS` の定義にも列を足す。
2. `LocalAccount` に `bio` / `iconId` / `locale` / `createdAt` を持ち、`LocalAccountStore` の `all()` / `save()` が読み書きする。
3. `UserSummary`（API の応答形状）と `UserRegistrationService` の `register()` / `update()` / `summaryOf()` が `bio` を運ぶ。
   - `PATCH /api/v1/users/{user_name}` の要求に `bio` を載せられるようにする（設計 5.7「利用者の更新とプロファイルの更新は同じ操作」）。
   - `bio` の上限は 500 文字（設計 5.2）。**超えたときの拒否は設計に reason code が無い**（→ 未決 U-1）。
4. `UserPageRenderer`（`/me` と `/users/{user_name}`）が `bio` を表示する（既存 CSS クラス `meta-list` / `meta-item` / `meta-label` / `meta-value` を使う）。

**やらないこと（範囲外）**

- アイコンのアップロード・配信（→ B）。
- ヘッダのアバター（avatar）の差し替え（`header-avatar-image`）— アイコンの URL が要るため **B に**含める（設計 5.6「`.icon` の要素を足すだけで済む」）。
- アクタープロファイル（→ C）とアクター一覧の表示（→ D）。
- `locale` の**実際の表示への反映**（多言語化）— 設計 5.2 は列の存在のみを定める。→ 未決 U-2。

**触るファイル（実測した既存ファイル）**

| ファイル | 触り方 |
|---|---|
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | `front_accounts` の CREATE 定義（228-236 行）に列追加。既存の `addStageColumnToTheFrontAccounts()`（265-279 行）と同じ **`PRAGMA table_info` による不足分追加**の形で 4 列を足す。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccount.php` | コンストラクタ（29-38 行）に `bio` / `iconId` / `locale` / `createdAt` を追加。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php` | `all()`（31-51 行）の SELECT → `LocalAccount` 映射、`save()`（66-88 行）の INSERT/ON CONFLICT の列挙。`stageOf()`（185-196 行）と同じ「無い列は null として読む」写法。 |
| `src/TowerPhp/Domain/Front/UserSummary.php` | `toWire()`（45-56 行）に `bio` を追加。 |
| `src/TowerPhp/Application/Front/UserRegistrationService.php` | `register()`（88-150 行）、`update()`（211-302 行）、`summaryOf()`（385-400 行）に `bio` を秤す。 |
| `src/TowerPhp/Presentation/Front/UserPageRenderer.php` | `render()`（55 行〜）に `bio` の行を追加。 |
| `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php` | `LocalAccount` の生成（100-129 行）が新引数に当たるので、既定値を渡す。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php` | `authenticate()`（41-64 行）が `FrontUser` を組む。`bio` を `FrontUser` に載せるならここ。 |
| `src/TowerPhp/Domain/Front/FrontUser.php` | `bio` を `FrontUser` に持たせる場合（103-111 行）。 |
| `src/Tower/...`（C#） | **触らない**（M2-6 の範囲）。 |

**受け入れ条件（機械判定できる形）**

1. `PRAGMA table_info('front_accounts')` に `bio` / `icon_id` / `locale` / `created_at` の 4 列が現れる。**既存 DB に列を足しただけで、既存行の値は変わらない**（`bio=''`、`icon_id=NULL`、`locale='ja'`、`created_at` は登録時刻）。
2. `POST /{repo}.mewmew/api/v1/users`（boss セッション）で `{"user_name":"u1","password":"...","bio":"こんにちは"}` → 200、`GET /{repo}.mewmew/api/v1/users/u1` の応答に `bio` が `"こんにちは"` で載る。
3. `PATCH /{repo}.mewmew/api/v1/users/u1`（本人セッション）で `{"bio":"新しい"}` → 200、`GET .../users/u1` の `bio` が `"新しい"`。
4. `GET /{repo}.mewmew/me`（本人セッション）の HTML に `data-meta="bio"` の行と `こんにちは` が現れる。
5. 新規スモーク `tools/test_tower_user_profile.sh` が全項目合格。
6. 既存スモーク `test_tower_user_registration` / `test_tower_bootstrap` / `test_front_user_pages` / `test_front_admin_page` / `test_front_login` / `test_front_pages` / `test_front_levels` / `test_front_header` / `test_front_theme` / `test_front_stages` / `test_front_cache` / `test_front_deleted_milestone` が全合格。
7. 適合: `--self-test` と PHP タワーでの適合実行が現行数で全件合格（版を上げないので**件数は変わらない**）。
8. 変更した PHP ファイル全てが `php -l` で clean。

---

#### ピース B — M2-4B: アイコンのアップロードと配信

**やること**

1. **検証**（設計 5.4）:
   - 受理形式は **PNG / JPEG のみ**（GIF と SVG は拒否）。
   - サイズ上限 **512 KiB**（512 KiB 超は `400 invalid_icon`）。
   - 寸法上限 **512×512 ピクセル**（超は `400 invalid_icon`）。
   - **magic number**（PNG は `89 50 4E 47 0D 0A 1A 0A`、JPEG は `FF D8 FF`）と、**画像として読めること**（`getimagesize` 相当）の**両方**が通らなければ拒否。
   - 拡張子で判断しない。
2. **保存**（塔ローカル）:
   - 置き場所 `data/icons/{namespace}/{actor_id}.{ext}`（利用者のアイコンは `data/icons/users/{user_name}.{ext}`）。
   - `icon_id` は **sha256 の先頭 16 hex**。**DB はパスを持たない**（パスは `icon_id` から導出する）。
   - 書き込みは `data/icons/` 配下。`TowerBootstrap::repositoryRoot()`（360-364 行）がリポジトリのルートを渡すので、同じ方式で `data/icons` の置き場所を導出する。
3. **配信**:
   - `GET /{repository}.mewmew/assets/icon/{icon_id}`。
   - `icon_id` の形は **16 hex**。不正な形は **404**（**正規表現で検査してからファイルを開く**。目录走査は形検査で防ぐ）。
   - 応答: `Content-Type` は拡張子から（`image/png` / `image/jpeg`）、`Cache-Control: public, max-age=86400`、**ETag は sha256**（MCT-0032 のロゴの `max-age=31536000, immutable` とは**別**）。
   - **無認証で配信してよい**。
4. **アップロード入口**:
   - 利用者: 設計 5.7 は `POST /{repository}.mewmew/api/v1/users/{user_name}/icon`（multipart、`icon` の 1 ファイル）と書くが、指示書の受け入れ 1 は `POST /me/icon` と書く。**この食い違いは未決 U-3**（→ 0.4）。
   - アクター: `POST /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}/icon`（設計 5.7）。→  bacterium **C の API と同じ Application 入口**を呼ぶ。
   - 応答: `{"status":"ok","icon_id":"a1b2c3d4e5f60718"}`（設計 5.7）。

**やらないこと（範囲外）**

- `front_accounts.icon_id` への**保存**（列の追加は A がやる。**値を書き込む**のは A と B のどちらでもよいが、B が書き込むなら A の `icon_id` 列定義が前提）。
- ヘッダのアバター（avatar）の差し替え — 実体が B にあるので、**B の中で `header-avatar-image` を足す**（設計 5.6）。
- アクタープロファイルの**Push**（→ C）。B は actor の icon の**バイト**だけを受け持つ。
- バッジの描画（→ M2-5）。

**触るファイル**

| ファイル | 触り方 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontController.php` | `assets/icon/{icon_id}` の**経路追加**。既存の静的資産の行き方（`FrontLogo::addresses()` 107-109 行 → `handleLogo()` 708-724 行 → `HttpResponse::binary()`）に**そっくり**でよい。`FrontLogo::addresses()` は `segments` が 2 個を要求するので、アイコンは 3 個（`assets` / `icon` / `{icon_id}`）で判定が必要。 |
| `src/TowerPhp/Presentation/Front/FrontLogo.php` | 参考実装（`ASSET_SEGMENT='assets'` 23 行、`addresses()` 58-63 行、`CONTENT_TYPE` 29 行、`MAX_AGE` 35 行）。アイコンは別の segment なので**別クラス**（例 `FrontIcon`）を作るのが形が合う。 |
| `src/TowerPhp/Infrastructure/Http/HttpResponse.php` | `binary()`（41-44 行）が既に**バイナリ**を返す。追加は不要。 |
| `src/TowerPhp/Infrastructure/Http/HttpKernel.php` | `bodyOf()`（126-138 行）が `body['binary']` をそのまま書く。**追加は不要**。 |
| `src/TowerPhp/Infrastructure/Http/HttpRequest.php` | **`multipart/form-data` の読み出しが無い**（`formBody()` は `application/x-www-form-urlencoded` のみ、115-133 行）。multipart を読む仕組みが**要る**。 |
| `src/TowerPhp/Application/Front/IconUploadService.php`（**新**） | 検証・保存・`icon_id` 導出。既存_layers の(Application/Infrastructure/Presentation) 作法に従う。 |
| `src/TowerPhp/Infrastructure/Front/IconStore.php`（**新**） | `data/icons/` への書き込みと読み出し。 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | 配線を追加（`kernel()` 89-175 行）。`repositoryRoot()`（360-364 行）が `data` を作っている前例。 |
| `src/TowerPhp/Presentation/Front/FrontHeader.php` | `avatar()`（101-111 行）に `<img class="header-avatar-image">` の分岐。**アイコンの URL が要る**ので `FrontViewer` に `iconId` を持つ必要がある → `FrontViewer`（31-35 行）のコンストラクタ拡張。 |
| `src/TowerPhp/Presentation/Front/FrontViewer.php` | `iconId` を保持可能にする。`initial()`（75-83 行）のフォールバック規則は**そのまま**（5.6「初期文字のフォールバックは MCT-0032 のクラスを使う」）。 |
| `src/TowerPhp/Presentation/Front/Themes/*.css`（7 ファイル） | `header-avatar-image` の 1 ルール。**既存のクラス**（`header-avatar` / `header-avatar-letter`）を使い、**新しい視覚言語を作らない**（設計 5.6）。`bright.css` の `.header-avatar`（77-90 行）と `.header-avatar-letter`（91 行）が型。 |

**受け入れ条件（機械判定できる形）**

1. `POST /{repo}.mewmew/api/v1/users/{user_name}/icon` に 512 KiB 以下の PNG → 200、応答に `icon_id` が **`^[0-9a-f]{16}$`** に一致する。
2. 512 KiB 超の PNG → **400**、理由 code `invalid_icon`。
3. PNG でない bytes（例: `hello`）→ **400 `invalid_icon`**。GIF / SVG も 400。
4. 512×512 を超える PNG → **400 `invalid_icon`**。
5. `GET /{repo}.mewmew/assets/icon/{icon_id}` → 200、その bytes と一致、`Content-Type: image/png`、`Cache-Control: public, max-age=86400`（**ETag あり**）。
6. `GET /{repo}.mewmew/assets/icon/ZZZZ`（16 hex でない）→ **404**。16 hex でも**存在しない** → 404。**ファイル systems 走査で 404 以外が出ない**。
7. `GET .../assets/icon/{icon_id}` は**認証なしで** 200（Cookie なし・Authorization なし）。
8. `data/icons/` 配下に**ファイルが 1 つ**できる。`front_accounts` の `icon_id` 列に 16 hex が入る。**`front_accounts` にパス列は無い**（`PRAGMA table_info` で確認）。
9. ヘッダのアバター（avatar）の HTML が `header-avatar-image` の `<img>` を持ち、`header-avatar-letter` の文字を**重ねない**（5.6「両方を重ねない」）。
10. 新規スモーク `tools/test_tower_icon_upload.sh` が全項目合格。

---

#### ピース C — M2-4C: アクタープロファイル（kind `actor-profile` と Push、`POST /api/v1/actors`）

**やること**

1. **kind の追加**: `EntryKind::ACTOR_PROFILE = 'actor-profile'`（`src/TowerPhp/Domain/Entries/EntryKind.php`）。`KNOWN`（34-51 行）にも追加。`isKnown()`（54-57 行）が真になる。
2. **帰属規則**: `SqliteLedgerRepository::domainOfEntry()`（313-336 行）に `actor-profile` の**帰属なし**（`domain_id = null`）の規則を足す。ドメイン設計 2.3 の「node / actor 登録簿等の共通エントリ | 帰属なし（domain_id = null） | リポジトリ内の全スコープに配信する」。
   - 現状のコード（329-331 行）は `NODE` と `EVENT` だけを帰属なしにしている。**`actor-profile` をそこに入れる**形になる。
3. **identity key**: 設計 5.5「identity: **`namespace` + `actor_id`** の組が同一性」。→ `IdentityKey::of()`（`src/TowerPhp/Domain/Entries/IdentityKey.php` 33-41 行）に `actor-profile` の**第 3 の型**（kind / namespace / actor_id）を足す。**現行は 3 要素固定**（`splitIdentityKey()` は `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` 212-219 行）なので、**要素数**の扱いを決める必要がある（→ 未決 U-4）。
4. **登録 API**: `POST /{repository}.mewmew/api/v1/actors`
   - 要求 body: `{"actor_id":"writer","display_name":"Writer","bio":"...","kind":"writer"}`。
   - **名前空間は要求に含めない**（所有者から決まる。設計 5.7）。**自分の名前空間の外への登録は 403 `permission_denied`**。
   - **登録は Push を通す**（台帳 entry として積む）。**API はその Push の結果を返す**。
   - 応答 200: `{"status":"ok","actor_id":"actor:delegate-1:writer","namespace":"delegate-1","display_name":"Writer"}`。
   - `actor_id` の文法: 英小文字・数字・ハイフン・アンダースコア、**1〜32 文字**（設計 4.1）。
   - `namespace` は `ActorNamespace::ofUser($userId)`（`src/TowerPhp/Domain/Front/ActorNamespace.php` 38-44 行）で導出。**既存の `ActorNamespace` クラスがある**（`isValid()` 104-115 行、`identityOf()` 92-95 行）。
   - **編集**: `PATCH /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}`。
5. **所有者**: `owner_user_id` は所有者の `user_id`（設計 5.3）。
6. **push の経路**: **既存の PushService を使う**（`src/TowerPhp/Application/Push/PushService.php`）。`inspect()`（91-238 行）が kind ごとに検査するので、`actor-profile` が既存の検査を外れるようにする必要がある:
   - `malformation()`（`src/TowerPhp/Domain/Entries/Entry.php` 139-157 行）は kind が既知なら通る。
   - **`domainOfEntry()` が null を返すと**、`PushService::inspect()` の scope 検査（142-149 行）は `domainId === null` なので**通る**。権限検査（151-175 行）も `domainId === null` なら `authorityOf()`（352-377 行）が null を返すので**通る**。
   - **content idempotency**（186-189 行）は `IdentityKey::of()` が null を返せば**通る**（= 毎 Push が新エントリ）。設計 5.5 は「同じ組のエントリが複数あれば、**最新のエントリ**が各フィールドを勝つ」と書いているので、**同一性キーを持つ**才是設計どおりの読み。ただし実装が「最新が勝つ」aggregation を持つかは → 未決 U-4。
   - `nameConflict()`（382-423 行）は `DOMAIN` / `MILESTONE` 以外では null。
   - **凍結検査**（200-209 行）は `domainId === null` なので**通る**。
   - `checkExpectedVersion()`（213-216 行）は `actor-profile` が state transition でないので通る。
   - **Append の実体**: `SqliteLedgerRepository::append()`（221-272 行）。
7. **入口の置き場所**: API 平面は `src/TowerPhp/Presentation/TowerController.php` の `dispatch()`（98-135 行）が `self::USERS` を特別扱いしている（114-117 行）ので、`self::ACTORS` を**同じ形**で追加する。資格情報は **2 平面**（設計 8.3）: `operatorOf()`（573-598 行）と同じ写法。

**やらないこと（範囲外）**

- アイコンのバイト（→ B）。C の `actor-profile` payload は `icon_id`（識別子だけ）を**載せるだけ**。
- バッジの描画（→ M2-5）。
- 既存アクターの**移行**と `actor_aliases` 表（設計 4.5）— 指示書の範囲は「既存アクターの移行は ID を書き換えず、塔ローカルの新表 `actor_aliases` で別名を割り当て」だが、**実装上是別チケット相当**（→ 0.5 の推奨と未決 U-5）。
- `actor:boss` の**特別扱い**の実装（設計 4.5 の一覧）— 設計 10 章 未決 4 の推奨 (a) のまま。**既存 ID は壊さない**。
- 画面への反映（→ D）。
- `payload` 内の actor 参照の**書き換え**（設計 10 章 未決 2 の推奨 (a): 書き換えない）。

**触るファイル**

| ファイル | 触り方 |
|---|---|
| `src/TowerPhp/Domain/Entries/EntryKind.php` | `ACTOR_PROFILE` 定数（16-31 行）と `KNOWN`（34-51 行）。 |
| `src/TowerPhp/Domain/Entries/IdentityKey.php` | `of()`（33-41 行）に `actor-profile` の型を足す。 |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `domainOfEntry()`（313-336 行）に帰属なし。`splitIdentityKey()`（212-219 行）の要素数の扱いが要るかも。 |
| `src/TowerPhp/Application/Push/PushService.php` | `inspect()`（91-238 行）— 既存の検査順を壊さないこと。`actor-profile` は `domainId === null` なので既存検査の大部分は素通りする。 |
| `src/TowerPhp/Application/Front/ActorProfileService.php`（**新**） | 登録・編集の規則（名前空間の決定、actor_id の文法、403）。 |
| `src/TowerPhp/Domain/Front/ActorProfile.php`（**新**） | 値。payload への写像。 |
| `src/TowerPhp/Presentation/TowerController.php` | `ACTORS` 定数（45-52 行のあたり）、`dispatch()`（98-135 行）、`handleActors()`（`handleUsers()` 521-562 行の型）、`operatorOf()`（573-598 行、2 平面）。 |
| `src/TowerPhp/Domain/Front/ActorNamespace.php` | **既存のクラス**。`ofUser()`（38-44 行）、`isValid()`（104-115 行）、`identityOf()`（92-95 行）。`actor_id` の**1〜32 文字**の文法は**ここに無い**ので足す必要がある（→ U-6）。 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | 配線を追加（`kernel()` 89-175 行）。PushService（100 行）と DomainTree / repositories は既に渡っている。 |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | 新 kind 用の**集約**が要るなら**インタフェース**に追加（→ U-4）。 |

**受け入れ条件（機械判定できる形）**

1. `POST /{repo}.mewmew/api/v1/actors`（boss セッション、`{"actor_id":"writer","display_name":"Writer","kind":"writer"}`）→ 200、応答が `{"status":"ok","actor_id":"actor:delegate-1:writer","namespace":"delegate-1","display_name":"Writer"}` の形。
2. `GET /{repo}.mewmew/api/v1/pull`（`since=0`）の `entries` に **kind `actor-profile`** のエントリが**見える**。payload が `namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` / `owner_user_id` の形。
3. **別の所有者**が同じ `actor_id`（`writer`）を登録 → **別のアクター**。2 つのエントリの `namespace` が異なり、`actor_id` 列が `actor:delegate-1:writer` と `actor:delegate-2:writer` で**違う**。
4. 自分の名前空間の外（`namespace` を含む要求、あるいは別所有者の namespace を指定する要求）→ **403 `permission_denied`**。
5. `actor_id` の文法違反（`"Writer"` 大文字、33 文字以上、`"a/b"`）→ 400。
6. 名前空間**無しの**要求は**無視**される（要求に含めない。設計 5.7）。
7. `PATCH /{repo}.mewmew/api/v1/actors/{namespace}/{actor_id}` → 200、`display_name` / `bio` が新しい `actor-profile` エントリとして**積まれる**（追記型。旧エントリは消えない）。
8. 認証なしで `POST /api/v1/actors` → 401。
9. `PATCH` で**他人の名前空間** → 403。
10. 新規スモーク `tools/test_tower_actor_profiles.sh` が全項目合格。

---

#### ピース D — M2-4D: 利用者画面と所有者画面への反映

**やること**

1. `GET /{repo}.mewmew/me`（M2-3A の画面）に**自分のアクターの一覧**を出す。表示は **名前空間付き**:`actor:delegate-1:writer` の表示は **`writer`（`delegate-1`）**、ツールチップ（title 属性）に完全な同一性（設計 4.3）。
2. `GET /{repo}.mewmew/users/{user_name}`（M2-3A の画面）に**その利用者が所有するアクター**の一覧を出す（**所有者画面**）。同じ表示形。
3. `bio` を**利用者画面**に載せる（→ A が列を追加している前提。表示は A と同じ箇所に置くか、D に置くかは**設計上 A の持ち**だが、A 単独でも画面に出る）。
4. **フォールバック**: アイコンが当該塔に無いときは**初期文字の円**（設計 5.5「徽章の描画はアイコンの存在に依存しない」／5.6）。
5. **所有者が自分のアクターだけを見る**ことの権限（設計 3.5 の表）。

**やらないこと（範囲外）**

- バッジ（5 役）の描画（→ M2-5）。M2-5 の指示書は「アイコンが登録されていれば登録アイコン、無ければ頭文字円」と書いているので、**アイコン形は M2-5 が使う**。D は**利用者画面**の側だけ。
- アイコンの**アップロード**（→ B）と**Push**（→ C）。
- `actor_aliases` の移行（→ U-5）。
- `/admin` 画面へのアクター欄（設計 7.4 のアクター節は M2-4 の範囲。指示書には「利用者画面と所有者画面への反映」とだけ書いてある → U-7）。

**触るファイル**

| ファイル | 触り方 |
|---|---|
| `src/TowerPhp/Presentation/Front/UserPageRenderer.php` | `render()`（55 行〜）にアクター一覧のセクションを追加。既存 CSS クラス（`page` / `page-narrow` / `section` / `section-head` / `section-title` / `meta-list` / `meta-item` / `meta-label` / `meta-value`）を使う。 |
| `src/TowerPhp/Application/Front/ActorProfileService.php` | C が作る**同じ** Application 入口から**読み**（一覧）を使う。画面は**専用**の状態変更経路を作らない（M2-3B の前例: 画面の POST は API と同じ Application 入口を呼ぶ）。 |
| `src/TowerPhp/Domain/Front/UserSummary.php` | `actorCount`（35 行）が 0 固定（`UserRegistrationService::summaryOf()` 397 行の `0`）— 実数に Probably change。 |
| `src/TowerPhp/Presentation/Front/FrontViewer.php` | 初期文字フォールバックの規則は**既存のまま**（75-83 行）。 |
| `src/TowerPhp/Presentation/Front/Themes/*.css` | 既存クラス**だけ**。新クラスが要るなら最小。 |

**受け入れ条件（機械判定できる形）**

1. `GET /{repo}.mewmew/me`（本人セッション）の HTML に**自分のアクター**の `writer` と**名前空間** `delegate-1` が載り、`title` 属性に `actor:delegate-1:writer` が載る。
2. `GET /{repo}.mewmew/users/{user_name}`（boss セッション）の HTML に**その利用者のアクター**が載る。
3. **他人のアクター**は `/me` に**出ない**。
4. `actor_id` だけが `title` に載り、`writer（delegate-1）` のような**表示形**で**HTML**に出る（JSON 射影は完全な同一性。設計 4.3）。
5. `user_name` の**完全一致**でない表示は無い。
6. 新規スモーク `tools/test_front_actor_profiles.sh` が全項目合格。

---

### 1.3 分割の最終形（推奨）

```
MCT-0040 (TOWER-M2-4)
├── A: M2-4A 利用者プロファイルの列（bio / icon_id / locale / created_at）
├── B: M2-4B アイコンのアップロードと配信
├── C: M2-4C アクタープロファイル（actor-profile kind と Push、POST /api/v1/actors）
└── D: M2-4D 利用者画面と所有者画面への反映
```

**直接担当させるべきレーンの推奨**

- **Qwen4（64K コンテキストワーカー）**: ピース A / B / D。A は小さい。B は multipart の読み出しが要るので**プロンプト 1 枚に収まるか要確認**（→ 0.6）。D は既存画面の改装なので**収まる**。
- **MiniMax / テトラ / Cue / Muse Code**: ピース C。C は（a）新しい kind の追加、（b）Push 経路への理解、（c）同一性集約（U-4）の未決、が**同居する**ため、**64K に丸ごと入れるのは risky**。C をさらに割る案は 0.3。
- **Split の判断**: 4 ピースとも**実装の事実が 1 プロンプトに収まる**見込み。**無理に割らない**（設計 9.1「1 チケット 1 セッションで駆動できる大きさに切る」に従う）。

### 1.4 分割の**代替案**（推奨しないが、記録する）

指示書の受け入れ 1〜5（設計 9.2 M2-4）は**5 つの項目**からなる。**5 ピース**に割る案も考えられた:

| 案 | 評価 |
|---|---|
| E1: アイコンの検証と保存 / E2: アイコンの配信 / E3: actor-profile の kind と Push / E4: `POST /api/v1/actors` / E5: 画面反映 | **却下**。E1 と E2 は icon_id → ファイル名の導出で直結しており、**分开ると「保存の形式」と「配信の形式」がずれる**（設計 5.4）。E3 と E4 も同上（5.7「登録は Push を通す。API はその Push の結果を返す」）。 |
| F1: front_accounts の列 / F2: 利用者プロファイルの編集（PATCH） / F3: アイコン / F4: アクター / F5: 画面 | **却下**。F1 と F2 は `front_accounts` の**同じ列**と**同じ `LocalAccount`** を触るので、割ると**型の変更が 2 ピースに分散**する（設計 9.5「同じファイル名・同じクラス名・同じメソッド名」を C# へ写す前提でも不利）。 |

---

## 2. ピースごとの事前調査 digest

### 2.1 契約の要約（指示書・設計 → ワーカーへ渡す圧縮形）

**全体（4 ピース共通）**

- 設計正本: `docs/tower/TOWER-M2_design.md`（第4章 4.1〜4.6、第5章 5.1〜5.8、9.2 の M2-4、9.4 の適合フィクスチャ、第10章の裁定）。
- 指示書: `docs/instructions/TOWER-M2-4_instruction.md`。
- **第4章の要点**: アクターの同一性は `actor:{namespace}:{actor_id}`。namespace は所有者の `user_id` から導出（`user:delegate-1` → `delegate-1`）。**多重委譲**は `/` で合成（`actor:delegate-1:writer` → `delegate-1/writer`）。namespace は**登録時に決まり、後から変えない**。**同じ actor_id が 2 つの所有者に居ても別々のアクター**。**`actor:boss` は名前空間無しの特別扱いのまま**。**既存の actor ID は壊さない**（`actor_aliases` 別名表で解く）。
- **第5章の要点**: 利用者プロファイルは `front_accounts` の**行**（既存表に列を足す。**新しい表を作らない**）。アクタープロファイルは**台帳エントリ（新 kind `actor-profile`）を正典**＋塔ローカルキャッシュ（5.5 の決定 (B) ＋ (A)）。アイコンの**バイトは台帳に載せない**。アイコンの**実体は塔ローカル**、`icon_id` だけが台帳に載る。**repository 分割時は塔ローカルのまま、移動先では初期文字円にフォールバック**（未決 3 の推奨 (a)）。
- **第10章の裁定**: 未決 2（payload 内の actor 参照は**書き換えない**、推奨 (a)）、未決 3（アイコンは塔ローカルのまま、推奨 (a)）、未決 4（`actor:boss` だけ特別扱い、推奨 (a)）、未決 5（owner が居る repository が正本、推奨 (a) を M2 の範囲とする）。
- **第9章**: 実装は **PHP が先、C# は写し**（M2-6）。**PHP は C# へ写せる書き方**で書く（9.5）。**同じファイル名・同じクラス名・同じメソッド名**。
- **スレッド**: `front_accounts` の `stage` 列の前例（TOWER-11-DISCLOSURE-STAGES）と `icon_id` 列は形が違う（`stage` は NOT NULL ではない TEXT、`icon_id` も NULL 可）。**既存行の値を変えない**（列の追加だけ）。

**A 固有**: `bio`（自由記述、日本語可、**500 文字まで**）、`icon_id`（NULL はアイコン無し）、`locale`（`ja`/`en`、任意、既定 `ja`）、`created_at`（登録の時刻）。`display_name` がプロファイルの名前（**別**の `profile_name` は作らない）。

**B 固有**: PNG / JPEG のみ（GIF / SVG は拒否）。**512 KiB** 以下、**512×512** 以下。**magic number と「画像として読めること」の両方**。`icon_id` = **sha256 の先頭 16 hex**、`[0-9a-f]{16}`。`GET /{repository}.mewmew/assets/icon/{icon_id}`、`Cache-Control: public, max-age=86400`、**ETag は sha256**、**無認証可**、不正な icon_id は **404**。

**C 固有**: payload は `namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` / `owner_user_id`。**identity は namespace + actor_id の組**。`POST /{repo}.mewmew/api/v1/actors`、要求 `{"actor_id","display_name","bio","kind"}`、**名前空間は要求に含めない**、**自分の名前空間の外は 403 `permission_denied`**、応答 `{"status":"ok","actor_id":"actor:{ns}:{id}","namespace":"{ns}","display_name":"..."}`。**登録は Push を通す**。編集は `PATCH /{repo}.mewmew/api/v1/actors/{namespace}/{actor_id}`。

**D 固有**: 表示は `actor_id` を主、namespace を副次 → `writer`（`delegate-1`）、括弧は CSS で小さく。ツールチップ（title 属性）に完全な同一性。**JSON 射影は完全な同一性**（4.3「表示と同一性を混ぜない」）。

### 2.2 実測した実装事実（全部 ファイルパス ＋ 行番号つき）

> **確度についての注意**: 以下は `grep` と実読で**確認した**事実のみ。**推測は 1 つも書いていない**。確認できなかったものは 2.5 の未決に列挙した。

#### (1) `front_accounts` の定義と移行の置き場

| 事実 | 位置 |
|---|---|
| `front_accounts` の CREATE 定義は `TowerDatabase::migrate()` の中。列は `user_id`（PK）/ `user_name`（UNIQUE）/ `password_hash` / `display_name` / `role` / `domain_ids`（NOT NULL DEFAULT `'[]'`）/ `stage`（TEXT, NULL 可） | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:228-236` |
| `migrate()` は `TowerDatabase::__construct()` から**毎回**呼ばれる（`$this->migrate();`） | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:35`（コンストラクタ）、`:116-253`（migrate） |
| **列の追加の前例**: `addStageColumnToTheFrontAccounts()` が `PRAGMA table_info('front_accounts')`（267 行）で列名を集め、`stage` が無ければ `ALTER TABLE front_accounts ADD COLUMN stage TEXT`（278 行）。**表が無ければ return**（273 行）、**既にあれば return**（273 行）。**既存行は書き換えない** | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:252`（呼び出し）, `:265-279`（本体） |
| **C# 側**の `front_accounts` は `stage` **が無い**（`user_id`/`user_name`/`password_hash`/`display_name`/`role`/`domain_ids` だけ） | `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:211-218` |
| 読み書きは `LocalAccountStore` が**全部**持つ（`SELECT *`） | `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php:31-51`（all）, `:56-59`（find）, `:66-88`（save）, `:99-107`（delete） |
| `save()` は `INSERT ... ON CONFLICT (user_name) DO UPDATE SET ...`（UPSERT） | `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php:68-88` |
| `stage` の「無い列は null として読む」写法 | `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php:185-196`（`stageOf()`） |
| セッションは `front_sessions` テーブル（`token_hash` PK / `user_id` / `expires_at`） | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:238-242` |
| ローカルファイルには**この書き方の前例**がある | `docs/tower/deploy-sakura.md:360-372`（`stage` 列の追加手順）、`:385`（手順） |

#### (2) `FrontController` の経路振り分け

| 事実 | 位置 |
|---|---|
| 入口は `handle(FrontRoute $route, HttpRequest $request)`。**セグメント列**で分岐する | `src/TowerPhp/Presentation/Front/FrontController.php:97-237` |
| 定数: `SIGN_IN_SEGMENT='sign-in'`（58）/ `LOGIN_SEGMENT='login'`（61）/ `LOGOUT_SEGMENT='logout'`（64）/ `ME_SEGMENT='me'`（67）/ `USERS_SEGMENT='users'`（70）/ `ADMIN_SEGMENT='admin'`（73） | `src/TowerPhp/Presentation/Front/FrontController.php:58-73` |
| **静的資産は木称作前に**答える: `FrontLogo::addresses($route->segments)`（107 行）→ `handleLogo()`（108 行）。`handleLogo()`（708-724 行）は 405 チェック → `logoBytes()`（732-741 行、`assets/meowverse-logo.png` を読む）→ `HttpResponse::binary(200, $bytes, [Content-Type, Content-Length, Cache-Control])` | `src/TowerPhp/Presentation/Front/FrontController.php:107-109, 708-724, 732-741` |
| **`/me` と `/users/{name}`** は木称作前に答える（137-142 行）。`/admin` と `/admin/users` は 148-155 行 | `src/TowerPhp/Presentation/Front/FrontController.php:137-155` |
| **GET 以外は 405**（`method_not_allowed`）。この検査は**予約セグメントの処理のあと**（157-159 行） | `src/TowerPhp/Presentation/Front/FrontController.php:157-159` |
| `FrontLogo::addresses()` は **`segments` が 2 個**で `['assets','logo']` であるかを要求する。**アイコンは 3 個**（`assets`/`icon`/`{icon_id}`）なので**別判定**が要る | `src/TowerPhp/Presentation/Front/FrontLogo.php:58-63` |
| セグメント列は `FrontRoute::parse()` が作る（`/{repo}.mewmew/...` の `repo` を除いた残りを `array_slice($segments, 1)`） | `src/TowerPhp/Presentation/Front/FrontRoute.php:41-59` |
| **API 平面**は `HttpKernel::addressesApi()` が判断して `TowerController` へ渡す（`segments[1] === 'api'`） | `src/TowerPhp/Infrastructure/Http/HttpKernel.php:73-75, 103-116` |
| `FrontController` の**コンストラクタ引数**は**すべて nullable**（`?UserPageRenderer $userPages = null` 等）で、**未配線なら 404**（`userScreensMissing()` 655-661 行、`adminScreenMissing()` 603-609 行） | `src/TowerPhp/Presentation/Front/FrontController.php:75-89, 603-609, 655-661` |
| 認証の**資格情報**は 3 つ依次: クエリの `credential` → `Authorization: Bearer` → Cookie `mewmew_front_session` | `src/TowerPhp/Presentation/Front/FrontController.php:995-1010`（`credentialOf()`） |

#### (3) `UserRegistrationService` の形

| 事実 | 位置 |
|---|---|
| `final class UserRegistrationService` — **Application 層**。`LocalAccountStore` を**注入**（65-67 行）。**HTTP の規則を持たない**（答えを outcome で返す） | `src/TowerPhp/Application/Front/UserRegistrationService.php:33-67`（特に 30-31 行のコメント） |
| 操作: `register()`（88-150 行）/ `list()`（160-172 行）/ `detail()`（184-195 行）/ `update()`（211-302 行）/ `delete()`（317-341 行） | 同上 |
| **検査の順序**が docblock に書いてある（`register()` 72-84 行）: ①権限 ②要求の形 ③user_name の重複 ④書き込み。**権限の拒否は 403 `permission_denied`（401 ではない）** | `src/TowerPhp/Application/Front/UserRegistrationService.php:72-84, 90-94` |
| 静的ヘルパ: `isValidUserName()`（448-455 行、**`^[a-z0-9][a-z0-9_-]*$`、3〜32 文字**）/ `isValidPassword()`（462-466 行、8〜128）/ `text()`（477-481 行）/ `textList()`（495-511 行）/ `stageOf()`（416-437 行） | 同上 |
| outcome の型は `UserOperationOutcome`。reason code は `user_name_taken` / `invalid_role` / `invalid_stage` / `not_found` / `last_administrator` / `self_delete_forbidden` / `permission_denied` / `invalid_request` | `src/TowerPhp/Domain/Front/UserOperationOutcome.php:32-59`（定数）, `:87-208`（ factories） |
| **`summaryOf()`** が `UserSummary` を組む。`actorCount` は **0 固定**（`0` を渡す） | `src/TowerPhp/Application/Front/UserRegistrationService.php:385-400`（特に 397 行） |
| `UserSummary::toWire()` は `user_id`/`user_name`/`display_name`/`role`/`domain_ids`/`has_actors`/`stage` | `src/TowerPhp/Domain/Front/UserSummary.php:45-56` |
| **2 平面の資格情報**: `UserOperator::ofUser()` / `UserOperator::ofActor()`、`mayAdministerUsers()` | `src/TowerPhp/Domain/Front/UserOperator.php:50-63, 96-102` |
| **API 側の入口**: `TowerController::handleUsers()` が `operatorOf()` で資格を解き、`segments[1]` で分岐（`users` / `users/{name}`） | `src/TowerPhp/Presentation/TowerController.php:521-562, 573-598` |
| `dispatch()` は `self::USERS` を**特別扱い**して、認証サービスより**先に**回す | `src/TowerPhp/Presentation/TowerController.php:114-117` |

#### (4) `TowerBootstrap` の配線

| 事実 | 位置 |
|---|---|
| `TowerBootstrap::kernel()` が**composition root**。`TowerDatabase` → `SqliteRepositoryRegistry` / `SqliteTokenRegistry` / `SqliteNodeRegistry` / `LocalAccountStore` を組む | `src/TowerPhp/Bootstrap/TowerBootstrap.php:89-96` |
| `UserRegistrationService` は 1 箇所で作られ（121 行）、**`TowerController` と `FrontController` の両方**に渡される（142 行 / 170 行） | `src/TowerPhp/Bootstrap/TowerBootstrap.php:121, 142, 170` |
| `TowerController` のコンストラクタは**後ろ 4 つが nullable**（`?BootstrapService`, `?BootstrapConfigProvider`, `?UserRegistrationService`, `?FrontAuthenticationService`） | `src/TowerPhp/Presentation/TowerController.php:54-68` |
| `FrontController` のコンストラクタは**後ろ 6 つが nullable** | `src/TowerPhp/Presentation/Front/FrontController.php:75-89` |
| `data` を作���ている前例: `cachePath()` が `repositoryRoot() . '/data' . '/cache'` | `src/TowerPhp/Bootstrap/TowerBootstrap.php:204-218` |
| `repositoryRoot()` は `dirname(__DIR__, 3)`（`src/TowerPhp/Bootstrap/TowerBootstrap.php` → `src/TowerPhp` → `src` → リポジトリ） | `src/TowerPhp/Bootstrap/TowerBootstrap.php:360-364` |
| `databasePath()` は `TOWER_DATABASE_PATH` 環境変数 → `src/TowerPhp/public/config.php` → `data/tower.sqlite` の順 | `src/TowerPhp/Bootstrap/TowerBootstrap.php:320-327, 333-346, 351-355`; `src/TowerPhp/public/config.php:15-20` |
| `FrontController` には `new CachedProjectionService(new ProjectionService(), $this->frontProjectionCache())` が入る（**投影はキャッシュされる**） | `src/TowerPhp/Bootstrap/TowerBootstrap.php:161` |

#### (5) 台帳エントリの push 経路（actor-profile を積むために使う既存の仕組み）

| 事実 | 位置 |
|---|---|
| **`EntryKind`** が**既知の kind** を列挙。`KNOWN` は `private const` の連想配列。`isKnown()` は `isset(self::KNOWN[$kind])` | `src/TowerPhp/Domain/Entries/EntryKind.php:16-31`（定数）, `:34-51`（KNOWN）, `:54-57`（isKnown） |
| `ticketDependent()`（64-74 行）と `stateTransition()`（81-86 行、`VERDICT` のみ）は**別**のもの。`actor-profile` はどちらにも**入らない** | 同上 |
| **`PushService::inspect()`** の検査順（docblock 71-90 行）: ①形 ②権限（visibility-rule 専用）③id の重複 ④sha256 ⑤スコープ ⑥正本 ③'内容冪等 ⑦名前衝突 ⑦'凍結 ⑧状態遷移 → **`append()`** | `src/TowerPhp/Application/Push/PushService.php:91-238`（`inspect()`） |
| `domainOfEntry()` が **null** を返すと**スコープ検査は素通り**（`$domainId !== null && ...`）、**正本検査も素通り**（`authorityOf()` が null） | `src/TowerPhp/Application/Push/PushService.php:142-149, 151-175, 352-377` |
| **凍結検査**も `domainId !== null` 前提で素通り | `src/TowerPhp/Application/Push/PushService.php:200-209` |
| `nameConflict()` は `DOMAIN` / `MILESTONE` 以外では null | `src/TowerPhp/Application/Push/PushService.php:382-423` |
| `duplicateOfContent()` は `IdentityKey::of()` が null を返せば**素通り**（＝毎 Push が新エントリ） | `src/TowerPhp/Application/Push/PushService.php:253-260`; `src/TowerPhp/Domain/Entries/IdentityKey.php:33-41` |
| **`IdentityKey::of()`** は `MILESTONE` / `TICKET` / `DOMAIN` の 3 つだけ。**其它は null** | `src/TowerPhp/Domain/Entries/IdentityKey.php:33-41` |
| 内部形は **kind + NUL + domainId + NUL + slugOrTicket** の**3 要素固定**。`splitIdentityKey()` が `explode("\0")` で 3 個を要求し、**個数と違うときは `array{'','',''}`** | `src/TowerPhp/Domain/Entries/IdentityKey.php:22-24, 49-77`; `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:212-219` |
| `SqliteLedgerRepository::domainOfEntry()` の帰属表: `DOMAIN` → payload の `domain_id`／payload に `domain_id` があればそれ／`BOUNDARY` → `source_domain_id`／**`NODE` と `EVENT` → null（帰属なし）**／`ticketId` があればチケットの domain／**それ以外 → null** | `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:313-336`（特に 329-331 行） |
| `append()` は head watermark を 1 増やし、`entries` に 1 行**追記**する（`payload` は `json_encode(..., JSON_UNESCAPED_UNICODE)`）。**`domain_id` 列に `domainOfEntry()` の値を記録** | `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:221-272`（特に 227-253 行） |
| `entries` テーブルの定義（`repository`,`id`,`watermark`,`kind`,`ticket_id`,`actor_id`,`created_at`,`payload`,`sha256`,`domain_id`、PK `(repository, id)`） | `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:133-145` |
| **Pull** は `domainOfEntry()` が null のエントリを**全スコープに配信**する（共通要素） | `src/TowerPhp/Application/Pull/PullService.php:68-89`（特に 74-79 行） |
| **正本の帰属表**（ドメイン設計 2.3）: 「node / actor 登録簿等の共通エントリ \| **帰属なし（domain_id = null）** \| リポジトリ内の全スコープに配信する」 | `docs/tower/TOWER_domain_design.md:90` |
| `Entry::malformation()` は「id 空」「kind 空」「**未知の kind**」「sha256 空」「payload が JSON オブジェクトでない」を弾く | `src/TowerPhp/Domain/Entries/Entry.php:139-157` |
| `Entry::fromWire()` が wire から `Entry` を作る（`id`/`kind`/`ticket_id`/`actor_id`/`created_at`/`payload`/`sha256`） | `src/TowerPhp/Domain/Entries/Entry.php:177-191` |
| `CanonicalJson::sha256($payload)` が**正規形**の sha256。Push は**宣言された sha256 と比較**する | `src/TowerPhp/Application/Push/PushService.php:132-139` |

#### (6) 適合フィクスチャの decided item の追加方法と版の上げ方

| 事実 | 位置 |
|---|---|
| **版は `MAJOR.MINOR.PATCH`**。表: 「ケースの追加。既存のケースの意味が変わらない」→ **PATCH**。「既存ケースのアサーションの意味が変わる」→ **MINOR**。「正規形の規則が変わる／演算子の意味が変わる／ケースの削除／プローブの形式が変わる」→ **MAJOR** | `docs/tower/conformance.md:215-225`（5.2） |
| **版は `manifest.json` の `conformance_version` と全フィクスチャファイルの `conformance_version` に書く。両者は常に一致** | `docs/tower/conformance.md:225` |
| **変更の手続き 8 ステップ**: ①影響の特定（`spec_refs` に書く。**該当なしは不可**）②版の決定 ③決定の記録（この文書の改訂履歴に版・日付・変更内容・理由・対応する仕様の節）④正本の更新 ⑤フィクスチャと manifest の更新（**sha256 を再計算**）⑥`--self-test` ⑦`--verify-harness` ⑧監査者レビュー | `docs/tower/conformance.md:227-236`（5.3） |
| manifest は**各ファイルの sha256 を固定**する。`--self-test` が検査する | `docs/tower/conformance.md:238-242`（5.4） |
| **現行版は 1.8.0** | `tests/conformance/v1/manifest.json:2`; `docs/tower/conformance.md:5` |
| manifest のファイル一覧（9 ファイル）と `cases` 数 | `tests/conformance/v1/manifest.json:12-67` |
| **`decided_items` は各 golden ファイルの `spec_refs` の直後**にある。`{ "note": ..., "items": [ {"id","item","decided_in"} ] }` | `tests/conformance/v1/front.golden.json:13-16` |
| `decided_items` の**実例**（`tower-user-registration-v1` / `tower-actor-namespace-v1` / `tower-bootstrap-registration-v1`） | `tests/conformance/v1/front.golden.json:37`（bootstrap-registration-v1）, `:42`（user-registration-v1）, `:47`（actor-namespace-v1） |
| **`tower-actor-namespace-v1` は既に存在する**（M2-2 が 1.7.1 で追加）。**M2-4 で追加するのは `tower-actor-profile-entry-v1` と `tower-icon-upload-v1`**（設計 9.4 が列挙） | `tests/conformance/v1/front.golden.json:37`（bootstrap-registration）/ `:42`（user-registration）/ `:47`（actor-namespace）; `docs/tower/TOWER-M2_design.md:826-827` |
| **決定事項は**「本文の表（9.4）と**フィクスチャの `decided_items.items[].id`** に**同じ名前**で**記す**」 | `docs/tower/TOWER-M2_design.md:829` |
| **版を上げるツール**が**既にある**: `tools/bump_conformance_fixture_version.py`。`DECISIONS` 辞書（26-364 行）に**ファイル名 → decided item のリスト**を置き、**`spec_refs` の直後に `decided_items` を置き直す**（396-410 行）、**manifest の sha256 を再計算**（412-414 行）、**`cases` 数も数え直す**（417-421 行）。既定版は `VERSION = "1.1.1"`（21 行）だが**引数で指定できる**（381 行） | `tools/bump_conformance_fixture_version.py:19-25, 26-364, 380-447` |
| **`DECISIONS` に今ある M2 系の decided item**: `tower-bootstrap-registration-v1`（206-217 行）/ `tower-user-registration-v1`（219-239 行）/ `tower-actor-namespace-v1`（241-249 行）— すべて **`front.golden.json`** 側 | `tools/bump_conformance_fixture_version.py:178-250` |
| **「M2-2 はケースを 1 件も足していない」前例**: 7.13 節は「決定事項の記録は正本とフィクスチャの両方に入れたので、C# の写しはそこからテストを書ける」と書く。**理由**は「利用者の登録はタワー全体の管理操作であり、適合肥訟の前提（各 golden ファイルは自分のリポジトリを持つ）と相容れない」 | `docs/tower/conformance.md:546-548` |
| 改訂履歴の**書式**（版・日付・変更内容・理由・対応する仕様の節） | `docs/tower/conformance.md:590-599`（8 章の表） |

#### (7) 既存スモークの置き場と書き方

| 事実 | 位置 |
|---|---|
| スモークは `tools/*.sh` に**bash** で書かれる。**成果物は `tools/out/` 配下**（gitignore 済み） | `tools/test_tower_user_registration.sh:18-20`（`# Every artifact of the test goes under tools/out/, which is gitignored.`） |
| 共通の形: `set -eu`（22 行）／`REPOSITORY_ROOT="$(cd "$(dirname "$0")/.." && pwd)"`（24 行）／`OUT="${REPOSITORY_ROOT}/tools/out/<name>"`（25 行）／`PORT="${TOWER_..._PORT:-8198}"`（26 行）／`HOST="127.0.0.1"`／`REPOSITORY="users"`／`rm -rf "${OUT}"; mkdir -p "${OUT}"`（30-31 行）／`DB="${OUT}/tower.sqlite"`（33 行）／`cleanup()` + `trap cleanup EXIT`（37-44 行）／`FAILURES=0`（46 行） | `tools/test_tower_user_registration.sh:22-46` |
| 判定関数: `check <name> <expected> <observed>`（52 行）／`contains <name> <needle> <file>`（65 行）／`absent <name> <needle> <file>`（78 行）／`json <file> <path>`（91 行、python3 で読む）／`status <headers file>`（122 行、awk で 2 番目の欄） | `tools/test_tower_user_registration.sh:52-125` |
| **タワー起動**: `php -S "${HOST}:${PORT}" "${REPOSITORY_ROOT}/src/TowerPhp/public/router.php"` を `TOWER_DATABASE_PATH` / `TOWER_BOOTSTRAP_CONFIG` を付けて**バックグラウンド**で起動（135-139 行）。起動を待つループ（141-150 行）。`trap` で kill | `tools/test_tower_user_registration.sh:130-151` |
| **初期化**: `tower-bootstrap.ini` に `bootstrap_user` / `bootstrap_password` / `bootstrap_enabled` を書く（130-133 行） | `tools/test_tower_user_registration.sh:130-133` |
| **初期登録**: `POST .../api/v1/bootstrap/register` で `bootstrap_user`/`bootstrap_password`/`user_name`/`password`/`display_name` を送る（168-170 行）。`session_token` を取り出す（172 行） | `tools/test_tower_user_registration.sh:167-173` |
| **2 平面**の歩き方: `Authorization: Bearer ${BOSS_TOKEN}`（セッション）と `Authorization: Bearer token-boss`（boss の actor トークン）の両方（494-515 行） | `tools/test_tower_user_registration.sh:494-515` |
| **actor トークンの登録**は `php tools/seed_boss_actor.php`（`TOWER_DATABASE_PATH` と `TOWER_BOOTSTRAP_CONFIG` を付けて） | `tools/test_tower_user_registration.sh:158-161`; `tools/seed_boss_actor.php`（全体） |
| **終了判定**: `FAILURES` が 0 なら `all checks passed` で `exit 0`、そうでなければ `exit 1`（517-523 行） | `tools/test_tower_user_registration.sh:517-523` |
| **フロント系**のスモークの例: `tools/test_front_user_pages.sh`（MCT-0054 / TOWER-M2-3A）、`tools/test_front_admin_page.sh`（MCT-0055 / TOWER-M2-3B）、`tools/test_front_header.sh`（TOWER-8-HEADER）、`tools/test_front_login.sh`、`tools/test_front_levels.sh`、`tools/test_front_theme.sh`、`tools/test_front_stages.sh`、`tools/test_front_cache.sh`、`tools/test_front_deleted_milestone.sh`、`tools/test_front_pages.sh`、`tools/test_tower_bootstrap.sh` | `tools/`（ディレクトリ一覧） |
| フロント系のスモークは**シード済み boss の資格情報**を使う（`AUTH=(-H "Authorization: Bearer front-session-boss")`） | `tools/test_front_header.sh:36-38` |
| **シード**の plan: `FrontSeedPlan` が `boss` / `viewer` / 3 つの stage アカウントを作り、**固定のセッショントークン**を開く（`front-session-boss` など） | `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php:27-136`（定数 27-90 行、`apply()` 96-137 行） |
| **`SeedPlan`** が actor トークンを登録（`actor:worker:mc` / `actor:worker:cue` / `actor:worker:tetra` / `actor:boss` / `actor:auditor:top`） | `src/TowerPhp/Bootstrap/Seed/SeedPlan.php:42-95` |

#### (8) 其它の実測事実（断片を出す）

| 事実 | 位置 |
|---|---|
| **`HttpRequest` に multipart の読み出しが無い**。`formBody()` は `content-type` が `application/x-www-form-urlencoded` のときだけ（118 行）、`jsonBody()` は JSON だけ（140-147 行）。**ファイルアップロードの受け皿が無い** | `src/TowerPhp/Infrastructure/Http/HttpRequest.php:107-147` |
| `HttpRequest::fromGlobals()` は `$_GET` / `$_SERVER` / `php://input` から作る。**`$_FILES` を使っていない** | `src/TowerPhp/Infrastructure/Http/HttpRequest.php:34-60` |
| `HttpResponse::binary()` が**バイナリ**を返す（`body['binary']`）。`HttpKernel::bodyOf()` が `body['binary']` を**そのまま書く** | `src/TowerPhp/Infrastructure/Http/HttpResponse.php:41-44`; `src/TowerPhp/Infrastructure/Http/HttpKernel.php:126-138` |
| **`ActorNamespace` クラスが既にある**（`ofUser()` / `ofActor()` / `ofActorIdentity()` / `identityOf()` / `isValid()`）。`isValid()` の slug 文法は **`^[a-z0-9][a-z0-9_-]*$`**、区切りは `/`（`ELEMENT_SEPARATOR`） | `src/TowerPhp/Domain/Front/ActorNamespace.php:18-116` |
| **`actor_id` の「1〜32 文字」**の文法は `ActorNamespace` に**無い**（`isValid()` は namespace 用で**長さの制限なし**） | `src/TowerPhp/Domain/Front/ActorNamespace.php:104-115` |
| `ActorRole::of()` は actor ID の**第 2 区画をロールとして読む**（設計 4.1 が言う**再解釈**の対象） | `src/TowerPhp/Domain/Auth/ActorRole.php:52-65` |
| **`FrontViewer::initial()`** は `mb_substr($source, 0, 1, 'UTF-8')` の**先頭 1 文字**（日本語対応）。設計 5.6 が引用する**既存規則そのもの** | `src/TowerPhp/Presentation/Front/FrontViewer.php:75-83` |
| `FrontHeader::avatar()` は `<span class="header-avatar" data-avatar="viewer" aria-hidden="true">` の**中に**`<span class="header-avatar-letter">` を持つ。**すでに画像差替えの余白がある**（docblock 89-99 行が「letter lives in an element of its own ... so that an image may take the place of the letter later」） | `src/TowerPhp/Presentation/Front/FrontHeader.php:101-111`（特に 93-95 行） |
| `FrontViewer` の docblock が**「the accounts of the front carry no image yet (the user profiles are a later ticket)」**と書いている | `src/TowerPhp/Presentation/Front/FrontViewer.php:21-23` |
| CSS の `.header-avatar`（`display:inline-flex` / `border-radius:999px` / `overflow:hidden`）と `.header-avatar-letter` は**7 テーマ全部**にある | `src/TowerPhp/Presentation/Front/Themes/bright.css:77-91`（他: code.css 84-98, dark.css 83-97, happy.css 84-98, mono.css 77-91, standard.css 82-96, tricolor.css 79-93） |
| **`UserPageRenderer`** は `render(string $repository, UserSummary $user, ?FrontRenderContext $context = null): string`。`NAME = 'story-user'`。`meta-list` / `meta-item` / `meta-label` / `meta-value` を使う | `src/TowerPhp/Presentation/Front/UserPageRenderer.php:21-115`（特に 24 行、55 行、78-88 行） |
| `FrontRenderContext` は `FrontViewer` を**任意**で持つ（`$user === null ? null : FrontViewer::of($user)`） | `src/TowerPhp/Presentation/Front/FrontController.php:214-221` |
| `LocalAccountProvider::authenticate()` が `FrontUser` を組む（`userId`/`displayName`/`role`/`domainIds`/`[]`/`stage`）。**`bio` や `iconId` は渡っていない** | `src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php:41-64` |
| `FrontUser` のコンストラクタは `userId`/`displayName`/`role`/`domainIds`/`attributes`/`stage`。**`attributes` があるが**フロントは**解釈しない**（保持するだけ） | `src/TowerPhp/Domain/Front/FrontUser.php:103-111`（特に 98-99 行） |
| `php` の **`getimagesize` / `finfo_open` / `gd` は手元で有効**（`php -r` で確認: いずれも `true`） | 実測（`php -r 'var_dump(function_exists("getimagesize"), function_exists("finfo_open"), extension_loaded("gd"));'`) |
| ローカル PHP の版は **8.6.0** | 実測（`php -v`） |
| **`router.php`** は**ウェブルート（`src/TowerPhp/public/`）に実在するファイル**だけを自分把它们で処理し、**その他**を `index.php` に渡す。`src/TowerPhp/public/` の中身は `config.php` / `index.php` / `router.php` の 3 つだけ。→ **`data/icons/` はウェブルート外**（リポジトリの `data/` 目录下）なので**ファイルとして直接は公開されない**。アイコンの配信は**コントローラの経路**が担う（`assets/icon/{icon_id}`） | `src/TowerPhp/public/router.php:20-31` |
| **`tools/` の bash スモークは `bash tools/xxx.sh` で走らせる**（M2-3A/3B の指示書の受け入れがそう書いている） | `docs/instructions/TOWER-M2-3A_instruction.md:36-41` |

### 2.3 ワーカーが読むべきファイルと行範囲（読む範囲の上限）

各ピースごとに「**必読**（設計の該当節）」と「**参照**（既存実装の型）」を分ける。**必読**は全読む、**参照**は該当行だけ。

**全ピース共通（必読）**

- `docs/tower/TOWER-M2_design.md:319-406`（第4章）、`:409-529`（第5章）、`:746-786`（9.2 の M2-4）、`:819-835`（9.4・9.5）、`:838-869`（第10章）
- `docs/instructions/TOWER-M2-4_instruction.md:1-41`（全体）
- `docs/tower/conformance.md:205-242`（第5章 版管理）、`:266-290`（第7章の冒頭）、`:525-548`（7.13 の前例）

**A 必読**: 上記 ＋ `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php:113-253`（migrate と列追加の前例）、`:255-279`（`addStageColumnToTheFrontAccounts`）
**A 参照**: `src/TowerPhp/Infrastructure/Front/LocalAccount.php:16-38`、`src/TowerPhp/Infrastructure/Front/LocalAccountStore.php:31-88`、`:185-196`、`src/TowerPhp/Domain/Front/UserSummary.php:29-56`、`src/TowerPhp/Application/Front/UserRegistrationService.php:88-150`、`:211-302`、`:385-400`、`src/TowerPhp/Presentation/Front/UserPageRenderer.php:55-115`、`src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php:96-137`

**B 必読**: 上記 ＋ `docs/tower/TOWER-M2_design.md:448-461`（5.4）、`:494-511`（5.5 の 2 段持ち・5.6 の合成）
**B 参照**: `src/TowerPhp/Presentation/Front/FrontController.php:97-160`（経路の並び）、`:699-741`（handleLogo と logoBytes）、`src/TowerPhp/Presentation/Front/FrontLogo.php:20-88`、`src/TowerPhp/Infrastructure/Http/HttpRequest.php:34-147`、`src/TowerPhp/Infrastructure/Http/HttpResponse.php:31-44`、`src/TowerPhp/Infrastructure/Http/HttpKernel.php:118-138`、`src/TowerPhp/Presentation/Front/FrontHeader.php:53-111`、`src/TowerPhp/Presentation/Front/FrontViewer.php:16-83`、`src/TowerPhp/Bootstrap/TowerBootstrap.php:189-218`、`:348-364`、`src/TowerPhp/Presentation/Front/Themes/bright.css:75-95`（型，其它 6 テーマも同じ形）

**C 必読**: 上記 ＋ `docs/tower/TOWER-M2_design.md:321-359`（4.1〜4.4）、`:463-501`（5.5）、`:513-523`（5.7）、`docs/tower/TOWER_domain_design.md:76-91`（2.3 の帰属表）
**C 参照**: `src/TowerPhp/Domain/Entries/EntryKind.php:14-98`、`src/TowerPhp/Domain/Entries/IdentityKey.php:26-78`、`src/TowerPhp/Domain/Entries/Entry.php:139-191`、`src/TowerPhp/Application/Push/PushService.php:43-238`、`:240-377`、`src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:212-272`、`:313-336`、`src/TowerPhp/Domain/Front/ActorNamespace.php:18-116`、`src/TowerPhp/Presentation/TowerController.php:40-135`、`:505-600`、`src/TowerPhp/Domain/Front/UserOperator.php:23-103`、`src/TowerPhp/Application/Pull/PullService.php:62-89`、`src/TowerPhp/Bootstrap/TowerBootstrap.php:89-175`

**D 必読**: 上記 ＋ `docs/tower/TOWER-M2_design.md:341-358`（4.3 の表示形・4.4 の例）、`:503-511`（5.6）
**D 参照**: `src/TowerPhp/Presentation/Front/UserPageRenderer.php:21-160`、`src/TowerPhp/Application/Front/UserRegistrationService.php:385-400`、`src/TowerPhp/Domain/Front/UserSummary.php:29-56`、`src/TowerPhp/Presentation/Front/FrontViewer.php:68-83`、`src/TowerPhp/Presentation/Front/FrontHeader.php:88-111`

### 2.4 未決（推測で埋めず列挙）

| ID | 未決 | 影響するピース | 取り扱い |
|---|---|---|---|
| **U-1** | `bio` が **500 文字超**のときの**拒否の形**が設計にない。reason code が無い（`invalid_request` を使うのが自然だが**設計に無い**） | A | ワーカーは推測で進めず**未決として報告**。候補を报告中に出すなら `invalid_request`（既存、5.2 の要求の形違反）と `invalid_bio`（**新設**） |
| **U-2** | `locale` 列の**実際の用途**が設計 5.2 に無い（`ja`/`en` の既定のみ）。**多言語表示**は本研究の範囲外 | A | 列の存在だけを満たす。多言語化は**別チケット**の才对 |
| **U-3** | **アイコンのアップロード入口の食い違い**: 設計 5.7 は `POST /{repo}.mewmew/api/v1/users/{user_name}/icon` と `POST /{repo}.mewmew/api/v1/actors/{ns}/{id}/icon`、**指示書の受け入れ 1** は `POST /me/icon` と書く | B, D | **指示書（新しい）を優先**して `POST /me/icon` を入れつつ、設計 5.7 の**両方**を入れるのが安全。**どちらでも 200** になるなら**両方実装**して**受容**を判断する。設計 5.7 も残す。**3 つ目（`POST /{repo}.mewmew/api/v1/users/{user_name}/icon`）**は**仕様に明記**されているので入れる |
| **U-4** | **`actor-profile` の同一性集約**。設計 5.5 は「**最新**のエントリが各フィールドを勝つ」と書くが、`IdentityKey` の内部形は**3 要素固定**（`kind\0domainId\0slugOrTicket`）で **namespace + actor_id** を**収める場所が無い**。**既存**の集約は `LedgerIdentity::ofMilestone()` / `ticketIdentity()` のように**明示的な集約関数**がある | C | 2 つの道: (a) `IdentityKey` の形を**4 要素**に拡張して `splitIdentityKey()` を直す、(b) **identity key を持たない**（= 毎 Push が新エントリ）にして集約は**読み**側の集約関数で作る。**どちらが設計 5.5 に合うかは判断が要る** → **未決**。C のワーカーは**推測で進めず報告** |
| **U-5** | **`actor_aliases`（既存アクターの移行）の置き場**。設計 4.5 は**新しい塔ローカル表**と**別名**を**明示の表**で持つと書く。指示書の範囲に「既存アクターの移行は…塔ローカルの新表 `actor_aliases` で別名を割り当て」が**含まれる**が、設計 9.2 の M2-4 の**範囲列挙**には**入っていない** | C | 実装を**曖昧**にしない。`actor_aliases` の表定義・**別名行**の入れ方・**受理時の解決**（`SqliteLedgerRepository::append()` の経路）は**設計 4.5 が「要確認（対象: `append()` の経路と payload の正規化）」**と記しており、**設計自身が未確定**。→ **別チケットに分ける**のが安全（**推奨**）。C のスコープは**新規登録のみ**にする |
| **U-6** | **`actor_id` の「1〜32 文字」**の文法检验が**既存のどのクラスにも無い**。`ActorNamespace::isValid()` は**長さ制限なし**。`UserRegistrationService::isValidUserName()` は**3〜32**で**文法的には `[a-z0-9][a-z0-9_-]*$`** | C | `ActorNamespace` に**追加**するのが形に合う（→ 写しも C# 側）。**別クラス**にするかは C の判断。**設計 4.1 に従う**（1〜32） |
| **U-7** | **アクター一覧を出す画面の場所**。指示書は「利用者画面と所有者画面への反映」とだけ書く。設計 7.4（管理画面）には**アクター節**がある（7.4 は「管理画面」。M2-3B の指示書が「アクターの一覧とアクター登録フォーム」は **M2-4 の範囲**と記している） | D | `/admin` にも**アクター欄**が要る可能性がある。`docs/instructions/TOWER-M2-3B_instruction.md:27` は「**アクターの一覧とアクター登録フォーム**（アクター登録 API は TOWER-M2-4 の範囲。**設計 7.4 のアクター節は M2-4 で反映する**）」と**明記**している | → **`/admin` にも**入れる（**指示書の明示**に従う）。D のスコープは `/me`・`/users/{name}`・`/admin` の 3 画面 |
| **U-8** | **M2-4 の C# 写し**を**このチケットに含めるか**。設計 9.3 は「TOWER-M2-1〜5 は PHP、**TOWER-M2-6 は C# の写し**」と**別チケット**に切る | 全 | **含めない**。**M2-6** が**写す**。指示書 TOWER-M2-6 は「PHP 側の実装が正本の振る舞い」と**明記**している（`docs/instructions/TOWER-M2-6_instruction.md:8`）。**C# を触らない** |
| **U-9** | **`icon_id` の保存先**が `data/icons/{namespace}/{actor_id}.{ext}`（設計 5.4）だが、**`icon_id` からファイルを導出する**のに **namespace + actor_id** が要る。`icon_id` は **sha256 の先頭 16 hex** なので、**sha256 から namespace/actor_id は逆算できない** | B | 設計 5.4 の「パスは導出する（icon_id → ファイル名）」と「置き場所 `data/icons/{namespace}/{actor_id}.{ext}`」は**両立しにくい**。**実測**: `icon_id` に sha256 を使い、`{namespace}/{actor_id}` を使うなら**2 つ**の情報が必要。→ **未決**。候補: (a) ファイル名を **icon_id そのもの**にする（`data/icons/{icon_id}.png`）— 5.4 の「導出する」を**満たす**が置き場所と**ずれる**、(b) `data/icons/{namespace}/{actor_id}.{ext}` に**置き**、**icon_id → パス**の**索引**を**塔ローカル**に**持つ**（DB はパスを持たないが**索引**は可）、(c) **5.4 の置き場所**を**採用**して**配信**は**icon_id** から**逆引き**する。**どれが正しいかは設計が決めていない** |
| **U-10** | **`icon_id` の**衝突（同じバイトのアップロードで同じ sha256 → 同じ icon_id）時の扱い。**別の所有者**が**同じバイト**を**同じ拡張子**で上げると**同じ icon_id** になり得る | B | 設計 5.4 は**書いていない**。**sha256 で名付け直す**か、**icon_id** に**所有者**の**要素**を**混ぜる**かは**判断が要る**。**推測で埋めない** |

### 2.5 未決の**推奨**

- **U-5（`actor_aliases`）**: **別チケット**に分ける。C の**スコープから外す**。
- **U-9（icon_id → パス）**: **未決として残し**、B のワーカーには **3 つの候補**と**各自的リスク**を渡す。**いずれも「DB はパスを持たない」（設計 5.4）を守る**ことが必須条件。
- **U-4（同一性集約）**: **C のワーカーに判断させる**（64K には収まる）。ただし**報酬の選択**は**レポート**に**書かせ**。
- **U-3（アップロード入口）**: **両方**（`POST /me/icon` と `POST /{repo}.mewmew/api/v1/users/{user_name}/icon`）を実装し、**受容 1** の**どちら**でも通るようにするのが**安全**。
- **U-8**: C# は**触らない**。

---

## 3. 受け入れ条件（全体の共通部分／各ピースの共通部分）

- 各ピース: **新規スモーク `tools/test_<name>.sh`（bash）が全項目合格**。
- 既存スモーク（フロント系 8 本 ＋ `test_tower_bootstrap` ＋ `test_tower_user_registration`）が**全合格**。
- 適合: `dotnet run --project tests/conformance/ConformanceHarness -- --self-test` が**現行数で全件合格**。
  - **版を上げる**ピース（C と B）は**件数が変わる**ので、**版を上げ直した後の件数**を**worker report** に**記す**。
- 変更した PHP ファイル全てが `php -l` で clean。
- **PHP は C# へ写せる書き方**（設計 9.5）。**動的な型付け**に依存する表現を使わない。**同じファイル名・同じクラス名・同じメソッド名**。

---

## 4. 下ごしらえ自体の所要と根拠

| 指標 | 数 |
|---|---|
| **bash コマンド** | 43 |
| **read ツール**（実読したファイル） | 24 |
| **grep ツール**（内容検索） | 5 |
| **glob ツール** | 0 |
| **task ツール**（サブエージェント） | 0 |
| **write ツール** | 1（本書の新規作成） |
| **実読したファイル** | 25（下記） |
| **read した行数（概算）** | 約 3,800 行 |

**実読したファイル（25 本）**

1. `docs/instructions/MCT-0040-PREP_instruction.md`（41 行）— 指示書
2. `docs/instructions/TOWER-M2-4_instruction.md`（41 行）— 対象指示書
3. `docs/tower/TOWER-M2_design.md:319-538`、`:737-872`（360 行）— 設計の第4章・第5章・第9章・第10章
4. `docs/instructions/TOWER-M2-5_instruction.md`（38 行）— 後続チケットの境界
5. `docs/instructions/TOWER-M2-6_instruction.md`（26 行）— C# 写しの境界
6. `docs/instructions/TOWER-M2-3A_instruction.md`（49 行）— **分割の前例**（MCT-0039 → 3A/3B）
7. `docs/instructions/TOWER-M2-3B_instruction.md`（46 行）— 同上
8. `docs/instructions/TOWER-M2-3A_worker-report.md`（66 行）— 報告の書式の前例
9. `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php`（280 行）— **`front_accounts` の定義と移行**
10. `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php`（217 行）— 読み書き
11. `src/TowerPhp/Infrastructure/Front/LocalAccount.php`（72 行）— 型の形
12. `src/TowerPhp/Application/Front/UserRegistrationService.php`（512 行）— **UserRegistrationService の形**
13. `src/TowerPhp/Presentation/Front/FrontController.php`（1,035 行）— **経路振り分け**
14. `src/TowerPhp/Presentation/TowerController.php:1-180`、`:505-644`（320 行）— API 側の振り分け
15. `src/TowerPhp/Bootstrap/TowerBootstrap.php`（389 行）— **配線**
16. `src/TowerPhp/Domain/Front/ActorNamespace.php`（116 行）— 既存の名前空間クラス
17. `src/TowerPhp/Domain/Auth/ActorRole.php`（87 行）— 既存の actor ID 読み
18. `src/TowerPhp/Domain/Entries/EntryKind.php`（98 行）— **kind の追加先**
19. `src/TowerPhp/Domain/Entries/Entry.php`（242 行）— エントリの形
20. `src/TowerPhp/Domain/Entries/IdentityKey.php`（78 行）— **同一性キー**
21. `src/TowerPhp/Application/Push/PushService.php`（433 行）— **push 経路**
22. `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php:210-339`（130 行）— `append()` と `domainOfEntry()`
23. `src/TowerPhp/Application/Pull/PullService.php`（90 行）— 配信のフィルタ
24. `src/TowerPhp/Infrastructure/Http/HttpRequest.php`（148 行）・`HttpResponse.php`（84 行）・`HttpKernel.php`（139 行）— HTTP の形
25. `src/TowerPhp/Presentation/Front/FrontLogo.php`（88 行）・`FrontHeader.php`（172 行）・`FrontViewer.php`（84 行）
26. `docs/tower/conformance.md:205-274`、`:525-574`（120 行）— 適合フィクスチャの版管理
27. `tests/conformance/v1/manifest.json`（68 行）・`front.golden.json:1-70`（70 行）— フィクスチャの形
28. `tools/bump_conformance_fixture_version.py`（451 行）— **版上げの既存ツール**
29. `tools/test_tower_user_registration.sh`（523 行）— **スモークの書式**
30. `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php`（152 行）・`SeedPlan.php`（actor 部分）
31. `src/TowerPhp/Domain/Front/UserSummary.php`（57 行）・`UserOperator.php`（103 行）・`UserOperationOutcome.php`（定数部分）
32. `src/TowerPhp/Presentation/Front/UserPageRenderer.php`（構造）
33. `src/TowerPhp/Domain/Front/FrontUser.php:95-134`
34. `src/Tower/Infrastructure/Persistence/TowerDatabase.cs:200-227` — C# 側の `front_accounts`

**使わなかった手段**: Web 検索・外部ネットワーク・リポジトリ外のパス・`git` の変更（`git status` / `git log` / `git branch` の**読み取り**のみ）。**コードの変更は一切していない**（`git status --short` は本書の作成前後で **`docs/instructions/` の未追加入力ファイルのみ**）。

**下ごしらえの限界（正直な記述）**

- 設計書 872 行のうち**読んだのは 360 行**（第4章・第5章・9.2・9.4・9.5・第10章）。指示書の**指示どおり**「上記に絞って読む」-hours。**第1〜3章・第6〜8章は未読**。M2-4 と直接の関係がないと判断した（**第7章の 7.3/7.4/7.5/7.6 は未読**で、**U-7** の判断材料として 7.4 の一行引用だけ relied している）。
- **適合ハーネスの実行はしていない**（`--self-test` / `--verify-harness` を**走らせていない**）。**現行のケース数**（`manifest.json` の `cases`）は**ファイルから読んだ**もので、**実測した件数ではない**。**M2-3A/3B の指示書の 515/515・192/192 という数字は**、M2-3A の指示書（37-39 行）と 3B（35-37 行）から**転記した**もので、**今回実測していない**。
- **PHP のコードは**一切**変更していない**ので、**新 Piece の受け入れ条件は「設計から導いた期待値」**であり、**通るかどうかは未検証**。

---

## 5. 監査者（堂島）へ未尽の引き継ぎ

1. **分割の承認**: 4 ピース（A/B/C/D）案で良いか。**U-7**（`/admin` にアクター欄を入れるか）と **U-5**（`actor_aliases` を別チケットにするか）は**指示の判断**が要る。
2. **C の担当レーン**: **MiniMax / テトラ / Cue / Muse Code** を推す（Push 経路と kind 追加と集約の未決が同居）。**Qwen4** は A / B / D。
3. **U-9（icon_id → パス）**は **設計自身に矛盾がある**（5.4 の「置き場所 `data/icons/{namespace}/{actor_id}.{ext}`」と「パスは icon_id から導出する」が両立しない）。**設計の裁定が要る**か、**B の実装で 3 候補から選ぶ**かの判断を** auditing** 之年。
4. **ピース名の付け方**: 先行例（`TOWER-M2-3A` / `-3B`）に倣って **TOWER-M2-4A / 4B / 4C / 4D** を提案する。**チケット番号**は **MCT-0040** から**新しい番号**を**採番**する必要（既存は MCT-0059 まで**採番済み**）。

---

*本書は調査の結果のみを記す。コードは変更していない。commit / push / merge はしていない。*
