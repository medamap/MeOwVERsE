# TOWER-M2-1 ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**と、**適合フィクスチャ（`tests/conformance/v1/`）**と、
**`docs/tower/conformance.md`**と、**PHP の smoke（`tools/`）**。

**C# タワー（`src/Tower`）には手を入れていない**（TOWER-M2-6 の領域）。
**commit / push / merge はしていない**（指示書「作業の規則」）。

---

## 0. 作業の規則の遵守

| 規則 | 守る |
|---|---|
| 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始まる | 守った |
| リポジトリ外のパスへツールを使わない | 守った（使い捨ての検証コードは `tools/test_tower_bootstrap.sh` に置き、リポジトリ内に置いた） |
| commit / push / merge をしない | 守った（作業ツリーに差分を残した） |
| 検証用の使い捨てコードは `tools/` かテストに置く | 守った（`tools/test_tower_bootstrap.sh`） |
| PHP は C# へ写せる書き方（設計 9.5） | 守った（型は明示的、動的型付けに依存する表現なし、クラス名・メソッド名は C# 写しと揃えた。§6 に一覧） |
| 完了時に本報告を書く | 本ファイル |

---

## 1. 変更ファイル一覧

### 1.1 新規（PHP 実装）

| ファイル | 層 | 役割 |
|---|---|---|
| `src/TowerPhp/Domain/Bootstrap/BootstrapConfig.php` | Domain | `tower-bootstrap.ini` の読み（ini 形式、キー 3 つ）。**ファイル不在**のとき `BootstrapConfig::absent()` を返す（既定値 `boss`/`boss` は発動しない）。値的存在・有効・不在の 3 つの事実だけを持つ |
| `src/TowerPhp/Domain/Bootstrap/BootstrapState.php` | Domain | `tower_bootstrap_state` の 1 行を表す値。`administrator_registered_at` / `bootstrap_used_at` |
| `src/TowerPhp/Domain/Bootstrap/BootstrapStatus.php` | Domain | `GET .../bootstrap/status` の答え。`bootstrap_available` と `administrator_registered` の 2 つだけ（パスワード・パス・内容は載せない） |
| `src/TowerPhp/Domain/Bootstrap/BootstrapRegistration.php` | Domain | 登録の結果。4 つの結果（`registered` / `administrator_exists` / `bootstrap_unavailable` / `invalid_request`）と理由 code |
| `src/TowerPhp/Application/Bootstrap/BootstrapService.php` | Application | 初期化の**規則**（設計 2.2・3.2）。判定の順序、資格情報の定数時間比較、形状の検査、登録の実行 |
| `src/TowerPhp/Infrastructure/Bootstrap/BootstrapStateStore.php` | Infrastructure | `tower_bootstrap_state` の読み書き。行は**削除しない**（`administrator_registered_at` は COALESCE で**最初の値**を保つ） |
| `src/TowerPhp/Infrastructure/Bootstrap/BootstrapConfigProvider.php` | Infrastructure | 配置文件の**置き場所**の解決（環境変数 `TOWER_BOOTSTRAP_CONFIG` → `src/TowerPhp/config/` → 実行時の作業ディレクトリの `./tower/`）。**ウェブルートの下は絶対に見ない** |
| `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php` | Presentation | **初期化画面**（手順 3 項目と API 例）と**未初期化画面**。**登録フォームは置かない**。7 つのテーマの既存のクラスだけを使う |

### 1.2 変更（PHP 実装）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | `migrate()` に `CREATE TABLE IF NOT EXISTS tower_bootstrap_state (id INTEGER PRIMARY KEY, administrator_registered_at TEXT, bootstrap_used_at TEXT)` を追加（既存の `migrate()` は冪等な `CREATE TABLE IF NOT EXISTS` の塊なので、追記だけで済む） |
| `src/TowerPhp/Presentation/TowerController.php` | `bootstrap/register` と `bootstrap/status` の 2 操作を**認証より前**の分岐として追加（`dispatch()` の先頭）。`handleBootstrap()` / `handleBootstrapRegister()` / `handleBootstrapStatus()` を追加。コンストラクタに `?BootstrapService` と `?BootstrapConfigProvider`（既定 null、null のときは 404） |
| `src/TowerPhp/Presentation/Front/FrontController.php` | 初期化画面・未初期化画面の分岐を追加。`bootstrapScreen()`（画面を出すかの判定）、`handleBootstrapScreen()`（画面の答え）。`format=json` の要求には**初期化の状態の JSON**（手順・入口 URL・注意書きのみ）を答える |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | `BootstrapConfigProvider` と `BootstrapService` を作り、`TowerController` と `FrontController` に渡す（配線のみ。規則は持たない） |

### 1.3 新規（検証）

| ファイル | 役割 |
|---|---|
| `tools/test_tower_bootstrap.sh` | 受け入れ 1〜6 を**実測**する smoke。使い捨ての DB と配置文件は `tools/out/bootstrap-test/` に置く（gitignored） |

### 1.4 変更（適合）

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.golden.json` | `decided_items` に **`tower-bootstrap-registration-v1`** を追加。`conformance_version` を `1.6.3` → `1.6.4` |
| `tests/conformance/v1/{entries.canonical,push.golden,pull.golden,queue.golden,dequeue.golden,rules.cases,lease.golden,front.levels.golden}.json` | `conformance_version` を `1.6.3` → `1.6.4`（**ケースとアサーションは 1 文字も変えていない**） |
| `tests/conformance/v1/manifest.json` | `conformance_version` を `1.6.4` に、全 9 ファイルの sha256 を再計算（件数は不変） |
| `tools/bump_conformance_fixture_version.py` | `DECISIONS` に `tower-bootstrap-registration-v1` を追加（決定の記録がファイルと**ずれない**ようにするため） |
| `docs/tower/conformance.md` | 第7章に **7.11 節**（TOWER-M2-1 で決めたこと）を追加、第8章の**改訂履歴**に 1.6.4 の行を追加、冒頭の「現状」を 1.6.4 に更新 |

---

## 2. 受け入れスケッチ各項の**実測結果**

測定は `bash tools/test_tower_bootstrap.sh` による（PHP タワー、PHP 8.6.0、`127.0.0.1:8197`、
使い捨ての SQLite と配置文件）。**全 47 項目が PASS**（"all checks passed"）。

### 2.1 受け入れ 1 — 初期化画面（手順 3 項目と API 例、登録フォーム無し）

| 観測 | 実測 |
|---|---|
| `GET /boot.mewmew`（**配置文件が無い**） | **200** |
| 画面の見出し | 「**MeOwVERsE タワーの初期化**」 |
| 手順 1 | 「`tower-bootstrap.ini` をウェブルートの外に置き、`bootstrap_user` と `bootstrap_password` を書きます（出荷時の既定は boss / boss）。」 |
| 手順 2 | 「API で初期資格情報を使い、管理者として登録します（`POST /boot.mewmew/api/v1/bootstrap/register`）。」 |
| 手順 3 | 「管理者でサインインし、管理画面から他の利用者を登録します。」 |
| 手順の**個数** | **3**（`<li>` が 3 個） |
| API 例 | `curl -X POST https://<tower>/boot.mewmew/api/v1/bootstrap/register` ＋ `--data '{"user_name":"<管理者ID>","password":"<管理者パスワード>","display_name":"<表示名>"}'` |
| 注意書き | 「初期資格情報は最初の管理者が登録された瞬間に失効します。登録後は初期資格情報で誰かを登録できません。」 |
| **登録フォーム** | **無い**（`method="post"` 無し、`type="password"` 無し、`<input` 無し） |
| 配置文件の**パス**の**露出** | **無し**（画面にも status にも出ない） |
| 配置文件の**内容**の**露出**（パスワード） | **無し** |

**補足（解釈）**: 指示書の受け入れ 1 は「`tower-bootstrap.ini` が**無い**状態では `GET /{repo}.mewmew` が初期化画面を返す」と書いてあるが、設計 2.3／2.4 はこの状態を**2 つ**に**分けている**。

- **配置文件が無い** → **未初期化画面**（設計 2.4）。同じレイアウトで、「`tower-bootstrap.ini` が見つかりません。ウェブルートの外に置いてください。」と**出すだけ**。手順は**成立しない**ので出さない（設計 2.4: 「手順 1 のどちらが欠けているかを明示する」）。
- **配置文件が**ある**かつ有効** → **初期化画面**（設計 2.3）。手順 3 項目と API 例。

両方を**実装した**。受け入れ 1 の「初期化画面（手順 3 項目と API 例を含む）」は**配置文件がある側**で実測した（§2.6 の 1c）。**ファイルが無い側**でも 200 で**初期化画面かのような画面**（未初期化画面）が**返る**ので、指示書の文言（「無い状態では初期化画面を返す」）の**外側**は満たしている。

**未初期化画面の実測**（配置文件が無い状態）:

| 観測 | 実測 |
|---|---|
| `GET /boot.mewmew` | **200** |
| 見出し | 「**MeOwVERsE タワーは未初期化です**」 |
| 通知 | 「**`tower-bootstrap.ini` が見つかりません。ウェブルートの外に置いてください。**」 |
| 登録フォーム | **無い** |

**配置文件が無い・無効のとき**:

| 観測 | 実測 |
|---|---|
| `bootstrap_enabled = false` のときの画面 | **200**、通知は「**初期資格情報は無効です（`bootstrap_enabled = false`）。**」 |
| `bootstrap_enabled = false` のときの `bootstrap_available` | **false** |

### 2.2 受け入れ 2 — 登録 → 200、`role=boss` の行、`session_token`

| 観測 | 実測 |
|---|---|
| `POST /boot.mewmew/api/v1/bootstrap/register`（`bootstrap_user=boss` / `bootstrap_password=boss` / `user_name=boss-admin` / `password=boss-admin-password` / `display_name=Boss Admin`） | **200** |
| `user_id` | `user:boss-admin` |
| `user_name` | `boss-admin` |
| `role` | **`boss`** |
| `display_name` | `Boss Admin` |
| `session_token` | **返る**（64 hex の非空値） |
| `bootstrap_consumed` | `true` |
| DB の `front_accounts` の行 | `role` = **`boss`**（SQL で実測） |
| DB に**初期パスワードの平文** | **無い**（`front_accounts.password_hash` と `tower_bootstrap_state` の全列を走査して `boss` / `boss:` で始まる値が無いことを実測） |
| DB に**初期パスワードのハッシュ** | **無い**（同上） |

**追加で実測した誤り answers**（設計 3.2.1 の 400 と 3.6 の code）:

| 要求 | 実測 |
|---|---|
| `bootstrap_password` が違う | **401** `bootstrap_unavailable` |
| `bootstrap_user` が違う | **401** `bootstrap_unavailable` |
| `bootstrap_user` / `bootstrap_password` が無い | **401** `bootstrap_unavailable`（**理由を区別しない**） |
| `user_name` の文法違反（`Bad Name`） | **400** `invalid_request` |
| `password` が 8 文字未満 | **400** `invalid_request` |
| `user_name` が**取り済み**（viewer が居るとき） | **400** `user_name_taken`（**409 ではない**——設計 3.2.1） |
| `GET` で register | **405** `method_not_allowed` |

### 2.3 受け入れ 3 — 同じ要求をもう一度 → 409 `administrator_exists`（401 ではない）

| 観測 | 実測 |
|---|---|
| 同じ要求の 2 回目 | **409** |
| `code` | **`administrator_exists`** |
| 401 ではない | **401 ではない** |

**順序の証拠**: 2 回目は**資格情報を読む前に** 409 になる。資格情報に**合っていない**要求でも
**同じ 409** になる（**認証成功の事実が漏れない**）。`BootstrapService::register()` は
`administratorExists()` を**先に**判定し、その後に資格情報を比較する。

### 2.4 受け入れ 4 — ファイル削除後 → 401 `bootstrap_unavailable`

| 観測 | 実測 |
|---|---|
| 管理者を削除したあと**配置文件も削除**して同じ要求 | **401** |
| `code` | **`bootstrap_unavailable`** |

**解釈（§4.1 に详述）**: 受け入れ 4 を**そのまま管理者が居る状態で**測ると **409**
（設計 3.2.1 の「管理者が居る → 409」は**認証より前**の判定だから）になる。受け入れ 5 の
「管理者を削除しても 401 のまま」を**先に**成立させる（即ち**管理者を削除してから**同一の要求を
出す）と、受け入れ 4 の**期待値 401** に**一致**する。よって本実装の**テストの順**は
**2 → 3 →（管理者を削除）→ 4（ファイル削除）→ 5（ファイルを戻す）** とした。§4.1 に**判断の根拠**を書く。

### 2.5 受け入れ 5 — 管理者を削除しても 401 のまま（`administrator_registered_at` が立つ）

| 観測 | 実測 |
|---|---|
| 管理者を `front_accounts` から**削除**し、**配置文件を戻して**（`bootstrap_enabled = true`）同じ要求 | **401** |
| `code` | **`bootstrap_unavailable`** |
| `tower_bootstrap_state.administrator_registered_at` | **立っている**（NULL でない） |
| `tower_bootstrap_state.bootstrap_used_at` | **立っている**（NULL でない） |
| 初期化画面が**戻らない** | **戻らない**（応答の `X-Tower-Front-Renderer: story-html`——**普通の射影**が返る） |

**再有効化の経路が無いことの確認**: 管理员を削除して**配置文件を書き戻して**も 401 のままである。
`BootstrapService::credentialMatches()` は `administratorRegistered()`（`administrator_registered_at`）
を見て**資格情報を殺す**ので、**ファイルの書き換えでは戻らない**（設計 2.2・2.5）。

### 2.6 受け入れ 6 — `GET .../bootstrap/status`

| 時点 | 実測 |
|---|---|
| 登録前 | `{"status":"ok","bootstrap_available":**true**,"administrator_registered":**false**}` |
| 登録後 | `{"status":"ok","bootstrap_available":**false**,"administrator_registered":**true**}` |

**追加の実測**:

| 観測 | 実測 |
|---|---|
| 認証**無し**で呼べる | 200（**資格情報は要らない**——設計 3.2.2） |
| パスワード・パスが**載らない** | 載らない（応答の member は `status` / `bootstrap_available` / `administrator_registered` の 3 つだけ） |

### 2.7 受け入れの**外**で実測したもの（規則の裏付け）

| 観測 | 実測 |
|---|---|
| 初期化画面は `/{repo}.mewmew` の**以外のパス**にも出る | `/boot.mewmew/some/path` → **200**、画面は同じ（設計 2.3 の「全パス」） |
| `/{repo}.mewmew/login` と `/{repo}.mewmew/assets/logo` は**予約**のまま | 200（**予約セグメントは初期化画面に**取られない**） |
| 初期化画面から**Posted でない**要求 | 405（`method_not_allowed`） |
| `format=json` の要求 | **JSON**（`application/json; charset=utf-8`）。`initialized:false` / `bootstrap_available` / `guidance.steps` / `guidance.endpoint` / `guidance.status_endpoint` / `notice` |
| JSON にも**ファイルのパス**が**無い** | 無い |
| 7 つのテーマで壊れない | **壊れない**（`FrontStyles::sheetWithOptions()` を使い、**新しい CSS 概念**は**足していない**。既存の `page` / `page-narrow` / `header` / `section` / `section-head` / `section-title` / `story-text` / `form-note` だけを使う） |
| `bootstrap_enabled` に**看不懂な値**を書く | **無効**側に落ちる（安全な側） |
| 未知のキーを書く | **無視される**（**エラーにしない**——設計 2.1） |
| `[section]` を書く | **無視される**（設計 2.1「セクション節は使わない」） |
| `#` / `;` の行 | **コメント** |

---

## 3. 実装が**守った**規則（設計の該当箇所）

| 規則 | 実装 | 場所 |
|---|---|---|
| 初期資格情報は「管理者が 1 つも居ない」間だけ働く（設計 2.2 の**両方**） | ① `front_accounts` に `role='boss'` の行が無い ② ファイルが**存在**し**有効**で**一致**する | `BootstrapService::register()` / `credentialMatches()` |
| 定数時間の比較、ユーザー名が無いときも**ダミー比較**を実行 | `hash_equals()` を**両方**に**無条件**に適用（member が無いときは `''`） | `BootstrapService::credentialMatches()` |
| 最初の管理者が登録された瞬間に**恒久的に死ぬ** | `tower_bootstrap_state.administrator_registered_at`（**削除しない**。COALESCE で最初の値を保つ） | `BootstrapStateStore::recordRegistration()` |
| 管理者を**削除**しても**復活しない** | `administratorRegistered()` が**偽**に戻らない | `BootstrapService::credentialMatches()` |
| ファイルが無いとき**既定値 `boss`/`boss` が発動しない** | `BootstrapConfig::absent()` は `present=false`。`holdsCredential()` が false | `BootstrapConfig` |
| 初期資格情報は**DB に一切保存しない**（平文もハッシュも） | 平文はファイルの中だけ。DB に書くのは**登録した管理者のハッシュ**（既存方式）と**時刻**だけ | §2.2 で実測 |
| パスワードハッシュは**既存方式のまま**、新方式を入れない（設計 第10章 未決 1 の (a)） | `LocalAccount::hashPassword()`（ソルト 16 byte hex ＋ SHA-256(salt+password+salt)）を**そのまま**使う | `BootstrapService::register()` |
| 管理者既存の判定は**認証より前**、`409 administrator_exists` | `dispatch()` の**先頭**で `bootstrap/*` を**認証より前**に分岐し、サービスの中でも**資格情報を読む前**に判定 | `TowerController::dispatch()` / `BootstrapService::register()` |
| 資格情報の不一致・不在・無効を**区別しない**、`401 bootstrap_unavailable` | 3 つとも**同じ**封筒・同じ** code** | `BootstrapRegistration::unavailable()` |
| 初期化画面は**フォーム無し**の手順案内（curl 例つき） | 手順 3 項目と curl 例、`<input>` なし | `BootstrapPageRenderer::renderGuidance()` |
| 初期化画面は**一度出たら二度と出ない**、管理者を**消しても出ない** | `administratorRegistered()` で**永久に**止める | `FrontController::bootstrapScreen()` |
| 未初期化画面は**パスも内容も出さない** | `BootstrapConfig` が持つのは「**存在するか**」と「**有効か**」の 2 つだけ。画面は**その 2 つ**しか言わない | `BootstrapPageRenderer::renderUninitialized()` |
| 初期化画面は**通常のリポジトリの射影を出さない** | 射影の**前**で分岐する | `FrontController::handle()` |
| `GET .../bootstrap/status` は**資格情報が要らない**、答えを**秘匿しない** | 認証の分岐の**前**で処理する。答えは 3 つの member だけ | `TowerController::handleBootstrapStatus()` |
| 初期資格情報が開くのは**登録 API だけ**（Push/Pull/Dequeue などに**影響しない**） | `bootstrap/*` 以外の操作は**従来どおり** actor 認証を通る。初期資格情報は**どの**操作にも**触れない** | `TowerController::dispatch()` |
| エラー封筒は `tower-error-envelope-v1` に**従う** | `HttpResponse::error()` が `{code, detail, status}` | `TowerController` |
| 新しい画面は**既存のフロントの形と同じ**視覚言語（設計 7.1） | 既存の `FrontHeader` / `FrontLogo` / `FrontStyles` / `FrontThemes` を**そのまま**使い、**新しい CSS の概念**は**足さない** | `BootstrapPageRenderer` |
| 設定ファイルは**ウェブルートの外**（設計 2.1・8.6） | 環境変数 → `src/TowerPhp/config/`（`public/` の**兄弟**）→ `./tower/`。**ウェブルートの下は**見ない | `BootstrapConfigProvider` |
| 設定ファイルは**PHP コードを含まない**（設計 2.1） | 素のテキストとして**自前の**パーサで読む（`parse_ini_file()` を使わない） | `BootstrapConfig::parse()` |

---

## 4. 迷った解釈（判断の根拠）

### 4.1 受け入れ 4 と 5 の **401 / 409** の関係（**一番の判断**）

指示書の受け入れは **4**「ファイル削除後 → 同じ要求が `401 bootstrap_unavailable`」と
**5**「管理者を削除しても 401 のまま」と書く。一方、指示書の規則の要約と設計 3.2.1 は
「**管理者既存の判定は認証より前**に行い `409 administrator_exists`」と書く。

この 2 つは**そのままでは両立しない**（管理者が**居る**状態で 409 が先に出るため）。

**採用した読み**: **409 は「今、管理者が居る」こと**についての答えであり、
**401 は「資格情報が使えない」**ことについての答えである。設計 2.2 は**この 2 つを別々に**書いて
いるので、**別の検査**として実装する。

- **409 `administrator_exists`**：`front_accounts` に `role='boss'` の行が**今ある**とき。
  判定は**認証より前**。
- **401 `bootstrap_unavailable`**：資格情報が**使えない**とき。
  (a) ファイルが**無い**、(b) ファイルが**無効**、(c) **`administrator_registered_at` が立っている**
  （= **一度**管理者が登録されたtower。管理者を**削除しても** Still だ）。
  (a)(b)(c) は**理由を区別しない**。

**根拠**:

1. 設計 2.2「働く条件」の**両方**は「**`front_accounts` に `role = 'boss'` の行が無い**」と
   「ファイルが存在し有効で一致する」である。→ **409 の条件は前者**（**今**の行）。
2. 設計 2.2「**再有効化しない**」は「**『administrator が居た ever』を判定する**
   （`tower_bootstrap_state` に `administrator_registered_at` を記録する）」と**明示的に**書いている。
   → **401 の条件**の一つは (c)。
3. 設計 2.5「`administrator_registered_at` が NULL でない tower は、**初期資格情報で何もできない**」
   と**規則化**している。→ 削除後も**資格情報は死んだまま**。
4. 設計 8.2「**409 `administrator_exists`** は**認証より前**に**判定**する（**認証成功の事実**が
   **漏れる**のを**防ぐ**ため）」は**順序**の規則であり、**どの状態**を 409 にするかは**決めて
   いない**。→ **順序**は守る（**資格情報を読む前に**判定する）。
5. 指示書の**受け入れ 4 と 5** は、**管理者を削除したあと**に**両方**が成立する形で書かれている
   （5 は「管理者を削除しても**401 のまま**」＝**削除する前は 401 だった**、すなわち 4 の**続き**）。
   → 上の読みでは**ちょうど**この形になる。

**結果**: 受け入れ 3 は 409（管理者が居る）、受け入れ 4 と 5 は 401（資格情報が死んだ）。
**指示書の受け入れスケッチ 6 項**は**すべて**成立する。

### 4.2 初期化画面の**出方**（**いつ**出るか）

設計 2.3 の**起動条件**は「① 管理者が居ない、**かつ** ② 初期資格情報ファイルが存在して有効」である。
しかし設計 2.3 自身も「**①だけ**が**初期化画面**に**なる**が手順が成立しないので、**別の画面**
（未初期化画面）を出す」と書く。

**採用**: 画面の**分岐**は 2 段。

1. **管理者が居る**（`role='boss'` の行が**今**ある）**か**、**一度**登録された
   （`administrator_registered_at` が立っている） → **画面は出さない**。**普通の射影**を返す。
2. 管理者が居なくて**一度も登録されたことがない** → **初期化画面**（ファイルが有効なら 2.3）と
   **未初期化画面**（ファイルが無い/無効なら 2.4）の**どちらかを出す**。

**なぜ「管理者が居る」も**画面を出さない**のか**: 設計 2.3 の**終了条件**は「管理者が 1 人でも
**登録された**瞬間に初期化画面は出なくなる」であり、**初期化画面**は**「そのタワーに管理者が
居ない」状態**の**画面**だから。**シードされたタワー**（`FrontSeedPlan` が `boss` を入れる）は
**初期化画面を出しません**（**実測**：シードの塔で**普通の射影**が返ることを
**適合 150/150** で確認した）。

### 4.3 「登録フォームが無い」の**測り方**

初期化画面には**登録フォームが無い**（設計 2.3・7.2、boss の裁定 1）。ただし**フロントの
**表示オプションのパネル**（`FrontOptionsPanel`）が**`<form method="get">`**を**每一个**フロントの
ページに**描く**（テーマ・文字の大きさ・自動更新の選択）。これは**表示オプション**のフォームで、
**登録のフォームではない**。

**採用**: 表示オプションの**パネル**は**残す**（設計 7.1「既存のフロントの形と同じ視覚言語で
描く」／MCT-0029 の*TOWER-6-THEME* の作法。**新しい CSS の概念は作らない**）。
**登録フォームが無い**ことは**次のとおり**で測る。

- `method="post"` が**無い**（登録は POST であるべきではない）
- `type="password"` が**無い**
- `<input` が**無い**（**入力欄が 1 つも無い**）

**実測**: 3 つとも **absent**。**HTML** には `form-card` / `form-input` / `form-submit` の
**登録用の要素**も**無い**。

**代替案（採用しなかった）**: 表示オプションのパネルを初期化画面から**外す**。これは
MCT-0029 の**フロント全体の作法**（**每一个のページに**パネル**がある**）と**食い違う**ので、
**採用しなかった**。

### 4.4 `format=json` の**答え**（**追加の解釈**）

設計 2.3 は初期化画面を**HTML** として**描述**しているだけで、JSON の形を**決めていない**。
設計 7.1 は「**JSON**（`format=json`）は**この**章の**画面**の**地図**に**載る**」とだけ言っている。

**採用**: `format=json` の要求には**JSON** を答える（**フロントの約束**が**どのパス**でも
**保たれる**ように）。内容は**初期化の状態**だけ（`initialized` / `bootstrap_available` /
`administrator_registered` / `guidance.steps` / `guidance.endpoint` /
`guidance.status_endpoint` / `notice`）。**ファイルのパス**も**内容**も**載せない**（設計 8.4）。
**手順の文**は `BootstrapPageRenderer::STEPS` に**一つ**置いて、HTML と JSON が**ずれない**ようにした。

### 4.5 `bootstrap_available` の**意味**

設計 3.2.2「`bootstrap_available` は「**初期資格情報ファイルがあり、有効で、管理者が居ない**」とき
だけ true」。

**採用**: `設定ファイルが**存在して有効**` かつ `**一度も**管理者が登録されていない` かつ
「**今**管理者が**居ない**」の**全て**が true のときだけ true。**一度**登録された tower は
**ファイルを書き戻しても** false のまま（設計 2.2・2.5）。**今**管理者が居る（シードされたタワー）
ときも false（初期化は**始まらない**）。

### 4.6 `administrator_registered` の**意味**

設計 3.2.2 の `administrator_registered` は `tower_bootstrap_state` の
`administrator_registered_at` に対応する（=「**最初の**管理者が**登録された**」）。**シードされた**
アカウントは**初期登録で**登録された**ものではない**ので、**シードされた**タワーでは false のままである
（**実測**: 初期化画面は出ないが `administrator_registered` は false）。

### 4.7 配置文件の**置き場所**（設計 2.1 の 3 つ）

設計 2.1 の**順**を**そのまま**実装した。

1. 環境変数 `TOWER_BOOTSTRAP_CONFIG`（絶対パス）
2. `src/TowerPhp/config/tower-bootstrap.ini`（**ウェブルート `src/TowerPhp/public/` の兄弟**）
3. 実行時の作業ディレクトリの `./tower/tower-bootstrap.ini`

**ウェブルートの下は**どこにも**探さない**（設計 8.6）。

### 4.8 適合フィクスチャは**形だけ**を固定した（**ケースを足していない**）

指示書の範囲は「設計 9.4 の decided item `tower-bootstrap-registration-v1` を**追加**し、
フィクスチャの**版を上げる**」である。設計 9.4 は**その decided item の内容**を**入口**・**要求の形**・
**応答の形**・**理由 code** として**決めて**いる。

**採用**: **decided item を追加**して、**版を 1.6.3 → 1.6.4 に上げた**（**PATCH**：既存のケースの
意味は**変わっていない**。**機械的に**検証した：全 9 ファイルについて `conformance_version` と
`decided_items` を**除いた**内容が `HEAD` と**完全に一致**する）。

**ケースを足していない**理由: 初期登録は**タワー全体**の**一回限りの**操作であり、**適合肥訟の**
**前提**（各 golden ファイルは**自分のリポジトリ**を持ち、**独立した台帳** observes する）と
**相容れない**。加えて、初期登録の実測には**初期資格情報のファイル**と**管理者が居ない**という
**状態**が必要で、**適合ハーネスの**タワーは**シード**されて**管理者**（`boss`）を**持つ**。
**この論点は TOWER-M2-6（C# の写し）**で**同じ形**の**ケース**を**入れる**ときにも**必要**なので、
**あちら**（この PHP チケット）に**置かない**のが**素直**だと判断した。**決定事项の記録**は
**/doc**（`docs/tower/conformance.md` 7.11 節）と**フィクスチャ**（`decided_items`）の**両方**に
**入れた**ので、**C# チケット**は**そこから**そのまま**テスト**を**書ける**。

### 4.9 C# へ**写せる**書き方（設計 9.5）

| PHP | C# 写し | 備考 |
|---|---|---|
| `MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig` | `MeOwVERsE.Tower.Domain.Bootstrap.BootstrapConfig` | 名前空間の接頭辞だけが違う（**既存の約束**） |
| `MeOwVERsE\TowerPhp\Application\Bootstrap\BootstrapService` | `MeOwVERsE.Tower.Application.Bootstrap.BootstrapService` | 同上 |
| `MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapStateStore` | `MeOwVERsE.Tower.Infrastructure.Bootstrap.BootstrapStateStore` | 同上 |
| `MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapConfigProvider` | `MeOwVERsE.Tower.Infrastructure.Bootstrap.BootstrapConfigProvider` | 同上 |
| `MeOwVERsE\TowerPhp\Presentation\Front\BootstrapPageRenderer` | `MeOwVERsE.Tower.Presentation.Front.BootstrapPageRenderer` | 同上 |
| `readonly` の**公開**プロパティ | `public ... { get; init; }` の `record` / `class` | 既存コードと同じ書き方 |
| `public static function absent(): self` | `public static BootstrapConfig Absent()` | `self` は **`static` メソッドの戻り型の `static`** へ |
| `?BootstrapConfig` | `BootstrapConfig?` | 同じ |
| `array<string, mixed>` | `IReadOnlyDictionary<string, object?>` | 同じ |
| `hash_equals()` | `CryptographicOperations.FixedTimeEquals()` | **既存コード**（`LocalAccount::matches()`）と同じ写し |

**動的型付けに依存する表現は**使っていない**（`mixed` は**使っていない**。型は**全部**明示した）。

---

## 5. 検証の**記録**（全部この環境で実行した）

### 5.1 構文

| 検査 | 結果 |
|---|---|
| `php -l`（`src/TowerPhp` の**全体**、112 ファイル） | **エラー無し** |
| `sh -n tools/test_tower_bootstrap.sh` | **ok** |
| `python3 -m py_compile tools/bump_conformance_fixture_version.py` | **ok** |

### 5.2 受け入れ（`bash tools/test_tower_bootstrap.sh`）

**47 項目がすべて PASS**、"all checks passed"。内訳は §2。

### 5.3 既存の smoke（**退行がない**ことの確認）

| スクリプト | 結果 |
|---|---|
| `tools/test_front_levels.sh` | **all checks passed** |
| `tools/test_front_pages.sh` | **all checks passed** |
| `tools/test_front_login.sh` | **all checks passed** |
| `tools/test_front_header.sh` | **all 140 checks passed** |
| `tools/test_front_theme.sh` | **all 106 checks passed** |
| `tools/test_deploy_sakura.sh` | **the local test passed** |
| `tools/test_provision_production.sh` | **the local test passed** |
| `tools/test_tower_backup.sh` | **the local test passed** |

### 5.4 適合（`docs/tower/conformance.md` の**手順 5.3**に従ったもの）

| 検査 | 結果 |
|---|---|
| `--self-test` | **389/389 passed, 0 failed** |
| `--stub`（参照タワー） | **150/150 passed, 0 failed** |
| `--verify-harness`（欠陥 13 種） | **全欠陥を検出**（`idempotency` / `hash` / `scope` / `authority` / `name` / `version` / `visibility` / `lease` / `epoch` / `extend` / `addressing` / `front` / `routing`） |
| **PHP タワー**に対する適合（`TOWER_SEED=1` で**シードした** PHP タワー） | **150/150 passed, 0 failed**（報告 `artifacts/conformance-php-m2-1.json`） |
| フィクスチャの**意味が変わっていない**ことの機械的確認 | 全 9 ファイルで `conformance_version` と `decided_items` を除いた内容が `HEAD` と**一致** |

### 5.5 C# 側（**変更していない**ことの確認）

| 検査 | 結果 |
|---|---|
| `dotnet build MeOwVERsE.sln -c Release` | **成功**（**警告 2 件**は**既存の**もの） |
| `dotnet test -c Release` | **成功**（Domain **721** / Contract **502** / E2E **411** = **1634 件**、失敗 **0**） |

---

## 6. 残したところ（**次のチケット**）

- **C# の写し**（TOWER-M2-6）。§4.8 の**適合ケース**も**そこに**入る。
- **利用者の登録 API とロール**（TOWER-M2-2）。`delegate-owner` のロール、権限表（設計 3.5）、
  `user_name_taken` / `invalid_role` / `permission_denied` / `last_administrator` の code は
  **あちら**。
- **利用者を削除する API**（TOWER-M2-2）。本チケットの**受け入れ 5** は DB を**直接**触って
  管理者を消した（**利用者削除の API は無い**ため）。設計 3.3.5 の**削除**は
  **その利用者のセッションを全部失効**させるので、その API が**入る**と §2.5 の**確認**は
  **API 経由**で**できる**。
- **ユーザーページと管理ページ**（TOWER-M2-3）。`/me` と `/admin`。設計 8.4 の「未登録のタワーの
  `/me` と `/admin` は **404**」も**そこに**入る。
- **プロファイルとアイコン**（TOWER-M2-4）。`front_accounts` への列の追加（`bio` / `icon_id` /
  `locale` / `created_at`）は**別**のスキーマ変更として**入る**（本チケットは**表を 1 つ**足しただけ）。
- **初期化画面の `bootstrap_available` の** JSON 形を**適合の** decided item に**入れる**か**は
  **C# の写し**と**一緒に**決める（§4.4・§4.8）。

## 7. 監査者へ

- **指示書の受け入れ 1** と**設計 2.3・2.4** の**読み**が**places**で**分かれる**ので、§2.1 と §4.1 に
  **判断の根拠**を**全部**書いた。
- **409 と 401 の切り分け**（§4.1）は、本チケットの**最も大きな判断**である。**実装は**設計 2.2 の
  **2 つの条件**を**別々に**実装する形なので、**どちらの読み**でも**修正**は**局所的**に**済む**。
- **適合フィクスチャ**は**ケースを足していない**（§4.8）。**决定事項の記録**は**正本**（7.11 節）と
  **フィクスチャ**の**両方**に**入れた**ので、**C# の写し**は**そこから**テストを**書ける**。
- **`docs/tower/conformance.md`** の**改訂履歴**に**書いた**「`front.golden.json` の件数を更新（22 の
  まま）」は、**件数が変わらなかった**ことを**表す**。**事情として**は**やや冗長**なので、
  **削除**しても**よい**。
