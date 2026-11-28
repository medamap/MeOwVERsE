# チケット管理

**実装状況: 実装済み**

チケットは MeOwVERsE の仕事の最小単位です。1チケットには、目的を持った指示書が1つ対応し、実行と監査の記録が全てこの単位で残ります。

## 状態の流れ

典型的な流れは次のとおりです。状態遷移は定義された表に従い、表に無い遷移は明示的に失敗します。

```
new（登録）
  → ready（着手可能にされた）
  → in_progress（ワーカーが実行中）
  → processed（ワーカーが報告を提出）
  → in_review（一次確認・監査中）
  → accepted（監査合格＋人間の受理）

分岐: on_hold（一時停止）／cancelled（中止）／interrupted（実行が不確定になり中断）
```

- **監査の accept と人間の受理は別操作**です。監査者が合格を出しても、boss（人間）が `kk accept` するまでチケットは確定しません。
- reject（差し戻し）の場合は、直した指示を判定に添えて、次の spawn／resume へ届けます。ワーカーは「何が駄目だったか」を推測する必要がありません。
- force（強制遷移）は例外操作で、権限の付与（force-grant）と理由の記録を伴います。通常の流れの代わりには使いません。

## チケットに紐づくもの

- 指示書（MewMew の Instructions への参照）
- 実行セッションと試行（attempt）の履歴
- レポートと claims（成果物の主張とハッシュ）
- 判定（verdict）の署名と、受理の記録
- 関連チケット（relation）

## 主なコマンド

| 操作 | コマンド |
|---|---|
| 登録 | `kk register`（一括は `register-batch`） |
| 一覧・表示 | `kk list` / `kk show <ticket>` |
| 着手可能化 | `kk ready <ticket>` |
| 実行 | `kk spawn <ticket>` / `kk resume <ticket>` |
| 報告 | `kk report <ticket> --file <report> --claims <claims.json>` |
| 一次確認 | `kk review <ticket>` |
| 判定 | スキルパックの `submit_verdict`（auditor） |
| 受理 | `kk accept <ticket>`（boss） |
| 停止・再開・中止 | `kk hold` / `kk unhold` / `kk cancel` |

実行が不確定になった場合の復旧（reconcile／resolve）は [運用手順](../operations.md) の「起動所有とクラッシュ後の明示復旧」を参照してください。
