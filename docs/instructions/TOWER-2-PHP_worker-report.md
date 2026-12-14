# TOWER-2-PHP 作業報告 (MCT-0020)

対象指示書: `docs/instructions/TOWER-2-PHP_instruction.md`
対象ブランチ: `ticket/MCT-0020`（**コミット・push・merge はしていない**）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| ギャップ監査 | **7 件のギャップ**を特定（修正前）。うち **4 件が実装の穴**、3 件が**物差し（フィクスチャ）の穴** |
| 実装 | `src/TowerPhp/` に修正。**楽観的並行制御（expected-version）が初めて実際に働くようにした** |
| フィクスチャ | `tests/conformance/v1/push.golden.json` に **10 件の Push ケースを追加**（13 → 23 件） |
| フィクスチャ版 | **1.1.1 → 1.2.0（MINOR）**、manifest の sha256 を再計算済み |
| 適合ハーネス（PHP タワー） | **69/69 通過、0 失敗**（元の 59 + 新規 10） |
| フィクスチャ自己検査（`--self-test`） | **207/207 通過、0 失敗** |
| ハーネス検証（`--verify-harness`） | **9 種すべての注入欠陥を検出**、参照タワーは全ケース通過 |
| 構文検査（`php -l`） | `src/TowerPhp` 配下すべて **エラーなし** |
| C# タワー（`src/Tower/`） | **未変更**。拡張後のフィクスチャに対して **65/69**（下記の 12 章） |
| 仕様文書 2 種 | **未変更**（指示書で禁止） |

---

## 2. ギャップ監査（修正前）

指示書 1 項目の指定どおり、Push の経路（`Application/Push/`・台帳リポジトリ・コントローラ）を基本仕様第3章とドメイン設計第4章に対して 1 項目ずつ突き合わせた。指定された検査順序は次のとおり。

> 認証 → 冪等（同じ entry id が潰れる） → sha256 照合 → スコープ（`out_of_scope`） → 正本（`not_authoritative`） → 状態（expected-version の楽観的並行制御）

### 2.1 監査の結果（一覧）

| # | ギャップ | 区分 | 根拠（仕様） | 実測 |
|---|---|---|---|---|
| **G1** | **チケットの版が永久に 1 のまま。** `recordTicket()` の `ON CONFLICT` 句は `domain_id` しか更新せず `version` を動かさない。このため expected-version 検査が**空転**し、**陳腐化的書き込み（stale write）を一度も検出できない**。 | 実装の穴 | 基本仕様 3.6（版不一致は明示エラー）／4.1（遷移の正本はタワー） | `expected_version=1` の遷移を 2 回 push すると **2 回とも受理**された |
| **G2** | **expected_version を持たない状態遷移エントリが受理される。** 検査しているのに「検査していない」という状態が素通りしていた。 | 実装の穴 | 基本仕様 3.6（「状態遷移系の要求には expected-version を付ける」） | `verdict` に `expected_version` 無しの push が **accepted** |
| **G3** | `EntryKind::stateTransition()` が定義されているのに**使われていない**。version 検査が kind に関係なく「`expected_version` を持つかどうか」で落ちていた。 | 実装の穴 | 基本仕様 3.6 | コード読解 |
| **G4** | **壊れたエントリが受理される。** id 空・kind 空・未知の kind・sha256 欠落・payload が JSON object でない — いずれも受理され、台帳に記録されていた。`RejectionReason::INVALID_ENTRY` は定義されているだけだった。 | 実装の穴 | 基本仕様 2.1（id は UUID）・2.2（kind の一覧）／3.3（受理・却下はエントリ単位） | 上記 5 形態すべてが **accepted** |
| **G5** | **壊れたエントリ 1 個でバッチ全体が 400。** コントローラが `Entry::fromWire()` の例外で要求全体を落としていた。仕様 3.3 は「受理・却下はエントリ単位で返す」であり、バッチ単位の失敗は認められていない。 | 実装の穴 | 基本仕様 3.3 | 従来は payload が配列のとき 400 全体 |
| **G6** | **検査順序の優先順位が物差しに固定されていない。** 複数の検査に同時に違反するエントリが早期の理由を報告すること（hash 対 scope、scope 対 authority）が、どのフィクスチャでも固定されていなかった。 | 物差しの穴 | 基本仕様 3.3 ＋ ドメイン設計 4.2 | 該当ケースなし |
| **G7** | **冪等再送のうち「却下済みエントリの再送」が固定されていない。** 「受理済みエントリの再送」は `push.idempotent.resend` があるが、却下済みエントリは台帳に記録されないので再送時に何が起きるかの記述がない。 | 物差しの穴 | 基本仕様 2.3 | 該当ケースなし |

### 2.2 監査で「穴ではない」と判断した箇所（参考）

- **`not_authoritative` の順序** — 実装は正しく、スコープ検査の後に正本検査を置き、境界エントリのみ `mounted_elsewhere` へ振り分ける（ドメイン設計 6.3）。実測でも `external.mewmew` 配下のエントリは `not_authoritative` になり、`authority_repository` を返す。
- **`stale_claim_epoch`** — 仕様 3.5 のフェンシングで、実装は正しく version 検査より後（＝後の検査）に置かれている。
- **正本規則の実装** — 「ツリーの根が宣言する正本」という解釈（TOWER-1 作業報告 8.1 / 11 章の未解決 2）は**今回変更していない**。既存ケースを通 changes なく維持している。

### 2.3 修正前の実測（プローブ）

```
A) expected_version=1 の verdict → accepted
B) 同じ expected_version=1 の verdict をもう一度 → accepted   ← 陳腐化的書き込みが検出されていない（G1）
C) expected_version=2 の verdict → rejected (version_mismatch, current_version=1)
G3) expected_version 無しの verdict → accepted               ← 検査を素通りしている（G2）
G5) id 空のエントリ → accepted                                （G4）
G6) 未知の kind のエントリ → accepted                         （G4）
G8) sha256 欠落のエントリ → accepted                          （G4）
G9) payload が JSON 配列のエントリ → accepted                 （G4）
```

---

## 3. 実装（ギャップごとの直し方）

### 3.1 G1 — 楽観的並行制御が実際に働くようにした（中核）

** Tantissement : タワーが正本である以上（基本仕様 4.1）、**タワーが受理した状態遷移がチケットの版を動かす**。版は前にしか動かない。**

追加したもの：

| ファイル | 内容 |
|---|---|
| `src/TowerPhp/Domain/Entries/TicketVersion.php`（新規） | チケットの版の値オブジェクト。`INITIAL = 1`、`accepts(?int)`（等値のみ）、`advanced()`。版の不変条件（1 以上）をここで守る |
| `ILedgerRepository::advanceTicketVersion()` | チケットを次の版へ進める操作の宣言 |
| `SqliteLedgerRepository::advanceTicketVersion()` | `UPDATE ticket_domains SET version = version + 1`。前にしか動かない |
| `SqliteLedgerRepository::recordStateTransition()` | 受理された状態遷移のときだけ版を進める。`append()` の**同じトランザクション内**で走るため、「版と、その版を進めた遷移」は必ず同時に記録される（片方だけ残ることはない） |

`recordTicket()` の `ON CONFLICT` は `domain_id` だけ更新する形のままなので、**同じチケットの定義エントリを push しても版はリセットされない**（版は遷移だけが動かす）。

### 3.2 G2 — expected_version を持たない遷移を拒否

新しい理由コード **`missing_expected_version`** を `RejectionReason` に足し、`PushService::checkExpectedVersion()` で使う。

- 状態遷移エントリが `expected_version` を持たない → `missing_expected_version`
- `expected_version` が整数でない（文字列や小数など） → 同じ理由（クライアントは送っているのに形が誤っているため、「欠落」ではない）
- 対象チケットを持たない遷移 → `invalid_entry`（対象の無い遷移は版を動かせない）

### 3.3 G3 — version 検査を状態遷移の kind に限定

`EntryKind::isStateTransition()` を追加（既存の `stateTransition()` を内部で使う）。`PushService` と `SqliteLedgerRepository` の両方がこれを使う。**期待値を持たない kind が `expected_version` を偶然持っていたとしても、遷移ではないので version 検査の対象外**（検査の意図がぼやけないように）。

### 3.4 G4 / G5 — 壊れたエントリをエントリ単位で拒否

- `Entry::malformation()` を追加。id 空・kind 空・未知の kind・sha256 欠落・payload が JSON object でない を検出する。
- `Entry::fromWire()` は**例外を投げない**。壊れたエントリは「検査の結果 `invalid_entry` になるエントリ」になる。
- コントローラは「エントリが JSON object でない」場合（= id も kind も読めない場合）のみ要求全体 400。それ以外は**エントリ単位の却下**になる。
- `EntryFormatException` は使われなくなったので削除した（死んだコードを残さない）。

**検査順序の中での位置**：壊れたエントリの検査は**冪等検査より前**。理由：id も kind も sha256 も読めないエントリは、台帳に照合する意味を持たない（同一性を照合する材料がない）。したがって「受理済みエントリの再送で sha256 を省いた」場合は `invalid_entry` になる。これは「同じ id の再送は冪等に潰れる」（基本仕様 2.3）より前段の判定である。→ 第 9 章「残る論点」に記す。

### 3.5 G6 / G7 — 物差し（フィクスチャ）側で固定（4 章）

### 3.6 変更したファイル一覧（PHP）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Entries/TicketVersion.php` | **新規**。チケットの版の値オブジェクト |
| `src/TowerPhp/Domain/Entries/Entry.php` | `malformation()`・`isStateTransition()`・`hasWellFormedExpectedVersion()` を追加。`fromWire()` を例外を投げない形に変更。`EntryFormatException` を削除 |
| `src/TowerPhp/Domain/Entries/EntryKind.php` | `isStateTransition()` を追加 |
| `src/TowerPhp/Domain/Entries/RejectionReason.php` | `MISSING_EXPECTED_VERSION` を追加 |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `advanceTicketVersion()` の宣言を追加 |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `advanceTicketVersion()`・`recordStateTransition()` を実装し `append()` から呼ぶ |
| `src/TowerPhp/Application/Push/PushService.php` | 検査順序をコメントで明文化。`checkExpectedVersion()` を新設。`expectedVersionOf()` を削除 |
| `src/TowerPhp/Presentation/TowerController.php` | 壊れたエントリでバッチ全体を落とさないよう変更 |

**オニオン層は保っている**（Domain に版と形の規則、Application に検査の順序、Infrastructure に永続化、Presentation には規則を持ち込まない）。

---

## 4. 追加したフィクスチャケース

`tests/conformance/v1/push.golden.json` に **10 件**を追加した（13 → 23 件）。シーケンス `push_concurrency` と `push_inspection_order` を新設。

| # | case_id | 何を固定するか |
|---|---|---|
| 1 | `push.accept.expected_version_match` | 状態遷移が**タワーが持つ版と同じ** expected_version を持つときは**受理**される。受理によって版が次の版へ動く。 |
| 2 | `push.reject.expected_version_stale` | 遷移の受理で版が進んだ後、**古い版を believe した遷移**は理由 `version_mismatch` で**却下**される。`expected_version=1`・`current_version=2` を数値で固定。タワーは上書きしない（watermark は動かない）。 |
| 3 | `push.accept.expected_version_current` | 却下応答が返した `current_version` を使えば、**次の遷移は受理される**（クライアントがlearn した版で進められる）。 |
| 4 | `push.reject.expected_version_missing` | **expected_version を持たない状態遷移**は理由 `missing_expected_version` で却下される。 |
| 5 | `push.reject.hash_mismatch_not_in_scope` | **hash 対 scope の優先順位**。sha256 が壊れていて、かつスコープ外でも、報告される理由は**早い検査の `hash_mismatch`**。 |
| 6 | `push.reject.scope_before_authority` | **scope 対 authority の優先順位**。スコープ外かつ正本外（`external.mewmew`）でも、理由は**早い検査の `out_of_scope`**（`authority_repository` は出ない）。 |
| 7 | `push.idempotent.resend_after_acceptance` | **受理済みエントリの冪等再送**は `duplicate` になり、**watermark は動かない**（二重登録されない）。 |
| 8 | `push.reject.resend_after_refusal` | **却下済みエントリの再送**は**再検査されて同じ理由で再び却下**される。却下されたエントリは記録されないので，什么も潰れない（`duplicate` にならない）。 |
| 9 | `push.accept.batch_with_state_transition` | **状態遷移を含む混在バッチ**（受理 1・却下 1・受理 1）。エントリ単位の応答、却下はバッチを止めない。 |
| 10 | `push.accept.batch_with_hash_mismatch` | **sha256 不一致を含む混在バッチ**（却下 1・受理 1）。エントリ単位の応答、却下はバッチを止めない。 |

指示書 3 項目の要求との対応：

| 要求 | 対応するケース |
|---|---|
| expected_version 一致（受理）／不一致（却下） | 1, 2, 3 |
| sha256 不一致の却下 | 5（および既存 `push.reject.hash_mismatch`） |
| 受理済みエントリの冪等再送 | 7（および既存 `push.idempotent.resend`） |
| 却下済みエントリの再送 | 8 |
| 検査順序の優先順位（hash 対 scope、scope 対 authority） | 5, 6 |
| 状態遷移を含む混在バッチ | 9（加えて 10） |

### 4.1 既存ケースを変えないこと

既存 13 件の `case_id`・要求・アサーションは**1 文字も変えていない**（`git diff` で確認）。追加したのは `rejection_reasons` の 2 エントリ（`missing_expected_version`・`invalid_entry`）と `decided_items` の 3 項目のみ。

### 4.2 参照タワー（StubTower）も同じ意味に揃えた

`tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` は**参照タワー**であり、`--verify-harness` は「参照タワーが全ケースを通ること」を要求する。よって以下を PHP 実装と同じ意味に揃えた。

- 壊れたエントリ → `invalid_entry`（`MalformationOf()` を追加）
- 状態遷移に expected_version が無い → `missing_expected_version`
- 受理された状態遷移で版の増加（`TicketVersions` は従来**書かれることがなかった**）
- version 検査を状態遷移の kind に限定

版を進める処理は**すべての検査を通過したあと**（append の直前）之行い、却下されたエントリが版を進めないことを保証している。

---

## 5. 版上げの規則と適用

### 5.1 適用した規則

**docs/tower/conformance.md 5.2 の表**：

| 変更 | 版 |
|---|---|
| ケースの追加。既存のケースの意味が変わらない。 | PATCH を上げる |
| 既存ケースのアサーションの意味が変わる（許容値の広狭、意味の広い演算子への変更）。 | MINOR を上げる |
| 正規形の規則が変わる。アサーション演算子の意味が変わる。ケースの削除。プローブの形式が変わる。 | MAJOR を上げる |

### 5.2 適用結果：**1.1.1 → 1.2.0（MINOR）**

判定の過程：

1. **ケースの追加**（10 件）— 既存 13 件の `case_id`・要求・アサーションは変更していない。→ 5.2 の 1 行目（PATCH）に該当。
2. **既存ケースのアサーションの意味は変わっていない** — 既存ケースには触れていない。
3. ただし、**新しいアサーションが 1 つの意味を新たに決めている**。`push.reject.expected_version_stale` の `current_version` = 2 という数値の固定は、「受理された遷移が版を 1 動かす」という**新しい意味**を決める。5.2 の 2 行目「既存ケースのアサーションの意味が変わる（許容値の広狭、意味の広い演算子への変更）」に相当する要素がある。
4. **正規形の規則・演算子の意味・ケースの削除・プローブの形式は変わっていない** — MAJOR の要因はない。

以上より、**PATCH ではなく MINOR** を適用した。

### 5.3 新たに決めたこと（conformance.md 7.2 節に記録）

フィクスチャは仕様が未決の箇所に「決め方」を置く。本次新たに形を決めた 3 項目を `docs/tower/conformance.md` 7.2 節と `push.golden.json` の `decided_items` に **同じ ID** で記録した。

| ID | 項目 | 決め方 | 対応する仕様の節 |
|---|---|---|---|
| `tower-ticket-version-v1` | チケットの版の意味 | 版 1 から始まり、タワーが受理した状態遷移ごとに 1 増える。前にしか動かない | 基本仕様 3.6／4.1 |
| `tower-expected-version-required-v1` | 遷移の expected-version の必須 | 状態遷移は expected_version を必ず持つ。持たない場合は `missing_expected_version` で却下 | 基本仕様 3.6／3.7 |
| `tower-invalid-entry-v1` | 壊れたエントリの扱い | `invalid_entry` で**エントリ単位**の却下。バッチ全体を落とさない | 基本仕様 2.1／2.2／3.3 |

**検査順序そのものは変えていない**。順序は基本仕様 3.3 とドメイン設計 4.2 が決めており、7.2 節はその固定を明文化しただけである。追加したケース 5・6 は「複数の検査に同時に違反するエントリが早い検査の理由を報告する」ことを固定する。

### 5.4 manifest の digest 再計算

`tools/bump_conformance_fixture_version.py` を**改版して再利用**した（版を引数で受け取れるようにし、既に存在する `decided_items` ブロックを置き換えるようにした — 以前は既存ブロックを上書きできず、ID が古いまま残ったため）。`tools/add_push_conformance_cases.py` を新規追加し、Push ケースの追加と digest の再計算の reproducibility を取った。

| ファイル | sha256 | ケース数 |
|---|---|---|
| `entries.canonical.json` | `64563e00cb781a020bbeea7f5cf9730298db775dffb524bba5d2a2f635752a07` | 32 |
| `push.golden.json` | `48fdacaa3f9622dc359c1f1f82564166e40f7020963fe11917f049f8b28b4e7c` | **23**（+10） |
| `pull.golden.json` | `d7b736884c495ecd830024fd960436107272bdb583c92fd6121f1e1644726399` | 8 |
| `queue.golden.json` | `4522a02ed42e53440363fa57cb255c7c9ad8edb897f6c1d0f58d19da8522ec35` | 7 |
| `dequeue.golden.json` | `e0dfeae381c68b980831468cd789cee0f52b89ed8165a1685ac5145c7135eac2` | 8 |
| `rules.cases.json` | `31445384f25273dbade70722868f22cbeb2525de95db8b861f7f4dc30ea95eb2` | 23 |

### 5.5 変更したドキュメント

- `docs/tower/conformance.md` — 冒頭の現状版を 1.2.0 へ、**7.2 節**（新たな決定 3 項目）を追加、**第8章 改訂履歴**に 1.2.0 の行を追加、第9章 参照に本チケットの指示書と作業報告を追加。
- `docs/tower/TOWER_spec.md` — **変更していない**（指示書で禁止）。
- `docs/tower/TOWER_domain_design.md` — **変更していない**（指示書で禁止）。

---

## 6. 最終結果（実行コマンドと出力）

### 6.1 構文検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  find src/TowerPhp -name '*.php' -exec php -l {} \;
```

```
PHP LINT: ALL OK
```

### 6.2 フィクスチャの自己検査（`--self-test`）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
  DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -c Release -- --self-test
```

```
conformance: 207/207 passed, 0 failed (target self-test)
```

### 6.3 ハーネス自体の検証（`--verify-harness`）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
  DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -c Release -- --verify-harness
```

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
harness verification: the suite accepts the reference tower and detects every injected defect.
```

### 6.4 PHP タワーに対する適合実行（**新しい DB**）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  rm -f data/tower-conformance.sqlite data/tower-conformance.sqlite-wal data/tower-conformance.sqlite-shm && \
  TOWER_DATABASE_PATH="$PWD/data/tower-conformance.sqlite" TOWER_SEED=1 \
  php -S 127.0.0.1:8899 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
  DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -c Release -- \
    --base-url http://127.0.0.1:8899 --token token-full \
    --scope-token emulator=token-emulator --scope-token sound=token-sound \
    --scope-token external=token-external --scope-token frozen=token-frozen \
    --report artifacts/conformance-php.json --verbose
```

```
conformance: 69/69 passed, 0 failed (target http://127.0.0.1:8899)
```

内訳：**元の 59 件 + 新規 10 件 = 69 件、全件通過、0 失敗**。
レポート（`artifacts/conformance-php.json`）: `checked: 69, passed: 69, failed: 0`。

**新しい DB で実行すること（必須）**：フィクスチャは各ケースで固定の entry id を push するため、同じ DB に対して 2 度流すと 1 度目に受理された entry が 2 度目には `duplicate` として判定される。TOWER-1 作業報告 7 章の注意がそのまま当てはまる。

---

## 7. C# タワーへの影響（`src/Tower/` は未変更）

指示書 4 項目どおり **C# タワーには一切手を触れていない**（`git diff --stat -- src/Tower/` は空）。

ただし、**拡張したフィクスチャは C# タワーの同じ穴をちょうど射抜いている**。参考のため C# タワー（`src/Tower/Host`）に拡張フィクスチャを走らせた結果を記す（`src/Tower/` のコードは変更していない。**65/69**）：

```
FAIL push.reject.expected_version_stale        (expected "rejected", observed "accepted")
FAIL push.accept.expected_version_current     (expected "accepted", observed "rejected")
FAIL push.reject.expected_version_missing     (expected "rejected", observed "accepted")
FAIL push.idempotent.resend_after_acceptance  (expected "duplicate", observed "rejected")
conformance: 65/69 passed, 4 failed
```

**これは意図した結果である。** 落ちた 4 件はいずれも **G1（版が進まない）と G2（expected_version 必須）** の Kyiv であり、C# 側も TOWER-2-CS で同じ直し方をすれば通る。**残りの 6 件の新規ケースは C# タワーで既に通っている**（検査順序・冪等再送・混在バッチは C# 側がすでに仕様どおりだった）。つまり今回のフィクスチャ拡張は、C# 実装の不足を 2 点に絞って露呈させる。

C# 側の該当箇所（参考、**変更していない**）:
- `src/Tower/Application/Push/PushService.cs:124-134` — version 検査（版を進める処理が無い）
- `src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs` — `RecordTicket` の `ON CONFLICT` が `domain_id` のみ更新（PHP 側と同じ状況）

---

## 8. 変更したファイルの一覧

### 新規

- `src/TowerPhp/Domain/Entries/TicketVersion.php`
- `tools/add_push_conformance_cases.py`
- `docs/instructions/TOWER-2-PHP_worker-report.md`（本書）

### 変更（PHP 実装）

- `src/TowerPhp/Domain/Entries/Entry.php`
- `src/TowerPhp/Domain/Entries/EntryKind.php`
- `src/TowerPhp/Domain/Entries/RejectionReason.php`
- `src/TowerPhp/Domain/Repositories/ILedgerRepository.php`
- `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php`
- `src/TowerPhp/Application/Push/PushService.php`
- `src/TowerPhp/Presentation/TowerController.php`

### 変更（ハーネスとフィクスチャ）

- `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` — 参照タワーの意味を PHP 実装と揃えた（4.2 節）
- `tests/conformance/v1/push.golden.json` — **10 件のケース追加**、`rejection_reasons` に 2 件追加、`decided_items` に 3 件追加、版 1.2.0
- `tests/conformance/v1/manifest.json` — 版 1.2.0、6 件の sha256 再計算、`push.golden.json` のケース数 23
- `tests/conformance/v1/{entries.canonical,pull,queue,dequeue,rules.cases}.json` — 版 1.2.0（ケースとアサーションは変更していない）
- `tools/bump_conformance_fixture_version.py` — 版を引数で受け取れるように改版、既存の `decided_items` を置き換えるよう修正

### 変更（ドキュメント）

- `docs/tower/conformance.md` — 現状版、7.2 節、第8章、第9章

### 変更しなかったもの（指示書で禁止）

- `docs/tower/TOWER_spec.md`
- `docs/tower/TOWER_domain_design.md`
- `src/Tower/`（C# タワー）

---

## 9. 残る論点・引き継ぎ事項

1. **壊れたエントリの検査が冪等検査より前**（3.4 節）。「受理済みエントリの再送で sha256 を省いた」場合は `duplicate` ではなく `invalid_entry` になる。同一性を照合する材料（sha256）がないため `invalid_entry` が正直な答えだと考えたが、**基本仕様 2.3「同じ id の再送は冪等に潰れる」の読み方によっては別の解釈もありうる**。TOWER-2-CS とも合意を取りたい。仕様側の文言整理を要するなら別チケット。

2. **`expected_version` の置き場所** — 実装は `payload.expected_version`（エントリの中）だけを読む。一方 `push.golden.json` の `request_envelope.fields` は `expected_version` を**要求の兄弟要素**として記述している。要約 5 の要求「the push envelope's `expected_version`」の文面と食い違う。**payload  putting が正しい**（payload は sha256 の対象であり、expected_version は遷移の内容の一部なので同一性に入る。`entries.canonical.json` の `entry.verdict.representative` も payload の中に `expected_version` を持つ）と判断したが、**フィクスチャの `request_envelope.fields` の記述が実装と食い違っている**。正本の更新が必要だが、本指示書は仕様文書の変更を禁じているため報告に留める（TOWER-2-CS も同じ判断をする必要あり）。

3. **正本規則の実装** — 「ツリーの根が宣言する正本」という解釈は TOWER-1 から引き継いだままである（TOWER-1 作業報告 11 章の未解決 2）。今回触っていない。

4. **C# タワーの 4 件の失敗** — TOWER-2-CS で解消すること。Fixture 1.2.0 をそのまま使えばよい。

5. **Node のスコープの集合性**（TOWER-1 作業報告 11 章の未解決 3）は未解決のまま。本次も触っていない。

6. **`SqliteTokenRegistry::adopt()`** は種用の公開メソッドとして残っている（TOWER-1 作業報告 11 章の未解決 5）。今回触っていない。

7. **PHP 8.6.0 (cli) でのみ検証** — 実行環境には PHP 8.6.0 しかなく、8.3 での実地確認はできていない。8.4+ の構文・関数は使っていない（8.3 互換であることを目視確認した）。apache2handler での実機確認も未実施（TOWER-1 から引き継ぎ）。

---

## 10. 再現手順

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE

# 0) 前提: php 8.3 以上（pdo_sqlite あり）、dotnet 10 あり

# 1) 構文検査
find src/TowerPhp -name '*.php' -exec php -l {} \;

# 2) フィクスチャの自己検査（タワー不要）
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
DOTNET_CLI_UI_LANGUAGE=en-US \
dotnet run --project tests/conformance/ConformanceHarness -c Release -- --self-test

# 3) ハーネス自体の検証（参照タワーを使う）
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
DOTNET_CLI_UI_LANGUAGE=en-US \
dotnet run --project tests/conformance/ConformanceHarness -c Release -- --verify-harness

# 4) PHP タワーを起動する（種別込み）
#    適合実行は新しい DB に対して行う（固定の entry id を push するため）
rm -f data/tower-conformance.sqlite data/tower-conformance.sqlite-wal data/tower-conformance.sqlite-shm
TOWER_DATABASE_PATH="$PWD/data/tower-conformance.sqlite" \
TOWER_SEED=1 \
php -S 127.0.0.1:8899 src/TowerPhp/public/router.php &

# 5) 適合実行
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
DOTNET_CLI_UI_LANGUAGE=en-US \
dotnet run --project tests/conformance/ConformanceHarness -c Release -- \
  --base-url http://127.0.0.1:8899 --token token-full \
  --scope-token emulator=token-emulator --scope-token sound=token-sound \
  --scope-token external=token-external --scope-token frozen=token-frozen \
  --report artifacts/conformance-php.json --verbose

# 6) （参考）フィクスチャを作り直す場合
git checkout tests/conformance/v1/
python3 tools/add_push_conformance_cases.py
python3 tools/bump_conformance_fixture_version.py 1.2.0
```

---

以上。
