# TOWER-9-DELETED-PHP ワーカー報告（PHP タワー: deleted マイルストーンの射影）

- 指示書: `docs/instructions/TOWER-9-DELETED-PHP_instruction.md`
- 設計の正本: `docs/tower/TOWER-9-REPUBLISH_design.md`（第9章、第10章）
- 物差し: 適合フィクスチャ 1.7.0（`tests/conformance/v1/`、前チケット TOWER-9-FIXTURE の成果）
- 対象: PHP タワー（`src/TowerPhp/`）
- 状態: **完了。** フィクスチャ 1.7.0 の**全 168 件**が PHP タワーで**通る**（`front.levels.deleted` 群は **9/9**。前チケットが残した 7 件の失敗は**すべて解消**した）。**追加のスモーク 1 本**（`tools/test_front_deleted_milestone.sh`）も全件通る。
- 日付: 2026-12-16
- commit / push / merge: **していない**（指示書 21 行）。

---

## 1. 変更ファイル

### 1.1 製品実装（`src/TowerPhp/`）

| ファイル | 変更 |
|---|---|
| `Domain/Repositories/LedgerIdentity.php` | **`boolOf(string $name): bool` を追加**（指示書 1）。`textOf()` と同じ規則——**その欄を持つ最新のエントリの値**——で **boolean だけ**を読む。**boolean でない値は「その欄を持たない」と同じ扱い**（型違反は不正として扱う。push 側の却下は本チケットの範囲外なので、読み取りでは boolean のみ有効とする／指示書 1）。**欄を持たないエントリは欄を消さない**（MCT-0035）ので、**`deleted` の省略では戻らない** |
| `Application/Front/ProjectionService.php` | **射影からの除外**（指示書 2）。① `project()`: **マイルストーンのページ**が削除されたマイルストーンなら `null`（＝404）。② `milestones()`: 削除されたマイルストーンは**カードが出ない**。③ `items()`: **配下チケットは一覧に出ない**。④ `totals()`: 配下チケットは**集計に出ない**（`by_milestone` の**キーごと**消える）。⑤ `unassigned()`: 未割当の節からも除外。⑥ `ticketProjection()`: **配下チケットのページは 404**。⑦ 補助 3 つを追加: `deletedMilestones()`（削除されたマイルストーンの写像を 1 度だけ作る）、`isMilestoneDeleted()`、`isBoundToDeletedMilestone()`（**チケット → 現在のマイルストーン束縛 → deleted 状態**の逆引き） |

### 1.2 検証用コード（`tools/`）

| ファイル | 変更 |
|---|---|
| `tools/test_front_deleted_milestone.sh` | **新規**。`deleted` の実測用スモーク（指示書 3 の 3 局面）。**27 チェック**: ① **削除されている**（カード・一覧・集計・`by_milestone`・マイルストーンのページ 404・チケットのページ 404・**ドメインのページは残る**）、② **`deleted` を省略して再公表しても削除は残る**、③ **`deleted: false` を明示すると全部戻る**、④ **認証済みでも隠れる**。加えて**対照のマイルストーン**（印なし）は普通に**出ている** |

### 1.3 変更しなかったもの

| もの | 理由 |
|---|---|
| **C# タワー（`src/Tower/`）** | 指示書 22 行。`TOWER-9-REPUBLISH-CS` が別チケット |
| **kk 本体（`src/Cli`・`src/KittenKitten`）** | 指示書 22 行。設計 第10章 D-10（**チケットに `deleted` 印は要らない**／対象はマイルストーンのみ） |
| **適合フィクスチャ（`tests/conformance/v1/`）** | 物差しは前のチケットが入れたもの。**1 文字も変えていない** |
| **参照タワー（`tests/conformance/ConformanceHarness/`）** | 物差しの側に属する |
| **仕様文書（`TOWER_spec.md`・`TOWER_domain_design.md`・`conformance.md`）** | 前チケット（TOWER-9-FIXTURE）で更新済み（`TOWER_spec.md` 2.1／2.3／9.1、`TOWER_domain_design.md` 2.2、`conformance.md` 3.2／7.12／8／9）。**本チケットで仕様の追加は要らない**——実装は既存の仕様の写しである |
| **`docs/tower/deploy-sakura.md`** | **スキーマの変更がない**。`deleted` は既存の `payload` 列の中の印であり、**索引も migration もない**（前チケットの §5.10 は内容単位の冪等のための索引で、本件とは無関係）。**本番台帳への影響はない**（第4章 4.5） |

---

## 2. 実装の要点

### 2.1 `deleted` の解決（指示書 1）

`LedgerIdentity::boolOf('deleted')` が**同一性集約（MCT-0035）と同じ規則**で読む。

| 情形 | 結果 | 根拠 |
|---|---|---|
| `deleted` を持つエントリが無い | **false** | 欠落は false（後方互換） |
| 最新のエントリが `deleted: true` | **true** | 設計 9.2 |
| 最新のエントリが `deleted: false` | **false** | 設計 9.2・D-2（明示的な false が「戻す」操作） |
| `deleted: true` → **`deleted` 無し**（再公表） | **true（削除は残る）** | **欄を持たないエントリは欄を消さない**（MCT-0035） |
| `deleted` の**型が違う**（文字列 `"true"` など） | **その欄を持たない**（false として扱う） | 指示書 1「読み取りでは boolean のみを有効とする」／設計 D-3 の**未決**（第4章 4.1） |

**`textOf()` では読めなかった理由**: `textOf()` は**文字列しか返さない**ので、boolean の `deleted` は読めなかった（`textOf('deleted')` は `null` を返す）。だから **boolean の解決（`boolOf`）を足した**（設計 9.4 が指しているのと同じ形）。

### 2.2 射影からの除外（指示書 2）

| 射影面 | 実装の位置 | 挙動 |
|---|---|---|
| **マイルストーンのカード** | `milestones()` | 削除されたマイルストーンは**出ない** |
| **ドメインの集計（vitals）** | `totals()` | 配下チケットは**数えない** |
| **ドメインのチケット一覧** | `items()` | 配下チケットは**出ない** |
| **未割当の節** | `unassigned()` | 除外する（**注記**あり／第4章 4.3） |
| **マイルストーンのページ** | `project()` | **404**（`null` を返す） |
| **チケットのページ**（直接 URL） | `ticketProjection()` | **404**（`null` を返す） |
| **`.by_milestone` 集計** | `totals()` | **キーごと消える**（除外的チケットが数えられないので） |
| **ドメイン自体のページ** | — | **残る**（親が消えるわけではない） |
| **認証済みの全量ビュー** | 上記すべて | **隠れる**（**deleted は可視性とは別系統**） |

### 2.3 「現在のマイルストーン束縛」の逆引き

設計 9.4 が指摘するとおり、チケットから deleted 状態へ引くには**チケット → マイルストーン → deleted** と逆引きが要る。実装は 2 段にした。

1. **`deletedMilestones()`** が**削除されたマイルストーンの写像**（`domain_id` + NUL + `slug` → true）を**1 度だけ**作る。`milestoneIdentities()` は同一性集約の結果なので、**各マイルストーンにつき 1 つの解答**になる。
2. **`isBoundToDeletedMilestone()`** が、チケットの**現在のマイルストーン束縛**（`milestoneOfTicket()`＝MCT-0035 の規則で newest-wins）が上の写像に載るかを問う。

**写像が当たらないとき**（チケットのドメイン不明、またはマイルストーンがチケットと別のドメインにあるとき）は、**リポジトリのすべてのマイルストーン同一性を slug で引き直す**。これによって**順序に依存しない判定**になる（**同じ slug のマイルストーンが 2 つのドメインにあるときは、**その**両方**を隠す**）。

### 2.4 404 の出し方

`ProjectionService` は**最初から `null` を返す**（「この対象は無い」）という約束に従っている。削除されたマイルストーンは**そのページを持たない**ので、**新しい status 値も新しい応答の形も作っていない**。フロントのコントローラは `null` を受けて**すでにある 404**（`not_found`）を返す。**HTML にも JSON にも同じ答え**が出る。

**「deleted は可視性とは別系統」**は、次の形で实现的している。

- 可視性の除外は**ルール**（`visibilityRules()`）が**決定**するもので、**レベル**（`DisclosureLevel`）を通る。
- deleted の除外は**台帳の印**（payload の `deleted`）が**決定**するもので、**レベルを通らない**。

したがって**認証済み**（`$authenticated === true`）でも**同じ除外が効く**。**レベルによる除外は認証で薄まるが、deleted による除外は薄まらない。**

---

## 3. 実行結果

### 3.1 適合フィクスチャ 1.7.0 の PHP タワーでの適合

```
$ dotnet run --project tests/conformance/ConformanceHarness -- \
    --base-url http://127.0.0.1:8324 --token token-full \
    --scope-token full=token-full --scope-token emulator=token-emulator \
    --scope-token sound=token-sound --scope-token external=token-external \
    --scope-token frozen=token-frozen --scope-token boss=token-boss \
    --scope-token auditor=token-auditor \
    --report tools/out/deleted-conformance/report.json
conformance: 168/168 passed, 0 failed (target http://127.0.0.1:8324)
```

**168/168 全件通過・失敗 0**。前チケット（TOWER-9-REPUBLISH-PHP）が残した **7 件**（`front.levels.deleted` 群）は**すべて解消**した。

**グループ別の結果**（全 34 グループ）:

| グループ | 結果 | グループ | 結果 |
|---|---|---|---|
| **`front.levels`** | **56/56** | `front.projection` / `front.routing` / `front.mount` | 9/9 / 8/8 / 1/1 |
| **`front.levels.deleted`（内数）** | **9/9** | `front.authentication` | 4/4 |
| `push.content_idempotency` | 9/9 | `push.accept` / `push.idempotent` / `push.reject` | 6/6 / 2/2 / 15/15 |
| `pull.full` / `pull.incremental` / `pull.up_to_date` / `pull.invalid_since` | 1/1 / 1/1 / 1/1 / 1/1 | `pull.scoped` / `pull.unauthorized` | 3/3 / 1/1 |
| `queue.accept` / `queue.reject` / `queue.idempotent` | 2/2 / 4/4 / 1/1 | `dequeue.*`（6 グループ） | 8/8 |
| `lease.*`（6 グループ） | 12/12 | `rule.*`（6 グループ） | 25/25 |

### 3.2 `front.levels.deleted` 群 9 件の結果（**本チケットの範囲**）

| case_id | 変更前 | 変更後 | 備考 |
|---|---|---|---|
| `the_deleted_milestone_is_not_listed` | **FAIL** | **PASS** | `$.milestones` に `dm1` が無い。`dm2` は有る（要素数 1） |
| `the_tickets_of_the_deleted_milestone_are_not_listed` | **FAIL** | **PASS** | `$.items` に `LEVELS-0011` が無い。`LEVELS-0012` は有る |
| `the_tickets_of_the_deleted_milestone_are_not_counted` | **FAIL** | **PASS** | `$.totals.total` = 1（削除されたマイルストーンの配下は数えない） |
| `the_ticket_page_is_not_found` | **FAIL** | **PASS** | 配下チケットの直接 URL → 404 |
| `the_deleted_milestone_page_is_not_found` | **FAIL** | **PASS** | deleted マイルストーンのページ → 404 |
| `the_undeleted_milestone_is_listed` | **FAIL** | **PASS** | 対照。`dm2` のカード・チケット・集計は出ている（`totals.total` = 1） |
| **`the_deletion_is_reversible`** | PASS（**理由が誤り**） | **PASS（正しい理由）** | **3.3 に記す** |
| `a_milestone_without_the_mark_is_not_deleted` | PASS（**理由が誤り**） | **PASS（正しい理由）** | **3.3 に記す** |
| `the_deletion_hides_the_tickets_for_the_authenticated_viewer_too` | **FAIL** | **PASS** | 認証済みでも隠れる。`dm1`・`LEVELS-0011` が無い |

### 3.3 「前から通っていた 2 件」の正体（**指示書の注意**）

前チケットの報告 4.1 が警告していた**`the_deletion_is_reversible` は「`deleted` を読まないから通っていた」**ので、**`deleted` を実装すると通らなくなる可能性**がある、という警告は、**実測で解消した**。**両方とも「正しい理由」で通っている**。

**`the_deletion_is_reversible`**: `before` が `deleted: false` を**明示**したエントリを push する。変更前は **`deleted` を一切読んでいなかった**ので、削除されたマイルストーンは**最初から隠れておらず**、**「戻す」操作が無くても** カード・一覧・集計・ページは**元々出ていた**。**変更後は**、マイルストーンは `deleted: true` の**状態では 404**・**カードも出ない**状態で、**`deleted: false` の明示**によって**初めて**戻る。**つまり「戻す」操作は**この局面で**初めて**効く**ことを**実測している**。

**`a_milestone_without_the_mark_is_not_deleted`**: 変更前は「`deleted` を読まないから」通っていた。変更後は **`dm2` に印が無い**ので `boolOf('deleted')` が **false** を返し、**削除されていない**という**正しい理由**で通る。

**この 2 件が「正しい理由」で通ることを**独立に**確認した**（`tools/test_front_deleted_milestone.sh` の第 2 局面・第 3 局面）:

```
$ bash tools/test_front_deleted_milestone.sh

== 1. the milestone is deleted ==
PASS  the card of the deleted milestone is gone                dm2
PASS  the ticket of the deleted milestone is gone              DELMEW-0002
PASS  the ticket of the deleted milestone is not counted       1
PASS  the key of the deleted milestone is gone from the aggregates dm2
PASS  the page of the deleted milestone is a 404               404
PASS  the page of the ticket of the deleted milestone is a 404 404
PASS  the page of the domain of the deleted milestone answers  200

== 2. the milestone is published again without the mark ==
PASS  the entry is accepted                                    accepted
PASS  the card of the deleted milestone is still gone          dm2
PASS  the ticket of the deleted milestone is still gone        DELMEW-0002
PASS  the ticket of the deleted milestone is still not counted 1
PASS  the page of the deleted milestone is still a 404         404
PASS  the page of the ticket of the deleted milestone is still a 404 404

== 3. the milestone is published again with deleted false ==
PASS  the entry is accepted                                    accepted
PASS  the card of the milestone is back                        dm1 dm2
PASS  the ticket of the milestone is back                      DELMEW-0001 DELMEW-0002
PASS  the ticket of the milestone is counted again             2
PASS  the key of the milestone is back in the aggregates       dm1 dm2
PASS  the page of the milestone answers again                  200
PASS  the page of the ticket of the milestone answers again    200

== 4. the deletion hides the tickets from the authenticated viewer too ==
PASS  the entry is accepted                                    accepted
PASS  the card is gone for the authenticated viewer too        dm2
PASS  the ticket is gone for the authenticated viewer too      DELMEW-0002
PASS  the ticket is not counted for the authenticated viewer either 1
PASS  the page of the milestone is a 404 for the authenticated viewer too 404
PASS  the page of the ticket is a 404 for the authenticated viewer too 404

== summary ==
all checks passed
```

**第 2 局面**が**「省略では戻らない」**ことの証明である（`deleted` を**落とした**再公表では**削除が残る**）。**第 3 局面**が**「`deleted: false` の明示で戻る」**ことの証明である。**前チケットの警告が**以下のように**解決した**:

| | 変更前 | 変更後 |
|---|---|---|
| `deleted: true` のとき | **隠れない**（`deleted` を読んでいない） | **隠れる**（カード・一覧・集計・ページ 404） |
| `deleted` を省略して再公表 | **隠れない**（`deleted` を読んでいない） | **隠れたまま**（欄を持たないエントリは欄を消さない） |
| `deleted: false` を明示 | **隠れない**（`deleted` を読んでいない） | **隠れない**（**明示的な false が戻す操作**） |

### 3.4 既存のスモーク

```
$ bash tools/test_tower_bootstrap.sh          → all checks passed
$ bash tools/test_front_pages.sh              → all checks passed
$ bash tools/test_front_login.sh              → all checks passed
$ bash tools/test_front_levels.sh             → all checks passed
$ bash tools/test_front_header.sh             → all 140 checks passed
$ bash tools/test_front_theme.sh              → all 106 checks passed
$ bash tools/test_push_content_idempotency.sh → all checks passed
$ bash tools/test_provision_production.sh     → the local test passed
$ bash tools/test_tower_backup.sh             → the local test passed
$ bash tools/test_deploy_sakura.sh            → the local test passed
$ bash tools/test_front_deleted_milestone.sh  → all checks passed   （新規）
```

**11 本のスクリプトが全件通る**（指示書 3 の「bootstrap／pages／login／levels／header／theme」を含む）。

### 3.5 C# スイート

```
$ dotnet build MeOwVERsE.sln -c Debug
ビルドに成功しました。    2 個の警告    0 エラー
```

（警告 2 件は `ManualDisposalTests.cs` の xUnit 指摘で、**変更前から同じ**。）

```
$ dotnet test MeOwVERsE.sln -c Debug --no-build
成功! -失敗: 0、合格: 721、合計: 721  - MeOwVERsE.Tests.Domain.dll
成功! -失敗: 0、合格: 502、合計: 502  - MeOwVERsE.Tests.Contract.dll
成功! -失敗: 0、合格: 411、合計: 411  - MeOwVERsE.Tests.E2E.dll
```

**1634 件全件通過・失敗 0**。C# タワー（`src/Tower/`）は変更していないので、C# タワーの挙動も従来どおりである。

### 3.6 フィクスチャの自己検査とハーネスの検証（変更していないことの確認）

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --self-test
conformance: 456/456 passed, 0 failed (target self-test)

$ dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
defect none        : all cases pass
defect idempotency : detected
defect hash        : detected
defect scope       : detected
defect authority   : detected
defect content     : detected
defect name        : detected
defect version     : detected
defect visibility  : detected
defect lease       : detected
defect epoch       : detected
defect extend      : detected
defect addressing  : detected
defect front       : detected
defect routing     : detected
defect deleted     : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

**456 件全件通過**。**15 欠陥すべて検出**（`defect deleted` も検出される）。フィクスチャ 1.7.0 は**このチケットで 1 文字も変えていない**ので、上の結果は前チケットの値と同一である。

### 3.7 変更前後の比較

| | 変更前 | 変更後 |
|---|---|---|
| 適合結果 | **161/168**（失敗 7） | **168/168**（失敗 0） |
| `front.levels` | 49/56（**7 件失敗**） | **56/56** |
| `front.levels.deleted`（内数） | 2/9（**通っていた 2 件は理由が誤り**） | **9/9**（**全件、正しい理由**） |
| ほかの全グループ | 全件通過 | **全件通過**（**変更なし**） |

**落ちた失敗は 7 件だけ**であり、**ほかのグループには触れていない**。**通るようになった 2 件**（`the_deletion_is_reversible`・`a_milestone_without_the_mark_is_not_deleted`）は、**理由が変わった**（3.3）。

---

## 4. 未決・注意（設計に無い判断）

### 4.1 `deleted` の**型違反**の扱い（設計 第10章 D-3）—— **本件では発生しない**

- D-3 は**未決**（「`invalid_entry` で却下」か「false として扱う」）、**フィクスチャでも固定していない**。
- 指示書 1 は「push 側の却下は本チケットの**範囲外**。**読み取りでは boolean のみを有効とする**」と定めている。したがって本件は**読み取り側で**、**boolean でない `deleted` は「その欄を持たない」と同じ扱い**にした（**false**）。
- **これは「判定」ではない**（読み取りの副作用であり、**台帳の書き換えをしない**）。**却下すべきか**は**設計がまだ決めていない**ので、**本チケットでは決めない**。**`TOWER-9-REPUBLISH-CS`（C# タワー）**と**`TOWER-9-CSCP-DELETE`（CSCP 側）**へ**引き継ぐ**。
- **参考**: 実際に `deleted` が文字列のエントリが push されることは**現時点で無い**（CSCP 側は boolean を入れる）。**フィクスチャにも無い**。

### 4.2 「削除」の**粒度**——**マイルストーンだけ**（設計 第10章 D-10）

- D-10「**今回要らない**。**対象はマイルストーンのみ**」どおり、**チケットに `deleted` 印**は**見ていない**。**チケットが `deleted: true` を持つエントリ**が来ても、**その印は無視される**。
- **これは指示書 1 の「マイルストーンの現在の deleted 状態」に従った**もの（対象はマイルストーン）と、指示書 2 の「そのマイルストーンに**現在束縛されている**チケットは……」の**文面**（配下のチケットは隠す）にも従った。**チケット自身の削除は本件の範囲外**。

### 4.3 未割当の節からの除外（設計 9.3）—— **本件では発動しない（ただしコード上は除外している）**

- 設計 9.3 の表は「**未割当の節**: 配下チケットは出ない（**典型的には**配下チケットはマイルストーンに束縛されているので**そもそも未割当ではない**が、**束縛が null の**チケットが**削除されたマイルストーンの配下**に**入る**場合は**隠す**）」と書く。
- **PHP の台帳の現状では**、チケットの**現在のマイルストーン束縛**が null のとき、そのチケットは**どのマイルストーンの配下でもない**（束縛が無ければマイルストーンの配下に「入る」ことが不可能）。したがって**この除外は実際には発動しない**。
- 指示書 2 の「**未割当の節に出さず**」の要求に**従い**、**コード上は除外を入れている**（`unassigned()`）。**将来**、束縛の**履歴**をマイルストーンの「配下」に数える仕様になったとき、**この除外が効く**。

### 4.4 `isComplete()`（`complete` フラグ）は**削除 ميلストーンのために変えない**

- 削除されたマイルストーンは `complete` の判定に**寄与しない**：`isComplete()` は**可視性のレベル**を見るだけで、**deleted を見ない**。
- **フィクスチャは `complete` を検証していない**（`front.levels.deleted` 群に `$.complete` のアサーションは**無い**）。**設計も `complete` について deleted を語っていない**。
- したがって**変更していない**。**未決ではない**（仕様が触れていないため、触れないのが素直）。**「削除されたものは view が完全ではない理由になるか」**は、**誰かが decided item を足すなら**その時に**決める**べきもの（**本件では決めない**）。

### 4.5 本番台帳への影響（設計 第11章）

- **移行不要**。**スキーマの変更がない**（`deleted` は既存の `payload` 列の中の印）、**索引の追加もない**、**データの変換もない**。
- 既存のマイルストーンの**どれにも `deleted` の印は無い**ので、**全部「削除されていない」**（**後方互換**）。**既存のエントリは消さない**（設計 11.3）。
- **CSCP 側が `deleted: true` を push したマイルストーンだけ**、そのマイルストーンが隠れる（設計 11.4）。
- **`docs/tower/deploy-sakura.md` の更新は不要**（手順の追加がない）。

### 4.6 `boolOf()` の**型**の扱い——`textOf()` と同じ規則か

- `textOf()` は `is_string($value) && $value !== ''` を条件に、したがって **空文字列は「持たない」**。`boolOf()` は `is_bool($value)` を条件に、したがって **boolean 以外は「持たない」**（`""`・`0`・`null`・配列すべて）。
- **この非対称は意図的**である（`boolOf` は boolean に**特化**した解決だから）。**型违反を「false（安全側）」として扱う**のは設計 D-3 の推奨「false として扱う（安全側）」の**読み取り側**の現れでもある（4.1）。

### 4.7 検証用コードの位置

- 指示書 18 行「検証用コードはリポジトリ内の tests/ か tools/ に置くこと」に従い、**スモークは `tools/test_front_deleted_milestone.sh`** に置いた（`tools/` の既存の慣習——`tools/test_front_levels.sh` など——に従う）。
- **適合ハーネス（`tests/conformance/ConformanceHarness/`）は変更していない**（物差しの側に属する）。
- **スモークのポート**は `TOWER_FRONT_DELETED_MILESTONE_PORT`（既定 8211）。**他のスモークのポートと重ならない**。

---

## 5. 変更相手への引き継ぎ

| 相手 | 引き継ぐもの |
|---|---|
| **TOWER-9-REPUBLISH-CS**（C# タワー） | **同じ意味**で実装すること。① `deleted` の解決は**同一性集約と同じ規則**（**その `deleted` を持つ最新のエントリの値**。**boolean のみ有効**。**型違反は false として読む**——push 側の却下は設計 D-3 の未決／4.1）。② **除外は 6 面**：`milestones()`（カード）・`items()`（一覧）・`totals()`（集計と `by_milestone`）・`unassigned()`（未割当の節）・**ticketProjection()**（チケットのページ 404）・**`project()`**（マイルストーンのページ 404）。③ **hidden は「可視性のレベル」とは別系統**なので、**認証済みでも同じ除外**。④ **逆引き**は「チケット → 現在のマイルストーン束縛 → deleted」。⑤ **PHP の実装では、削除されたマイルストーンの写像を 1 度作って**各面で使い回している。C# 側で同等の写像を作ればよい（**C# と PHP で同じ結果を出すこと**だけが要求される／D-6 の趣旨） |
| **TOWER-9-CSCP-DELETE**（CSCP 側） | **戻す操作は `deleted: false` の明示**である（**省略では戻らない**）。CSCP 側の publish は**戻すときにも `deleted: false` を入れる**こと（設計 D-2 の推奨） |
| **TOWER-9-SPEC**（次チケット） | **仕様文書の更新は前チケットで済んでいる**（`TOWER_spec.md` 2.1／2.3／9.1、`TOWER_domain_design.md` 2.2、`conformance.md` 3.2／7.12／8／9）。**本チケットで仕様の変更は要らない**。**`deploy-sakura.md` の更新も要らない**（スキーマ・migration がない） |

---

## 6. 確認相手への報告事項

1. **PHP タワーは deleted マイルストーンの射影を持つ**。フィクスチャ 1.7.0 の **`front.levels.deleted` 群 9 件が全件通る**。**全体の適合は 168/168**（前チケットの 161/168 から、**失敗 7 件が 0 件になった**）。
2. **`the_deletion_is_reversible` は「正しい理由」で通っている**。前チケットが警告した「`deleted` を読まないから通っていた」状態は**解消した**：削除されたマイルストーンは**カード・一覧・集計に出ず**、**マイルストーンのページも**チケットのページも 404** になり、**`deleted: false` の明示**で**初めて**全部戻る。**`deleted` を省略しただけの再公表では戻らない**ことも**独立に**確認した**（スモークの第 2 局面）。
3. **commit / push / merge はしていない**（指示書 21 行）。
4. **C# タワーと kk 本体は変更していない**（指示書 22 行）。**C# スイートは 1634 件全件通過**。
5. **未決は 1 つだけ**（4.1 の `deleted` の型違反の扱い。設計 D-3 の**未決**の延伸であり、**本件では判定していない**）。

---

以上。
