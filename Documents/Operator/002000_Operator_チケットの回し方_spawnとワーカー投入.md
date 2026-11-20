# 002000 spawnとワーカー投入

最初に対象の project DB（チケットを保存するデータベース）、workspace（作業するディレクトリ）、MewMew（指示・報告等の置き場）を確認します。インストール全体の登録 DB とプロジェクト DB を混同しないでください。以下は[共通指定](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)を設定済みの例です。Actor 名やモデルは実際の登録値へ置き換えます。

```sh
kk --actor operator --json register --title '設定画面の表示修正' --kind implement --instruction Instructions/display.md --assignee worker --blocked-by '["KKT-0122"]'
```

指示書を先に MewMew 配下へ置きます。`--instruction` はそこからの相対参照です。登録された ID を読み、以下の KKT-0123 を置き換えます。登録は作業開始ではなく new のチケットを作る操作です。この枝では指示書の採取も登録トランザクション内で行います。採取に失敗すれば登録もロールバックするため、ファイルを整えて返り値と登録状態を確認します。既存の運用文書に残る「登録維持・document-uncaptured 警告」の説明より現実装を優先しています。

依存は「何が終われば着手できるか」です。`--blocked-by KKT-0122` はこの仕事が0122を待ちます。`--blocks KKT-0124` はこの仕事が0124を待たせます。ready には blocker（待っている相手）の accepted が必要です。既存チケットへ関係を足すときの引数順は別に注意します。

```sh
kk --actor operator relation add KKT-0123 KKT-0122 --kind blocks
```

これは「0123が0122を待つ」という保存方向です。登録時に同じ関係を作っていれば追加は重複で失敗します。`requires-info` は参照情報の関係、`relates` は関連の関係です。依存を消して着手条件を迂回せず、計画の変更は auditor とそろえます。

```sh
kk --actor operator --json show KKT-0123
kk --actor operator prompt KKT-0123
kk --actor operator ready KKT-0123
kk --actor worker --json spawn KKT-0123 --model actual-probed-model --sandbox workspace-write --progress-wind breeze --prompt 'ここを確認済みの指示パッケージ全文に置き換える'
```

`prompt` は指示書、requires_info 先の最新報告、全6文脈を単一コードブロックにまとめます。未提出は「成果物未提出」と表示し、参照済みファイルの欠落なら部分本文を返さず失敗します。内容を読んでから、生成された text 全文を渡します。例の説明文のまま起動しないでください。

spawn は担当 worker の Actor で実行します。Active な CLI/API worker、認証済み probe、許可モデル、ready 状態を確認して投入します。`--model` を省くと probe の先頭モデルを選ぶため、意図した値を明示すると監査がしやすくなります。`--sandbox` の既定は workspace-write ですが、OpenCode/API ではホスト側の隔離が必要です。

指示参照と prompt は別の文字列です。通常の CLI worker に `--prompt` を省くと指示参照文字列が使われ、指示ファイル全文の自動展開にはなりません。生成本文を渡すのが確実です。API worker も参照文字列をそのままテキストとして受け取ります。

spawn は Git の作業開始基準を捕捉し、確定した外部 ID と試行・呼び出し来歴を保存して in_progress にします。コマンドは完了まで待ちます。単一 project DB の協調入口は起動所有を排他するため、別チケットでも `supervisor_busy` になり得ます。複数起動のためにロックを消してはいけません。終了後は `show` で実結果を読み、[報告](002003_Operator_チケットの回し方_レポートと引き継ぎ.md)へ進みます。

根拠: [CLI 定義](../../src/Cli/Program.cs)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[運用手順](../../docs/operations.md)、[MV7](../../docs/MeOwVERsE_MV7_KittenKitten機能定義.md)。
