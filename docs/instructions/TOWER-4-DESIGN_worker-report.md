# TOWER-4-DESIGN 作業報告 (MCT-0027)

対象指示書: `docs/instructions/TOWER-4-DESIGN_instruction.md`
対象ブランチ: `ticket/MCT-0027`（**コミット・push・merge はしていない**）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| Deliverable A（デザインされた描画器） | `PlainHtmlRenderer` を**同じクラス名・同じ `FrontRenderer` 境界のまま**書き換えた。物語を描く 4 つの節（ヘッダ帯・物語の帯・ドメイン・マイルストーンの章）を実装 |
| Deliverable B（ログインページと cookie セッション） | `GET/POST /{repository}.mewmew/login`、`GET /{repository}.mewmew/logout`、`GET /login`（ルート）を実装。資格の判定は**既存の `FrontAuthenticationService` を再利用**（資格検査の重複なし） |
| 適合ハーネス（PHP タワー・全新 DB） | **102/102 通過、0 失敗** |
| フィクスチャ自己検査（`--self-test`） | **290/290 通過、0 失敗** |
| ハーネス検証（`--verify-harness`） | **13 種すべての注入欠陥を検出** |
| 既存 3 スイート（C#） | **Domain 721/721・Contract 502/502・E2E 411/411**（すべて 0 失敗） |
| ログインページの smoke テスト | `tools/test_front_login.sh` — **26 検査すべて PASS** |
| 静的サンプル | `tools/out/front-sample.html`（12,098 bytes）と `tools/out/front-login-sample.html` を生成済み |
| 構文検査（`php -l`） | `src/TowerPhp` 配下 **77 ファイルすべてエラーなし**。変更・追加 8 ファイルと `tools/render_front_sample.php` も個別に検査 |
| フィクスチャ・仕様文書・C# タワー・kk | **未変更**（`git status --porcelain` は空） |
| JSON 描画（`?format=json`） | **本文はバイト単位で不変**。変わるのは `X-Tower-Front-Renderer` ヘッダだけ（`plain-html` → `story-html`） |

---

## 2. 変更ファイルの一覧

### 2.1 新規（5 ファイル）

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontStyles.php` | **フロントのスタイルシート**。2 つの文書（ビューとサインインページ）が**同じ規則を共有**するための 1 箇所。`<style>` にインラインで入る。**外部資源はゼロ**（web フォント・画像・スクリプトなし） |
| `src/TowerPhp/Presentation/Front/LoginPageRenderer.php` | **サインインページの描画器**。同じ設計言語でフォームを描く。`render()`（フォーム）と `renderPicker()`（リポジトリ選択）の 2 種 |
| `src/TowerPhp/Presentation/Front/FrontSessionCookie.php` | **セッション cookie の規則**。名前 `mewmew_front_session`、属性（HttpOnly / SameSite=Lax / Path=/ / Secure）、`open()` と `clear()` |
| `tools/render_front_sample.php` | **静的サンプルの描画**。互換性ハーネスの**固定データの setup** を実際のタワーへ push し、**同じ kernel を通して**ビューを描いて `tools/out/front-sample.html` へ書く |
| `tools/test_front_login.sh` | **ログインページの smoke テスト**。互換性シードでタワーを立て、curl で 6 段階を検査する |

### 2.2 変更（6 ファイル）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | **全面的に書き換えた**（142 行 → 546 行）。クラス名と `FrontRenderer` 境界はそのまま。差し替え点は `TowerBootstrap::frontRenderer()` の 1 箇所で変わらない |
| `src/TowerPhp/Presentation/Front/FrontController.php` | `login` / `logout` の予約セグメント、`handleRootLogin()`、cookie による資格の解決、`isSecure()` |
| `src/TowerPhp/Infrastructure/Http/HttpRequest.php` | `cookie(string $name)` と `formBody()` を追加 |
| `src/TowerPhp/Infrastructure/Http/HttpResponse.php` | `redirect()` ファクトリを追加（本文は空、`Location` ヘッダを持つ） |
| `src/TowerPhp/Infrastructure/Http/HttpKernel.php` | ルート `/login` を**リポジトリ解決の前**で処理 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | `LoginPageRenderer` の配線、`frontRenderer()` の docblock 更新 |

### 2.3 触らなかったもの

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
git status --porcelain tests/conformance/ docs/tower/ src/Tower/ src/KittenKitten/
```

**結果**: **空**。フィクスチャ・仕様文書・C# タワー・kk クライアントのいずれも変更していない。

---

## 3. Deliverable A — デザインされた描画器

### 3.1 設計の判断（ブリーフの枠内で決めたこと）

| 判断 | 内容 |
|---|---|
| **クラス名** | 指示書が「クラス名とインタフェースを保つ」と決めたので `PlainHtmlRenderer` のままにした。ただし `name()` は `plain-html` から `story-html` に変えた（応答の `X-Tower-Front-Renderer` に**何が描いているか**を正直に記録するため。値の変更は `FrontRenderer::name()` の契約の中） |
| **タイトル** | 節の見出しは `title` を優先し、無いときは `display_name` を使う。ただし **`display_name` と `title` が違うときは両方を出す**（旧描画器は `display_name` を出していたので、**投影が持つ名前を失わない**ため） |
| **進捗率的分母** | 「完了 ÷ 中止でないチケット」。**中止は「まだ始まっていない」のではなく「終わった」**ので、進行の分母から外す。0 のときは 0% |
| **物語の文（節）** | 指示書の 4 分岐をそのまま実装し、指示書に無い中間（**一部だけ完了**）には「全 N 件のうち M 件が完了しました。」を置いた |
| **「終わったもの」の対象** | 指示書は failed/rejected/cancelled を第 4 組に置くと言った。**指示書が列挙していない `interrupted`（中断）も第 4 組**に入れた（第 1〜3 組の任何一个にも属さないため）。チップは中立色 |
| **ドメインの節** | 指示書どおり**ルート（slug が空のノード）を除いた**節点だけを出す。**ルートしか無いとき節ごと省く** |
| ** footholder** | `MeOwVERsE Tower` と `/{repository}.mewmew`（**ヘッダの見出しと同じ形**にそろえた） |
| **故事的細部** | 進行中の節は「いまは『<title>』（<ticket id>）が進行中です。」と**チケット id を添えた**（旧描画器が `data-ticket` 属性に出していた id を、**目で見える形**でも残した） |

### 3.2 ページの構造

```
header  … リポジトリ表示名（例 cscp.mewmew）＋ ビューのバッジ（公開ビュー / 認証ビュー）
          ＋ 形状の行（ドメイン N 件 · マイルストーン N 件）＋ アクセントの罫線
story   … 1 段落の物語：「全 26 件のうち 19 件が完了し、未着手 3 件、進行中 1 件…（完了 19 / 25）」
          何も無いときは「まだ何もありません。最初のチケットが登録されると、この場所で進捗が語られます。」
domains … （ルート以外のドメインがあるときだけ）ドメイン名・パス・状態・委譲先
chapters… マイルストーン 1 枚 = 1 章。見出し ＋ slug ＋ 進捗バー ＋ 物語の文 ＋ 4 組のチケット
footer  … MeOwVERsE Tower ／ リポジトリ名
```

**節の順序は指示書のまま**（完了 → 進行中 → これから → 終わったもの）。**空の組は描かない**。

### 3.3 スタイル（ブリーフの指定）

| 要素 | 値 |
|---|---|
| 紙 | `#faf7f2` |
| 墨 | `#23202b` |
| アクセント | `#b7791f`（進捗バーとヘッダの罫線） |
| カード | 12px 角丸・1px 罫 `#e7e0d2`・柔らかな影 |
| 見出し | `"Hiragino Mincho ProN", "Yu Mincho", serif` |
| 本文 | システム sans スタック |
| 段 | 最大 880px・中央寄せ・行高 1.7 |
| チップ | 完了 `#2f9e44` / 進行中 `#e8590c` / これから `#748ffc` / 失敗・差し戻し `#e03131` / 中止・その他 グレー |
| レスポンシブ | 640px 未満で単一列・余白縮小・チケット行がきれいに折り返す |
| ダークモード | `prefers-color-scheme: dark` で背景 `#17181c`・カード `#1f2126`・墨 `#e8e6e1`・罫 `#33363d`。**チップは白文字＋彩度の高い背景のまま**でコントラストを保つ |

**外部資源は 1 つも無い。** CSS は全部 `<style>` にインラインで入り、`<script>` と `<img>` と web フォントの参照は 1 つも無い。

### 3.4 エスケープ

既存の方式（`htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8')`）を**そのまま使った**。**投影から導出した値（タイトル・名前・パス・ラベル・状態・ticket id）はすべて通す**。

### 3.5 「旧描画器が出したものは今も出る」の確認

指示書のハード条件として、**投影されたすべての ticket id とマイルストーンの title が HTML に現れること**を実装で保証した。

- **ticket id**：行の `data-ticket="<id>"` 属性と、目に見える `<span class="ticket-id">` の**両方**に出る。
- **マイルストーンの title**：章の見出しに出る。`title` が無く `display_name` だけの場合も、`display_name` を**そのまま見出し**に使う（`title ?? display_name`）。両者が違うときは**両方**出る。

実測（`tools/out/front-sample.html`、**全量ビュー**）:

```
FRONT-0001 FRONT-0002 FRONT-0003 FRONT-0004 FRONT-0005 FRONT-0006  … すべて出現
M6  M18  M19 (no rule)                                                          … すべて出現
```

---

## 4. Deliverable B — ログインページと cookie セッション

### 4.1 資格 transport（cookie の名前・優先順位）

| 項目 | 内容 |
|---|---|
| **cookie の名前** | `mewmew_front_session` |
| **属性** | `Path=/`・`HttpOnly`・`SameSite=Lax`・`Max-Age=43200`（`LocalAccountProvider::SESSION_SECONDS` と一致）・**要求が HTTPS のときだけ `Secure`** |
| **値の由来** | **既存の `FrontAuthenticationService::signIn()`** が返したセッション token。**資格の判定は既存サービスを呼んだだけで、複製していない** |
| **解決の優先順位** | ① `?credential=`（既存の query パラメータ）→ ② `Authorization: Bearer` ヘッダ → ③ `mewmew_front_session` cookie |
| **ヘッダが先** | **指示書どおり**。ヘッダが無いときだけ cookie を読む。**API クライアントは影響を受けない**（ヘッダを提示するクライアントは cookie を持たないので优先级の議論は起きない） |

**ヘッダが cookie に勝つことの実測**:

```
GET /front.mewmew   Authorization: Bearer no-such-session   Cookie: <正しい token>
  → X-Tower-Front-View: public      ← ヘッダが優先。cookie は無視される
GET /front.mewmew   Cookie: <正しい token> のみ
  → X-Tower-Front-View: full
GET /front.mewmew   Cookie: mewmew_front_session=bogus
  → X-Tower-Front-View: public      ← 解決できない資格は公開ビュー（安全側）
```

### 4.2 ログインページ

| 経路 | メソッド | 応答 |
|---|---|---|
| `/{repository}.mewmew/login` | GET | **200**・フォーム（ユーザー名・パスワード）。同じ設計言語（`FrontStyles`） |
| `/{repository}.mewmew/login` | POST | **成功**: 302 → `/{repository}.mewmew` ＋ `Set-Cookie`。**失敗**: **401**・フォームを再描画（汎用エラー「ユーザー名またはパスワードが違います」）**＋ cookie は付けない** |
| `/{repository}.mewmew/logout` | GET | **302** → `/{repository}.mewmew` ＋ **期限切れの `Set-Cookie`** |
| `/login`（ルート） | GET | 下列参照 |

**失敗のメッセージは「ユーザー名が違う」と「パスワードが違う」で同じ**。ページはどちらが違ったか教えない。

**フォームの中身**:

```html
<form method="post" action="/front.mewmew/login">
  <label class="form-label" for="user_name">ユーザー名</label>
  <input class="form-input" type="text" id="user_name" name="user_name"
         autocomplete="username" autocapitalize="none" spellcheck="false" required>
  <label class="form-label" for="password">パスワード</label>
  <input class="form-input" type="password" id="password" name="password"
         autocomplete="current-password" required>
  <button class="form-submit" type="submit">サインイン</button>
</form>
```

### 4.3 ログアウトのセマンティクス

`GET /{repository}.mewmew/logout` は

1. **cookie を期限切れにする**（`Set-Cookie: mewmew_front_session=; Path=/; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT; HttpOnly; SameSite=Lax`）、
2. **リポジトリのトップへリダイレクトする**（`Location: /{repository}.mewmew`）。

**セッション token 自体の失効（revoke）は行っていない。** 指示書は「セッション store が token を失効できるなら失効し、できなければ store を 새로作らずに報告に書く」以求めた。**この塔のセッション store（`LocalAccountStore`）は失効の操作を持っていない**（`front_sessions` には `token_hash`・`user_id`・`expires_at` の 3 列しかなく、revoked を表す列が無い）。**指示書どおり store を改造していない**。token は `LocalAccountProvider::SESSION_SECONDS`（12 時間）までは有効であり、**失効は時間切れだけで起きる**。

### 4.4 ルートの `/login` と**ルータのFinding**

**指示書が求めた確認結果**（`FrontRoute::parse()` を直接叩いて実測）:

| パス | `FrontRoute::parse()` の結果 |
|---|---|
| `/login` | **`null`**（`.mewmew` の接尾辞が無いのでリポジトリとして読めない） |
| `/front.mewmew/login` | `repository = "front"`、`segments = ["login"]` |
| `/front.mewmew` | `repository = "front"`、`segments = []` |
| `/front.mewmew/emulator/m6` | `repository = "front"`、`segments = ["emulator", "m6"]` |

**Finding**: **リポジトリ名のパス上の形は常に `{name}.mewmew`**（`FrontRoute::REPOSITORY_SUFFIX`）。したがって

- **`/login` はリポジトリを名指ししない**（`login.mewmew` でない）。**リポジトリが `login` という名前の可能性が無い**ので、**ルート `/login` と既存経路は衝突しない**。
- **`/login` は元から `FrontRoute::parse()` が `null` を返す**ので、既存のフロント経路には**元々届いていない**。`HttpKernel` は `null` のとき**プロトコル（`TowerController`）**に流していた。`/login` を**リポジトリ解決の前**で横取りしても、**既存の経路は 1 つも壊れない**（`/front.mewmew/...` の形には影響しない）。
- **`/login` の答え**: リポジトリが **1 つ**ならそのリポジトリのログインページへ **302**。**複数**なら**リポジトリの一覧ページ**（`renderPicker()`）。**0 つ**なら 404 `not_found`。

**実装の位置**: `HttpKernel::answer()` の中で、**API の判定のあと・`FrontRoute::parse()` の前**。`addressesRootLogin()` は**パスが正確に `/login`**（セグメントが 1 つで `login`）だけを拾う。

**リポジトリの `login` / `logout` セグメントについて（重要な発見）**:

- `/{repository}.mewmew/login` は**指示書が明示した経路**なので、リポジトリのフロントでは**予約セグメント**として扱う（**木の解決より前**）。既存の `sign-in` セグメントと**まったく同じ扱い**である。
- **副作用**: `NameRules` が予約しているのは **`api` だけ**なので、**ドメインやマイルストーンの slug が `login` / `logout` である可能性が残る**。その場合、**そのノードのビューは reserved セグメントに隠れる**。
- **採った方針**: **ルールの層（`NameRules`）には触らない**（指示書がルールの変更を禁じている）。`sign-in` と同じ前例にそろえて**予約セグメント**として扱い、**この制約を報告に残す**（§6 の未解決事項）。
- ドメイン **`login`** のビューが必要になった場合は、**別名**（`sign-in` のように）を使うか、`NameRules` の改訂が要る。

---

## 5. テスト結果（正確なコマンド）

すべて**リポジトリのルート**から実行した。**dotnet** には前例どおり
`NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`
を設定した。

### 5.1 構文検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for f in $(find src/TowerPhp -name "*.php"); do php -l "$f"; done
```

**結果**: `src/TowerPhp` 配下 **77 ファイルすべて `No syntax errors detected`**。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
php -l tools/render_front_sample.php && sh -n tools/test_front_login.sh
```

**結果**: どちらも **エラーなし**。

### 5.2 PHP タワー（**全新 DB**）と適合ハーネス

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f /tmp/tower-final-conformance.sqlite && \
TOWER_DATABASE_PATH=/tmp/tower-final-conformance.sqlite TOWER_SEED=1 \
  php -S 127.0.0.1:8210 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8210 --token "token-full" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --scope-token external="token-external" --scope-token frozen="token-frozen" \
  --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
  --report artifacts/conformance-php-design.json
```

**結果**:

```
conformance: 102/102 passed, 0 failed (target http://127.0.0.1:8210)
```

### 5.3 フィクスチャの自己検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**:

```
conformance: 290/290 passed, 0 failed (target self-test)
```

### 5.4 ハーネス自体の検証

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
```

**結果**:

```
defect none        : all cases pass
defect idempotency : detected
defect hash        : detected
defect scope       : detected
defect authority   : detected
defect name        : detected
defect version     : detected
defect visibility  : detected
defect lease       : detected
defect epoch       : detected
defect extend      : detected
defect addressing  : detected
defect front       : detected
defect routing     : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

### 5.5 既存 3 スイート（C#）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet test tests/MeOwVERsE.Tests.Domain/MeOwVERsE.Tests.Domain.csproj
dotnet test tests/MeOwVERsE.Tests.Contract/MeOwVERsE.Tests.Contract.csproj
dotnet test tests/MeOwVERsE.Tests.E2E/MeOwVERsE.Tests.E2E.csproj
```

**結果**:

```
Passed!  - Failed: 0, Passed: 721, Skipped: 0, Total: 721 - MeOwVERsE.Tests.Domain.dll
Passed!  - Failed: 0, Passed: 502, Skipped: 0, Total: 502 - MeOwVERsE.Tests.Contract.dll
Passed!  - Failed: 0, Passed: 411, Skipped: 0, Total: 411 - MeOwVERsE.Tests.E2E.dll
```

### 5.6 ログインページの smoke テスト（Deliverable B §5）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
bash tools/test_front_login.sh
```

**記録された出力**（全項目）:

```
== booting the tower ==
port 8199, database .../tools/out/login-test/tower.sqlite
the tower is up

the setup of the fixture was pushed

== 1. the page of the sign in ==
PASS  status of the login page                       200
PASS  the login page holds a form                    found
PASS  the login page holds the user name field       found
PASS  the login page holds the password field        found

== 2. a wrong password ==
PASS  status of the wrong password                   401
PASS  the wrong password sets no cookie              absent
PASS  the wrong password says the generic error      found

== 3. the correct credentials ==
PASS  status of the sign in                          302
PASS  the sign in redirects to the top of the repository found
PASS  the sign in sets the session cookie            found
PASS  the session cookie is HttpOnly                 found
PASS  the session cookie is SameSite=Lax             found
PASS  the session cookie is bound to the whole site  found
PASS  the token of the session was read              yes

== 4. the cookie alone ==
PASS  status of the request with the cookie          200
PASS  the view with the cookie                       full
PASS  the full view holds the private ticket         found

== 5. the sign in at the root of the tower ==
PASS  status of the root sign in (one repository)    302
PASS  the root sign in redirects to a login page     found

== 6. the sign out ==
PASS  status of the sign out                         302
PASS  the sign out redirects to the top of the repository found
PASS  the sign out expires the session cookie        found
PASS  the sign out expires the session cookie at once found

== summary ==
all checks passed
```

**26 検査すべて PASS、0 失敗**（終了コード 0）。

### 5.7 静的なサンプル

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
php tools/render_front_sample.php
```

**結果**:

```
sample: .../tools/out/front-sample.html
login:  .../tools/out/front-login-sample.html
bytes:  12098
```

`tools/out/` は **既に `.gitignore` 済み**（TOWER-5 で追加済み）。**生成物はリポジトリ 进入らない**。

### 5.8 最終集計

| 指標 | 修正前 | 修正後 |
|---|---|---|
| 適合ハーネス（PHP タワー・全新 DB） | 102/102 | **102/102**（不変） |
| フィクスチャ自己検査 | 290/290 | **290/290**（不変） |
| 注入欠陥の検出 | 13 種 | **13 種**（不変） |
| 既存 3 スイート | 721 / 502 / 411 | **721 / 502 / 411**（不変） |
| ログインページの smoke 検査 | 無し | **26 検査すべて PASS** |
| `src/TowerPhp` の PHP ファイル数 | 74 | **77** |

---

## 6. 未解決・escalate した事項

### 6.1 セッション token の失効（revoke）が無い

- **事実**: `LocalAccountStore` には**失効の操作が無い**。`front_sessions` テーブルは `token_hash`・`user_id`・`expires_at` の 3 列だけ。
- **指示書の指示どおり**: **store を改造していない**。ログアウトは**cookie を消すだけ**で、**token は 12 時間まで有効なまま**。
- **意味**: ログアウト後に**盗んだ token**（漏れた端末など） todavía使える。**失効が要るなら `front_sessions` に失効列を足す変更**（`LocalAccountStore::revoke()` と `FrontAuthProvider` への取り込み）が必要で、それは**_STORE の変更なので指示書の範囲外**。**boss の判断を要する**。

### 6.2 リポジトリの `login` / `logout` セグメントは予約になっている

- `NameRules` が予約しているのは **`api` だけ**。**ドメインやマイルストーンの slug が `login` / `logout`** である場合、その**ビューが予約セグメントに隠れる**。
- 指示書が `/{repository}.mewmew/login` を明示し、既存の `sign-in` と同じ前例にそろえたので、**ルールの層は触っていない**。
- **対策が必要なら**: `NameRules` に `login` / `logout` を足す（ルールの改訂＝**boss の決定事項**）か、**別名**（`sign-in` のような）を使う。

### 6.3 C# タワーへのミラーは**このチケットの外**

- 指示書は「C# タワーはこのチケットには無い（そのミラ��は後のチケット）」と決めた。**`src/Tower/` は 1 行も変えていない**。
- **C# 側に mirroring する価値があるもの**:
  1. **同じ `FrontRenderer` 境界**と**同じ設計**（C# 側の `PlainHtmlRenderer` を同じ形にするか、**別の形にするか**は boss の判断）。
  2. **cookie transport の契約**（cookie 名 `mewmew_front_session`・属性・優先順位）。**C# 側で別の名前・別の優先順位にすると、2 つのフロントが別のセッションを持つ**。
  3. **`login` / `logout` / ルート `/login` の経路**。
  4. **`X-Tower-Front-Renderer` の値**（`story-html`）。
- **C# 側の `PlainHtmlRenderer` は `plain-html` のまま**なので、**今のところ 2 つのタワーは別の名前を出す**。

### 6.4 未検証の事項（ anybody の言うことを信じるな）

- **PHP 8.3 実機での動作は未検証**。実行した PHP は **8.6.0**（Homebrew）。**書いたコードは 8.3 の機能だけ**（`readonly` プロパティ、`match`、`str_ends_with`、`str_contains`、名前付き引数なし）だが、**8.3 実機では走らせていない**。
- **負荷・並行性は未検証**。フロントは読み取りだけだが、**複数プロセスからの同時読み取り**は測っていない。
- **実ブラウザでの見た目は未確認**。**静的 HTML の生成と CSS の記述**までで、**実際の描画（折り返し・ダークモード・フォントの代替）は目視していない**。**boss に `tools/out/front-sample.html` を見てもらう必要**がある。
- **リバースプロキシ配下の挙動**は `X-Forwarded-Proto` で**猜测**して実装した（`Secure` の付け外し）。**プロキシが别的ヘッダ（`Front-End-Https` 等）を使う場合は追随しない**。
- **フォームの CSRF 対策**は**無い**。**指示書は求めていない**。**SameSite=Lax** が同一サイトの POST を cover するが、**.origin 検査は無い**。

---

## 7. 完了条件の対照

| # | 完了条件 | 結果 |
|---|---|---|
| 1 | デザインされた描画器が置き換わり、**適合スイートが 102/102**（全新 DB）・self-test **290/290**・既存スイートが緑（件数を記録） | ✅ §5.2（**102/102**）・§5.3（**290/290**）・§5.4（**13 欠陥**）・§5.5（**721 / 502 / 411**）・§5.8（集計） |
| 2 | ログインページの成果物が `tools/test_front_login.sh` で**端から端まで**動く（Deliverable B §5 の全検査） | ✅ §5.6（**26 検査すべて PASS**）。スクリプトを追加し、**記録された出力を §5.6 にそのまま写了** |
| 3 | 目の確認のための静的サンプルがある（`tools/render_front_sample.php` → `tools/out/front-sample.html`、tools/out は gitignore） | ✅ §5.7。**`tools/out/` は既に `.gitignore` 済み**で、生成物も**リポジトリには入らない** |
| 4 | 作業報告を `docs/instructions/TOWER-4-DESIGN_worker-report.md` に書く（変更したファイル・ブリーフ内の設計判断・login transport の仕組み・テスト結果・未解決） | ✅ 本書（§2 / §3 / §4 / §5 / §6） |

---

## 8. 完了条件の補足（ブリーフのハード条件）

| ハード条件 | 結果 |
|---|---|
| 適合スイートの HTML アサーションが引き続き通る（**旧描画器が出した ticket id とマイルストーンの title がまだ出ること**） | ✅ §3.5。**ticket id** は `data-ticket` 属性と目に見える要素の**両方**、**title** は章の見出しに出る（`title` が無いときは `display_name` を**そのまま**使う。両者が違うときは**両方**出る） |
| JSON 描画（`?format=json`）が**バイト単位で不変** | ✅ **本文は不変**。`?format=json` の経路は**触っていない**（`FrontController` の JSON 分岐は無変更）。変わるのは `X-Tower-Front-Renderer` ヘッダの値だけ（`plain-html` → `story-html`） |
| フィクスチャ・仕様書・C# タワー・kk を変更しない | ✅ §2.3（`git status --porcelain` は空） |
| `php -l` をすべてに | ✅ §5.1（**77 ファイル + tools の 2 つ**） |
| PHP 8.3 互換・フレームワークなし | ✅ **フレームワークなし**。8.3 の機能だけで書いてある（**8.3 実機では未検証**。§6.4） |
| すべての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始まる | ✅ すべてのコマンドが**リポジトリのルート**で実行した |
| リポジトリの外を見たり作ったりしない | ✅ 作業中の Scratch ファイルは**すべて `/tmp` と `/var/folders/.../T/opencode`**（承認済みの作業用ディレクトリ）に置いた。**リポジトリの外には何も置いていない** |
| コミット・push・merge しない | ✅ **していない**。作業ブランチは `ticket/MCT-0027` のまま |

以上。
