# TOWER-3-CS 作業報告 (MCT-0023) — 監査者補完

本報告は、ワーカーセッションが2回とも検証工程の直前で終了したため、残工程（適合・並列性・全スイート）を監査者（堂島）が実施し、報告を補完したものである。実装本体はワーカーセッションの成果であり、測定値はすべて監査者の再実行による。

## 1. 結論

| 項目 | 結果 |
|---|---|
| C# タワーへの TOWER-3-PHP 写し（`src/Tower/`） | 完了。適合 **80/80**（監査者が新規 DB で再実行） |
| フィクスチャ自己検査 | 240/240 |
| 全スイート | Domain 721/721、Contract 502/502、E2E 411/411（計 1,634、回帰なし） |
| フィクスチャ・PHP・kk | 無変更（フィクスチャは 1.3.0 のまま使用） |

## 2. 実装内容（PHP 側ギャップ5項目への対応）

1. **lease-extend 新設**: `Application/Leases/` にユースケース、Controller に `HandleLeaseExtend`、Route／Bootstrap 配線。形は conformance.md §7.3 の決定どおり（epoch は動かさない、拒否コード4種、HTTP 409）。
2. **原子的な claim**: 台帳リポジトリに `ClaimOldestCandidate` を追加し、候補読み→epoch 採番→claim 追記→リース付与→チケット epoch 記録を1トランザクション化。即時ロックは `BeginTransaction(deferred: false)`（`BEGIN IMMEDIATE` 相当。前セッションが到達した ground truth を差分指示で引き継いだ）。
3. **短絡の宛先・スコープ判定と複数リース走査**: `ActiveLeasesOf` 等を追加し、DequeueService の短絡が要求の宛先とスコープに合うリースでのみ効くようにした。
4. **フェンシングの全面適用**: epoch を持つ操作すべて（PushService は元々汎用だったことを確認、lease-extend 側へも適用）。
5. **期限切れフック**: 保持中のリース全件を期限切れにする意味へ PHP と一致させた。

名前空間の衝突（Application.Lease と Domain.Scope.Lease）で一度ビルドが落ち、Application 側を `Leases` へ改名して解消した経緯がドライブログに残っている。

## 3. 並列性の監査者実測

- kk クライアントで queue-item を8件 push（受理）したあと、16本の並列 Dequeue を HTTP で同時発射: **16応答すべて正常、相異なる claim は1件だけ、項目も1件だけ**（多重 claim・ロックエラーなし）。
- 補足: ロール宛の Dequeue はプール actor（`actor:worker:mc`）として claim される設計のため、異なるトークンでも同一 actor の短絡が効く。異なる claim 主体同士の競合は、適合フィクスチャのリースケース群（期限切れ後の再 claim と epoch 前進を含む）が本タワーで全件通過することで担保されている。

## 4. 経緯の透明性メモ

- セッション1（ses_d89421ea…、tools=47）: ギャップ分析を完了し、`BeginTransaction(bool deferred)` の発見まで到達。リポジトリ外（NuGet キャッシュ内 DLL）の調査が権限拒否され、変更ゼロで終了。
- セッション2（ses_d8926cd2…、tools=59）: 差分指示（ground truth の埋め込み＋リポジトリ外調査の禁止つき）で再駆動し、実装とビルド成功まで到達。しかし `BeginTransaction(false)` の実証に /tmp の使い捨てプロジェクトを作ろうとして再び権限拒否で終了。報告ファイルは無かった。
- 残工程（適合 80/80、self-test、全スイート、並列性の実測、本報告）は監査者が実施・作成した。実装コードへの監査者の変更はない。
- 教訓: 「検証のための使い捨てコードをリポジトリ外に作る」動きが MiniMax の癖として再現した。以後の指示書には、検証コードはリポジトリ内の tools/ かテストに置くことを明記する。
