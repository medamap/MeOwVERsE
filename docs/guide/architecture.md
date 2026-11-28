# 構成

MeOwVERsE は4つの要素から構成されます。責任範囲を混ぜないことが設計の要で、各要素は自分の領域だけを持ちます。

```
        人間 (boss)
           │ 判断・受理
        監査者 (auditor) ─── 最終監査・判定
           │ 指示書・裁定
        オペレーター (operator) ─── 実行管理・一次確認
           │ spawn / resume
        ワーカー (worker) ─── コーディングエージェントの実行
           │
   ┌───────┴────────────────────────────────┐
   │ KittenKitten (kk)                      │  チケット・実行・監査の本体
   │   ├─ MewMew (管理データ)               │  指示書・報告・文脈・staging
   │   │    └─ ZipDeKure (アーカイブ)       │  成果物の保全・復元
   │   └─ Nyajesty                          │  localhost 運用 Web UI
   │ MotherCat (mc)                         │  指示書・運用文面の生成（予定）
   └────────────────────────────────────────┘
```

## KittenKitten（kk）

チケット管理、実行セッションの監督、検証と判定の記録を行う本体です。プロジェクトごとに SQLite の DB（project.db）を持ち、状態遷移は定義された遷移表に従います。勝手な状態変更はできず、不確定な実行は明示的な復旧操作（reconcile／resolve）でだけ閉じられます。詳しくは [KittenKitten](kittenkitten.md)。

## Nyajesty

localhost 専用の運用 Web UI です。ボード（チケット一覧と状態）、相談パネル、handoff、Doctor（診断）を提供します。書き込みの正本はあくまで kk の DB で、Nyajesty はその操作と表示の窓口です。

## MewMew と ZipDeKure

MewMew は、プロジェクトの管理データ（指示書、レポート、文脈ファイル、staging）の置き場の総称です。実データベースそのものを指して「ミャーミャー」と呼ぶこともあります。ZipDeKure は MewMew のアーカイブ部品で、成果物を manifest とハッシュ付きで保全し、原バイトで復元できるようにします。詳しくは [MewMew](mewmew.md)。

## MotherCat（mc）

監査者からオペレーターへの橋渡しをする補助系です。指示書とオペレーター用の運用文面を、決定論的なテンプレート合成で生成します（同じ入力からは同じバイト列が出ます）。設計済み・実装予定です。詳しくは [MotherCat](mothercat.md)。

## データの置き場

| 置き場 | 内容 |
|---|---|
| `<project-root>/<datastore>/project.db` | そのプロジェクトのチケット・実行・判定の正本 |
| `<project-root>/MewMew/` | 指示書・レポート・文脈・staging |
| `~/.local/share/meowverse/installation.db` | インストール登録簿（プロジェクトの所在） |
| `~/.local/lib/meowverse/` | インストールされた配布物（kk 本体・Host・SkillPack） |

対象 DB の解決順序や登録簿の扱いは、ルート README の「導入」に正本があります。
