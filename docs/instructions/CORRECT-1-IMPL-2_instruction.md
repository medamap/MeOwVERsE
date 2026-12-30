# CORRECT-1-IMPL-2: kk correct と計数の面 — 指示書

設計の正本は repo の `docs/CORRECT-1_design.md`（MCT-0056）。本チケットは設計の決定 D-2／D-4 の実装である。前提: CORRECT-1-IMPL-1（corrections ストア）。実装担当は堂島圭介。

## 範囲

1. 新動詞 `kk correct`:
   - `kk correct <ticket> (--prompt <text> | --prompt-file <path>) [--supersedes <correction-id>]` — 是正を source='manual' で登録する。
   - `kk correct list <ticket>` — 是正を登録順に、id／source／author／state／delivered_session_id つきで出す。
2. 門: 対象チケットの状態が in_progress／processed／in_review／rejected／interrupted／on_hold のいずれかでない場合は状態エラーで落ち、台帳は変わらない。actor はそのチケットの監査者・トップ監査者・boss のみ（verdict と同じ門）。プロンプトの検証（--prompt と --prompt-file の排他、空白はエラー）は現行の ReadPrompt の流儀に倣う。
3. `--supersedes <correction-id>` があれば、登録と同時にその1件を superseded にし、superseded_by に新しい是正の id を記録する。対象が pending でない場合はエラー。
4. 計数の面: `kk show <ticket>` の出力に `"corrections": {"pending": n, "delivered": n, "superseded": n}` を加える。
5. エスカレーション警告: 登録時、そのチケットの delivered 件数が既に2以上なら、登録は成立させたうえで警告を1行出す（門にはしない）。

## 受け入れ条件（機械判定）

1. in_progress のチケットへ `kk correct --prompt-file` で登録でき、`kk correct list` に pending として出る。
2. new／accepted のチケットへの登録が状態エラーで落ち、台帳が変わらない。
3. 監査者でもトップ監査者でも boss でもない actor の登録が権限エラーで落ちる。
4. delivered が2件あるチケットへの登録で警告行が出て、登録自体は成立する。
5. `kk show` に corrections の集計が出る。
6. C# スイート3種が全件合格。

## 作業規則

- 1チケット1コミット。対象ファイルは明示して add する。
- ワーカー報告を `docs/instructions/CORRECT-1-IMPL-2_worker-report.md` に書くこと。
