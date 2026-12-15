# TOWER-5 作業報告（MCT-0026）— 配置と CSCP テナント開始

> 本報告は監査者（堂島）が補完した。ワーカー（MiniMax-M3、kk session 83ea9a03-ac3d-4d53-82d1-d3a2d835bc1c、OpenCode session ses_d887f95b8ffezDlYqcMEeh1Pqn、tools=102）は道具一式とローカル検査を完了したが、最終出力を報告へ写す段階でセッションが終わり、報告ファイルは残らなかった。道具の合格は監査者が3本の検査スクリプトを再実行して確認した。配置の実行と秘密情報の扱いは指示書どおり監査者が行った。

## 1. 結論

| 合格条件 | 結果 |
|---|---|
| https://cscp.meowverse.poppo.farm/cscp.mewmew と /api が実機で応答 | ✅ フロント 200（HTML／JSON）、API は認証つき Pull で 200 |
| CSCP ノードとの往復を監査者が実測 | ✅ kk（mgmt ノード、actor mint）から milestone を Push → accepted・watermark 1、第2ノードが Pull で適用 |
| バックアップ手順を docs に残し、1 回リストアまで実測 | ✅ 手順は docs/tower/deploy-sakura.md。サーバ上でフルバックアップを取得し、復元して watermark／件数の一致を確認 |
| PHP 8.3 実機での動作（TOWER-4-PHP §9.4 の未検証事項） | ✅ さくら PHP 8.3.37（apache2handler）で全機能が動作 |

**TOWER-M1 の全チケット（MCT-0015〜0026）が accepted となった。**

## 2. ワーカーの成果物（道具）

| 成果物 | 内容 |
|---|---|
| tools/provision_production.php | 本番初期化。適合シードを使わず、リポジトリ cscp・アクタ boss／mint（top-auditor）／cscp-node・フロント口座 boss を作り、強いランダムトークン（256bit）を発行。平文は 0600 の秘密ファイルへのみ書き、標準出力には値を出さない。既存状態のある DB には実行を拒否する |
| tools/deploy/sakura/index.php ／ .htaccess | ドキュメントルートのシムとルール（監査者が §4 の対策で .htaccess を 1 件追補） |
| tools/tower_backup.sh ／ tools/tower_backup_replay.php | フル（sqlite3 .backup＋sha256 サイドカー）／差分（watermark 超過分の JSONL 書き出し）／復元（フル＋差分の再生、継続性の検証つき） |
| docs/tower/deploy-sakura.md | 配置手順書（751 行 → 監査者が §11 実測結果を記入） |
| tools/test_provision_production.sh ／ test_deploy_sakura.sh ／ test_tower_backup.sh | ローカル検査 3 本。監査者再実行で全件合格（プロビジョニング＋認証の弁別、レイアウトのパス計算、バックアップの full／diff／復元とエントリ単位の同一性照合） |

## 3. 配置の実測（監査者）

- 経路: PoppoMac から SSH 鍵（~/.ssh/sakura-cyancobra6）で rsync／scp（2026-12-15 に確定した正規経路）。
- アプリツリー: /home/cyancobra6/apps/meowverse/src/TowerPhp/（74 ファイル）。DB: /home/cyancobra6/apps/meowverse/data/tower.sqlite（Web 公開フォルダの外）。ドキュメントルートにはシムと .htaccess のみを置き、旧プレースホルダは index.html.bak-20261215 へ退避。
- 本番 DB は監査者が Mac 上でプロビジョニングしてから配置した。秘密ファイルは Mac の /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE-deploy/tower-secrets.json（0600）。トークン値は本報告にも台帳にも書いていない。

## 4. 実害のある所見と対策: Authorization ヘッダが PHP に届かない

配置直後、正しいトークンでも API が 401 を返した。切り分けプローブ（配置して即削除）で、さくらの Apache（apache2handler）が Authorization ヘッダを PHP の `$_SERVER` へ渡していないことを特定した（`HTTP_AUTHORIZATION` が不在）。タワーの HttpRequest は `$_SERVER` の `HTTP_*` からヘッダを組み立てるため、ヘッダが無い = 未認証になる。

対策: .htaccess に mod_rewrite の環境変数転送を追加した。

```
RewriteCond %{HTTP:Authorization} ^(.+)$
RewriteRule .* - [E=HTTP_AUTHORIZATION:%1]
```

対策後に再実測し、認証つき Pull 200・適合トークン 7 種すべて 401・フロントのサインイン（正: 200／誤: 401）・認証ビュー（complete=true）を確認した。対策はリポジトリのテンプレート（tools/deploy/sakura/.htaccess）側へ反映済みで、今後の配置でも再発しない。

## 5. 往復と公開分離の実測

- kk tower hold/push（mgmt ノード、repository=cscp、実トークン）: milestone `tenant-open`（"CSCP tenant opened 2026-12-15"）が accepted、watermark 1。
- 第2ノード（mgmt の複製）が Pull で同マイルストーンを適用、watermark 1。
- 公開ビュー（未認証）: complete=false、マイルストーンは見えない（既定非公開のとおり）。
- DB への直接アクセス: /data/tower.sqlite およびアプリツリー側パスで 403。

## 6. バックアップの実測（サーバ上）

- フル: ~/apps/meowverse/backups/tower.sqlite.20261215T032346Z.full.sqlite（sqlite3 .backup、sha256 ef757071b2cfeeb9c10ec4128976491389288b07fc3d8c8b869fa47edc413ee0）。
- 復元: 別ファイルへ復元し、watermark 1・entries 1 が本番と一致。復元先は確認後に削除した。

## 7. 未解決・引き継ぎ

- **C# タワーの配置先**: 本チケットでは決め打ちしない約束どおり未決（レンタルサーバでは .NET が動かないため、別ホストの検討が要る）。
- **CSCP 側ノードの接続開始**: cscp-node 用トークンは秘密ファイルに保管済み。CSCP 窓へは接続先とファイルの場所だけを知らせ、値そのものはチャットに書かない。
- **boss のフロント口座**: ユーザ名 boss、パスワードは秘密ファイル内。boss への引き渡し方法は boss の判断待ち（現状は監査者の管理下）。
- rsync の初回空振り（§11.5 に記録）: 原因未特定。再発時は -v で確認する。
