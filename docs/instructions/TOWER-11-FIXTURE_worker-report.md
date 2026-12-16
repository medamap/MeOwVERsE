# TOWER-11-FIXTURE 作業報告

- 対象: TOWER-11-FIXTURE（適合フィクスチャ 1.7.1 → 1.8.0、参照タワーとハーネスの段階対応、仕様文書の更新）。
- 指示書: `docs/instructions/TOWER-11-FIXTURE_instruction.md`
- 設計: `docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md`（第9章＝適合フィクスチャへの影響、第10章＝仕様文書の変更）
- 日付: 2026-12-16
- 状態: **完了**。ハーネスの self-test は全件通過、参照タワーは新フィクスチャ 1.8.0 に全件適合する。

---

## 1. boss の裁定の反映（最重要）

指示書 6 行の裁定どおり、**設計の D-4 の推薦を読み替えて**実装した。

| 閲覧者 | 設計の D-4 の推薦 | **裁定（本チケットで固定）** |
|---|---|---|
| 匿名 | `full_closed`（バイタル） | `full_closed`（バイタル） |
| **認証済み・段階なし（段階 1）** | **`summary_open`** | **`full_closed`（バイタル）＝匿名と同じ** |
| 段階 2 | `progress_open` | `progress_open` |
| 段階 3 | `full_open` | `full_open` |
| boss / top-auditor | 天井なし（規則の上限） | 天井なし（規則の上限） |

- 段階 1 の天井は `full_closed`。**段階なしのアカウントは匿名と同じ見え方**である（一覧・カード・ドメイン木・内訳・ページを見ない）。
- 設計 §3.3 の対応表と第8章の「認証済み・段階なし」の行は、**この裁定で読み替えた**。
- 段階 1 の**天井**は `full_closed` だが、**段階 1 の `target.level` は `full_closed`** になる（規則が `summary_open` のノードでも）。**規則の段階と閲覧者の天井の合成**（より閉じた側が勝つ）はそのまま働く。

**裁定がフィクスチャに与えた影響**：`front.levels.summary_open.shows_the_lists` という**既存のケース**が、匿名では「一覧を出す」ケースから「**404**（マイルストーンのページはバイタルの天井より下）」のケースに**変わった**。設計 §9.3 の列挙（#3）は「`$.items` の `array_contains_ticket` が外れる」と記しており、**段階 1 の観測**を段階 2 に**移す**のが自然と記していた。裁定により**段階 1** もバイタルなので、**段階 2 の観測**（`front.levels.stages.the_stage_two_account_sees_the_rates_and_no_list`）に**委ねた**。

---

## 2. 変更したケースの一覧

### 2.1 `tests/conformance/v1/front.levels.golden.json`（56 件 → **76 件**）

#### 追加（**20 件**＝設計 9.4 の `vitals` 群 8 件＋`stages` 群 12 件）

**`vitals` 群（8 件）＝匿名のバイタル**

| case_id | 固定すること |
|---|---|
| `front.levels.vitals.the_anonymous_viewer_sees_the_vitals_only` | `target.level` = `full_closed`、`domains` / `milestones` / `items` の長さ = 0、`totals.total` = 19、`completed` = 4、`cancelled` = 2、`totals.clear_rate` がある |
| `front.levels.vitals.the_vitals_carry_no_status_counts` | `totals.by_status` / `by_milestone` / `by_domain` が**無い**（キーごと消える） |
| `front.levels.vitals.the_clear_rate_follows_the_house_definition` | 完了 ÷（総数 − 中止）＝ 1 ÷ 3 ＝ `0.3333333333333333`（`equals`） |
| `front.levels.vitals.the_clear_rate_is_zero_when_everything_is_cancelled` | 分母 0 で `clear_rate` = `0.0`（例外は投げない） |
| `front.levels.vitals.the_full_open_rule_does_not_lift_the_anonymous_cap` | 規則 `full_open` でも `target.level` = `full_closed`、`items` の長さ = 0、`items[0].instruction` は無い |
| `front.levels.vitals.the_anonymous_ticket_page_is_not_found` | 規則 `summary_open` のチケットへ匿名 → **404**、`$.code` = `not_found` |
| `front.levels.vitals.the_anonymous_milestone_page_is_not_found` | 規則 `summary_open` のマイルストーンへ匿名 → **404** |
| `front.levels.vitals.the_repository_name_and_the_path_are_carried` | `$.repository` が**ある**、`$.target.path` が**ある** |

**`stages` 群（12 件）＝段階 1・2・3**

| case_id | 固定すること |
|---|---|
| `front.levels.stages.the_account_without_a_stage_sees_the_vitals` | 段階なしの認証済みは**段階 1**＝バイタル（`full_closed`、一覧は空、集計はある） |
| `front.levels.stages.the_stage_two_account_sees_the_rates_and_no_list` | `target.level` = `progress_open`、`items` の長さ = 0、`totals.clear_rate` がある、`totals.by_milestone` がある |
| `front.levels.stages.the_stage_two_account_sees_no_ticket_state` | `items` は空、`items[0].title` は無い、`items[0].state` は無い |
| `front.levels.stages.the_stage_two_account_sees_the_rate_of_every_milestone` | `by_milestone.sg1` に `total` / `completed` / `cancelled` / **`clear_rate`** がある |
| `front.levels.stages.the_stage_three_account_sees_the_instruction` | 段階 3 ＋ 規則 `full_open` → `items[0].instruction` がある |
| `front.levels.stages.the_stage_three_account_sees_the_note` | 段階 3 ＋ 規則 `full_open` → `milestones[0].note` がある |
| `front.levels.stages.the_stage_three_account_does_not_see_a_private_node` | 段階 3 ＋ 規則 `private` のマイルストーン → **404** |
| `front.levels.stages.the_stage_one_account_does_not_see_the_instruction` | 段階 1 → チケットのページが**天井より下**なので **404**（裁定の反映） |
| `front.levels.stages.the_stage_two_account_does_not_see_the_instruction` | 段階 2 → チケットのページが**天井より下**なので **404** |
| `front.levels.stages.the_administrator_role_is_outside_the_stages` | boss は**段階の対象外**。`target.level` = `full_open`、`items[0].instruction` がある |
| `front.levels.stages.the_stage_does_not_lift_a_closed_rule` | 段階 3 ＋ 規則 `full_closed` → `target.level` = `full_closed`、`items` の長さ = 0 |
| `front.levels.stages.the_stage_does_not_open_a_private_rule` | 段階 3 ＋ 規則 `private` → チケットのページが **404** |

**setup の追加**：ドメイン 3 つ（`vitals` / `stages` / `hidden`）と、その配下の**マイルストーン**（`sg1` / `hm1`）と**チケット**（`LEVELS-0013`〜`LEVELS-0021`）と**規則**（`full_open` 2 つ・`private` 1 つ）ほか **19 エントリ**を setup へ追加した。`vitals` ドメインの 4 チケットは「完了 1・中止 1・新規 2」で**完了 ÷（総数 − 中止）＝ 0.3333333333333333**、`cancelled` ドメインは**全件中止**で**分母 0**、`stages` ドメインのマイルストーン `sg1` は**完了 1・新規 1**で**率 0.5**、���は**完了 0**。

#### 期待値を変えたもの（**28 件**＝すべて**匿名**のケース）

| case_id | 変えた期待値 |
|---|---|
| `front.levels.full_closed.shows_the_vitals_only` | `$.milestones` の `array_contains_slug`(`cm1`) → **`array_excludes_slug`** ＋ `array_length` = 0、`totals.by_status` / `by_milestone` / `by_domain` の**不在**、`totals.clear_rate` の**存在**を追加 |
| `front.levels.full_closed.hides_the_ticket_of_the_milestone` | **200 → 404**（マイルストーンのページはバイタルの天井より下） |
| `front.levels.progress_open.shows_the_rates` | `$.target.level` `progress_open` → **`full_closed`**、`items` は空（**率**の観測は段階 2 に**移した**） |
| `front.levels.summary_open.shows_the_lists` | **200 → 404**（同上） |
| `front.levels.summary_open.is_the_legacy_public` | `$.target.level` `summary_open` → **`full_closed`**、`items` は空 |
| `front.levels.full_open.is_capped_for_the_anonymous_viewer` | `$.target.level` `summary_open` → **`full_closed`**、`items` に `array_contains_ticket` → **`array_excludes_ticket`** ＋ `array_length` = 0 |
| `front.levels.ticket_at_summary_open_is_answered` | **200 → 404**（チケットは天井より下） |
| `front.levels.resetting.the_newest_rule_wins` | `$.target.level` → **`full_closed`**、`items` は空 |
| `front.levels.resetting.a_newer_rule_raises_the_level` | `$.target.level` → **`full_closed`**、`items` は空 |
| `front.levels.text.the_note_is_not_carried_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.text.the_instruction_is_not_carried_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.text.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.identities.the_republished_ticket_is_listed_once` | `items` の長さ 1 → **0**、`array_contains_ticket` → **`array_excludes_ticket`** |
| `front.levels.identities.the_republished_ticket_shows_the_newest_state` | `$.items[0].state` = `accepted` → **`absent`** |
| `front.levels.identities.the_republished_ticket_carries_no_instruction_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.identities.the_republished_milestone_is_listed_once` | `milestones` の長さ 1 → **0**、`array_contains_slug` → **`array_excludes_slug`** |
| `front.levels.identities.the_republished_milestone_carries_no_note_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.unassigned.the_ticket_resolves_at_the_root_address` | **200 → 404** |
| `front.levels.unassigned.the_root_carries_the_unassigned_array` | `$.unassigned` の `array_contains_ticket` → **`absent`** |
| `front.levels.unassigned.the_ticket_is_in_no_milestone_list` | **200 → 404** |
| `front.levels.unassigned.the_instruction_is_hidden_for_the_anonymous_viewer` | **200 → 404** |
| `front.levels.unassigned.the_ticket_leaves_the_unassigned_array_after_the_binding` | `$.unassigned` の `array_excludes_ticket` → **`absent`** |
| `front.levels.unassigned.the_milestone_address_works_after_the_binding` | **200 → 404** |
| `front.levels.deleted.the_deleted_milestone_is_not_listed` | `milestones` は `dm2` を**含む** → **長さ 0**、`dm2` も**含まない** |
| `front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_listed` | `items` は `LEVELS-0012` を**含む** → **長さ 0**、**含まない** |
| `front.levels.deleted.the_undeleted_milestone_is_listed` | `milestones` の `dm2` → **`array_excludes_slug`**、`items` の `LEVELS-0012` → **`array_excludes_ticket`**（集計 `totals.total` = 1 は**そのまま**） |
| `front.levels.deleted.the_deletion_is_reversible` | `milestones` の `array_contains_slug`(`dm1`) → **`array_excludes_slug`** ＋ `array_length` = 0、`items` の `array_contains_ticket` → **`array_excludes_ticket`**（`totals.total` = 2 は**そのまま**） |
| `front.levels.deleted.a_milestone_without_the_mark_is_not_deleted` | **200 → 404** |

#### 無変更（**28 件**）

`front.levels.full_open.is_at_its_level_for_the_authenticated_viewer`、`front.levels.full_closed.is_at_its_level_for_the_authenticated_viewer`、`front.levels.ticket_below_summary_open_is_not_found`、`front.levels.resetting.the_newest_rule_wins_for_the_authenticated_viewer`、`front.levels.resetting.the_raised_level_is_at_its_level_for_the_authenticated_viewer`、`front.levels.resetting.the_raised_ticket_carries_its_instruction`、`front.levels.resetting.the_probe_answers_the_raised_level`、`front.levels.resetting.a_newer_rule_lowers_the_level`、`front.levels.resetting.the_lowered_level_for_the_authenticated_viewer`、`front.levels.resetting.the_probe_answers_the_lowered_level`、`front.levels.text.the_note_is_carried_at_full_open`、`front.levels.text.the_instruction_is_carried_at_full_open`、`front.levels.text.the_republished_ticket_carries_its_instruction`、`front.levels.text.the_republished_ticket_carries_no_instruction_below_full_open`、`front.levels.text.the_instruction_is_not_carried_at_summary_open`、`front.levels.text.nothing_leaks_into_the_repository_top`、`front.levels.identities.the_republished_ticket_is_counted_once`、`front.levels.identities.the_republished_ticket_carries_its_instruction`、`front.levels.identities.the_republished_milestone_carries_its_note`、`front.levels.unassigned.the_instruction_is_carried_for_the_authenticated_viewer`、`front.levels.unassigned.the_root_address_answers_404_after_the_binding`、`front.levels.legacy.private_is_not_published`、`front.levels.legacy.public_is_summary_open`、`front.levels.legacy.the_probe_answers_the_level`、`front.levels.deleted.the_tickets_of_the_deleted_milestone_are_not_counted`、`front.levels.deleted.the_ticket_page_is_not_found`、`front.levels.deleted.the_deleted_milestone_page_is_not_found`、`front.levels.deleted.the_deletion_hides_the_tickets_for_the_authenticated_viewer_too`

**認証済み（boss／top-auditor）のケースが 1 件も変わっていない**ことを確証した（`git diff` で上の 28 件が**すべて**匿名リクエストであることも確認した）。

### 2.2 `tests/conformance/v1/front.golden.json`（22 件 → **26 件**）

#### 追加（**4 件**＝認証済みのルーティング・射影）

| case_id | 固定すること |
|---|---|
| `front.routing.the_milestone_resolves_for_the_authenticated_viewer` | マイルストーンは**末尾のセグメント**に解決する（`target.kind` / `path` / `milestone` / `domain_id`） |
| `front.routing.the_milestone_of_a_subdomain_resolves_for_the_authenticated_viewer` | サブドメインのマイルストーンは**サブドメインのパスの末尾**に解決する |
| `front.routing.the_milestone_is_not_a_parent_for_the_authenticated_viewer` | マイルストーンは**末尾だけ**。その下へ**続くパス**は**何にも**ならない（**404**） |
| `front.projection.the_milestone_view_holds_the_milestone_for_the_authenticated_viewer` | マイルストーンのビューは**そのマイルストーンのマイルストーンだけ**を持つ（`m6` を含み `m18` を含まず、`FRONT-0001` を含み `FRONT-0004` を含まない） |

**なぜ追加したか**：設計 §9.3 の表は「匿名の上限が下がる」ため `front.routing.milestone_is_the_final_segment` などが**変わる可能性**があると記していた。实际上には**404** に**変わる**ので、**ルーティングの主張**が**匿名では観測できなくなる**。**主張を失わない**ように**認証済みの新ケース**を足した。これがないと `--verify-harness` の **`routing` 欠陥が検出されなくなる**（実測した）。

#### 期待値を変えたもの（**11 件**＝すべて**匿名**のケース）

| case_id | 変えた期待値 |
|---|---|
| `front.routing.milestone_is_the_final_segment` | **200 → 404**（マイルストーンのページはバイタルの天井より下） |
| `front.routing.milestone_of_a_subdomain` | **200 → 404**（同上） |
| `front.projection.ticket_level_publishes` | `items` の `array_contains_ticket`(`FRONT-0001`) → **`array_length` = 0** ＋ `array_excludes_ticket` |
| `front.projection.label_level_publishes` | 同上（`FRONT-0002`） |
| `front.projection.milestone_level_publishes` | 同上（`FRONT-0003`） |
| `front.projection.domain_level_publishes` | 同上（`FRONT-0004`） |
| `front.projection.newest_rule_wins` | 同上（`FRONT-0006`） |
| `front.projection.domain_view_holds_the_tree` | `domains` の `array_contains_slug`(`sound`) → **`array_length` = 0** ＋ 3 つの `array_excludes_slug` |
| `front.projection.repository_view_holds_the_published_tree` | 同上 |
| `front.projection.milestone_view_holds_the_milestone` | **200 → 404** |
| `front.authentication.anonymous_is_the_public_view` | `items` に `array_excludes_ticket`(`FRONT-0005`) → **`array_length` = 0** ＋ `array_excludes_ticket` |

#### 無変更（**11 件**）

`front.routing.repository_top`、`front.routing.domain`、`front.routing.greedy_domain_resolution`、`front.routing.unknown_segment_is_not_found`、`front.routing.milestone_is_not_a_parent`、`front.routing.api_is_not_a_domain`、`front.projection.default_is_private`、`front.mount.shows_the_reference_only`、`front.authentication.full_view`、`front.authentication.full_view_of_a_domain`、`front.authentication.an_unknown_credential_is_the_public_view`

**認証済みのケースが 1 件も変わっていない**。

### 2.3 変更しなかったフィクスチャ

`entries.canonical.json` / `push.golden.json` / `pull.golden.json` / `queue.golden.json` / `dequeue.golden.json` / `rules.cases.json` / `lease.golden.json` は **ケースもアサーションも 1 文字も変えていない**（`conformance_version` の値のみ 1.7.1 → 1.8.0）。**段階**は**台帳のエントリ**ではなく**閲覧者の属性**なので、**正規形の規則**も**プロトコルの動詞**も**変わらない**（設計 9.4.3・9.5）。

---

## 3. decided items（設計 9.2 の 4 件）

| ID |  deciding | 入れる場所 |
|---|---|---|
| `tower-front-anonymous-vitals-cap-v1` | 匿名のバイタル上限 | `front.levels.golden.json` と `front.golden.json` の `decided_items` |
| `tower-front-clear-rate-v1` | クリア率の定義 | 同上 |
| `tower-front-account-stage-v1` | アカウントの段階 | 同上 |
| `tower-front-stage-role-exclusion-v1` | 段階とロール | 同上 |

`docs/tower/conformance.md` に **7.14 節**を足して**表**で記した（**指示書 4 行**）。**4 件**の **ID** は**フィクスチャ側**と**本文側**で**一致**している。

**D-4 の裁定**は `tower-front-account-stage-v1` の**文言**に**織り込んだ**（**段階 1 の天井は `full_closed`（バイタル）。匿名と同じ**）。

---

## 4. 仕様文書の更新（設計 第10章）

| 文書 | 節 | 更新 |
|---|---|---|
| `docs/tower/TOWER_spec.md` | **9.1 射影の原則** | ① **匿名の上限が `full_closed`** であること（**規則が `full_open` でも**匿名は**バイタルを超えない**）② **バイタルの正確な形**（`totals` の 4 項目、`domains` / `milestones` / `items` は空、`by_status` / `by_milestone` / `by_domain` は載らない、`unassigned` / `history` も載らない）③ **クリア率の定義**（家の定義）④ **段階**の説明（閲覧者の属性・天井・合成・`private` を超えない・管理側のロールは対象外）⑤ **バイタルの `target.level`** は**実効段階**である旨 ⑥ **マイルストーンのページ**と**チケットのページ**が **404** になる条件 |
| `docs/tower/TOWER_spec.md` | **9.3 可視性ルール** | 「閲覧者に見せる段階は規則の段階と閲覧者の上限のうち**より閉じた側**」の文を**拡張**し、**閲覧者の上限**に**段階**を**入れ**、**段階**は**規則**とは**別物**であることを**明記** |
| `docs/tower/TOWER_spec.md` | 第13章 未決事項リスト | **該当なし**（本チケットの論点は**設計**側で決着済み。**D-4 の裁定**も**設計書**側に記録済み） |
| `docs/tower/TOWER-M2_design.md` | **3.3 利用者登録 API** | `POST /api/v1/users` の要求メンバに **`stage`**（任意・既定 `'1'`）を**追加**。応答の要素に **`stage`** を**追加**（`"stage":"1"`）。`PATCH` の要求メンバにも **`stage`** を**追加**。**一覧**と**詳細**の要素に **`stage`** を**追加** |
| `docs/tower/TOWER-M2_design.md` | **3.4 ロール** | **ロール**と**段階**の**区別**を**明記**（**段階はロールではない**。**管理側のロールは段階の対象外**。**段階を持たない**ことに**する**ので**なく**、**段階の値を**天井の**計算に**入れない**だけ**である）。**段階の値**と**各段階の天井**を**明記** |
| `docs/tower/TOWER-M2_design.md` | **3.5 権限表** | **段階の付け替え**の**行**を**追加**（**管理者のみ**）。**本人**による**自己変更**は**できない**ことを**明記** |
| `docs/tower/TOWER-M2_design.md` | **3.6 エラー形式** | **`invalid_stage`**（400）を**追加** |
| `docs/tower/TOWER-M2_design.md` | **5.2 利用者プロファイルの項目** | `front_accounts` に**足す列**の**表**に **`stage`** を**追加**（既定 `NULL`＝段階 1）。**段階**は**台帳のエントリではなく**閲覧者の属性である旨を**明記** |
| `docs/tower/conformance.md` | **3.2 アサーションの演算子** | **1.8.0 で新しい演算子は要らない**ことを**明記**。`equals` が**実数**を**比べる**ようになったのは**クリア率**のため**の修正**であり、**既存ケースの判定は変わらない**ことを**明記** |
| `docs/tower/conformance.md` | **7.14（新設）** | 4 つの decided item を**表**で記す。**1.8.0 で固定した物差しの意味**、**設計の前提の訂正 2 件**を**記す** |
| `docs/tower/conformance.md` | **8 改訂履歴** | **1.8.0** の**行**を**追加**（**日付・変更・理由**。5.2 の表の「**既存ケースのアサーションの意味が変わる**」として **MINOR** と**記す**） |
| `docs/tower/conformance.md` | **9 参照** | **指示書**・**作業報告**・**設計**の**リンク**を**追加** |

`docs/tower/conformance.md` の**冒頭**（現状の版）と**第3章の表**（`front.levels.golden.json` の中身）も**1.8.0** に**更新的**した。

---

## 5. 参照タワー（`StubTower`）とハーネス

### 5.1 参照タワーに足した段階の最小実装

| 実装 | 場所 | 内容 |
|---|---|---|
| **段階の天井** | `StubTower.CapOfStage` | `'1'` → `full_closed`、**`'2'` → `progress_open`**、`'3'` → `full_open`、**`null` → 天井なし**（管理側）、**不明 → 段階 1**（**安全側**） |
| **段階の presumption** | `StubTower.ViewerOf` / `StageOf` / `FrontViewer` | **セッション token ごとの段階**（`front-session-boss` / `front-session-stage-one` / `front-session-stage-two` / `front-session-stage-three`）。**管理側**は**段階の対象外**（**`stage` を**天井の**計算に**入れない**） |
| **匿名の上限** | `StubTower.EffectiveLevel` | `summary_open` → **`full_closed`** |
| **`private` の扱い** | `StubTower.EffectiveLevel` | **管理側**は**全量ビュー**（`summary_open`）、**段階の閲覧者**（**段階 3 を含む**）は **`private` のまま**（＝**出ない**） |
| **バイタルの切断** | `StubTower.HandleFront` | **ドメンツリー**と**マイルストーンのカード**を**空**にする（`ShowsNames` = `summary_open` 以上）。**一覧**は**既存の** `ShowsLists` で**空**。`totals` は**4 つ**（`total` / `completed` / `cancelled` / **`clear_rate`**）に**絞る**。`by_status` / `by_domain` は**載らない** |
| **`clear_rate`** | `StubTower.ClearRate` | 完了 ÷（総数 − 中止）、**分母 0 で `0.0`**、**丸めない** |
| **段階 2 の `by_milestone`** | `StubTower.HandleFront` | **段階 2** に**各マイルストーンの率**（`total` / `completed` / `cancelled` / **`clear_rate`**）を**載せる**。**カード**（`milestones`）は**載せない**。**マイルストーンを持たない**チケットは**グループに入らない** |
| **マイルストーンのページ** | `StubTower.HandleFront` | **一覧の天井より下**なら **404**（**バイタル**・**段階 1**・**段階 2**の閲覧者） |

**参照タワーは「**正しい実装**」の**参照**なので、**製品実装の**写し**にしては**ならない**（`conformance.md` 7.12）。**設計**の**章**の**形**に**.SDK を**书き**、**製品コード**（`src/TowerPhp`）の**写し**は**していない**。

### 5.2 ハーネスに足したもの

| 実装 | 場所 | 内容 |
|---|---|---|
| **実数の比較** | `AssertionEvaluator.JsonValueOf` | **小数点以下を持つ**literal を**数値**として**読む**（**文字列**として**読まない**）。**クリア率**を**`equals` で**比べるための**修正**。**既存 7 ファイルに小数の期待値は無かった**ので、**既存ケースの判定は変わらない** |

**利用者を作って段階を付け替えてサインインする手段**（設計 9.4.2 の注意）は、**段階 1・2・3 のセッション token** として**参照タワーに**持たせる形で**足した**。**HTTP API**（`POST /api/v1/users` → `PATCH` → sign-in）の**実装は** **`src/TowerPhp` の**領域**であり（**TOWER-11-PHP** の**担当**）、本チケットでは**製品コード**を**変更していない**ので**実装していない**。**参照タワー**は**「利用者を作って…サインインする」**の**経路**を**持たない**が、**「どの段階のアカウントで_sign in したか」**を**観測する**ために**十分**である（**段階**は**アカウントの属性**であり、**規則**でも**台帳**でも**ない**）。

**ハーネスの `--scope-token` / `--token` の仕組み**は**そのまま**である。**段階**は**機械平面の actor トークン**とは**別物**なので、**既存の scope** の**仕組み**を**壊して**は**いけない**。

---

## 6. 版と manifest

| ファイル | 版 | digest | ケース数 |
|---|---|---|---|
| `manifest.json` | **1.8.0** | — | — |
| `entries.canonical.json` | 1.8.0 | `fb99e0f0e79c9f433bacb0b1583d397eb8797bd554ec67d28a9c41a34bbf1b65` | 33 |
| `push.golden.json` | 1.8.0 | `1ad57f080a00473e5dbda003467ac684ef7a80bd49a03cd8f69364bed061f995` | 32 |
| `pull.golden.json` | 1.8.0 | `f0cae5cb08c2a8129ba6218d3604db08525218932ed71f10fec3079d47863a0d` | 8 |
| `queue.golden.json` | 1.8.0 | `b0790b42e26ad5796e79934a725ea07bd9f673b8dc4b804d80fb11753e5fe88a` | 7 |
| `dequeue.golden.json` | 1.8.0 | `91d5b094cb7fc03b1258a5fc760b580213845aa28d603bc091c765ff67c04f16` | 8 |
| `rules.cases.json` | 1.8.0 | `532174a4e22fc50f26baaa8ee77a096310adfd45157f55401509768057c1145a` | 24 |
| `lease.golden.json` | 1.8.0 | `2baf3b421eeabeebf3ae347b4dbacef4e638634f4475ce491fa86e261163dce9` | 11 |
| `front.golden.json` | 1.8.0 | `d2f38ab8f320d3018e312156b5bfed097aa270e60a9c114ff86a47361bc53a98` | **22 → 26** |
| `front.levels.golden.json` | 1.8.0 | `f84ec426936bb2dfa0437dfaf381cbfa18bfd9f365a4c1dcad20b3ec00d7a172` | **56 → 76** |

**版上げは MINOR**（`conformance.md` 5.2 の表の「**既存ケースのアサーションの意味が変わる**」）。**MAJOR にすべき要素**（**正規形の規則**・**アサーション演算子の意味**・**ケースの削除**・**プローブの形式**）は**どれも無い**。

**再現の手段**：`tools/add_tower11_disclosure_stages_fixture_cases.py`（**フィクスチャ**の変更・**decided items**・**版**・**manifest** の digest を**一括**で**再現**する）。`tools/bump_conformance_fixture_version.py` は** decides items** を**上書き**するので、**この**スクリプトを**使**う。

---

## 7. 実測の結果

### 7.1 ハーネスの self-test（タワー不要）

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --self-test
conformance: 515/515 passed, 0 failed (target self-test)
```

**515 件**の**自己検査**（manifest の digest・正規形・アサーションの妥当性・規則ケースの digest）が**全件通過**した。

### 7.2 参照タワーへの適合（`--stub`）

```
$ dotnet run --project tests/conformance/ConformanceHarness -- --stub
conformance: 192/192 passed, 0 failed (target http://127.0.0.1:61941/)
```

**192 件**（push 32・pull 8・queue 7・dequeue 8・lease 11・front 26・front.levels 76・rules 24）が**全件通過**した。

### 7.3 ハーネス自体の検証（欠陥行列 `--verify-harness`）

```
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

**16 種**の**注入欠陥**を**すべて**検出し、**正常な**参照タワーは**全件**通った。

**`routing` の欠陥**について： この変更の前は `front.routing.milestone_is_not_a_parent`（匿名）が欠陥を**検出**していた。**バイタルの天井**の下になった**マイルストーンのページ**が**404** になった**ため**、**そのケースだけ**では**検出**できなくなったので、**認証済みの新ケース**（`front.routing.the_milestone_is_not_a_parent_for_the_authenticated_viewer`）を**足した**。**これで**検出**できる**。

### 7.4 PHP タワーの回帰（製品コードは変更していない）

```
$ bash tools/test_front_levels.sh
== summary ==
all checks passed
```

**PHP タワー**（`src/TowerPhp`）は**変更していない**ので、**既存の**スモーク**テスト**は**そのまま**通る。

### 7.5 製品コードとの適合は**このチケットの管轄外**

**新フィクスチャ 1.8.0** は **PHP タワー**に**まだ通らない**（`anonymousCap()` はまだ `summary_open`、`stage` の列も**無い**）。**それは** **TOWER-11-PHP** の**担当**である。**本チケット**は**物差し**（フィクスチャ）と**参照タワー**を**そろえた**ところまでである。

---

## 8. 設計の前提の訂正 2 件（物差し側を直した）

### 8.1 マイルストーンのページが 404 になること（設計 9.3 の列挙の脱落）

**設計 第9章 9.3** の列挙は「**匿名**の**ケース**」の期待値が**変わる**ものを**列挙**したが、**マイルストーンのページ**の**場合**が**脱落**していた。**設計 第4章 4.1 の表**は「**マイルストーンのページ**」を**バイタル**の**天井より下**の**閲覧者**には **404** と**記している**。**物差しは仕様が正しい**として（`conformance.md` 5.1 の順序）、**匿名**のマイルストーンのページ**のケース 4 件**（`front.levels.full_closed.hides_the_ticket_of_the_milestone`、`front.levels.unassigned.the_ticket_is_in_no_milestone_list`、`front.levels.unassigned.the_milestone_address_works_after_the_binding`、`front.levels.deleted.a_milestone_without_the_mark_is_not_deleted`）と **`front.golden.json`** の **3 件**を **404** に**直した**。

**4.1 の表の 4 列**（匿名／段階 2／段階 3／段階 1）を**すべて**満たす**条件**は「**一覧**（`summary_open`）に**届かない**閲覧者は 404」で**ある**ことが**分かった**（匿名＝`full_closed`、段階 2＝`progress_open`、段階 3＝`full_open`、段階 1＝裁定により `full_closed`）。**参照タワー**も**この**判定で**実装**した。

**ルーティング**の**主張**が**消えない**ように、**認証済みの**新**ケース 4 件**を**足した**。

### 8.2 段階 1 の天井（裁定の反映）

**設計 第4章 4.1 の表**の「**段階 1**」の列と**設計 第9章 9.2** の `tower-front-account-stage-v1` の**文言**は **D-4 の推薦**（`summary_open`）のままである。**boss の裁定**は**段階 1** の**天井**を **`full_closed`**（**バイタル**）にするので、**これらを読み替えて**実装した（**フィクスチャ**・**decided item**・**仕様書**の**3 か所**を**そろえた**）。**裁定**は**設計書**側に**記録**されている（`docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md` 第1章・第3章 3.3・第8章）。

---

## 9. 変更したファイル

| ファイル | 変更 |
|---|---|
| `tests/conformance/v1/front.levels.golden.json` | `vitals` 群 8 件と `stages` 群 12 件を**追加**、匿名 28 件の期待値を**変更**、setup に 19 エントリを**追加**、decided items を **4 件追加**、版を 1.8.0 に |
| `tests/conformance/v1/front.golden.json` | 認証済みの新**ケース 4 件**を**追加**、匿名 11 件の期待値を**変更**、decided items を **4 件追加**、版を 1.8.0 に |
| `tests/conformance/v1/manifest.json` | 版を **1.8.0** に、**全ファイルの digest** を**再計算**、`front.levels.golden` を 56 → **76**、`front.golden` を 22 → **26** |
| `tests/conformance/v1/{entries.canonical,push,pull,queue,dequeue,rules.cases,lease}.golden.json` | 版の**値だけ**を 1.8.0 に（**ケース**も**アサーション**も**無変更**） |
| `tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs` | **段階**の**実装**（天井・バイタルの切断・`clear_rate`・段階 2 の `by_milestone`・`private` の切断・マイルストーンのページの切断） |
| `tests/conformance/ConformanceHarness/Application/AssertionEvaluator.cs` | `equals` が**実数**を**比べる**ように（**クリア率**のため） |
| `docs/tower/conformance.md` | **7.14 節**を**追加**、**改訂履歴**に 1.8.0 の**行**を**追加**、**3.2** に**注記**、**第3章の表**と**冒頭**を**更新**、**第9章**に**リンク**を**追加** |
| `docs/tower/TOWER_spec.md` | **9.1** と **9.3** を**更新** |
| `docs/tower/TOWER-M2_design.md` | **3.3**・**3.4**・**3.5**・**3.6**・**5.2** を**更新** |
| `tools/add_tower11_disclosure_stages_fixture_cases.py` | **新規**（**再現の手段**） |
| `docs/instructions/TOWER-11-FIXTURE_worker-report.md` | **新規**（**本書**） |

**製品コード（`src/`）は 1 行も変更していない**（`git diff --stat` で確認した）。**commit / push / merge はしていない**。

---

## 10. 未決・次チケットへの申し送り

1. **TOWER-11-PHP**（**設計 第13章 13.2 の 2 番**）： `front_accounts` に **`stage`** 列（**既存 DB の `ALTER TABLE`** を含む）、`LocalAccount` / `FrontUser` に `stage`、`LocalAccountProvider` の**素通し**、`UserRegistrationService` の **`stage`**（登録・変更・一覧・詳細）と **`invalid_stage`**、`DisclosureLevel::anonymousCap()` の**バイタル**化、`ProjectionService` の**段階の天井**（**`effectiveLevel()` の 1 か所**と**配り**）、`totals.clear_rate` の**計算**と**射影**、**バイタルでの切断**（`by_status` / `by_milestone` / `by_domain` を**落とす**、`domains` を**空**にする、**カード**を**落とす**）、**段階 2 の `by_milestone`** の**許可**、`PlainHtmlRenderer` の**バイタルの率**と**段階 2 の率セクション**、`FrontController::viewerKey()` に**段階**を**足す**（**キャッシュの鍵**）。
2. **TOWER-11-CS**（**設計 第13章 13.2 の 5 番**）： **C# 側**には**まだ**開示段階そのものが**無い**ので、**先に** **MCT-0030 / 0031 の C# 写し**が**要る**（**別枠**： TOWER-11-CS-LEVELS）。
3. **未決のまま残したもの**： 設計 第12章 の **D-2 / D-6**（**段階 2 に `by_milestone` を**出す**ので**マイルストーンの個数**が**キー数**から**分かってしまう**。本設計は**出す**と**決めて**いる。**boss の確認**が**要る**）。**D-13**（**段階**の**日本語ラベル**：「一般」／「支援者」／「支援者（詳細）」。**boss への確認**が**要る**）。
4. **MCT-0030 / 0031 の C# 写し**は**本チケット**の**射程外**である。

---

以上。
