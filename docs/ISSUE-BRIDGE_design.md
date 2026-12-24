# ISSUE-BRIDGE 設計 — kk チケットと GitLab／GitHub Issue の橋

- 起案: boss 決定 2026-12-24（姉さんの窓）。Devin の「Free with ChatGPT」キャンペーン（$200 クレジット、2027-01-23 期限）の引き換えに伴う実験のための橋。
- 実験台: 公開済み・凍結中の OHM-Kitten（GitHub: medamap/ohm-kitten）。
- 位置づけ: MeOwVERsE レーン全体の再開ではない（pause-20261220-008 は維持）。本機能だけを実装する。

## 1. 原則

1. **正本は kk のまま**。Issue は橋渡し専用の鏡であり、kk 側の状態が常に優先する。Issue 側の変化が kk チケットの状態を自動で書き換えることはしない。
2. **受理・却下の判定は従来どおり kk 側で担当者が行う**。橋は「届いた」ことの検出と staging への反映までで、verdict／accept は自動化しない。
3. 認証情報は kk に持たせない。GitHub／GitLab へのアクセスは既存の CLI（`gh`／`glab`）のログイン状態に委ねる（既存 Vcs 部品の CliVcsAdapter と同じ方式。Program.cs に `--github-cli`／`--gitlab-cli` の全体オプションが既にある）。

## 2. 既存部品との関係（2026-12-24 実コードで確認）

- `src/KittenKitten/Vcs/` に Vcs 部品が既にある：チケットの作業ブランチと PR／MR のリンク（VcsLink）、操作ごとの boss 承認（VcsApproval）、動詞は `vcs branch|list|approve|push|create|status|merge`。これは「自前のワーカーの成果を PR／MR にする」ための部品で、今回の橋（外部エージェントへ Issue で仕事を渡す）とは向きが逆。土台（CLI アダプタ、ホスト種別 Github／Gitlab）は再利用する。
- 未起票キューにあった **EXTREF-1**（チケットへ外部 Issue 参照を複数貼り、番号から検索できるようにする。2026-12-06 に CSC
...[truncated 5124 chars]
## 訂正（2026-12-24、MCT-0076 の実地確認で判明）

Devin の起動方法について、本設計の想定（割り当てまたはメンションで Devin が反応する）は GitHub では成り立たない。Devin 公式ドキュメント（docs.devin.ai/integrations/gh）の明記と、OHM-Kitten の使い捨て Issue での3ラウンドの実測（消費 $0、無反応）が一致した：

- 組み込みの起動は「オープンな PR へのコメント先頭の `/devin`」のみ。**Issue へのコメントは無視される**。
- GitHub App は Issue の assignee になれないため、「Issue を Devin に割り当てる」付け方も GitHub には存在しない（Linear／Jira にはある）。
- GitHub Issue から Devin を始める正規の手順は、app.devin.ai で**リポジトリごとに Automation を作る**こと（トリガー = Issue／Issue コメントのイベント、条件 = ラベルまたは `/devin` で始まるコメント）。

したがって橋の運用は「`kk issue publish` で発行 →（対象リポジトリに Automation が設定済みなら）`/devin` コメントで起動」となる。Automation の作成は Devin アカウント側の操作で、リポジトリごとに1回だけ要る。実地確認の記録は `docs/instructions/ISSUE-BRIDGE-2_field-check.md`。
