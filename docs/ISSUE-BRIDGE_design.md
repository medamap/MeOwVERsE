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