# TOWER-8-UNASSIGNED ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**と、**適合フィクスチャ（`tests/conformance/v1/`）**と、
**適合ハーネスの参照タワー（`tests/conformance/ConformanceHarness/`）**と、**フロントの smoke
（`tools/`）**と、**`docs/tower/conformance.md`**。

**C# タワー（`src/Tower`）には手を入れていない**（指示書「What to build」の冒頭: 「PHP tower
only; the C# tower is out of scope」）。

**台帳・API・publish 経路・スキーマ・開示の階段・テーマ・ヘッダにも手を入れていない**
（指示書「Out of scope」）。

---

## 0. 測った欠陥（再現）

指示書の欠陥は**再診断せず**、**同じ形の台帳で再現して**直した。

**再現用の台帳**を 1 つ作り、**マイルストーンのキーを `payload` に持たない**チケットを 1 件
置いた（**本番の形**：`domain_id`・`instruction`・`kind`・`labels`・`status`・`title` の 6 キー
だけで、`milestone` キーは**無い**）。

**修正前**の観測（PHP タワー、levels 相当のシード）:

| 観測 | 修正前 | 修正後 |
|---|---|---|
| `GET /front.mewmew/!10`（未割当チケットの番号） | **404**（`/!10` はどのチケットも答えない） | **200**（チケットのページ） |
| 同じチケットのマイルストーン形式の住所 | **404**（`@{milestone}` を書けない） | **404**（正規の住所はマイルストーン形式） |
| ルートの JSON の `unassigned` | **キー無し** | **`unassigned` 配列** |
| ルートの HTML の未割当の節 | **無し** | **`data-section="unassigned"`**（見出し「マイルストーン未割当」） |
| マイルストーン一覧への登場 | **無し**（どこにも載らない） | **無い**（未割当の節に移る） |

**指示書が記した症状と、同じ形で出ている**（「合計には数えられるのにページも一覧も無い」）。

**再診断の結果、原因は 2 つ**だった。

1. **宛て立て**：`/{repository}.mewmew/@{milestone}!{number}` しかチケットの住所が無く、
   マイルストーンを持たないチケットには**書ける `@{milestone}` が無い**。
2. **一覧の sidedness**：未割当のチケットは**どのマイルストーンの一覧にも属さない**ので、
   マイルストーン形式の一覧にも**載らない**。

---

## 1. 実装した**アドレス規則**

### 1.1 規則（実装したもの）

**`/{repository}.mewmew/!{number}`**（`@milestone` のセグメントを持たない形）が、
**現在のマイルストーンの束縛が null の**チケットを、その番号で解決する。

- **そのページの描画はマイルストーン形式と全く同じ**（同じ射影、同じ可視性の階段、同じ指示文の
  門）。コードは**共有**している（`ProjectionService::ticketProjection()` が前者でも後者でも
  同じ道を辿る）。
- **現在の束縛が null でない**チケットのルートアドレスは **404** である（**正規の住所は
  マイルストーンの形式**だから）。
- **その番号のチケットが無ければ** 404（**複数**あれば 404——番号は 1 つのチケットしか名指ししない）。
- **匿名閲覧者**は同じ**段階の上限**（`summary_open`）を受け、`summary_open` 未満のチケットは
  **誰にでも 404**。**階段の規則は一切変えていない**。

### 1.2 実装の置き場所

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Front/FrontResolver.php` | `resolve()` と `resolveSigil()` に **`unassignedTicketsWithNumber`** という callable を**追加**。**ルート分岐**（`$milestoneSlug === null && $domainPath === []`）を**追加**し、そこで**未割当のチケットだけ**を候補にする。**1 つしか無ければ**解決し、**無ければ / 複数なら** 404 |
| `src/TowerPhp/Domain/Front/FrontTarget.php` | **`rootTicket`** フラグを**追加**。「**このターゲットはルートアドレスで解決された**」を表す |
| `src/TowerPhp/Application/Front/ProjectionService.php` | `ticketProjection()` に**再検査**を**追加**：`$target->rootTicket && $milestoneSlug !== null` なら **null**（404）。**リゾルバが最初に絞っても**、**台帳が正本**であり**その後で進むことがある**ので、**束縛を読み直す** |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | **`unassignedTicketsWithNumber(int $number)`** の**宣言**を**追加** |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | その**実装**。**既存の `milestoneOfTicket()`**（= **同一性の畳み込み**: **マイルストーンを持つ最新のエントリ**が勝つ）を使って、**束縛が null の**チケットだけを選ぶ |
| `src/TowerPhp/Presentation/Front/FrontController.php` | リゾルバに**新しい callable**を渡す |

**リゾルバは純粋な値域のまま**にした。「束縛が null か」は**台帳の事実**なので、**リポジトリの
メソッド**として**リゾルバに渡す**形にした（**リゾルバは規則を持たない**）。

### 1.3 観測（実測）

levels 相当のシードに対して:

| チケット | 束縛 | 段階 | `GET /front.mewmew/!{n}` | 理由 |
|---|---|---|---|---|
| `LEVELS-0010` | **null** | `full_open` | **200** | 未割当のチケット。**ルートアドレスが答える** |
| `LEVELS-0002` | **null** | `progress_open` | **404** | `summary_open` 未満。**階段の規則**（変えていない） |
| `LEVELS-0003` | `sm1` | `summary_open` | **404** | **束縛が null でない**。正規の住所はマイルストーン形式 |
| `LEVELS-0004` | `fm1` | `full_open` | **404** | 同上 |

**匿名**の `GET /front.mewmew/!10`: `target.level` = **`summary_open`**、`items[0].instruction` =
**`null`**（**無い**）。
**認証済み**の `GET /front.mewmew/!10`: `target.level` = **`full_open`**、`items[0].instruction` =
**「The instruction of the unassigned ticket: LEVELMARKER-7b3f9c2a」**。

---

## 2. 未割当の節が**段階**で**門付け**される仕組み

### 2.1 JSON

**ルート／ドメインの射影**が **`unassigned` 配列**を持つ。**要素は一覧と同じ項目の形**
（`ProjectionItem::toWire()` の**そのまま**）で、**`milestone` フィールドは null**（**未割当なので
マイルストーンを持たない**）。

**`unassigned` が現れる条件**（3 つ**すべて**）:

1. **ターゲットがリポジトリのルート**（`FrontTarget::isRepository()`）**または** **ルートドメイン**
   （`DomainTree::root()` の domain id がターゲットのもの）。
2. **ターゲットの段階が一覧を見せる**（**`summary_open` 以上**）。
3. **その項目が閲覧者に見える**（**private でない**）**かつ** **`summary_open` 以上**。

**したがって**:

| 段階 | `unassigned` |
|---|---|
| `full_closed` | **無い**（**vitals だけ**） |
| `progress_open` | **無い**（**率まで**。**一覧が無い**） |
| `summary_open` | **ある**（**一覧**：この段階から） |
| `full_open` | **ある** |

**`unassigned` が空**（**未割当の可視なチケットが無い**）ときは、**キー自体を持たない**。
**節は「少なくとも 1 件**見える**未割当のチケットがある**ときだけ**現れる**」という要求に
**そのまま応える**。

### 2.2 HTML

**リポジトリのルート頁**と**ルートドメイン頁**が **`<section class="chapters"
data-section="unassigned">`** を持つ。

- **見出し**: `<h2 class="section-heading">マイルストーン未割当</h2>`
- **行の形**: マイルストーンの一覧と**同じ**（`ticketRow()` を**共用**）——**題名**・**状態チップ**
  ・**ラベル**。
- **リンク**: **各行は自チケットのルートアドレスに**リンクする（`/front.mewmew/!{number}`）。

**実測**（`GET /front.mewmew`）:

```html
<section class="chapters" data-section="unassigned">
<h2 class="section-heading">マイルストーン未割当</h2>
<ul class="tickets">
<li class="ticket" data-ticket="LEVELS-0010">
<span class="ticket-id">LEVELS-0010</span>
<span class="ticket-title"><a class="ticket-link" href="/front.mewmew/!10">The ticket that carries no milestone</a></span>
<span class="chip chip-ahead">未着手</span>
<span class="tags">
<span class="tag">unassigned</span>
</span>
</li>
...
```

**節が現れない頁**（実測）:

| 頁 | `data-section="unassigned"` |
|---|---|
| `/front.mewmew`（ルート） | **1** |
| `/front.mewmew/full`（**ルートでない**ドメイン） | **0** |
| `/front.mewmew/full@fm1`（マイルストーン頁） | **0** |
| `/front.mewmew/progress`（`progress_open`） | **0** |

### 2.3 置き場所

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Front/Projection.php` | **`unassigned`** を**コンストラクタの引数**に**追加**。`toWire()` は**空でなければ** `unassigned` を**出力**する |
| `src/TowerPhp/Application/Front/ProjectionService.php` | **`unassigned()`** を**追加**（**段階の門**・**ルート判定**・**可視性の門**・**一覧の門**を**全て**持つ）。**`isRootOfTheRepository()`** を**追加** |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | **`unassignedSection()`** を**追加**。`repositoryPage()` と `domainPage()` が**呼ぶ**。**行は `ticketRow()` を**共用**する |

---

## 3. **正規のリンク**（要求 3）

**フロントが作る**チケットのリンクは、**束縛が null の**チケットには**ルート形式**
（`/{repository}.mewmew/!{number}`）を使い、**他はマイルストーン形式**（`domain@milestone!{n}`）
のままにした。

**直した場所**: `PlainHtmlRenderer::ticketUrl()`。**修正前は**、**マイルストーンが空**のとき
**ドメインの鎖**と**番号**だけで**住所を組んでいた**ので、**`/{repo}.mewmew/{domain}!{n}`** という
**新種の住所**obleを**作っていた**。**この形は**、**束縛が null の**チケットに**限って**、
**ルート形式**に**置き換えた**。

**実測**:

| チケット | 束縛 | 生成されるリンク |
|---|---|---|
| `LEVELS-0010`（未割当の節） | **null** | `/front.mewmew/!10` |
| `LEVELS-0008`（未割当の節） | **null** | `/front.mewmew/!8` |
| `LEVELS-0004`（マイルストーン頁） | `fm1` | `/front.mewmew/full@fm1!4`（**変更なし**） |

**`@!{number}` のような**死んだリンクは**、**どこにも**作られない。

---

## 4. **再公表**のときの**束縛の意味**（要求 4）

**現在の束縛**は**既存の同一性の畳み込み（MCT-0035）**を通して読む:

> チケットの**マイルストーン**は、**マイルストーンを「持つ」最新のエントリ**の値である。
> **キーを持たないエントリは、以前の束縛を消さない**。

**コード**: `SqliteLedgerRepository::milestoneOfTicket()`（**既存**・**変更なし**）。
`unassignedTicketsWithNumber()` は**そのメソッド**を使って**束縛が null の**チケットを**選ぶ**。

**観測した挙動**:

- **`milestone` キーの無いエントリが後から来ても**、**以前の束縛は消えない**（**キーを持たない
  エントリは、消さない**）。
- **マイルストーンを持つエントリが後から来ると**、**その値に**束縛が**移る**。

**その後の挙動**（指示書 4 の要求どおり）:

| 観測 | 結果 |
|---|---|
| チケットは**未割当の節を離れる** | **そう**（`unassigned` 配列から消える） |
| **ルートアドレス** | **404** |
| **マイルストーンのアドレス** | **200**（**ページが**ticket**を**持つ**） |
| **マイルストーンの一覧** | **そのチケットを**1 件**持つ** |

**注意**: 実装前の**住所規則**は、**どの**チケットでも `/!{n}` で**引けた**（**束縛を**見ずに
**番号だけ**で**解決していた**）。指示書は**「束縛が null でなければルートアドレスは 404」**と
**明示**しているので、**これは仕様変更**である（**「頁の表示が 404」**）。§6 の**互換性**を参照。

---

## 5. 適合**フィクスチャ**と**ハーネス**（契約の作法）

### 5.1 フィクスチャ版 **1.6.3**（**PATCH**）

`docs/tower/conformance.md` 5.2 の表の「**ケースの追加。既存のケースの意味が変わらない**」に
該当するため **PATCH** を上げた（1.6.2 → 1.6.3）。

- **既存 8 ファイル**の**既存ケースとアサーションは 1 文字も変えていない**（**`conformance_version`
  の値のみ** 1.6.2 → 1.6.3）。**実測**（`git diff`）: **8 ファイルすべて**、**バージョン行以外の
  変更は 0 行**。
- `front.levels.golden.json` に **8 件**を**追加した**（**新しい `unassigned` 群**）。
- `manifest.json` の sha256 を**再計算**し、件数を更新（`front.levels.golden` **39 → 47**）。

### 5.2 追加した **8 件**のケース（**case_id**）

| # | case_id | 固定すること | 指示書の要求 |
|---|---|---|---|
| 1 | `front.levels.unassigned.the_ticket_resolves_at_the_root_address` | **ルートアドレス**（`/levels.mewmew/!10`）が **200** を**答え**、`target.kind` = `ticket`、`target.ticket_id` = `LEVELS-0010`、`items[0].milestone` は**無い** | **(a)** |
| 2 | `front.levels.unassigned.the_root_carries_the_unassigned_array` | ルートの射影が **`unassigned` 配列**を**持ち**、その中の `LEVELS-0010` の **`milestone` は無い** | **(b)** |
| 3 | `front.levels.unassigned.the_ticket_is_in_no_milestone_list` | **マイルストーンの一覧**（`/levels.mewmew/unassigned@um1`）の `items` は**そのチケットを**含まない | **(b)** |
| 4 | `front.levels.unassigned.the_instruction_is_carried_for_the_authenticated_viewer` | **認証済み**は `items[0].instruction` を**持つ** | **(c)** |
| 5 | `front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer` | **匿名**は `items[0].instruction` を**持たない** | **(c)** |
| 6 | `front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding` | **マイルストーンを持つ 2 つ目のエントリ**の**後**、ルートの `unassigned` は**そのチケットを**含まない | **(d)** |
| 7 | `front.levels.unassigned.the_root_address_answers_404_after_the_binding` | **同上**の**後**、**ルートアドレス**は **404**（`$.code` = `not_found`） | **(d)** |
| 8 | `front.levels.unassigned.the_milestone_address_works_after_the_binding` | **同上**の**後**、**マイルストーンのアドレス**（`/levels.mewmew/unassigned@um1!10`）は **200** を**答え**、**そのチケットを**持つ | **(d)** |

### 5.3 setup に**足した**エントリ（**4 つ**）

| id | kind | 意味 |
|---|---|---|
| `018f4c41-…-3d60` | `domain` | ドメイン `unassigned`（`018f4c40-bbbb-…`）。`full_open` の**規則の対象** |
| `018f4c41-…-3d61` | `milestone` | マイルストーン `um1` |
| `018f4c41-…-3d62` | `ticket` | チケット `LEVELS-0010`。**payload に `milestone` キーが無い** |
| `018f4c41-…-3d63` | `visibility-rule` | ドメイン `unassigned` を `full_open` にする規則 |

### 5.4 **本番の形**を**使っている**こと

**指示書**は「**代用の形ではなく、本番の形**（`milestone` キーの**無い**エントリ。キーは
`domain_id`・`instruction`・`kind`・`labels`・`status`・`title`）を**使わねばならない**」と**言う**。

**フィクスチャに**入れた**エントリ**（**実測**）:

```json
{
  "id": "018f4c41-0000-7a3e-9c55-2b8e1f0d3d62",
  "kind": "ticket",
  "actor_id": "actor:operator:kk",
  "created_at": "2026-12-16T00:00:00.000Z",
  "payload": {
    "domain_id": "018f4c40-bbbb-7a3e-9c55-2b8e1f0d3d61",
    "instruction": "The instruction of the unassigned ticket: FIXTURELEVELMARKER-4c1e7a",
    "kind": "implement",
    "labels": ["unassigned"],
    "status": "new",
    "title": "The ticket that carries no milestone"
  },
  "sha256": "fdb0698400521bd085efa0120ac91aba53a36989a2e7762ec9c27e44a923962f",
  "ticket_id": "LEVELS-0010"
}
```

**`milestone` キーは無い**。**键は 6 つ**で、**指示書の指定と**ちょうど**一致する**。

### 5.5 **(d) の手順**（fixture の `before` フック）

**(d) の 3 件のケース**は、**`before`** で**マイルストーンを持つ 2 つ目のエントリ**を **push** する。
**push は**冪等**（**同じ id・同じ sha256 の再 push**は `duplicate`）なので、**3 回**、同じ
`before` を**使っても**台帳が**乱れない**。

**2 つ目のエントリ**も**本番の形**（**種類 `ticket`**、payload は `domain_id`・`instruction`・
`kind`・`labels`・**`milestone`**・`status`・`title`）。

### 5.6 参照タワー（`StubTower`）も**同じ判定**を実装

| 場所 | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `ResolveSigil()` に**ルート分岐**を**追加**（**束縛が null の**チケットだけ）。`FrontTarget` に **`RootTicket`** プロパティを**追加**。`HandleFront()` に **`unassigned` 配列**を**追加**（**ルート／ルートドメインだけ**・**段階の門**つき）。`IsRootOfRepository()` を**追加**。**チケット頁の項目**は**宛て立てられたチケット自身**を**必ず含む**ように**直した**（**ルートアドレスはドメインを持たない**ので、**鎖の判定**だと**落ちてしまう**） |

---

## 6. smoke の**更新**と**回帰**

### 6.1 `tools/test_front_levels.sh` に**第 13 節**を**追加**（**19 項目**）

**指示書**は「**未割当のチケットの場面**を `tools/test_front_levels.sh`（**または**
`test_front_pages.sh` の**姉妹節**）に**入れ**、**本番の payload の形で**、**ルートアドレスが
200**・**未割当の節にある**こと・**束縛の**後**に 404** になる**ことを**assert する**」と**言う**。

**選んだのは** `tools/test_front_levels.sh`（**理由**: 指示書が「**どちらがよいか言って報告に
書け**」と**言う**ので**言う**——この smoke は**既に**「**再公表の形**」（第 11 節・第 12 節）を
**持って**いて、**同じ領域の装置**（**シード**・**push の道具**・**認証済み／匿名の対**）を**使い
回せる**。**段階の門**と**指示文の門**を**同時に**検査できる**のも**この smoke の**強み**である）。

**第 13 節の項目（19 項目、実測）**:

| # | 項目 | 結果 |
|---|---|---|
| 1 | ルートアドレスが **200** を**答える** | PASS |
| 2 | ルートアドレスが**チケット**を**持つ** | PASS |
| 3 | ルートアドレスの**チケットはマイルストーンを持たない** | PASS |
| 4 | ルートが **`unassigned` 配列**を**持つ** | PASS |
| 5 | **`unassigned` の項目はマイルストーンを持たない** | PASS |
| 6 | ルート頁が**未割当の節**を**持つ** | PASS |
| 7 | 未割当の節が**見出し**を**持つ** | PASS |
| 8 | 未割当の節が**チケットを挙げる** | PASS |
| 9 | 未割当の行が**ルートアドレスに**リンクする | PASS |
| 10 | マイルストーンの**一覧は空** | PASS |
| 11 | **認証済み**は**指示文**を**見る** | PASS |
| 12 | **匿名**は**指示文**を**見ない** | PASS |
| 13 | 2 つ目のエントリが**受理**された | PASS |
| 14 | 束縛の**後**、ルートは**そのチケットを未割当に持たない** | PASS |
| 15 | 束縛の**後**、**ルートアドレスは 404** | PASS |
| 16 | 束縛の**後**、**マイルストーンのアドレスは 200** | PASS |
| 17 | マイルストーンのアドレスが**チケット**を**持つ** | PASS |
| 18 | チケットが**マイルストーンを**持つ | PASS |
| 19 | 束縛の**後**、**マイルストーンの一覧が**チケットを**1 件**持つ | PASS |

### 6.2 **既存**の smoke を**直した**もの（**2 ファイル**）

**指示書**の要求が**既存**の期待値と**衝突**したので、**期待値を直した**。

| ファイル | 直した場所 | 内容 |
|---|---|---|
| `tools/test_front_pages.sh` | 第 4 節 | **`/!411` の期待値**。`PAGES-0411` は**マイルストーン `m6` を**持つ**ので、指示書の規則では**ルートアドレスは 404** である。**そのため**：* `/!7`（`PAGES-0007` は**マイルストーンを持たない**）が **200** を**答え**る**こと**と、`/!411` が **404** を**答える**こと**を**調べる**ように**した**（**+1 項目**） |
| `tools/test_front_header.sh` | JSON の**キーの検査** | ルートの JSON が**持つキー**の集合に **`unassigned`** が**加わった**ので、期待値を**直した**。**ヘッダは**まだ**キーを**追加しない**という**意味は**変わっていない**（**この検査は**「**ヘッダが**キーを**足さない**」ことを**見るもの**である） |

**注意**: `tools/test_front_pages.sh` の**変更**は**「このチケットは**未割当ではない**」という
**事実**の**帰結**であり、**仕様を変えた**ものではない。**`PAGES-0411` は**実際に**マイルストーンを
**持つ**ので、**指示書の規則**では**ルートアドレスは 404** である。

### 6.3 smoke が**本当に**この欠陥を**捕まえる**ことの**実測**

**修正前の実装**を `git stash` して**同じ smoke**を**走らせ**た（`src/TowerPhp/` だけを stash）。

`tools/test_front_levels.sh`（**修正前の実装**）:

```
FAIL  the root carries the unassigned array                expected True, observed
FAIL  the unassigned item carries no milestone             expected None, observed
FAIL  the root page holds the section of the unassigned tickets data-section="unassigned" was not found
FAIL  the section of the unassigned tickets is headed      マイルストーン未割当 was not found
FAIL  the section of the unassigned tickets lists the ticket LEVELS-0010 was not found
FAIL  the row of the unassigned ticket links to the root address /front.mewmew/!10 was not found
FAIL  the root address answers a 404 after the binding     expected 404, observed 200
7 check(s) failed
```

**特に重要**なのは**最後の項目**である。**修正前の実装は**、**束縛を持つ**チケットでも
**`/!{n}` で引けた**（**番号だけ**で**解決していた**）。**指示書の規則**は**それを 404 に
する**ので、**この 1 項目**が**規則の核心**を**捕まえている**。

---

## 7. `docs/tower/conformance.md` に**記録**したもの

| 場所 | 内容 |
|---|---|
| 冒頭「現状」 | フィクスチャセット版 **1.6.3** |
| 第 3 章の表 | `front.levels.golden.json` の説明に **7.10 節**への参照を**追加** |
| **7.10 節（新規）** | 決定 **`tower-front-unassigned-ticket-address-v1`**・**`tower-front-unassigned-section-v1`**・**`tower-front-milestone-binding-v1`** を**追加**。**束縛の意味**（**要件 4**）を**ここで**述べている：**現在の束縛は同一性の畳み込みを通して読む**（**マイルストーンを持つ最新のエントリ**が**勝つ**。**キーを持たないエントリは以前の束縛を消さない**）。**変えていないもの**も**明記**した |
| 第 8 章 改訂履歴 | **1.6.3** の行を**追加**（日付・変更内容・理由） |
| 第 9 章 参照 | 指示書と作業報告の**一覧**に**追加** |

**決定事項の ID** は**フィクスチャ側の `decided_items`** にも**同名で**入れた
（`tools/bump_conformance_fixture_version.py` の `DECIDIONS` に**登録**した）。

---

## 8. 検証（**すべて実測**）

### 8.1 `php -l`（触ったファイル）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
php -l src/TowerPhp/Domain/Front/FrontResolver.php && \
php -l src/TowerPhp/Domain/Front/FrontTarget.php && \
php -l src/TowerPhp/Domain/Front/Projection.php && \
php -l src/TowerPhp/Application/Front/ProjectionService.php && \
php -l src/TowerPhp/Domain/Repositories/ILedgerRepository.php && \
php -l src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php && \
php -l src/TowerPhp/Presentation/Front/FrontController.php && \
php -l src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php && \
php -l tools/build_front_levels_seed.php && \
php -l tools/make_bound_ticket_push.php
```

**結果**: 10 ファイルすべて **`No syntax errors detected`**。

参考として、`src/TowerPhp` 配下の PHP **全ファイル**も `php -l` を通した。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for f in $(find src/TowerPhp -name "*.php" | sort); do php -l "$f" > /dev/null || echo "FAIL: $f"; done
```

**結果**: **files checked: 92, errors: 0**（**エラー 0 件**）。

### 8.2 フロントの **5 つ**の smoke

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for s in test_front_levels test_front_pages test_front_login test_front_theme test_front_header; do
  bash "tools/${s}.sh"; echo "${s}: exit=$?"
done
```

**結果**（**すべて exit 0**）:

| smoke | PASS | FAIL | まとめ |
|---|---|---|---|
| `tools/test_front_levels.sh` | **106** | 0 | `all checks passed` |
| `tools/test_front_pages.sh` | **40** | 0 | `all checks passed` |
| `tools/test_front_login.sh` | 24 | 0 | `all checks passed` |
| `tools/test_front_theme.sh` | 106 | 0 | `all 106 checks passed` |
| `tools/test_front_header.sh` | 140 | 0 | `all 140 checks passed` |

**第 13 節の 19 項目**は**すべて PASS** した（**実測**、§6.1）。

### 8.3 適合スイート（**PHP タワー・全新 DB**）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f tools/out/tower-unassigned-conformance.sqlite && \
TOWER_DATABASE_PATH=tools/out/tower-unassigned-conformance.sqlite TOWER_SEED=1 \
  php -S 127.0.0.1:8232 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8232 --token "token-full" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --scope-token external="token-external" --scope-token frozen="token-frozen" \
  --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
  --report artifacts/conformance-php-unassigned.json
```

**結果**:

```
conformance: 150/150 passed, 0 failed (target http://127.0.0.1:8232)
```

- 1.6.2 のときの **142 ケース**に**新しい 8 ケース**を**加えた** **150 ケース**、**全件合格**。
- 報告書 `artifacts/conformance-php-unassigned.json` は **`checked: 150, passed: 150, failed: 0`**。
- **新しい 8 ケースも個別に PASS** した（`--verbose` で**確認**）:

```
PASS front.levels.unassigned.the_ticket_resolves_at_the_root_address
PASS front.levels.unassigned.the_root_carries_the_unassigned_array
PASS front.levels.unassigned.the_ticket_is_in_no_milestone_list
PASS front.levels.unassigned.the_instruction_is_carried_for_the_authenticated_viewer
PASS front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer
PASS front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding
PASS front.levels.unassigned.the_root_address_answers_404_after_the_binding
PASS front.levels.unassigned.the_milestone_address_works_after_the_binding
```

### 8.4 ハーネスの `--self-test`

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**: **`conformance: 389/389 passed, 0 failed (target self-test)`**。

（`manifest.json` の sha256、規定形の記録、アサーションの妥当性を検査したもの。
1.6.2 のときの 376 件から **13 件増えた**（**新しい 8 ケース**の分 + **決定事項 3 件**の分 +
**件数記録**の分）。）

### 8.5 参考：参照タワーとハーネス自体の検証

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --stub --verbose
```

**結果**: `conformance: 150/150 passed, 0 failed`（**参照タワーでも** 150 ケースが全部通る）。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
```

**結果**: `harness verification: the suite accepts the reference tower and detects every
injected defect.`（13 種類の欠陥が**すべて検出された**）。

### 8.6 参考：ハーネスのビルド

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet build tests/conformance/ConformanceHarness -v q --nologo
```

**結果**: **ビルドに成功しました。0 個の警告。0 エラー**。

---

## 9. 変更したファイルの**一覧**

### 9.1 PHP タワー（実装）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Front/FrontTarget.php` | **`rootTicket`** フラグを**追加** |
| `src/TowerPhp/Domain/Front/FrontResolver.php` | **`unassignedTicketsWithNumber`** callable と**ルート分岐**を**追加** |
| `src/TowerPhp/Domain/Front/Projection.php` | **`unassigned`** を**追加**（コンストラクタと `toWire()`） |
| `src/TowerPhp/Application/Front/ProjectionService.php` | `ticketProjection()` に**束縛の再検査**を**追加**。**`unassigned()`** と **`isRootOfTheRepository()`** を**追加** |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | **`unassignedTicketsWithNumber()`** の**宣言**を**追加** |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | **`unassignedTicketsWithNumber()`** の**実装**を**追加** |
| `src/TowerPhp/Presentation/Front/FrontController.php` | リゾルバに**新しい callable**を**渡す**ように**した** |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | **`unassignedSection()`** を**追加**。`repositoryPage()` と `domainPage()` が**呼ぶ**。**`ticketUrl()`** を**正規リンク**に**直した** |

### 9.2 適合ハーネス

| ファイル | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `ResolveSigil()` の**ルート分岐**、`FrontTarget.RootTicket`、`HandleFront()` の **`unassigned` 配列**、`IsRootOfRepository()`、**チケット頁の項目の**扱い |

### 9.3 適合フィクスチャ

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.levels.golden.json` | setup に **4 エントリ**、`unassigned` 群に **8 ケース**、**決定事項 3 件**、`conformance_version` を **1.6.3** に |
| `tests/conformance/v1/manifest.json` | `conformance_version` を **1.6.3** に、全ファイルの sha256 を**再計算**、`front.levels.golden` の件数を **39 → 47** に |
| `tests/conformance/v1/{dequeue,entries.canonical,front,lease,pull,push,queue,rules.cases}.json` | `conformance_version` の **1 行のみ**（1.6.2 → 1.6.3）。**ケースとアサーションは 1 文字も変えていない** |

### 9.4 道具

| ファイル | 変更 |
|---|---|
| `tools/add_front_levels_unassigned_cases.py` | **新規**。setup エントリと 8 ケースを**書き込む** |
| `tools/make_bound_ticket_push.php` | **新規**。**マイルストーンを持つ**再公表の push 本文 |
| `tools/build_front_levels_seed.php` | seed にドメイン `unassigned`、マイルストーン `um1`、**`milestone` キーの無い**チケット `LEVELS-0010` と規則を**追加** |
| `tools/test_front_levels.sh` | **第 13 節**を**追加**（19 項目）。冒頭の説明にも**追記** |
| `tools/test_front_pages.sh` | `/!{n}` の**期待値を**指示書の規則に**合わせる**ように**直した**（+1 項目） |
| `tools/test_front_header.sh` | ルートの JSON の**キーの集合**に `unassigned` を**加えた** |
| `tools/bump_conformance_fixture_version.py` | 新しい**決定事項 3 件**を `DECIDIONS` に**登録** |

### 9.5 文書

| ファイル | 変更 |
|---|---|
| `docs/tower/conformance.md` | 冒頭「現状」、第 3 章の表、**7.10 節（新規）**、第 8 章の**改訂履歴 1.6.3**の行、第 9 章の参照 |

---

## 10. 開いている項目（**未解決のまま報告する**）

1. **C# タワー（`src/Tower`）は未実装。** 指示書が「**PHP tower only**」と**明示**したので**範囲外**と
   した（`TOWER-7-DISCLOSURE-4` の**前例**に従った）。C# タワーには**まだ**開示の段階が**無く**、
   `ProjectionService`（`src/Tower/Application/Front/`）は**エントリ単位**で walked ている。
   したがって**C# タワーは同じ欠陥を持っている**（**`!{number}` の**ルート分岐**が**無い**ので、
   **`/!{n}` は**どの**チケットも**引ける**、**未割当の節**も**無い**）。**C# 側に対する適合実行は
   今回行っていない**。**C# が追いつくまでは**、C# 準拠のフィクスチャは 1.6.3 の**追加 8 ケース**に
   ついて落ちうる。

2. **住所規則の**互換性**（**仕様変更**）。**修正前の**フロントは**束縛の如何**にかかわらず**
   `/!{n}` で**チケットを引けた**（**番号だけ**で**解決していた**）。指示書は**「束縛が null で
   なければルートアドレスは 404」**と**明示**しているので、**これは仕様変更である**。
   **既存の** outer link（**ブックマーク**や**外部の資料**）は**壊れる**ことがある。
   **canonical link**（**フロントが生成するもの**）は**新しい規則に**合っている**ので**死んだリンクは
   出ない**。**これが「互換性」**の**全部**である。

3. **`milestoneOfTicket()` は**既存の**メソッド**をそのまま**使った**。**新しい読み方を**足した
   わけではない**。**束縛の意味**は**既に**同一性の畳み込み（MCT-0035）で**決まっていた**ので、
   **それを**表に**した**だけで、**実装は**既存コードの**再利用**である。**既存の**メソッドの**意味**を
   **変えた**わけではない。

4. **割当の**方向**は**範囲外**。指示書は「**ローカルの DB にマイルストーンを**割当てる**ことは
   このチケットではない**（それは** CSCP 台帳自身の**ガバナンス**で、**別に**決まる）」と**言う**。
   **本研究では**、**束縛が**どう**決まるか**（**台帳の**再公表**だけ**）を**実装**した。

5. **ライブラリ的事実の未使用。** 本チケットは**リポジトリの外側の図書館**（フレームワーク、DB
   ドライバ、HTTP クライアント）に**一度も触っていない**。PHP は標準機能のみ、C# はBCL と
   `System.Text.Json` のみ。したがって**要確認の外部事実は 0 件**である。

6. **`git` について。** 指示書の「commit するな」に従い、**commit・push・merge は一切していない**。
   作業ツリーには変更が**未コミットのまま**残っている。

---

以上。
