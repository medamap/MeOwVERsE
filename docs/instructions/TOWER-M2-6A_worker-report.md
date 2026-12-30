# TOWER-M2-6A ワーカー報告: TOWER-M2-1（初期化と初期登録）の C# タワーへの写し

- 対象チケット: **MCT-0066** = TOWER-M2-6A（ピース A: 初期化と初期登録）
- 正本: `src/TowerPhp/Domain/Bootstrap/`, `src/TowerPhp/Application/Bootstrap/`,
  `src/TowerPhp/Infrastructure/Bootstrap/`, `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php`,
  `src/TowerPhp/Presentation/TowerController.php`, `src/TowerPhp/Presentation/Front/FrontController.php`
- 作業日: 2026-12-20 ／ ブランチ: `ticket/MCT-0066`
- commit / push / merge は**していない**。`src/TowerPhp` は**一切変更していない**。

---

## 0. 結論

**TOWER-M2-1（PHP）を C# タワーへファイル単位で写し、受け入れ 1〜9 をすべて満たした。**

| 項目 | 実測 |
|---|---|
| `dotnet build MeOwVERsE.sln -c Release` | **0 エラー**（警告 4 件はすべて既存の xUnit アナライザ警告） |
| `tools/test_tower_bootstrap_cs.sh` | **52 項目 PASS / 0 FAIL**（PHP 版の 51 項目と項目ごとの一致を `diff` で実測） |
| `tools/compare_tower_bootstrap_php_cs.sh` | **50 項目 PASS / 0 差分**（PHP タワーと C# タワーの応答比較） |
| `dotnet test tests/MeOwVERsE.Tests.Domain` | **722 PASS / 0 FAIL** |
| `dotnet test tests/MeOwVERsE.Tests.Contract` | **505 PASS / 0 FAIL**（ARCH-01〜05 を含む） |
| `dotnet test tests/MeOwVERsE.Tests.E2E` | **419 PASS / 0 FAIL** |
| `conformance --self-test` | **515/515 passed, 0 failed**（変わらない） |
| `src/TowerPhp` の差分 | **空**（`git diff --stat -- src/TowerPhp` で実測） |

---

## 1. 写した範囲

### 1.1 新規ファイル（Domain 4 + ポート 3 / Application 1 / Infrastructure 2 / Presentation 1）

| PHP | C# | 行数 (PHP → C#) | 備考 |
|---|---|---|---|
| `src/TowerPhp/Domain/Bootstrap/BootstrapConfig.php` | `src/Tower/Domain/Bootstrap/BootstrapConfig.cs` | 194 → 195 | 逐語的に写した |
| `src/TowerPhp/Domain/Bootstrap/BootstrapRegistration.php` | `src/Tower/Domain/Bootstrap/BootstrapRegistration.cs` | 148 → 138 | 逐語的に写した |
| `src/TowerPhp/Domain/Bootstrap/BootstrapState.php` | `src/Tower/Domain/Bootstrap/BootstrapState.cs` | 44 → 40 | 逐語的に写した |
| `src/TowerPhp/Domain/Bootstrap/BootstrapStatus.php` | `src/Tower/Domain/Bootstrap/BootstrapStatus.cs` | 37 → 38 | 逐語的に写した |
| `src/TowerPhp/Application/Bootstrap/BootstrapService.php` | `src/Tower/Application/Bootstrap/BootstrapService.cs` | 313 → 313 | 逐語的に写した |
| `src/TowerPhp/Infrastructure/Bootstrap/BootstrapStateStore.php` | `src/Tower/Infrastructure/Bootstrap/BootstrapStateStore.cs` | 77 → 88 | 逐語的に写した |
| `src/TowerPhp/Infrastructure/Bootstrap/BootstrapConfigProvider.php` | `src/Tower/Infrastructure/Bootstrap/BootstrapConfigProvider.cs` | 98 → 91 | 逐語的に写した |
| `src/TowerPhp/Presentation/Front/BootstrapPageRenderer.php` | `src/Tower/Presentation/Front/BootstrapPageRenderer.cs` | 278 → 215 | §1.4 の差あり |

### 1.2 新規ファイル（C# 側に必要な**境界ポート**、3 ファイル）

**これが本ピースで唯一の実質的な設計判断である。** 理由は §2 に記す。

| C# | 役割 | 実装 |
|---|---|---|
| `src/Tower/Domain/Bootstrap/IBootstrapConfigProvider.cs` | 設定ファイルを探す境界 | `Infrastructure/Bootstrap/BootstrapConfigProvider.cs` |
| `src/Tower/Domain/Bootstrap/IBootstrapStateStore.cs` | 初期化状態の持ち出し境界 | `Infrastructure/Bootstrap/BootstrapStateStore.cs` |
| `src/Tower/Domain/Bootstrap/IBootstrapAccountStore.cs` | 管理者のアカウントの境界 | `Infrastructure/Front/LocalAccountStore.cs` |

### 1.3 変更したファイル（5 ファイル、+314 / -5 行）

| ファイル | 触り方 | 差分行数 |
|---|---|---|
| `src/Tower/Presentation/TowerController.cs` | コンストラクタの**末尾**に nullable の `BootstrapService?` / `IBootstrapConfigProvider?` を追加。`Dispatch()` の**先頭**（認証の前）に `bootstrap/register` と `bootstrap/status` の分岐を追加。`HandleBootstrapRegister` / `HandleBootstrapStatus` を追加 | +123 |
| `src/Tower/Presentation/Front/FrontController.cs` | コンストラクタの**末尾**に nullable の `BootstrapPageRenderer?` / `IBootstrapConfigProvider?` / `BootstrapService?` を追加。`Handle()` に初期化画面の分岐を追加（**木称作前**）。`BootstrapScreen()` / `HandleBootstrapScreen()` を追加 | +117 |
| `src/Tower/Infrastructure/Persistence/TowerDatabase.cs` | `Migrate()` の末尾に `CREATE TABLE IF NOT EXISTS tower_bootstrap_state` を追記 | +6 |
| `src/Tower/Bootstrap/TowerBootstrap.cs` | `Build()` の配線。`SourceRoot()` を追加 | +31 |
| `src/Tower/Infrastructure/Front/LocalAccountStore.cs` | `IBootstrapAccountStore` の実装（`AdministratorExists()` / `UserNameTaken()` / `SaveAdministrator()`） | +42 |

### 1.4 PHP と C# の**意図的な**差分（4 点）

1. **境界ポートが 3 つ多い**（§2）。
2. **`BootstrapPageRenderer` のヘッダバンド**（PHP の 278 行に対して C# の 215 行）。
   PHP の `BootstrapPageRenderer` は `FrontThemes` / `FrontOptionsPanel` / `FrontHeader` / `FrontViewer` /
   `FrontRenderContext` / `FrontStyles` に依存する。**これらは C# 側に存在しない**（C# の
   `PlainHtmlRenderer` は 168 行で、テーマ機構もヘッダも無い）。
   指示書 §2.4-(3) が指摘する「差分が非常に大きい」部分のうち、初期化画面そのものは
   **内容面には差がない**ので、**C# フロントの現在の視覚言語（プレーン HTML）に寄せた**。
   **内容（見出し・3 手順・API 例・通知・フォーム無し）は一字一句 PHP と同じ**で、
   §5.2 の比較スクリプトで機械的に確認している。
3. **設定ファイルの探索先のソースルート**。
   PHP は `src/TowerPhp/config/`（`$baseDirectory` = `src/TowerPhp`）を探す。
   C# のソースルートは `src/Tower` なので、C# は **`src/Tower/config/`** を探す。
   `TOWER_BOOTSTRAP_CONFIG` → `<ソースルート>/config/` → `<作業ディレクトリ>/tower/` の**順序は同一**、
   ウェブルートの下を**絶対に見ない**のも同一。
4. **状態の時刻の書式**。
   PHP の `BootstrapService::now()` は `Y-m-d\TH:i:s\Z`（ミリ秒なし）。
   C# も**同じ書式**にした（`yyyy-MM-dd'T'HH:mm:ss'Z'`）。C# の `Timestamps.Format` は
   ミリ秒ありだが、PHP の `BootstrapService` も `Timestamps` ではなく専用の書式を使っているため、
   そのまま揃えた。

---

## 2. 設計判断: 境界ポートを 3 つ足した理由（**must**）

### 2.1 測ったこと

`tests/MeOwVERsE.Tests.Contract/ArchitectureTests.cs` の **ARCH-04** は
「Presentation は自分の Infrastructure に依存してはならない」を禁じている。
このテストは `tests/MeOwVERsE.Tests.Contract/MeOwVERsE.Tests.Contract.csproj` の
`<ProjectReference Include="../../src/**/*.csproj" />` によって **C# タワーの全アセンブリを
読み込む**ので、C# タワーの Presentation → Infrastructure 依存は**実際にこのテストに捕まる**。

- ARCH-04 の判定: `LayerOwner(origin, "Presentation") == LayerOwner(target, "Infrastructure")`
  - `MeOwVERsE.Tower.Presentation.TowerController` → `MeOwVERsE.Tower`
  - `MeOwVERsE.Tower.Infrastructure.Bootstrap.BootstrapConfigProvider` → `MeOwVERsE.Tower`
  - → **同じ owner なので違反**

**指示書が「コンストラクタに `BootstrapConfigProvider` を足す」と書いても、Infrastructure の
具象クラスを Presentation のシグネチャにそのまま入れると ARCH-04 が落ちる。**
そのため **Domain 層に境界ポートを置き、Infrastructure がそれを実装する**という
**このリポジトリ既存の流儀**（`IFrontAuthProvider` / `LocalAccountProvider`、
`INodeRegistry` / `SqliteNodeRegistry`、`ITokenRegistry` / `SqliteTokenRegistry`）に揃えた。

### 2.2 3 つのポート

| ポート | なぜ必要か |
|---|---|
| `IBootstrapConfigProvider` | `TowerController` と `FrontController` が「設定ファイルの whereabouts」を**Infrastructure に触れずに**知る必要がある（ARCH-04） |
| `IBootstrapStateStore` | `BootstrapService`（**Application**）が初期化状態を**Infrastructure に触れずに**読み書きする必要がある。Infrastructure は Application を参照する（依存の向きが内向き）ので、Application → Infrastructure は**循環参照**になる |
| `IBootstrapAccountStore` | 同上。`BootstrapService` は `LocalAccountStore`（Infrastructure）を直接参照できない |

`LocalAccountStore` には `IBootstrapAccountStore` を実装させ、
`SaveAdministrator()` の中で `LocalAccount.HashPassword()` を呼ぶので、
**平文のパスワードはストアの境界の外に出ない**（PHP の `LocalAccount::hashPassword()` と同じ責務）。

### 2.3 指示書からの読み替え

| 指示書の記述 | 実装 |
|---|---|
| `TowerController` のコンストラクタ末尾に `BootstrapService` / `BootstrapConfigProvider` | `BootstrapService?`（Application の具象）+ `IBootstrapConfigProvider?`（Domain のポート） |
| `FrontController` のコンストラクタ末尾に nullable パラメータ | `BootstrapPageRenderer?`（Presentation の具象）+ `IBootstrapConfigProvider?` + `BootstrapService?` |

**具象名（`BootstrapConfigProvider` / `BootstrapStateStore` / `BootstrapService` /
`BootstrapPageRenderer`）は PHP と同じ名前で、C# 側にも同じ名前の Infrastructure 実装がある。**
違うのは、その実装の**型**が Domain のポートである点だけである。

---

## 3. 逐語的に写した規則（PHP → C#）

### 3.1 `BootstrapConfig`

- `FILE_NAME` → `FileName = "tower-bootstrap.ini"`、
  `KEY_USER`/`KEY_PASSWORD`/`KEY_ENABLED` → `KeyUser`/`KeyPassword`/`KeyEnabled`、
  `DEFAULT_USER`/`DEFAULT_PASSWORD`/`DEFAULT_ENABLED` → `DefaultUser`/`DefaultPassword`/`DefaultEnabled`。
- **`absent()` / `read()` / `parse()` / `holdsCredential()` をそのまま写した。**
- **既定値（boss/boss/true）は `holdsCredential()` を通してしか発動しない**。
  ファイルが無いとき `Absent()` は `present=false` を返すので、既定値は**発動しない**
  （`BootstrapConfig.cs:117-122` の `Absent()`、`:150-152` の `HoldsCredential()`）。
  これは指示書 §2.2-(1) の要求そのままである。
- `valuesOf()` は PHP と同じ順序で評価する（`$separator = strpos($line, '=')` は**最初の** `=`）。
  **PHP は `=` の**最初**の1つで分割する**ので、C# も `IndexOf('=')` を使う（`LastIndexOf` ではない）。
- `isEnabledValue()` は `1` / `true` / `yes` / `on` のみが真。
- **注意**: PHP の `valuesOf()` はキーが**小文字化**される。`bootstrap_user` の**大文字小文字は
  区別されない**。C# も `ToLowerInvariant()` する。

### 3.2 `BootstrapState` / `BootstrapStatus` / `BootstrapRegistration`

- `BootstrapStatus::toWire()` は `bootstrap_available` と `administrator_registered` の**2 つだけ**。
  `status` メンバを含めて**3 つ**（PHP も `status` を返す）。
- `BootstrapRegistration` の 4 つの結果と理由 code `user_name_taken` はそのまま。
- `toWire()` の `role` は `FrontUser::ROLE_BOSS` → C# では `FrontUser.RoleBoss`。
  **Domain 層の中で完結する**ので ARCH-01 に抵触しない。

### 3.3 `BootstrapService`（**判定の順序がすべて**）

PHP の `register()` の順序を**1 つも動かさずに**写した。

1. `administratorExists()` を**先に** → `administrator_exists`（409）。**資格情報は読まない。**
2. `credentialMatches()` → だめなら `bootstrap_unavailable`（401）。
3. 形の検査（user_name → password → display_name → user_name の重複）。
4. アカウント書き込み → セッション開始 → `recordRegistration()`。

- `isValidUserName()` は `^[a-z0-9][a-z0-9_-]*$` と長さ 3〜32。
  C# の `RegexOptions.CultureInvariant` を付けた（PHP の `preg_match` は culture を持たない）。
- `isValidPassword()` は長さ 8〜128。
- **定数時間の比較**: PHP は `hash_equals()` を 2 回（user と password）**常に**走らせる。
  C# は `CryptographicOperations.FixedTimeEquals` を 2 回走らせ、
  **長さが違うときは長い方に合わせてパディング**する（PHP の `hash_equals` と同じ挙動）。
  **`bootstrap_user` が無い場合も比較は走る**（`?? ''`）ので、タイミングで
  「user_name academics」が分かることはない。
- `now()` の書式は §1.4-(4) のとおり。

### 3.4 `BootstrapStateStore`

- `recordRegistration()` の `ON CONFLICT (id) DO UPDATE SET ... COALESCE(...)` を**そのまま**写した。
  **行は削除しない**（`BootstrapStateStore.cs:66-79`）。COALESCE が最初の
  `administrator_registered_at` を保つ。
- `state()` は行が無ければ `new BootstrapState()`（両方 null）。

### 3.5 `BootstrapConfigProvider`

- 候補の順序は**そのまま**。
- **`Path()` は `File.Exists()` で候補を走査**する（PHP の `is_file()` と同じ）。
- 候補 2 は `<sourceRoot>/config/tower-bootstrap.ini`、候補 3 は
  `<workingDirectory>/tower/tower-bootstrap.ini`。
- `TOWER_BOOTSTRAP_CONFIG` は**空文字と空白だけの値は無視**する（PHP の `trim($configured) !== ''`）。

### 3.6 `TowerController`

- **PHP の `dispatch()` は 2 つの初期化操作を認証より前に処理する**（`TowerController.php:114-117`）。
  C# の `Dispatch()` も同じ位置に同じ分岐を置き、**認証の `try` より前**に置く。
- `handleBootstrapRegister()` の写像:
  | PHP | C# |
  |---|---|
  | `administrator_exists` → 409 | `OutcomeAdministratorExists` → **409** |
  | `bootstrap_unavailable` → 401 | `OutcomeUnavailable` → **401** |
  | それ以外 → 400 | `_` → **400** |
- `handleBootstrapStatus()` は GET 以外は 405、GET なら 200 と `toWire()`。
- **PHP の `handleBootstrapRegister` は `$request->jsonBody()` が null（JSON オブジェクトでない）なら
  400 `invalid_request`**。C# も `JsonBody(body).ValueKind != JsonValueKind.Object` で 400 を返す。
- **サービスとプロバイダが null のとき**（タワーが初期化に配線されていないとき）は 404
  `not_found`（PHP はこの状況の分岐を持たないが、C# 側の nullable 前提に合わせた）。

### 3.7 `FrontController`

- **PHP の `bootstrapScreen()` は「状態の塔」で決める**（`FrontController.php:149-152`）。
  設定ファイルの有無ではない。C# も**同じ**：
  - `administratorRegistered()` が真なら → null（画面は戻らない）
  - `administratorExists()` が真なら → null
  - どちらも偽なら → `_bootstrapConfig.Config()`
- **分岐の位置**: PHP は予約セグメント（login/logout）の**後**、**木称作前**。
  C# の `Handle()` は sign-in の**後**、**`method != "GET"` の検査の前**（PHP と同じ順）。
  PHP 自身も `handleBootstrapScreen()` の中で 405 を返すので、意味は同じ。
- JSON 形の初期化ドキュメントのメンバは PHP と**同じ**:
  `status` / `repository` / `initialized` / `bootstrap_available` / `administrator_registered` /
  `guidance`（`steps` / `endpoint` / `status_endpoint`）/ `notice`。
  **設定ファイルのパスも内容も利用者名も出さない**（design 8.4）。

---

## 4. 受け入れ条件の実測（`docs/instructions/MCT-0042_prep.md` §1.2「受容条件」の 10 項目）

| # | 受け入れ条件 | 実測 |
|---|---|---|
| 1 | ini が無い状態で `GET /{repo}.mewmew` → 200、手順 3 項目と API 例、**フォーム無し** | `tools/test_tower_bootstrap_cs.sh` で **PASS**（7 項目） |
| 2 | `POST .../bootstrap/register` (boss/boss, user_name=boss-admin) → 200、`role=boss` の行が 1 つ、`session_token` あり | **PASS**（9 項目） |
| 3 | 同じ要求をもう一度 → **409 `administrator_exists`**（401 ではない） | **PASS**（3 項目） |
| 4 | ini を削除してから同じ要求 → **401 `bootstrap_unavailable`** | **PASS**（2 項目） |
| 5 | 管理者の行を削除してから同じ要求 → **401**（`administrator_registered_at` が立っている） | **PASS**（5 項目） |
| 6 | `GET .../bootstrap/status` → 登録前 `true/false`、登録後 `false/true` | **PASS**（4 項目） |
| 7 | **認証なしで** `POST .../bootstrap/register` → 401（認証分岐より前なので、資格情報の不一致は 401） | **PASS**（比較スクリプト §5・§6 で 401 / 400 を確認） |
| 8 | `PRAGMA table_info('tower_bootstrap_state')` に 3 列 | **PASS**（`id,administrator_registered_at,bootstrap_used_at`） |
| 9 | `tools/test_tower_bootstrap_cs.sh` が全項目合格 | **52 項目 PASS**（§5.1） |
| 10 | `dotnet build MeOwVERsE.sln -c Release` が 0 エラー | **0 エラー** |

---

## 5. 2 本のスクリプト

### 5.1 `tools/test_tower_bootstrap_cs.sh`（**52 項目 PASS**）

PHP 版 `tools/test_tower_bootstrap.sh`（51 項目）と**項目ごとに一致**することを
**測った**（項目名の集合の `diff`）:

```
$ diff <(PHP の PASS 項目名) <(C# の PASS 項目名)
51a52
> the state table holds its three columns
```

- PHP の **51 項目がすべて** C# にもある（名前まで同じ）。
- C# には **1 つだけ追加**がある: `the state table holds its three columns`
  （`PRAGMA table_info('tower_bootstrap_state')` の 3 列。これは受け入れ条件 8 の直接の検査で、
  PHP 版のスクリプトには無いもの）。

C# 版が PHP 版と**唯一違う判定**は 1 つだけ:
- PHP 版: `contains "the screen of the initialization does not come back" "X-Tower-Front-Renderer: story-html"`
- C# 版: `contains ... "X-Tower-Front-Renderer: plain-html"`
  （C# フロントのレンダラ名は `PlainHtmlRenderer.Name()` = `"plain-html"`。PHP は `"story-html"`。）

C# 版が**追加**做的事:
- 宿主が**既にビルド済み**なら再ビルドしない（`HOST_DLL` の存在判定）。無ければ Release でビルドする。
- `PRAGMA table_info` の検査（受け入れ条件 8）。

### 5.2 `tools/compare_tower_bootstrap_php_cs.sh`（**50 項目 PASS / 差分 0**）

PHP タワーを `php -S` で 8195 番、C# タワーを Release のホストで 8196 番に**同時に**boot して、
**同じ初期化要求**を両方に送り、**ステータスコードと負荷となるフィールド**を比較する。

比較したフィールド:

| 対象 | フィールド |
|---|---|
| 初期化画面 | HTTP 200、見出し・3 手順・API 例・通知のマーカー、`<li>` の個数、`<input` の個数、無効時の通知 |
| `bootstrap/status` | HTTP コード、`status`、`bootstrap_available`、`administrator_registered` |
| `bootstrap/register`（成功） | HTTP 200、`status`、`user_id`、`user_name`、`role`、`display_name`、`bootstrap_consumed`、セッショントークンの有無 |
| データベース | `front_accounts` の `role` |
| 2 回目 | HTTP 409、`code`、`detail` |
| 資格情報の誤り | HTTP 401、`code`、`detail` |
| 要求の形（user_name / password） | HTTP 400、`code`、`detail` |
| メソッドの誤り（GET） | HTTP 405、`code` |
| ファイル削除後 | HTTP 401、`code`、`detail` |
| 削除後・ファイル復帰 | HTTP 401、`code`、`detail`、状態の行が set |
| 登録後の画面 | HTTP 200、初期化画面の文字が出ない |

**比較しないもの**（意図的に）：`session_token`（乱数）と状態の時刻（実行の時計）。
この 2 つは**同じタワーを 2 回走らせても違う**ので、差分として報告すると偽陽性になる。

**的全部の経路が実際に踏まれている**ことを実測した:

| 経路 | 実測の HTTP コード |
|---|---|
| 正常な登録 | 200 |
| 2 回目（管理者がいる） | 409 `administrator_exists` |
| 資格情報の誤り（管理者がいない塔で） | 401 `bootstrap_unavailable` |
| user_name の文法の違反 | 400 `invalid_request` |
| password の長さの違反 | 400 `invalid_request` |
| GET（メソッドの誤り） | 405 `method_not_allowed` |
| ファイルが無い | 401 `bootstrap_unavailable` |
| 登録後にファイルを戻す | 401 `bootstrap_unavailable` |

**偽陽性でないことの確認（陰性対照）**: `BootstrapService.CredentialMatches()` に
`&& !config.Enabled` を 1 語注入して**意図的に壊し**、比較スクリプトが **20 項目の差分を
検出した**ことを確認してから、**元のファイルに戻した**（`git diff` で復元済み）。

---

## 6. 3 つの C# スイートと適合

| スイート | 結果 |
|---|---|
| `tests/MeOwVERsE.Tests.Domain` | **722 PASS / 0 FAIL** |
| `tests/MeOwVERsE.Tests.Contract` | **505 PASS / 0 FAIL**（ARCH-01 / ARCH-02 / ARCH-03 / ARCH-04 / ARCH-05 を含む） |
| `tests/MeOwVERsE.Tests.E2E` | **419 PASS / 0 FAIL** |
| `conformance --self-test` | **515/515 passed, 0 failed** |

**ARCH-01（Domain は外層に依存しない）が守られている理由**:
`BootstrapRegistration.cs` が参照するのは `Domain.Front.FrontUser` だけである。
Domain 内の port 3 つは**すべて Domain の型だけ**をシグネチャに持つ。

**ARCH-04（Presentation は自分の Infrastructure に依存しない）が守られている理由**:
`TowerController` と `FrontController` は `IBootstrapConfigProvider`（**Domain**）を型として持ち、
`BootstrapConfigProvider`（Infrastructure）を**直接は**参照しない。
具象を引くのは `TowerBootstrap`（**Bootstrap** 層）だけである。

---

## 7. このピースが**していない**こと（ピース B〜E の領域）

- 利用者登録 API（`POST /api/v1/users` など）→ **ピース B（M2-6B）**。
- 利用者ページ・管理ページ（`/me` / `/users/{name}` / `/admin`）→ **ピース C（M2-6C）**。
- プロファイルとアイコン → **ピース D（M2-6D）**。
- チケットの徽章 → **ピース E（M2-6E）**。
- `front_accounts` の列追加（`bio` / `icon_id` / `locale` / `created_at`）→ **ピース D（M2-6D）**。
- `FrontUser` のロール追加（`delegate-owner` ほか）→ **ピース B（M2-6B）**。
- C# のフロントのテーマ機構・表示オプション Cookie・ヘッダバンド →
  **ピース C（M2-6C）** の判断事項（本ピースでは**触っていない**）。
  `BootstrapPageRenderer` は*C# フロントの現在の視覚言語*（プレーン HTML）で書いた。

---

## 8. 残した注意

1. **`src/Tower/config/` は存在しない**。作らない。
   設定ファイルは `TOWER_BOOTSTRAP_CONFIG` か、実行時の作業ディレクトリの `tower/` に置く。
   PHP 版も同じ（`src/TowerPhp/config/` も存在しない）。
2. **`BootstrapConfigProvider.Path()` は C# では `System.IO.Path` と名前がぶつかる**ため、
   クラス内では `System.IO.Path.Combine` と**完全修飾名**で書いている。
3. **`BootstrapStateStore` は `TowerDatabase` を使う**ので、DB を開いた順に依存する。
   `TowerBootstrap.Build()` は DB を開いた**後**に作っている。
4. **`LocalAccountStore` は `IBootstrapAccountStore` を実装する**ようになったが、
   既存の `All()` / `Find()` / `Save()` / `OpenSession()` のシグネチャは**変えていない**。
   既存の呼び出し側（`LocalAccountProvider`、`FrontSeedPlan`）は**一切影響を受けていない**。
5. **`FrontController` の JSON 形の初期化ドキュメントの `guidance.steps`** は
   `BootstrapPageRenderer.Steps`（`string[]`）をそのまま載せる。PHP も同じ配列を載せる。
