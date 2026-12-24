# ISSUE-BRIDGE-1 worker report (MCT-0075)

Design: `docs/ISSUE-BRIDGE_design.md` §3-1／§5（リポジトリ内のファイルは §3 見出し以降が
`...[truncated 5124 chars]` で切れている。§3-1 の列構成は本チケットの指示書 §11・§13-§18 と
`docs/tower/TOWER_spec.md` §2.2 の「サービス種別・リポジトリ・番号・URL を登録値のまま保持」から
復元した。§5 は指示書の§18「同一 (service, repository, number, role) の二重登録は冪等」に
該当するため、そのとおり実装した。復元の根拠は本報告の「未決事項」1 に書いた）。

## 1. 変更ファイル一覧

### 実装（新規 2 ファイル）

| ファイル | 内容 |
|---|---|
| `src/KittenKitten/Vcs/Domain/ExternalRef.cs` | `ExternalRefRole`（BridgeIssue／Reference）、`ExternalRef` レコード、`ExternalRefKey`（同一性の識別子）、`ExternalRefTokens`（service／role の保存トークン）、`IExternalRefStore` |
| `src/KittenKitten/Vcs/Infrastructure/SqliteExternalRefStore.cs` | `external_refs` テーブルへの永続化。登録は冪等（同一 identity が既にあれば既存を返し変更しない）、`GetByTicket`、`FindTickets`（service・repository・number 検索）、`Find` |

### 実装（既存ファイルの変更 4 ファイル）

| ファイル | 内容 |
|---|---|
| `src/KittenKitten/Core/Infrastructure/SqliteTicketingDatabase.cs` | 移行段 v29 を `Migrations` の末尾に追記（追加型のみ。既存テーブル・列・データには触れない） |
| `src/KittenKitten/Core/Infrastructure/TrustAnchorStore.cs` | 受理する版の一覧（チェーン検証 128 行・live DB スナップショット 189 行）に 29 を追加。v28 までの検証は不変 |
| `src/KittenKitten/Vcs/Application/DependencyInjection.cs` | `IExternalRefStore` → `SqliteExternalRefStore` の DI 登録 |
| `src/Cli/Program.cs` | `ref` 動詞（`ref add`／`ref list`／`ref find`）、`kk show` への `external_refs` 配列、`ExternalRefView` ヘルパ、動詞許可リストへの `ref` 追加、ヘルプ段落 |

### テスト（新規 3 ファイル）

| ファイル | 内容 |
|---|---|
| `tests/MeOwVERsE.Tests.Contract/ExternalRefMigrationTests.cs` | 6 件。v28→v29 移行と旧チケットの可読性、新規 DB の v29 直行、列の制約、登録値のまま保持、同一 identity の一意性、ストア経由の登録と検索 |
| `tests/MeOwVERsE.Tests.Domain/ExternalRefTests.cs` | 7 件。トークンの往復、登録値の保持、冪等登録、role の違い、別の reference、番号での検索、URL と番号の非検査、identity の表記 |
| `tests/MeOwVERsE.Tests.E2E/ExternalRefCliTests.cs` | 6 件。ref add → list → find → show の往復、冪等、URL と番号の非検査、番号が複数のチケットを返す、不正入力の拒否、参照がチケットの状態を変えない |

### テスト（既存ファイルの変更 — スキーマ版の見込み更新のみ）

`tests/MeOwVERsE.Tests.Domain/{ArchiveTests,GuidanceTests,HandoffTests,JudgmentTests,
SqlitePersistenceTests,TrustAnchorV25Tests,VerificationTests}.cs`、
`tests/MeOwVERsE.Tests.Contract/{AntigravityMigrationTests,CorrectionMigrationTests,
ExecutionSupervisorTests,ManualDisposalTests,OpenCodeMigrationTests,ParticipantMigrationTests,
VerdictPromptMigrationTests,WorkerProcessPidTests}.cs`、
`tests/MeOwVERsE.Tests.E2E/SnapshotCliTests.cs`、
`tests/MeOwVERsE.Tests.Domain/LegacySessionSchema.cs`、
`tests/MeOwVERsE.Tests.Domain/MeOwVERsE.Tests.Domain.csproj`（Vcs プロジェクトの参照追加）。

内容: 見込スキーマ版 28 → 29、`Migrations` 配列長の 28 → 29、テーブル一覧への
`external_refs` 追加、復元チェーン先頭に `LegacySessionSchema.RestoreV28`
（`external_refs` を落とし `migration:0029` を消す）を追加。
`ExecutionSupervisorTests` の v18 へ巻き戻す2本のインライン SQL にも同じ取り消しを追加した。

## 2. 移行の内容（スキーマ v28 → v29）

追加型のみ。既存テーブル・列・行は一切変更していない（`DROP`／`ALTER`／`UPDATE` は無い）。

```sql
CREATE TABLE external_refs (
    ref_id TEXT PRIMARY KEY NOT NULL, ticket_id TEXT NOT NULL REFERENCES tickets(ticket_id),
    service TEXT NOT NULL CHECK(service IN ('github','gitlab')),
    repository TEXT NOT NULL, number INTEGER NOT NULL CHECK(number>0), url TEXT NOT NULL,
    role TEXT NOT NULL CHECK(role IN ('bridge_issue','reference')),
    registered_by TEXT NOT NULL, created_at TEXT NOT NULL);
CREATE INDEX external_refs_ticket ON external_refs(ticket_id);
CREATE UNIQUE INDEX external_refs_identity ON external_refs(ticket_id,service,repository,number,role);
CREATE INDEX external_refs_lookup ON external_refs(service,repository,number);
```

列の由来:

- `ref_id` — 代理キー（TEXT PK、他の表と同じ流儀）。
- `ticket_id` — `tickets(ticket_id)` への外部キー（`corrections` 等と同じ列レベル FK）。
- `service` — `github`／`gitlab`。`VcsHost`（既存の Vcs 部品のホスト種別）を再利用した。
- `repository` — `owner/name`。指示書の `--repo` に対応。
- `number` — Issue 番号。1 以上。
- `url` — 登録値のまま。URL と番号の不整合は検査しない（指示書 §18）。
- `role` — `bridge_issue`／`reference`。
- `registered_by` — 登録した actor。
- `created_at` — UTC ISO-8601（既存の `Utc()` 書式）。

同一性は `(ticket_id, service, repository, number, role)`。指示書 §18 の
「同一 (service, repository, number, role) の二重登録は冪等（既存を返す）」に対し、
unique 索引をこの組で張った。別チケットの同じ Issue は別参照として登録できる。

## 3. CLI

| 動詞 | 形 | 出力 |
|---|---|---|
| `kk ref add` | `<ticket> --service github\|gitlab --repo <owner/name> --number <n> --url <url> --role bridge_issue\|reference` | 登録した参照 1 件（冪等時は既存） |
| `kk ref list` | `<ticket>` | 参照の配列（登録順） |
| `kk ref find` | `--service <s> --repo <r> --number <n>` | 該当チケットの配列。各要素は `{ticket: <ticket view>, references: [...]}` |
| `kk show <ticket>` | — | 出力に `external_refs` 配列を追加 |

- `--actor` は全体必須（既存の `Program.cs` の仕組み）。登録済みで非 system の actor が要る
  （`TicketCommandService.RequireActor`）。
- 出力は既存動詞と同じ JSON 形式（`Emit` と同じ `JsonSerializerOptions`、snake_case）。
- `ref find` の要素形は `participant show`（`{participant = ..., actors = [...]}`）と同じ
  「主オブジェクト + 付随情報」の流儀に寄せた。ticket view（`TicketView`）を埋め込んだので
  既存の ticket 系動詞とも整合する。
- 参照はチケットの状態を一切変えない（設計 §1-1「正本は kk のまま」）。

## 4. テスト結果（件数内訳）

| スイート | 着手前 | 着手後 | 差 |
|---|---|---|---|
| `MeOwVERsE.Tests.Domain` | 722/722 | **729/729** | +7（`ExternalRefTests`） |
| `MeOwVERsE.Tests.Contract` | 505/505 | **511/511** | +6（`ExternalRefMigrationTests`） |
| `MeOwVERsE.Tests.E2E` | 419/419 | **425/425** | +6（`ExternalRefCliTests`） |
| 適合 `--self-test` | 515/515 | **515/515** | 不変 |

全スイート全緑。`dotnet build MeOwVERsE.sln -c Release` も警告 0・エラー 0。

実測: 一時 DB で v28 の DB を開き v29 へ移行し、既存チケットが無事に読める（移行テスト 1・2）。
ref add → list → find → show の往復も一時 DB で通る（E2E テスト 1）。加えて、
実 CLI コマンド（`dotnet run --project src/Cli`）でも同じ往復と冪等（2回目の `ref add` が
同じ `ref_id` を返す）、github／gitlab の別、番号検索が複数チケットを返すことを目視確認した。

## 5. 保守者へ伝えること

- **スキーマを上げる実装が develop に入る時点で CSCP へ連絡する家の規則**（指示書 §24）。
  本チケットは v28 → v29 の追加型移行を含む。連絡そのものは監査者が行う。
- 旧 DB は開いた時点で自動移行する。既存テーブル・列・データは変更していない。
- `external_refs` は trust anchor の署名対象表ではない（v28 の `corrections` と同じ扱い）。
  `TrustAnchorStore` の受理版一覧に 29 を追加しただけで、署名表の定義は変えていない。

## 6. 未決事項

1. **設計 §3-1 の列構成は復元の導出である。** `docs/ISSUE-BRIDGE_design.md` はリポジトリ内の
   ファイル自体は 1970 バイトで、§3 見出し以降が `...[truncated 5124 chars]` という
   文字列として切り落とされている（git の HEAD 版も同じ）。指示書 §11 が指す「設計 §3-1 の
   列構成」を直接読めなかったため、指示書 §13-§18 の CLI 契約と
   `docs/tower/TOWER_spec.md` §2.2 の記述（サービス種別・リポジトリ・番号・URL を登録値の
   まま保持）から列を復元した。復元した列集合は上記 §2 の SQL に全文を出した。
   監査者が設計正本と照合し、列の過不足があれば是正を要請されたい。
   特に `registered_by`／`created_at`（監査用の列）は推含量だが、他の台帳表
   （`corrections` 等）と同じ流儀なので置いた。
2. **`ref add` の `--role` を必須にした。** 指示書 §14 の命令行は `--role bridge_issue|reference`
   と他の必須オプションと同じ並びで書かれており、既定値の記載が無いため必須とした。
   運用上 `reference` を既定にしたい場合は `--role` に既定値を与えるだけの変更で足りる。
3. **`ref find` は要素を複数返す。** 番号は Issue 番号なので、原理的に複数チケットが同じ
   Issue を参照しうる。指示書 §16 の「該当チケットを返す」をそのまま採ると複数要素の
   配列になり、「1 件だけ」を意図していたなら指示の追記が必要。
4. **`repository` の正規化はしていない。** 登録値のまま保持する（TOWER_spec §2.2 の
   「登録値のまま保持」に合わせる）。そのため `medamap/ohm-kitten` と `Medamap/OHM-Kitten` は
   別の参照として扱われ、`ref find` の検索も完全一致になる。GitHub のリポジトリ名は大文字小文字
   を区別しないので、正規化（大小文字の折り返しなど）を将来入れるなら CLI 層にも入れるのが
   よい。`CliVcsAdapter.NormalizeRepositoryUrl` に既存の正規化があるが、これは URL 用の
   ものが混ざるので本次では使わなかった。
5. **`number` の下限。** `CHECK(number>0)` を付けた。Issue 番号 0 は存在しないので妥当と思うが、
   設計正本に制約の記載があればそちらに従う。
6. **`external_refs` と tower の kind。** `docs/tower/TOWER_spec.md` §2.2 は「外部参照」を
   独立 kind として同期する想定だが、§2.2 自身が「外部参照の確定した形式は EXTREF-1 の
   設計に依存する」と記し、形式は未決。本次は kk 側の基盤のみ（NEXT BRIDGE-2／3 が使う）。
   タワー側の kind 化は本チケットの範囲外。

## 7. 範囲外（指示書どおり）

- Issue の発行（BRIDGE-2）・状態取得（BRIDGE-3）。`gh`／`glab` は本チケットでは一切呼ばない
  （CLI の VCS アダプタは既存のまま、`--github-cli`／`--gitlab-cli` の全体オプションも据え置き）。
- GROUP-1 は対象外。
