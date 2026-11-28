# Administrator 手引き — 総目次

この巻は、MeOwVERsE で人間の boss と chief Muse が、目的、指示、監査、受理をどうつなぐかを学ぶ手引きです。Administrator は監査の席を表し、人間と AI の権限まで同一になる呼び名ではありません。初めて読む方は001章から、今日の監査を進める方は003章から読んでください。操作時は付録で必須項目と既定値を確認します。

実行管理は [Operator 巻](../Operator/000000_Operator_Index.md)、作業と報告は [Worker 巻](../Worker/000000_Worker_Index.md)、保全・復旧は [Maintenance 巻](../Maintenance/000000_Maintenance_Index.md) が担当する範囲です。各巻の索引から、それぞれの手順を参照できます。本巻は、どこまで確認し、何を人間が決め、次の役へ何を渡すかに重点を置きます。

2026年11月21日の本枝の CLI・運用資料・実装を基にしています。例の Actor、チケット、モデル、セッション、パスは実値へ置き換えます。boss の意思を AI の名乗りで代替せず、最終受理の委任経路も範囲と期限を確認して使います。

## 001章 MeOwVERsEとは

- [001000 全体像](001000_Administrator_MeOwVERsEとは_全体像.md) — システムの4つの名前と仕事の流れ、ディスク上の配置をつかみます。
- [001001 役割の階層](001001_Administrator_MeOwVERsEとは_役割の階層.md) — boss・監査者・実行管理者・作業担当と system Actor の責務を分けます。
- [001002 設計思想](001002_Administrator_MeOwVERsEとは_設計思想.md) — 忘却や障害に備え、決定性と監査可能性を記録に持たせる理由を学びます。

## 002章 プロジェクトのライフサイクル

- [002000 導入とウィザード](002000_Administrator_プロジェクトのライフサイクル_導入とウィザード.md) — 計画を作り、6段の承認を経て新規・既存リポジトリを導入します。
- [002001 マイルストーンと所感](002001_Administrator_プロジェクトのライフサイクル_マイルストーンと所感.md) — 開発単位と進捗所感、11状態の意味を読みます。
- [002002 節目とクローズ](002002_Administrator_プロジェクトのライフサイクル_節目とクローズ.md) — 提示する節目と記録のみの節目、close と初期化放棄の違いを確認します。

## 003章 監査の作法

- [003000 verdictとhandoffゲート](003000_Administrator_監査の作法_verdictとhandoffゲート.md) — 一次確認・最終監査・受理と handoff の読了・鮮度ゲートをたどります。
- [003001 実測主義](003001_Administrator_監査の作法_実測主義.md) — 報告を現物と再実測で確かめ、監査の証拠を残します。
- [003002 委任の設計と運用](003002_Administrator_監査の作法_委任の設計と運用.md) — boss の委任を範囲・操作・期限で設計し、取消と補償を扱います。
- [003003 force操作と権限の境界](003003_Administrator_監査の作法_force操作と権限の境界.md) — 理由付き修復、boss 専用操作、Actor の状態と手動確認を理解します。

## 004章 信頼と証跡

- [004000 MewMewと自動アーカイブ](004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md) — 4操作の自動収集、失敗時の再保全と機械的 memory rollup を学びます。
- [004001 TRUST-ANCHOR](004001_Administrator_信頼と証跡_TRUST-ANCHOR.md) — ローカルアンカーと Git projection の保証範囲を正確に読みます。
- [004002 doctorの読み方](004002_Administrator_信頼と証跡_doctorの読み方.md) — 診断コードを原因と影響に結び、修復を急ぐ前に調べます。

## 005章 可視化

- [005000 snapshotと進捗ビューアー](005000_Administrator_可視化_snapshotと進捗ビューアー.md) — 形式1・2のデータ、timeline、受理率と自己申告率の違いを理解します。
- [005001 outboxと自動反映](005001_Administrator_可視化_outboxと自動反映.md) — 初回出力、イベントによる更新、失敗時の再試行と watcher の境界を知ります。
- [005002 進捗windと言語の自動判定](005002_Administrator_可視化_進捗windと言語の自動判定.md) — 報告量と間隔、boss の作文からの言語判定と手動指定を調整します。

## 999章 Appendix

- [999000 監査者向けコマンド・オプション詳細](999000_Administrator_Appendix_監査者向けコマンド・オプション詳細.md) — 監査に使うコマンドの引数・既定値・用途・注意点を確認します。
- [999001 他の肩書きとの関連](999001_Administrator_Appendix_他の肩書きとの関連.md) — Operator・Worker・Maintenance へ渡すものと受け取る証拠を整理します。
- [999002 用語索引](999002_Administrator_Appendix_用語索引.md) — 用語の意味と解説先を探します。
- [999003 こぼれ話](999003_Administrator_Appendix_こぼれ話.md) — 100%表示、名前、quota のリセットを題材に実装上の教訓を読みます。
