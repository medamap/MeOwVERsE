# Operator 手引き — 総目次

この巻は、監査者の指示を worker の実行へつなぐ Operator（オペレーター、実行管理者）の手引きです。人間でも AI でも、対象と条件を確認し、担当を投入して進捗を見守り、証拠を監査へ戻す役割を学べます。初めての方は001章から、今日の投入は002章から、操作の前提と既定値は付録から読んでください。

目的・承認・最終監査は [Administrator 巻](../Administrator/000000_Administrator_Index.md)、作業と報告は [Worker 巻](../Worker/000000_Worker_Index.md)、保全・復旧は [Maintenance 巻](../Maintenance/000000_Maintenance_Index.md)へつながります。Administrator は既存、Worker と Maintenance は予定配置です。

2026年11月21日の本枝の CLI・実装・運用資料に基づきます。例の ID、パス、本文、モデル、session は実値へ置き換えます。共通の DB／workspace／MewMew 指定は [コマンド付録](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md)で確認してください。Operator の一次確認は最終監査・最終受理とは別で、merge/push は通常手順に含めません。

## 001章 オペレーターの役割

- [001000 立ち位置](001000_Operator_オペレーターの役割_立ち位置.md) — 監査者と worker の間で、実行管理が決めることと戻す判断を分けます。
- [001001 セッション規律](001001_Operator_オペレーターの役割_セッション規律.md) — 作業単位、外部会話と試行の ID、利用枠が尽きる前の報告を確認します。

## 002章 チケットの回し方

- [002000 spawnとワーカー投入](002000_Operator_チケットの回し方_spawnとワーカー投入.md) — 指示と依存をそろえ、担当・モデル・sandbox を確かめて起動します。
- [002001 進捗報告の作法](002001_Operator_チケットの回し方_進捗報告の作法.md) — calm／breeze／gout の報告と、snapshot・outbox への反映をたどります。
- [002002 resumeと中断の扱い](002002_Operator_チケットの回し方_resumeと中断の扱い.md) — 同じ会話の再開、bridge、停止要求と不確定実行の境界を学びます。
- [002003 レポートと引き継ぎ](002003_Operator_チケットの回し方_レポートと引き継ぎ.md) — 証拠付き報告を一次確認し、最終監査へ handoff を渡します。

## 003章 ワーカー管理

- [003000 actor登録とprobe](003000_Operator_ワーカー管理_actor登録とprobe.md) — 担当の登録、Disabled から Active への確認と probe の限界を読みます。
- [003001 APIワーカー](003001_Operator_ワーカー管理_APIワーカー.md) — 接続先と秘密の参照、会話保存、API worker の実行範囲を知ります。
- [003002 エラー時の読み方](003002_Operator_ワーカー管理_エラー時の読み方.md) — 統一 DTO を読み、入力修正で済む失敗と相談すべき障害を分けます。

## 999章 Appendix

- [999000 オペレーター向けコマンド・オプション詳細](999000_Operator_Appendix_オペレーター向けコマンド・オプション詳細.md) — 実 CLI の引数・必須条件・既定値・用途・相互作用を確認します。
- [999001 他の肩書きとの関連](999001_Operator_Appendix_他の肩書きとの関連.md) — Administrator・Worker・Maintenance と受け渡すものを整理します。
- [999002 用語索引](999002_Operator_Appendix_用語索引.md) — 用語の一行説明と解説先を探します。
- [999003 こぼれ話](999003_Operator_Appendix_こぼれ話.md) — 出所不明のバイナリ、15分の一括処理、マージの境界から学びます。
