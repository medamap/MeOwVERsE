# ISSUE-BRIDGE-3: kk issue sync — PR／MR 状態を staging へ反映する

設計正本: `docs/ISSUE-BRIDGE_design.md` §3-3、§4（状態対応表）。前提: ISSUE-BRIDGE-1／2 が受理済みであること。

## 実装するもの

新動詞 `kk issue sync <ticket>` と `kk issue sync --all`。

1. 対象チケットの bridge_issue 参照について、`gh`／`glab` で Issue の状態（open／closed）と、Issue に紐づく PR／MR（番号・URL・状態 open／draft／merged／closed）を取得する。
2. 設計 §4 の対応表で橋状態（unpublished／published／working／in-review／delivered／returned／detached）を判定する。
3. 結果を staging へ書く:
   - `MewMew/Staging/<ticket>/issue-sync.json`（最新スナップショット。上書き。取得時刻・Issue 状態・PR／MR 一覧・橋状態を含む）
   - `MewMew/Staging/<ticket>/issue-sync-log.jsonl`（1回の sync につき1行を追記）
4. **kk チケットの状態は変更しない**。状態遷移・verdict・accept は担当者の手に残す（設計 §1-2）。

## 受け入れ条件

- 一時 DB ＋ CLI スタブ（または使い捨てリポジトリ）で、PR の状態ごとに橋状態が対応表どおりに判定され、staging の2ファイルが期待どおりに書ける。
- `--all` で bridge_issue を持つ全チケットを一巡できる。1件の取得失敗が全体を止めず、失敗はそのチケットのログ行に理由つきで残る。
- sync を2回続けて実行しても、スナップショットは最新に、ログは2行になる（冪等な追記）。
- 全スイート全緑。self-test 515/515（不変）。対象ファイルのみの変更。

## 範囲外

- 定期実行（cron／hook からの自動 sync）。要否はテスト運用の結果で判断する。
- Issue へのコメント投稿・ラベル操作・close 操作。
