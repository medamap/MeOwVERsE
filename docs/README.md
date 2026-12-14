# ドキュメント索引

導入と最小の使い方は [ルート README](../README.md)、日常の判断と復旧は [運用手順](operations.md)、配布担当の作業は [ミラー開設・初回リリース](releasing.md) を参照する。運用手順は実装で確定した事実を記載し、設計の意味を変更しない。

## ガイド（使う側の案内）

- [MeOwVERsE ガイド](guide/README.md): 概要と本質、構成、KittenKitten／MotherCat／MewMew／Meow、マイルストン管理、チケット管理、進捗ビューワー、役割、クイックインストール、ハウトゥユーズ

## 運用・導入

- [スキルパック v1](../distribution/skill-pack-v1/README.md): 空環境の bootstrap、JSON アダプター、CLI の呼び方
- [プロジェクト初期化](../distribution/skill-pack-v1/skills/meowverse-initialize/references/start.md): plan.json、6段の提示・承認・再開
- [監査者の手順](../distribution/skill-pack-v1/skills/meowverse-auditor/SKILL.md): 文脈、判定、handoff、第二監査者への証拠の受け渡し
- [オペレータの手順](../distribution/skill-pack-v1/skills/meowverse-operator/SKILL.md): 指示、実行、差し戻し、claims と報告
- [開始プロンプト](../distribution/skill-pack-v1/prompts.md)
- [インストール](../INSTALL.md): Releases からの最短導入手順
- [現行 CLI 一覧](../README.md#コマンド一覧): 現行スキーマ 27 の操作入口
- [アーカイブと文書の復元](operations.md#アーカイブと文書の保全復元)、[信頼アンカー](operations.md#ローカル信頼アンカー第1段)、[実行復旧](operations.md#起動所有とクラッシュ後の明示復旧)、[ContextFiles GC](operations.md#contextfiles-世代の明示-gc)
- [Mac 実地確認チェックリスト](MeOwVERsE_KKT-0102_Mac実地確認チェックリスト.md)

## 設計正本

| 文書 | 内容 |
|---|---|
| [MV1](MeOwVERsE_MV1_概要.md) | 概要 |
| [MV2](MeOwVERsE_MV2_要求定義.md) | 要求 |
| [MV3](MeOwVERsE_MV3_要件定義.md) | 要件・運用原則 |
| [MV4](MeOwVERsE_MV4_データ設計.md) | データと記録 |
| [MV5](MeOwVERsE_MV5_プロトコル設計.md) | サービス API とメッセージ |
| [MV6](MeOwVERsE_MV6_Nyajesty機能定義.md) | Nyajesty |
| [MV7](MeOwVERsE_MV7_KittenKitten機能定義.md) | KittenKitten |
| [MV8](MeOwVERsE_MV8_テスト仕様.md) | 検証 |
| [MV9](MeOwVERsE_MV9_実装計画.md) | 実装計画と参照規律 |
| [DDD オニオン設計方針](MeOwVERsE_DDDオニオン設計方針.md) | 責任・層の境界 |
| [ユビキタス言語辞書](MeOwVERsE_ユビキタス言語辞書.md) | 用語 |
| [設計マイルストン定義](MeOwVERsE_設計マイルストン定義.md) | 設計工程 |

## TOWER（オンライン MeOwVERsE）

| 文書 | 内容 |
|---|---|
| [基本仕様 v1.0](tower/TOWER_spec.md) | オンライン MeOwVERsE の仕様（push／pull／queue／dequeue、認証、可視性、ドメイン分割） |
| [ドメイン設計 companion](tower/TOWER_domain_design.md) | ドメイン分割・URL 構造・subclone・境界エントリ |
| [適合テストの運用規則](tower/conformance.md) | フィクスチャの版管理、実行手順、二重実装の運用 |
| [適合フィクスチャとハーネス](../tests/conformance/README.md) | フィクスチャ置き場と実行器 |
