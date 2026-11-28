# 005002 進捗windと言語の自動判定

wind は作業中にどれくらい状況を伝えてほしいかの設定です。未設定は calm（無風）です。calm は完了まで静かに進め、Worker プロンプトに進捗の追加節を入れません。breeze（温風）は「今何を作っているか」を1行で伝え、gout（痛風）は問題、所感、現在の状態も加えるよう促します。CLI の綴りは `gout` です。

```sh
kk --actor auditor project wind breeze
kk --actor auditor project wind
kk --actor worker progress KKT-0123 --percent 42 --note '[42%] 設定画面を実装中。保存時の競合を確認している'
```

プロジェクト設定の変更は Active な登録済み非 system Actor ができ、boss 専用ではありません。`spawn` の `--progress-wind` は実行1回だけの上書きで、プロジェクト設定を変えません。省略時はプロジェクト値を使います。

報告間隔は Worker が作業の大きさを判断し、小なら50%ごとまたは完了時、中なら25%ごと、大なら10%または5%ごととする案内です。タイマーが強制送信するわけではありません。`progress` は in_progress のチケットだけを受け付け、percent は0〜100の整数、note は空白だけでない1〜500文字です。担当者や boss に限定せず、Active な登録済み非 system Actor が報告できます。状態を離れる前に完了報告します。

percent は自己申告で、下がることも許します。機械は真偽や単調増加を検査せず、受理や状態遷移の条件にしません。100%でも受理済みとは限りません。

言語は boss 自身の文章から自動判定します。国籍や端末の locale を尋ねる機能ではありません。出所が boss と確認できる計画、指示、所感、判断理由等を使い、agent の報告、生成文脈、ID、URL、コードは資料にしません。AI の指示案を boss が承認しただけでは boss の作文とは扱いません。採取していない現物のあとからの編集も黙って boss の文章にはなりません。

判定は文字種と小さな語彙集合による決定的な規則で、十分な文字数・確信度・候補との差が必要です。根拠が不足すれば `undetermined`（未確定）のままです。次の操作で結果と出所・確信度を確認し、必要なら上書きします。

```sh
kk --actor auditor project language
kk --actor auditor project language --detect
kk --actor auditor project language ja
kk --actor auditor project language --clear-override
```

code と各スイッチは排他的です。手動指定は認識可能な言語・文化コードを使い、source=override、confidence=1 になります。`--detect` を実行しても手動指定は消えません。解除してから再判定します。これらは Active な登録済み非 system Actor が操作できます。

判定結果は `00_purpose.md`、記録する節目提示、Worker プロンプトの報告・進捗言語の案内に反映します。未確定なら案内を足しません。自動翻訳、言語の正しさの検査、受理のゲートではありません。

根拠: [進捗と言語の運用](../../docs/operations.md)、[CLI](../../src/Cli/Program.cs)、[ProgressService](../../src/KittenKitten/Core/Application/ProgressService.cs)。
