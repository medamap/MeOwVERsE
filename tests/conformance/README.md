# TOWER 適合テスト（フィクスチャとハーネス）

オンライン MeOwVERsE（タワー）の適合フィクスチャと、その実行器。

- 仕様: [docs/tower/TOWER_spec.md](../../../docs/tower/TOWER_spec.md)（基本仕様 v1.0）と [docs/tower/TOWER_domain_design.md](../../../docs/tower/TOWER_domain_design.md)（ドメイン設計 companion）
- 運用規則: [docs/tower/conformance.md](../../../docs/tower/conformance.md)
- 指示書: [docs/instructions/TOWER-0_instruction.md](../../../docs/instructions/TOWER-0_instruction.md)

## 置き場

```
tests/conformance/
  v1/                                  フィクスチャセット（版つき、JSON）
    manifest.json                      セットの版と各ファイルの sha256
    entries.canonical.json             エントリ正規形のサンプル
    push.golden.json                   Push の要求・応答
    pull.golden.json                   Pull の要求・応答
    queue.golden.json                  Queue の要求・応答
    dequeue.golden.json                Dequeue の要求・応答
    lease.golden.json                  リースの要求・応答
    rules.cases.json                   規則ケース集
    front.golden.json                  フロントのルーティング・公開射影・認証
    front.levels.golden.json           フロントの開示レベル（vitals・率・一覧・全文）
  ConformanceHarness/                  実行器（C# / .NET 10）
```

## 実行

```sh
# フィクスチャの自己検査。タワー不要。
dotnet run --project tests/conformance/ConformanceHarness -- --self-test

# ハーネス自体の検証。参照タワーに落ちた誤りを見分けられることの確認。
dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness

# 対象実装に対する適合実行。
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:5080 --token "$TOKEN" \
  --scope-token emulator="$TOKEN_EMULATOR" \
  --scope-token sound="$TOKEN_SOUND" \
  --report artifacts/conformance.json --verbose
```

終了コード: 0 = 全ケース通過、1 = 失敗あり、2 = 実行環境の問題。

同じハーネスを PHP 実装にも使う。変わるのは `--base-url` とトークンだけである。

## 変更の作法

**フィクスチャの変更は仕様変更である。** 手順と版規則は [docs/tower/conformance.md](../../../docs/tower/conformance.md) 第5章にある。中心は三つ。

1. 仕様を直してからフィクスチャを直す（逆順にしない）。
2. セットの版を上げる（変更の性質で PATCH / MINOR / MAJOR を選ぶ）。
3. `manifest.json` の sha256 を再計算する。

## 層構造

オニオン層で分ける（[DDD オニオン設計方針](../../../docs/MeOwVERsE_DDDオニオン設計方針.md)）。

| 層 | 場所 | 責務 |
|---|---|---|
| Domain | `Domain/` | 正規形と sha256、フィクスチャの型、アサーションの型 |
| Application | `Application/` | フィクスチャの読み込み、アサーションの評価、実行、自己検査 |
| Infrastructure | `Infrastructure/` | HTTP 送信、参照タワー |
| Presentation | `Presentation/` | CLI |
