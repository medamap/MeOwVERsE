# TOWER-1-PHP fix round 1 — 作業報告 (MCT-0018)

対象指示書: `docs/instructions/TOWER-1-PHP_fix1_instruction.md`
対象ブランチ: `ticket/MCT-0018`（`develop` へ未マージ、コミット未実施）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| Bug A（`bindValue()` の連鎖） | 修正済み |
| Bug B（`find()`／`open()` の相互再帰） | 修正済み |
| エントリポイント（合成ルート・オートローダ・`IClock` 実装・フロントコントローラ・組み込みサーバ用ルーター） | 追加済み |
| コンプライアンス §7 の確定 | 7 項目すべてを「暫定」から「確定」へ書き換え済み |
| フィクスチャ版 | **1.1.0 → 1.1.1**（PATCH）、manifest の sha256 を再計算済み |
| 適合ハーネス | **59/59 通過、0 失敗** |
| フィクスチャ自己検査（`--self-test`） | 153/153 通過 |
| ハーネス検証（`--verify-harness`） | 9 種すべての注入欠陥を検出 |

---

## 2. Bug A — `PDOStatement::bindValue()` の連鎖

### 場所

`src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` の `descriptor()`（旧 41〜47 行付近）。

### 内容

`PDOStatement::bindValue()` は `bool` を返すので、次のように結ばれていると `fetch()` を呼ぶ対象が `true` になる。

```php
$row = $this->database->connection()->query(
    'SELECT * FROM repositories WHERE name = :name'
)->bindValue(':name', $this->repository)->fetch();
```

`Error: Call to a member function fetch() on true` となり、リポジトリ生成／記述子取得の経路は常に HTTP 500 になっていた。

### 直し方

指示書の指示どおり、準備・束縛・実行・取得の 4 段階を別々に書くようにした。

```php
$statement = $this->database->connection()->prepare(
    'SELECT * FROM repositories WHERE name = :name'
);
$statement->execute([':name' => $this->repository]);
$row = $statement->fetch();
```

### 同じ型の欠陥の全ファイル検査

`src/TowerPhp/Infrastructure/Persistence/` 配下の `Sqlite*` 4 ファイル（`SqliteLedgerRepository` / `SqliteRepositoryRegistry` / `SqliteNodeRegistry` / `SqliteTokenRegistry`）をすべて読んだ結果、`bindValue()` の連鎖は **Bug A の 1 箇所だけ** だった（`rg -n "bindValue" src/` で確認）。他の `Sqlite*` クラスは最初から `prepare()` → `execute()` → `fetch()` の分離された形であり、修正不要だった。

ただし同じ「SQL に渡したプレースホルダーが効かない」原因の欠陥が、**別関数に 2 箇所**見つかったので、あわせて直した（下記 3 章）。

---

## 3. 同じ原因の欠陥（指示書の想定外。実装側の誤りなので直した）

### 3.1 `PDO::exec()` はプレースホルダーを束縛しない

`src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php`

- `append()`（旧 143 行付近）
- `nextClaimEpoch()`（旧 423 行付近）

の 2 箇所が、`$connection->exec('UPDATE repositories SET head_watermark = head_watermark + 1 WHERE name = :name')` の形になっていた。

`PDO::exec()` はパラメータを束縛しない API なので、`:name` は SQL に **リテラル文字列** として届き、**1 行も更新されない**。結果として:

- 台帳の head watermark が永久に 0 のまま（受理したエントリに watermark が振られない）
- claim epoch が永久に 0 のまま（リースの claim epoch が 0 になり、`integer_gt 0` のアサーションを落とす）

`prepare()` → `execute()` に直した（`exec()` 」→「prepare().execute()`）。他の `exec()` 2 箇所（`TowerDatabase` の PRAGMA 2 箇所）はパラメータを持たないので素的で正しい。

### 3.2 リポジトリ作成時のプレースホルダールートが、ツリーに根を 2 本作る

`SqliteRepositoryRegistry::open()` は、リポジトリを作るときに「名前から導出した同一性」でプレースホルダーのルートノードを作る（ドメイン設計 2.1「ルートノードはリポジトリ作成時に作られ、domain_id はリポジトリ作成と同時に決まる」）。

ところが適合フィクスチャは、**自分自身のリポジトリ**（`push.mewmew` など）に、同一性 `018f4c2a-0000-…` のルートノードを `domain` エントリとして push する。両方が `domain_nodes` に残ると、**根が 2 本**になり、祖先探索（可視性の継承、スコープの包含判定）が壊れる。

対処: `SqliteLedgerRepository::recordDomainState()` で、**自分自身の根を宣言する `domain` エントリ**（`parent_domain_id` が null）が来たとき、リポジトリ作成時のプレースホルダーを削除する（`removePlaceholderRoot()` を追加）。結果としてツリーの根は常に 1 本になる。プレースホルダーの同一性は `SqliteRepositoryRegistry::rootDomainIdOf()`（公開静的メソッド）から参照できる。

### 3.3 プレースホルダーのルートノードをスコープ判定に使っていた

`Domain/Scope/Scope.php` の `covers()` は `Scope::FULL` スコープのノードに `018f4c2a-0000-…`（フィクスチャのルートドメイン）を差していた。上の 3.2 を直した後は、このドメインがツリーに無いので **`covers()` が常に false** になり、全 push が `out_of_scope` で弾かれていた。シードの `full` ノードを「スコープ指定なし（無制限）」に変えた（4 章）。

---

## 4. Bug B — `find()` と `open()` の相互再帰

### 場所

`src/TowerPhp/Infrastructure/Persistence/SqliteRepositoryRegistry.php` の `find()`（旧 27〜37 行）と `open()`（旧 39 行以降）。

### 内容

- `find()` は「行があれば `$this->open($name)->descriptor()` を返す」
- `open()` は「存在確認のために `$this->find($name) === null` を見る」

Existing repository に対して `find()` → `open()` → `find()` → … が無限再帰し、PHP の 30 秒実行制限でプロセスが殺されていた（監査者のサーバログでは各々 232 万フレーム）。

### 直し方

指示書の例どおり、**両方が使う 1 つの private メソッド**（生の行を読む `rowOf()`）を足し、どちらも相手を呼ばないようにした。

```php
public function find(string $name): ?RepositoryDescriptor
{
    $row = $this->rowOf($name);
    if ($row === null) {
        return null;
    }
    return self::toDescriptor($row);
}

public function open(string $name): ILedgerRepository
{
    if (isset($this->open[$name])) {
        return $this->open[$name];
    }
    $repository = new SqliteLedgerRepository($this->database, $name);
    if ($this->rowOf($name) === null) {
        $repository->create(/* … */);
    }
    $this->open[$name] = $repository;
    return $repository;
}
```

補助として `toDescriptor()`（行 → `RepositoryDescriptor`）と `decodeList()`（JSON 文字列のリスト読み出し）を private 静的メソッドとして `SqliteRepositoryRegistry` に移した（`SqliteLedgerRepository` に同じ処理がある二重実装の整理も兼ねる）。

**公開挙動は変えていない**: `find()` は「存在すれば記述子・存在しなければ null」を返し、`open()` は「無ければ作成して台帳を返す」。Application 層から見た約束はそのまま。

### 補充

`all()` は `open()` を呼ぶので、`open()` が `find()` を呼ばなくなったことで `all()` → `open()` → `find()` → `open()` の再帰も消えた。

---

## 5. 追加したエントリポイント

### 5.1 ファイル

| ファイル | 役割 |
|---|---|
| `src/TowerPhp/Bootstrap/Autoloader.php` | PSR-4 風オートローダ。`MeOwVERsE\TowerPhp\` → `src/TowerPhp/` の 1 対 1 対応。composer も vendor ディレクトリも使わない（プロジェクト既定の制約） |
| `src/TowerPhp/Bootstrap/TowerBootstrap.php` | 合成ルート（composition root）。唯一的具体実装を知る場所 |
| `src/TowerPhp/Bootstrap/Seed/SeedPlan.php` | ノードとトークンの計画（適合ハーネスの `StubTower` と同一のトークン名・スコープ・アクター） |
| `src/TowerPhp/Bootstrap/Seed/ConformanceSeed.php` | 計画の適用（冪等） |
| `src/TowerPhp/Infrastructure/Time/SystemClock.php` | `Domain/Time/IClock` の実装（ホストの UTC 時計） |
| `src/TowerPhp/public/index.php` | フロントコントローラ（Web エントリポイント） |
| `src/TowerPhp/public/router.php` | PHP 組み込みサーバ用ルーター（静的ファイルのみ自分で返し、API は `index.php` へ委譲） |
| `src/TowerPhp/public/config.php` | 共有ホスト（Apache/mod_php）用の設定ファイル。DB パスのフォールバック |

### 5.2 配線（`TowerBootstrap::kernel()`）

```
Autoloader（src/TowerPhp/）
  └─ TowerDatabase（SQLite）
       ├─ SqliteRepositoryRegistry ─┐
       ├─ SqliteTokenRegistry        ├─→ TowerController
       ├─ SqliteNodeRegistry         │      ├─ AuthenticationService
       └─ SystemClock（IClock） ─────┘      ├─ PullService
                                             ├─ PushService
                                             ├─ QueueService
                                             ├─ DequeueService
                                             └─ IClock
                                                  └─ HttpKernel
```

### 5.3 フロントコントローラの 2 つの使い方がzehodn

- **PHP 組み込みサーバ**（ルータスクリプトとして）

  ```sh
  php -S 127.0.0.1:8899 src/TowerPhp/public/router.php
  ```

  `router.php` はドキュメントルートに実在するファイルだけを自分で返し、それ以外は `index.php` に委譲する。

- **Apache / mod_php**（共有ホスティングの配布先）

  `src/TowerPhp/public/` をドキュメントルートとして配置すれば、存在しないファイルへの要求はすべて `index.php` に入る。`index.php` は `$_SERVER` を読むだけで、パスの形には依存しない（`HttpRequest::fromGlobals()` が `REQUEST_URI` をパースする）。

### 5.4 SQLite データベースのパス（可変）

決定順:

1. 環境変数 **`TOWER_DATABASE_PATH`**
2. `src/TowerPhp/public/config.php` の `database_path`（Apache で環境変数を設定できない共有ホスト向け）
3. 既定値 **`data/tower.sqlite`**（リポジトリの `data/` 配下）

`TowerBootstrap::databasePath()` と `TowerBootstrap::defaultDatabasePath()` が実装。`data/` は `.gitignore` に追加した（DB ファイルを版本管理しないため）。

### 5.5 実装の追加（2 つ）

- `SqliteTokenRegistry::adopt()` — 値が既知のトークンを登録する。値そのものは最適化せず **SHA-256 ハッシュだけを保存**する（通常 `issue()` と同じ扱い）。テスト用タワーの種要用にだけ使う。
- `ILedgerRepository::recordClaimEpochOfTicket()` / `SqliteLedgerRepository::recordClaimEpochOfTicket()` — チケットの claim epoch を記録する。`ticket_domains.claim_epoch` 列はもともと存在したが、更新されることもなかった。仕様 3.5「フェンシングは claim_epoch（claim のたびに単調増加し、古い epoch の報告は受理しない）」のため、`DequeueService` が claim を作ったときにチケットへ epoch を記録するようにした（古い epoch では上書きしない）。

---

## 6. プロビジョニング（種別のしかた）

適合ハーネスの `StubTower`（`tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs`）と同じ **トークン名・スコープ・アクター** をミラーした。

| ノード | アクター | スコープ | トークン | スコープのドメイン |
|---|---|---|---|---|
| `node:full` | `actor:worker:mc` | full | `token-full` | （指定なし＝無制限） |
| `node:emulator` | `actor:worker:mc` | emulator | `token-emulator` | `018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61` |
| `node:sound` | `actor:worker:cue` | sound | `token-sound` | `018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61` |
| `node:external` | `actor:worker:tetra` | external | `token-external` | `018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61` |
| `node:frozen` | `actor:worker:tetra` | frozen | `token-frozen` | `018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61` |

`StubTower` の `ActorOf()`（`token-emulator` → `actor:worker:mc`、`token-sound` → `actor:worker:cue`、`token-external` → `actor:worker:tetra`、それ以外 → `actor:worker:mc`）と一致させている。`frozen` スコープは `StubTower` に無いが、ハーネスの `--scope-token frozen=token-frozen` が要求するので追加した。

**How to seed（手順）**:

```sh
# 1) 環境変数で種別の可否と DB パスを指定してサーバを起動する
TOWER_DATABASE_PATH="$PWD/data/tower-conformance.sqlite" \
TOWER_SEED=1 \
php -S 127.0.0.1:8899 src/TowerPhp/public/router.php

# 2) 適合ハーネスを実行する
dotnet run --project tests/conformance/ConformanceHarness -c Release -- \
  --base-url http://127.0.0.1:8899 --token token-full \
  --scope-token emulator=token-emulator --scope-token sound=token-sound \
  --scope-token external=token-external --scope-token frozen=token-frozen
```

種別の可否は `TOWER_SEED=1`（または `src/TowerPhp/public/config.php` の `seed`）で決める。**既定は off** なので、本番ホストが自動で種され provision されることはない（種は固定のアクタートークンを作るため）。種は冪等なので、同じ DB に対して何度走らせてもよい。

フィクスチャ側の `setup`（ドメインツリー・マイルストーン・チケット・キュー項目・ノード登録）は、ハーネンが各フィクスチャの `setup` を push する（`ConformanceRunner.PushSetupAsync`）。つまり状態は 2 つに分かれる。

- **ノード登録とアクタートークン** → 自分の種（`ConformanceSeed`）
- **リポジトリごとの台帳の状態** → ハーネスの `setup` push

---

## 7. 適合ハーネスの実行と結果

### 実行したコマンド

```sh
dotnet run --project tests/conformance/ConformanceHarness -c Release -- \
  --base-url http://127.0.0.1:8899 --token token-full \
  --scope-token emulator=token-emulator --scope-token sound=token-sound \
  --scope-token external=token-external --scope-token frozen=token-frozen
```

### 結果

```
conformance: 59/59 passed, 0 failed (target http://127.0.0.1:8899)
```

**失敗したケースは 1 つも無い。** 途中の経過（参考）:

| 段階 | 通過数 | 直した内容 |
|---|---|---|
| 初回 | 22/64 | Bug A・Bug B 修正後、記述子は読めるようになったが、`out_of_scope` で全滅 |
| 2 回目 | 36/59 | `full` スコープを無制限に、プレースホルダーのルートを削除、`exec()` のプレースホルダー不備を修正 |
| 3 回目 | 55/59 | 正本規則、凍結の除外、名前衝突規則、claim epoch の記録を追加 |
| 4 回目 | **59/59** | ノードのスコープを「指定したドメインそのもの」に、リース期限切れフックを時計の進行に相当する形に修正 |

**運用上の注意（重要）**: 適合実行は **新しい DB に対して** 行うこと。フィクスチャは各ケースで **固定の entry id** を push するため、同じ DB に対して二度流すと、1 度目に受理された entry が 2 度目には `duplicate` として判定され、5 ケースが落ちる（`push.accept.single_entry` / `push.accept.batch_mixed` / `queue.accept.role_target` / `queue.accept.actor_pool_target` / `rule.name_conflict.same_slug_different_parent_allowed`）。これは実装の不具合ではなく、**フィクスチャが「台帳はリポジトリごとの独立した状態を前提とする」こと**（コンプライアンス 2.2）に帰着する事情である。参照タワー（`StubTower`）も実行ごとに新しいインメモリ台帳を持つので、同じ扱いになる。したがって実行前に `rm -f data/tower-conformance.sqlite*` を実行する。

補助確認:

- `--self-test`（フィクスチャの自己検査）: `153/153 passed, 0 failed`
- `--verify-harness`（参照タワーと欠陥マトリクス）: 9 種（idempotency / hash / scope / authority / name / version / visibility / lease / epoch）すべて **detected**。参照タワーは全ケース通過
- レポート出力先: `artifacts/conformance-php.json`（`checked: 59, passed: 59, failed: 0`）

---

## 8. 実装が §7 の暫定決定と食い違っていた箇所

§7 に列挙されていた 7 項目は、**最初から実装は従っていた**（正規形・エラー形式・ヘッダ名・Queue 入口・可視性プローブ・リース期限切れフック・claim payload）。食い違いは **なく**、実装の修正は不要だった。

ただし §7 の外側で、適合フィクスチャ（=物差し）が要求する挙動と実装が食い違っていた箇所があり、**実装側を直した**。5 箇所以下。

### 8.1 正本規則（`Application/Push/PushService.php`）

**従来の挙動**: エントリの `payload.authority_repository` が **リポジトリ自身の名前**と一致するときだけ正本とみなしていた。

**食い違い**: 適合フィクスチャは `push.mewmew` / `pull.mewmew` / `queue.mewmew` / `dequeue.mewmew` / `rules.mewmew` といった **リポジトリごとの台帳**に push する（コンプライアンス 2.2「各フィクスチャは自分のリポジトリを持つ」）が、ツリーが宣言する正本は `cscp.mewmew` である。よって該当のエントリが `not_authoritative` で弾かれていた。

**直し方**: 正本の判定を「そのドメイン自身」→「**このリポジトリが保持するツリーの根が宣言する正本**」の 2 条件にした（`holdsAuthority()`）。根拠はドメイン設計 1.3.1「任意のドメインノードについて、正本であるリポジトリはちょうど 1 つ」と 1.2「ノードのスコープは、そのノードが接続するリポジトリのスコープの部分集合」であり、**ツリー全体を持つリポジトリが根の正本を引き継ぎ、委譲先（`sound.mewmew` / `external.mewmew`）へ渡されたドメインだけ別リポジトリのもの**になる。フィクスチャの期待（`cscp.mewmew` 配下は受理、`sound.mewmew` / `external.mewmew` 配下は `not_authoritative`）と一致する。

### 8.2 凍結ドメインの判定（`Application/Push/PushService.php`）

**従来の挙動**: 凍結ドメインのエントリを kind に関係なくすべて `domain_frozen` で弾いた。

**食い違い**: 適合フィクスチャの `setup` は **凍結ドメインの Ticket（TOWER-0003）を push する**。ハーネスの `PushSetupAsync` は setup の却下を失敗として扱うので、setup が丸ごと落ちていた。

**直し方**: `domain` と `ticket` の kind を凍結判定から除外した。根拠はドメイン設計 4.3「対象部分木への新規エントリの Push は却下する」（新規エントリであって，既存の Ticket の登録ではない）と、タワーのツリーが読めるままである必要があること（`StubTower` も同じ除外をしている）。

### 8.3 名前衝突規則（`Application/Push/PushService.php` + `Infrastructure/Persistence/SqliteLedgerRepository.php`）

**従来の挙動**: `domain` エントリは **子ドメインの slug** だけと突き合わせ、`milestone` エントリは **同一ドメインの milestone slug** と突き合わせていた。

**食い違い**: ドメイン設計 3.3 の衝突禁止は「**同一ノードの配下で、子ドメインの slug と milestone の slug の重複**」だけを禁じている。実装は 2 つの誤りを持っていた。

1. `domain` エントリが **同一ノードの milestone slug** を見なかった → `push.reject.name_conflict.domain_vs_milestone` が `domain_frozen` になっていた
2. `milestone` エントリが **同一ノードの子ドメイン slug** を見ず、かつ **別 milestone と同 slug** を衝突扱いにしていた → `rule.name_conflict.same_slug_different_parent_allowed`（別ノードの同 slug milestone は受理されるべき）が `name_conflict` になっていた

**直し方**: 名前衝突の判定を kind で分けた。

- `domain`: 親ノードの **子ドメイン slug** ∪ **milestone slug** と衝突すれば `name_conflict`
- `milestone`: 自ノードの **子ドメイン slug** と衝突すれば `name_conflict`（同一ノードの milestone 同士は衝突ではない）

`SqliteLedgerRepository::slugsUnder()` は子ドメインの slug のみを返す（元の `kind = DOMAIN` 条件に戻した）。`milestoneSlugsOf()` は従来どおり同一ドメインの milestone slug を返す。両者を `PushService::nameConflict()` が kind に応じて使い分ける。

### 8.4 ノードのスコープの包含関係（`Domain/Scope/Scope.php`）

**従来の挙動**: `Scope::covers()` はスコープ要素を **部分木込み**（要素自身とその下位）で判定していた（ドメイン設計 1.1「各要素は『そのノードを頂点とする部分木すべて』を含む」）。

**食い違い**: 適合フィクスチャは **ノードのスコープは担当ドメインだけ**を期待している。

- `pull.scoped.entry_derived_from_ticket`: emulator スコープの pull に sound ドメインの ticket（TOWER-0002）が **現れない** ことを要求（sound は emulator の **子** なので、部分木込みだと現れてしまう）
- `rule.scope.pull.includes_in_scope`: emulator スコープの pull に sound ドメイン（`018f4c2a-2222-…`）の domain エントリが **現れない** ことを要求
- `rule.scope.pull.includes_ancestor_domain_entries`: sound スコープの pull に emulator ドメインの **ticket は現れない**（domain エントリは現れる）

**直し方**: `Scope::covers()` を「スコープが **名前で列挙したドメインそのもの** を含むか」に変えた。根拠はドメイン設計 1.2「**ノードのスコープ**は、そのノードが接続するリポジトリのスコープの**部分集合**である。… ワーカーのノードには担当ドメインだけ」——ノードのスコープは「担当ドメインの集合」であって部分木展開ではない。部分木込みの指定は **リポジトリ記述子**の `scope_domain_ids`（1.2「全ドメインを含む場合はルートノードの domain_id 1 つで表す」）側の性質であり、本章の `Scope` はノードのスコープを表す。

祖先ノードの `domain` エントリを，ツリーの骨格として配る規則（`deliversDomainEntry()`）は変えないので，ドメイン設計 2.3 の「スコープの祖先ノードの domain エントリは常に配信する」は保たれている。

### 8.5 リース期限切れのフック（`Infrastructure/Persistence/SqliteLedgerRepository.php`）

**従来の挙動**: `expireLeases()` は `expires_at <= now` の lease だけを期限切れにした。ホストの時計は実際の現在時刻なので、**まだ満期に達していない lease は一切期限切れにならず**、フックは何もしない。

**食い違い**: `dequeue.lease_expired.item_returns` は「期限切れの lease がキューへ戻り、**claim epoch が進む**」ことを要求していた。lease が失効しないと epoch が進まず、`stale_claim_epoch` の検査も効かない。

**直し方**: フックを「**タワーの時計が lease duration だけ進んだ**」相当にした。すなわち期限切れの判定基準を `now + Lease::DURATION_SECONDS` にした。根拠は仕様 3.5「期限切れのリースは自動でキューへ戻る」と 4.3「リース期限の判定はタワーの時計を正とする」。ホストの時計そのものは動かさない（共有ホストでは特権行程で壁時計を変えられない）ので、基準時刻を lease duration 分だけ先に進行させる実装にした。

---

## 9. §7 の確定とフィクスチャの版上げ

### 9.1 確定したもの（`docs/tower/conformance.md` 第 7 章）

第 7 章の表を「現時点で確定していないこと」から「**確定した事項**」へ書き換えた。7 項目すべてに **ID** を付け、各 ID の「根拠」「対応する仕様の節」を明記した。

| ID | 項目 |
|---|---|
| `tower-canonical-json-v1` | payload の正規形 |
| `tower-error-envelope-v1` | 応答のエラー形式 |
| `tower-version-header-v1` | 応答ヘッダの版名 |
| `tower-queue-endpoint-v1` | Queue のエンドポイント |
| `tower-visibility-probe-v1` | 可視性評価のプローブ |
| `tower-lease-expiry-hook-v1` | リース期限切れの起こし方 |
| `tower-claim-payload-v1` | claim の形式 |

7.1 節を足し、**確定の根拠**（適合スイートを PHP 実装が通ったこと。C# 実装が同じフィクスチャで通れば両実装に共通する物差しになる）と、**残る不確定**（lease-extend のパスと引数／権限表の細部／値の粒度）を書いた。7 項目は「応答の形」に限られるもので、規則そのもの（スコープの包含関係・正本規則・名前衝突禁止・評価順・リース duration）は基本仕様とドメイン設計が正本であり、第 7 章はそれらを置き換えないことも明記した。

3.1 節の「**この決定は暫定であり**」という記述も「**この決定は 1.1.1 で確定した**」へ書き換えた。

### 9.2 フィクスチャの版上げ（`tests/conformance/v1/`）

**1.1.0 → 1.1.1（PATCH）**。

版決めの根拠（同文書 5.2 の表）:

- ケースの追加なし
- 既存ケースのアサーションの意味の変更なし
- 正規形の規則の変更なし／アサーション演算子の意味の変更なし／ケースの削除なし／プローブの形式の変更なし

したがって **PATCH**（ケースの追加。既存のケースの意味が変わらない）に該当する。MINOR/MAJOR の要因は一つも発生していない。

**変えたもの**: 各フィクスチャファイルに `decided_items` ブロックを足し、そのファイルが体現する §7 の項目を **同じ ID** で記した（本文の ID とフィクスチャ側の ID は一致させる規約を 7 章に書いた）。これは **文書化の変更** であり、ケース・アサーション・正規形の規則には手を触れていない。

| ファイル | 追加した ID |
|---|---|
| `entries.canonical.json` | `tower-canonical-json-v1` |
| `push.golden.json` | `tower-error-envelope-v1`, `tower-version-header-v1` |
| `pull.golden.json` | `tower-error-envelope-v1`, `tower-version-header-v1` |
| `queue.golden.json` | `tower-queue-endpoint-v1`, `tower-error-envelope-v1`, `tower-version-header-v1` |
| `dequeue.golden.json` | `tower-lease-expiry-hook-v1`, `tower-claim-payload-v1`, `tower-error-envelope-v1`, `tower-version-header-v1` |
| `rules.cases.json` | `tower-visibility-probe-v1` |

`manifest.json` の `conformance_version` と全フィクスチャファイルの `conformance_version` を 1.1.1 に揃え、**manifest の各ファイルの sha256 を再計算**した（`tools/bump_conformance_fixture_version.py` に手順を残す）。

再計算後の digest:

| ファイル | sha256 |
|---|---|
| `entries.canonical.json` | `c5f3922a45aa5b2c0c754abb865a71b3f307b31dd10a455e815929b427e64906` |
| `push.golden.json` | `2c7d75a459d92a6571d88fd2e52dcd7dc8be57e37e664b50d0dbc8de7eb1ff0f` |
| `pull.golden.json` | `4302acdf1a5589cf0942b2083aed144d57f1d1c657b15312576e6970da03a20a` |
| `queue.golden.json` | `dae983b3dce89e7eae022a7a736586a8212d14827c91bc1f09587e599861cf25` |
| `dequeue.golden.json` | `a6c8347a7281e6c6c276e8cad0154a4373fd75ed5cf58b4d2e0503b9fc3603cf` |
| `rules.cases.json` | `0340279adc21e0aafcc8e682e4224eda90975e5807d722880ff7a096b0698639` |

### 9.3 手順（5.3 の 8 ステップ）

1. 影響の特定 → 各 `decided_items` の `decided_in` は `conformance.md#第7章`、既存 `spec_refs` は据え置き（該当なしなし）
2. 版の決定 → PATCH（1.1.1）
3. 決定の記録 → 第 8 章 改訂履歴に 1.1.1 の行を追加
4. 正本の更新 → `docs/tower/TOWER_spec.md` と `docs/tower/TOWER_domain_design.md` は **変更していない**（指示書で禁止）。7 項目はいずれも応答の形であり、正本の改訂を要するものではなく、対応する節は第 7 章の「対応する仕様の節」列に記した
5. フィクスチャの更新 → 上記のとおり、manifest の digest も再計算
6. 自己検査 → `--self-test` 153/153 通過
7. 回帰 → `--verify-harness` 通過（参照タワーは全ケース通過、9 欠陥すべて検出）
8. レビュー → 監査者の差分確認待ち（**本チケットでは commit / push / merge をしていない**）

---

## 10. 変更したファイルの一覧

### 新規（PHP 実装のエントリポイント）

- `src/TowerPhp/Bootstrap/Autoloader.php`
- `src/TowerPhp/Bootstrap/TowerBootstrap.php`
- `src/TowerPhp/Bootstrap/Seed/SeedPlan.php`
- `src/TowerPhp/Bootstrap/Seed/ConformanceSeed.php`
- `src/TowerPhp/Infrastructure/Time/SystemClock.php`
- `src/TowerPhp/public/index.php`
- `src/TowerPhp/public/router.php`
- `src/TowerPhp/public/config.php`

### 変更（既存 PHP 実装）

- `src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php` — Bug A の修正、`exec()` のプレースホルダー不備 2 箇所、プレースホルダールート削除、claim epoch の記録、lease 期限切れフック、`slugsUnder()` の条件
- `src/TowerPhp/Infrastructure/Persistence/SqliteRepositoryRegistry.php` — Bug B の修正、`rowOf()` / `toDescriptor()` / `decodeList()` の追加
- `src/TowerPhp/Infrastructure/Persistence/SqliteTokenRegistry.php` — `adopt()` の追加
- `src/TowerPhp/Application/Push/PushService.php` — 正本規則、凍結の除外、名前衝突規則
- `src/TowerPhp/Application/Dequeue/DequeueService.php` — claim epoch の記録
- `src/TowerPhp/Domain/Scope/Scope.php` — `covers()` の包含関係
- `src/TowerPhp/Domain/Repositories/ILedgerRepository.php` — `recordClaimEpochOfTicket()` の宣言

### 変更（ドキュメントとフィクスチャ）

- `docs/tower/conformance.md` — 第 7 章の書き換え、3.1 節の記述、第 8 章 改訂履歴、第 9 章 参照、冒頭の現状版
- `tests/conformance/v1/*.json`（6 ファイル）— `conformance_version` と `decided_items`
- `tests/conformance/v1/manifest.json` — `conformance_version` と 6 件の sha256
- `.gitignore` — `data/` を追加（DB ファイルを版本管理しない）
- `tools/bump_conformance_fixture_version.py` — 版上げと digest 再計算の手順（記録用）

### 変更（指示書で禁止されたもの）

- `docs/tower/TOWER_spec.md` — **変更していない**
- `docs/tower/TOWER_domain_design.md` — **変更していない**

---

## 11. 残っている課題

1. **C# 実装との突合がまだ行われていない。** コンプライアンス 6.1 の（c）ハイブリッド運用では、C# 実装 出現後に PHP の出力と突合し、差分を仕様へ還元する手順が残っている。7 項目の確定は「PHP 実装が適合スイートを通った」ことが根拠であり、**C# 実装が通れば** 両実装に共通する物差しとして確定したことになる。C# 実装の担当者はこの 7 ID を意識したうえで実装すること。
2. **正本規則の実装は、本文では「ツリーの根が宣言する正本」という解釈に寄せた。** ドメイン設計 1.3.1 は「正本の宣言は `authority_domain_ids` への登録」と書いている。実装は `authority_domain_ids` ではなく **domain エントリの `authority_repository`** を見ている（リポジトリ記述子側は `authority_domain_ids` を持つがPush 判定には使っていない）。記述子の `authority_domain_ids` を正本の宣言として使う形に整理する余地はあり、**C# 実装との突合で差分が出た場合はここを先にそろえる**。
3. **ノードのスコープの集合性合今回変更した。** 8.4 のとおり、リポジトリ記述子の `scope_domain_ids`（部分木込み）とノードの `scope_domain_ids`（集合）で意味が分かれる。ドメイン設計 1.1/1.2 の文言に明示的な区別が無いため、**仕様側の文言を整理するチケット**が要る可能性がある（今回は `docs/tower/TOWER_domain_design.md` を触らない指示に従い、報告に留めた）。
4. **リース期限切れのフックは「基準時刻を lease duration 進める」方式。** 塔の時計そのものを動かせる設計（`IClock` のテスト実装を注入する方式）にすれば、より素直になる。現状は実装が最小であることを優先した。
5. **`SqliteTokenRegistry::adopt()` は 种用の公開メソッドとして残っている。** 本番経路から到達不能（種は `TOWER_SEED`/`config.php` の `seed` が on のときだけ）だが、本番前に別クラスへ分離することを推奨する。
6. **適合実行は新しい DB に対して行う必要がある。** フィクスチャは固定の entry id を push するため、同じ DB に対して二度流すと 5 ケースが `duplicate` で落ちる。**C# 実装も同じ条件**（実行ごとに新しい台帳）で検証すること。これは実装側のバグではなく、検証手順側の注意である。C# 側の担当者に引き継ぐ。
7. **PHP 8.3.37 / SAPI apache2handler での実地確認はできていない。** 実行環境には PHP 8.6.0 (cli) しかなく、apache2handler の実機検証は **未実施**。フロントコントローラは `$_SERVER` のみに依存する形にしてあるが、実機での確認は 残っている。

---

## 12. 検証コマンド（再現用）

```sh
# 0) 前提: php 8.3 以上、pdo_sqlite あり、dotnet 10 あり

# 1) フィクスチャの自己検査（タワー不要）
dotnet run --project tests/conformance/ConformanceHarness -c Release -- --self-test

# 2) ハーネス自体の検証（参照タワーを使う）
dotnet run --project tests/conformance/ConformanceHarness -c Release -- --verify-harness

# 3) PHP タワーを起動する（種別込み）
#    適合実行は新しい DB に対して行う（固定の entry id を push するため）
rm -f data/tower-conformance.sqlite*
TOWER_DATABASE_PATH="$PWD/data/tower-conformance.sqlite" \
TOWER_SEED=1 \
php -S 127.0.0.1:8899 src/TowerPhp/public/router.php &

# 4) 適合実行
dotnet run --project tests/conformance/ConformanceHarness -c Release -- \
  --base-url http://127.0.0.1:8899 --token token-full \
  --scope-token emulator=token-emulator --scope-token sound=token-sound \
  --scope-token external=token-external --scope-token frozen=token-frozen \
  --report artifacts/conformance-php.json --verbose

# 5) 構文検査
find src/TowerPhp -name '*.php' -exec php -l {} \;
```

以上。
