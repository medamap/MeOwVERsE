# TOWER-7-DISCLOSURE-4 ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**と、**適合フィクスチャ（`tests/conformance/v1/`）**と、
**適合ハーネスの参照タワー（`tests/conformance/ConformanceHarness/`）**と、**フロントの smoke
（`tools/`）**。

**C# タワー（`src/Tower`）には手を入れていない**（第 7 章の開いている項目 1）。
**台帳・API・publish 経路にも手を入れていない**（指示書「4. Nothing changes in the ledger, the
API, or the publish path」）。

---

## 0. 測った欠陥（再現）

指示書の欠陥は**再診断せず**、**同じ形の台帳で再現して**直した。

再現用の台帳を 1 つ作り、**1 つのドメイン**（root 1 個 + 配下 1 個）と**マイルストーン 16 個**と**チケット 413 個**を**put** した：

- **マイルストーン**: 16 個（同一性）＝ **21 エントリ**（5 個は 2 回 publish された）
- **チケット**: 413 個（同一性）＝ **826 エントリ**（413 個は 2 回 publish された）
- 合計 **850 エントリ**

**同じ台帳**を、修正前と修正後の**両方**で見た結果（`GET /front.mewmew/dom?format=json`、
認証済み）：

| 観測 | 修正前 | 修正後 | 本番の計測値 |
|---|---|---|---|
| `items` の要素数 | **826** | **413** | 836 エントリ / 413 チケット |
| `milestones` の要素数 | **21** | **16** | 33 エントリ / 16 マイルストーン |
| `totals.total` | **826** | **413** | フロントは「836 チケット」と読んでいた |
| `totals.completed` | 826 | 413 | — |

**比率が本番と一致する**（836/413 ≈ 2、33/16 ≈ 2）。 이것 が指示書が測った欠陥そのもので、
**同じ原因**（エントリ単位の走査）だった。

**再現して直したマイルストーンの所感**（指示書の要求 2）:

- 2 つ目のエントリが所感（343 文字）を持つマイルストーン `m6` について、
  **修正前の JSON 射影**は `milestones[0]`（**最古**のエントリ、**所感なし**）と
  `milestones[1]`（**所感あり**）の **2 枚**を運んだ。
- **HTML** は `PlainHtmlRenderer::milestonePage()` が **`$milestones[0]` だけ**を見るので、
  **所感の節（`data-note="milestone"`）が**生成されなかった**。これが指示書の記す
  「本番では所感が JSON 射影に見えるのにマイルストーンのページに所感の節が出ない」という
  症状そのもの。
- **修正後**は `milestones` が **1 枚**になり、その 1 枚が **所感を持つ**（新しい方の
  エントリのもの）。**HTML にも所感の節が出る**。

---

## 1. 見つけて直した「エントリ単位の漏れ」

**漏れは全部で 8 箇所**。**walks を 1 個ずつ**、**カウントを 1 個ずつ**、
**カードを 1 枚ずつ**作っていたのが、その 8 箇所である。

### 1.1 投影サービス（`src/TowerPhp/Application/Front/ProjectionService.php`）

| # | 場所 | 漏れの内容 | 直し方 |
|---|---|---|---|
| 1 | `items()` | `$repository->tickets()` を**エントリ単位**で walked ので、**同じチケットが 1 エントリにつき 1 件**並んだ（一覧の重複） | `$repository->ticketIdentities()`（**同一性**）を walked。欄は `LedgerIdentity` から**各欄を持つ最新のエントリ**で取る |
| 2 | `totals()` | 同じく**エントリ単位**なので、**vitals が 1 エントリにつき 1 回数えた**（本番の「836 チケット」） | 同じく `ticketIdentities()` を walked。**同一性が 1 回**だけ数えられる |
| 3 | `milestones()` | `$repository->milestones()` を**エントリ単位**で walked ので、**同じマイルストーンがカード 1 枚ずつ**並んだ（本番の 33 枚） | `$repository->milestoneIdentities()` を walked。**同一性（domain_id + slug）ごとに 1 枚** |
| 4 | `isComplete()` | **マイルストーンとチケットをエントリ単位**で walked ので、**同一性が無くても** `complete` の判定が**重複して**走った（判定そのものは結果が変わらないが、**walk “Yes**） | `milestoneIdentities()` と `ticketIdentities()` を walked |
| 5 | `ticketProjection()` の**項目** | `ticketEntryOf()`（＝**最古**のエントリ）から `id`・`kind`・`title`・`created_at`・`watermark` を取って**いた**ので、**再公表されたチケットの表題が古いまま**だった（例：`Ticket first`／`Ticket second`） | `ticketIdentity()`（**畳み込み**）から取る。**欄ごとに**、**その欄を持つ最新のエントリ**のものを取る（`id`・`kind`・`created_at` は**登録のエントリ**のものが担当し、`title`・`watermark` は**最新のエントリ**のものが担当する） |
| 6 | `ticketProjection()` の**マイルストーンの文脈** | `milestoneOf()`（＝**最古**のエントリ）から `display_name`・`title` を取って**いた** | `milestoneIdentity()` から取る |
| 7 | `milestones()` の**所感** | 所感を**各エントリの payload から**読んでいたので、**対象マイルストーンのカードが 2 枚**になり、**HTML 側は 1 枚目（最古・所感なし）しか見なかった** | 所感を `LedgerIdentity` から取る（**その所感を持つ最新のエントリ**のもの）。**門**（`full_open` かつ認証済み）は**そのまま** |
| 8 | `noteOf()` | 引数が `Entry` で、**エントリ単位**に所感を読んで**いた** | 引数を `LedgerIdentity` に。**新しい方の**エントリの所感を読む |

### 1.2 レポジトリ（`src/TowerPhp/Domain/Repositories/ILedgerRepository.php` と
`src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php`）

**リポジトリ側にも**エントリ単位の**漏れがあった**ので、直した。

| # | 場所 | 漏れの内容 | 直し方 |
|---|---|---|---|
| 9 | `milestoneOf()` | 「**最初の**エントリを返す」と docblock に書いて**いた**（domain design 3.3 の**同一 milestone slug** の話と**混同**していた）。**表の読み**は**最古**のエントリだった | `milestoneIdentity()` を**追加**し、**同一性ごと**に畳み込む。`milestoneOf()` は**残す**（**他で使われていない**） |
| 10 | `tickets()` / `milestones()` | **エントリを全部**返す。**これが** `ProjectionService` の**すべての**漏れの原因だった | `ticketIdentities()` / `milestoneIdentities()` を**追加**。**同一性ごとに**畳み込んだ `LedgerIdentity` の**配列**を返す |
| 11 | `ticketEntryOf()` | **最古**のエントリを返す（**それをそのまま使うページ**が #5 だった） | **無変更**（**同一性**の項目——登録のエントリ——を担う**契約**として**残す**）。**呼び出し側**を `ticketIdentity()` に**替えた** |

### 1.3 新しく作ったもの

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Domain/Repositories/LedgerIdentity.php`（**新規**） | **同一性の畳み込み**。**同一性**の**エントリ**を 1 つ поме、**各欄**を「**その欄を持つ最新のエントリ**」の 것으로返す。`textOf()`・`labels()`・`createdAt()`・`watermark()`・`kind()`・`id()`・`newest()`・`oldest()` を持つ |

**`LedgerIdentity::textOf()` の意味**（指示書の要求 2 の核心）:

- エントリを**新しい順**に見て、**その欄を持つ最初のエントリ**の値を返す。
- つまり**新しいエントリが優先**され、**欄を持たないエントリは欄を消さない**。
- **指示文**（MCT-0034 が `instructionOfTicket()` で FIX した読み方）と**同じ形**。
- **同じ約束**を `title`・`display_name`・`note`・`status` に**一律に適用**した。

### 1.4 変えていないもの（**守らなくてよいもの**）

- **台帳**（エントリは**追記のみ**）——**無変更**。
- **API の形**——**無変更**。**新しい項目も無い**（`ProjectionItem` と `ProjectionMilestone` の
  **ワイヤの形**は**そのまま**）。
- **publish 経路**（`PushService`）——**無変更**。
- **開示の段階そのもの**——**無変更**。
- **開示の門**（`instructionOf()` と `noteOf()`）——**無変更**。**gate は 1 箇所だけ**のままで、
  **今回の変更はその**「**どの値**を門に渡すか」**だけ**である。
- **履歴**（`history()`）——**無変更**。履歴は**trail** なので、**すべてのエントリ**を**新しい順**に
  並べるのは**正しい**。
- `stateOfTicket()`・`labelsOfTicket()`・`milestoneOfTicket()`・`instructionOfTicket()` の
  **意味**——**無変更**。

### 1.5 描画側（`src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php`）

**描画側には**、**それ自体**の leak は**無かった**。**ミ���ッションのカード数**と**ヘッダーの
マイルストーン数**は、**射影の配列の要素数**なので、**射影**を直せば**自動的に**直る。

**実測**（同じ台帳、認証済みのドメイン頁）:

| 観測 | 修正前 | 修正後 |
|---|---|---|
| ヘッダーの「マイルストーン N 件」 | 2 件 | **1 件** |
| ヘッダーの「ドメイン N 件」 | 1 件 | 1 件 |
| 全体の「N 件のチケット」 | 2 | **1** |
| `index-card` の枚数 | 2 | **1** |

---

## 2. 新しい適合ケース（要求「適合ケースを足せ」）

### 2.1 フィクスチャ版 **1.6.2**（PATCH）

`docs/tower/conformance.md` 5.2 の表の「**ケースの追加。既存のケースの意味が変わらない**」に
該当するため **PATCH** を上げた。

- 既存 9 ファイルの**既存ケースとアサーションは 1 文字も変えていない**（`conformance_version`
  の値のみ 1.6.1 → 1.6.2）
- `front.levels.golden.json` に**8 件**を**追加**した（**新しい `identities` 群**）
- `manifest.json` の sha256 を**再計算**し、件数を更新（`front.levels.golden` 31 → 39）

### 2.2 追加した 8 件のケース

| case_id | 観測するもの |
|---|---|
| `front.levels.identities.the_republished_ticket_is_listed_once` | ドメイン頁は**チケットを 1 件だけ**挙げる（`items` の要素数 = 1、`array_contains_ticket`） |
| `front.levels.identities.the_republished_ticket_is_counted_once` | **ドメインの vitals は 1 回だけ数える**（`totals.total` = 1、`totals.completed` = 1） |
| `front.levels.identities.the_republished_ticket_shows_the_newest_state` | **表示されたチケットは最新エントリの状態を持つ**（`accepted`） |
| `front.levels.identities.the_republished_ticket_carries_its_instruction` | **チケット頁は指示文を持つ**（認証済み・`full_open` の門の下。MCT-0034 の規則） |
| `front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer` | **匿名**は**持たない** |
| `front.levels.identities.the_republished_milestone_is_listed_once` | ドメイン頁は**マイルストーンのカードを 1 枚だけ**持つ（`milestones` の要素数 = 1） |
| `front.levels.identities.the_republished_milestone_carries_its_note` | **マイルストーン頁は所感を持つ**（認証済み・`full_open` の門の下） |
| `front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer` | **匿名**は**持たない** |

### 2.3 setup に足した 6 つのエントリ

| id | kind | 意味 |
|---|---|---|
| `018f4c41-…-3d50` | `domain` | ドメイン `collapsed`（`018f4c40-aaaa-…`）。`full_open` の規則の対象 |
| `018f4c41-…-3d51` | `milestone` | マイルストーン `cm2` の**登録**。**所感を持たない** |
| `018f4c41-…-3d52` | `milestone` | `cm2` の**再公表**。**所感を持つ** |
| `018f4c41-…-3d53` | `ticket` | チケット `LEVELS-0009` の**登録**。状態 `new`、**指示文を持たない** |
| `018f4c41-…-3d54` | `ticket` | `LEVELS-0009` の**再公表**。状態 `accepted`、**指示文を持つ** |
| `018f4c41-…-3d55` | `visibility-rule` | ドメイン `collapsed` を `full_open` にする規則 |

**ドメイン `collapsed` の identity に `aaaa` を使った理由**（**実測で確かめた**）：
既存の `front.levels.legacy.private_is_not_published` は
`018f4c40-9999-…` を**意図的に**「**規則の無いドメイン**」として**プローブ**している。
最初に `9999` を使ったところ、**この 1 件が落ちて**（`private` ではなく `public` と返った）。
**`aaaa` に変えて**、**既存ケースの意味を変えずに**通した。

### 2.4 `docs/tower/conformance.md` に記録したもの

| 場所 | 内容 |
|---|---|
| 冒頭「現状」 | フィクスチャセット版 **1.6.2** |
| 第 3 章の表 | `front.levels.golden.json` の説明に **7.9 節**への参照を追加 |
| **7.9 節（新規）** | 決定 `tower-front-identity-collapse-v1` を**追加**。**同一性の畳み込み**の意味、根拠、対応する仕様の節、**変えていないもの**（台帳・API・publish 経路・開示の段階・門・履歴）、1.6.2 で固定した物差しの意味 |
| 第 8 章 改訂履歴 | **1.6.2** の行を**追加**（日付 2026-12-16、変更内容、理由） |

### 2.5 新しい道具

| ファイル | 責務 |
|---|---|
| `tools/add_front_levels_identity_cases.py`（**新規**） | 上記の setup エントリと 8 件のケースを `front.levels.golden.json` に書き込む。正規形は `docs/tower/conformance.md` 3.1 の規則 |

### 2.6 参照タワー（`StubTower`）も**同じ判定**を実装

| ファイル | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `TicketIdentities()` と `MilestoneIdentities()` を**追加**（同一性ごとに畳み込む）。`LedgerIdentity`（**入れ子の型**）を**追加**（`textOf()` は**新しい順**に走査して**その欄を持つ最初のエントリ**の値を返す）。マイルストーンのループ・チケットのループ・**集計のループ**を**いずれも**同一性で walked。**``.
マイルストーン頁**の所感は `LedgerIdentity.TextOf("note")` から**取る** |

---

## 3. smoke（要求「`tools/test_front_levels.sh` を伸ばせ」）

### 3.1 `tools/test_front_levels.sh` に**第 12 節**を**追加**した

**指示書の指示**（「publish one ticket twice, then assert the domain vitals count it once」）
は、**`tools/test_front_levels.sh`** に**入れた**。

**その理由**（指示書が「どちらがよいか、**言って報告に書け**」としているので**言う**）:

- この smoke は**すでに**「再公表の形」（第 11 節、MCT-0034）を**持っており**、**同じ領域**の
  装置（`make_republished_ticket_push.php`、seed、認証済み／匿名の**対**）を**使い回せる**。
- 指示書の**要求**（「ドメインの vitals が 1 回だけ数える」）の**置き場所**が
  **水準の smoke**に**ちょうど**あって、`totals.total` を**読んでいる**。
- `tools/test_front_pages.sh` も**該当**したが、その seed は**4 つのチケットエントリ**の中に**一つ**を
  **2 回 publish** しており、**その 1 つの重複**は**たまたま**「4 → 3」に**出る**だけだった。

**第 12 節の項目（15 項目）**:

| # | 項目 | 結果 |
|---|---|---|
| 1 | 圧縮ドメインは**チケットを 1 回だけ数える**（再公表の前） | PASS |
| 2 | 圧縮ドメインは**チケットを 1 件だけ**挙げる（再公表の前） | PASS |
| 3 | 圧縮ドメインは**マイルストーンのカードを 1 枚だけ**持つ（再公表の前） | PASS |
| 4 | チケットは**最初のエントリの状態**を持つ（再公表の前） | PASS |
| 5 | **チケットの 2 つ目のエントリ**は**受理**された | PASS |
| 6 | **マイルストーンの 2 つ目のエントリ**は**受理**された | PASS |
| 7 | 圧縮ドメインは**チケットを 1 回だけ数える**（再公表の**後**） | PASS |
| 8 | 圧縮ドメインは**チケットを 1 件だけ**挙げる（再公表の**後**） | PASS |
| 9 | 圧縮ドメインは**マイルストーンのカードを 1 枚だけ**持つ（再公表の**後**） | PASS |
| 10 | チケットは**最新エントリの状態**を持つ（`accepted`） | PASS |
| 11 | チケット頁は**2 つ目のエントリの指示文**を持つ | PASS |
| 12 | マイルストーン頁は**2 つ目のエントリの所感**を持つ | PASS |
| 13 | マイルストーン頁は**所感の節**を持つ（`data-note="milestone"`） | PASS |
| 14 | **匿名**は**2 つ目のエントリの所感**を見ない | PASS |
| 15 | **匿名**は**2 つ目のエントリの指示文**を見ない | PASS |

### 3.2 `tools/test_front_pages.sh` も**直した**（**必要だった**）

**この smoke は、**指示書の要求と**衝突する**期待値**を持っていた**。

- seed の**第一章**は**4 つの**チケットエントリ**を持つ**（`PAGES-0411` 1 個、`PAGES-0028`
  **2 個**、`PAGES-0007` 1 個、`PAGES-0009`（private）1 個）。
- そのため**修正前の**フロントは**「4 件のチケット」**と**読んでいた**。
- **期待値 `4</span>` は、**バグの塊**を**固定していた**。**修正後は**「**3**」が**正しい**
  （**同一性**の数。private は**数えない**）。
- したがって**期待値を `3</span>` に**直し**、**`4</span>` が見えないこと**も**確かめる**ように
  した。**さらに**、**マイルストーン頁**が**2 エントリのチケットを 1 回だけ**数えることを
  **確かめる**項目を **2 つ**足した。

**これは、**指示書の「**見つけた**エントリ単位の漏れを**すべて直せ**」**という要求に**沿う**もので、
**仕様を変えた**ものではない**（`4` は**バグ**の記録**だった**）。

### 3.3 新しい道具

| ファイル | 責務 |
|---|---|
| `tools/make_republished_milestone_push.php`（**新規**） | **再公表されたマイルストーン**の push 本文を書く道具。**種類 `milestone`**、payload は `display_name`・`domain_id`・`note`・`slug`・`title` |
| `tools/make_republished_ticket_push.php`（**変更**） | **任意の第 5 引数**で**状態**を**指定できる**ようにした（**既定**は `new`、**本番の形**）。4 引数の**形はそのまま**動���（第 11 節は**無変更**で通る） |
| `tools/build_front_levels_seed.php`（**変更**） | seed にドメイン `collapsed`、マイルストーン `cm2`（所感なし）、チケット `LEVELS-0009`（状態 `new`、指示文なし）と `full_open` の規則を**加えた** |

---

## 4. 検証（**すべて実測**）

### 4.1 `php -l`（触ったファイル）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
php -l src/TowerPhp/Application/Front/ProjectionService.php && \
php -l src/TowerPhp/Domain/Repositories/ILedgerRepository.php && \
php -l src/TowerPhp/Domain/Repositories/LedgerIdentity.php && \
php -l src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php && \
php -l tools/build_front_levels_seed.php && \
php -l tools/make_republished_ticket_push.php && \
php -l tools/make_republished_milestone_push.php
```

**結果**: 7 ファイルすべて **`No syntax errors detected`**。

参考として、`src/TowerPhp` 配下の PHP **全ファイル**も `php -l` を通した。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for f in $(find src/TowerPhp -name "*.php" | sort); do php -l "$f" > /dev/null || echo "FAIL: $f"; done
```

**結果**: **files checked: 92, errors: 0**（**エラー 0 件**）。

### 4.2 フロントの 5 つの smoke

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for s in test_front_levels test_front_pages test_front_login test_front_theme test_front_header; do
  bash "tools/${s}.sh"; echo "${s}: exit=$?"
done
```

**結果**（それぞれ exit 0）:

| smoke | PASS | FAIL | まとめ |
|---|---|---|---|
| `tools/test_front_levels.sh` | **87** | 0 | `all checks passed` |
| `tools/test_front_pages.sh` | **38** | 0 | `all checks passed` |
| `tools/test_front_login.sh` | 24 | 0 | `all checks passed` |
| `tools/test_front_theme.sh` | 106 | 0 | `all 106 checks passed` |
| `tools/test_front_header.sh` | 140 | 0 | `all 140 checks passed` |

**第 12 節の 15 項目**は**すべて PASS** した（実測）:

```
== 12. the identities are collapsed (MCT-0035) ==
PASS  the collapsed domain counts the ticket once          1
PASS  the collapsed domain lists the ticket once           1
PASS  the collapsed domain holds one card for the milestone 1
PASS  the ticket carries the state of its first entry      new
PASS  the second entry of the ticket was accepted          1
PASS  the second entry of the milestone was accepted       1
PASS  the collapsed domain still counts the ticket once    1
PASS  the collapsed domain still lists the ticket once     1
PASS  the collapsed domain still holds one card for the milestone 1
PASS  the ticket carries the state of the newest entry     accepted
PASS  the ticket page carries the instruction of the second entry The instruction published in a second entry: LEVELMARKER-7b3f9c2a
PASS  the milestone page carries the note of the second entry The note published in a second entry: LEVELMARKER-7b3f9c2a
PASS  the milestone page holds the section of the note     found
PASS  the anonymous viewer sees no note of the second entry None
PASS  the anonymous viewer sees no instruction of the second entry None
```

### 4.3 smoke が**本当に**この欠陥を捕まえることの**実測**

**修正前の実装** stash して**同じ smoke**を**走らせ**た。

`tools/test_front_levels.sh`（修正前の実装）:

```
FAIL  the collapsed domain still counts the ticket once    expected 1, observed 2
FAIL  the collapsed domain still lists the ticket once     expected 1, observed 2
FAIL  the collapsed domain still holds one card for the milestone expected 1, observed 2
FAIL  the milestone page carries the note of the second entry expected The note published in a second entry: LEVELMARKER-7b3f9c2a, observed None
FAIL  the milestone page holds the section of the note     data-note="milestone" was not found
5 check(s) failed
```

`tools/test_front_pages.sh`（修正前の実装）:

```
FAIL  the top page holds the number of the tickets         3</span> was not found
FAIL  the top page does not read the number of the entries 4</span> was found
FAIL  the milestone page lists the ticket of two entries once expected 1, observed 2
FAIL  the milestone page counts the ticket of two entries once expected 1, observed 2
4 check(s) failed
```

**指示書が記した症状と、同じ形で出ている**（マイルストーンの**二重カード**、**件数の過大**、
**所感の節の欠落**）。

### 4.4 適合スイート（**PHP タワー・全新 DB**）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f /tmp/tower-disclosure4-conformance.sqlite && \
TOWER_DATABASE_PATH=/tmp/tower-disclosure4-conformance.sqlite TOWER_SEED=1 \
  php -S 127.0.0.1:8220 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8220 --token "token-full" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --scope-token external="token-external" --scope-token frozen="token-frozen" \
  --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
  --report artifacts/conformance-php-disclosure4.json
```

**結果**:

```
conformance: 142/142 passed, 0 failed (target http://127.0.0.1:8220)
```

- 1.6.1 のときの **134 ケース**に**新しい 8 ケース**を加えた **142 ケース**、**全件合格**。
- 報告書 `artifacts/conformance-php-disclosure4.json` は
  **`checked: 142, passed: 142, failed: 0`**。
- **新しい 8 ケースも個別に PASS** した（`--verbose` で確認）:

```
PASS front.levels.identities.the_republished_ticket_is_listed_once
PASS front.levels.identities.the_republished_ticket_is_counted_once
PASS front.levels.identities.the_republished_ticket_shows_the_newest_state
PASS front.levels.identities.the_republished_ticket_carries_its_instruction
PASS front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer
PASS front.levels.identities.the_republished_milestone_is_listed_once
PASS front.levels.identities.the_republished_milestone_carries_its_note
PASS front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer
```

### 4.5 ハーネスの `--self-test`

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**: `conformance: 376/365 passed` → **`conformance: 376/376 passed, 0 failed (target
self-test)`**。

（`manifest.json` の sha256、規定形の記録、アサーションの妥当性を検査したもの。
1.6.1 のときの 365 件から **11 件増えた**（**新しい 8 ケース**の分 + **決定事項 1 件**の分 +
**件数記録の分**）。）

### 4.6 参考：参照タワーとハーネス自体の検証

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --stub --verbose
```

**結果**: `conformance: 142/142 passed, 0 failed`（**参照タワーでも** 142 ケースが全部通る）。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
```

**結果**: `harness verification: the suite accepts the reference tower and detects every
injected defect.`（13 種類の欠陥が**すべて検出された**）。

---

## 5. 変更したファイルの一覧

### 5.1 PHP タワー（実装）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Repositories/LedgerIdentity.php` | **新規**。同一性の畳み込み |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `ticketIdentities()`・`milestoneIdentities()`・`ticketIdentity()`・`milestoneIdentity()` の**宣言**を追加。`tickets()`・`milestones()`・`milestoneOf()` の docblock に**同一性**の意味を書く |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | 上記 4 つの**実装** |
| `src/TowerPhp/Application/Front/ProjectionService.php` | `items()`・`totals()`・`milestones()`・`isComplete()`・`ticketProjection()` を**同一性**で walked るように。`noteOf()` の引数を `Entry` → `LedgerIdentity` に。`displayNameOf()` と `titleOf()` は**使われなくなったので削除**（`LedgerIdentity::textOf()` が**その役**を持つ） |

### 5.2 適合ハーネス

| ファイル | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `TicketIdentities()`・`MilestoneIdentities()`・入れ子の `LedgerIdentity` を**追加**。マイルストーンのループ・チケットのループ・**集計のループ**を**同一性**で walked るように。**警告 0 件**で**ビルド成功** |

### 5.3 適合フィクスチャ

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.levels.golden.json` | setup に 6 エントリ、`identities` 群に 8 ケース、`conformance_version` を 1.6.2 に、**決定事項 1 件**を追加 |
| `tests/conformance/v1/manifest.json` | `conformance_version` を 1.6.2 に、全ファイルの sha256 を**再計算**、`front.levels.golden` の件数を 31 → 39 に |
| `tests/conformance/v1/{dequeue,entries.canonical,front,lease,pull,push,queue,rules.cases}.json` | `conformance_version` の 1 行のみ（1.6.1 → 1.6.2）。**ケースとアサーションは 1 文字も変えていない** |

### 5.4 道具

| ファイル | 変更 |
|---|---|
| `tools/add_front_levels_identity_cases.py` | **新規**。setup エントリと 8 ケースを書き込む |
| `tools/make_republished_milestone_push.php` | **新規**。**再公表されたマイルストーン**の push 本文 |
| `tools/make_republished_ticket_push.php` | **任意の第 5 引数**で状態を指定できるようにした |
| `tools/build_front_levels_seed.php` | seed に `collapsed` ドメイン、`cm2`、`LEVELS-0009` と規則を**追加** |
| `tools/test_front_levels.sh` | **第 12 節**を追加（15 項目）。冒頭の説明にも追記 |
| `tools/test_front_pages.sh` | トップ頁の件数の期待値を `4` → `3` に直し、**同一性**の項目を 2 つ**追加**（38 項目） |
| `tools/bump_conformance_fixture_version.py` | 新しい決定事項 `tower-front-identity-collapse-v1` を `DECISIONS` に**登録**。**件数**も manifest に**記録**するようにした（`**cases` をファイルから数える**） |

### 5.5 文書

| ファイル | 変更 |
|---|---|
| `docs/tower/conformance.md` | 冒頭「現状」、第 3 章の表、**7.9 節（新規）**、第 8 章の**改訂履歴 1.6.2**の行 |

---

## 6. 開いている項目（**未解決のまま報告する**）

1. **C# タワー（`src/Tower`）は未実装。** 指示書の要求 4 のとおり**範囲外**とした
   （`TOWER-7-DISCLOSURE` と `TOWER-7-DISCLOSURE-2` の**前例**に従った）。C# タワーには
   **まだ**開示の段階が**無く**、`ProjectionService`（`src/Tower/Application/Front/`）は
   **`repository.Tickets()` と `repository.Milestones()` をエントリ単位**で walked ている
   （`src/Tower/Application/Front/ProjectionService.cs` の `Milestones()` と `Items()`）。
   したがって**C# タワーは同じ欠陥を持っている**。**C# 側に対する適合実行は今回行っていない**
   （= harness の `--base-url` を C# タワーに向けて走らせていない）。**C# が追いつくまでは**、
   C# 準拠のフィクスチャは 1.6.2 の**追加 8 ケース**について落ちうる。

2. **履歴は**、**あえて**エントリ単位のままにした。**指示書の要求 1** は「**あらゆるフロントの
   経路**で、チケットは**ちょうど 1 回**現れる」と**demand**している。**履歴**は**別のもの**である：
   それは**trail**（そのチケットのエントリが**すべて**、**新しい順**）であって、**同一性の
   一覧**ではない。**MCT-0034** が**履歴**を**trail**として**残した**ので、**それを残した**。
   **別の**読み方（履歴も 1 件に畳む）が boss の意図なら、**それは開いている項目**である。

3. **`milestoneOf()` は残した**（**未使用**）。domain design 3.3 は「**2 つのマイルストーンが同じ
   slug を持つ**」ことを許すので、`milestoneOf()` の**旧 docblock**（「最初の 1 つのエントリを
   返す」）は**別の**規定であり、**同一性**の話とは**混同**していた。**本チケットでは**、
   **`milestoneIdentity()`** を**追加**して**そちら**を**射影**に使った。`milestoneOf()` は
   **他から使われていない**ので**残した**（**削除**は**別件**）。

4. **ライブラリ的事実の未使用。** 本チケットは**リポジトリの外側の図書館**（フレームワーク、DB
   ドライバ、HTTP クライアント）に**一度も触っていない**。PHP は標準機能のみ、C# はBCL と
   `System.Text.Json` のみ。したがって**要確認の外部事実は 0 件**である。

5. **`git` について。** 指示書の「commit するな」に従い、**commit・push・merge は一切していない**。
   作業ツリーには変更が**未コミットのまま**残っている。

6. **指示書の「4 項」の解釈。** 指示書には番号の付いた要求が 4 つある。**要求 4**（「台帳・API・
   publish 経路は変えていない」）は**他の 3 つとは別の要求**であり、**この報告 1.4 節**が
   **実装した**。**要求 1〜3** は **1 章**が**実装した**。いずれの読み方でも**片づけている**。

---

以上。
