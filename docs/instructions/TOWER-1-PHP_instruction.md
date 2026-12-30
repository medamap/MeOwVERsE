# TOWER-1-PHP 指示書: タワー骨格・Pull・認証とノード登録（PHP）

対象マイルストン: TOWER-M1。前提: TOWER-0 のフィクスチャ確定。
実装リポジトリ: MeOwVERsE repo。PHP 実装の置き場: `src/TowerPhp/`（DDD + Onion の層構造を C# 側と対応させる）。

## 範囲（基本仕様 第3・5・6章、ドメイン設計 第1・4章）
- タワーの骨格: リポジトリ記述子（name／display_name／scope_domain_ids／authority_domain_ids／protocol_versions）、domain kind とルートノード生成、タワー DB（SQLite、repositories／entries／nodes／actor_tokens／leases／visibility_rules）。
- Pull: `GET /{name}.mewmew/api/v1/pull?since=`（watermark 差分、スコープフィルタ。最初の cscp.mewmew は全スコープ単一のためフィルタは全通しの構造で入れる）。
- 認証（案C）: ノード用 actor トークン（256bit 不透明、サーバは SHA-256 ハッシュのみ保持、期限90日）。ノード登録・失効は boss／トップ監査の操作。last-seen は Pull 等の呼び出しで更新（専用 heartbeat は作らない）。

## 作法
- 「C# で実装できることを意識して」書く。PHP 固有の動的仕掛けに寄せない。DDD + Onion で層を分け、フォルダ＝名前空間の対応を C# 側と揃える。
- 合格条件: TOWER-0 の適合フィクスチャ（本チケット範囲分）を全て通す。
- ワーカーはコミット・push・マージをしない。
