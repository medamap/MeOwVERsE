# TOWER-8-HEADER ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**。C# タワー（`src/Tower`）、適合フィクスチャ
（`tests/conformance/v1/`）、適合ハーネス（`tests/conformance/ConformanceHarness/`）は
**いずれも無変更**。JSON ワイヤも無変更。

---

## 1. 実装したもの

### 1.1 ヘッダ（TOWER-8-HEADER の要求 1〜3）

| 要求 | 実装 |
|---|---|
| 1. 左上のロゴを押すとリポジトリのトップページへ戻る | `FrontHeader::logo()` — `FrontLogo::markup()` の出力を `<a class="header-logo-link" data-logo="home" href="/{repository}.mewmew">` で包む |
| 2. 右上に「サインイン」（匿名）／「サインアウト」（認証済み） | `FrontHeader::account()` — 匿名は `data-account="sign-in"` のリンク、認証済みは `data-account="sign-out"` のリンク |
| 3. 認証済みには右上に円形のユーザーアイコン | `FrontHeader::avatar()` — `FrontViewer::initial()`（表示名の先頭 1 文字、表示名が空ならユーザー名） |

### 1.2 新しいファイル

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontHeader.php`（新規） | ヘッダのマークアップとアドレス（ロゴのリンク／サインイン／サインアウト／アバター）。规则は持たない |
| `src/TowerPhp/Presentation/Front/FrontViewer.php`（新規） | 閲覧者の値。表示名・サインイン名と、その先頭 1 文字（`initial()`） |

### 1.3 変更したファイル

| ファイル | 変更 |
|---|---|
| `Presentation/Front/FrontRenderContext.php` | 閲覧者 `?FrontViewer $viewer`（既定 `null`＝匿名）を文脈に追加 |
| `Presentation/Front/FrontController.php` | 認証済みの `FrontUser` を `FrontViewer::of()` にして文脈へ渡す（本文の route とログインの route の両方） |
| `Presentation/Front/PlainHtmlRenderer.php` | ヘッダ帯を `FrontHeader::logo()` と `FrontHeader::account()` を使う形に |
| `Presentation/Front/LoginPageRenderer.php` | ログインのページのヘッダ帯を同じ形に（ロゴのリンク＋アカウント） |
| `Presentation/Front/Themes/*.css`（**7 枚すべて**） | 共有のジオメトリ（`.header-logo-link` / `.header-account` / `.header-signin` / `.header-signout` / `.header-avatar` / `.header-avatar-letter`）と、テーマごとの色（`--avatar-bg` / `--avatar-ink`） |
| `tools/test_front_header.sh`（新規） | 本チケットの smoke（**140 項目**） |

**`src/Tower`（C# タワー）には手を入れていない。** 指示書どおり、C# タワーへの書き起こしは
後続のコピーチケットに残す。

---

## 2. 閲覧者の状態はどのように運ばれたか

指示書は「描画文脈（`FrontRenderContext`）は閲覧者を持っていない — コントローラからレンダラへ
 引き渡せよ」と定めた。実装は次のとおり。

```
FrontController::handle()
  ├─ $user = $this->authentication->authenticate($this->credentialOf($request));   ← 既存の認証
  ├─ $projection = $this->projection->project($repository, $target, $authenticated);
  └─ $context = new FrontRenderContext($options, $consent, $path, true,
                    $user === null ? null : FrontViewer::of($user));      ← 今回足した 1 行
        └─ PlainHtmlRenderer::render() → $context->viewer → FrontHeader::account()
```

- **認証は既存のものをそのまま使う。** `FrontController::handle` は `$user =
  $this->authentication->authenticate($this->credentialOf($request))` で，既に閲覧者を知っている
  （`FrontUser`）。今回はそれを描画層へ**流すだけ**にした。認証そのものは変えていない。
- **新しい値は `FrontViewer` だけ。** 表示名（`FrontUser::$displayName`）とサインイン名
  （`FrontUser::$userId` の `:` 以降、例 `user:boss` → `boss`）を持つ。規則は持たない。
- **文脈は「袋」のままである。** `FrontRenderContext` の第 5 引数 `?FrontViewer $viewer`（既定
  `null`）。**レンダラは認証を一切しない**（`FrontController` と `LoginPageRenderer` だけが
  文脈を作る）。
- **ログインのページにもヘッダのアカウントを出す。** `FrontController::loginPageResponse()` は
  `loginPageResponse` の中で `authenticate($this->credentialOf($request))` を呼び、閲覧者を渡す。
  よって**サインイン済みの訪問者がログインページに到達しても**ヘッダは「サインアウト＋アバター」
  になる（匿名なら「サインイン」）。
- **_JSON 経路は無関係_**。JSON は HTML を描画する前に分岐するので、JSON 応答は閲覧者の状態に
  一切左右されない（§4 の 7 節で実測）。

### 2.1 アバターと将来のイメージ

フロントのアカウントにはまだイメージの項目がない（後続チケット＝ユーザプロファイル）。
指示書は「文字をヘッダの形を壊さずにイメージへ置き換えられるようにマークアップを組み立てよ」と
定めたので、次のように組んだ。

```html
<span class="header-avatar" data-avatar="viewer" aria-hidden="true">
<span class="header-avatar-letter">B</span>
</span>
```

- 円（`.header-avatar`）と文字（`.header-avatar-letter`）は**別の要素**である。将来のチケットは
  `.header-avatar-letter` の**中**を `<img>` に差し替えるだけで足りる。ヘッダ帯の形は変わらない。
- 文字は `FrontViewer::initial()` が決める。表示名が空ならサインイン名に落ちる。空文字でも空なら
  `''`（**空の円**）。
- **エスケープ**は、まわりのマークアップと同じ `htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE,
  'UTF-8')` である（`FrontHeader::escape()`）。表示名も文字も通る。

---

## 3. サインアウトの route（コードから読んだもの）

指示書は「`FrontController::handleLogout` を読め。実装している方式と path をそのまま使え。新しい
route を想像するな」と定めた。読んだとおりに書いた。

| 項目 | 実測 |
|---|---|
| **方式** | `GET`（`FrontController::handleLogout` — `if ($request->method !== 'GET')` は 405） |
| **path** | `/{repository}.mewmew/logout`（`FrontRoute` の予約セグメント `logout`） |
| **応答** | `302` で `/{repository}.mewmew` へ戻す（`HttpResponse::redirect('/' . $route->repositoryFullName(), …)`） |
| **付随** | `Set-Cookie: mewmew_front_session=; Path=/; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT; HttpOnly; SameSite=Lax`（`FrontSessionCookie::clear()`） |

- セグメント名的定数は `FrontController::LOGOUT_SEGMENT = 'logout'`、サインインは
  `FrontController::LOGIN_SEGMENT = 'login'`。ヘッダは**この 2 つの定数と同じ値**を
  `FrontHeader::LOGOUT_SEGMENT` / `FrontHeader::LOGIN_SEGMENT` として持つ（新 route ではない）。
- **サインインのリンク**は既存のログインページの route `/{repository}.mewmew/login`（指示書の
  指定どおり）。
- ヘッダのリンクの `href` は**絶対パス**であり、実測値は
  `/front.mewmew/logout` と `/front.mewmew/login` である（smoke の 5 節）。

---

## 4. 検証結果（すべて自測、2026-12-16）

### 4.1 全体

| 項目 | 結果 |
|---|---|
| `php -l`（変更した 6 ファイル） | **問題なし** |
| `php -l`（`src/TowerPhp` と `tools` の全 PHP ファイル） | **問題なし** |
| `tools/test_front_header.sh`（**本チケットの新規 smoke**） | **140/140 合格** |
| `tools/test_front_pages.sh`（既存） | **35/35 合格** |
| `tools/test_front_login.sh`（既存） | **24/24 合格** |
| `tools/test_front_theme.sh`（既存） | **106/106 合格** |
| `tools/test_front_levels.sh`（既存） | **63/63 合格** |
| 適合ハーネス `--self-test`（フィクスチャ版 **1.6.0**） | **362/362 合格** |
| 適合ハーネス `--verify-harness` | **合格**（参照タワーは全ケースを通し、9 つの注入欠陥はすべて検出） |
| 適合実行 **PHP タワー / 新規 DB** | **131/131 合格、0 失敗** |

**回帰は無いことを「変更前」の塔と突き合わせて確認した。** 本チケットの変更を `git stash` で
退避し、同一の新規 DB・同一のハーネス・同一の scope token で実行した結果、
**131/131 合格（失敗 0）で完全に一致**した（失敗集合も空）。

### 4.2 `tools/test_front_header.sh` の内訳（140 項目）

| 節 | 項目 | 内容 |
|---|---|---|
| 1. ロゴが家に戻る | 6 | トップとチケットの**両方**で、ロゴが `header-logo-link` の中に入り、その `href` が `/{repository}.mewmew` である |
| 2. 匿名の閲覧者 | 8 | 「Sign in」を持ち、「Sign out」を**持たず**、アバターを**持たない**（要素・文字とも） |
| 3. 認証済みの閲覧者 | 9 | 「Sign out」を持ち、アバターと**期待される先頭文字**（`B`）を持ち、「Sign in」を持たない |
| 4. ヘッダはどのページでも同じ | 40 | トップ／ドメイン／マイルストーン／チケット／ログインの **5 ページ × 匿名・認証済みの 2 通り**。匿名はサインインのみ、認証済みはサインアウト＋アバター＋文字 |
| 5. サインアウトの route | 5 | ヘッダのリンクの `href` が `/{repository}.mewmew/logout`／その route が **302** でトップへ／`Location` がトップ／セッション cookie を `Max-Age=0` で消す／サインインのリンクが `/{repository}.mewmew/login` |
| 6. ヘッダは要求の資格情報から描かれる | 3 | cookie 付きの要求はサインアウト、次の cookie なしの要求はサインイン（**古いヘッダの状態は復活しない**） |
| 7. JSON はヘッダに触れていない | 12 | 標的の level フィールド（匿名 `summary_open`／認証済み `full_open`）と標的の kind・milestone、**JSON のキーは 7 個のまま**（`complete,domains,items,milestones,repository,target,totals`）、JSON にヘッダの痕跡なし、閲覧者で items 数は変わらない |
| 8. 7 つのテーマがヘッダを持つ | 42 | **7 テーマ × 6 項目**（`.header-avatar` / `.header-account` / `.header-signin` / `.header-signout` / `--avatar-bg` / `--avatar-ink`）＋ **7 テーマ × 2 項目**（実際にページへアバターとサインアウトが届く） |

### 4.3 実測した値

| 観測 | 値 |
|---|---|
| ロゴのリンクの `href` | `/front.mewmew`（トップ・チケット・ドメイン・マイルストーン・ログインのすべて） |
| サインインのリンクの `href` | `/front.mewmew/login` |
| サインアウトのリンクの `href` | `/front.mewmew/logout` |
| 匿名のページ | `data-account="sign-in"` **のみ**。`header-avatar` は**どこにも出ない** |
| 認証済みのページ | `data-account="sign-out"` ＋ `<span class="header-avatar" data-avatar="viewer" aria-hidden="true"><span class="header-avatar-letter">B</span></span>` |
| アバターの文字 | **`B`**（表示名 `Boss` の先頭 1 文字） |
| JSON のキー | `complete,domains,items,milestones,repository,target,totals`（**変更なし**） |
| JSON の標的の段階 | 匿名 `summary_open`／認証済み `full_open`（**変更なし**） |
| サインアウトの route の応答 | `302` + `Location: /front.mewmew` + `Set-Cookie: mewmew_front_session=; … Max-Age=0` |

### 4.4 ヘッダのマークアップ（実物）

匿名（トップ）:

```html
<div class="header-main">
<div class="header-logo">
<a class="header-logo-link" data-logo="home" href="/front.mewmew"><img class="logo" src="/front.mewmew/assets/logo" alt="MeOwVERsE" width="720" height="252" loading="eager" decoding="async"></a>
</div>
<div class="header-text">
<h1 class="header-title">front.mewmew</h1>
<span class="badge badge-full">認証ビュー</span>
</div>
<div class="header-account">
<a class="header-signin" data-account="sign-in" aria-label="Sign in" href="/front.mewmew/login">サインイン</a>
</div>
</div>
```

認証済み（トップ）:

```html
<div class="header-account">
<a class="header-signout" data-account="sign-out" aria-label="Sign out" href="/front.mewmew/logout">サインアウト</a>
<span class="header-avatar" data-avatar="viewer" aria-hidden="true">
<span class="header-avatar-letter">B</span>
</span>
</div>
```

### 4.5 テーマの分け方（ジオメトリと色）

指示書は「ジオメトリ（丸・大きさ・揃え）は共有のフロントスタイルに、各テーマの色がアバターの
背景と文字の色を決める」と定めた。実装は次のとおり。

- **共有のジオメトリ**（7 テーマに**同じ**規則として入れた）:
  `.header-logo-link` / `.header-account`（`display:flex` + `margin-left:auto` で右端に寄せる）/
  `.header-signin` / `.header-signout` / `.header-avatar`（`width:2rem` `height:2rem`
  `border-radius:999px`）/ `.header-avatar-letter`。
- **各テーマの色**: `:root` に `--avatar-bg` と `--avatar-ink` の 2 変数を足し、
  `.header-avatar` が `background: var(--avatar-bg); color: var(--avatar-ink);` とする。

| テーマ | `--avatar-bg` | `--avatar-ink` |
|---|---|---|
| standard | `#b7791f` | `#fffdf9` |
| dark | `#d9a441` | `#16181d` |
| mono | `#000000` | `#ffffff` |
| bright | `#ff5a00` | `#ffffff` |
| happy | `#d94f8a` | `#ffffff` |
| tricolor | `#c1121f` | `#ffffff` |
| code | `#6cb6ff` | `#1e222b` |

**外部資源は 0**（画像・フォント・スクリプトなし）。**ヘッダの JavaScript は 0**。

---

## 5. 設計上の判断（指示書が定めていなかったところ）

1. **ヘッダのマークアップは `FrontHeader` に集めた。** `FrontLogo::markup()` はそのまま使い、
   新規の `FrontHeader` がそれを**リンクの中に**置いた。`PlainHtmlRenderer` と
   `LoginPageRenderer` の**両方**が同じ `FrontHeader` を使うので、**ヘッダの形はどのページでも
   同じ**になる。
2. **ヘッダの「形」を `FrontRenderContext` の `viewer` で表現した。** 指示書は「viewer を
   持った文脈」（a viewer value with display name / user name）と定めていたので、専用の値
   `FrontViewer` を 1 つ作った。文脈の値は「閲覧者」だけであり、`null` が匿名を意味する。
3. **ログインのページにもヘッダのアカウントを出した。** 指示書は「ログインのページは匿名の
   閲覧者のために描かれる。ヘッダは整合させよ（ログインがある／しないは除いて。閲覧者がサイン
   イン済みなら）」と定めたので、**資格情報から**描くようにした（`loginPageResponse` が
   `authenticate()` を呼ぶ）。匿名なら「サインイン」のみになり、サインイン済みなら
   「サインアウト＋アバター」になる。
4. **ラベルは日本語、アクセシブル名は英語。** フロントの UI は**すべて日本語**である
   （`サインイン` のボタン、`認証ビュー` のバッジなど）。指示書の検証は
   "an anonymous page contains \"Sign in\"" と**英語のリテラル**を要求していたので、
   **目に見えるラベルは日本語**（`サインイン` / `サインアウト`）に**加え**て、リンクの
   `aria-label` に**英語**（`Sign in` / `Sign out`）を置いた。したがって**指示書の文言どおり**
   ページに "Sign in" / "Sign out" が現れ、**かつ**フロントの言語も日本語のままである。
   smoke は**両方の文字列**を検証する。
5. **アバターは `aria-hidden="true"`。** アバターは装飾であり、名前を持つのは**リンクの側**である。
   ただし指示書は「閲覧者の円形アイコン」とだけ言っており、**アクセシビリティの命名は本チケット
   の範囲外**，故に `aria-hidden` で装飾として扱った（**boss の判断を仰ぐべき点**）。
6. **リポジトリのピッカー（`/login` の複数リポジトリ版）は無変更。** そのページは
   **リポジトリのページではない**（トップの住所もアカウントも無い）ので、ヘッダのリンクを張る
   意味が無い。指示書の「ヘッダはフロントの HTML ページのすべてに現れる（… および意味のある
   ところでのログインページ）」の**範囲外**と判断した。
7. **JSON は一切触っていない。** ヘッダは HTML の描画の中だけで作られる（JSON は分岐して
   先に返る）。適合フィクスチャの**版は 1.6.0 のまま**、**ファイルも 1 文字も変えていない**。
   指示書の「JSON の答えは適合契約である：まったく変えてはならない」に従った。

---

## 6. 未決事項・他塔への書き起こし

1. **C# タワー（`src/Tower`）は無変更。** 指示書の範囲どおり、C# タワーがヘッダを持つのは
   **後続のコピーチケット**（TOWER-7 での書き起こしと同じ形）である。C# 側への書き起こしに
   必要な情報は §1〜§3 に書いてある（`FrontHeader` のマークアップ、閲覧者の引き渡し、
   サインアウトの route）。C# の実装には**手を入れていない**。
2. **フロントのアカウントのイメージは未実装**（指示書のとおり、後続のユーザプロファイルの
   チケット）。**マークアップは差し替えられる形にしてある**（§2.1）。
3. **ヘッダの右端の並び**は `margin-left: auto` によるもので、狭い画面では `.header-main` の
   `flex-wrap: wrap` により**次の行に落ちる**。指示書は「ヘッダは全ての HTML ページに同じ形で
   現れる」と言っているが、**狭い画面での折り返し**は既存テーマのヘッダと同じ挙動である。

---

## 7. 付記：実装の写真（マッピング）

| 指示書の記述 | 実装の場所 |
|---|---|
| ロゴがトップページへ戻る | `FrontHeader::logo()` |
| 匿名の閲覧者に「サインイン」 | `FrontHeader::account()`（`$viewer === null` の分岐） |
| 認証済みの閲覧者に「サインアウト」 | `FrontHeader::account()`（`$viewer !== null` の分岐） |
| 円形のユーザーアイコン | `FrontHeader::avatar()` |
| 先頭 1 文字（表示名、なければユーザー名） | `FrontViewer::initial()` |
| 表示名 → サインイン名の写し | `FrontViewer::of()` / `FrontViewer::userNameOf()` |
| 閲覧者を文脈へ引き渡す | `FrontRenderContext::$viewer`（第 5 引数） |
| 認証済みの閲覧者を文脈へ渡す | `FrontController::handle()`（155 行目付近）/ `FrontController::loginPageResponse()` |
| ヘッダの描画（本文） | `PlainHtmlRenderer::header()` → `FrontHeader::logo()` + `FrontHeader::account()` |
| ヘッダの描画（ログインページ） | `LoginPageRenderer::headerBand()` → 同じ 2 つ |
| ジオメトリ（共有） | `Themes/*.css` の `.header-logo-link` / `.header-account` / `.header-signin` / `.header-signout` / `.header-avatar` / `.header-avatar-letter` |
| 色（各テーマ） | `Themes/*.css` の `:root` の `--avatar-bg` / `--avatar-ink` |
| サインアウトの route | `FrontController::handleLogout()`（`GET /{repository}.mewmew/logout`） |
| サインインの route | `FrontController::handleLogin()`（`GET|POST /{repository}.mewmew/login`） |
| エスケープ | `FrontHeader::escape()`（`htmlspecialchars` + `ENT_QUOTES` / `ENT_SUBSTITUTE`） |
| smoke | `tools/test_front_header.sh`（140 項目） |
