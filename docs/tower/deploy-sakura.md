# TOWER 塔の Sakura への本番配置手順 (MCT-0026, TOWER-5)

- 対象: TOWER-M1（オンライン MeOwVERsE）の PHP タワーの **Sakura 共有ホストへの本番配置**。
- 正本: [基本仕様 v1.0](TOWER_spec.md) と [ドメイン設計 companion](TOWER_domain_design.md)。この文書は **運用手順** を定める。仕様そのものは変えない。
- 対象実装: `src/TowerPhp/`（**この手順では変更しない**）。
- 対象ツール: `tools/provision_production.php`、`tools/deploy/sakura/`、`tools/tower_backup.sh`。
- 現状: **手順と道具はローカルで検証済み**。**本番配置そのもの（サーバーアクセス・秘密情報・実地確認）は監査者の担当**。第 11 章の実測欄は空欄であり、監査者が記入する。

---

## 1. この文書が定めるもの

1. 本番配置の前提条件（2026-12-14 までに用意済み）。
2. 配置後のレイアウト（ドキュメントルート、应用ツリー、データベースの位置）。
3. 配置の各手順（同期、権限、プロビジョニング）。
4. 確認の各手順（HTTPS フロント、API、kk 往復）。
5. バックアップと復元の手順。
6. 巻き戻しの手順。
7. **監査者が記入する実測欄**（第 11 章）。

この文書は **手順書** であり、仕様の追加でも変更でもない。規則そのものは基本仕様とドメイン設計が正本である。

---

## 2. 前提条件

| 項目 | 状態 | 備考 |
|---|---|---|
| DNS | **2026-12-14 までに用意済み** | `cscp.meowverse.poppo.farm` が Sakura 共有ホストの IP を向く |
| SSL 証明書 | **2026-12-14 までに用意済み** | 共有ホストの HTTPS。`https://cscp.meowverse.poppo.farm/` |
| ドキュメントルート | **2026-12-14 までに用意済み** | `~/www/cscp.meowverse.poppo.farm` |
| PHP | 8.3 以上 | `php -v` で確認する。SQLite 拡張（`pdo_sqlite`）が有効であること |
| 配置の経路 | **SSH 鍵（PoppoMac 側）** | `ssh -i ~/.ssh/sakura-cyancobra6 cyancobra6@cyancobra6.sakura.ne.jp` |
| rsync | ローカルに / ホストに | `rsync -a --delete` を使う |

**前提の確認**

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
ssh -i ~/.ssh/sakura-cyancobra6 cyancobra6@cyancobra6.sakura.ne.jp \
  'php -v; php -m | grep -i sqlite; ls -ld ~/www/cscp.meowverse.poppo.farm'
```

`php -m` に `pdo_sqlite` と `sqlite3` が含まれること。含まれない場合、**この手順は続行しない**（タワーは SQLite が要る）。

---

## 3. 配置後のレイアウト

```
/home/cyancobra6/
├── apps/
│   └── meowverse/                       ← アプリケーションツリー（リポジトリ相対の配置を保つ）
│       ├── src/
│       │   └── TowerPhp/
│       │       ├── Bootstrap/  Domain/  Application/  Infrastructure/  Presentation/
│       │       └── public/
│       │           ├── index.php       ← 本物のフロントコントローラ（ Towers の入口）
│       │           ├── config.php      ← データベースパスの既定値
│       │           └── router.php      ← PHP ビルトインサーバ用（本番では使わない）
│       └── data/
│           ├── tower.sqlite            ← データベース（**ウェブルートの外**）
│           └── cache/                  ← フロント射影のキャッシュ（**ウェブルートの外**／§5.12）
└── www/
    └── cscp.meowverse.poppo.farm/      ← ドキュメントルート（**塔を持たない**）
        ├── index.php                   ← シム（本物のフロントコントローラを require するだけのもの）
        └── .htaccess                   ← ドキュメントルートの規則
```

### 3.1 データベースのパスの算術

`src/TowerPhp/public/config.php` は `$repositoryRoot = dirname(__DIR__, 3)` でルートを求める。配置後では:

```
dirname("/home/cyancobra6/apps/meowverse/src/TowerPhp/public", 3)
  = /home/cyancobra6/apps/meowverse
```

したがって既定のデータベースパスは:

```
/home/cyancobra6/apps/meowverse/data/tower.sqlite
```

**ウェブルートの外**である（`~/www/` の下ではない）。`TowerBootstrap::repositoryRoot()` も `dirname(__DIR__, 3)` で同じルートを算出するので、**設定ファイルとブートストラップは一致する**（ローカルの検査で実測済み。`tools/test_deploy_sakura.sh` の第 2 段）。

### 3.2 ドキュメントルートの役割分担

| 場所 | 持ち物 | 役割 |
|---|---|---|
| `~/www/cscp.meowverse.poppo.farm/` | `index.php`（シム）と `.htaccess` のみ | **入口だけ**。塔の実体を持たない |
| `/home/cyancobra6/apps/meowverse/src/TowerPhp/` | 塔の実装 | シムが require する先 |
| `/home/cyancobra6/apps/meowverse/data/` | SQLite データベースとフロント射影のキャッシュ（`cache/`） | ウェブルートの外 |

ドキュメントルートを塔の実体で埋めないのは、**実装の更新と公開を分離**するためである。公開の判断はドキュメントルートの 2 ファイルだけで済み、ロールバックも 2 ファイルだけで済む（第 10 章）。

---

## 4. 配置の道具

| ファイル | 役割 |
|---|---|
| `tools/provision_production.php` | 本番塔のプロビジョニング。適合シードを **使わない** |
| `tools/deploy/sakura/index.php` | ドキュメントルートのシム |
| `tools/deploy/sakura/.htaccess` | ドキュメントルートの規則（書き換えと `*.sqlite*` の拒否） |
| `tools/tower_backup.sh` | バックアップ（`full` / `diff` / `restore`） |
| `tools/tower_backup_replay.php` | 差分パッチの再生（`tower_backup.sh` が呼ぶ補助。**差分の適用に塔自身の append 操作を使う**） |
| `tools/test_provision_production.sh` | 本番プロビジョニングのローカル検査 |
| `tools/test_deploy_sakura.sh` | 配置レイアウトのローカル検査 |
| `tools/test_tower_backup.sh` | バックアップのローカル検査 |
| `tools/test_front_cache.sh` | フロント射影のキャッシュのローカル検査（TOWER-10-FRONT-CACHE） |
| `tools/measure_front_cache.sh` | フロントの応答時間の実測（**キャッシュあり／なし**） |
| `tools/build_benchmark_ledger.php` | 本番と同じ規模（912 エントリ）の台帳の生成 |

ローカルの検査は `tools/out/` を使う。`tools/out/` は `.gitignore` に入れてあり（**成果物は追跡しない**）。

---

## 5. 配置手順

### 5.0 ホストへ入る

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
ssh -i ~/.ssh/sakura-cyancobra6 cyancobra6@cyancobra6.sakura.ne.jp
```

以下 5.1 以降のコマンドは **ホストの中** で実行する。作業ディレクトリは `~` とする。

### 5.1 ロールバック用の退避（配置の前）

**既存のドキュメントルートを退避する**。第 10 章のロールバックがこれを使う。

```sh
cd ~ && \
STAMP=$(date -u '+%Y%m%dT%H%M%SZ') && \
mkdir -p ~/rollback/${STAMP} && \
cp -a ~/www/cscp.meowverse.poppo.farm/. ~/rollback/${STAMP}/ && \
echo "the previous document root is in ~/rollback/${STAMP}" && \
ls -la ~/rollback/${STAMP}
```

`~/rollback/${STAMP}/` は**監査者が記入した実測値**と照合する（§11.3）。

### 5.2 アプリケーションツリーを作る

```sh
cd ~ && \
mkdir -p ~/apps/meowverse/data && \
echo "the application tree is at ~/apps/meowverse"
```

### 5.3 塔の実装を同期する

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rsync -a --delete --exclude '*.sqlite*' \
  src/TowerPhp/ \
  cyancobra6@cyancobra6.sakura.ne.jp:apps/meowverse/src/TowerPhp/
```

- `--delete` によって、ホスト側の古いファイルが残らない。
- `--exclude '*.sqlite*'` によって、**開発用のデータベースがホストへ落ちることを防ぐ**。

**ホスト側での確認**

```sh
cd ~ && \
ls apps/meowverse/src/TowerPhp/ && \
ls apps/meowverse/src/TowerPhp/public/ && \
test ! -e apps/meowverse/data/tower.sqlite && echo "the tree holds no database yet"
```

### 5.4 ドキュメントルートを同期する

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rsync -a --delete \
  tools/deploy/sakura/index.php \
  tools/deploy/sakura/.htaccess \
  cyancobra6@cyancobra6.sakura.ne.jp:www/cscp.meowverse.poppo.farm/
```

**`--delete` は注意を要する**。ドキュメントルートに別のファイル（`index.html` など）がある場合は、**先に 5.1 の退避 made であることを確かめてから**実行する。

### 5.5 権限

```sh
cd ~ && \
chmod 0755 apps apps/meowverse apps/meowverse/src apps/meowverse/src/TowerPhp && \
chmod 0755 www/cscp.meowverse.poppo.farm && \
chmod 0644 www/cscp.meowverse.poppo.farm/index.php && \
chmod 0644 www/cscp.meowverse.poppo.farm/.htaccess && \
find apps/meowverse/src -type d -exec chmod 0755 {} + && \
find apps/meowverse/src -type f -exec chmod 0644 {} + && \
echo "the permissions are set"
```

- アプリケーションツリーは **所有者 `cyancobra6` が書き**、**Web サーバのユーザー（`www-data` 等）は読み** のみ。データベースは `0600`（§5.7）。
- ドキュメントルートの `index.php` は **0644**。Web サーバは読むだけでよい。

### 5.6 プロビジョニング（**一発・冪等ではない**）

プロビジョニングの道具はリポジトリの `tools/` にあるので、**ホストにも道具を同期する**。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rsync -a --delete \
  tools/provision_production.php \
  tools/tower_backup.sh \
  tools/tower_backup_replay.php \
  cyancobra6@cyancobra6.sakura.ne.jp:apps/meowverse/tools/
```

（`tools/` ディレクトリがなければ、ホスト側で先に `mkdir -p apps/meowverse/tools` する。）

**ホスト側でのプロビジョニング**

```sh
cd ~ && \
mkdir -p ~/apps/meowverse/tools && \
php ~/apps/meowverse/tools/provision_production.php \
  ~/apps/meowverse/data/tower.sqlite \
  ~/apps/meowverse/data/secrets.json
```

**期待される出力（名前は出るが、値は出ない）**

```
The production tower is provisioned.
repository: cscp.mewmew
  root domain: <uuid>
actors:
  node:cscp-boss  actor=actor:boss  role=boss  token=<written to the secrets file>
  node:cscp-mint  actor=actor:top-auditor:mint  role=top-auditor  token=<written to the secrets file>
  node:cscp-node  actor=actor:worker:cscp  role=worker  token=<written to the secrets file>
front account:
  boss  user_id=user:boss  role=boss  password=<written to the secrets file>
secrets: <path> (mode 0600, the values are not printed)
```

**プロビジョニングがすること**（適合シードと**決定的に違う**）:

| もの | 内容 |
|---|---|
| リポジトリ | `cscp`（`cscp.mewmew`）と、そのルートドメイン |
| アクタ | `boss`（ロール `boss`）、`mint`（ロール `top-auditor`）、`cscp-node`（ノード用アクタ） |
| アクタトークン | アクタごとに 1 個、256 bit（`random_bytes`）、**DB には SHA-256 ハッシュだけ** |
| フロントアカウント | `boss` 1 個、**ランダムな強パスワード**、**ハッシュだけ**で保存 |
| **入らないもの** | 適合ノード、適合トークン（`token-full` など）、`front.mewmew` のテストデータ、pull/queue/dequeue のテストデータ、**他のリポジトリ** |

**プロビジョニングは冪等ではない**。既存のリポジトリまたはアクタのあるデータベースに対して走らせると、**はっきりと失敗する**（終了コード 1）。既存の状態へ併合することはしない。
### 5.7 秘密情報とデータベースの権限

```sh
cd ~ && \
chmod 0600 ~/apps/meowverse/data/tower.sqlite && \
chmod 0600 ~/apps/meowverse/data/secrets.json && \
ls -la ~/apps/meowverse/data/
```

**秘密情報ファイルは `0600`**（所有者のみ読み書き）。**このファイルの扱いは監査者の責任**であり、**リポジトリへ戻さない**。

### 5.8 Apache の再読み込み（必要なら）

```sh
cd ~ && \
ls ~/apps/meowverse/data/tower.sqlite && \
echo "the database is in place"
```

共有ホストでは Apache は常駐している。**.htaccess を置いたことで設定の読み直しが要る**場合がある。

```sh
# 共有ホストの Apache を再起動できるなら（できない場合スキップ）
# sudo apachectl graceful 2>/dev/null || sudo service httpd reload 2>/dev/null || true
```

### 5.9 シードが **OFF** であることを確かめる

```sh
cd ~ && \
php -r '
require "/home/cyancobra6/apps/meowverse/src/TowerPhp/Bootstrap/Autoloader.php";
(new MeOwVERsE\TowerPhp\Bootstrap\Autoloader("/home/cyancobra6/apps/meowverse/src/TowerPhp"))->register();
printf("seeding asked for: %s\n", MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap::seedingAsked() ? "YES" : "no");
printf("database path: %s\n", MeOwVERsE\TowerPhp\Bootstrap\TowerBootstrap::databasePath());
'
```

**期待される出力**

```
seeding asked for: no
database path: /home/cyancobra6/apps/meowverse/data/tower.sqlite
```

`seeding asked for: YES` になった場合、**停止する**。`TOWER_SEED` 環境変数と `config.php` の `seed` を調べる。

### 5.10 索引の適用（内容単位の冪等 / TOWER-9-REPUBLISH-PHP）

塔の**内容単位の冪等**（同じ kind・同じ同一性キー・同じ content hash の再 publish を新しいエントリにしない）は、台帳全体を照合する（設計 第10章 D-8「全履歴」と比較する）。照合のたびに台帳を走らせないために、`entries` に索引が要る。

**索引**:

```sql
CREATE INDEX IF NOT EXISTS entries_by_identity
    ON entries (repository, kind, domain_id, ticket_id, sha256);
```

**索引はデータを変えない**。行の追加も削除も更新もせず、**索引の追加だけ**をする（設計 第11章 11.4「付随の移行（index 作成のみ、データ変換は不要）」）。**既存のエントリ（現在の 570 件。リセット前の 872 を含む）は消さない**（設計 第11章 11.3）。

**手順**（**ホストの中**で実行する）:

```sh
cd ~ && \
sqlite3 ~/apps/meowverse/data/tower.sqlite \
  "CREATE INDEX IF NOT EXISTS entries_by_identity ON entries (repository, kind, domain_id, ticket_id, sha256);" && \
sqlite3 ~/apps/meowverse/data/tower.sqlite \
  "SELECT name FROM sqlite_master WHERE type='index' AND name='entries_by_identity';" && \
sqlite3 ~/apps/meowverse/data/tower.sqlite "SELECT COUNT(*) FROM entries;" && \
echo "the index is in place"
```

**期待される出力**

```
entries_by_identity
570
the index is in place
```

**確認すること**:

- `entries_by_identity` が 1 行で返ること。返らなければ**索引の適用が足りていない**ので、上の `CREATE INDEX` をもう一度走らせる。
- エントリ数が配置前と**同じ**であること。**違うなら、索引の適用がデータを変えた**ので、**ロールバック手順（§10.4）**で戻す。

**索引は塔が起動したときにも付く**:

塔の実装（`src/TowerPhp/`）は `TowerDatabase` の起動時に索引を**不足分だけ**作る（`CREATE INDEX IF NOT EXISTS`）。したがって**新しい実装を配置して塔を起動すれば、索引は自動的に付く**。上の手順は**索引を先に作りたいとき**（塔を止めずに済ませたいとき）のもの。

**戻す手順**（索引だけなので**データの損失はない**）:

```sh
cd ~ && \
sqlite3 ~/apps/meowverse/data/tower.sqlite "DROP INDEX IF EXISTS entries_by_identity;" && \
echo "the index is dropped"
```

### 5.11 段階の列の追加（TOWER-11-DISCLOSURE-STAGES）

`front_accounts` に**段階（stage）**の列が足る。段階は**閲覧者の属性**であって台帳のエントリではないので、**データの変換は要らない**：既存の行はそのまま残り、段階を持たない行は**段階 1** として読まれる。

**追加されるもの**:

```sql
ALTER TABLE front_accounts ADD COLUMN stage TEXT;
```

- `stage` は **TEXT**（`'1'` / `'2'` / `'3'`）。**NULL** は**段階 1**。
- 既存の行は**一切変わらない**。行の追加も削除も更新も**しない**（列の追加だけをする）。
- 塔の実装（`src/TowerPhp/`）は `TowerDatabase` の起動時にこの列を**不足分だけ**足す（`PRAGMA table_info('front_accounts')` で見て、無いときだけ `ALTER TABLE`）。したがって**新しい実装を配置して塔を起動すれば、列は自動的に付く**。

**手順**（**ホストの中**で実行する。**任意**。塔を起動すれば足りる）:

```sh
cd ~ && \
sqlite3 ~/apps/meowverse/data/tower.sqlite "PRAGMA table_info(front_accounts);" && \
sqlite3 ~/apps/meowverse/data/tower.sqlite \
  "ALTER TABLE front_accounts ADD COLUMN stage TEXT;" && \
sqlite3 ~/apps/meowverse/data/tower.sqlite "PRAGMA table_info(front_accounts);" && \
sqlite3 ~/apps/meowverse/data/tower.sqlite "SELECT COUNT(*) FROM front_accounts;" && \
echo "the stage column is in place"
```

**確認すること**:

- `PRAGMA table_info(front_accounts)` に `stage` が 1 行で出ること。出なければ**列の追加が足りていない**ので、上の `ALTER TABLE` をもう一度走らせる。
- **アカウントの行数が配置前と同じ**であること。**違うなら、追加がデータを変えた**ので、**ロールバック手順（§10.4）**で戻す。

**戻す手順**（列の追加は**データの損失がない**。列は**NOT NULL ではない**ので、既存の行は残る）:

```sh
cd ~ && \
sqlite3 ~/apps/meowverse/data/tower.sqlite \
  "ALTER TABLE front_accounts DROP COLUMN stage;" && \
echo "the stage column is dropped"
```

> **注**: `DROP COLUMN` は SQLite 3.35 以降の版でだけ使える。**older な版**では、`front_accounts` を**別名**に**コピー**して**入れ替える**（§10.4 の手順）。

**段階を持つアカウントの登録**（§5.11 の**後**にやる）:

段階は**管理者**が**利用者管理**で付け替える（`POST`/`PATCH /api/v1/users` の `stage` メンバ）。**本番の規則は変更しない**（規則が `full_open` のままで、匿名がバイタルになるだけ）。

```sh
# 段階 2（支援者）のアカウント，注册する
curl -s -X POST "https://<host>/<repo>.mewmew/api/v1/users" \
  -H "Authorization: Bearer <front-session-token>" \
  -H "Content-Type: application/json" \
  --data-binary '{"user_name":"supporter","password":"...","role":"viewer","stage":"2"}'
```

### 5.12 フロント射影のキャッシュの置き場（TOWER-10-FRONT-CACHE）

フロントは**射影**（同一性集約と開示レベルの評価の結果）を **head watermark を鍵に**キャッシュする。台帳は追記型なので、**head watermark が動かない限り射影は変わらない**。キャッシュは**射影のデータ**であって**描画済みの HTML ではない**（テーマ・文字サイズ・自動更新の選択肢は Cookie 由来で閲覧者ごとに違うため）。

- **置き場**: `~/apps/meowverse/data/cache/`（**ウェブルートの外**）。
- **作るもの**: ディレクトリ 1 つ。**塔が足りなくなったときに作る**ので、配置時点では作る**必要がない**（§5.12.1）。
- **設定**: 環境変数 `TOWER_CACHE_PATH` で置き場を変えられる。**`off` を入れるとキャッシュが全面的に止まる**（障害時の切り分け用）。
- **書き込み**: 一時ファイル＋rename の原子的な形。**壊れたキャッシュを読んだ場合はキャッシュ無しとして作り直す**（fail-soft。**キャッシュの不具合でページが落ちてはならない**）。
- **掃除**: **TTL は使わない**。**無効化は watermark のみ**で、古い watermark のキャッシュは書き込みのときに掃除される（置き場が際限なく膨らまない）。

#### 5.12.1 置き場を作る（**任意**。塔が足りなくなったときでもよい）

```sh
cd ~ && \
mkdir -p ~/apps/meowverse/data/cache && \
chmod 0755 ~/apps/meowverse/data/cache && \
ls -ld ~/apps/meowverse/data/cache && \
echo "the cache directory is in place"
```

**期待される出力**

```
drwxrwxr-x 1 cyancobra6 cyancobra6 4096 ... /home/cyancobra6/apps/meowverse/data/cache
the cache directory is in place
```

> **注**: **この手順は任意**である。塔は起動時にこのディレクトリを**自分で作る**（`mkdir`）。ただし**権限を明示したほうが行儀がいい**。Web サーバのユーザーが `www-data` のとき、**Web サーバが書き込む必要**があるので、所有者は `cyancobra6` と同じにするか、**0666** にする（§5.12.2）。

#### 5.12.2 権限（**Web サーバが書き込む**）

**キャッシュは塔が書く**ので、**Web サーバのユーザーが書き込める**必要がある。

```sh
cd ~ && \
chmod 0775 ~/apps/meowverse/data/cache && \
chown -R cyancobra6:www-data ~/apps/meowverse/data/cache 2>/dev/null || \
  chown -R cyancobra6 ~/apps/meowverse/data/cache && \
ls -ld ~/apps/meowverse/data/cache && \
echo "the cache directory is writable by the web server"
```

**期待される出力**

```
drwxrwxr-x 2 cyancobra6 www-data 4096 ... /home/cyancobra6/apps/meowverse/data/cache
the cache directory is writable by the web server
```

**グループ `www-data` が無いとき**（`chown` が失敗したとき）は **0777** にする（**共有ホストの Apache は `www-data` でないことがある**）。

```sh
cd ~ && \
chmod 0777 ~/apps/meowverse/data/cache && \
ls -ld ~/apps/meowverse/data/cache
```

> **注**: キャッシュの中身は**射影のデータだけ**で、**秘密情報は含まれない**（射影は可視性で切られた読み専用のビューだから）。したがって**0777 でも危険はない**。ただし**0775** で足りるならそちらが好ましい。

#### 5.12.3 キャッシュが効いていることを確かめる

```sh
cd ~ && \
ls -1 ~/apps/meowverse/data/cache/ | head -5 && \
echo "the cache holds: $(ls -1 ~/apps/meowverse/data/cache/ | wc -l) file(s)"
```

**期待される出力**: フロントに 1 回アクセスした**後**なら、`projection-<sha256>.json` という名前のファイルが 1 個以上ある。

**キャッシュが**止まって**いない**ことの確認は、**応答時間**で見る（§6.9）。

#### 5.12.4 キャッシュを止める（障害時の切り分け）

```sh
cd ~ && \
# Apache の設定で環境変数を渡せないとき（共有ホストの多くはできない）は、
# キャッシュの置き場を空にすれば、キャッシュは読まれない
rm -f ~/apps/meowverse/data/cache/projection-*.json && \
echo "the cache is emptied"
```

**空にしたキャッシュは次のリクエストで作り直される**（**壊れてもページは落ちない**）。

**環境変数が渡せる環境**（Docker や systemd のとき）なら、`TOWER_CACHE_PATH=off` でキャッシュを**止められる**。

#### 5.12.5 キャッシュの**バックアップは要らない**

キャッシュは**台帳から作り直せる**（**純粋な関数**だから）。**バックアップに含めない**（§7.1）。**復元（§7.4）の後も、キャッシュは空のままでよい**。

---

## 6. 確認手順

### 6.1 HTTPS フロント

```sh
curl -sS -D - -o /dev/null "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json"
```

**期待される応答**

```
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
X-Tower-Front-View: public
X-Tower-Front-Provider: local
X-Tower-Front-Renderer: plain-html
```

**本文**（JSON 射影）

```sh
curl -sS "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json" | php -r '
$doc = json_decode(stream_get_contents(STDIN), true);
printf("repository: %s\n", $doc["repository"] ?? "?");
printf("domains:   %d\n", count($doc["domains"] ?? []));
'
```

#### 6.1.1 匿名のビューがバイタルであること（TOWER-11-DISCLOSURE-STAGES）

匿名の上限は **`full_closed`（バイタル）**である。規則が `full_open` のままであっても、匿名は**バイタルを超えるものを見ない**（設計 第5章 5.2）。したがって匿名の射影は**バイタルの 4 つ**だけを持ち、**ドメインもマイルストーンも一覧も**持たない。

```sh
curl -sS "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json" | php -r '
$doc = json_decode(stream_get_contents(STDIN), true);
$totals = $doc["totals"] ?? [];
printf("level:          %s\n", $doc["target"]["level"] ?? "?");
printf("domains:        %d\n", count($doc["domains"] ?? []));
printf("milestones:     %d\n", count($doc["milestones"] ?? []));
printf("items:          %d\n", count($doc["items"] ?? []));
printf("total:          %s\n", $totals["total"] ?? "?");
printf("completed:      %s\n", $totals["completed"] ?? "?");
printf("cancelled:      %s\n", $totals["cancelled"] ?? "?");
printf("clear_rate:     %s\n", $totals["clear_rate"] ?? "?");
printf("by_status:      %s\n", array_key_exists("by_status", $totals) ? "PRESENT" : "absent");
printf("by_milestone:   %s\n", array_key_exists("by_milestone", $totals) ? "PRESENT" : "absent");
printf("by_domain:      %s\n", array_key_exists("by_domain", $totals) ? "PRESENT" : "absent");
'
```

**期待される出力**:

```
level:          full_closed
domains:        0
milestones:     0
items:          0
total:          <数>
completed:      <数>
cancelled:      <数>
clear_rate:     <0 以上 1 以下>
by_status:      absent
by_milestone:   absent
by_domain:      absent
```

**確認すること**:

- `level` が **`full_closed`** であること。`summary_open` なら**更新が当たっていない**。
- `domains` / `milestones` / `items` が**すべて 0** であること。
- `clear_rate` が**ある**こと（**完了 ÷（総数 − 中止）**。分母が 0 なら `0`）。
- `by_status` / `by_milestone` / `by_domain` が**全部 absent** であること。**空配列ではない**——**キーごと無い**。

**段階を持つアカウントの確認**（§5.11 で登録したアカウント）:

```sh
curl -sS -H "Authorization: Bearer <front-session-token>" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json" | php -r '
$doc = json_decode(stream_get_contents(STDIN), true);
printf("level:      %s\n", $doc["target"]["level"] ?? "?");
printf("items:      %d\n", count($doc["items"] ?? []));
'
```

**期待される出力**: 段階 2 なら `progress_open` と `items: 0`、段階 3 なら `full_open` と `items: <数>`。

### 6.2 ブラウザでのフロント（HTML）

```sh
curl -sS -o /dev/null -w '%{http_code} %{content_type}\n' "https://cscp.meowverse.poppo.farm/cscp.mewmew"
```

**期待される応答**: `200 text/html; charset=utf-8`

### 6.3 API（トークンを使う）

**秘密情報から boss のトークンを読む**（値は標準出力に出さないこと）

```sh
cd ~ && \
BOSS_TOKEN=$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
foreach ($s["actor_tokens"] as $a) { if ($a["node_id"] === "node:cscp-boss") { echo $a["token"]; } }
' ~/apps/meowverse/data/secrets.json) && \
curl -sS -H "Authorization: Bearer ${BOSS_TOKEN}" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew/api/v1/pull?since=0" && \
echo
```

**期待される応答**: `{"entries":[],"head_watermark":0}` のような JSON（**200**）。

### 6.4 適合トークン類が **通らない** こと

**本番の塔に適合トークンがあってはならない**。確認する。

```sh
cd ~ && \
for TOKEN in token-full token-emulator token-sound token-external token-frozen token-boss token-auditor; do
    STATUS=$(curl -sS -o /dev/null -w '%{http_code}' \
      -H "Authorization: Bearer ${TOKEN}" \
      "https://cscp.meowverse.poppo.farm/cscp.mewmew/api/v1/pull?since=0")
    printf '%-16s HTTP %s\n' "${TOKEN}" "${STATUS}"
done
```

**期待される応答**: すべて **401**。

### 6.5 フロントのサインイン

```sh
cd ~ && \
PASSWORD=$(php -r '
$s = json_decode(file_get_contents($argv[1]), true);
echo $s["front_account"]["password"];
' ~/apps/meowverse/data/secrets.json) && \
curl -sS -X POST -H 'Content-Type: application/json' \
  -d "{\"user_name\":\"boss\",\"password\":\"${PASSWORD}\}" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew/sign-in" && \
echo
```

**期待される応答**: `{"token":"<64 hex>","provider":"local"}`

**そのセッションで全量ビューを見る**

```sh
cd ~ && \
SESSION=$(curl -sS -X POST -H 'Content-Type: application/json' \
  -d "{\"user_name\":\"boss\",\"password\":\"${PASSWORD}\}" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew/sign-in" | \
  php -r '$d = json_decode(stream_get_contents(STDIN), true); echo $d["token"] ?? "";') && \
curl -sS -D - -o /dev/null -H "Authorization: Bearer ${SESSION}" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json" | grep -i 'x-tower-front-view'
```

**期待される応答ヘッダ**: `X-Tower-Front-View: full`

### 6.6 データベースがウェブから読めないこと

```sh
for PATH in "data/tower.sqlite" "tower.sqlite" "apps/meowverse/data/tower.sqlite"; do
    STATUS=$(curl -sS -o /dev/null -w '%{http_code}' "https://cscp.meowverse.poppo.farm/${PATH}")
    printf '%-40s HTTP %s\n' "${PATH}" "${STATUS}"
done
```

**期待される応答**: すべて **403**（`.htaccess` の拒否規則）または **404**。**200 であってはならない**。

### 6.7 kk 往復

**kk クライアント**（`src/KittenKitten/`）が、本番の塔に対して push/pull できること。kk は別のホスト（作业机）から接続する。

```sh
# PoppoMac 側（kk がある環境）
kk --base-url https://cscp.meowverse.poppo.farm \
   --token "${CSCP_NODE_TOKEN}" \
   pull cscp
```

**期待される結果**: 応答が返る。**認証の失敗（401）ではない**。

> **注**: kk の正確な CLI は `src/KittenKitten/` の README を参照すること。**この手順は kk の実装を変えない**。

### 6.8 確認コマンドの一覧（コピペ用）

```sh
cd ~ && \
echo "--- 6.1 the front ---" && \
curl -sS -o /dev/null -w 'front json: %{http_code} %{content_type}\n' \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json" && \
curl -sS -o /dev/null -w 'front html: %{http_code} %{content_type}\n' \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew" && \
echo "--- 6.3 the api ---" && \
curl -sS -o /dev/null -w 'pull (boss): %{http_code}\n' \
  -H "Authorization: Bearer ${BOSS_TOKEN}" \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew/api/v1/pull?since=0" && \
echo "--- 6.4 the conformance tokens ---" && \
for TOKEN in token-full token-emulator token-sound token-external token-frozen token-boss token-auditor; do
    curl -sS -o /dev/null -w "${TOKEN}: %{http_code}\n" \
      -H "Authorization: Bearer ${TOKEN}" \
      "https://cscp.meowverse.poppo.farm/cscp.mewmew/api/v1/pull?since=0"
done && \
echo "--- 6.6 the database over the web ---" && \
for PATH in data/tower.sqlite tower.sqlite; do
    curl -sS -o /dev/null -w "${PATH}: %{http_code}\n" \
      "https://cscp.meowverse.poppo.farm/${PATH}"
done
```

### 6.9 応答時間（TOWER-10-FRONT-CACHE）

**2 回目**の応答が**速い**ことを確かめる。**1 回目**は射影を作るので遅い（**キャッシュが空**だから）。**2 回目以降**は射影を**キャッシュから読む**ので速い。

```sh
cd ~ && \
for N in 1 2 3; do
    curl -sS -o /dev/null -w "run ${N}: %{time_total} s\n" \
      "https://cscp.meowverse.poppo.farm/cscp.meowmew?format=json"
done
```

**期待される出力**: **2 回目以降が 1 回目に比べて 1 桁**で速い（**ローカル実測**では **0.70 秒 → 0.006 秒**、**約 120 倍**。§11.6 参照）。**1 回目が 2 回目と同程度**なら、**キャッシュが効いていない**。

**キャッシュが効いていないときの原因**:

| 症状 | 疑うもの | 確かめ方 |
|---|---|---|
| 2 回目が遅いまま | **キャッシュの置き場が書けない** | `ls -ld ~/apps/meowverse/data/cache`（**Web サーバのユーザーが書き込めるか**）、`ls -1 ~/apps/meowverse/data/cache/`（**ファイルが増えるか**） |
| 2 回目が遅いまま | **キャッシュが `off` になっている** | 環境変数 `TOWER_CACHE_PATH` の値 |
| 2 回目が遅いまま | **台帳が動いている**（**push が続いている**） | **watermark が動けばキャッシュは死む**（§5.12）。**動かないなら**上の 2 つを見る |
| ページが 500 | **キャッシュのファイルが壊れている** | **起こらない**（fail-soft）。** الخطوات**: `rm -f ~/apps/meowverse/data/cache/projection-*.json` して**作り直させる** |

---

## 7. バックアップ手順

### 7.1 何をバックアップするか

| もの | 場所 | 頻度 |
|---|---|---|
| データベース | `~/apps/meowverse/data/tower.sqlite` | 毎日 |
| 秘密情報 | `~/apps/meowverse/data/secrets.json` | 配置時のみ（** Changing した時だけ**） |
| ドキュメントルート | `~/www/cscp.meowverse.poppo.farm/` | 配置の前後 |
| アプリケーションツリー | `~/apps/meowverse/src/TowerPhp/` | 配置の前後 |

**秘密情報ファイルは毎回のバックアップに含めない**（漏らす場所を増やすため）。

**フロント射影のキャッシュ（`~/apps/meowverse/data/cache/`）はバックアップに含めない**（TOWER-10-FRONT-CACHE）。**キャッシュは台帳から作り直せる**（射影は台帳の純粋な関数だから）。**復元（§7.4）の後もキャッシュは空のままでよい**——次のリクエストで作り直される。

### 7.2 フルバックアップ

```sh
cd ~ && \
mkdir -p ~/backups && \
sh ~/apps/meowverse/tools/tower_backup.sh full \
  ~/apps/meowverse/data/tower.sqlite \
  ~/backups
```

**期待される出力**

```
backup:   /home/cyancobra6/backups/tower.sqlite.<stamp>.full.sqlite
sha256:   /home/cyancobra6/backups/tower.sqlite.<stamp>.full.sqlite.sha256
digest:   <64 hex>
method:   sqlite3 .backup
taken_at: <ISO 8601>
```

- `.backup` は**読み取りロック**を取り、**書き込み中のタワーと並走しても一貫した複製**を作る。
- `.sha256` 側書は**復元時に照合される**（`restore` が自動で照合し、合わなければ拒否する）。
- `.backup` が使えない古い sqlite3 の場合は、**チェックポイント + コピー**に自動的に落ちる（`method:` に `checkpoint and copy` と出る）。

### 7.3 差分パッチ

**差分は「基準の watermark より大きいエントリ」を持つ。** 基準は**前回のフルバックアップの head watermark** である。

```sh
cd ~ && \
# 前回のフルバックアップの head watermark（無ければ 0）
SINCE=$(sqlite3 ~/backups/tower.sqlite.<stamp>.full.sqlite \
  "SELECT head_watermark FROM repositories WHERE name = 'cscp';") && \
echo "the watermark of the last full backup is ${SINCE}" && \
sh ~/apps/meowverse/tools/tower_backup.sh diff \
  ~/apps/meowverse/data/tower.sqlite \
  "${SINCE}" \
  ~/backups/patch-$(date -u '+%Y%m%dT%H%M%SZ').jsonl
```

**期待される出力**

```
diff:     /home/cyancobra6/backups/patch-<stamp>.jsonl
since:    <watermark>
entries:  <件数>
taken_at: <ISO 8601>
```

**パッチの形式**（JSON Lines。1 行 1 文書。先頭行がヘッダ、その後はエントリ）:

```json
{"type":"diff-header","format":"tower-ledger-diff-v1","since_watermark":3,"repositories":{"cscp":{"base_head_watermark":7}}}
{"type":"entry","repository":"cscp","id":"...","watermark":4,"kind":"milestone","ticket_id":null,"actor_id":"actor:boss","created_at":"...","payload":{...},"sha256":"...","domain_id":"..."}
```

**watermark の意味**（スクリプトのヘッダにも書いてある）:

- 台帳は **追記専用**。受理されたエントリは **変更も削除もされない**。
- watermark は **リポジトリごとの単調増加の連番**。受理のたびに **ちょうど 1** だけ進む。
- したがって **隙間は生じない**（受理されたエントリは 1, 2, 3, … と密に並ぶ）。
- **リポジトリごと**の値であり、全塔共通ではない。

### 7.4 復元

```sh
cd ~ && \
sh ~/apps/meowverse/tools/tower_backup.sh restore \
  ~/backups/tower.sqlite.<stamp>.full.sqlite \
  ~/backups/patch-<stamp>.jsonl \
  ~/apps/meowverse/data/tower.sqlite
```

**期待される出力**

```
digest:   <64 hex> (checked against the sidecar)
restored: /home/cyancobra6/apps/meowverse/data/tower.sqlite
replayed <n> entries into <m> repositories
patch:    /home/cyancobra6/backups/patch-<stamp>.jsonl
watermark: <n>
entries:   <n>
restored_at: <ISO 8601>
```

**復元は「置換」である。** 対象データベースは上書きされる（既存のログファイルも一緒に削除される）。**復元の前に現在のデータベースをバックアップしておく**（§7.2）。

**差分がなくても復元できる**（差分ファイルを省略する）。

```sh
cd ~ && \
sh ~/apps/meowverse/tools/tower_backup.sh restore \
  ~/backups/tower.sqlite.<stamp>.full.sqlite \
  ~/apps/meowverse/data/tower.sqlite
```

**差分の再生は塔自身の append 操作を使う**（`SqliteLedgerRepository::append()`）。したがって:

- 復元されたエントリの watermark は、**手書きで複写しない**。**塔が割り当て**、元の実行と同じ値になる。
- **派生表**（`names` / `domain_nodes` / `ticket_domains` / `visibility_rules` / チケットの版）は **塔が作り直す**。**塔の規則をこのスクリプトへ複写しない**。
- **冪等**：既に存在するエントリは二重に追記しない。**対象とパッチが続き合っていない場合（隙間の watermark）は拒否する**。

### 7.5 復元後の確認

```sh
cd ~ && \
sqlite3 ~/apps/meowverse/data/tower.sqlite \
  "SELECT name, head_watermark FROM repositories;
   SELECT COUNT(*) FROM entries;" && \
curl -sS -o /dev/null -w 'front after the restore: %{http_code}\n' \
  "https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json"
```

**復元後にキャッシュを空にする**（**任意**。**空にしなければ**、**古い watermark のキャッシュ**が**残ったままで**、次の push で**掃き落とされる**）。

```sh
cd ~ && \
rm -f ~/apps/meowverse/data/cache/projection-*.json && \
echo "the cache is emptied after the restore"
```

---

## 8. 日常の運用

| 頻度 | 作業 |
|---|---|
| 毎日 | フルバックアップ（§7.2）と差分パッチ（§7.3） |
| 配置の前 | ドキュメントルートの退避（§5.1） |
| 配置の後 | 全文バックアップ（§7.2）と §6 の確認 |
| 異変時 | 復元（§7.4） |

**保持期間**（推奨）: フルバックアップ 30 日、差分パッチ 30 日。

---

## 9. 障害時の切り分け

| 症状 | 疑うもの | 確かめ方 |
|---|---|---|
| フロントが 404 | シムの require 先が違う／`.htaccess` の読み直し | `curl -i .../cscp.meowmew?format=json`、Apache のエラーログ |
| フロントが 500 | データベースのパスが違う／権限 | §5.9 の `database path` の出力、`ls -la ~/apps/meowverse/data/` |
| API が 401 | 秘密情報が古い／トークンの期限（90 日） | `sqlite3 ... "SELECT actor_id, expires_at FROM actor_tokens;"` |
| 書き込みが保存されない | ディレクトリの権限／ディスク | `ls -ld ~/apps/meowverse/data/`、`df -h` |
| 適合トークンが通る | **本番に適合シードが入っている** | §6.4（**すべて 401 でなければ直ちに止める**） |
| **フロントが遅い**（**2 回目も**） | **キャッシュが効いていない**／**置き場が書けない**／**キャッシュが `off`** | **§6.9**、**§5.12.2**（`ls -ld ~/apps/meowverse/data/cache`）、**§5.12.3**（`ls -1 ~/apps/meowverse/data/cache/`） |
| **フロントが 500**（**キャッシュの直後**） | **キャッシュのファイルが壊れている** | **起こらない**（fail-soft）。**§5.12.4** の手順で空にして**作り直させる** |

---

## 10. ロールバック手順

### 10.1 ロールバック的目标

**ドキュメントルートの 2 ファイルだけ**を前の状態へ戻す。**アプリケーションツリーとデータベースは戻さない**（データベースの巻き戻しは §7.4 の復元で別に扱う）。

### 10.2 手順

```sh
cd ~ && \
STAMP=<5.1 で作った退避のスタンプ> && \
ls -la ~/rollback/${STAMP} && \
echo "the previous document root is in ~/rollback/${STAMP}"
```

**(a) 前の `index.html` がある（ドキュメントルートに静的なページがあった場合）**

```sh
cd ~ && \
rm -f ~/www/cscp.meowverse.poppo.farm/index.php && \
cp -a ~/rollback/${STAMP}/index.html ~/www/cscp.meowverse.poppo.farm/ 2>/dev/null || true && \
cp -a ~/rollback/${STAMP}/.htaccess ~/www/cscp.meowverse.poppo.farm/ 2>/dev/null || true && \
ls -la ~/www/cscp.meowverse.poppo.farm/
```

**(b) 前のドキュメントルートにシムがなかった場合（塔以前の状態へ戻す）**

```sh
cd ~ && \
rm -f ~/www/cscp.meowverse.poppo.farm/index.php && \
cp -a ~/rollback/${STAMP}/. ~/www/cscp.meowverse.poppo.farm/ && \
ls -la ~/www/cscp.meowverse.poppo.farm/
```

**(c) 塔を完全に降ろす（ドキュメントルートから塔を退ける）**

```sh
cd ~ && \
rm -f ~/www/cscp.meowverse.poppo.farm/index.php && \
cp -a ~/rollback/${STAMP}/. ~/www/cscp.meowverse.poppo.farm/ && \
ls -la ~/www/cscp.meowverse.poppo.farm/
```

> **注**: (a) と (c) の操作はほぼ同じで、違いは「前の `index.html` を戻すか」だけである。**退避の中身を見てから選ぶ**。

### 10.3 ロールバック後の確認

```sh
cd ~ && \
curl -sS -o /dev/null -w 'the document root answers: %{http_code}\n' \
  "https://cscp.meowverse.poppo.farm/" && \
ls -la ~/www/cscp.meowverse.poppo.farm/
```

**塔 이전 の状態へ戻した場合**、`https://cscp.meowverse.poppo.farm/cscp.mewmew?format=json` は **404** になるのが正しい（塔が無い）。

### 10.4 データベースを巻き戻す場合

**ドキュメントルートと別に**、§7.4 の復元を使う。

```sh
cd ~ && \
sh ~/apps/meowverse/tools/tower_backup.sh full \
  ~/apps/meowverse/data/tower.sqlite ~/backups && \
sh ~/apps/meowverse/tools/tower_backup.sh restore \
  ~/backups/tower.sqlite.<stamp>.full.sqlite \
  ~/apps/meowverse/data/tower.sqlite
```

---

## 11. 実測結果（監査者）

> 記入: 監査者（堂島）、2026-12-15。値はすべて同日の実測。

### 11.1 配置の実測

| 項目 | 実測 |
|---|---|
| 配置日 | 2026-12-15 |
| 配置した人 | 監査者（堂島）。経路は PoppoMac からの SSH 鍵（~/.ssh/sakura-cyancobra6）で rsync／scp |
| PHP の版（`php -v`） | 8.3.37（CLI）。Web は apache2handler でも 8.3.37 |
| `pdo_sqlite` / `sqlite3` の有無 | PDO ドライバに sqlite あり（2026-12-14 プローブ）。sqlite3 CLI は /usr/local/bin/sqlite3 |
| 同期したツリーの commit | develop f9ba8e6（MCT-0025 合流点）時点の src/TowerPhp（74 ファイル） |
| ドキュメントルートのファイル | index.php（シム）、.htaccess、index.html.bak-20261215（旧プレースホルダの退避） |
| アプリケーションツリーの場所 | /home/cyancobra6/apps/meowverse/src/TowerPhp/ |
| データベースの場所 | /home/cyancobra6/apps/meowverse/data/tower.sqlite（Web 公開フォルダの外） |
| `seeding asked for` の実測 | シードなし。DB は tools/provision_production.php で初期化（リポジトリ cscp、アクタ boss／mint（top-auditor）／cscp-node、フロント口座 boss）。適合用の固定トークンは本番に存在しない（11.2） |

### 11.2 確認の実測

| 項目 | 期待 | 実測 |
|---|---|---|
| `GET /cscp.mewmew?format=json` | 200 | 200（公開射影。complete=false、非公開の台帳は出ない） |
| `GET /cscp.mewmew`（HTML） | 200 text/html | 200 |
| `GET .../api/v1/pull`（mint のトークン） | 200 | 200（entries 0、head_watermark 0 → 往復後は 1） |
| 適合トークン 7 種 | すべて 401 | すべて 401（token-full／emulator／sound／external／frozen／boss／auditor を個別に実測） |
| `POST .../sign-in`（正しいパスワード） | 200 | 200（セッション発行、認証ビューで complete=true・ドメイン 1 件） |
| `POST .../sign-in`（誤ったパスワード） | 401 | 401（`The user name or the password is wrong.`） |
| 認証されたフロントのビュー | `X-Tower-Front-View: full` | 認証ビューで complete=true を確認 |
| `GET .../data/tower.sqlite` | 403 / 404 | 403（アプリツリー側のパスでも 403） |
| kk 往復 | 応答あり | mgmt ノード（actor mint）から milestone `tenant-open` を Push → accepted・watermark 1。第2ノードが Pull で適用し watermark 1。公開ビューでは当該マイルストーンは見えない（既定非公開） |

### 11.3 バックアップと復元の実測

| 項目 | 実測 |
|---|---|
| フルバックアップのファイル | ~/apps/meowverse/backups/tower.sqlite.20261215T032346Z.full.sqlite（サーバ上で取得） |
| バックアップの method | sqlite3 .backup |
| バックアップの digest | ef757071b2cfeeb9c10ec4128976491389288b07fc3d8c8b869fa47edc413ee0 |
| 差分の entries 件数 | 本番では未実施（ローカルの tools/test_tower_backup.sh で full＋diff＋復元の往復を実測済み） |
| 復元の exit code | 0 |
| 復元後の watermark | 1（本番 DB と一致） |
| 復元後の entries 件数 | 1（本番 DB と一致） |
| 復元前後の entries の差分 | なし（watermark と件数で照合。エントリ単位の同一性照合はローカル検査で実施済み） |

### 11.4 ロールバックの実測

| 項目 | 実測 |
|---|---|
| 退避のスタンプ | index.html.bak-20261215（ドキュメントルート内） |
| 退避の中身 | 配置前の疎通テストページ index.html そのもの |
| 戻した後の応答 | 未実施（ロールバック自体を行っていない。手順は 10 章のとおり） |

### 11.5 監査者の所見

| 項目 | 実測 |
|---|---|
| 手順との差異 | (1) 配置直後、認証がすべて 401 になった。原因はさくらの Apache（apache2handler）が Authorization ヘッダを PHP へ渡さないことで、プローブで切り分けた。対策として tools/deploy/sakura/.htaccess に mod_rewrite の `[E=HTTP_AUTHORIZATION:...]` 転送を追加し、実測で回復した（恒久対策としてテンプレート側に反映済み）。(2) rsync の初回実行が空振りし、手動再実行で同期した（原因は未特定、再発時は -v で確認すること）。 |
| 解決できなかったこと | なし（C# タワーの配置先は本チケットの範囲外で未決のまま。仕様どおり boss と相談して決める） |
| 次のアクション | CSCP 側ノードの接続開始（cscp-node のトークンは PoppoMac の MeOwVERsE-deploy/tower-secrets.json に保管。値の引き渡しは当該ファイル経由）。PHP 8.3 実機での動作は本配置で確認済みとなり、TOWER-4-PHP 報告 §9.4 の未検証事項は解消した |

### 11.6 フロント射影のキャッシュの実測（TOWER-10-FRONT-CACHE）

> 記入: ワーカー（PoppoMac ローカル）、2026-12-16。**本番の値は未実施**（**キャッシュは 2026-12-16 に実装された**ので、**本番にはまだ入っていない**）。**以下はローカルの実測**である。

**台帳**: 912 エントリ（**本番の台帳と同じ規模**。`tools/build_benchmark_ledger.php` が作る）。**同じデータベース**を 2 つの塔が共有し、**片方だけ**キャッシュが**有効**（`TOWER_CACHE_PATH=off` が**無効**）。

| パス | キャッシュなし（中央値） | キャッシュあり（中央値） | 速さ |
|---|---|---|---|
| トップページ（HTML） | 0.714 秒 | 0.008 秒 | **89 倍** |
| `@m6` のページ（HTML） | 0.340 秒 | 0.006 秒 | **55 倍** |
| トップページ（JSON） | 0.694 秒 | 0.006 秒 | **125 倍** |
| `@m6` のページ（JSON） | 0.343 秒 | 0.005 秒 | **73 倍** |
| チケットのページ（JSON） | 0.005 秒 | 0.005 秒 | 1.0 倍（**もともとは速い**） |

**再現**:

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
bash tools/measure_front_cache.sh
```

**キャッシュの大きさ**: **1 ターゲットあたり 1 ファイル**（512 エントリの射影で **約 270 KB**）。**TTL は無い**ので、**古い watermark のキャッシュは書き込みのときに掃き落とされる**。

---

## 12. 参照

- [基本仕様 v1.0](TOWER_spec.md)
- [ドメイン設計 companion](TOWER_domain_design.md)
- [適合テストの運用規則](conformance.md)
- PHP 実装: `src/TowerPhp/`
- 本番プロビジョニング: `tools/provision_production.php`
- 配置のテンプレート: `tools/deploy/sakura/`
- バックアップ: `tools/tower_backup.sh`、`tools/tower_backup_replay.php`
- ローカルの検査: `tools/test_provision_production.sh`、`tools/test_deploy_sakura.sh`、`tools/test_tower_backup.sh`
- フロント射影のキャッシュ: `tools/test_front_cache.sh`（スモーク）、`tools/measure_front_cache.sh`（**応答時間の実測**）、`tools/build_benchmark_ledger.php`（**本番と同じ規模の台帳**）
- 指示書: `docs/instructions/TOWER-5_instruction.md`、`docs/instructions/TOWER-10-FRONT-CACHE_instruction.md`
- 作業報告: `docs/instructions/TOWER-5_worker-report.md`、`docs/instructions/TOWER-10-FRONT-CACHE_worker-report.md`

以上。
