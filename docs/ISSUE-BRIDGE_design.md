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
## 4. 橋状態の対応表

`kk issue sync` が staging（`MewMew/Staging/<ticket>/issue-sync.json`）に書く橋状態は、ホスト側の状態を次の表で決める。判定は**上から順に**評価し、最初に該当した行が勝つ。

| 順 | 条件 | 橋状態 | 意味 |
|---|---|---|---|
| 1 | Issue に紐づく PR／MR のうち **マージ済み（merged）** がある | `delivered` | 仕事はホストに届いた。**Issue の open／closed より先に判定する**（後から Issue が閉じられても、届いたことは届いた）。 |
| 2 | Issue が **closed** | `detached` | 橋の行き先がなくなった。 |
| 3 | Issue が open で、**マージされずに close された PR／MR** がある | `returned` | 差し戻された。手を入れる必要がある。 |
| 4 | Issue が open で **ドラフトでない open の PR／MR** がある | `in-review` | 仕事はできあがって、レビューを待っている。 |
| 5 | Issue が open で **ドラフト（draft）の PR／MR** がある | `working` | 仕事は進行中。ドラフトは書きかけで、まだレビューを請う段階にない。 |
| 6 | Issue が open で **PR／MR なし** | `published` | 公開済みだが、まだ何も動いていない。 |

PR／MR が複数あるときは、PR／MR 同士では `merged` > `closed`（マージでない）> `draft` > `open` の順に強い方が勝つ（上の行の判定順どおり）。

### 4.1 対応の注意点

- 4 行目（`in-review`）と 5 行目（`working`）を取り違えないこと。**ドラフトは `working`（進行中）、ドラフトでない open は `in-review`（レビュー待ち）** である。両者は表の意味が逆であってはならない。
- 1 行目（マージ済み → `delivered`）は 2 行目（Issue が closed → `detached`）より**先**に判定する。届いた仕事は、Issue が後で閉じられても `delivered` である。
- `unpublished` は本表の外の別扱いである。チケットに `bridge_issue` 参照がないとき（`kk issue publish` による発行がまだないとき）は `unpublished` となり、ホストには問い合わせない。
- この表は `src/KittenKitten/Vcs/Domain/IssueSync.cs` の `IssueBridgeStateRule.Decide` にそのまま実装され、`tests/MeOwVERsE.Tests.Domain/IssueSyncTests.cs`・`tests/MeOwVERsE.Tests.Contract/IssueSyncContractTests.cs`・`tests/MeOwVERsE.Tests.E2E/IssueSyncCliTests.cs` で検査される。

## 訂正（2026-12-24、MCT-0076 の実地確認で判明）

Devin の起動方法について、本設計の想定（割り当てまたはメンションで Devin が反応する）は GitHub では成り立たない。Devin 公式ドキュメント（docs.devin.ai/integrations/gh）の明記と、OHM-Kitten の使い捨て Issue での3ラウンドの実測（消費 $0、無反応）が一致した：

- 組み込みの起動は「オープンな PR へのコメント先頭の `/devin`」のみ。**Issue へのコメントは無視される**。
- GitHub App は Issue の assignee になれないため、「Issue を Devin に割り当てる」付け方も GitHub には存在しない（Linear／Jira にはある）。
- GitHub Issue から Devin を始める正規の手順は、app.devin.ai で**リポジトリごとに Automation を作る**こと（トリガー = Issue／Issue コメントのイベント、条件 = ラベルまたは `/devin` で始まるコメント）。

したがって橋の運用は「`kk issue publish` で発行 →（対象リポジトリに Automation が設定済みなら）`/devin` コメントで起動」となる。Automation の作成は Devin アカウント側の操作で、リポジトリごとに1回だけ要る。実地確認の記録は `docs/instructions/ISSUE-BRIDGE-2_field-check.md`。
