# 004001 データの整理

増えやすいものは文脈の旧世代、ZIP とその保全 BLOB（DB 内の原バイト）、採取文書の版、events、memory です。サイズが増えたからと台帳を削除すると復元と監査の根拠も失います。全体を消す purge コマンドや DB の縮小手順は本巻では確認できません。対応している整理経路だけを使います。

文脈 GC（garbage collection、不要な旧世代の整理）は自動では動きません。[共通指定](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)で対象を固定し、先に予定を見ます。

```sh
kk --actor auditor --json context gc --keep 5 --min-age-hours 24 --dry-run
kk --actor auditor --json context gc --keep 5 --min-age-hours 24
kk --actor auditor --json doctor
```

`--keep` は既定5、最小1。最新件数は作成時刻 UTC、同時刻なら名前の ordinal 降順で数えます。`--min-age-hours` は既定24時間で、ディレクトリと内部ファイルの最大更新時刻からの猶予です。有限の0以上を指定し、0は時間による保護を外します。current symlink の参照先、最新 keep 件、猶予内の世代は、いずれかに当たれば保持されます。長く文脈を読む人がいる場合は猶予を伸ばすか、読了後に実行します。

dry-run は trash も削除せず監査イベントも足しません。予定が妥当なら同じ値で実行し、保持・削除世代と trash 回収結果、再診断を確認します。公開処理と共通の `.context-generations/.lock` を使い、検査後に `.gc-trash-...` へ rename して削除します。未知の項目、偽の世代 symlink、内部 symlink や下位ディレクトリでは削除前に停止します。拒否されたパスを勝手に掃除せず調べます。中断 trash は次回の明示 GC で回収できます。削除と DB イベント追記は別資源なので、削除後の停止・DB 書込失敗時に完了イベントが残るとは限りません。

アーカイブの rebuild は容量削減ではなく、保全した原 ZIP の回復です。原 ZIP が残る旧版は `archive preserve ARCHIVE-UUID` で検証・保全し、欠落した保全済み ZIP は `archive restore ARCHIVE-UUID` で原バイトを戻します。未保全の欠落 ZIP を hash や参照だけから再作成しません。report / review / verdict / accept の自動アーカイブで `archive_warning` が出たら、確定操作自体を繰り返さず、警告の action_token と files を使って明示 `archive` を実行します。[Administrator の自動アーカイブ](../Administrator/004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md)と[付録](999000_Maintenance_Appendix_保守向けコマンド・オプション詳細.md)で引数を確認します。

memory rollup は、古い記憶を機械的な抜粋 digest に束ね、通常表示を整理する操作です。DB の元本文は削除せず、要約と元項目を結びます。CLI の新しいサブコマンドではなく、接続済み MCP の相談口を使います。接続 Actor ID と一致する Active・非 system・top-level タグ付き Actor が必要です。次は MCP tool 呼出しの例で、シェルへ貼る JSON ではありません。

```json
{"name":"rollup_memory","arguments":{"actor":"auditor","max_age_days":30,"keep_count":100}}
```

`ticket` 省略なら project 共通、指定なら実在するその ticket の memory だけです。所属は元の MemoryAppended イベントから決まり、SourceRef の文面で範囲を混ぜません。既定の `max_age_days=30` より古い候補、または新しい `keep_count=100` 件からあふれた候補を束ねます。両値は0以上の整数で、0の保持件数は全候補、0日では現在より前の候補が対象になります。critical・既存の要約・置換済み項目は対象外です。自動実行や LLM による作文はありません。

返り値の `summary` が項目なら作成済み、null なら候補なしです。繰返しだけで要約を増やしません。本文の元 ID は MCP `get_memory` に `actor` と `item_id` を渡して全文を読み戻せます。通常一覧と `50_memory.md` は置換済みの元項目を省くため、表示を確認します。失敗時は接続 Actor・タグ・対象 ticket・整数引数を確認し、CLI や配布 JSON アダプターに未実装の operation を足して呼びません。接続がなければ担当者へ引き継ぎます。

根拠: [運用手順の GC・復元・MEMORY-ROLLUP](../../docs/operations.md)、[ContextGcService](../../src/Nyajesty/Consultation/Application/ContextGcService.cs)、[ContextFileStorage.Gc](../../src/Nyajesty/Consultation/Infrastructure/ContextFileStorage.Gc.cs)、[MemoryService](../../src/Nyajesty/Consultation/Application/MemoryService.cs)、[MCP 相談口](../../src/Mcp/Presentation/ConsultTools.cs)。
