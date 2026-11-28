# 002002 節目とクローズ

節目（juncture）は、作業の流れから拾う確認の区切りです。ウィザードはその区切りの雛形を提示し、人間の判断をイベントに残せます。すべてのチケットで毎回人間への提示を必須にする設計ではありません。

| 種類 | 扱い |
|---|---|
| ProjectStart | boss への提示対象 |
| MilestoneStart／MilestoneEnd | boss への提示対象 |
| TicketStart／TicketComplete | 元のイベントを記録として扱う |
| BeforeMerge／BeforeDelivery | 元のイベントを記録として扱う |

記録のみの節目でも任意に提示できます。既存の受理やマージの承認ゲートは引き続き必要です。Doctor の `juncture-unpresented` は提示対象の節目が通過済みで `WizardPresented` がない場合だけを指摘します。提示済みと判断済みは別で、完了の記録は `WizardCompleted` です。

```sh
kk --actor auditor --json wizard list --missing
kk --actor auditor --json wizard show JUNCTURE-ID
kk --actor boss wizard complete PRESENTATION-ID --result '成果と残課題を確認した' --decision approve
```

`wizard show` は保存済み提示をただ読む操作ではなく、雛形と版を付けて新たな提示を記録します。節目 ID と提示イベント ID を取り違えないでください。

マイルストーンの終了は `milestone close DM7` です。実装は active のマイルストーンを closed にし、終了イベントを記録し、その終了を期限とする委任を失効処理します。所属チケットがすべて accepted か、Git がマージ済みかをこのコマンド自体では検査しません。監査者が先にチケット、未解決事項、成果物、ブランチを照合してから閉じます。close と MilestoneEnd の提示・人間の判断も別の記録です。

`project abandon` は、失敗した未完了の初期化を放棄するための boss 操作です。完了済みプロジェクトを廃止・削除するコマンドではありません。

```sh
kk --registry-db /work/installation.db --actor boss project abandon INITIALIZATION-ID --reason '配置計画を見直すため、この初期化を終了する'
```

理由、到達段、元 plan と ID を残し、初期化行・同じ ID の仮登録・legacy な選択履歴を取り除きます。対象の決定は project root の `.meowverse/project.json` から行い、登録簿は directory・台帳、`project switch` は情報用です。提示・判断・段の履歴、checkout、project.db は残ります。実行中の段があれば終了を待ちます。同じパスでやり直すときも各段の承認は必要で、既存 checkout は `--existing` で扱います。

根拠: [GuidanceService](../../src/KittenKitten/Core/Application/GuidanceService.cs)、[節目方針](../../src/KittenKitten/Core/Domain/Guidance.cs)、[運用手順](../../docs/operations.md)。
