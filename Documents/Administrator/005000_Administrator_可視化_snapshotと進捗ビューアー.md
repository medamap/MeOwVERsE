# 005000 snapshotと進捗ビューアー

snapshot は、プロジェクト DB を直接読めない進捗ビューアーへ渡す JSON の写しです。書き出しは SQLite の read-only 接続と読取りトランザクションを使い、DB を移行しません。出力は一時ファイルから rename で置き換えます。

```sh
kk --db /work/project/datastore/project.db --workspace /work/project --mew-mew /work/project/MewMew snapshot --out /work/viewer/project.json
```

snapshot は Actor 指定なしで使えます。出力先の親はあらかじめ存在し、書込み可能である必要があります。datastore のディレクトリ内や MewMew 内には出せません。自動探索に頼らず、読む DB と文書の場所を明示すると監査しやすくなります。

format 1 からある項目は、project、watermark、milestones、tickets、pending_presentations、recent_events、Doctor 集計などです。チケットの状態、担当、所属、指示の短い summary、依存、差し戻し回数、最終判定等を表示する材料になります。マイルストーンは所感・記入者・時刻と total／completed／cancelled／failed の件数を持ちます。現行の書出しは format 2 で、形式1の項目名・型・意味を保ちます。

形式2にはチケットとマイルストーンの timeline があり、該当する記録イベントを古い連番からすべて並べます。時刻順ではなく記録順です。recent_events は最新50件で kind が PascalCase、timeline は保存名の snake_case です。マイルストーンへの所属はイベント本文の MilestoneId を使い、現在の所属から過去を推定しません。

チケットの `instruction` は現在の instruction_ref が指す全文です。保留中の指示案や過去の採取版ではありません。参照なし・欠落・安全に読めない場合は null、上限1,048,576 UTF-16文字を実際に切ったときだけ `instruction_truncated=true` です。timeline の summary は最大300 UTF-16文字で、秘密を示す名前のフィールド等は省きます。これをすべての自由文の秘密除去保証とは扱いません。`latest_progress` は最新の自己申告 percent／note／at／by、未報告なら null です。

完了件数は accepted だけです。failed と cancelled は別に数えます。受理率として比較するなら「completed ÷ (total − cancelled)」と分母を明示し、分母0は対象なしと表示します。これは件数から算出する読み方で、snapshot に進捗率の固定フィールドや計算機能があるわけではありません。たとえば total=10、completed=6、cancelled=2、failed=1 なら受理率は75%で、failed を完了に加えません。Worker の percent とは意味が異なります。

`blocked_by_open` は accepted／cancelled 以外の先行チケットを列挙します。一方、実行可能にする ready は先行をすべて accepted にする必要があります。ビューアーで障害なしに見えても、先行が cancelled なら ready にできるとは限りません。

watermark は最大イベント連番です。同じ watermark の既存ファイルは通常書き換えません。形式1から2への更新、イベントを伴わない指示ファイルの変更は `--full` で強制出力します。古い v19 の所感列がなければ null で出し、履歴がなければ timeline は空です。

このリポジトリで確認できるのは、書出し契約と Nyajesty のボードです。別の進捗ビューアーの具体的な画面配置・率の実装・自動転送先はここで保証しません。閲覧時には生成時刻と watermark を確認してください。

根拠: [SnapshotExporter](../../src/Cli/Infrastructure/SnapshotExporter.cs)、[内容の投影処理](../../src/Cli/Infrastructure/SnapshotExporter.Content.cs)、[運用手順](../../docs/operations.md)。
