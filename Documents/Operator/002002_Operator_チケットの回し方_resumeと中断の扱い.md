# 002002 resumeと中断の扱い

中断は、どこまで実行されたかを保ったまま次の判断へ渡すための状態です。単に画面の応答がないからといって、もう一度 spawn すると仕事を二重に走らせるおそれがあります。まず `show` で状態と試行を読み、実行プロセスの生存も確認します。

```sh
kk --actor operator --json show KKT-0123
kk --actor operator interrupt KKT-0123
```

`interrupt` は spawn/resume を待機している CLI へ、別の CLI から中断要求を送ります。状態だけを変える操作と違い、管理している worker の停止を要求します。元の CLI が消えているクラッシュでは自動再接続しません。不明な実行の復旧は後述の経路へ渡します。

worker が正常終了しても、報告前なら in_progress のままです。同じ外部会話で追加作業をしたい場合には、再開への橋渡し（bridge）として次を使えます。

```sh
kk --actor operator transition KKT-0123 --to interrupted --reason '正常終了後、再表示の未確認項目を同じ会話で確認する'
kk --actor worker resume KKT-0123
```

非 boss に許されるこの bridge は、Active な登録済み非 system Actor、現在 in_progress、そのチケットに外部セッション本体が一つ以上あることが条件です。セッションの終了状態は問いません。手動操作として実行者と理由が記録されます。実行中にも条件が成立するため、この遷移をプロセス停止の代用にしないでください。任意の外部会話を取り込む登録コマンドではありません。

resume は rejected／interrupted から、DB の記録済み ID、同じ worker・CLI を使います。モデルは前の試行、sandbox と作業場所は保存された呼び出し来歴を使います。CLI の resume に `--model`、`--sandbox`、任意 ID、`--last` はありません。Codex アダプターは記録済みモデルと sandbox を明示して再適用します。OpenCode はモデルを明示しますが、sandbox は助言扱いです。

CLI は MewMew の `Context/<ticket>/resume-<生成ID>.json` に指示参照、報告参照、差し戻し理由、失敗経験の文脈を作り、その参照を渡します。API worker は参照文字列をファイルとして読む機能を持たないため、この文脈ファイルが自動で展開されるとは考えないでください。

記録された会話がない、所有者が違う、来歴が壊れている、ID が一致しない場合は停止します。`recovery_required` は起動結果が不確定なので、繰り返し resume する合図ではありません。

```sh
kk --actor operator execution reconcile
kk --actor operator execution show actual-intent-id
```

reconcile は未確定の起動要求（intent）を整理して見せます。自動 kill／再起動／時間切れでの解放はしません。worker と子孫プロセスの不在を正確に確認できた後だけ、[付録の復旧操作](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)を検討します。`.execution.lock` の存在だけは生存証明にならず、削除して解除もしません。生存や結果が不明なら Maintenance と auditor へ渡します。

quota、認証、利用モデル、隔離の問題も分類を残して相談します。on_hold の解除や force を、不確定結果を成功に変える操作として使わないでください。

根拠: [運用手順](../../docs/operations.md)、[TicketCommandService](../../src/KittenKitten/Registry/Application/TicketCommandService.cs)、[ExecutionSupervisor](../../src/KittenKitten/AgentDispatch/Application/ExecutionSupervisor.cs)、[CodexWorkerAdapter](../../src/KittenKitten/AgentDispatch/Infrastructure/CodexWorkerAdapter.cs)、[MV4](../../docs/MeOwVERsE_MV4_データ設計.md)。
