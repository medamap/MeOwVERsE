# TOWER-11-PHP 指示書

## 前提

- 設計の正本は `docs/tower/TOWER-11-DISCLOSURE-STAGES_design.md`（MCT-0050、受理済み）。boss の裁定（2026-12-16）: 未決は全て設計の推奨どおり、ただし **D-4 は修正込み**——段階1（段階なしアカウント）の天井は `full_closed`（バイタル）で、匿名と同じ見え方にする。
- 適合フィクスチャは TOWER-11-FIXTURE（先行チケット）で 1.8.0 に上がっている。本チケットは PHP タワーをそのフィクスチャに全件適合させる。

## やること（設計書第6章と 13.2 の #2 の範囲）

1. `front_accounts` に `stage` 列を足す（文字列 `'1'`/`'2'`/`'3'`、NULL は段階1）。既存 DB への移行は塔の起動時の ALTER TABLE で行い、既存の行は壊さない。
2. `LocalAccount`／`FrontUser`／`LocalAccountProvider` に stage を通す。
3. 利用者管理（UserRegistrationService）に stage の登録・変更・一覧・詳細を足す。付け替えは管理者のみ。理由コード `invalid_stage`（400）を追加する。
4. `DisclosureLevel::anonymousCap()` を `full_closed` に変える。あわせて段階の天井を射影に効かせる（段階なし／段階1 = full_closed、段階2 = progress_open、段階3 = full_open、管理側ロールは天井なし）。合成は「規則と天井のうち、より閉じた側が勝つ」。`private` はどの段階でも超えない。
5. バイタル射影の絞り込み: バイタルでは全体チケット数・完了数・中止数・クリア率（`totals.clear_rate`、完了÷（総数−中止）、分母0で 0.0）だけを出し、マイルストーンのカード・`by_milestone`・`by_status`・ドメインツリーは出さない。
6. 段階2では `by_milestone` の各グループに率（`clear_rate`）を載せる。チケットの一覧・題名・状態は出さない。
7. 射影キャッシュの鍵（FrontController::viewerKey()）に閲覧者の段階を含める。
8. HTML レンダラ: バイタル画面にクリア率を出し、段階2には率のセクションを出す（既存の CSS を流用し、新しい視覚言語は作らない）。

## 完了条件

- 適合フィクスチャ 1.8.0 に PHP タワーが全件適合する（新規 DB で実行）。
- 既存のスモーク（bootstrap／user registration／levels／header／theme／cache）が全て通る。段階の付け替えと段階ごとの見え方を確認する新規スモークを `tools/` に足す。
- C# スイート（Domain／Contract／E2E）が全緑。
- ワーカー報告 `docs/instructions/TOWER-11-PHP_worker-report.md` に、変更ファイルの一覧と全バッテリの実測結果、未決として残した点があればそれを書くこと。この報告ファイルが出来るまでターンを終えないこと。

## 作業規則（共通）

- 作業ディレクトリはこのリポジトリのルート。bash は必ず `cd <このリポジトリの絶対パス> && ` で始めること。リポジトリ外のファイルへのツール使用は禁止。検証用の使い捨てコードは repo 内の tools/ かテストに置くこと。
- C#（`src/Tower/`、`src/Cli/` 等）には触らない。対象は `src/TowerPhp/` と `tools/` と `docs/tower/deploy-sakura.md`（移行手順の追記が必要なら）。
- commit / push / merge はしない。
