# 初期化を開始する

1. 導入担当から MEOWVERSE_SOURCE、本体 installation DB、文脈用 workspace/MewMew、Active な top-level Actor を受け取る。空環境なら配布 README の bootstrap は人間の導入担当が実施する。JSON アダプターの `pull_context` を auditor として実行し、全6文脈ファイルと stamp を読む。空のチケット一覧は正常。
2. 人間からプロジェクト名、目的と計画、作成先絶対パス（未存在）、remote の絶対ローカルパスまたは HTTPS URL、host_kind（github/gitlab）、本体の Git URL/パスと固定 ref、保存ディレクトリ名、チケット prefix、ブランチ戦略を受け取る。実ホストで remote を作る場合には該当する gh/glab の認証・権限が必要。ローカル確認なら remote_url に未存在の絶対パスを使える。push は実施されない。
3. 次の JSON を `plan.json` に保存し、全値を対象の実値へ変更する。framework_ref は実在する固定コミット SHA を推奨する。既存パスや共有 repo を実験に使わない。

   ```json
   {
     "name": "example",
     "local_path": "/absolute/path/to/new-project",
     "remote_url": "/absolute/path/to/example.git",
     "host_kind": "github",
     "framework_url": "/absolute/path/to/MeOwVERsE",
     "framework_ref": "actual-commit-sha",
     "prompt": "プロジェクトの目的と計画",
     "strategy": {
       "main": "main",
       "develop": "develop",
       "milestone_pattern": "milestone/<id>",
       "ticket_pattern": "ticket/<ticket-id>"
     },
     "datastore": "datastore",
     "ticket_prefix": "KKT-"
   }
   ```

4. `append_note` を auditor として実行する。body にプランの全内容、plan.json の絶対パス、未確定事項、開始は boss 操作である旨を記載し、importance=high、ticket は省略する。返った item_id を記録する。その後 `pull_context` を取り直し、50_memory.md に申し送りが入り、新しい stamp に進んだことを確認する。ここまでがトップレベル口経由の駆動。
5. 人間 boss／その明示的な実行担当へ plan.json と次の既存 CLI 操作を引き渡す（README の kk 関数を使用）。boss 自身の開始指示がある場合だけ、指定された boss Actor で実行する。スキル導入だけを boss の判断とみなさない。

   ```sh
   kk --registry-db /absolute/path/to/installation.db --actor boss --json project init --plan /absolute/path/to/plan.json
   ```

6. 終了0と `initialization.id`、`initialization.step=remote`、`presentation`（その `event_id` と雛形・プラン）を確認し、要求 JSON、申し送り ID、stamp、CLI 出力、実行時刻を保存する。開始操作はまだ remote/clone を実行しない。ここで初期化開始の受け入れに到達する。エラーなら開始済みと報告しない。
7. 継続する場合は人間が提示を読み、次を実行する。ID は手順6または直近の返り値を使う。毎段、新しい presentation に対する判断が必要。

   ```sh
   kk --registry-db /absolute/path/to/installation.db --actor boss --json project approve <presentation-event-id> --result '提示プランと段の内容を確認した実際の判断理由' --decision approve
   kk --registry-db /absolute/path/to/installation.db --actor boss --json project init --resume <initialization-id>
   ```

   6段は remote → clone → submodule → datastore → mew_mew → branches。最後に step=complete、presentation=null。`project show <initialization-id>` で保存状態を確認できる。失敗時は返された同じ ID・段と実ファイルを調べてから再開する。別 ID で繰り返さない。未承認・reject の段は進めない。
8. 完了後は `project list` と、project root に自動作成される `.meowverse/project.json` の ID を照合する。以後の監査・運用は root 内から実行し、marker と登録簿から project DB を解決する。既存登録案件の marker は `project mark --project-id <id> --root <project-root>` で作成する。案件外では `--project <id>` または明示 DB を使う。`project switch` は legacy・情報用で、操作対象を変更しない。installation DB をチケット DB として使わない。
