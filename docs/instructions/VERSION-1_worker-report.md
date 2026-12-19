# MCT-0053 作業報告: CLI 版表示を 1.1.3 へ更新

- チケット: MCT-0053
- 実施日: 2026-12-19
- 実施者: ワーカー
- 状態: **完了**（commit / push / merge は行っていない。~/.local/bin への再デプロイもしていない）

---

## 1. 指示書について

`docs/instructions/VERSION-1_instruction.md` はリポジトリ内に存在しなかった（`docs/instructions/` には TOWER-* の指示書のみ存在）。そのため、チケット指示消息に明記された要点（csproj の Version 1.1.3 化、Program.cs の InformationalVersion 読み取り化、E2E 期待値の更新、変更は3ファイル＋報告のみ）に厳密に従って実装した。

## 2. 変更したファイル（3ファイルのみ）

| ファイル | 変更 |
|---|---|
| `src/Cli/MeOwVERsE.Cli.csproj` | `<Version>0.1.0</Version>` → `<Version>1.1.3</Version>` |
| `src/Cli/Program.cs` | version 動詞のリテラル `"0.1.0"` を削除。アセンブリの `AssemblyInformationalVersionAttribute` を読み取り、`+` 以降を除去して出力する形に変更（`using System.Reflection;` を1行追加） |
| `tests/MeOwVERsE.Tests.E2E/ProjectDiscoveryTests.cs` | version 応答の期待値 `"0.1.0"` → `"1.1.3"` |

Program.cs の該当箇所（変更後）:

```csharp
if (remaining.SequenceEqual(new[] { "version" }))
{
    var informational = typeof(Program).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
    Emit(new { version = informational.Split('+')[0] });
    return 0;
}
```

`git status` 上の変更は上記3ファイルのみ。他のファイルへの変更は不要であった（未決事項なし）。

## 3. 受け入れ条件の実行結果

### 3.1 ビルド

```
dotnet build src/Cli/MeOwVERsE.Cli.csproj -c Release
ビルドに成功しました。   0 個の警告   0 エラー
```

**成功**。

### 3.2 version の実行出力

ビルド済み CLI（`src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll`）に対して実際に実行:

```
dotnet src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll version --json
{"version":"1.1.3"}

dotnet src/Cli/bin/Release/net10.0/MeOwVERsE.Cli.dll version
{
  "version": "1.1.3"
}
```

`--json` 形式の出力が要件どおり `{"version":"1.1.3"}`。**確認**。

### 3.3 "0.1.0" の残存チェック

`src/Cli` と `tests`（obj/bin を除く）全体で `0.1.0` を検索した結果: **0件**（変更前Program.cs・csproj・E2Eテストの計3箇所がすべて消滅）。**確認**。

### 3.4 C# スイート3種（dotnet test）

| スイート | 合格 | 失敗 | スキップ | 合計 | 結果 |
|---|---|---|---|---|---|
| `tests/MeOwVERsE.Tests.Domain` | 721 | 0 | 0 | 721 | **合格** |
| `tests/MeOwVERsE.Tests.Contract` | 502 | 0 | 0 | 502 | **合格** |
| `tests/MeOwVERsE.Tests.E2E` | 411 | 0 | 0 | 411 | **合格** |

計 1634 件すべて合格、失敗 0。**確認**。

## 4. 制約の遵守

- commit / push / merge: していない（`git status` は未コミットの変更3ファイルのみ）。
- ~/.local/bin への再デプロイ: していない。
- リポジトリ外のパスへの書き込み: していない。

以上。