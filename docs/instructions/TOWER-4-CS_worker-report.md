# TOWER-4-CS 作業報告 (MCT-0025)

対象指示書: `docs/instructions/TOWER-4-CS_instruction.md`
対象ブランチ: `ticket/MCT-0025`（**コミット・push・merge はしていない**）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| 実装 | `src/Tower/` に追加・変更。C# タワーに PHP タワー（TOWER-4-PHP）と**同じ形の**フロントを実装した |
| 適合ハーネス（C# タワー・全新 DB） | **102/102 通過、0 失敗** |
| フィクスチャ自己検査（`--self-test`） | **290/290 通過、0 失敗** |
| ハーネス検証（`--verify-harness`） | **13 種すべての注入欠陥を検出**（既存 11 種 + `front` / `routing`） |
| 既存スイート | **Domain 721/721・Contract 502/502・E2E 411/411**（すべて緑） |
| PHP タワーとの突き合わせ | **フロントの応答がバイト単位で一致**（JSON・HTML・ヘッダ・却下応答） |
| セキュリティ条件の実演 | 未認証ビューに非公開品が出ないことを具体性の各段階で実演。**actor トークンでは全量ビューが開かない**ことを両方向で実演 |
| PHP 実装・kk クライアント・フィクスチャ・仕様書 | **未変更**（`git status --porcelain` で確認） |
| PHP からの意味論の逸脱 | **なし**（§8 に突き合わせの結果を示す） |

---

## 2. 指示書の項目ごとの実装

指示書「What the PHP round built」の 1〜6 項目を、PHP と同じ形（同じクラス名・同じ責務分割・同じ応答の形）で移植した。

### 2.1 Scope 1 — ルーティング

| ファイル | 責務 |
|---|---|
| `src/Tower/Presentation/FrontRoute.cs` | URL の**形**を読む。`/{name}.mewmew/…` のリポジトリ名と、その下のセグメント列を返す。規則を持たない。 |
| `src/Tower/Domain/Front/FrontResolver.cs` | **貪欲解決アルゴリズム**（ドメイン設計 3.2）。子ドメインの slug なら降りる／一致せず**最後のセグメント**でマイルストーンの slug ならマイルストーンとして解決／どちらでもなければ null（＝404）。**マイルストーンの後にセグメントが続くパスは 404**。 |
| `src/Tower/Domain/Front/FrontTarget.cs` | 解決の結果（リポジトリ／ドメイン／マイルストーンの 3 種）。domain_id・slug path・マイルストーン slug を持つ。 |

`api` は予約語として `FrontResolver.ApiSegment` に置き、リゾルバが `null`（=フロントの外）を返す。呼び出し側がプロトコルへ回す。

**実測（C# タワー）**

```
GET /front.mewmew                       → 200  kind=repository path=
GET /front.mewmew/emulator               → 200  kind=domain      path=emulator
GET /front.mewmew/emulator/sound         → 200  kind=domain      path=emulator/sound   ← 貪欲（emulator の子ドメイン）
GET /front.mewmew/emulator/m6            → 200  kind=milestone   path=emulator/m6      ← 末尾のマイルストーン
GET /front.mewmew/emulator/sound/m18     → 200  kind=milestone   path=emulator/sound/m18
GET /front.mewmew/emulator/nosuchthing   → 404  {"code":"not_found"}
GET /front.mewmew/emulator/m6/anything   → 404  {"code":"not_found"}   ← マイルストーンは末尾だけ
```

### 2.2 Scope 2 — 射影（公開ビューと全量ビューは 1 本の道）

| ファイル | 責務 |
|---|---|
| `src/Tower/Application/Front/ProjectionService.cs` | **射影の構築**。公開射影と全量ビューを**同じコード**で作り、違うのは**可視性で切る一点**だけ。 |
| `src/Tower/Domain/Front/Projection.cs` | 射影（節点・マイルストーン・項目）とワイヤ形。 |
| `src/Tower/Domain/Front/ProjectionNode.cs` | ドメンノードの表示形。**マウントの参照**（`mount_repository`）を持つ。 |
| `src/Tower/Domain/Front/ProjectionMilestone.cs` | マイルストーンの表示形。 |
| `src/Tower/Domain/Front/ProjectionItem.cs` | 作業項目の表示形。 |

**セキュリティ上の要点（ハード条件）**

1. **生エントリもペイロードも返さない。** 射影の項目は `id`・`kind`・`title`・`ticket_id`・`domain_id`・`domain_path`・`milestone`・`created_at`・`watermark`・`state`・`labels` だけで、**ペイロードは含まない**。
2. **公開射影と全量ビューは同じ `ProjectionService.Project()`** である。cut は 1 箇所だけで、**片方の道に穴があっても他方に漏れる経路は無い**。

```csharp
var user = _authentication.Authenticate(CredentialOf(query, bearer));
var complete = user is not null;

var projection = _projection.Project(repository, target, complete);
```

3. **既定は非公開。** `VisibilityEvaluator` の既定は private（既存実装のまま）。
4. **評価順序** — `VisibilityEvaluator.Order` = ticket > label > milestone > domain、同一段階で **private が勝つ**（既存実装のまま）。
5. **継承** — ドメンノードに規則が無いときは**最も近い祖先のドメイン規則**が効く（既存実装のまま）。

**拡張した読み取り面**（`ILedgerRepository` と `SqliteLedgerRepository`）

射影の構築には「どのチケットがどのドメインに属し、どのマイルストーンとラベルを持ち、現在の状態が何か」が要るため、読み取りの操作を 5 つ足した（**書き込みの操作は足していない**）。

| 追加した操作 | 用途 |
|---|---|
| `Milestones()` | マイルストーンのエントリ（ドメイン帰属と表示名） |
| `Tickets()` | チケットのエントリ |
| `StateOfTicket($id)` | チケットの状態（**最新の遷移が勝つ**） |
| `MilestoneOfTicket($id)` | チケットのマイルストーン（**最新の遷移が勝つ**） |
| `LabelsOfTicket($id)` | チケットのラベル |

**C# 固有の書き方についての注記（§9 のオープン質問）**: PHP 側は `milestoneOf($domainId, $slug)` と `domainOfMilestone($id)` を読み取り面に足したが、C# 側では**要らなかった**。C# の `DomainTree` は `DomainNode` をメモ化して持ち、`MilestoneSlugsOf(domainId)` は既に `names` テーブルから読め、マイルストーンのドメイン帰属は `milestone` エントリの `domain_id` に入ってる。よって **`MilestoneSlugsOf` をそのまま解決器に渡す**だけで足り、追加の操作は 5 つで済んだ。

### 2.3 Scope 3 — フロント認証と認証プロバイダ境界

| ファイル | 責務 |
|---|---|
| `src/Tower/Domain/Front/IFrontAuthProvider.cs` | **認証プロバイダ境界**（インタフェース）。`Authenticate` + `Name` + `SignIn` を持つだけ。 |
| `src/Tower/Domain/Front/FrontUser.cs` | 人間の身元（user_id・表示名・ロール・担当ドメイン）。`MaySetVisibility()` を持つ。 |
| `src/Tower/Domain/Front/FrontSignIn.cs` | sign-in の結果（**セッショントoken か IdP へのリダイレクト**のどちらか。**パスワードは持たない**）。 |
| `src/Tower/Application/Front/FrontAuthenticationService.cs` | 境界を**呼ぶ**側。資格を素通しでプロバイダに渡し、**解決された身分**を受け取るだけ。 |
| `src/Tower/Infrastructure/Front/LocalAccount.cs` | アカウントの値オブジェクト。**定数時間比較**（`CryptographicOperations.FixedTimeEquals`）。 |
| `src/Tower/Infrastructure/Front/LocalAccountStore.cs` | アカウントとセッションの保存。**パスワードもトークンもハッシュのみ**。 |
| `src/Tower/Infrastructure/Front/LocalAccountProvider.cs` | **最初の実装**（ローカルアカウント）。 |
| `src/Tower/Bootstrap/Seed/FrontSeedPlan.cs` | 適合実行用のシード（boss / viewer のアカウントと、boss のセッション token）。 |
| `src/Tower/Domain/Auth/ActorRole.cs` | actor 身分の**ロール**を読む（`actor:{role}:{name}` の 2 番目）。 |

**ハッシュの形**：PHP 側は `sha256(salt . password . salt)` を hex、salt は `bin2hex(random_bytes(16))`。C# 側は **同じ形**にした（`LocalAccount.Digest`）。つまり C# と PHP は**同じ salt なら同じハッシュ**を出し、互いを検証できる。**ソルトは 16 バイト**、`Convert.ToHexStringLower` で hex。

**定数時間比較**：`CryptographicOperations.FixedTimeEquals`（PHP の `hash_equals` に対応）。**未知のユーザ名**のときはダミーの比較を 1 回走らせて、**存在しないユーザ名と誤ったパスワードが同じ時間**になるようにしている（PHP 側と同じ）。

**セッション**：`token` は 32 バイトの乱数（16 進 64 文字）。**保持するのは SHA-256 のハッシュのみ**。有効期限は `SessionSeconds = 43200`（12 時間、PHP 側と同じ）。

**IdP 委譲はここに挿さる**

```
FrontController
  └─ FrontAuthenticationService ── IFrontAuthProvider  ★ 境界（インタフェース）
                                          ├─ LocalAccountProvider   （実装 1: 現況）
                                          ├─ OidcProvider            （実装 2: 企業導入時。OIDC / SAML）
                                          └─ LdapProvider            （実装 3: オンプレ AD）
```

- **境界は `IFrontAuthProvider` の 1 個所だけ**。`FrontController` と `FrontAuthenticationService` は**実装の型を知らない**。
- **タワーはパスワードを持たない。** ローカルアカウントでも**ハッシュのみ**保持。
- **AD グループ → ロール／スコープの写像**は仕様 13 項目12 で未決なので、**規則そのものは実装していない**（Provider の中で行う前提にした）。

**機械 plane と人間 plane の分離**（§7 で実演済み）

| | 機械 plane | 人間 plane |
|---|---|---|
| 資格 | actor トークン（SHA-256 ハッシュのみ保持・90 日期限） | セッションの token（SHA-256 ハッシュのみ保持） |
| 保存 | `actor_tokens` テーブル | `front_sessions` テーブル |
| 相互受理 | **しない** | **しない** |

同じ `Authorization: Bearer` ヘッダに載るが、**どちらの名前空間に入るかで身分が分かれる**。

**sign-in**：`POST /{name}.mewmew/sign-in`（要求 `{"user_name","password"}` → 応答 `{"token","provider"}`）。**パスワードを扱るのはこの操作だけ**で、**扱わない**（保持しない）。パスワードが違えば 401。

### 2.4 Scope 3 の続き — 可視性ルールの権限（Gap G5 相当）

`PushService.Inspect()` に**権限の検査**を足した。

- 対象は `visibility-rule` エントリ**だけ**。
- **検査は形状の検査の後**（形が崩れたエントリは `invalid_entry` として報告する方が先）**かつ冪等性の検査の前**。
- 判定は `ActorRole.MaySetVisibility(caller.ActorId)`（`actor:boss` と `actor:top-auditor:*` が対象）。
- 拒否は**エントリ単位**、理由コードは **`permission_denied`**（`RejectionReason.PermissionDenied` を新設）。
- **検査順序は仕様 3.3 の順序を変えていない**（冪等 → sha256 → スコープ → 正本 → 状態遷移）。

**PHP 報告 §9.3 の escalate 事項「C# 実装で同じ順序に揃える必要がある」に対する答え**：**揃えた**。PHP 側と**同じ位置**に置いた（形状の後・冪等性の前）。§7 で両タワーの応答が一致することを確認した。

**PHP 報告 §9.3 の escalate 事項「`permission_denied` という理由コード」**：**同じ名前・同じ拒絶単位**（エントリ単位）で実装した。

### 2.5 Scope 4 — マウントの表示

`ProjectionNode` が `mount_repository` を持つ。委譲済みノード（`DomainNode.IsMounted()`）は**移転先リポジトリの参照だけ**を持ち、**マウントを辿らない**（統合ビューは TOWER-M2 の範囲外）。

移転先への参照は `authorityRepository` を使う。委譲では**正本（書き込み権）が移転先へ移り**、元リポジトリにはマウント参照が残るため、表示すべき移転先は権限の値そのものである。

**実測**

```
GET /front.mewmew   Authorization: Bearer front-session-boss
  → domains: [ ('', None), ('emulator', None), ('sound', None),
               ('split-sound', 'sound.mewmew'), ('frozen', None) ]
  → HTML: <li data-path="split-sound">Sound (split repository)
           <span class="state">mounted</span>
           <span class="mount">delegated to sound.mewmew</span></li>
```

### 2.6 Scope 5 — 差し替え可能な描画層（暫定）

| ファイル | 責務 |
|---|---|
| `src/Tower/Presentation/Front/FrontRenderer.cs` | 描画の**境界**（インタフェース）。`Render` + `Name`。 |
| `src/Tower/Presentation/Front/PlainHtmlRenderer.cs` | **現況の実装**。素の HTML。**スタイルを持たない**（`(X-Tower-Front-Renderer: plain-html)` と応答に記録される）。 |
| `src/Tower/Presentation/Front/FrontController.cs` | フロントの入口。 |
| `src/Tower/Bootstrap/TowerKernel.cs` | フロントと API の経路の分離。 |

- **Nest 入れ替え**は `TowerBootstrap.FrontRenderer()` の 1 箇所。指示書 Scope 5 の「視覚設計は未決」に対する**受け皿**。
- **CSS・レイアウトの決定はしていない**。`<section>` と `<ul>` だけの素の HTML。

**CSCP テナントの表示要件（基本仕様 9.5）** — 「機能ごとの進捗の物語」を**出すか否か**は未決。`PlainHtmlRenderer` の docblock に**デザインノート**として明記した。**実装ではなくノート**として残した（PHP 側と同じ扱い）。

---

## 3. フロントと API の経路の分離

`src/Tower/Bootstrap/TowerKernel.cs` を新設し、PHP の `HttpKernel` と同じ役割にした。

- `/{name}.mewmew/api/…` → `TowerController`（プロトコル）
- それ以外の `/{name}.mewmew/…` → `FrontController`（フロント）
- `/{name}.mewmew` 以外の path → `TowerController`（どちらのフロントにもならない）

`TowerBootstrap.Kernel()` は**従来の API のみ**を返すよう残してあるので、**既存の呼び出し側（テスト・ツール）は一切壊れていない**。新しい `TowerBootstrap.Build()` がフロント付きのカーネルを返す。

**応答の content type** は**応答するコントローラが決める**（PHP 側と同じ方針）。`Host/Program.cs` は `Content-Type` ヘッダを**見て**それを設定し、`{"html": …}` という形のボディは**生の HTML として**書く（JSON の封筒で包まない）。PHP の `HttpKernel::bodyOf()` と同じ形である。

**フロントの応答に version ヘッダは付けない**（`docs/tower/conformance.md` §7.5 の決定に従う。`x-tower-protocol-version` はプロトコルの応答のものである）。

---

## 4. 読み取り面の拡張（`ILedgerRepository`）

| 追加した操作 | 用途 |
|---|---|
| `Milestones()` | マイルストーンのエントリ（ドメイン帰属と表示名） |
| `Tickets()` | チケットのエントリ |
| `StateOfTicket($id)` | チケットの状態（**最新の遷移が勝つ**） |
| `MilestoneOfTicket($id)` | チケットのマイルストーン（**最新の遷移が勝つ**） |
| `LabelsOfTicket($id)` | チケットのラベル |

**書き込みの操作は足していない**。front は読み取りだけである。

---

## 5. データベースの拡張

`TowerDatabase.Migrate()` に 2 つの表を足した。

```sql
CREATE TABLE IF NOT EXISTS front_accounts (
    user_id       TEXT PRIMARY KEY,
    user_name     TEXT NOT NULL UNIQUE,
    password_hash TEXT NOT NULL,
    display_name  TEXT NOT NULL,
    role          TEXT NOT NULL,
    domain_ids    TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS front_sessions (
    token_hash TEXT PRIMARY KEY,
    user_id    TEXT NOT NULL,
    expires_at TEXT NOT NULL
);
```

既存表への変更は無いので、**既存の DB はそのまま開ける**。

---

## 6. 最終結果（正確なコマンド）

すべて**リポジトリのルート**から実行した。**dotnet** には指示書どおり
`NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`
を設定した。

### 6.1 ビルド

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet build src/Tower/Host/MeOwVERsE.Tower.Host.csproj
```

**結果**: **0 Warning(s) / 0 Error(s)**。

### 6.2 C# タワー（**全新 DB**）と適合ハーネス

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f data/final-cs.sqlite && \
TOWER_DATABASE_PATH="$PWD/data/final-cs.sqlite" TOWER_SEED=1 \
  dotnet run --project src/Tower/Host/MeOwVERsE.Tower.Host.csproj -- --port 8140 &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -- \
    --base-url http://127.0.0.1:8140 --token "token-full" \
    --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
    --scope-token external="token-external" --scope-token frozen="token-frozen" \
    --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
    --report artifacts/conformance-cs.json --verbose
```

**結果**:

```
conformance: 102/102 passed, 0 failed (target http://127.0.0.1:8140)
```

（報告 JSON: `artifacts/conformance-cs.json`）

> **注意（実演のために facteurs した罠）**: 適合実行は**必ず全新 DB**で行うこと。セキュリティ実演（§8）で「boss が `visibility-rule` を push する」ことを試すと `FRONT-0005` が公開になり、**同じ DB** に対する次の適合実行は 87/102 になる（15 件が落ちる）。これは**欠陥ではなく、DB の状態が変わったため**である。全新 DB で 102/102 になることを確認済み。

### 6.3 フィクスチャの自己検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**:

```
conformance: 290/290 passed, 0 failed (target self-test)
```

### 6.4 ハーネス自体の検証

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet run --project tests/conformance/ConformanceHarness -- --verify-harness
```

**結果**:

```
defect none        : all cases pass
defect idempotency : detected
defect hash        : detected
defect scope       : detected
defect authority   : detected
defect name        : detected
defect version     : detected
defect visibility  : detected
defect lease       : detected
defect epoch       : detected
defect extend      : detected
defect addressing  : detected
defect front       : detected
defect routing     : detected
harness verification: the suite accepts the reference tower and detects every injected defect.
```

> **PHP 報告 §9.3 の escalate 事項「C# 側の参照タワーに同じ欠陥が要る」** — 参照タワー（`StubTower`）は**既に** `front` と `routing` の欠陥を持っており、**C# 側で追加の作業は不要**だった（ハーネスは共通物差しのままである）。上記のとおり 13 種すべて検出された。

### 6.5 既存のスイート

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.Domain/MeOwVERsE.Tests.Domain.csproj
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.Contract/MeOwVERsE.Tests.Contract.csproj
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US \
  dotnet test tests/MeOwVERsE.Tests.E2E/MeOwVERsE.Tests.E2E.csproj
```

**結果**:

```
Passed!  - Failed: 0, Passed: 721, Skipped: 0, Total: 721 - MeOwVERsE.Tests.Domain.dll    (net10.0)
Passed!  - Failed: 0, Passed: 502, Skipped: 0, Total: 502 - MeOwVERsE.Tests.Contract.dll (net10.0)
Passed!  - Failed: 0, Passed: 411, Skipped: 0, Total: 411 - MeOwVERsE.Tests.E2E.dll       (net10.0)
```

### 6.6 最終集計

| 指標 | 値 |
|---|---|
| 適合ハーネス（C# タワー・全新 DB） | **102/102** |
| フィクスチャ自己検査 | **290/290** |
| 注入欠陥の検出 | **13 種すべて** |
| Domain スイート | **721/721** |
| Contract スイート | **502/502** |
| E2E スイート | **411/411** |
| 追加した C# ファイル | **21** |
| 変更した C# ファイル | **8** |

---

## 7. セキュリティ条件の実演（指示書 Completion 3）

### 7.1 状態（シードの全 6 チケット）

```
FRONT-0001  domain=emulator      milestone=m6   labels=[feature-a]  → 個別チケットの規則で公開
FRONT-0002  domain=emulator      milestone=m6   labels=[feature-b]  → ラベルの規則で公開
FRONT-0003  domain=emulator      milestone=m6   labels=[feature-c]  → マイルストーンの規則で公開
FRONT-0004  domain=emulator/sound milestone=m18 labels=[feature-d]  → ドメインの規則で公開
FRONT-0005  domain=emulator      milestone=m19  labels=[feature-e]  → 規則が 1 つも無い（既定が private）
FRONT-0006  domain=emulator      milestone=m6   labels=[feature-f]  → 同一対象・同一段階の競合（private が勝つ）
```

### 7.2 未認証の要求（具体性の各段階）

**要求**：`GET /front.mewmew?format=json`（**資格なし**）

```
complete: False
tickets in the public view: ['FRONT-0001', 'FRONT-0002', 'FRONT-0003', 'FRONT-0004']
domains : [('sound', None)]
milestones: ['m6', 'm18']
raw payload leaked? False
```

| 段階 | 検証 | 結果 |
|---|---|---|
| 個別チケット | FRONT-0001 が**出る** | ✅ present=True（規則がある） |
| ラベル | FRONT-0002 が**出る** | ✅ present=True（規則がある） |
| マイルストーン | FRONT-0003 が**出る** | ✅ present=True（規則がある） |
| ドメイン | FRONT-0004 が**出る** | ✅ present=True（規則がある） |
| **リポジトリ既定** | FRONT-0005 が**出ない** | ✅ **present=False** |
| **同一対象の競合** | FRONT-0006 が**出ない** | ✅ **present=False** |

**加えて**：`raw payload leaked? False` — **生ペイロードは出ない**（`payload` も `sha256` も応答に含まれない）。

### 7.3 認証済みの要求（boss セッション）

**要求**：`GET /front.mewmew?format=json`　`Authorization: Bearer front-session-boss`

```
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
X-Tower-Front-View: full
X-Tower-Front-Provider: local
X-Tower-Front-Renderer: plain-html

complete: True
tickets in the full view: ['FRONT-0001','FRONT-0002','FRONT-0003','FRONT-0004','FRONT-0005','FRONT-0006']
domains: [('', None), ('emulator', None), ('sound', None), ('split-sound','sound.mewmew'), ('frozen', None)]
raw payload leaked? False
```

FRONT-0005・FRONT-0006 が**出ている**（未認証では出ないもの）。

### 7.4 名前空間の分離（PHP 報告 §9.3 の escalate 事項）

**actor トークンは人間の全量ビューを開かない**（両方向で実演）。

```
GET /front.mewmew?format=json   Authorization: Bearer token-full
  → complete: False   tickets: ['FRONT-0001','FRONT-0002','FRONT-0003','FRONT-0004']
GET /front.mewmew?format=json   Authorization: Bearer token-boss
  → complete: False   tickets: ['FRONT-0001','FRONT-0002','FRONT-0003','FRONT-0004']
GET /front.mewmew?format=json   Authorization: Bearer token-auditor
  → complete: False   tickets: ['FRONT-0001','FRONT-0002','FRONT-0003','FRONT-0004']

GET /front.mewmew/api/v1/pull?since=0   Authorization: Bearer front-session-boss
  → {"code":"unauthorized","detail":"The actor token is unknown.","status":"error"}
```

**解決できない資格は安全側**

```
GET /front.mewmew?format=json   Authorization: Bearer no-such-session
  → complete=False   （公開ビュー）
```

### 7.5 実際の sign-in を通した（full view）

```
POST /front.mewmew/sign-in   {"user_name":"boss","password":"tower-boss"}
  → {"token":"56cabd80…","provider":"local"}
GET /front.mewmew?format=json   Authorization: Bearer <その token>
  → complete: True   tickets: [FRONT-0001..FRONT-0006]

POST /front.mewmew/sign-in   {"user_name":"boss","password":"wrong"}
  → HTTP 401  {"code":"unauthorized", …}
```

### 7.6 可視性の設定は boss とトップ監査だけ

```
POST /front.mewmew/api/v1/push   Authorization: Bearer token-full    (actor:worker:mc)
  → {"id":"…0001","status":"rejected","reason":"permission_denied",
     "detail":"Only the boss and the top audit may set the visibility."}

POST /front.mewmew/api/v1/push   Authorization: Bearer token-boss    (actor:boss)
  → {"id":"…0001","status":"accepted","watermark":21}
```

**検査の順序（形状 → 権限 → 冪等）** も実演した。**形が崩れた `visibility-rule`**（id が空）は、権限の判定より先に **`invalid_entry`** として報告される。

---

## 8. PHP タワーとの突き合わせ（逸脱の有無）

C# タワーと PHP タワーを**同じシード**で**同じ状態**にして並べ、フロントの応答を**バイト単位で**比べた。

| 比較対象 | 結果 |
|---|---|
| 未認証の JSON（7 通りの path） | **すべて同一**（`diff` で差分なし） |
| boss セッションの JSON（3 通りの path） | **すべて同一** |
| 解決できない資格の JSON（2 通りの path） | **すべて同一** |
| HTML（boss セッション） | **同一** |
| 応答ヘッダ（`Content-Type` / `X-Tower-Front-*`） | **同一** |
| `visibility-rule` の却下応答（`permission_denied`） | **同一**（`reason` も `detail` も `sha256` も `head_watermark` も） |
| sign-in の応答の形（token は乱数なので値が違う） | **同一**（`{"token": …, "provider": "local"}`） |
| sign-in の失敗（誤ったパスワード） | **同一**（401 / `unauthorized`） |
| visibility プローブ | **同一** |

### 結論

**PHP の意味論からの逸脱は無い。** 下面是「同じ形にしたが値が同じになるとは限らない」箇所（**設計上の差であって逸脱ではない**）。

| 項目 | 内容 |
|---|---|
| セッション token | 乱数なので**毎回違う**。PHP 側も同じ（32 バイトの乱数） |
| パスワードのハッシュ | salt が乱数なので**毎回違う**。**同じ salt なら同じハッシュ**（C# は PHP と**同じ式** `sha256(salt . password . salt)` を使う） |
| `X-Tower-Front-*` ヘッダ | 同じ名前・同じ値 |

**形式が同じではなく、意味が同じであることを上の比較で確かめた。**

---

## 9. 未解決・escalate した事項

### 9.1 boss の判断が要るもの（指示書 Scope 5）

- **フロントの視覚設計** — 新規か、既存のプログレスビューアーの拡張か。指示書どおり**未決のまま薄い層に置いてある**。**決まれば `PlainHtmlRenderer` の実装を差し替えるだけ**で、規則は動かない。
- **CSCP テナントの表示要件**（基本仕様 9.5）— 「機能ごとの進捗の物語」を**出すか否か**。**本チケットでは実装していない**（視覚設計が未決）。射影は**物語を語るのに足る情報**（マイルストーンと、その下のチケットの状態とラベル）を持っている。

### 9.2 仕様が未決で、**決めなかった**もの（PHP 側と同じ扱い）

| 項目 | 仕様上の状態 | 本チケットでの扱い |
|---|---|---|
| AD グループ → ロール／スコープの写像規則 | 第13章 項目12 で未決 | **決めなかった**。`FrontUser` に `Role` と `DomainIds` を持ち、**写像はプロバイダの責任**とした |
| フロント認証の内側（セッション管理・パスワードポリシー） | 第13章 項目13 で未決 | ローカルアカウントの**最小限**（ハッシュ・定数時間比較・12 時間のセッション期限）のみ。**ポリシーは決めていない** |
| ロールごとの遷移可否（verdict / accept / cancel / force） | 第13章 項目6 で未決 | **触っていない**。可視性ルールの設定だけが仕様 4.2 で明示的に決まっているので、**そこだけ**実装した |
| マウントを辿る統合ビュー | 第7章 7.4／TOWER-M2 | **範囲外**。マウントは**参照だけ**を示す |
| どちらの URL が正（canonical）か（委譲先と元リポジトリ） | ドメイン設計 第10章 項目6 | **範囲外**。元のリポジトリの URL を変えていない |

### 9.3 ライブラリ的事实について（指示書「inspection 禁止」の範囲内で書いた開問）

- **`CryptographicOperations.FixedTimeEquals` の長さ制約** — この API は**長さが同じ 2 つの配列**を要求する。C# の実装では比較する 2 つの文字列が**同じ salt に由来する**ので**長さは必ず等しい**（`expected` は `salt + password + salt` を hex 化したもの、`PasswordHash` の salt 部分は同じ `salt` であり digest 部分の長さは 64 固定）。**長さ不一致の経路はない**。ただし**方針として**、不一致の長さは `false` を返して**時間差で_HASH 本身が推測される**ことを避けた。
- **PHP の `hash_equals` と C# の `FixedTimeEquals` の時間差** — どちらも**比較する長さが同じ**ことを前提とする API で、**盐が同じなら長さが同じ**である。**両者の比較形式は同一**である。
- **`RandomNumberGenerator.GetBytes`** は OS の暗号学的乱数源を使う。**`Random` ではない**。

### 9.4 未検証の事項

- **負荷と並行性**は**未検証**。フロントは読み取りだけだが、**複数プロセスからの同時読み取り**を実測していない。
- **PostgreSQL バックエンド**（仕様 6.3）は**対象外**。今回足した読み取り操作は `entries` テーブルの生いなり読みと `ticket_domains` を使う。**バックエンド境界の抽象化を破るので**、PostgreSQL を実装する時に**ここを直す必要**がある（PHP 側と同じ状況）。
- **PHP 8.3 での動作**は PHP 側だけの問題であり、**C# 側には無関係**。

---

## 10. 変更ファイルの一覧

### 10.1 新規（C#、21 ファイル）

```
src/Tower/Domain/Front/FrontTarget.cs
src/Tower/Domain/Front/FrontResolver.cs
src/Tower/Domain/Front/FrontUser.cs
src/Tower/Domain/Front/IFrontAuthProvider.cs
src/Tower/Domain/Front/FrontSignIn.cs
src/Tower/Domain/Front/Projection.cs
src/Tower/Domain/Front/ProjectionNode.cs
src/Tower/Domain/Front/ProjectionMilestone.cs
src/Tower/Domain/Front/ProjectionItem.cs
src/Tower/Domain/Auth/ActorRole.cs
src/Tower/Application/Front/ProjectionService.cs
src/Tower/Application/Front/FrontAuthenticationService.cs
src/Tower/Infrastructure/Front/LocalAccount.cs
src/Tower/Infrastructure/Front/LocalAccountStore.cs
src/Tower/Infrastructure/Front/LocalAccountProvider.cs
src/Tower/Presentation/FrontRoute.cs
src/Tower/Presentation/Front/FrontController.cs
src/Tower/Presentation/Front/FrontRenderer.cs
src/Tower/Presentation/Front/PlainHtmlRenderer.cs
src/Tower/Bootstrap/Seed/FrontSeedPlan.cs
src/Tower/Bootstrap/TowerKernel.cs
```

### 10.2 変更（C#、8 ファイル）

```
src/Tower/Application/Push/PushService.cs          可視性ルールの権限検査を追加
src/Tower/Bootstrap/Seed/SeedPlan.cs               boss / auditor のノードを追加
src/Tower/Bootstrap/TowerBootstrap.cs               フロントの配線・プロバイダ・描画器
src/Tower/Domain/Entries/RejectionReason.cs        permission_denied を追加
src/Tower/Domain/Repositories/ILedgerRepository.cs  射影のための読み取り操作を追加
src/Tower/Infrastructure/Persistence/SqliteLedgerRepository.cs  読み取り操作の実装
src/Tower/Infrastructure/Persistence/TowerDatabase.cs  front_accounts / front_sessions の表
src/Tower/Host/Program.cs                          カーネルの配線と content type の決定
```

### 10.3 触らなかったもの

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
git status --porcelain src/TowerPhp/ src/KittenKitten/ tests/ \
  docs/tower/TOWER_spec.md docs/tower/TOWER_domain_design.md docs/tower/conformance.md
```

**結果**: **空**。PHP 実装・kk クライアント・適合フィクスチャ・適合ハーネス・仕様文書 2 種は**未変更**。

---

## 11. 完了条件の対照

| # | 完了条件 | 結果 |
|---|---|---|
| 1 | C# タワー（seeded・全新 DB）と適合ハーネスをリポジトリのルートから実行し、**102/102**。最終件数を記録 | ✅ **102/102 通過、0 失敗**（§6.2・§6.6） |
| 2 | `--self-test` と既存スイート（Domain・Contract・E2E）が**すべて緑**、総数を記録 | ✅ **290/290**（§6.3）・Domain **721/721**・Contract **502/502**・E2E **411/411**（§6.5） |
| 3 | セキュリティ条件の実演：未認証要求を**各 specificity 段階に 1 つ以上**、および認証要求 1 つ | ✅ §7.2 に 5 段階＋競合、§7.3 に boss セッション、§7.4 に資格の名前空間の分離、§7.6 に権限 |
| 4 | 作業報告に（各項目の変更内容と方式・ハーネスの結果・スイートの総数・セキュリティの実演・PHP からの逸脱・未解決）を書く | ✅ 本書 |

**追加でやったこと（指示書の要求より上）**: §8 のとおり、**PHP タワーと並走して応答をバイト単位で比べ**、意味論の逸脱が無いことを確かめた。

以上。
