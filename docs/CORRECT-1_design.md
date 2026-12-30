# CORRECT-1 設計書: 是正指示の正式機能化（擬似 reject の台帳化）

- チケット: MCT-0056（設計）。発端と叩き台は `docs/CORRECT-1_memo.md`。
- 目的: 監査者が書く是正指示（現行の「擬似 reject」）を台帳の正式な概念にし、(1) 手戻り回数の機械的な計数、(2) spawn／resume の入口合成の決定論化、(3) 全レーン共通の基盤化、を成立させる。
- 本書の決定は全て、現行コードの実測に基づく。実測箇所はファイル名で示す。

## 1. 現状の実測（既にある仕組み）

是正の種は既に存在する。ただし形が「verdict に付随するプロンプト」に限られている。

- `verdict reject --prompt / --prompt-file` で是正文を付けられる（`src/Cli/Application/WorkflowCommands.cs` の `Verdict` と `ReadPrompt`。reject 以外では引数エラー、空白はエラー）。
- 是正文は専用テーブル `verdict_prompts` に保存される（`src/KittenKitten/Judgment/Infrastructure/SqliteVerdictPromptStore.cs`）。列は verdict_id／ticket_id／prompt／state／delivered_session_id／created_at／updated_at で、状態は pending → delivered／superseded。台帳本体（verdicts のハッシュチェーン）には触らない設計になっている。
- 配送は spawn と resume の両方にある。Spawn はプロンプトへ「# Verdict instruction」の節として合成し（同ファイル `VerdictSection`）、Resume は文脈 JSON の `verdict_instruction` として渡す。消費は「起動が受理された時点で確定」し、起動に失敗した場合は pending のまま残る。
- supersede は2経路ある: 新しい verdict が来ると前の pending は superseded になる（`SupersedePending`）。spawn／resume で明示プロンプトが与えられた場合も、保存済みの是正は delivered でなく superseded として消費される。
- 計数の種もある。`RecordedVerdict` は RejectCount と EscalationWarning を持ち（`src/KittenKitten/Judgment/Domain/Verdict.cs`、`IVerdictLedger.GetRejectCount`）、警告はイベントとしても記録される（`JudgmentService`）。ただしこれは「reject verdict の回数」であって「是正の往復回数」ではない。

## 2. 正式化で埋める欠落

1. **是正は verdict reject の瞬間にしか登録できない。** 実行中のチケットへの途中是正（MCT-0054 で実証した継続プロンプトの形）や、verdict を伴わない監査者の是正は台帳に残せない。擬似 reject の実務はこちらが主である。
2. **pending は実質1件だけである。** `GetPending` は `SingleOrDefault` で、2件目の是正は新しい verdict で前のものを supersede するしかない。前の是正は履歴には残るが、未配送のまま「差し替えられた」ことになり、複合的な是正（複数観点の同時是正）が表現できない。
3. **明示プロンプトが是正を黙って捨てる。** spawn／resume でオペレータが明示プロンプトを渡すと、監査者の是正は superseded として消費され、ワーカーには届かない。是正が届かなかったことが監査側からは見えない。
4. **数える対象がずれている。** レーン判定のルール（是正2往復でレーンを上げる）が参照すべきは是正の配送回数だが、現行で数えられるのは reject verdict の回数だけである。是正の一覧を出す面も無い（store の `GetByTicket` は CLI に出ていない）。

## 3. 決定 D-1: 台帳表現 — corrections テーブルを正本にする

是正は独立した台帳レコード「correction」とし、新テーブル `corrections` を正本とする。`verdict_prompts` は v28 移行で corrections へ統合し、廃止する。

```sql
CREATE TABLE corrections (
  correction_id        TEXT PRIMARY KEY,
  ticket_id            TEXT NOT NULL,
  source               TEXT NOT NULL,   -- 'verdict' | 'manual'
  verdict_id           TEXT NULL,       -- source='verdict' の時の出所 verdict
  author               TEXT NOT NULL,   -- 是正を書いた actor
  session              TEXT NULL,       -- 書いた監査セッション（manual の時）
  prompt               TEXT NOT NULL,   -- 是正文そのもの
  state                TEXT NOT NULL,   -- 'pending' | 'delivered' | 'superseded'
  superseded_by        TEXT NULL,       -- 差し替えた correction_id
  delivered_session_id TEXT NULL,
  created_at           TEXT NOT NULL,
  updated_at           TEXT NOT NULL
);
CREATE INDEX corrections_ticket_state ON corrections(ticket_id, state);
```

- 理由: 既存の verdict_prompts の状態機械（pending／delivered／superseded、消費は起動受理時）そのものは正しく、実績もある。欠落は「verdict にしか紐づかない」「1件だけ」という表現力の側にある。新しい kind やリンク種を別に作ると配送・消費の仕組みが二重になるため、既存テーブルを一般化して一本化する。
- 移行時の行の写し方: 既存行は source='verdict'、correction_id には元の verdict_id をそのまま使う（アーカイブや監査記録に残っている verdict 参照と一致し続ける）。author は verdicts 台帳の当該 verdict の actor から引く。state／delivered_session_id／日時はそのまま写す。
- ドメインには `Correction` レコードと `ICorrectionStore`（SqliteCorrectionStore）を新設し、`IVerdictPromptStore` は廃止して呼び出し側（WorkflowCommands、JudgmentService）を corrections へ付け替える。内部ストアは公開面ではないため、互換ファサードは置かない。

## 4. 決定 D-2: 動詞の面 — verdict への付随と kk correct の両方

- `verdict reject --prompt / --prompt-file` は現行どおり残す。内部では corrections へ source='verdict' で登録する。
- 新動詞 `kk correct` を追加する。

```
kk correct <ticket> (--prompt <text> | --prompt-file <path>) [--supersedes <correction-id>]
kk correct list <ticket>
```

- `kk correct` が登録できるチケットの状態は、in_progress／processed／in_review／rejected／interrupted／on_hold の6状態とする。new／ready では是正でなく指示書そのものを直すのが筋であり、accepted／cancelled は終端なので対象外とする（引数エラーでなく状態エラーとして明示する）。
- 打てる actor は、そのチケットの監査者・トップ監査者・boss とする（verdict と同じ門）。
- `kk correct list` は是正を登録順に、id／source／author／state／delivered_session_id つきで出す。これが監査と評価が参照する一覧面になる。
- 理由: 欠落1（verdict の瞬間でしか登録できない）を埋めるには verdict と独立した登録面が要る。一方、reject と同時に書く是正は今の流れが自然なので、両方を同じ正本へ収める。

## 5. 決定 D-3: 入口合成の規則

### 5.1 Spawn の合成順（契約として固定する）

プロンプトの節の順序を次に固定する。これは現行の暗黙の順序を明文化し、是正の位置を定めたものである。

1. 元の指示（ticket の InstructionRef）
2. オペレータの明示プロンプト（与えられた場合のみ、「# Operator instruction」節）
3. **是正の節: pending な是正を登録順（古い順）に全て**、各是正は「# Correction <連番> (id: <correction_id>, origin: verdict <verdict_id> | manual by <author>)」の見出しつき
4. 失敗経験の節（現行の contextFiles 由来）
5. 進捗 wind の節（現行）
6. 言語の節（現行）
7. staging の節（現行、末尾）

### 5.2 明示プロンプトは是正を捨てない（現行からの変更）

- 現行の「明示プロンプトがあれば保存済み是正は superseded として消費する」規則は**廃止**する。明示プロンプトは2番の節として合成され、是正は3番で必ず配送される。
- 理由: 欠落3のとおり、監査者の是正が届かなかったことが見えないまま消費されるのは、正式化の目的（手戻りの機械的な追跡）に反する。オペレータの指示と監査者の是正は性質が違い、片方が他方を消す関係ではない。
- これは入口の振る舞いの変更なので、実装チケットの着地時に CSCP へ連絡する（従来のスキーマ変更時連絡と同じ扱い）。

### 5.3 消化（消費）の定義

- 是正の消費は現行どおり「その是正を含む起動が受理された時点」で確定する。起動が受理前に失敗したら pending のまま残る。
- 配送された是正は delivered になり、delivered_session_id にそのセッションを記録する。再配送はしない。

### 5.4 supersede の規則

supersede は次の3経路だけとし、いずれも superseded_by を記録する。

1. 新しい verdict reject（プロンプト付き）が来たら、その時点で pending な是正は全て superseded になり、新しい是正が pending になる（現行の「新しい verdict が ground を定義し直す」規則の維持）。
2. `kk correct --supersedes <correction-id>` で、指定した1件だけを差し替える。
3. チケットが accepted／cancelled に達したら、残っている pending は superseded として閉じる（行き先の無い是正を残さないための棚卸し）。

### 5.5 Resume の文脈

- 文脈 JSON の `verdict_instruction` は `corrections` 配列（pending 全件を登録順に、id／source／author／prompt つき）へ置き換える。
- 互換のため、移行後の1リリースだけ `verdict_instruction` も従来どおり（最初の verdict 由来の是正があれば）併記し、その後は消す。文脈 JSON は kk 内部の受け渡しであり、外部の契約ではない。

## 6. 決定 D-4: 計数

- **是正の往復回数 = そのチケットで delivered になった是正の件数**と定義する。これがレーン判定（2往復でレーンを上げる）の参照値である。
- 面の出し方:
  - `kk show <ticket>` の出力に `"corrections": {"pending": n, "delivered": n, "superseded": n}` を加える。
  - verdict の RejectCount は「reject verdict の回数」として現行どおり残し、是正の往復回数とは混ぜない。
  - `kk correct` の登録時、そのチケットの delivered 件数が既に2以上なら、登録は行ったうえでエスカレーション警告を1行出す（現行の EscalationWarning の流儀に倣う。門にはしない）。

## 7. 決定 D-5: スキーマ変更と v28 バッチへの同梱

- スキーマ変更は要る（corrections の新設と verdict_prompts の統合）。移行は冪等な1段として `SqliteTicketingDatabase.Migrations` に追加し、版数は v27 → **v28** とする。
- EXTREF-1／GROUP-1 と同じ v28 バッチに同梱する（移行の回数を増やさない、という従来の段取りどおり）。移行 SQL は verdict_prompts からの行の移し替えを含み、既存の本番 DB（CSCP／mgmt）でもデータが保たれることを移行テストで担保する。
- 着地時は従来どおり CSCP へ連絡する（スキーマ変更の通知規則）。

## 8. 決定 D-6: WHY-1／SUPERSEDE-1／オペレータ指示との境界

- **WHY-1（whats-because）**: 作業前に指示の意図を聞き直す往復であり、是正とは向きが逆（ワーカー→指示者への問い）。是正は監査者→ワーカーへの指示であり、問い合わせの面は持たない。混ぜない。
- **SUPERSEDE-1（乗り換え）**: 迷走したチケットを終端させて新しいチケットに替える仕組み。是正は同じチケットを生かしたまま直す仕組みで、是正が乗り換えを実行することはない。是正文の中で乗り換えを勧めることは妨げないが、それは文章の内容であって機能ではない。
- **Resume のオペレータ指示**: 1回の運転だけに効く一時的な指示で、文脈 JSON に記録されるが台帳の正本にはならない。是正は配送されるまで台帳に残り続ける点が違う。

## 9. 決定 D-7: MotherCat（mc）との接続点

- mc の入口生成は、本書5.1の合成順と5.2〜5.4の規則をそのまま使う。mc 側で是正の含め方を別に定義しない。
- mc が参照するのは `ICorrectionStore` の pending 一覧（登録順）と、`kk show` の計数である。CORRECT-1 の入口合成は mc のテンプレート合成の下位集合として矛盾しない、というメモの要件はこの形で満たす。

## 10. 実装チケットへの分解案

粒度は MCT-0053 級〜中型。いずれも1チケット1コミット、全スイート全件合格が前提条件。

### CORRECT-1-IMPL-1: スキーマ v28 と corrections ストア
- 内容: v28 移行（corrections 新設、verdict_prompts の行の移し替えと廃止）、`Correction` ドメインと `ICorrectionStore`／SqliteCorrectionStore、JudgmentService と WorkflowCommands の付け替え（振る舞いは現行と同一に保つ）。
- 受け入れ条件（案）:
  1. v27 のフィクスチャ DB（verdict_prompts に pending／delivered／superseded の行を含む）を v28 へ移行し、行数・状態・delivered_session_id・author（verdict の actor と一致）が保たれる。
  2. `verdict reject --prompt` → spawn での配送 → delivered 記録、の一連が現行と同じ結果になる（既存テストの期待値を変えない）。
  3. C# スイート3種が全件合格。

### CORRECT-1-IMPL-2: kk correct と計数の面
- 内容: `kk correct`（登録と list）、状態の門と actor の門、`kk show` への corrections 集計の追加、登録時のエスカレーション警告。
- 受け入れ条件（案）:
  1. in_progress のチケットへ `kk correct --prompt-file` で登録でき、`kk correct list` に pending として出る。次回 spawn の入口にその是正が含まれる（IMPL-3 と同時着地の場合はその条件で代替可）。
  2. new／accepted のチケットへの登録が状態エラーで落ち、台帳が変わらない。
  3. delivered が2件あるチケットへの登録で警告行が出て、登録自体は成立する。
  4. C# スイート3種が全件合格。

### CORRECT-1-IMPL-3: 入口合成の規則の実装
- 内容: Spawn の合成順の固定（5.1）、明示プロンプトで是正を捨てない変更（5.2）、複数 pending の全件配送（5.1の3）、supersede の3経路（5.4、うち verdict 経路は IMPL-1 で移行済みのものの拡張）、Resume 文脈の corrections 配列と互換併記（5.5）。着地時に CSCP へ入口変更の連絡をする。
- 受け入れ条件（案）:
  1. pending な是正が2件あるチケットの spawn で、入口に両方が登録順に現れる（合成結果のテストで機械判定）。
  2. 明示プロンプト付きの spawn でも是正が配送され、delivered になる（superseded にならない）。
  3. `--supersedes` で指定した1件だけが superseded になり、他の pending は残る。
  4. チケットの accept で pending が superseded として閉じる。
  5. Resume の文脈 JSON に corrections 配列が入り、verdict_instruction の併記がある。
  6. C# スイート3種が全件合格。

## 11. 未決

- 未決として残す項目は無い。本書の全項目を上記のとおり決定する。
- 実装時の手順として、IMPL-1（スキーマ v28）と IMPL-3（入口の振る舞い変更）の着地時に CSCP へ連絡すること。これは未決ではなく通知の手順である。
