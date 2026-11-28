# MeOwVERsE ガイド

MeOwVERsE を「使う」ための案内です。設計の正本（MV1〜MV9）は [ドキュメント索引](../README.md) に、日常の運用判断と復旧の手順は [運用手順](../operations.md) にあります。このガイドは、全体像と役割の理解、および最初の1チケットを通すまでの実践を扱います。

## 目次

| ページ | 内容 |
|---|---|
| [概要と本質](overview.md) | MeOwVERsE が何で、なぜこういう形なのか |
| [構成](architecture.md) | KittenKitten／Nyajesty／MewMew／MotherCat の関係 |
| [KittenKitten](kittenkitten.md) | チケット・実行・監査を管理する本体（CLI `kk`） |
| [MotherCat](mothercat.md) | 指示書と運用文面を決定論的に生成する補助系（設計済み・実装予定） |
| [MewMew](mewmew.md) | プロジェクトの管理データの置き場と、成果物アーカイブ ZipDeKure |
| [Meow（鳴き声）](meow.md) | 実行中ワーカーの生存と停滞を知らせる信号（設計済み・実装予定） |
| [マイルストン管理](milestones.md) | 仕事を塊に分け、節目で締める |
| [チケット管理](tickets.md) | チケットの状態と、登録から受理までの流れ |
| [進捗ビューワー](progress-viewer.md) | snapshot-outbox を読む読み取り専用の進捗表示 |
| [役割（ロール）](roles.md) | boss／監査者／オペレーター／ワーカー／コーディングエージェント |
| [クイックインストール](quick-install.md) | Releases のバイナリで最短導入 |
| [ハウトゥユーズ](how-to-use.md) | 最初の1チケットを実際に通す手順 |

## 実装状況の凡例

各ページの冒頭に、その機能の実装状況を示します。

- **実装済み**: 現在のリリースで使えます。
- **設計済み・実装予定**: 設計は確定していますが、まだコマンドとしては存在しません。予定の説明と現行の代替手段（手作業や運用手順）を併記します。
