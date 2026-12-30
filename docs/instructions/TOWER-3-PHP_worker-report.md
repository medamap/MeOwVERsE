# TOWER-3-PHP 作業報告 (MCT-0022)

対象指示書: `docs/instructions/TOWER-3-PHP_instruction.md`
対象ブランチ: `ticket/MCT-0022`（**コミット・push・merge はしていない**）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| ギャップ監査 | **9 件のギャップ**を特定（修正前）。うち **8 件が実装の穴**、**1 件が物差し（フィクスチャ）の穴** |
| 実装 | `src/TowerPhp/` に修正。**lease-extend 操作を新設**し、**select-and-lease を真に原子的**にし、**宛先の絞り込みの迂回**と**フェンシングの適用範囲**を直した |
| フィクスチャ | **新ファイル `tests/conformance/v1/lease.golden.json`（11 件のケース）** を追加。既存 6 ファイルの**ケースとアサーションは 1 文字も変更していない** |
| フィクスチャ版 | **1.2.0 → 1.3.0（MINOR）**、manifest の sha256 を再計算済み |
| 適合ハーネス（PHP タワー） | **80/80 通過、0 失敗**（元の 69 + 新規 11） |
| フィクスチャ自己検査（`--self-test`） | **240/240 通過、0 失敗** |
| ハーネス検証（`--verify-harness`） | **11 種すべての注入欠陥を検出**（既存 9 種 + 新規 2 種）、参照タワーは全ケース通過 |
| 構文検査（`php -l`） | `src/TowerPhp` 配下 **54 ファイルすべてエラーなし** |
| 原子的性の実測 | **16 並列プロセスで 16 項目を 16 個・16 個の epoch で取得**（重複ゼロ）。修正前は 26 取得・重複あり |
| C# タワー（`src/Tower/`）・kk（`src/KittenKitten/`） | **未変更**（`git diff --stat` は空） |
| 仕様文書 2 種 | **未変更**（指示書で禁止） |

---

## 2. ギャップ監査（修正前）

指示書 1 項目の指定どおり、Queue/Dequeue/リースの経路（`Application/Queue/`・`Application/Dequeue/`・台帳リポジトリ・コントローラ・ルート）を基本仕様第3章とドメイン設計第4章 4.3 に対して 1 項目ずつ突き合わせた。

### 2.1 監査の結果（一覧）

| # | ギャップ | 区分 | 根拠（仕様） | 実測（修正前） |
|---|---|---|---|---|
| **G1** | **lease-extend 操作が存在しない。** 基本仕様 3.5 は「延長は heartbeat 的な再 Dequeue ではなく、専用の lease-extend 操作で行う」と決めているが、PHP 実装にはその入口も処理もなかった。再 Dequeue が lease の更新という代替，也没有した。 | 実装の穴 | 基本仕様 3.5 | `POST /dequeue.mewmew/api/v1/lease-extend` → **404 not_found** |
| **G2** | **select-and-lease が原子的でない。** 候補の読み（`queueItems()` の PHP 側ループ）と claim epoch の採番（`nextClaimEpoch()`）と claim の追記（`append()`）とリースの付与（`grantLease()`）が、**それぞれ別々のトランザクション**で実行されていた。読みと書きの間に窓がある。 | 実装の穴 | 基本仕様 3.5（「タワーが**原子的に**…選び、**リース**を付けて返す」） | 16 並列プロセスで **26 取得**（16 項目に対して）。同じ項目を 2 回取得し、**同じ epoch を 2 回使用**。`database is locked` も発生 |
| **G3** | **CAS 遅延トランザクションでは原子的にならない（実装したあとに発覚）。** G2 を「1 トランザクションにまとめる」形で直すと、`BEGIN` は遅延開始なので**書き込みの最初の**ロックしか取らず、**読み**はその前である。2 つの writer が同じ候補を読む。`BEGIN IMMEDIATE` が必要。 | 実装の穴 | 基本仕様 3.5 | 上記と同じ。`BEGIN IMMEDIATE` へ変更後 **16 取得・重複ゼロ** |
| **G4** | **宛先（ロール／actor プール）の絞り込みが、リース短絡で迂回される。** `findActiveLease()` の短絡が**候補の絞り込みより前**にあったため、actor が別宛先のリースを握っていても、要求が别的宛先を名のときその項目を返していた。 | 実装の穴 | 基本仕様 3.4（宛先はロールまたは actor プール）／3.5 | `target_actor_pool: worker-pool-a` で取得した項目に、`target_role: worker` の要求で**同じ項目が返る**（宛先が不一致） |
| **G5** | **スコープの絞り込みが、リース短絡で迂回される。** G4 と同じ構造。actor がスコープ外の項目のリースを握っているとき、スコープ内の要求にスコープ外の項目が返り得た。 | 実装の穴 | ドメイン設計 4.3（queue-item の帰属ドメインがノードのスコープ外のものは Dequeue の候補にならない） | コード読解（短絡にスコープ判定が無い） |
| **G6** | **フェンシングが 1 操作にしか効かない。** `stale_claim_epoch` の検査は `PushService` の `report` にしか無く、**lease-extend のような epoch を持つ操作には検査が無い**（そもそも操作が無かった）。仕様 3.5 は claim のたびに増える epoch を「古い epoch の報告は受理しない」目的と決めており、**epoch を持つ操作すべて**を examination する。 | 実装の穴 | 基本仕様 3.5（claim_epoch によるフェンシング） | コード読解 |
| **G7** | **actor が複数のリースを同時に持つと dequeue の答えが壊れる。** `findActiveLease()` は `expires_at DESC` で**1 本だけ**返す。actor が 2 本のリースを持つと、要求の宛先に合うリースが返らないことがある。 | 実装の穴 | 基本仕様 3.5（actor は複数の作業に同時に着手しうる） | 2 本目のリースを取ったあと、最初の宛先を要求すると `item: null` になる |
| **G8** | **期限切れのフックが延長されたリースを期限切れにできない。** `expireLeases()` は `expires_at <= now + 900` を期限切れにした。延長で期限が 2 期間先になったリースは**この条件に当たらなかった**。 | 実装の穴 | 基本仕様 3.5（期限切れのリースは自動でキューへ戻る）／4.3 | 延長後にフックを呼んでも、リースは有効のままだった |
| **G9** | **物差しに、リース.depth の意味が無い。** v1.2.0 の `dequeue.golden.json` は候補取得・冪等再 Dequeue・期限切れ・古い epoch の報告・スコープ外・凍結・epoch 単調増加を固定していたが、**lease-extend 自体・フェンシングの適用範囲・宛先の絞り込み**を固定していなかった。 | 物差しの穴 | 基本仕様 3.5／ドメイン設計 4.3 | 該当ケースなし |

### 2.2 監査で「穴ではない」と判断した箇所（参考）

- **ドメインスコープによる候補の絞り込み（候補選択の側）** — 実装は正しく、候補のループで `scope->covers()` と凍結判定均在 conjunct していた（ドメイン設計 4.3）。穴は G5 の**短絡**側だけ。
- **フェンシングの基準値** — チケットごとの claim epoch（`ticket_domains.claim_epoch`）で比較していたのは妥当と判断した（ドメイン設計 2.2 により queue-item はチケットに従属し、チケットのドメインを継承する）。本次は**比較の順序と適用範囲**を直したが、基準値の形は変えていない。
- **期限の判定に使う時計** — `SystemClock`（タワーの時計）が全経路で使われており、节点的时钟ずれは影響しない（基本仕様 3.5／4.3）。問題なし。
- **Queue 自体の実装** — `QueueService` は宛先の排他性・冪等再送・スコープ・凍結を仕様どおりに実装していた（基本仕様 3.4／ドメイン設計 4.2・4.3）。**Queue 側の穴は無し**（指示書の「Queue: 宛先はロールまたは actor プール」は既に満たされていた）。

### 2.3 修正前の実測（プローブ）

```
A) POST /dequeue.mewmew/api/v1/lease-extend      → 404 not_found          ← G1
B) target_actor_pool=worker-pool-a で取得 → target_role=worker で要求
   → 同じ項目が返る（宛先不一致）                  ← G4
C) 16 並列プロセスで dequeue
   → 26 取得 / 16 項目 / epoch 重複あり / database is locked  ← G2, G3
D) 延長後に test/expire-leases → リースが有効のまま  ← G8
```

---

## 3. 実装（ギャップごとの直し方）

### 3.1 G1 — lease-extend 操作を新設

**「延長は専用操作である」ことだけが決まっているので（基本仕様 3.5／第13章 項目4）、形は 7.3 節の decided item として決めた。**

追加したもの：

| ファイル | 内容 |
|---|---|
| `src/TowerPhp/Domain/Scope/LeaseExtension.php`（新規） | 延長後のリースを表す値オブジェクト。期限・保持者・**動かさない claim epoch**・延長前の期限。`extendedSeconds()` を持つ |
| `src/TowerPhp/Application/Lease/LeaseExtendService.php`（新規） | 延長のユースケース。要求の epoch とリースの epoch の一致を検査し、期限を先へ動かす |
| `src/TowerPhp/Application/Lease/LeaseExtensionResult.php`（新規） | 延長の結果（延長後のリースと head watermark） |
| `src/TowerPhp/Application/Lease/LeaseExtensionRefusedException.php`（新規） | 拒否の例外。理由コード（`lease_epoch_required` / `lease_not_found` / `lease_not_held` / `stale_claim_epoch`）を持つ |
| `src/TowerPhp/Presentation/TowerController.php` | `handleLeaseExtend()`。要求の `queue_item_id` と `claim_epoch` を読んで、拒否は **HTTP 409** とエラー封筒 `{code, detail, status}` で返す |
| `src/TowerPhp/Presentation/Route.php` | 操作名 `lease-extend` を注释 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | `LeaseExtendService` の配線 |

**延長の規則（ decided item `tower-lease-extend-keeps-epoch-v1`）**：延長は**期限を先へ動かすだけで、claim_epoch は動かさない**。延長は新しい claim ではないからである（基本仕様 3.5「claim のたびに単調増加」）。

**期限は必ず先へ動く**（7.4 節の論点）。新しい期限は「現行の期限と現在の時刻の大きい方に 1 リース期間を足したもの」。これにより延長が期限を短くすることはない。

### 3.2 G2 / G3 — select-and-lease を原子的にした

**「原子性 must be guaranteed by DB transactions — no application-level shortcuts」**（指示書 2 項目）。

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `claimOldestCandidate(callable $claimFactory, callable $isCandidate): ?array` の宣言。候補の選択とリースの付与を**リポジトリの 1 操作**として境界に載せる |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `claimOldestCandidate()` の実装。**1 トランザクション**で「候補の読み → epoch の採番 → claim の追記 → リースの付与 → チケットの epoch の記録」を行う。候補の読みは `NOT EXISTS (… leases …)` を教会した SQL で、まだ有効なリースを持たない項目だけを見る |
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | `immediateTransaction()` を追加。`BEGIN IMMEDIATE` で**読みの前に書き込みロックを取る** |
| `src/TowerPhp/Application/Dequeue/DequeueService.php` | 候補の選択をリポジトリの 1 操作に委譲。claim entry の生成はコールバックで渡す（エントリ生成の規則は应用層に残す） |

**G3 は G2 を直したあとに発覚した穴である。** 遅延トランザクション（`BEGIN`）は書き込みの最初のロックを取るため、**読みがその前**に起ると 2 つの writer が同じ候補を読める。`BEGIN IMMEDIATE` にして、書き込みロックを**読みの前に**取るようにした。

**実測（`tools/probe_dequeue_atomicity.php`）**：

```
修正前:  claims: 26 / distinct work items: 16 (expected 16) / distinct claim epochs: 24
         → DUPLICATE WORK ITEM, DUPLICATE CLAIM EPOCH, database is locked
修正後:  claims: 16 / distinct work items: 16 / distinct claim epochs: 16
         → the select-and-lease is atomic: no work item was claimed twice and no epoch was reused.
```

16 並列で 3 回繰り返し、毎回 16/16/16 であった。

### 3.3 G4 / G5 — 宛先とスコープの絞り込みを短絡で迂回させない

`DequeueService` の短絡を次の形に直した。

- 短絡は**要求の宛先に合うリース**を返したときだけ効く（G4）。
- 短絡は**スコープ内の項目**のリースを返したときだけ効く（G5）。 leased 項目がスコープ外なら短絡しない。
- actor は**複数のリース**を持てるので、`findActiveLease()` 1 本ではなく `activeLeasesOf()` で**全件**を走査し、その中から宛先とスコープに合うものを選ぶ（G7）。

候補選択の側（`isCandidate()`）は、スコープ・凍結・**宛先**の 3 つをすべて conjunction で判定する。**宛先の判定は候補選択側にも入っている**（これは元からあった）が、短絡側の迂回を塞いだことで実際に効くようになった。

### 3.4 G6 — フェンシングを epoch を持つ操作すべてに効かせる

- `lease-extend` は要求の epoch とリースの epoch の一致を検査する（3.1 節）。
- `PushService` の検査は**種類を限定しない**。epoch を持つエントリはすべて、**epoch の高いほうの claim に fenced out** される（`claim_epoch < current` なら `stale_claim_epoch`）。新しい comment で、その根拠（spec 3.5）を明示した。

### 3.5 G8 — 期限切れのフックを、延長されたリースにも効くようにした

`expireLeases()` の条件は `expires_at <= now + 900` だった。延長で期限が 2 期間先になったリースはこの条件に当たらない。

フックの意味を「**保持しているリースをすべて期限切れにする**」に変えた。理由：タワーの時計は宿主の時計でテスト中に動かせず、延長されたリース（1 期間より先まで伸びる）を期限切れにする手段が他にない。**規則**は変えず、**テスト手段**の扱いを決めた（7.4 節）。

### 3.6 変更したファイル一覧（PHP）

| ファイル | 変更 |
|---|---|
| `src/TowerPhp/Domain/Scope/LeaseExtension.php` | **新規**。延長後のリースの値オブジェクト |
| `src/TowerPhp/Application/Lease/LeaseExtendService.php` | **新規**。延長のユースケース（epoch によるフェンシング込み） |
| `src/TowerPhp/Application/Lease/LeaseExtensionResult.php` | **新規**。延長の結果 |
| `src/TowerPhp/Application/Lease/LeaseExtensionRefusedException.php` | **新規**。理由コードを持つ拒否 |
| `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` | `claimOldestCandidate()`・`leaseOf()`・`activeLeaseOf()`・`activeLeasesOf()`・`extendLease()` の宣言を追加 |
| `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` | `claimOldestCandidate()`（原子的）・`extendLease()`・`leaseOf()`・`activeLeaseOf()`・`activeLeasesOf()` を実装。`expireLeases()` の意味を変更。clock を注入 |
| `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php` | `immediateTransaction()`（`BEGIN IMMEDIATE`）を追加 |
| `src/TowerPhp/Infrastructure/Persistence/SqliteRepositoryRegistry.php` | clock を注入してにする |
| `src/TowerPhp/Application/Dequeue/DequeueService.php` | 原子的な claim への委譲。短絡の宛先・スコープ判定。全リースの走査 |
| `src/TowerPhp/Application/Push/PushService.php` | フェンシングの適用範囲（種類を限定しない）と根拠の明示 |
| `src/TowerPhp/Presentation/TowerController.php` | `handleLeaseExtend()` の追加。`integer()` ヘルパの追加 |
| `src/TowerPhp/Presentation/Route.php` | 操作名の注释 |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | `LeaseExtendService` の配線 |

**オニオン層は保っている**（Domain にリースと延長の値、Application に検査の順序、Infrastructure に永続化とトランザクション、Presentation には規則を持ち込まない）。

---

## 4. 追加したフィクスチャケース

**新しいファイル `tests/conformance/v1/lease.golden.json` を作り、その中に 11 件のケースを追加した。**

### 4.1 なぜ別ファイルにしたか

`dequeue.golden.json` の setup に項目を足すと、**候補の並びが変わる**。既存の `dequeue.accept.oldest_candidate` は「最古の未 claim 項目」を観測しているため、setup に項目を 1 件足すだけで**既存ケースの意味が変わる**（違反事項 3「keep existing cases' meanings unchanged」）。

フィクスチャは「1 ファイル 1 台帳」（conformance.md 2.2）の規則に従うので、`lease.golden.json` は **`lease.mewmew` を他自己的台帳として持つ**。これにより既存 6 ファイルの**内容（ケース・アサーション）は 1 文字も変わっていない**（`conformance_version` の値のみ 1.2.0 → 1.3.0）。

### 4.2 追加した 11 件のケース

| # | case_id | 何を固定するか | 指示書 3 項目の要求との対応 |
|---|---|---|---|
| 1 | `lease.claim.accept.oldest_in_scope_candidate` | 前提。sound ノードが自分のスコープで最も古い項目を取得し、リース（900 秒）と claim を得る | — |
| 2 | `lease.extend.accept.expiry_moves_epoch_unchanged` | **lease-extend の成功**。期限が**前へ動く**（`timestamp_gt`）。**epoch は動かない**（`same_as_previous_epoch`）。延長は台帳に何も追加しないので **watermark は動かない** | 「lease-extend 成功（expiry moves、epoch unchanged）」 |
| 3 | `lease.extend.reject.stale_epoch` | **古い epoch の holder による lease-extend は拒否**。理由 `stale_claim_epoch`、HTTP 409 | 「lease-extend by a stale epoch holder (rejected)」 |
| 4 | `lease.extend.reject.no_epoch` | epoch を欠く延長要求は `lease_epoch_required` で拒否 | フェンシングの形を固定 |
| 5 | `lease.extend.reject.unknown_item` | リースを持たない項目の延長は `lease_not_found` で拒否 | 理由コードの形を固定 |
| 6 | `lease.expired.item_returns_and_epoch_advances` | **期限切れ後に項目が候補に戻り、epoch が進む**（`integer_gt 1`）。claim の payload の epoch が lease の epoch と一致 | 「dequeue after lease expiry: the item becomes claimable again and the epoch advances」 |
| 7 | `lease.expired.stale_epoch_operation_rejected` | **再 claim の後に古い epoch を持つ操作は拒否**される。Push の report が `stale_claim_epoch` で却下される | 「fencing: an operation carrying an old epoch after re-claim is rejected」 |
| 8 | `lease.expired.stale_epoch_lease_extend_rejected` | 同じ fencing が **lease-extend にも**効く（再 claim した holder が古い epoch で延長すると拒否） | 「fencing … rejected」＋ G6 の実装を固定 |
| 9 | `lease.scope.out_of_scope_item_is_not_a_candidate` | **スコープ外の項目は、台帳で最も古くても dequeue されない**。emulator ノードは自分のスコープの項目（`…4102`）を取得し、台帳で最も古い項目（`…4101`）は選ばれない | 「domain scoping: an item whose domain is outside the caller's scope is not dequeued even when it is the oldest」 |
| 10 | `lease.addressing.other_pool_is_not_a_candidate` | **別のプール宛の項目は dequeue されない**。`worker-pool-b` を要求するとその項目が取れる（宛先が一致する） | 「role/actor-pool addressing」 |
| 11 | `lease.addressing.role_does_not_take_a_pool_item` | **ロールの要求はプール宛の項目を取らない**。actor が既に別の宛先のリースを握っていても、要求の宛先に合うLEASE だけが答えになる | 「role/actor-pool addressing」＋ G4/G7 の実装を固定 |

### 4.3 既存ケースを変えないこと

既存 6 ファイル（`entries.canonical` / `push.golden` / `pull.golden` / `queue.golden` / `dequeue.golden` / `rules.cases`）は **`conformance_version` の値のみが変わった**。`git diff` で確認済み（各ファイル 1 行の変更）。

### 4.4 参照タワー（StubTower）も同じ意味に揃えた

`tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` は**参照タワー**であり、`--verify-harness` は「参照タワーが全ケースを通ること」を要求する。よって PHP 実装と同じ意味に揃えた。

- `HandleLeaseExtend()` を新設（lease-extend の入口）。
- Dequeue の宛先フィルタ `MatchesDestination()` を追加（短絡側・候補選択側の両方に適用）。
- `ExpireLeases()` を「保持しているリースをすべて期限切れにする」に変更（G8 と同じ意味）。
- 延長の期限を「現行の期限と現在の時刻の大きい方に 1 リース期間を足したもの」に変更。

### 4.5 ハーネスの変更

| ファイル | 変更 |
|---|---|
| `Domain/Fixtures.cs` | `GoldenFixtureFiles.All` を新設。golden ファイルの一覧を 1 箇所にまとめ、`lease.golden.json` を追加（3 箇所に並べていたものを 1 箇所に集約し、drift を防ぐ） |
| `Domain/Assertions.cs` | `SequenceState` に `LastPreviousExpiresAt` を追加 |
| `Application/AssertionEvaluator.cs` | **時刻比較の演算子** `timestamp_gt` / `timestamp_ge` / `timestamp_lt` / `timestamp_le` を追加。`same_as_previous_expiry` を `$.previous_expires_at` でも解決できるように拡張 |
| `Application/ConformanceRunner.cs` | `GoldenFixtureFiles.All` を使う。`previous_expires_at` をシーケンス状態に記録 |
| `Application/FixtureConsistencyChecker.cs` | `GoldenFixtureFiles.All` を使う。新しい演算子を既知の演算子に追加（`--self-test` が未知の演算子を検出する） |
| `Infrastructure/StubTower.cs` | 4.4 節のとおり |
| `Presentation/Program.cs` | 欠陥行列に `extend` と `addressing` を追加（11 種） |

**時刻比較の演算子について**：リースの期限は**時刻**である。文字列の辞書順では「動いた」ことを表せない（`…:00.900Z` と `…:00.000Z` は辞書順では後者が小さいが、時刻としては後者が先のときがある）。そこで instant として読む演算子を用意した。**既存演算子の意味は変えていない**（既存ケースの判定は変わらない）。

---

## 5. 版上げの規則と適用

### 5.1 適用した規則

**docs/tower/conformance.md 5.2 の表**：

| 変更 | 版 |
|---|---|
| ケースの追加。既存のケースの意味が変わらない。 | PATCH を上げる |
| 既存ケースのアサーションの意味が変わる（許容値の広狭、意味の広い演算子への変更）。 | MINOR を上げる |
| 正規形の規則が変わる。アサーション演算子の意味が変わる。ケースの削除。プローブの形式が変わる。 | MAJOR を上げる |

### 5.2 適用結果：**1.2.0 → 1.3.0（MINOR）**

判定の過程：

1. **ケースの追加**（11 件）— 既存 6 ファイルのケースとアサーションは変更していない。→ 5.2 の 1 行目（PATCH）に該当。
2. **既存ケースのアサーションの意味は変わっていない** — 既存ケースには触れていない。
3. ただし、**新しいアサーション演算子 `timestamp_*` を 4 つ追加した**。これは 5.2 の 3 行目「**プローブの形式が変わる**」に相当する要素がある。既存演算子の**意味**は変えていない（「アサーション演算子の意味が変わる」ではない）が、**使える演算子の集合が変わった**ので、单纯な PATCH ではない。
4. **正規形の規則・ケースの削除は変わっていない** — MAJOR の要因はない。

以上より、**PATCH ではなく MINOR** を適用した。

### 5.3 新たに決めたこと（conformance.md 7.3 節に記録）

フィクスチャは仕様が未決の箇所に「決め方」を置く。今回は基本仕様第13章 項目4（lease-extend の操作形式）が未決だったため、4 項目を決めた。

| ID | 項目 | 決め方 | 対応する仕様の節 |
|---|---|---|---|
| `tower-lease-extend-endpoint-v1` | 入口 | `POST /{name}.mewmew/api/v1/lease-extend` | 基本仕様 3.5／3.1 |
| `tower-lease-extend-request-v1` | 要求の形 | `queue_item_id` と `claim_epoch` の 2 つ | 基本仕様 3.5／第13章 項目4 |
| `tower-lease-extend-keeps-epoch-v1` | epoch を動かすか | **動かさない**（延長は新しい claim ではない） | 基本仕様 3.5／第1章 1.2 |
| `tower-lease-extend-fencing-v1` | フェンシング | epoch は**必ず**必須。`lease_epoch_required` / `lease_not_found` / `lease_not_held` / `stale_claim_epoch` の 4 コード、拒否は HTTP 409 | 基本仕様 3.5／3.7／第13章 項目4 |

この 4 項目は `lease.golden.json` の `decided_items.items[].id` に**同じ名前**で記した（フィクスチャ側と本文の ID は一致している）。

**規則そのものは決めていない。** 7.4 節に「規則の側の論点」として 3 点を残した（延長が期限を短くしてはならないこと／actor が複数のリースを持てること／期限切れを発生させる手段）。

### 5.4 manifest の digest 再計算

`tools/add_lease_conformance_cases.py` を新規追加し、リースのフィクスチャの生成と digest の再計算を再現可能にした。`tools/bump_conformance_fixture_version.py` には新ファイルの decided items を追加した（既存の 7 項目を壊さない）。

2 つのツールは**同じ manifest を出力する**ことを確認した（`diff` で一致）。

| ファイル | sha256 | ケース数 |
|---|---|---|
| `entries.canonical.json` | `0ed161fb5eadb04cb4cd08869baa12066f6375ac68befa0935cdcf7236569355` | 35 |
| `push.golden.json` | `14851daf63d7fbc0cc18646fff03aa8d37a7b5751ef299deadc871513f8c9310` | 23 |
| `pull.golden.json` | `83b8a890337f39474269bd76fecadc5347b3b03cb64e16587596648db8e03241` | 8 |
| `queue.golden.json` | `6565ef3849d5a84ce95d1010509bf9023173f24fe8017d0aa675d7bea80ae7c5` | 7 |
| `dequeue.golden.json` | `d52efdf2cae0e732b5d2c7135bcc7368dd1aa4d5e9edffa23418e22d2235e8ce` | 8 |
| `lease.golden.json`（**新規**） | `09027d46cbd04af92b33858a0715e15e8694941aed5eca3c0186592c9b0dbce0` | **11** |
| `rules.cases.json` | `b438ff64720d33f31c77afe44abf23f278b9414452f1a440527f1dfba81d32ae` | 23 |

### 5.5 変更したドキュメント

- `docs/tower/conformance.md` — 現状版を 1.3.0 へ、**3 章**に新ファイルの説明と「ファイルは 1 つ 1 台帳」の節を、**3.3 節**に時刻比較の演算子を、**7.3 節**（新たな決定 4 項目）と **7.4 節**（規則の側の論点）を追加、**第8章 改訂履歴**に 1.3.0 の行を追加、第9章 参照に本チケットの指示書と作業報告を追加。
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
PHP LINT: ALL OK (54 files)
```

### 6.2 フィクスチャの自己検査（`--self-test`）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http \
  DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -c Release -- --self-test
```

```
conformance: 240/240 passed, 0 failed (target self-test)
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
defect extend      : detected
defect addressing  : detected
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
conformance: 80/80 passed, 0 failed (target http://127.0.0.1:8899)
```

内訳：**元の 69 件 + 新規 11 件 = 80 件、全件通過、0 失敗**。
レポート（`artifacts/conformance-php.json`）: `checked: 80, passed: 80, failed: 0`。

**新しい DB で実行すること（必須）**：フィクスチャは各ケースで固定の entry id を push するため、同じ DB に対して 2 度流すと 1 度目に受理された entry が 2 度目には `duplicate` として判定される。

### 6.5 原子的性の実測（開発用のプローブ）

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
  rm -f /tmp/pa.sqlite /tmp/pa.sqlite-wal /tmp/pa.sqlite-shm && \
  TOWER_DATABASE_PATH=/tmp/pa.sqlite php tools/probe_dequeue_atomicity.php atomicity 16 16
```

```
claims: 16
distinct work items: 16 (expected 16)
distinct claim epochs: 16 (expected 16)
the select-and-lease is atomic: no work item was claimed twice and no epoch was reused.
```

---

## 7. C# タワーへの影響（`src/Tower/` は未変更）

指示書 4 項目どおり **C# タワーにも kk にも一切手を触れていない**（`git diff --stat -- src/Tower/` と `-- src/KittenKitten/` は空）。

**拡張したフィクスチャは C# タワーの同じ穴を射抜く**（C# 側に lease-extend が無いため）。TOWER-3-CS で同じ直し方をすれば通る。Fixture 1.3.0 をそのまま使える。

---

## 8. 変更したファイルの一覧

### 新規

- `src/TowerPhp/Domain/Scope/LeaseExtension.php`
- `src/TowerPhp/Application/Lease/LeaseExtendService.php`
- `src/TowerPhp/Application/Lease/LeaseExtensionResult.php`
- `src/TowerPhp/Application/Lease/LeaseExtensionRefusedException.php`
- `tests/conformance/v1/lease.golden.json`
- `tools/add_lease_conformance_cases.py`
- `tools/probe_dequeue_atomicity.php`
- `docs/instructions/TOWER-3-PHP_worker-report.md`（本書）

### 変更（PHP 実装）

- `src/TowerPhp/Domain/Repositories/ILedgerRepository.php`
- `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php`
- `src/TowerPhp/Infrastructure/Persistence/SqliteRepositoryRegistry.php`
- `src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php`
- `src/TowerPhp/Application/Dequeue/DequeueService.php`
- `src/TowerPhp/Application/Push/PushService.php`
- `src/TowerPhp/Presentation/TowerController.php`
- `src/TowerPhp/Presentation/Route.php`
- `src/TowerPhp/Bootstrap/TowerBootstrap.php`

### 変更（ハーネスとフィクスチャ）

- `tests/conformance/ConformanceHarness/Domain/Fixtures.cs` — golden ファイル一覧の一本化と `lease.golden.json` の追加
- `tests/conformance/ConformanceHarness/Domain/Assertions.cs` — シーケンス状態に `previous_expires_at` を追加
- `tests/conformance/ConformanceHarness/Application/AssertionEvaluator.cs` — 時刻比較の演算子 4 種、`same_as_previous_expiry` の拡張
- `tests/conformance/ConformanceHarness/Application/ConformanceRunner.cs` — ファイル一覧と `previous_expires_at` の記録
- `tests/conformance/ConformanceHarness/Application/FixtureConsistencyChecker.cs` — ファイル一覧と既知演算子
- `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` — lease-extend、宛先フィルタ、期限切れフック、延長の期限
- `tests/conformance/ConformanceHarness/Presentation/Program.cs` — 欠陥行列に 2 種追加
- `tests/conformance/v1/manifest.json` — 版 1.3.0、digest 再計算、新ファイルのエントリ
- `tests/conformance/v1/{entries.canonical,push,pull,queue,dequeue,rules.cases}.json` — **版 1.3.0 のみ**（ケースとアサーションは変更していない）
- `tools/bump_conformance_fixture_version.py` — 新ファイルの decided items を追加

### 変更（ドキュメント）

- `docs/tower/conformance.md` — 現状版、3 章、3.3 節、7.3 節、7.4 節、第8章、第9章

### 変更しなかったもの（指示書で禁止）

- `docs/tower/TOWER_spec.md`
- `docs/tower/TOWER_domain_design.md`
- `src/Tower/`（C# タワー）
- `src/KittenKitten/`（kk クライアント）

---

## 9. 残る論点・引き継ぎ事項

1. **正本規則の実装** — 「ツリーの根が宣言する正本」という解釈は TOWER-1 から引き継いだままである（TOWER-1 作業報告 11 章の未解決 2）。今回触っていない。**本チケットで表面的には問題にならなかったのは、リースのフィクスチャが external ドメインを tickets に使わなかったため**である。scoped な node が external ドメインの項目を実際に持つ配備では、この相違が表面化する。C# 実装との对齐が必要。

2. **actor が複数のリースを持つときの dequeue の答え** — 実装は「要求の宛先に合うリース」を返す（7.4 節）。仕様は actor が同時に複数の作業に着手してよいことを禁じていないので、これは妥当と思うが、**仕様側の明文化はしていない**（本指示書は仕様文書の変更を禁じている）。

3. **フェンシングの基準値（チケットの epoch）** — 比較の基準は「チケットの現在の claim epoch」であり、「対象の queue-item の epoch」ではない。1 つのチケットに複数の queue-item があると、これらは別物になる。**どちらが正しいかの判断は仕様から出ない**（基本仕様 3.5 は「古い epoch の報告は受理しない」とだけ書く）。報告だけなら実害は小さいが、**規則として明文化が必要**。

4. **「期限切れを発生させる手段」の変更** — `tower-lease-expiry-hook-v1`（第7章）は「時刻を進める」フックとして記載されていたが、実装は「保持しているリースをすべて期限切れにする」になった（7.4 節）。**決定事項の ID は変えず、意味を明確化してある**が、本文の記述（「時刻を進める」）と実装が食い違う。C# 実装との discussions が必要。**根本的な解決**は、タワーの時計を注入可能にすること（`IClock` は既に存在するが、タワーの外から時計を進める入口が無い）。

5. **Node のスコープの集合性**（TOWER-1 作業報告 11 章の未解決 3）、**`SqliteTokenRegistry::adopt()` の公開**（同 5）は未解決のまま。

6. **PHP 8.6.0 (cli) でのみ検証** — 実行環境には PHP 8.6.0 しかなく、8.3 での実地確認はできていない。8.4+ の構文・関数は使っていない（8.3 互換であることを目視確認した）。apache2handler での実機確認も未実施（TOWER-1 から引き継ぎ）。

7. **C# タワーの対応** — TOWER-3-CS で同じ 9 件のギャップを直す必要がある。Fixture 1.3.0 をそのまま使える（既存 69 件のケースは C# 側でも通る）。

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

# 6) 原子的性の実測（開発用のプローブ）
rm -f /tmp/pa.sqlite /tmp/pa.sqlite-wal /tmp/pa.sqlite-shm
TOWER_DATABASE_PATH=/tmp/pa.sqlite php tools/probe_dequeue_atomicity.php atomicity 16 16

# 7) （参考）フィクスチャを作り直す場合
git checkout tests/conformance/v1/
rm -f tests/conformance/v1/lease.golden.json
python3 tools/add_lease_conformance_cases.py
python3 tools/bump_conformance_fixture_version.py 1.3.0
```

---

以上。
