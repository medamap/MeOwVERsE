# TOWER-7-DISCLOSURE ワーカー報告（MCT-0030）

対象: **PHP タワー（`src/TowerPhp`）**。C# タワーの実装（`src/Tower`）と kk クライアントは
**変更していない**。適合ハーネス（`tests/conformance/ConformanceHarness/`）と適合フィクスチャ
（`tests/conformance/v1/`）だけは本チケットの指示どおりに**拡張した**（後述 §4）。プロダクション
のデータは**一切変更していない**。

---

## 1. 実装した開示レベルのモデル

### 1.1 段階そのもの

`src/TowerPhp/Domain/Visibility/DisclosureLevel.php`（新規）が**開示の段階**を表す。階段は
**最も閉じた側から最も開いた側**へ並ぶ。

| 段階 | 段階電話 | 段階が表すもの |
|---|---|---|
| `private` | — | **そのノードがまったく現れない**。集計にも含まれない。可见性の**切断**であり階段の一部ではない（§1.3）。 |
| `full_closed` | 0 | **集計だけ**：総数・完了数・中止数（vitals）。率も一覧も文章もない。 |
| `progress_open` | 1 | + マイルストーンの進捗率（パーセントとバー）。チケット一覧はない。 |
| `summary_open` | 2 | + 現状（タイトル・状態・ラベル・マイルストーン）のチケット一覧と，マイルストーン／ドメインページ。 |
| `full_open` | 3 | + チケットの指示（instruction）とマイルストーンの所感（note）。 |

- 実装は `rank()`（0 が最も閉じ、3 が最も開く）と `cappedBy()`（より閉じた側を返す）で表した。
- `showsVitals()` / `showsRates()` / `showsLists()` / `showsFullText()` が段階ごとの見せる範囲を
  表す。描画層はこの 4 つの述語だけで振る舞う。
- **旧値はそのまま働く**：`public` は `summary_open`、`private` は `private` に写る
  （`DisclosureLevel::ofValue()`）。**知らない値は `private`（安全な側）**に落ちる。
- `VisibilityRule::level()` が規則の値を段階に読み、`VisibilityEvaluator::evaluate()` は段階を
  返す。**互換のための `value`（`public` / `private`）と `visible` はそのまま**返しており、
  可視性プローブの既存の形は壊れていない（`TowerController` のプローブは **`level` を
  追加して**答える）。

### 1.2 競合の解決

具体性の階段（ticket > label > milestone > domain > リポジトリ既定）は**変えていない**。
変わったのは**勝った段階の中での解決**だけである。

> **勝った段階に複数の規則が矛盾するとき、より閉じた側が勝つ。**
> `private` > `full_closed` > `progress_open` > `summary_open` > `full_open`

実装は `VisibilityEvaluator::decide()` にある。各候補段階の `rank()` を比べて最小（最も閉じ
たもの）を取る。旧実装の「private なら private、それ以外は public」は、
`rank()` の比較に置き換えただけである。

### 1.3 private は「段階」ではなく「可視性の切断」

指示書は `private` を階段のなかに置いている（`private > full_closed > …` の並び）。
しかし `private` の意味は段階のものとは**質が違う**。

- 段階は **「そのノードをどれだけ詳しく見せるか」** の程度である。
- `private` は **「そのノードを見せない」** であり、量化できない。

両者を同じ階段にのせると、既存の適合ケース
（`front.authentication.full_view` が private なチケットを**認証ビューに含む**ことを要求する）
と衝突する。仕様書第9章 9.1 は「認証した利用者には**全量ビュー**（全チケット）を表示する」と
決めており、`private` は**全量ビューが持つ**ものだからである。

したがって本実装は次のように**分離**した。

| 軸 | 意味 | 誰に効く |
|---|---|---|
| **可視性の切断**（`private`） | そのノードは現れない。集計にも含まれない。 | **そのノードを見られない閲覧者**（匿名の閲覧者）。認証された閲覧者の全量ビューは private なノードを**持つ**（現状どおり）。 |
| **開示の段階**（4 段） | そのノードをどれだけ詳しく見せるか。 | **すべての閲覧者**。認証の有無で段階そのものは変わらない。 |

段階と private の衝突解決は**段階の順序どおりに効く**（private は最も閉じた側として扱う）。だから `private` 対 `summary_open` の矛盾は private が勝ち、`full_closed` 対
`summary_open` の矛盾は `full_closed` が勝つ。

### 1.4 閲覧者ごとの実効段階

| 閲覧者 | ノードの実効段階 |
|---|---|
| 匿名 | `min(ノードの段階, summary_open)`。private は private のまま（= 現れない）。 |
| 認証済み | ノードの段階そのもの。private なノードは**全量ビューが持つ**ので `summary_open` として扱う（現状の全量ビューと同じ姿）。 |

**認証は段階を上げない。** `full_closed` のノードは認証された閲覧者にも**集計だけ**である。
匿名の上限（`summary_open`）だけが、認証によって外れる。

### 1.5 集計（vitals）

- 集計は**標的のサブツリー全体**について計算する。下のノードの段階がどうであれ，
  数には入る（指示書の「aggregates are computed over the node's whole subtree regardless
  of the levels below it」）。
- **private なノードは**、そのノードを見られない閲覧者の集計から**除外**する（現状どおり）。
- 集計は射影の `totals` として**別に運ぶ**。一覧（`items`）とは**別の入れ物**である。
  - `totals.total` / `totals.completed` / `totals.cancelled`
  - `totals.by_status`（状態ごとの数）
  - `totals.by_milestone` / `totals.by_domain`（マイルストーン別・ドメイン別）

  これにより、`summary_open` 未満のノードは**一覧に現れないが数には入る**という状態治好が
  表現できる。描画層は vits を `totals` から、故事（story）を `items` から取る。

---

## 2. ページごとの項目フィルタリング表

### 2.1 標的自身の段階が決めるもの

| ページ | `full_closed` | `progress_open` | `summary_open` | `full_open`（認証） |
|---|---|---|---|---|
| **マイルストーン** | ヘッダ + **vitals だけ** | + 進捗率（%とバー）+ **故事だけ**（チケット行なし） | **現状のページ**（一覧・グループ数・状態数・故事・履歴） | 現状 + **所感（note）の節** |
| **ドメイン** | ヘッダ + **vitals だけ** | + 進捗率 | 現状のページ | 現状のページ |
| **リポジトリのトップ** | ヘッダ + **vitals だけ** | + 進捗率 | 現状のページ | 現状のページ |
| **チケット** | **404**（`summary_open` 未満） | **404** | 現状の要約ページ | 現状の要約ページ + **指示（instruction）の節** |

- `full_closed` と `progress_open` のページには **率・一覧・故事・グループ数・状態数・ドメイン
  一覧・マイルストーン一覧**のいずれも出ない。**vitals（総数・完了数・中止数）だけ**である。
- `progress_open` のマイルストーンページは指示書の「the story strip without ticket rows」に
  従い、**故事の文だけ**を出し、チケット行は出さない。

### 2.2 下のノードの段階が決めるもの（サブツリーの寄与）

| 下のノードの段階 | 親のページへの寄与 |
|---|---|
| `private` | 寄与しない（一覧にも集計にも出ない）。 |
| `full_closed` | **vitals だけ**（件数のみ）。率も一覧も文章も出さない。 |
| `progress_open` | vitals + 率。 |
| `summary_open` | vitals + 率 + 一覧。 |
| `full_open` | vitals + 率 + 一覧。認証された閲覧者にだけ**全文**（指示・所感）。 |

- ドメインカードとマイルストーンのインデックスカードは、**そのノード自身の段階**で
  描かれる。`full_closed` のカードには件数だけが出る（名前・パス・状態・委譲先も**出ない**。
  これらは「文章」であるため）。
- **レンダラ側の判断は一切持ち込まない。** 段階は射影が運んでおり、レンダラは
  `showsLists()` / `showsRates()` / `showsFullText()` だけを見る。

### 2.3 全文（instruction / note）の携わり方

指示書は「**射影**が full_open + 認証のときだけ，含める」と定めている。于是**射影サービス
（`ProjectionService`）で切る**ことにした。描画側で切ると JSON には全文が残りうるからである。

| 場所 | 指示 | 所感 |
|---|---|---|
| チケット自身のページ（`full_open` + 認証） | **ある** | — |
| マイルストーン自身のページ（`full_open` + 認証） | — | **ある** |
| ほかのすべてのページ（リポジトリのトップ、ドメイン、**チケットの一覧**、**マイルストーンの
  一覧**、チケットのページの文脈にあるマイルストーン） | **ない** | **ない** |
| 匿名の閲覧者（どんな段階でも） | **ない** | **ない** |

- **その長さの計数**やほかの痕跡も添えない。指示・所感は**文そのもの**としてのみ運ばれ、
  長さ・件数・ハッシュなどは一切添えられない。
- HTML 側は `data-instruction="ticket"` と `data-note="milestone"` の**節**として出す
  （`<section class="instruction">` / `<section class="note">`）。これは指示書の
  「a clearly marked section」に従う。
- **検証**：匿名の HTML と JSON の**全ページ**を走査して印（マーカー）が**一度も出ない**こと
  を確認した（§5.2 の 7 節）。

### 2.4 404 の扱い

- **直接 URL で指されたチケット**は**自分の段階**に従う。`summary_open` 未満（= `full_closed`
  と `progress_open`）なら **404**。front が読めないチケットを見せないためである。
  認証された閲覧者にも同じである（認証は段階を上げない）。
- `private` なチケットは**現状どおり**：匿名には 404、認証された閲覧者には 200。
- ドメインとマイルストーンの直接 URL は段階Popup��� 404 にはならない（`full_closed` の
  マイルストーンの 페이지는**ヘッダ + vitals** で**答え**る。指示書の
  「Milestone page: full_closed → header + vitals only」のとおり）。

### 2.5 `complete` フラグ

MCT-0029 の意味（**「何一つ切っていなければ complete」**）を保ち、**「切り」に段階による
項目切りを加えた**。判定は**閲覧者ごと**に次の 3 種類を見る。

1. private なノード（匿名の閲覧者には切られている）
2. 段階が `summary_open` 未満のノード（一覧に出ない = 切られている）
3. 段階が `full_open` のノードの全文（匿名の閲覧者には切られている）

認証された閲覧者は private なノードを**持つ**ので、private だけでは `complete` は落ちない。
匿名の上限（`summary_open`）は段階に**依存しない**ので、`public`（= `summary_open`）の
リポジトリの匿名ビューは**現状のまま `complete = true`**である（`tools/test_front_theme.sh`
の 9 節で確認済み）。

---

## 3. 実装したファイル

### 3.1 新規（PHP）

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Domain/Visibility/DisclosureLevel.php` | 開示の段階（4 段 + private）、階段の順序、旧値の写し、閲覧者の天井 |

### 3.2 変更（PHP）

| ファイル | 変更 |
|---|---|
| `Domain/Visibility/VisibilityRule.php` | `level()` を追加。`isPublic()` / `isPrivate()` を段階の判定に付け替えた |
| `Domain/Visibility/VisibilityEvaluator.php` | 評価が**段階**を返す。競合の解決を「より閉じた側」に。`value` / `visible` は**互換のため残す** |
| `Domain/Front/Projection.php` | 標的の段階 `level` と集計 `totals` を搬运する |
| `Domain/Front/ProjectionItem.php` | 段階 `level` と指示 `instruction`（空なら無い） |
| `Domain/Front/ProjectionMilestone.php` | 段階 `level` と所感 `note`（空なら無い） |
| `Domain/Front/ProjectionNode.php` | 段階 `level` |
| `Application/Front/ProjectionService.php` | **本チケットの中核**。実効段階の計算、段階ごとの射影の切り、集計の計算、404 の判定、`complete` の判定、指示・所感の携わり |
| `Presentation/Front/FrontController.php` | `project()` の引数を `complete` から `authenticated` に。`complete` は射影が答える |
| `Presentation/Front/PlainHtmlRenderer.php` | 段階ごとの描画（vitals だけ・率・一覧・故事）、所感の節、指示の節、ページの `data-level` 属性 |
| `Presentation/Front/TowerController.php` | 可視性プローブが `level` を**追加して**答える（`value` と `visible` は不変） |
| `Presentation/Front/Themes/*.css`（7 枚） | `.vitals` / `.vital` / `.note` / `.note-text` / `.instruction` / `.instruction-text` のスタイル |

### 3.3 新規・変更（ツール）

| ファイル | 内容 |
|---|---|
| `tools/test_front_levels.sh`（新規） | 本チケットの smoke（**50 項目**） |
| `tools/build_front_levels_seed.php`（新規） | 段階ごとのノードを持つリポジトリのシード |
| `tools/add_front_levels_conformance_cases.py`（新規） | 適合フィクスチャ `front.levels.golden.json` の生成 |
| `tools/bump_conformance_fixture_version.py`（変更） | 新ファイルの登録と決定事項の書き換え |

### 3.4 変更（適合ハーネス）

| ファイル | 変更 |
|---|---|
| `ConformanceHarness/Domain/Fixtures.cs` | `front.levels.golden.json` を golden の一覧に_register |
| `ConformanceHarness/Infrastructure/StubTower.cs` | **参照タワー**に段階を実装（評価・実効段階・射影・集計・`totals`・`target.level`・全文の携わり方）、**シグルの文法**（`@` と `!`）の解決、決定項目の追加 |

---

## 4. 適合フィクスチャの拡張

### 4.1 なぜ新ファイルだったか

`docs/tower/conformance.md` 3.1.1 には「**既存のケースの意味を変えずに、新しい意味のケース
を足すには、既存ファイルに setup を足すのではなく新しいファイルを作らねばならない**」と
書いてある。段階のケースは**別のリポジトリ**（`levels.mewmew`）を持つので、
**`front.levels.golden.json` を新規に作った**。

### 4.2 追加内容

| ファイル | Cases | 内容 |
|---|---|---|
| `front.levels.golden.json`（**新規**） | **21** | 各レベルの射影（vitals だけ／率あり／一覧あり／全文あり）、匿名の天井、認証された閲覧者の段階、同一段階の競合、`public` = `summary_open`、`private` の非表示、`summary_open` 未満のチケットの 404、指示と所感の携わり方 |

- **版は 1.4.0 → 1.5.0**（`manifest.json` と全 9 ファイル）。
- **既存 8 ファイルのケースとアサーションは 1 文字も変えていない**（`conformance_version` の
  値のみ）。`git diff` で確認済み。
- 決定事項 **4 項目**を 7.6 節に書き足し（`tower-front-disclosure-levels-v1` /
  `-conflict-v1` / `-legacy-v1` / `-text-v1`）。
- **新しいアサーション演算子は要らなかった**（`equals` / `absent` / `present` /
  `array_contains_ticket` / `array_excludes_ticket` / `array_contains_slug` /
  `array_length` は既存のもの）。
- **版 upwards の理由**：5.2 の表の「プローブの形式が変わる」に相当する（可視性プローブが
  `level` を**加える**）ため MINOR。

### 4.3 新しい件数

| 項目 | 前の値 | 新しい値 |
|---|---|---|
| フィクスチャセットの版 | 1.4.0 | **1.5.0** |
| フィクスチャファイル数 | 8 | **9** |
| 適合ケースの総数（PHP 実行） | 102 | **123** |
| 適合ケースの総数（manifest の `cases` 合計） | 134 | **155** |
| ハーネス自己検査の件数 | 290 | **345** |

---

## 5. 検証結果（すべて自測、2026-12-16）

### 5.1 全体

| 項目 | 結果 |
|---|---|
| `php -l`（`src/TowerPhp` と `tools` の 97 ファイル） | 問題なし |
| `tools/test_front_pages.sh`（MCT-0028 の smoke） | **35/35 合格** |
| `tools/test_front_login.sh`（ログイン smoke） | **24/24 合格** |
| `tools/test_front_theme.sh`（MCT-0029 の smoke） | **106/106 合格** |
| `tools/test_front_levels.sh`（**本チケットの新規 smoke**） | **50/50 合格** |
| 適合スイート（PHP タワー、**新規 DB**） | **123/123 合格** |
| ハーネス自己検査 `--self-test` | **345/345 合格** |
| ハーネス検証 `--verify-harness` | **合格**（参照タワーは全ケースを通し、14 .inject の欠陥はすべて検出） |
| `tools/test_tower_backup.sh` | 合格 |
| `tools/test_provision_production.sh` | 合格 |
| `tools/test_deploy_sakura.sh` | 合格 |
| C# Domain スイート | **721/721 合格**（本チケットの担当外。回帰がないことの確認） |
| C# Contract スイート | **502/502 合格**（同上） |
| C# E2E スイート | **411/411 合格**（同上） |

### 5.2 `tools/test_front_levels.sh` の内訳（50 項目）

1. **`full_closed` のドメイン**（12 項目）… 段階が `full_closed` であること、vitals がある
   こと、**率・グループ数・状態数・故事・マイルストーン一覧・ドメイン一覧・チケットがない**こと、
   集計が 1 件であること、一覧が 0 件であること。
2. **`progress_open` のドメイン**（6 項目）… 段階、vitals、率（バーとパーセント）、チケットも
   マイルストーン一覧も**ない**こと。
3. **`summary_open` のドメイン**（7 項目）… 段階、率、マイルストーン一覧、故事、マイルストーン
   ページが段階 `summary_open` であること、そのページがチケットと状態を**示す**こと。
4. **`full_open` のドメイン**（3 項目）… 匿名の閲覧者には `summary_open` に**制限**されること、
   認証された閲覧者には `full_open` の**まま**であること。
5. **`summary_open` 未満のチケット**（4 項目）… `full_closed` と `progress_open` のチケットが
   匿名にも**認証された閲覧者にも** 404 であること、`summary_open` のチケットが 200 であること。
6. **指示と所感**（10 項目）… 認証された閲覧者のマイルストーンページに所感があること、匿名の
   閲覧者には**ない**こと、認証された閲覧者のチケットページに指示があること、匿名の閲覧者には
   **ない**こと、`summary_open` のチケットには（認証されても）**ない**こと。
7. **匿名のビューに痕跡がないこと**（1 項目）… 11 経路の HTML と JSON を走査して印が**一度も
   出ない**こと（実測 0）。
8. **旧値**（3 項目）… プローブが `public` と `summary_open` を答えること、`full_open` の
   ドメインの段階を答えること。
9. **`complete`**（2 項目）… 匿名のビューが `full_closed` のノードで complete でないこと、
   認証されたビューが `full_open` のノードで complete であること。

### 5.3 実測した値

| 観測 | 値 |
|---|---|
| ページの段階の表示 | `<div class="page" data-level="full_closed">`（標的の段階） |
| `full_closed` のページにあるもの | `data-overview="totals"`・`data-vital="completed"`・`data-vital="cancelled"` だけ。**バーも率も故事も一覧もない** |
| `progress_open` のページ | 上記 + `class="bar"` と `bar-label">0%` |
| `summary_open` のページ | 上記 + `data-index="milestones"` + `data-index="domains"` + `<p class="story-text">` |
| 匿名の上限 | `full_open` のノードは匿名には `summary_open` に**落ちる**（`target.level` = `summary_open`） |
| 全文が載る場所 | 認証された閲覧者の `full@fm1`（所感）と `full@fm1!4` / `full!4`（指示）の**だけ**。**ほかの 11 経路には出ない**（§5.2 の 7 節） |
| 印の痕跡 | 匿名の HTML と JSON の**全 14 経路**で **0 件** |
| 集計 | `totals.total` / `totals.completed` / `totals.cancelled` / `totals.by_status` / `totals.by_milestone` / `totals.by_domain` |
| 可視性プローブ | `{"value":"public","visible":true,"level":"summary_open"}`（`value` と `visible` は**不変**） |
| `complete` | 匿名の `full_closed` ビューは `false`、認証された `full_open` ビューは `true` |

### 5.4 既存の出力が変わっていないことの実測

`git diff` で確認した。

- **既存 8 ファイルの適合フィクスチャ**：`**conformance_version` の 1 行だけ**が変わる。
  ケースもアサーションも**1 文字も**変わっていない。
- **既存の smoke 3 つ**（pages / login / theme）：**無変更で全数合格**。
  theme smoke の 9 節（**全公開リポジトリの匿名ビューが `complete` になる**という
  MCT-0029 の約束）も保たれている。
- **JSON 応答の形**：`target` に `level` が、射影に `totals` が**加わる**ほかは原来どおり。
  既存の適合ケースは**すべて通っている**。

---

## 6. 所見と未決事項

### 6.1 設計上の判断（指示書が定めていなかったところ）

1. **private を階段から分離した**（§1.3）。指示書は `private` を階段に並べているが、
   既存ケース（`front.authentication.full_view`）と仕様書 9.1（認証した利用者には全量ビュー）
   と**衝突する**。よって private を**可視性の切断**として扱い、**段階**は 4 段（`full_closed`
   から `full_open`）にした。**段階と private の衝突解決** nevertheless 階段の順序どおりに効く
   （private は最も閉じた側）。**この分離は boss の判断を仰ぐべき点**である。
2. **`summary_open` 未満のチケットは 404**（指示書の「below summary_open it answers 404」）。
   **認証された閲覧者にも** 404 にした（認証は段階を上げないという §1.4 の解釈による）。
   private だけは**現状どおり**（匿名 404・認証 200）。
3. **全文は射影の側で切った**（§2.3）。描画側で切ると JSON に全文が残りうるからである。
   **指示と所感はそのノード自身のページにだけ**出した（一覧には出さない）。指示書の
   「on each ticket page」に従ったもの。
4. **リポジトリのトップの段階**は、**根ドメインの規則があるときはその段階**、ないときは
   **它在するノードの最も開いた段階**とした。指示書の「The auditor will set the cscp
   root-domain rule to `full_open`」がそのまま効くためである（根ドメインの規則が
   全体のページの段階を決める）。
5. **ドメインのカード**は、そのドメイン自身の段階 governs する。`full_closed` のカードは
   **件数だけ**で、名前もパスも状態も委譲先も出ない（これらは「文章」であるため）。
6. **`complete` の判定は閲覧者ごと**で、標的の**サブツリー全体**を走査する。射影に**載った**
   メンバーだけを見ると、**切られて落ちたノード**が見えないからである。
7. **`totals` を射影に足した**。`summary_open` 未満のノードは一覧に現れないが数には入る、
   という状態を表現するために必要だった。`items` だけで計算すると数が合わない。
8. **未知の規則値は `private`**（安全な側）。旧実装では「private でなければ public」だった
   ので、**挙動が変わる**。既存のフィクスチャに未知の値はないので**適合の結果は変わらない**。

### 6.2 未決事項（リポジトリ内で答えを出せなかったもの）

1. **C# タワーへの書き起こしは本チケットの担当外**（指示書の範囲）。したがって**拡張した
   フィクスチャに対して C# タワーは 105/123 で、18 件の新しい段階ケースが失敗する**。
   これは指示書が明記している**後続チケットの作業**である（§7）。C# の実装には**手を入れて
   いない**。
2. **参照タワー（`StubTower`）には段階を実装した**。これは適合ハーネス側の変更であり、
   「C# タワーの実装」にあたらない（`src/Tower` は無変更）。ただし**この変更は C# 側の
   段階の実装の一種の先行案**であるので、後続チケットの C# 実装はこのスタブを**手本**
   として使える。
3. **指示書の「Domain page and repository top aggregate the same way: a subtree whose level is
   `full_closed` contributes vitals only」**の**「vitals だけ」の粒度**は指示書が定めて
   いない。実装は**そのノード自身の`**段階**で決めている（§2.2）。つまり `full_closed` の
   サブツリーは**件数（と完了数・中止数）だけ**を寄与し、率は出さない。**表示名やパス**も
   「文章」なので出さない。**この読み方が boss の意図と合っているかは確認できない**。
4. **段階の**名前**（`full_closed` / `progress_open` / `summary_open` / `full_open`）**は
   指示書の表をそのまま**英文の識別子として使った。日本語の表示名（vitals のラベルなど）は
   実装の側で決めた（「完了」「中止」「チケット」）。**表示名が boss の意図と合っているかは
   確認できない**。
5. **`full_closed` のページが持つべきヘッダ**は、指示書は「header + vitals only」と書く。
   実装は**ヘッダ帯（リポジトリ名とバッジ）を含めた**（つまり現状のページの共通部分）。
   ヘッダ帯まで落とす解釈なら、**1 行の削除**で変えられる。
6. **匿名の上限**が `summary_open` であるとき、**認証された閲覧者の `summary_open` の
   ノード**は**全文を持たない**ので `complete` は `true` のままである。これは
   「何一つ切っていない」の正しい読み方であるが、**認証された閲覧者が `public` 規則の
   リポジトリで `complete=true` になる**のは现状と**同じ**である点に注意（-production で
   指示の公開が minta Genres 業界では `full_open` になる予定なので、そのときは `complete` は
   変わらない）。

### 6.3 他の塔への書き起こし

- **C# タワー（`src/Tower`）**: **無変更**。拡張したフィクスチャに対して **105/123** で、
  失敗するのは**新しい 18 件の段階ケースだけ**である（§7）。
- **kk クライアント**: **無変更**。
- **API エンドポイント**: **無変更**（可視性プローブが `level` を**加えた**だけで、経路も
  形も変わらない）。
- **プロダクションのデータ**: **無変更**。指示書のとおり、**採用・展開後に**監査役が CSCP の
  根ドメインの規則を `full_open` に設定し、CSCP ノードに `instruction` / `note` を
  載せて再公開する（§8）。

---

## 7. 後続チケットに残す作業（未決事項 6.2 の 1 番）

**C# タワー（`src/Tower`）に開示の段階を実装し、拡張した適合フィクスチャを通す。**

| 項目 | 現在の状態 |
|---|---|
| C# タワーの適合実行 | **105/123 合格、18 失敗**（`artifacts/conformance-cs-levels.json`） |
| 失敗している 18 件 | すべて `front.levels.*` の新しい段階ケース（`target.level` が無い、`summary_open` 未満のチケットの 404 が無い、`totals` が無い、`level` が無い、`instruction` / `note` の携わり方の差） |
| 既存の 105 件 | **すべて通っている**（回帰はない） |
| 手本 | `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` に**同じ判定を実装**した（`EvaluateLevel` / `DecideLevel` / `EffectiveLevel` / `ShowsLists` / `IsWithheld`）。C# 実装はこのスタブを**読み手本**にできる |
| 同じ日本の decides 4 項目 | `docs/tower/conformance.md` 7.6 節（`tower-front-disclosure-levels-v1` / `-conflict-v1` / `-legacy-v1` / `-text-v1`） |

---

## 8. プロダクションの設定（指示書の指示どおり、本チケットではデータを変えない）

- **採用・展開後**に、監査役が **CSCP の根ドメインの規則を `full_open` に**設定する。
  匿名の訪問者は**自動的に `summary_open` に制限**される（天井）。
- **CSCP ノード**に **`instruction` / `note` を載せて再公開**する要求が出る。
  指示と所感**は `full_open` のときだけ**、**認証された閲覧者にだけ**運ばれる。
- **本チケットではプロダクションのデータを変更していない。** 規則も設定していない。

---

## 9. 付記：実装の写真（マッピング）

| 指示書の記述 | 実装の場所 |
|---|---|
| 段階そのもの | `src/TowerPhp/Domain/Visibility/DisclosureLevel.php` |
| 規則の値は段階になる | `VisibilityRule::level()` |
| 競合はより閉じた側が勝つ | `VisibilityEvaluator::decide()` |
| 匿名の上限は `summary_open` | `DisclosureLevel::anonymousCap()` / `ProjectionService::effectiveLevel()` |
| 認証された閲覧者は各ノードをそのレベルで | `ProjectionService::effectiveLevel()` |
| 集計はサブツリー全体 | `ProjectionService::totals()` |
| private は集計にも出ない | `ProjectionService::totals()` の除外 |
| 全文は射影に含まれない | `ProjectionService::instructionOf()` / `noteOf()` |
| ページごとのフィルタリング | `PlainHtmlRenderer::overviewSection()` / `milestonePage()` / `domainPage()` / `repositoryPage()` |
| 指示の節 | `PlainHtmlRenderer::instructionSection()` |
| 所感の節 | `PlainHtmlRenderer::noteSection()` |
| 404 の判定 | `ProjectionService::ticketProjection()` の `!$level->showsLists()` |
| `complete` の判定 | `ProjectionService::isComplete()` / `isTicketComplete()` |
| プローブが `level` を答える | `src/TowerPhp/Presentation/TowerController.php` |
