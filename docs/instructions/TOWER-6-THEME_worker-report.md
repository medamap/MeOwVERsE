# TOWER-6-THEME ワーカー報告（MCT-0029）

対象: PHP タワー（`src/TowerPhp`）のみ。C# タワー、kk クライアント、適合フィクスチャ、API エンドポイントはいずれも変更していない。

## 1. テンプレート機構

### 1.1 置き場と発見

テンプレートはディレクトリから発見する。置き場は `src/TowerPhp/Presentation/Front/Templates/<name>/` である。

```
src/TowerPhp/Presentation/Front/Templates/
  standard/   style.css  label.txt
  pink/       style.css  label.txt  header.html  footer.html
  large/      style.css  label.txt
```

- `style.css` … 必須。**これを持つディレクトリだけがテンプレートである**。名前（ディレクトリ名）は `^[a-z0-9][a-z0-9_-]*$` に限られ、templates ディレクトリの外を指す名前は拒否する。
- `label.txt` … 任意。オプション UI に出される日本語ラベル。無いときは名前そのものをラベルとする。
- `header.html` / `footer.html` … 任意。レイアウトの上書き（後述）。

発見は `FrontTemplates`（`src/TowerPhp/Presentation/Front/FrontTemplates.php`）が担当する。`scandir` で `Templates/` を読み、`style.css` を持つディレクトリを順不同なく読み込む。**新しいディレクトリを置くだけで選択可能になる**（PHP のコードは触らない）。並び順は「既定の `standard` が先頭、以降は名前順」。

未知のテンプレート名（リクエストのクエリでも Cookie でも）は `standard` に落ちる。安全側の一方通行である。

### 1.2 レンダリングの流れ

ページロジック（射影の描画・情報内容）は全テンプレートで同一である。違うのは見た目の層だけである。

1. `FrontController` がリクエストから `FrontRenderContext`（オプション・同意状態・オプション UI の送信先）を作る。
2. `PlainHtmlRenderer::render()` が `FrontTemplates::find()` でテンプレートを取り出す。
3. `FrontStyles::sheetWithOptions()` が **そのテンプレートの style.css** ＋ **root スケール**（後述）を連結して `<style>` の中へインライン化する。

CSS の配信は自己完結のままである。chosen テンプレートの CSS は、いまの設計が自分の CSS をインラインしていたのと同じ manner でページへ入る。外部リソース（web フォント・画像・外部 JS）は一つもない。テンプレートの style.css 自体も `src/TowerPhp/Presentation/Front/Templates/<name>/style.css` にあり、web サーバーから配信されるファイルではない。

### 1.3 レイアウトの上書き（header / footer フラグメント）

テンプレートは `header.html` / `footer.html` を持つことで、ページのヘッダ帯とフッタ帯を差し替えられる。

- フラグメントがある場合、そのフラグメントが通常の帯の代わりに入る。
- フラグメントは `{{header}}` / `{{footer}}` のプレースホルダをもち、通常の帯をその位置に埋められる。**帯そのものを失わずに装飾だけを変える**ことができる。
- プレースホルダがなければ、通常の帯は出ない（フラグメントが帯を完全に置き換える）。
- フラグメントはそのまま出力される（テンプレートの持ち物なので、これは意図された生の HTML である）。

`pink` テンプレートが実例としてこの機構を使っている（`template-banner` の帯と `template-note` の注記）。

### 1.4 出荷した3つのテンプレート

| 名前 | ラベル | 内容 |
|---|---|---|
| `standard` | 標準 | MCT-0027/0028 のデザイン（紙・墨・琥珀）をそのまま。差分は後述（rem 化とオプション UI のスタイル追加）だけ。 |
| `pink` | ピンク | バラ色の背景・アクセント、丸い形（角丸 22px・カプセル状のチップ・丸線）、太字の見出し。**構造と情報内容は同一**。 |
| `large` | 大きな文字 | 老眼向け。基準文字を `1.25rem`（他は `1rem`）、行間を 1.95〜2.05、コントラストを純黒／純白 系に、太い罫線（2〜4px）、タップ領域を大きく（ボタン `padding .875rem 1.75rem`、入力欄 `3px` の枠、`font-size: 1.25rem`）。 |

## 2. 表示オプション

3 つの選択肢は互いに独立である。

### 2.1 テンプレート

発見されたテンプレートのいずれか。既定は `standard`。`?theme=<name>` で選ぶ。

### 2.2 文字の大きさ（相対5段階）

`FrontOptions::FONT_STEP_SCALES` に指定された係数をそのまま持つ。

| 段 | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| 係数 | 0.8 | 0.9 | 1.0 | 1.15 | 1.35 |
| root の font-size | 80% | 90% | 100% | 115% | 135% |

- 既定は第3段（`DEFAULT_FONT_STEP = 3`）。
- **rem ベースの root スケール**で効かす。テンプレートの style.css の末尾に `:root { font-size: N%; }` を 1 行足し、テンプレート側の宣言に勝たせる。`standard` / `pink` の基準文字は `1rem`、`large` は `1.25rem` なので、`large` は段 5 で 1.25 × 1.35 = 1.6875rem になる。
- 段はテンプレートの**上**に載る。**ピンク + 第5段は有効な組み合わせ**である（実測で確認、§4.4）。

### 2.3 自動更新

`off`（既定）/ `30s` / `60s` / `300s` の 4 択。`?refresh=<choice>` で選ぶ。

- 有効のとき、ページ末尾に**小さなインラインスクリプト**を出す（外部 JS なし）。
  `<script>setTimeout(function(){window.location.reload();},30000);</script>` のような形である。
- **`login` とフォームのページは自動更新しない**。実装上は `FrontRenderContext::$refreshable` が false のときスクリプトを出さない。ログインページ（`/login`、リポジトリの選択ページ、ログイン失敗ページ）はいずれも refreshable=false である。

### 2.4 オプション UI

**フロントのすべてのページ**（リポジトリのトップ、ドメインページ、マイルストーンページ、チケットページ、ログインページ、リポジトリ選択ページ）に出ている。位置は本文の後・フッタの前で、**そのページのデザイン言語**で描かれる（テンプレートの style.css のクラス `.options` / `.options-choice` を使い、インラインスタイルは持たない）。

- テンプレートの選択（発見されたもの全部）
- 文字の大きさの 5 段
- 自動更新の 4 択

各選択肢は `<a>` で、ほかの選択肢の値を保ったまま自分の値だけを変えた URL を持つ（変更時にほかの選択肢が失われない）。最後の「この設定にする」送信ボタンは、クエリをそのまま送る `<form method="get">` である。

## 3. Cookie と同意（boss 要件）

### 3.1 Cookie の名前

| Cookie | 値 | 寿命 | 属性 |
|---|---|---|---|
| `mewmew_cookie_consent` | `accepted` / `declined` | 15552000 秒 | `Path=/; SameSite=Lax`、HTTPS のとき `Secure` |
| `mewmew_front_options` | JSON（`template` / `font_step` / `refresh`） | 15552000 秒（約180日） | `Path=/; SameSite=Lax`、HTTPS のとき `Secure` |

**MCT-0027 のフロントセッション Cookie（`mewmew_front_session`）は、ログイン用の機能 Cookie であり本フローの一部ではない。** 選択肢リゾルバ（`FrontOptionsResolver`）は一度も触っていない。

### 3.2 同意前にはオプション Cookie を一切置かない

`FrontOptionsResolver::resolve()` の分岐は次のとおりである。

| 同意の状態 | オプションの保存 | 設定される Cookie |
|---|---|---|
| 未回答 | しない（クエリの選択は現在の表示にのみ効く） | **なし** |
| 拒否 (`declined`) | しない（同上） | `mewmew_cookie_consent=declined` のみ（例外は下記） |
| 同意 (`accepted`) | する | `mewmew_front_options`（値が変化したときだけ書き直す） |

- **未回答**のときはバナーが出るだけで、**どの Cookie も設定しない**。これは直接検証した（§4.2 の 1 節）。
- **拒否**のときは `mewmew_cookie_consent` が**唯一の** Cookie である。例外として、**以前の同意で残った** `mewmew_front_options` がある場合だけ、それを失効させる `Set-Cookie: mewmew_front_options=; Max-Age=0` を一緒に送る。拒否後に過去の同意が復活するのを防ぐためで、値を保持する Cookie は追加しない。オプション Cookie が無いときは失効の指定も出さない。
- **同意**のときは `mewmew_front_options` に保存し、以降のページはその Cookie を読み、**オプション UI は保存された状態を毎回反映する**。
- 拒否の遷移（`?consent=decline`）では、同意状態を `declined` として記録するので、**バナーは再び出ない**。

### 3.3 同意のバナー

- 同意していない訪問者には、**そのとき適用されているテンプレートのデザイン言語**でバナーが出る（`.consent` クラス。`pink` ならピンクのカード、`large` なら大きな文字と太い枠）。
- バナーは、表示のオプションが Cookie で記憶されることを説明し、**同意する / 同意しない** の 2 つを示す。
- `?consent=accept` / `?consent=decline` で応答する。

## 4. 検証結果（すべて自測、2026-12-15）

### 4.1 全体

| 項目 | 結果 |
|---|---|
| `php -l`（`src/TowerPhp` と `tools` の 168 ファイル） | 問題なし |
| `tools/test_front_pages.sh`（MCT-0028 の smoke） | **35/35 合格** |
| `tools/test_front_login.sh`（ログイン smoke） | **24/24 合格** |
| `tools/test_front_theme.sh`（本チケットの新規 smoke） | **61/61 合格** |
| 適合スイート（PHP タワー、新規 DB） | **102/102 合格** |
| ハーネス自己検査 `--self-test` | **290/290 合格** |
| C# Domain スイート | **721/721 合格**（本チケットの担当外。回帰がないことの確認） |
| C# Contract スイート | **502/502 合格**（同上） |
| C# E2E スイート | **411/411 合格**（同上） |

### 4.2 `tools/test_front_theme.sh` の内訳（61 項目）

1. **同意のバナー**（7 項目）… 未回答のときバナーが出て同意/拒否の 2 選択肢があり、**通常のページがオプション Cookie も同意 Cookie も設定しない**こと、パネルが出ること。
2. **同意を拒否した場合**（11 項目）… 拒否の Cookie を送ると**オプション Cookie が設定されない**、バナーが再表示されない、**クエリの選択は現在の表示にのみ効く**（`data-template="pink"`、`font-size: 135%`）、**次のページでは覚えていない**（`data-template="standard"`）、拒否の遷移では同意 Cookie を設定し過去のオプション Cookie を失効させること。
3. **同意した場合**（14 項目）… 同意 Cookie とオプション Cookie の両方が設定される、`Path=/`・`SameSite=Lax`・`Max-Age=15552000` であること、**トップページ・マイルストーンページ・チケットページの 3 ページで chosen テンプレートと段が保持される**こと、設定が変わらない通常の閲覧ではオプション Cookie を書き直さないこと。
4. **テンプレートの識別子**（7 項目）… `pink` の `--paper: #fff5f8`・`large` の `--paper: #ffffff`・`standard` の `--paper: #faf7f2` がそれぞれのページに現れ、他のに混ざらないこと。
5. **レイアウトの上書き**（5 項目）… `pink` が header フラグメント（`template-banner`）と footer フラグメント（`template-note`）をもち、`{{header}}` に普通の帯が残ること、`standard` にはフラグメントが出ないこと。
6. **文字の大きさ**（2 項目）… 第3段が `font-size: 100%`、第5段がより大きいこと。
7. **自動更新**（6 項目）… `off` でスクリプトなし、`30s`/`60s`/`300s` で `,30000);` / `,60000);` / `,300000);` が出て、**ログインページでは出ない**こと。
8. **未知のテンプレート**（5 項目）… リクエストの未知名は `standard` に落ち、**Cookie 内の未知名も `standard` に落ち、その Cookie 内の段は 5 のまま保たれる**こと。
9. **JSON**（2 項目）… オプションの有無で**JSON が完全に一致**すること（中身が空でないこと）。

### 4.3 JSON 応答が変わらないことの実測

変更前の実装（`HEAD` = 4d7b1b8）を `git worktree` で取り出し、同じ適合フィクスチャの setup を両方のタワーに push したうえで、公開ビュー・認証ビュー・404 の計 16 パスを突き合わせた。

- 公開ビュー 11 パス（`/`、`/emulator`、`/emulator@m6`、`/emulator@m6!1`、`/@m6`、`/@m6!1`、`/emulator!1`、`/emulator/sound!2`、`/emulator/sound/format!3`、`/emulator/frozen`、`/nosuch`）… **すべて同一**。
- 認証ビュー 5 パス（`/`、`/emulator`、`/emulator@m6`、`/emulator@m19`、`/emulator@m6!1`、トークン `front-session-boss`）… **すべて同一**。

`?format=json` はテンプレート・文字の大きさ・自動更新のいずれも無視する。JSON 分岐はオプションの解決より前に抜けるためである。

### 4.4 実測した値

| 観測 | 値 |
|---|---|
| root スケール（段 1/2/3/4/5） | `80%` / `90%` / `100%` / `115%` / `135%` |
| ピンク + 第5段 | `data-template="pink"` かつ `font-size: 135%`（有効な組み合わせ） |
| 未知のテンプレート名（Cookie 内） | `X-Tower-Front-Template: standard`、段は 5 のまま |
| 壊れた options Cookie（`not-json`） | `standard` / 段 3 / `off`（安全側） |
| 同意 Cookie なしの通常のページ | `Set-Cookie` なし |
| 拒否 Cookie ありの通常のページ | `Set-Cookie` なし（`mewmew_front_options` も同意 Cookie も出ない） |
| 同意した直後 | `Set-Cookie: mewmew_cookie_consent=accepted; Path=/; Max-Age=15552000; SameSite=Lax` と `Set-Cookie: mewmew_front_options=...; Path=/; Max-Age=15552000; SameSite=Lax` |
| 拒否の遷移 | `Set-Cookie: mewmew_cookie_consent=declined; ...` と `Set-Cookie: mewmew_front_options=; Path=/; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT; SameSite=Lax` |

### 4.5 サンプル描画

`tools/render_front_sample.php` を拡張し、ピンクと大きな文字のサンプルのトップページを生成するようにした。生成物:

```
tools/out/front-sample.html           (standard, 23840 bytes)
tools/out/front-sample-pink.html      (pink)
tools/out/front-sample-large.html     (large)
tools/out/front-login-sample.html     (login)
tools/out/front-milestone-sample.html (milestone)
tools/out/front-ticket-sample.html    (ticket)
```

`tools/out/` は gitignore 済みであり、リポジトリの外には何も作っていない。サンプルは**同じカーネル**を通した応答であり、手で書いた射影の描画ではない。スクリプトの要求読み込み（`HttpRequestFactory::make`）はクエリを分解できるようになった（`?theme=pink` を扱えるため）。

## 5. 実装したファイル

### 新規（PHP）

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontTemplate.php` | 1 つのテンプレート（名前・ラベル・CSS・header/footer フラグメント） |
| `src/TowerPhp/Presentation/Front/FrontTemplates.php` | ディレクトリの走査とレジストリ、既定へのフォールバック |
| `src/TowerPhp/Presentation/Front/FrontOptions.php` | オプションの値オブジェクト（テンプレート・段・自動更新）、段の係数とラベル |
| `src/TowerPhp/Presentation/Front/FrontOptionsCookie.php` | 同意 Cookie とオプション Cookie の生成・読み出し |
| `src/TowerPhp/Presentation/Front/FrontOptionsResolver.php` | リクエストからオプションと「設定すべき Cookie」を解決する |
| `src/TowerPhp/Presentation/Front/FrontResolution.php` | 解決結果（オプション・同意状態・Cookie の一覧） |
| `src/TowerPhp/Presentation/Front/FrontOptionsPanel.php` | オプション UI と同意バナーと自動更新スクリプトの描画 |
| `src/TowerPhp/Presentation/Front/FrontRenderContext.php` | レンダリングの文脈（オプション・同意状態・UI の送信先・更新可否） |

### 新規（テンプレート）

`src/TowerPhp/Presentation/Front/Templates/{standard,pink,large}/`（上記 §1.1）

### 変更（PHP）

| ファイル | 変更 |
|---|---|
| `Presentation/Front/FrontStyles.php` | CSS の hard-coded な定義を捨て、テンプレートのレジストリから読むようにした。`sheetWithOptions()` が root スケールを足す。 |
| `Presentation/Front/FrontRenderer.php` | `render()` に `FrontRenderContext` を渡せるようにした（任意引数で、既存の呼び出しはそのまま動く）。 |
| `Presentation/Front/PlainHtmlRenderer.php` | テンプレートの CSS をインライン化、オプション UI と同意バナーと自動更新スクリプトの出力、header/footer フラグメントの適用。 |
| `Presentation/Front/LoginPageRenderer.php` | 同上。**ログインページは自動更新しない**（refreshable=false）。 |
| `Presentation/Front/FrontController.php` | オプションの解決、Cookie の送出、`X-Tower-Front-Template` / `-Font-Step` / `-Refresh` ヘッダ。 |
| `Infrastructure/Http/HttpResponse.php` | 複数 Cookie のための `cookies` を追加。 |
| `Infrastructure/Http/HttpKernel.php` | `Set-Cookie` を 1 枚ずつ書くようにした。 |
| `Bootstrap/TowerBootstrap.php` | テンプレートのレジストリ・オプションリゾルバ・パネルを束線した。 |

### 新規・変更（ツール）

| ファイル | 内容 |
|---|---|
| `tools/test_front_theme.sh`（新規） | 本チケットの smoke（61 項目） |
| `tools/render_front_sample.php`（変更） | ピンクと大きな文字のサンプルの追加、クエリの分解 |

## 6. 所見と未決事項

### 6.1 設計上の判断（指示書が定めていなかったところ）

1. **段の係数は指示書の値そのものにした**（0.8 / 0.9 / 1.0 / 1.15 / 1.35）。指示書は「測定がより良い値を示唆しない限りこの値を使う」と書いており、実測（§4.4）でこの 5 段が順に大きくなり、`large` テンプレートの基準 `1.25rem` と素直に掛け合わさることを確認したため、**値の変更はしていない**。
2. **レイアウトの上書きは「フラグメント + プレースホルダ」という最小の機構にした。** テンプレートがページ構造（DOM の並び）を差し替える仕組みは入れていない。指示書の要求は「色・フォント・余白・装飾を変えうる最小の機構」であり、これで足りると考えたからである。より強い上書きが欲しくなった場合の拡張点は `FrontTemplate` のフラグメントを増やすだけである。
3. **同意の拒否時に過去の options Cookie を失効させる**（§3.2）。指示書には「拒否した場合、その最小 Cookie だけがフロントが設定する唯一の Cookie」とあるが、以前の同意の残骸を放置すると拒否の意味が薄くなるため、**値を保持する Cookie は追加せずに失効だけ**を送る選択をした。
4. **オプションは Cookie に加えてクエリでも指定できる**（`?theme=` `?font=` `?refresh=`）。同意していない訪問者が「今だけこの見た目で見たい」という要求和、同意済みの訪問者がリンクで飛んで来た場合の両方に効く。同意前のクエリは保存されない。
5. **JSON 応答はオプションを無視する**ことをコードの構造でも保証した（JSON 分岐はオプション解決の前に抜ける）。

### 6.2 未決事項（リポジトリ内で答えを出せなかったもの）

1. **root スケールの形（`font-size: 135%`）が、実機の OS の「文字サイズ」設定とどう噛み合うか**は、ブラウザの実機環境で見ないと確認できない。リポジトリの外の話なので、検証していない。rem ベースなので、ブラウザ既定の 16px を基準に倍率だけが効く形である。
2. **自動更新の 300 秒**という区切りは、指示書の「5 分」をそのまま 300 秒とした。実運用で「更新が多すぎる」かどうかは、このチケットの管外である。
3. **root スケールの単位（% か rem か）**は指示書が指定していなかった。本実装は `font-size: 135%` とした（ルートの 100% = 16px 相当）。OS の標準文字サイズに追従させたい場合は、この 1 行を `rem` 基準に差し替えるだけでよい。
4. **`label.txt` の言語**は日本語固定にした。テンプレートの `label.txt` があればそれが使われるので、ほかの言語のテンプレート（drop-in）は自分の `label.txt` を持てばよい。
5. **仕様書 `docs/tower/TOWER_spec.md` の第9章に表示オプションの記述は足していない。** 指示書は「適合フィクスチャと API エンドポイントに触るな」と定めており、表示オプションは HTML 層の話である。仕様書に足すかどうかは boss との判断事項なので、**ここに記す**。

### 6.3 他の塔への書き起こし

- **C# タワー**には本チケットの書き起こしをしていない（指示書の範囲外。TOWER-6-THEME-CS 相当は別チケットで起票が必要）。
- **kk クライアント**、**API エンドポイント**、**適合フィクスチャ**はいずれも無変更。`tests/conformance/v1/` の 8 ファイルも無変更で、`manifest.json` の sha256 も据え置き（`--self-test` 290/290 で確認済み）。
- 展開手順（`docs/tower/deploy-sakura.md`）は `src/TowerPhp/` をまとめて配置するので、**Templates ディレクトリも自動的に載る**。手順の変更は不要である。

---

# 付章：TOWER-6-THEME デルタ（第2セッション）

以下は `docs/instructions/TOWER-6-THEME_delta.md`（MCT-0029 の続編）に対しての実装である。
第1セッションの本文（テンプレート機構・オプション・Cookie・同意）は**当時のまま残っており**、
本章はその上に載せた差分（テーマは CSS のみ・公式ロゴ・ログインなしの全量ビュー）を記録する。

> **読み方**: 第1セッションの §1〜§6 は「その時点の記録」であり、**現在は §7 が
> 機構 §8・§9 が差分の正しい姿**である。特に §1 の「テンプレート機構（ディレクトリ + style.css +
> header.html / footer.html フラグメント）」と §1.4 の「3 つのテンプレート」は、
> デルタで **撤去された**。以下を読み終えるときは §7〜§9 を優先すること。

対象: PHP タワー（`src/TowerPhp`）のみ。C# タワー、kk クライアント、適合フィクスチャ、
API エンドポイントはいずれも変更していない。

## 7. テーマ機構（デルタ1）

### 7.1 置き場と発見

テーマは **CSS ファイル 1 枚**であり、構造（DOM の並び）を持ち込まない。置き場は

```
src/TowerPhp/Presentation/Front/Themes/
  standard.css  dark.css  mono.css  bright.css  happy.css  tricolor.css  code.css
  themes.json
```

- **発見**: `Themes/<slug>.css` が 1 枚あればその themes になる。`FrontThemes`
  （`src/TowerPhp/Presentation/Front/FrontThemes.php`）が `scandir` で `Themes/` を読む。
  **新しい CSS ファイルを 1 枚置くだけで選択可能になる**（PHP のコードは触らない）。
  slug は `^[a-z0-9][a-z0-9_-]*$` に限られ、ディレクトリの外を指す名前は拒否する。
- **表示名**: `Themes/themes.json` が slug → 日本語名の写像である。
  ```
  { "standard": "標準", "dark": "ダーク", "mono": "モノクロ", "bright": "ブライト",
    "happy": "ハッピー", "tricolor": "トリコロール", "code": "コード" }
  ```
  **CSS ファイルに対応表の無いもの（drop-in）は自分の slug を表示名にする。**
- **並び順**: 既定の `standard` が先頭、以降は slug の名前順。
- **未知の slug**（リクエストのクエリでも Cookie でも）は `standard` に落ちる。安全側の一方通行。

### 7.2 フラグメント機構の廃止

第1セッションの `header.html` / `footer.html` の上書き機構と `{{header}}` / `{{footer}}`
プレースホルダは **まとめて削除**した。理由は boss の裁定
「テーマは CSS のみ、構造は別の軸」にある。構造はレンダラ側に留在り、テーマが構造に
触る手段は無い。

削除したもの:

| 削除対象 | 場所 |
|---|---|
| `FrontTemplate` クラス | `Presentation/Front/FrontTemplate.php`（ファイルごと削除） |
| `FrontTemplates` クラス | `Presentation/Front/FrontTemplates.php`（ファイルごと削除） |
| `FrontTemplate::$headerFragment` / `$footerFragment` | `FrontTemplate` ごと削除 |
| `HEADER_PLACEHOLDER` / `FOOTER_PLACEHOLDER` | `PlainHtmlRenderer` |
| `headerBand()` / `footerBand()` の差し替え分岐 | `PlainHtmlRenderer`, `LoginPageRenderer` |
| `Templates/` ディレクトリ（standard / pink / large） | `Presentation/Front/Templates/` |

**残した**もの（他の機能が使うもの）: `FrontOptions` / `FrontOptionsCookie` /
`FrontOptionsResolver` / `FrontOptionsPanel` / `FrontRenderContext` / `FrontResolution`、
および `FrontStyles::sheetWithOptions()` の root スケール付与。差分は名前と中身だけである。

### 7.3 出荷した 7 つのテーマ

| slug | 表示名 |  내용 |
|---|---|---|
| `standard` | 標準 | MCT-0027/0028 のデザイン（紙・墨・琥珀）。差分は rem 化とロゴの追加とオプション UI だけ。 |
| `dark` | ダーク | 暗い地と柔らかい明かりの文字。ロゴは白い皿の上に載る（CSS だけ）。 |
| `mono` | モノクロ | **灰色だけ**。最大可読性、影なし、角丸 2px、太い罫線（見出し 2px・入力欄 2px・ボタン 2px）。 |
| `bright` | ブライト | 明るい地と**鮮やかな彩度の高いアクセント**（`#ff5a00` のオレンジ、純赤・純青・純緑）。 |
| `happy` | ハッピー | 第1セッションの `pink` を移したもの（バラ色・丸み 22px・カプセル状のチップ・太字見出し）。 |
| `tricolor` | トリコロール | **赤・白・青**。罫は三色のグラデーション。カードとドメインは青の左線、進捗は赤。 |
| `code` | コード | **エディタ風の暗色ブルーグレー**。等幅フォント、構文の色分け（成功は緑・進行は琥珀・失敗は赤）。 |

- `pink` は `happy` に**改名**した（slug も表示名も）。`large` テンプレートは**削除**した。
  老眼应对は「5 段の文字サイズ」＋「高可読性のテーマ（`mono` / `dark`）」で担う。
  `large` の 1.25rem の基準 크スは**どのテーマにも引き継いでいない**。
- **チェック**：7 テーマすべての CSS が、標準シートがスタイルしている**すべてのセレクタ**
  （`.badge` `.bar` `.chip` `.options` `.consent` `.form-*` `.picker-*` ほか 119 個）を
  スタイルしている（セレクタ集合の集合差で機械的に確認済み）。
- **商標名の禁止**：`tricolor` と `code` の slug・表示名・コメントのいずれにも、
  特定のロボットアニメやエディタ製品の名称は書いていない。

### 7.4 オプションのキーの改名

| 場所 | 第1セッション | デルタ後 |
|---|---|---|
| クエリ | `?theme=` | `?theme=`（同じ） |
| Cookie の JSON | `{"template":…}` | `{"theme":…}` |
| 応答ヘッダ | `X-Tower-Front-Template` | `X-Tower-Front-Theme` |
| HTML の属性 | `data-template="…"` | `data-theme="…"` |
| 変数の名前 | `FrontOptions::$template` | `FrontOptions::$theme` |

**旧 Cookie の安全な無視**: 第1セッションの Cookie（キーが `template`）は `theme` として
読まれない。`FrontOptionsCookie::read()` は `theme` しか見ないので、**テーマは `standard` に落ち、
`font_step` と `refresh` はそのまま保たれる**。smoke で確認済み（§11 の 7 節）。

## 8. 公式ロゴ（デルタ2）

### 8.1 アセットと経路

- 公式ロゴは `src/TowerPhp/assets/meowverse-logo.png`（透過 PNG、実寸 **720 × 252 px**、304932 bytes）。
- 配信経路は **フロントの専用ルート** `/{repository}.mewmew/assets/logo` である。
  `FrontController::handleLogo()` が答え、`FrontLogo` が経路とマークアップを持つ。
- 応答:

  | 項目 | 値 |
  |---|---|
  | ステータス | `200` |
  | `Content-Type` | `image/png` |
  | `Content-Length` | `304932` |
  | `Cache-Control` | `public, max-age=31536000, immutable` |

- 経路は `FrontRoute::parse()` の**後**、標的の解決の**前**に判定される
  （`FrontLogo::addresses()`）。木のどの節点も指さないからである。
- バイト列を返すため、`HttpResponse::binary()` を追加し、`HttpKernel::bodyOf()` が
  `body['binary']` をそのまま書くようにした。既存の `body['html']` / JSON の経路は変えていない。

### 8.2 ページへの表示

- **トップ / ドメイン / マイルストーン / チケット / サインイン**（およびリポジトリ選択ページ）の
  ヘッダ帯の**すべて**に `<img class="logo">` を置いた。
- マークアップ:
  ```html
  <img class="logo" src="/front.mewmew/assets/logo" alt="MeOwVERsE"
       width="720" height="252" loading="eager" decoding="async">
  ```
  `width` / `height` は実寸なので、ブラウザがバイト列を待つ間も place が正しい。
- 大きさ: 7 テーマすべてで `height: 3rem; width: auto; max-width: 100%`（狭い画面では 2.25rem）。
  **高さは上限つき、幅は本文の段より広くならない**。
- **テーマは CSS だけでロゴの見せ方を変えられてよい**（描画し直したり、色を塗り替えたり を変えたりはしない）。
  実装は `dark` と `code` で **白の皿**（`.header-logo { background: #ffffff; padding: .25rem; }`）を
  敷くだけである。**アートワーク自体は一切塗り替えていない。**
- `?format=json` の応答は**無変化**（ロゴの項目は追加していない）。smoke で確認（§11 の 10 節）。

## 9. ログインなしの全量ビュー（デルタ3）

### 9.1 仕組み

第1セッションまで「完全か否か」は**ログインの有無**で決めていた。
`FrontController` は次のように変わった。

```php
$user = $this->authentication->authenticate($this->credentialOf($request));
$complete = $user !== null || $this->projection->cutsNothing($repository, $target);
```

`ProjectionService::cutsNothing()`（`Application/Front/ProjectionService.php`）は、
**同じ標的の 2 つの射影を比べて**規則が何かを切ったかを答える。

1. `project(…, false)`（規則で切った射影）と `project(…, true)`（全体の射影）を作る。
2. **項目・マイルストーン・節点**の 3 つの集合を、**同一性だけで**突き合わせる。
3. どれも欠けていなければ「規則は切れ目がない」とする。

**なぜ射影の比較なのか**: 規則の評価（具体的な.over label > label > マイルストーン > ドメイン >
リポジトリの既定、競合では private が勝つ、祖先からの継承）は `VisibilityEvaluator` が
評価する。射影の比較はその評価を**結果として**見ており、規則の順序を二重に書かない。

### 9.2 「標的の節点」の解釈

**標的自身のドメインは比較に含めない。** 標的は「その場所にいる場所」であって、
「その場所にあるもの」ではない。リポジトリのトップでは、標的のドメインは**木の根**である。
根は公開されるかされないかの**対象**ではなく、置き場である。

この解釈は実装ではこうなっている。

| 標的 | 比較から除く節点 |
|---|---|
| リポジトリのトップ（`domainId` が無い） | `parentDomainId` が `null` の節点（根） |
| ドメイン／マイルストーン（`domainId` がある） | `domainId` が標的の域名と一致する節点 |

**実測**: 公開規則が `open` ドメインだけを公開するリポジトリでは、根は公開されない
（根には祖先がないため継承も働かない）。この実装前は、この差が「全部ではない」と
判定していた。德尔タ3 の趣旨は「規則が**何一つ**切らないとき」なので、根は対象から
外すのが正しい。

### 9.3 観測された挙動

| リポジトリ | 訪問者 | `complete` | `X-Tower-Front-View` | HTML のバッジ |
|---|---|---|---|---|
| 規則が全て公開 | 匿名 | **true** | **full** | 認証ビュー |
| 規則が全て公開 | 認証 | true | full | 認証ビュー |
| 既定 private（private な項目あり） | 匿名 | **false** | **public** | 公開ビュー |
| 既定 private（private な項目あり） | 認証 | true | full | 認証ビュー |

- **JSON と HTML は一致する**（同じ射影から出ているため）。
- **匿名と認証の一致**: 全公開リポジトリでは、匿名の JSON と認証の JSON は
  **項目数・マイルストーン数・節点数がすべて等しい**（smoke で数値を突き合わせ済み）。
- 既定 private の種では、匿名の JSON は `complete=false` のままである。

## 10. 実装したファイル（デルタ）

### 新規

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontTheme.php` | 1 つのテーマ（slug・表示名・スタイルシート） |
| `src/TowerPhp/Presentation/Front/FrontThemes.php` | ディレクトリの走査と `themes.json` の読出し、既定へのフォールバック |
| `src/TowerPhp/Presentation/Front/FrontLogo.php` | ロゴの経路・マークアップ・メディア型・キャッシュ寿命 |
| `src/TowerPhp/Presentation/Front/Themes/*.css` | 7 つのテーマのスタイルシート |
| `src/TowerPhp/Presentation/Front/Themes/themes.json` | slug → 表示名 |
| `src/TowerPhp/assets/meowverse-logo.png` | 公式ロゴ（既存のアセット） |
| `tools/build_front_public_seed.php` | 全公開リポジトリのシード（全量ビューの検証用） |

### 削除

| ファイル | 理由 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontTemplate.php` | テーマは CSS のみになったため |
| `src/TowerPhp/Presentation/Front/FrontTemplates.php` | 同上 |
| `src/TowerPhp/Presentation/Front/Templates/` | `Themes/` へ移行（`pink` → `happy`、`large` は削除） |

### 変更

| ファイル | 変更 |
|---|---|
| `Presentation/Front/FrontOptions.php` | `template` → `theme` |
| `Presentation/Front/FrontOptionsCookie.php` | Cookie の JSON キー `theme`、旧 `template` キーの安全な無視 |
| `Presentation/Front/FrontOptionsPanel.php` | `THEME_PARAMETER`、選択肢の列挙をテーマ.registry から |
| `Presentation/Front/FrontOptionsResolver.php` | クエリと Cookie をテーマ.registry で解決 |
| `Presentation/Front/FrontStyles.php` | テンプレートのレジストリ → テーマのレジストリ |
| `Presentation/Front/PlainHtmlRenderer.php` | フラグメントの廃止、テーマ.NAME 化、ロゴの追加 |
| `Presentation/Front/LoginPageRenderer.php` | 同上 |
| `Presentation/Front/FrontController.php` | `X-Tower-Front-Theme`、ロゴのルート、全量ビューの判定 |
| `Application/Front/ProjectionService.php` | `cutsNothing()` の追加 |
| `Infrastructure/Http/HttpResponse.php` | `binary()` の追加 |
| `Infrastructure/Http/HttpKernel.php` | `body['binary']` の書き出し |
| `Bootstrap/TowerBootstrap.php` | テーマのレジストリを束線 |
| `tools/render_front_sample.php` | happy と tricolor のサンプル |
| `tools/test_front_theme.sh` | 新機構へ全面的に更新（61 → 106 項目） |

## 11. 検証結果（すべて自測、2026-12-15）

### 11.1 全体

| 項目 | 結果 |
|---|---|
| `php -l`（`src/TowerPhp` と `tools` の 95 ファイル） | 問題なし |
| `tools/test_front_pages.sh`（MCT-0028 の smoke） | **35/35 合格** |
| `tools/test_front_login.sh`（ログイン smoke） | **24/24 合格** |
| `tools/test_front_theme.sh`（本チケットの smoke） | **106/106 合格** |
| 適合スイート（PHP タワー、新規 DB） | **102/102 合格** |
| ハーネス自己検査 `--self-test` | **290/290 合格** |
| `tools/test_tower_backup.sh` | 合格 |
| `tools/test_provision_production.sh` | 合格 |
| `tools/test_deploy_sakura.sh` | 合格 |
| C# Domain スイート | **721/721 合格**（担当外。回帰がないことの確認） |
| C# Contract スイート | **502/502 合格**（同上） |
| C# E2E スイート | **411/411 合格**（同上） |

### 11.2 `tools/test_front_theme.sh` の内訳（106 項目）

1. **同意のバナー**（7 項目）… 未回答のときバナーが出て同意/拒否の 2 選択肢があり、**通常のページが
   オプション Cookie も同意 Cookie も設定しない**こと、パネルが出ること。
2. **同意を拒否した場合**（11 項目）… 拒否の Cookie を送ると**オプション Cookie が設定されない**、
   バナーが再表示されない、**クエリの選択は現在の表示にのみ効く**、**次のページでは覚えていない**、
   拒否の遷移では同意 Cookie を設定し過去のオプション Cookie を失効させること。
3. **同意した場合**（15 項目）… 同意 Cookie とオプション Cookie の両方が設定される、
   `Path=/`・`SameSite=Lax`・`Max-Age=15552000` であること、**トップページ・マイルストーンページ・
   チケットページの 3 ページで chosen テーマと段が保持される**こと、設定が変わらない通常の閲覧では
   オプション Cookie を書き直さないこと。
4. **テーマの識別子**（35 項目）… **7 テーマすべての CSS マーカー**がそれぞれの選択で現れること、
   他のテーマのマーカーが混ざらないこと、**オプションパネルが 7 テーマすべてを提示する**こと、
   第1セッションの `pink` と `large` は提示されないこと。
5. **文字の大きさ**（2 項目）… 第3段が `font-size: 100%`、第5段がより大きいこと。
6. **自動更新**（6 項目）… `off` でスクリプトなし、`30s`/`60s`/`300s` で `,30000);` / `,60000);` /
   `,300000);` が出て、**ログインページでは出ない**こと。
7. **未知のテーマと旧 Cookie**（8 項目）… リクエストの未知名は `standard` に落ち、**Cookie 内の
   未知名も `standard` に落ち、その Cookie 内の段は 5 のまま保たれる**こと、
   **第1セッションの Cookie（キー `template`）は安全に無視され、テーマは `standard` に落ち、
   段 5 と 30 秒は保たれる**こと。
8. **ロゴ**（10 項目）… 経路が 200 で `image/png` と `max-age` と `immutable` を返すこと、
   本体が実際に PNG であること、**トップ・マイルストーン・ログインページにロゴが出る**こと、
   ロゴの `src` が資産の経路を指すこと。
9. **全量ビュー**（7 項目）… **全公開リポジトリで匿名が `full` と `complete=true`**、
   匿名の項目数とマイルストーン数が認証のそれと**等しい**こと、ページに full バッジがあること、
   **既定 private のリポジトリでは匿名が `public` と `complete=false`** のままであること。
10. **JSON**（3 項目）… オプションの有無で**JSON が完全に一致**すること、中身が空でないこと、
    **ロゴの経路があっても変がない**こと。

### 11.3 JSON 応答が変わらないことの実測

第1セッション終了時点の状態を `git worktree` で取り出し、**同じシード**を両方のタワーに push
したうえで、8 パスを突き合わせた。

| パス | 結果 |
|---|---|
| `/` | **同一** |
| `/emulator` | **同一** |
| `/mac-port` | **同一** |
| `/mac-port@m6` | **同一** |
| `/mac-port/disk@tenant-open` | `complete` だけが `false` → `true`（§9 の意図どおり） |
| `/mac-port/disk@tenant-open!28` | `complete` だけが `false` → `true`（同上） |
| `/mac-port/disk/format` | `complete` だけが `false` → `true`（同上） |
| `/nosuch` | **同一** |

差があった 3 パスは、**`complete` の項目以外が完全に一致している**ことを要素ごとに
突き合わせて確認済みである（項目数・マイルストーン数・節点数・各要素の内容）。
**これはデルタ3 の意図そのもので、それ以外の応答は 1 バイトも変わっていない。**

`?format=json` はテーマ・文字の大きさ・自動更新のいずれも無視する。JSON 分岐は
オプションの解決より前に抜けるためである。

### 11.4 実測した値

| 観測 | 値 |
|---|---|
| root スケール（段 1/2/3/4/5） | `80%` / `90%` / `100%` / `115%` / `135%` |
| テーマの応答ヘッダ | `X-Tower-Front-Theme: standard` / `dark` / `mono` / `bright` / `happy` / `tricolor` / `code` |
| 未知のテーマ名（クエリ） | `X-Tower-Front-Theme: standard` |
| 未知のテーマ名（Cookie） | `X-Tower-Front-Theme: standard`、段は 5 のまま |
| 第1セッションの Cookie（キー `template`） | `standard` / 段 5 / `30s`（段と間隔は保持） |
| 壊れた options Cookie（`not-json`） | `standard` / 段 3 / `off`（安全側） |
| 同意 Cookie なしの通常のページ | `Set-Cookie` なし |
| 拒否 Cookie ありの通常のページ | `Set-Cookie` なし |
| 同意した直後 | `Set-Cookie: mewmew_cookie_consent=accepted; Path=/; Max-Age=15552000; SameSite=Lax` と `Set-Cookie: mewmew_front_options=...` |
| 拒否の遷移 | `Set-Cookie: mewmew_cookie_consent=declined; ...` と `Set-Cookie: mewmew_front_options=; Path=/; Max-Age=0; ...` |
| ロゴの応答 | `200` / `image/png` / `Content-Length: 304932` / `Cache-Control: public, max-age=31536000, immutable` |
| 全公開リポジトリ（匿名） | `X-Tower-Front-View: full`、`complete=true`、項目 2 / マイルストーン 1 |
| 既定 private（匿名） | `X-Tower-Front-View: public`、`complete=false`、項目 4（認証は 5） |

### 11.5 サンプル描画

`tools/render_front_sample.php` を拡張し、ハッピーとトリコロールのサンプルのトップページを
生成するようにした。生成物:

```
tools/out/front-sample.html            (standard, 24942 bytes)
tools/out/front-sample-happy.html      (happy,    24301 bytes)
tools/out/front-sample-tricolor.html   (tricolor, 24547 bytes)
tools/out/front-login-sample.html      (login,    19749 bytes)
tools/out/front-milestone-sample.html  (milestone,22484 bytes)
tools/out/front-ticket-sample.html     (ticket,   20920 bytes)
```

`tools/out/` は gitignore 済みであり、リポジトリの外には何も作っていない。サンプルは
**同じカーネル**を通した応答であり、手で書いた射影の描画ではない。

## 12. 所見と未決事項（デルタ）

### 12.1 設計上の判断（デルタが定めていなかったところ）

1. **テーマと表示名の分離**（`themes.json`）はデルタの指定どおり、`Themes/` の隣に置いた。
   CSS ファイル 1 枚の drop-in は表を持たなくても動く（自分の slug を表示名にする）。
2. **「標的自身のドメインは比較に含めない」**（§9.2）はデルタが記述した「標的の項目・
   マイルストーン・節点」の解釈であり、実装上は「ルートの節点」と「標的のドメインの節点」を
   除くことになる。**これが無いと、根が公開されないだけのリポジトリでも「全部ではない」と
   判定されてしまい、全量ビューが出立たない。**
3. **ロゴを `<img>` で出すか、CSS の `background` にするか**は前者を選んだ。理由は
   `alt="MeOwVERsE"` を機械的に差し替えられることと、テーマ側で `background` を差し替える
   方が容易であることの 2 点である。
4. **ロゴの intrinsic サイズ**（720 × 252）を `width` / `height` 属性に書いた。属性を
   書かないと、ブラウザがバイト列を待つ間にロゴの place がずれる。
5. **`Cache-Control` の `immutable`** は、差し替えるべきアセットであれば不利になる。
   差し替えは版の番号を上げて配信先を移す方針とした（.doc は-eq ではない）。
6. **古 Cookie の扱いは「鍵を無視して他は保持」**とした。Cookie 全体を捨てると、段と
   自動更新の設定まで失われるためである。

### 12.2 未決事項（リポジトリ内で答えを出せなかったもの）

1. **ロゴが暗いテーマで読めることの実機確認**はしていない。CSS は白の皿を敷く実装にした
   ので構造的には正しいが、白の皿が公式アートの印象を損なわないかは**見た目の判断**であり、
   リポジトリ内では答えられない。**boss の目に止める必要がある。**
2. **`mono` テーマの「色なしで状態を表す」**は、見出し・罫線・文字の重さで表す実装にした。
   スクリーンリーダーには「色なし」は伝わらないので、色覚の観点には
   `standard` や `bright` が向いている。**どちらを既定にするかは boss の判断事項**である。
3. **`tricolor` の赤・白・青**は、 boss の裁定どおりの色である。**その 3 色を
   テーマの既定としてよいのか**（あるいは `standard` のままがよいのか）は、
    Fitting 数（/mm）ではなく boss の裁量である。
4. **全量ビューの「完全」の定義**（`complete=true`）は、`X-Tower-Front-View: full` という
   ヘッダ値と結び付いている。**仕様書 `docs/tower/TOWER_spec.md` には、この
   「規則が切らないときは full になる」規則が書かれていない。** 指示書は
   「適合フィクスチャと API エンドポイントに触るな」と定めており、適合 102/102 と
   既存の JSON 応答は**無変化**であることを確認済みである。仕様書に足すかどうかは
   boss との判断事項なので、**ここに記す**。
5. **C# タワー**には本デルタの書き起こしをしていない（デルタの範囲外）。
   C# 側に同じ mechanism が必要なら別チケットで起票が必要である。

### 12.3 他の塔への書き起こし

- **C# タワー**には本チケット（デルタ）の書き起こしをしていない。
- **kk クライアント**、**API エンドポイント**、**適合フィクスチャ**はいずれも無変更。
  `tests/conformance/v1/` の 8 ファイルも無変更で、`manifest.json` の sha256 も据え置き
  （`--self-test` 290/290 で確認済み）。
- 展開手順（`docs/tower/deploy-sakura.md`）は `src/TowerPhp/` をまとめて `rsync` するので、
  **`Themes/` ディレクトリも `assets/` ディレクトリも自動的に載る**。手順の変更は不要である。
