# 003000 verdictとhandoffゲート

一次確認と最終監査を分けます。`review` は検証処理が完了した報告について Stage1（一次）の Accept を記録し、processed から in_review に進めます。検証が完了したことと、全 claims が一致したことは別です。ここで一致の内容を読まずに通してはいけません。

最終判定 `verdict` の前には、最新 handoff（引き継ぎパッケージ）を生成し、提出する Actor とセッション自身が読んで確認します。同じ監査者が続ける場合にもこのゲートが適用され、boss にも迂回指定はありません。

```sh
kk --actor operator handoff KKT-0123 --output /work/handoff/KKT-0123-audit-01
kk --actor auditor handoff-confirm /work/handoff/KKT-0123-audit-01 --session audit-session-01 --summary '目的、守る条件、確認した証拠、再開点を自分の言葉で記す'
kk --actor auditor --json handoff-status /work/handoff/KKT-0123-audit-01 --session audit-session-01
kk --actor auditor --json verdict KKT-0123 --result accept --reason '指示、差分、再実測した結果を照合した根拠' --model actual-model --session audit-session-01
```

この例の summary、reason、model、session は実際の内容に置き換えます。出力先は未存在のディレクトリです。読むものは handoff.md、manifest.json、全6文脈、instruction.md、archive-reference.txt とその参照先です。生成元 DB の実状態とも照合します。機械は生成イベントに結び付いた manifest と必要ファイルのハッシュを検査しますが、要約を本当に理解しているかは採点しません。

理解度確認の正本は `HandoffConfirmed` イベントです。パッケージ・Actor・新 session が一致して初めて確認済みになります。Memory に別の確認記録を作ったり、同じ Actor の別 session の確認を流用したりしません。status の `confirmed` と `audit_ready` を読み、`audit_events_without_confirmation` があれば調べます。

| 拒否理由 | 解消する順序 |
|---|---|
| no_handoff | 対象のパッケージを生成 → 読む → 確認 |
| not_confirmed | 最新パッケージを提出 Actor／session で読む → 確認 |
| stale | 最新状態で再生成 → 読む → 確認 |

生成後に対象チケットの報告・指示・判定・状態変更等、またはプロジェクトの新しい手動操作があると古くなります。handoff の生成・確認とアーカイブ生成だけでは古くなりません。拒否時には判定・イベント・状態変更を追加しません。

判定の accept は監査意見で、状態は in_review のままです。reject は理由コードと箇所を添えて rejected、fail は failed へ進めます。以前と異なる最終判断には `--reverses` で同じチケットの元 verdict UUID を指定し、理由を添えて追記します。独立した `reverse` という result はありません。最後に人間 boss、または有効な受理委任を使う担当が `accept` して accepted にします。

根拠: [運用手順の Handoff](../../docs/operations.md#handoff-と理解度確認)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[JudgmentService](../../src/KittenKitten/Judgment/Application/JudgmentService.cs)。
