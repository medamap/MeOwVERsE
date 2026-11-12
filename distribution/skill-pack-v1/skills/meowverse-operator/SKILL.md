---
name: meowverse-operator
description: MeOwVERsE の承認済み提案と生成 prompt を読み、記録済み worker の spawn/resume、証拠付きレポート提出と監査への引き渡しを行う。
---

配布元は `$MEOWVERSE_SOURCE/distribution/skill-pack-v1/`。初回は README.md の JSON アダプターと kk 関数を読む。新規プロジェクトの依頼は同時導入の meowverse-initialize を読む。operator はトップレベルの監査意見や boss の承認を代行して捏造しない。

1. auditor が `list_proposals` で取得した提案を受け取り、proposal_id、対象 ticket、body（出力では draft）、proposed_by、state を読む。Pending / Rejected は実行対象にしない。boss が `resolve_proposal` を行い Registered、confirmed_at、resolved_by、instruction_ref が揃ったものを使う。
2. 自分の Active Actor で JSON アダプターの `generate_prompt` を呼ぶ。返された text、proposal_id、confirmed_at、instruction_ref、context_stamp を保存する。text は確定本文・関連依存レポート・再生成 ContextFiles を含む。対象、目的、制約、未確認の手動操作、requires_info、ブランチと完了条件を読む。未確定／不足資料は担当へ戻す。
3. 本体の `show` でチケット状態、assignee、sessions、reports、verdicts、events を確認する。worker は本体に別途登録された Active な CLI/API Actor と認証済み probe・利用可能モデルを使う。パック導入だけでは worker が利用可能にならない。本体の許可した adapter 経由で実行する。

以下では全コマンドに `--db <project-db> --workspace <project-root> --mew-mew <project-root>/MewMew --json` を付ける。`<worker>` は割当先の登録済み worker Actor。

```sh
kk <共通指定> --actor <operator> show <ticket>
kk <共通指定> --actor <operator> ready <ticket>
kk <共通指定> --actor <worker> spawn <ticket> --model <probed-model> --sandbox workspace-write --prompt '<生成された text 全文>'
kk <共通指定> --actor <worker> resume <ticket>
```

ready は状態・依存条件を満たす場合のみ。spawn は ready、resume は rejected / interrupted で記録済み external_session_id がある場合のみ使う。`--last` や推測 ID で別セッションを起動しない。resume に任意の外部 ID を指定する CLI オプションはない。本体が DB の ID と差し戻し・レポート参照を使う。spawn/resume は完了まで待機する。実行エラーの分類、戻り値、確定 ID を記録し、モデル変更・自動再試行・force で隠さない。

4. レポートには「対象と指示、変更内容、実行コマンドと終了コード、証拠ファイル／ハッシュと実測、失敗、未検証事項、残課題と再開点」を記す。ビルド／テストをしていなければ実施したように書かない。生成 prompt や要求・出力 JSON も保存する。証拠は対象 workspace 内に置き、本文の数値に合う claims を添える。

```json
[
  {"kind":"file_exists","path":"evidence/build.txt","expected":true},
  {"kind":"line_count","path":"evidence/items.txt","expected":3}
]
```

claims は実在ファイルと実測値へ変更する。型は file_exists / line_count / file_hash / set_equals / command_rerun。コマンド再実行の許可リストを未設定なら command_rerun を成功扱いしない。claims が空で検証できていないことを「全検証成功」と言い換えない。

```sh
kk <共通指定> --actor <worker> report <ticket> --file <report.md> --claims <claims.json>
```

report は本文の保存と verifier・processed への更新を本体へ依頼する。返された report と verifications / verified を読む。失敗は不一致のまま報告する。Stage1 は検証完了後に担当が `review <ticket> --model <actual-model> --session <actual-session> --reason '<根拠>'` を実行する。監査者がトップレベル口で最終判定を出し、boss が別に受理する。operator が監査 accept を最終受理と扱わない。

5. 交代時は meowverse-auditor の handoff 手順でシステム生成パッケージと理解度確認を残す。途中の state・失敗と同じセッションへの再開点を申し送る。merge/push はパックの既定手順に含まれず、明示された承認と本体の権限を要する。
