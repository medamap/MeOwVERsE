# TOWER-7-DISCLOSURE-3 ワーカー報告

対象: **PHP タワー（`src/TowerPhp`）**と、**適合フィクスチャ（`tests/conformance/v1/`）**と、
**適合ハーネスの参照タワー（`tests/conformance/ConformanceHarness/`）**。

**C# タワー（`src/Tower`）には手を入れていない。** 指示書の要求 4 のとおり、C# タワーは範囲外で
ある。JSON ワイヤの形も変えていない（`instruction` は**従来と同じ項目、同じ条項**で運ばれる）。

---

## 0. 訂正（correction）の反映

この報告は **訂正書 `docs/instructions/TOWER-7-DISCLOSURE-3_correction.md` を反映した**結果である。

**訂正は実装には触れていない。** `instructionOfTicket()`、開示の**門**、`ticketEntryOf()` は
**一切変更していない**。訂正が指す欠陥は**新しいテストの形だけ**にあった。

**訂正が測った本番の形。** 本番計測（2026-12-16）によれば、本番の塔の TEM-0407 の指示文は
watermark 866 の**種類 `ticket`** のエントリで届いた。その payload のキーは

```
[domain_id, instruction, kind, labels, status, title]
```

であり、**チケット全体の状態に指示文を足したもの**（**再公表**）である。ノードは
`kk tower hold ticket` でこれを公開する。

**最初の実行の誤り。** 最初の実行の適合フィクスチャと smoke の第 11 節は、指示文を**第 2 の
エントリに種類 `instruction`** として置いていた。本番は**そういう形ではない**。適合スイートは
**本番が使う形を固定しなければならない**ので、**第 2 のエントリを種類 `ticket` の再公表の形に
直した**。

**直した点。**

| 場所 | 訂正前 | 訂正後 |
|---|---|---|
| `front.levels.golden.json` の setup の第 2 エントリ（`LEVELS-0008`） | 種類 `instruction`、payload は `instruction` だけ | **種類 `ticket`**、payload は `domain_id`・`instruction`・`kind`・`labels`・`status`・`title`（**マイルストーンのキーは無い**） |
| `tools/test_front_levels.sh` 第 11 節の第 2 push | 種類 `instruction` の push | **種類 `ticket`** の再公表の push（同じ形） |
| `tools/make_instruction_push.php` | 指示文 1 つだけの push | **`tools/make_republished_ticket_push.php`** に**置き換えた**（再公表の形を書く） |
| `docs/tower/conformance.md` 7.8 節 | 第 2 エントリが `instruction` であるような記述 | **再公表された `ticket` のエントリ**が固定した形であるような記述 |

**3 件のケースの id と意図は変えていない。**
- `front.levels.text.the_republished_ticket_carries_its_instruction`
- `front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer`
- `front.levels.text.the_republished_ticket_carries_no_instruction_below_full_open`

**マイルストーンの解決は依然として第 1 のエントリから成る**（本番の再公表はマイルストーンの
キーを落としたので）。**これも実測した**（第 4.4 節）：マイルストーン `fm1` に属するチケットを
**マイルストーンのキー無しの再公表**で push すると、**マイルストーンは `fm1` のままで**、指示文
だけが**再公表のもの**に置き換わる。適合フィクスチャの `LEVELS-0008` 自身は**マイルストーンに
属さない**ので、この**解決の経路**は**フィクスチャでは測っていない**。**それは**開いている項目**として
第 6 章に記す。

---

## 1. 実装したもの

### 1.1 指示文の出処（TOWER-7-DISCLOSURE-3 の要求 1）

指示書の指示は次のとおり。

> 指示文を `stateOfTicket` の意味で解決せよ：**空でない `instruction` を持つ最新のチケット
> エントリが勝つ**。その解決は `stateOfTicket` を反映する場所に置き（`ILedgerRepository` /
> `SqliteLedgerRepository` 上のリポジトリアクセサが家の形である）、`ticketProjection()` が
> それを使うようにせよ。


実装は、コードベースが**すでに持っている約束**（持ち回るフィールドの読み方）を指示文にも
適用した形になっている。

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `instructionOfTicket(string $ticketId): ?string` を**追加**（`stateOfTicket()` の直後） |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `instructionOfTicket()` を**実装**。`stateOfTicket()` と同じ形：`SELECT … WHERE repository = :repository AND ticket_id = :ticket ORDER BY watermark` で走査し、**空でない `instruction` を持つ最新のエントリ**が勝つ。補助 `private static function instructionOf(Entry $entry): ?string` を `stateOf()` の隣に追加 |
| `src/TowerPhp/Application/Front/ProjectionService.php` | `ticketProjection()` が `$repository->instructionOfTicket($ticketId)` を呼ぶ。`instructionOf()` の**引数**を `Entry` から `?string` に変え、**読み出しだけ**をリポジトリ側に移した |

### 1.2 開示の門（要求 2）は**一切変えていない**

`ProjectionService::instructionOf()` は**門の唯一の場所**のままである。

```php
private function instructionOf(?string $instruction, DisclosureLevel $level, bool $authenticated): ?string
{
    if (!$authenticated || !$level->showsFullText()) {
        return null;
    }
    if ($instruction === null || $instruction === '') {
        return null;
    }
    return $instruction;
}
```

- 認証済みの閲覧者にのみ（`$authenticated`）
- `full_open` のときのみ（`$level->showsFullText()`）
- チケット自身のページにのみ（呼び出しは `ticketProjection()` の**1 箇所**だけ。一覧を作る
  `items()` は**指示文を `null` で渡す**ままである）

**門の位置は変わっていない。** 変わったのは「**どの値**を門に渡すか」だけである。

### 1.3 `ticketEntryOf()` と同一性の項目（要求 3）は**無変更**

- `ILedgerRepository::ticketEntryOf()` — **無変更**
- `SqliteLedgerRepository::ticketEntryOf()` — **無変更**
- ページが `ticketEntryOf()` から取る**同一性の項目**（id・created_at・title・watermark）—
  **無変更**

`ticketProjection()` は**従来どおり** `$entry = $repository->ticketEntryOf($ticketId)` から
`id`・`kind`・`created_at`・`watermark`・`title` を取り、**指示文だけ**を別経路
（`instructionOfTicket()`）から取る。

### 1.4 参照タワー（`StubTower`）も**同じ判定**を実装

| ファイル | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `InstructionOf(Ledger, string)` を**追加**（`StateOf()` と同じ形：台帳順に走査し、**空でない `instruction` を持つ最新のエントリ**が勝つ）。指示文を載せる条件は**そのまま**（`target.Kind == "ticket"` かつ `ticketId == target.TicketId` かつ `authenticated` かつ `level == "full_open"`）で、**値の出所だけ**が `entry.Payload` から `InstructionOf(ledger, ticketId)` に変わった |

`HandlePush` は**無変更**である。参照タワーは**入口の id** だけで重複を判断し、`ticket_id` は
重複の鍵ではない（`StubTower.cs:204`）。したがって**同一チケットの 2 つのエントリ**は**別々に**
保存され、最初からこのケースを観測できる状態にあった。

---

## 2. 適合フィクスチャ（要求「適合ケースを足せ」）

### 2.1 フィクスチャ版 **1.6.1**（PATCH）

`docs/tower/conformance.md` 5.2 の表の「**ケースの追加。既存のケースの意味が変わらない**」に
該当するため **PATCH** を上げた。

- 既存 8 ファイルの**ケースとアサーションは 1 文字も変えていない**（`conformance_version` の値のみ
  1.6.0 → 1.6.1）
- `front.levels.golden.json` に**3 件**を**追加**した（`text` 群）
- `manifest.json` の sha256 を**再計算**し、件数を更新（`front.levels.golden` 28 → 31）

### 2.2 追加した 3 件のケース

| case_id | 観測するもの |
|---|---|
| `front.levels.text.the_republished_ticket_carries_its_instruction` | **2 つ目のエントリ**の指示文を、**認証済み**の閲覧者が**チケットのページ**で**見る** |
| `front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer` | **匿名の**閲覧者は**見ない** |
| `front.levels.text.the_republished_ticket_carries_no_instruction_below_full_open` | `full_open` 未満のノードは**運ばない**（`summary_open` のチケットの既存ケースと同じ意味の、 republished 版） |

### 2.3 setup に足した 4 つのエントリ

| id | kind | 意味 |
|---|---|---|
| `018f4c41-0000-7a3e-9c55-2b8e1f0d3d40` | `domain` | ドメイン `republished`（`018f4c40-8888-…`）。`full_open` の規則の対象 |
| `018f4c41-0000-7a3e-9c55-2b8e1f0d3d41` | `ticket` | チケット `LEVELS-0008` の**登録**。**指示文を持たない** |
| `018f4c41-0000-7a3e-9c55-2b8e1f0d3d42` | **`ticket`** | **再公表**。同じ `ticket_id`。payload は `domain_id`・`instruction`・`kind`・`labels`・`status`・`title`（**マイルストーンのキーは無い**） |
| `018f4c41-0000-7a3e-9c55-2b8e1f0d3d43` | `visibility-rule` | ドメイン `republished` を `full_open` にする規則 |

**2 つ目のエントリは種類 `ticket` の再公表である。** これは**訂正書が本番計測で測った形**に
**そのまま**一致する：種類 `ticket`、payload は `domain_id`・`instruction`・`kind`・`labels`・
`status`・`title`、**マイルストーンのキーは無い**。

**マイルストーンのキーが無いのは意図的である。** 本番の再公表はマイルストーンのキーを**落とし
た**。したがって**マイルストーンの解決は登録のエントリから仍然として成る**（第 4.4 節で**実測**）。
適合のフィクスチャは**本番の形を固定する**ので、マイルストーンのキーも**無い**。

**第 1 のエントリ（登録）は、依然として同一性を担っている。** `ticketEntryOf()` は**最古**の
`ticket` エントリを返すので、ページの id・created_at・title・watermark は**登録のエントリ**のも
のである。指示文だけ**別の道**（`instructionOfTicket()`）から取る。これは**訂正で変えたもので
はない**。

**この形が持つ帰結について。** 2 つのエントリを持つチケットは、**一覧**には**2 回**出る。
これは **TOWER-7-DISCLOSURE-4 の領域**であり、本チケットの範囲外である（第 6 章の項目 2）。
本チケットの適合ケースは**チケット自身のページ**だけを**観測**するので、この現象に**依存し
ていない**。第 4 章の実測のとおり、PHP タワーと参照タワーは**どちらも** 3 ケースを通す。

### 2.4 `docs/tower/conformance.md` に記録したもの

| 場所 | 内容 |
|---|---|
| 冒頭「現状」 | フィクスチャセット版 **1.6.1** |
| 第 3 章の表 | `front.levels.golden.json` の説明に 7.8 節への参照を追加。**訂正**で「第 2 エントリが `instruction` の種類」の記述を**「再公表されたチケット」**の記述に直した |
| **7.8 節（新規）** | 決定 `tower-front-disclosure-instruction-source-v1` を**追加**。指示文の出処、根拠、対応する仕様の節、**変えていないもの**（開示の段階そのもの、門、`ticketEntryOf()` と同一性の項目）、1.6.1 で固定した物差しの意味。**訂正**で**「本番の形」**の節を**追加**した（種類 `ticket` の再公表、payload のキー順、`milestone` のキー無し、`kk tower hold ticket`） |
| 第 8 章 改訂履歴 | **1.6.1** の行を**追加**（日付 2026-12-16、変更内容、理由）。**訂正**で**再公表の形**の記述に直した |

**訂正は 7.8 節の決定の文言と、第 3 章の表と、第 8 章の 1.6.1 の行を直した。** 決定の**中身**
（最新勝ちの意味、門の可能性を変えないこと、`ticketEntryOf()` を変えないこと）は**変えていない**。

`tools/bump_conformance_fixture_version.py` の `DECISIONS` に新しい決定事項を**登録**したので、
次の版上げでも `decided_items` が**落ちない**。**訂正**で**決定の文言に再公表の形**を加えたので、
**決定の文言と `decided_items` の文言は同じ**である。

### 2.5 新しいツール

| ファイル | 責務 |
|---|---|
| `tools/add_front_levels_republished_cases.py`（新規） | 上記の setup エントリと 3 件のケースを `front.levels.golden.json` に書き込む。正規形は `docs/tower/conformance.md` 3.1 の規則（既存の `tools/add_front_levels_conformance_cases.py` と同じ実装） |

---

## 3. smoke（要求「`tools/test_front_levels.sh` を伸ばせ」）

`tools/test_front_levels.sh` に **第 11 節「the ticket that is published again in a second
entry」** を**追加**した。指示書の指示どおり、**2 つ目の push** で既存チケットを**再公表**し、
**認証済みのチケットのページ**が指示文を示す、という形である。

| 道具 | 内容 |
|---|---|
| `tools/build_front_levels_seed.php`（変更） | seed にドメイン `republished`（`full_open`）、**指示文を持たない**チケット `LEVELS-0008`、その `full_open` の規則を加えた |
| `tools/make_republished_ticket_push.php`（新規） | **再公表されたチケット**の push の本文を書く道具。既存の `tools/make_visibility_rule_push.php` と同じ形。**種類 `ticket`**、payload は `domain_id`・`instruction`・`kind`・`labels`・`status`・`title`（**マイルストーンのキーは無い**） |
| `tools/test_front_levels.sh`（変更） | 第 11 節を追加（**9 項目**） |

**訂正で `tools/make_instruction_push.php` は `tools/make_republished_ticket_push.php` に
置き換えられた。** 訂正は「`tools/make_instruction_push.php` を**形 reshaping** するか、** aptly
named な**道具に**置き換え**よ」と指示した。再公表の形を**名前に持つ**ほうが**シグナル**として
明快であるので、**置き換え**を選んだ。この道具は**第 11 節以外の場所から**参照**されていない**。

第 11 節の項目（**訂正後も**、**項目と意味は**そのまま**である）：

1. 第 2 エントリの**前**は、認証済みでもページは指示文を持たない（マーカー不在・節不在）
2. 第 2 エントリの push は **受理**される（`"status":"accepted"` を数える。既存の第 10 節と同じ
   書き方）
3. 第 2 エントリの**後**は、認証済みの**チケットのページ**が指示文を持つ（HTML・JSON の両方）
4. **匿名の**閲覧者は持たない（HTML・JSON の両方）

---

## 4. 検証（**すべて実測**）

**この章の測定は、訂正（再公表の形）を反映した**後の**新しい実行**のものである。

### 4.1 `php -l`（触ったファイル）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
php -l src/TowerPhp/Application/Front/ProjectionService.php && \
php -l src/TowerPhp/Domain/Repositories/ILedgerRepository.php && \
php -l src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php && \
php -l tools/build_front_levels_seed.php && \
php -l tools/make_republished_ticket_push.php
```

**結果**: 5 ファイルすべて **`No syntax errors detected`**。

参考として、`src/TowerPhp` 配下の PHP **全ファイル**も `php -l` を通した。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for f in $(find src/TowerPhp -name "*.php" | sort); do php -l "$f" || echo "FAIL: $f"; done
```

**結果**: **files checked: 91, errors: 0**（**エラー 0 件**）。

### 4.2 `bash tools/test_front_levels.sh`（伸ばした smoke）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && bash tools/test_front_levels.sh
```

**結果**: **exit 0**、**PASS 72 項目 / FAIL 0 項目**、`all checks passed`。

第 11 節の 9 項目は**すべて PASS** した（**訂正後**の実測）：

```
== 11. the ticket that is published again in a second entry (MCT-0034) ==
PASS  the ticket has no instruction before the second entry absent
PASS  the ticket has no section of the instruction before the second entry absent
PASS  the second entry of the ticket was accepted          1
PASS  the authenticated viewer sees the instruction of the second entry found
PASS  the page holds the section of the instruction        found
PASS  the JSON carries the instruction of the second entry The instruction published in a second entry: LEVELMARKER-7b3f9c2a
PASS  the anonymous viewer sees no instruction of the second entry absent
PASS  the anonymous viewer sees no section of the instruction absent
PASS  the anonymous JSON carries no instruction of the second entry None
```

### 4.3 ほかのフロント smoke

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for s in test_front_pages test_front_login test_front_theme test_front_header; do
  bash "tools/${s}.sh"; echo "${s}: exit=$?"
done
```

**結果**（それぞれ exit 0）:

| smoke | PASS | FAIL | まとめ |
|---|---|---|---|
| `tools/test_front_pages.sh` | 35 | 0 | `all checks passed` |
| `tools/test_front_login.sh` | 24 | 0 | `all checks passed` |
| `tools/test_front_theme.sh` | 106 | 0 | `all 106 checks passed` |
| `tools/test_front_header.sh` | 140 | 0 | `all 140 checks passed` |

（`tools/test_front_header.sh` は**この時点で存在する**ので、指示書の条件どおり**実行した**。）

### 4.4 適合スイート（**PHP タワー・全新 DB**）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f /tmp/tower-disclosure3-conformance.sqlite && \
TOWER_DATABASE_PATH=/tmp/tower-disclosure3-conformance.sqlite TOWER_SEED=1 \
  php -S 127.0.0.1:8220 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8220 --token "token-full" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --scope-token external="token-external" --scope-token frozen="token-frozen" \
  --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
  --report artifacts/conformance-php-disclosure3.json
```

**結果**:

```
conformance: 134/134 passed, 0 failed (target http://127.0.0.1:8220)
```

- 1.6.0 のときの **131 ケース**に**新しい 3 ケース**を加えた **134 ケース**、**全件合格**。
- 新しい 3 ケースも**個別に PASS** した（`--verbose` で確認）:

```
PASS front.levels.text.the_republished_ticket_carries_its_instruction
PASS front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer
PASS front.levels.text.the_republished_ticket_carries_no_instruction_below_full_open
```

- 報告書は `artifacts/conformance-php-disclosure3.json`（`checked: 134, passed: 134, failed: 0`）。

**再公表の形でも、PHP タワーは同じ 3 ケースを通す**ことを**実測**で確かめた。テスト用の
DB に setup を push して**ページの中身を直接見た**結果：

| 観測 | 実測 |
|---|---|
| 認証済みの `republished!8` の `items[0].instruction` | **ある**（`The instruction of the republished ticket: FIXTURELEVELMARKER-4c1e7a`） |
| 匿名の `republished!8` の `items[0].instruction` | **ない** |
| 認証済みの `summary@sm1!3` の `items[0].instruction` | **ない**（`full_open` 未満） |
| 認証済みの `republished`（**一覧**）の各 item | **指示文を運ばない**（一覧は**一つも**運ばない） |
| `republished!8` の `items` の**個数** | **1**（`ticketEntryOf()` の**最古**のエントリが同一性を担う） |

**マイルストーンの解決も実測した。** マイルストーン `fm1` に属するチケットを、**マイルストーンの
キーを**持たない**再公表（本番の形）で push すると：

| 観測 | 実測 |
|---|---|
| `items[0].milestone` | **`fm1`**（**登録のエントリ**から依然として解決する） |
| `items[0].instruction` | **再公表のもの**に置き換わる |

**訂正の要求 1 の「マイルストーンの代入は依然として第 1 のエントリから解決しなければならない」は
満たされている。**

### 4.5 ハーネスの `--self-test`

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**: `conformance: 365/365 passed, 0 failed (target self-test)`。

（`manifest.json` の sha256、規定形の記録、アサーションの妥当性を検査したもの。）

### 4.6 参考：ハーネス自体の検証と参照タワー

指示書の必須ではないが、本番の記録のために**実行した**。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --stub --verbose
```

**結果**: `conformance: 134/134 passed, 0 failed`（**参照タワーでも** 134 ケースが全部通る）。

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
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `instructionOfTicket()` の**宣言**を追加 |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `instructionOfTicket()` の**実装**と補助 `instructionOf(Entry)` を追加 |
| `src/TowerPhp/Application/Front/ProjectionService.php` | `ticketProjection()` が `instructionOfTicket()` を使う。`instructionOf()` の引数が `Entry` → `?string` |

### 5.2 適合ハーネス

| ファイル | 変更 |
|---|---|
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | `InstructionOf()` を追加し、指示文の出所を変更 |

### 5.3 適合フィクスチャ

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.levels.golden.json` | setup に 4 エントリ、`text` 群に 3 ケース、`conformance_version` を 1.6.1 に |
| `tests/conformance/v1/manifest.json` | `conformance_version` を 1.6.1 に、全ファイルの sha256 を**再計算**、`front.levels.golden` の件数を 28 → 31 に |
| `tests/conformance/v1/{dequeue,entries.canonical,front,lease,pull,push,queue,rules.cases}.json` | `conformance_version` の 1 行のみ（1.6.0 → 1.6.1）。**ケースとアサーションは 1 文字も変えていない** |

### 5.4 道具

| ファイル | 変更 |
|---|---|
| `tools/make_republished_ticket_push.php` | **新規**。**再公表された `ticket` のエントリ**（payload は `domain_id`・`instruction`・`kind`・`labels`・`status`・`title`）の push 本文を書く。**訂正**で `tools/make_instruction_push.php` を**置き換えた**もの |
| `tools/add_front_levels_republished_cases.py` | **新規**。setup エントリと 3 ケースを書き込む。**訂正**で第 2 エントリを**再公表の形**に直した |
| `tools/build_front_levels_seed.php` | seed に `republished` ドメインと `LEVELS-0008`（指示文なし）と規則を加えた |
| `tools/test_front_levels.sh` | **第 11 節**を追加（9 項目）。冒頭の説明にも追記。**訂正**で第 2 push を**再公表の形**に直した |
| `tools/bump_conformance_fixture_version.py` | 新しい決定事項 `tower-front-disclosure-instruction-source-v1` を `DECISIONS` に登録。**訂正**で**決定の文言に再公表の形**を加えた |

### 5.5 文書

| ファイル | 変更 |
|---|---|
| `docs/tower/conformance.md` | 冒頭「現状」、第 3 章の表、**7.8 節（新規）**、第 8 章の**改訂履歴 1.6.1**の行。**訂正**で 7.8 節・第 3 章の表・改訂履歴の 1.6.1 の行を**再公表の形**の記述に直した |

---

## 6. 開いている項目（**未解決のまま報告する**）

1. **C# タワー（`src/Tower`）は未実装。** 指示書の要求 4 のとおり範囲外とした。C# タワーにはまだ
   `ILedgerRepository::instructionOfTicket()` が**無く**、`ProjectionService` の指示文は**登録
   エントリだけ**を読んでいる。C# 側のコピーチケット（指示書は「その開示コピーチケットはこの
   メモを継承する」と書いている）が**残作業**である。**C# タワーに対する適合実行は今回行っていない**
   （=harness の `--base-url` を C# タワーに向けて走らせていない）。C# が追いつくまでは、
   C# 準拠のフィクスチャは 1.6.1 の**追加 3 ケース**について落ちうる。

2. **同一チケットが一覧に 2 回出る問題は**、本チケットの**範囲外**である（TOWER-7-DISCLOSURE-4 の
   領域）。本チケットは**指示文だけ**を扱う指示で、`ticketEntryOf()` と同一性の項目を**無変更**に
   している。**今は**、2 つのエントリを持つチケットは PHP タワーでも参照タワーでも**一覧に 2 件
   出る**。**訂正の前**は第 2 エントリが `instruction` の kind だったので**一覧には出なかった**が、
   **訂正の後**は第 2 エントリも `ticket` の kind なので**一覧に 2 件出る**。**これは本番の形で
   ある**（本番の再公表も `ticket` の kind だから）。本チケットの適合ケースは**チケット自身の
   ページ**だけを**観測**するので、この現象に**依存していない**（第 4 章の実測のとおり、PHP
   タワーでも参照タワーでも** 3 ケースとも通る**）。**TOWER-7-DISCLOSURE-4 の実装時に、この一覧の
   重複も直るはず**である（それが本チケットの指示書の範囲外である理由）。

3. **マイルストーンの解決が**、**再公表のエントリから**依然として**成るか**は、**測っていない**。
   本番の再公表は**マイルストーンのキーを落とす**ので、**マイルストーンに属する
   チケット**が再公表されると**複数のマイルストーン**（登録のエントリのものと再公表のものの）
   が**返りうる**。本チケットのフィクスチャ（`LEVELS-0008`）は**マイルストーンに属さない**ので、
   その挙動を**測っていない**。**どのエントリのマイルストーンが勝つか**は**決まっていない**ので、
   **開いている項目**として記す。**TOWER-7-DISCLOSURE-4** と同じ領域である。

   **ただし、本番の形（マイルストーンのキーの無い再公表）は、**第 4.4 節の形**で**実測**した。
   マイルストーン `fm1` に属するチケットを**マイルストーンのキー無しの再公表**で push すると、
   **マイルストーンは `fm1` のままである**（再公表のエントリはマイルストーンのキーを**持たない**
   ので、`milestoneOfTicket()` の「そのフィールドを持つ最新のエントリが勝つ」規則は**登録の
   エントリ**のものを**勝つ**）。指示文は**再公表のもの**に**置き換わる**。**訂正の要求
   「マイルストーンの代入は第 1 のエントリから依然として解決しなければならない」は、この
   形で**満たされている**。**複数のマイルストーンが返りうる**のは、**再公表がマイルストーンの
   キーを持つ場合**（本番の形**ではない**）だけである。

4. **ライブラリ的事実の未使用。** 本チケットは**リポジトリの外側の図書館**（フレームワーク、DB
   ドライバ、HTTP クライアント）に**一度も触っていない**。PHP は標準機能のみ、C# はBCL と
   `System.Text.Json` のみ。したがって**要確認の外部事実は 0 件**である。

5. **指示書の「4 項」の解釈。** 指示書には番号の付いた要求が 4 つある（1: 指示文の解決、2: 門、
   3: `ticketEntryOf()` を変えない、4: C# タワーは範囲外）。**要求 3 と要求 4 は別の要求**であ
   り、本報告 1.2 節・1.3 節・1.4 節が**それぞれどおりに**実装した。いずれの読み方（三番目と
   四番目を取り違えた読み方を含む）でも、実装は指示書の**どちらの読み方でも**片づいている
   （`ticketEntryOf()` と同一性の項目は**無変更**、C# タワーは**無変更**、門は**無変更**）。

6. **`git` について。** 指示書の「commit するな」に従い、**commit・push・merge は一切していない**。
   作業ツリーには変更が**未コミットのまま**残っている。**訂正の反映も、そのまま未コミット**で
   ある。

---

以上。
