# MeOwVERsE DDD／オニオンアーキテクチャ設計方針

作成: 2026-11-09 ミント（ユーザー指示: DDD＋オニオンで実装する／PoppoLibrary を雛形とする）
参照: ユーザー自作ライブラリ PoppoLibrary（github.com/medamap/PoppoLibrary）の README と構成を実読した上での方針化。PoppoLibrary の流儀が正であり、本書はそれを Unity 外の .NET へ移植する際の読み替え表を含む。

## 1. 二本柱と進行方式
- 柱1: ドメイン設計（ドメイン／サブドメインの責任分割と、ドメイン間の協調方式）。
- 柱2: ユビキタス言語（UL）の構築（用語辞書を育て、コード・文書・チケットで同じ言葉を使う）。
- 進行: 設計マイルストン（MV1〜MV9）と**並行トラック**で進め、各 MV と交互に作用させる（DDD をどこか1箇所に差し込むのではなく、全 MV に DDD 成果物を対応させる）。対応表は §6。

## 2. PoppoLibrary の流儀（確認した実物）
- Unity プロジェクト。`Assets/PoppoKoubou/CommonLibrary/` 配下にモジュール（UI / Network / Log / AggregateService / MessagePipe）毎に **LifetimeScope / Presentation / Application / Infrastructure / Domain** の完全な層構造を持つ。
- 採用ライブラリ（manifest 実読）: MessagePipe 1.8.1 ＋ VContainer 1.16.8、MessagePack 3.1.3、R3 1.3.0、ObservableCollections.R3、ZString、UniTask、そしてユーザー自身のフォーク `jp.megamin.messagepipe.interprocess`（MessagePipe.Interprocess 拡張版）。
- README の原則（要約）: 役割の種類毎にドメインを分離し、**ドメイン同士は互いに呼び合わない**。Presentation はプラットフォーム密結合が許されるが直接アクセスは Application まで。Application は中心への入口で、Infrastructure（または Domain）へアクセスする。Infrastructure は保存・通信・操作の具体処理。Domain はデータ定義と、Infrastructure が行う処理のインターフェイス定義。
- MeOwVERsE はこの原則をそのまま継承する。

## 3. ドメイン構成（MV3 で境界づけられたコンテキストとして確定。コンテキストマップは MV3 要件定義書 §4）
### 3.1 KittenKitten ドメイン群
| ドメイン | 種別 | 責任 | 主な UL 用語 |
|---|---|---|---|
| Ticketing | **コア** | チケットの状態機械、遷移の正当性、依存関係 | Ticket, Status, Transition, Dependency |
| Verification | コア寄り支援 | claims と実ファイルの突合、検証結果の記録 | Claim, Verification, Evidence |
| Judgment | 支援 | 判定（Stage 1／最終監査）の署名・追記専用台帳、覆しの連鎖 | Verdict, Signature, Reversal |
| AgentDispatch | 支援 | adapter 経由の spawn/resume/interrupt、セッションIDの確定捕捉、エラー分類 | Agent, Session, Probe, ErrorKind |
| Registry | 支援 | 担当者（人間/CLI/API）の登録簿と能力の実測 | Actor, Capability, CostTier |
| Archive（MewMew） | 支援 | アクション毎アーカイブの構築・配置・ハッシュ記録 | MewMew, Manifest, ArchiveSeq |
| Doctor | 支援 | DB・ファイル・MewMew の三者整合と環境検査 | Diagnosis, Orphan |

### 3.2 Nyajesty ドメイン群
| ドメイン | 種別 | 責任 |
|---|---|---|
| Board | 支援 | チケット群の可視化・絞り込み（表示用の読み取りモデル） |
| Consultation | コア寄り支援 | ContextFiles の組み立て、トップレベル口（4操作）の受け口、相談セッションの記録 |
| Handoff | 支援 | 交代パッケージ生成と新セッションの理解度チェック支援 |

### 3.3 コモンドメイン（全ドメイン共有）
- Identity（ID 生成・プレフィックス）、Time（時刻抽象。テスト可能性のため直接時計を読まない）、Hashing（SHA-256、署名連鎖の部品）、Result/Error の共通型、ファイル抽象。
- PoppoLibrary の AggregateService / Log に相当する横断部品（集約サービス、ログ）もここに置く。

### 3.4 スペシャルドメイン
- 特定プロジェクト固有の拡張の受け皿。MeOwVERsE 本体はここに依存しない。プラグイン的に後付けできる置き場所としてのみ先に確保する。（分離原則: MeOwVERsE の設計・コードに対象プロジェクト固有の概念を持ち込まない。プロジェクト固有の情報は、プロジェクトプランとプロジェクト側のデータにのみ存在する）

### 3.4.1 トップレベル: MeOwVERsE Global ドメイン（2026-11-09 追加）
- アプリケーション単位でも Core / Common があれば作ってよい。最上位には **MeOwVERsE Global ドメイン**が存在してよい: 全グループ共通の基盤（メッセージのエンベロープ定義、グループ間の中継、全体の常駐サービス基盤など）はここに置く。
- グループ間のメッセージは Global を経由する（§3.6）。Global はどのグループの内部にも依存しない。

### 3.5 結合様式カタログ（呼び出し関係の分類。2026-11-09 ユーザー整理）
ドメイン責任間のつながり方は、次の4様式だけに限定する。新しいつながり方が必要になったら、まずこのカタログへの追加として boss 承認を得る。

| # | 様式 | 経路 | 用途・性質 |
|---|---|---|---|
| A | 1ドメイン責任内のメソッドコール | Application → Domain →（抽象の具象化＝依存性逆転）→ Infrastructure | 責任内部の通常処理。同期・静的でよい |
| B | 1ドメイン責任内のメッセージング | 責任内の層間を PubSub でつなぐ | 責任内部の疎結合化が要る箇所のみ |
| C | 2ドメイン間のメソッドコール | 責任1: Application → Domain → Infrastructure →（相手の）責任2 Application API → Domain → Infrastructure | 相手ドメインには**必ず相手の Application API から入る**。到達は自 Infrastructure（外向きアダプタ）経由。相手の Domain/Infrastructure への直接参照は禁止 |
| D | 1ドメイン間のメッセージング | 責任1のメソッドコール連鎖（Application→Domain→Infrastructure）←→ 責任1の Presentation | **Presentation とのやりとりはメッセージングのみ。Presentation からメソッドコールは一切しない**（遅延が生じても構わない、というユーザーの明示判断） |

追加パターン:
- **データ格納用ドメイン**: データの置き場を専用ドメインとして切り、そこからイベント発火／サブスクライブを行う形も正式パターンの1つとする（状態の所有者を1ドメインに寄せ、他はイベントで知る）。
- Presentation の原則（様式 D の一般化）: Presentation 層は購読と発行だけで振る舞い、Application 以下を直接呼ばない。これによりプラットフォーム依存層の差し替え（CLI / Web UI / 将来のネイティブ UI）が下位に波及しない。

結合の強さについての認識（ユーザー指摘）:
- アプリ内メッセージング（純正 MessagePipe の in-memory PubSub）は、型と契約を共有する以上、結局は**静的結合**である。それで十分な場所（例: Nyajesty ドメイングループ内）は静的でよく、Application API コール（様式 C）でつないでもよい。
- 完全に動的にするには MessagePipe on UDP broadcast が必要（責任ドメインを完全に分断する場合の手段）。ただし MeOwVERsE の現段階では**無理に UDP 化しない**: 純正 MessagePipe を使用し、将来必要になれば medamap 版 MessagePipe（§7 参照）への切り替えを検討する。

### 3.6 メッセージの中継構造（エンベロープ／ペイロードと方向モデル。2026-11-10 ユーザー設計で確定）
適用範囲: エンベロープによる配送は**境界メッセージ**（ドメイン間・グループ間を跨ぐアプリケーション挙動のメッセージ）に限る。基盤処理（CentralHub 等の根幹）、責任内のローカルな PubSub、テンポラリなメッセージは対象外で、素の型付き PubSub を使う。

- ペイロード: 事実そのもの（メッセージカタログの型）。中継では変更しない。
- エンベロープ: 配送情報。列挙型の MessageType / DomainGroup（全グループ名）/ DomainRole（全グループの全責任名。Core のように全グループに同名が存在し得るため、経路の実キーは (group, role) の組）と、現在の **MessageDirection**、シリアル番号（uint64）、UNIX 時間、ヒストリを持つ。
- ドメインスコープは3階層の入れ子（グループ集合／グループ内の責任集合／責任内のクラス集合）であり、**Core には2つの文脈がある**: 各責任の中にある**責任内 Core**（責任の出入り口ゲートウェイ）と、各グループの Core 責任が担う**グループ Core**（グループの出入り口ゲートウェイ）。
- 方向モデル: 発行時は Out、ゲートウェイを経るごとに方向が書き換わる（Out→InnerGroup または OutGroup→OtherGroup→InGroup→In が別グループ宛の全経路。同グループ宛は Out→InnerGroup→In）。遷移は MV5 §6.1 の遷移表の範囲のみ許可され、各書き換えはヒストリに追記される（追跡とループ検出の材料）。
- 発行は型毎の static ファクトリ（例: `MvMessage.RegisterTicket(...)`）で行い、発行側は業務パラメータだけを渡す。エンベロープの更新はゲートウェイ専用メソッドのみ。ルーティング判定はルーティング表（データ）と純粋ロジックを Global に置き、各ゲートウェイがローカル実行する（実行時サービス化しない）。
- 配送形式は1種類の統一構造体（ペイロードはインターフェイス、実体は MessagePack バイト列）。Sub はエンベロープでフィルタリングし、最終宛先でのみデコードする（MV5 §6.2）。経路の統一が、型の追加・変更・削除・統合を容易にし、追跡可能性を生む。
- ゲートウェイは宛先が利用可能になるまでのバッファリングができ、応答は相関IDを結んだ新しいメッセージとして返す。モジュールは実行マシンが異なり得るが（ホストとコンテナ等）、契約と経路規則は配置に依らず同一で、高度な伝送結合は OtherGroup の脚に局所化される（MV5 §6.3）。

依存方向とアセンブリ（2026-11-09 ユーザー指示）:
- ドメイン間では、グループの中でも**アセンブリを分ける**。参照関係はプロジェクト参照の有無で物理的に固定され、ドメイン間の循環アクセスはコンパイル時に起き得なくなる。
- アクセスは必ず**上位から下位**へ向ける。ここでの上下は: 責任ドメイン → グループ Common / グループ Core の公開契約 → Global の契約、という方向を指し、下位は上位を参照しない。兄弟の責任同士は互いを参照しない（連携は Core の API かメッセージ中継のみ）。

## 4. オニオン層定義（ドメイン毎に設定）
PoppoLibrary の層定義を .NET（Unity 外）へ読み替える:

| 層 | PoppoLibrary での意味 | MeOwVERsE での置き場所 |
|---|---|---|
| Presentation | MonoBehaviour 等、プラットフォーム密結合が許される層。直接アクセスは Application まで | CLI（`kk` コマンド群）、Nyajesty の Web UI、MCP サーバのホスト、対話的入出力、OS 依存の入口処理 |
| Application | 中心への入口。アプリ内常駐サービス、API。ここを飛ばして下位へ行くことは禁止 | ユースケースサービス（コマンド処理）、常駐サービス（supervisor 相当）、サービス層 API の実装 |
| Infrastructure | Domain インターフェイスの具象化。具体処理（保存・通信・操作） | SQLite リポジトリ、ファイル/zip 操作、CLI プロセス起動（adapter 実装）、HTTP/MCP の伝送実装 |
| Domain | モデル・エンティティ・値オブジェクト、インターフェイス、Enum・定数 | 集約、状態機械、検証ルール、リポジトリ/adapter のインターフェイス、メッセージ契約 |
| LifetimeScope（構成ルート） | モジュール毎の DI 登録 | .NET ではモジュール毎の `AddXxx()` 拡張（IServiceCollection 登録）として同型に置く |

- 依存方向: 外側→内側のみ。Domain は何にも依存しない。依存性逆転: Infrastructure が Domain のインターフェイスを実装し、DI が結ぶ。
- フォルダ規律（2026-11-09 ユーザー指示）: ドメイン責任の中では Presentation / Application / Infrastructure / Domain のフォルダをきちんと分ける（フォルダ数の爆発は許容する）。責任によっては Presentation フォルダが存在しない場合もあり得る。ドメイングループのフォルダの下には責任名フォルダのほか、必要に応じて Core（グループ内のコアドメイン）と Common（グループ内共通）のフォルダを置き、その中にも同じ層フォルダを持つ。**フォルダ階層がそのまま名前空間になる**ようにする。
- DI の前提により、**呼び出し側はインターフェイスだけを知る**。worker が Codex でも OpenCode でも、将来のローカル LLM でも、Application 層の呼び出し方は不変（これが「AI エージェントが切り替わっても呼び出し方を変えない」の実装形）。

## 4.5 常駐サービスとエントリポイント（PoppoLibrary の CentralHub 方式）
背景（ユーザーの実体験）: MonoBehaviour シングルトンは最初は「翼が生えた」気分になるが、やがて**シングルトン初期化順**で苦しむ。PoppoLibrary はこの問題への回答として次の仕組みを持つ（2026-11-09、実コードで確認）:

- 起動はブートストラップ（Unity では LifetimeScope の MonoBehaviour、MeOwVERsE ではホスト起動）が担い、DI 定義とエントリポイント登録から始まる。
- 純粋 C# クラスをエントリポイントとして登録すると即座に生成され、初期メソッドが呼ばれる。常駐クラスはそこで PubSub の Subscribe 登録を行い、サービスとして常駐する（VContainer の IInitializable / IAsyncStartable と Tick 系インターフェイスがこの座）。
- 順序制御は AggregateService モジュールの **CentralHub**（Application 層、エントリポイント）＋ **ServiceNode** の組み合わせで行う: 各サービスノードは優先順（Priority、小さいほど先）を持ち、自らを登録した後、ハブのステータス通知（PubSub メッセージ）が自分の優先順に到達するまで初期化を待ち、到達したら初期化する。つまり初期化順の制御自体がメッセージングで分散協調されており、中央の直書き順序表に依存しない。

MeOwVERsE への適用:
- 常駐サービス（例: supervisor、ボードの状態集約、ContextFiles の再生成、購読系の常駐処理）は全てこの方式で起動する。シングルトン的な静的アクセスは禁止。
- .NET での座: Generic Host の起動をブートストラップとし、常駐サービスの基底（Initialize を持ち、優先順を宣言する）をコモンドメインに置く。順序制御は PoppoLibrary と同型に「ハブ＋ノード＋ステータスメッセージ」で実装するか、ホスト側の単純な優先順ソートで代替するかは MV7 で決める（原則は同型を優先: 動的登録に強いため）。

## 5. 技術選定（言語とライブラリ）
### 5.1 言語: C# / .NET を推奨（ミント結論）
- Python でも同じ構造「もどき」は作れる（protocols＋DI ライブラリ＋dataclasses）。しかし決め手が3つある:
  1. ノイエさん（neuecc / Cysharp）製品群は .NET/Unity の生態系であり、Python には存在しない。
  2. 雛形である PoppoLibrary の資産（考え方・命名・癖）がそのまま移せる。
  3. 保守者がユーザー本人であり、本人の主言語が C# である（後から自分でメンテ・勉強できる、という本人の希望が決定条件）。
- 旧設計 v0.2 の「Python 推奨」は本方針で**置き換える**。トレードオフの自覚: 配布は `dotnet publish` の単一バイナリ化で吸収する。ターゲットは .NET 10 LTS（2025-11 リリース）を第一候補とし、着手時点の実測で確定する。

### 5.2 ライブラリ構成（ノイエさん製品を軸に。本人の趣味として優先採用、無理に使わない）
| 用途 | 採用候補 | 備考 |
|---|---|---|
| DI | Microsoft.Extensions.DependencyInjection | MessagePipe 自体の土台。VContainer/Zenject は Unity 専用のため、Unity 外ではこちらが「相当品」。モジュール毎の登録拡張で LifetimeScope と同型にする |
| PubSub | **MessagePipe**（Cysharp） | IPublisher/ISubscriber を DI で受ける。ドメイン間協調の基盤。プロセス間が必要になったら Interprocess 拡張（ユーザー自身のフォークの知見が生きる） |
| リアクティブ | **R3**（Cysharp） | 状態の監視・ストリーム処理（ボードのライブ更新、ログ追従など） |
| CLI フレームワーク | **ConsoleAppFramework**（Cysharp/neuecc） | 「コマンドライン開発用のなんやかんや」の本命。`kk` コマンド群の基盤 |
| プロセス実行 | **ProcessX**（Cysharp） | adapter が外部 CLI（codex/opencode）を起動し出力を扱うための部品 |
| バイナリシリアライズ | **MessagePack for C# v3** | プロセス間・高速転送用。v3 で .NET Foundation 入り＋Source Generator 対応 |
| JSON | System.Text.Json（UTF-8 前提） | ContextFiles・manifest など「人間と AI が読む」ファイルはこちら。Utf8Json は作者自身が過去作としており（後継は MessagePack/MemoryPack）、新規採用はしない |
| 高速バイナリ（任意） | **MemoryPack**（Cysharp） | 必要になった場面でのみ。最初からは入れない |
| 文字列・ログ（任意） | ZString / ZLogger | 任意採用。趣味枠として候補に残す |

### 5.3 ライブラリ採用の線引き
- 「趣味として優先」は採用理由として正当だが、採用の可否は用途の有無で決める: PubSub（MessagePipe）と CLI（ConsoleAppFramework）とプロセス実行（ProcessX）は用途が実在するので確定採用。MemoryPack と Z 系は用途が出た時点で入れる。

## 6. DDD トラック × マイルストン対応表
| MV | DDD 側の同時成果物 |
|---|---|
| MV1 概要 | ドメイン列挙の初版（§3 のドラフト）と、UL 辞書の器（docs 内の用語集ファイル） |
| MV2 要求定義 | **UL v1**: 要求文書に現れる名詞・動詞を全て辞書に登録し、曖昧語・同義語を潰す（ここが UL の誕生地点） |
| MV3 要件定義 | 境界づけられたコンテキストの確定とコンテキストマップ（ドメイン間はメッセージのみ、の図） |
| MV4 DB設計 | ドメインモデル設計（集約・エンティティ・値オブジェクト）→ その永続化として DB／ファイル形式を設計する（DB からではなくモデルから） |
| MV5 プロトコル設計 | メッセージカタログ（ドメインイベント一覧＝PubSub 契約）と adapter 契約を、UL の言葉で定義する |
| MV6 Nyajesty 機能定義 | Nyajesty 群の各ドメインに層別の機能配置表（どの機能がどの層か）を作る |
| MV7 KittenKitten 機能定義 | 同上（KittenKitten 群）。コマンドは Presentation、ユースケースは Application、と全機能を層に落とす |
| MV8 テスト仕様 | ドメインルールのテスト（状態遷移の正当性など）を集約単位で設計する |
| MV9 実装計画 | プロジェクト構成（ドメイン×層のプロジェクト分割と DI 登録）を確定し、チケットへ分解する |

## 7. 未決事項
- .NET のバージョン確定（10 LTS 想定）と、Mac 側 dotnet SDK の導入確認（実装環境調査に含める。ミントの VM には dotnet 未導入＝2026-11-09 実測）。
- Nyajesty の Web UI の実現方法（.NET の最小 Web 構成で足りるか）は MV6 で扱う。
- MessagePipe の medamap 版フォーク（github.com/medamap/MessagePipe）について: 本家の UDP 実装の不便な箇所を魔改造し、UDP メッセージングを実現したもの。パナソニック案件で実使用され、納品前にクローンリポジトリごとパナソニックへ納品済み（先方で更にバグ改修されている可能性あり）。MeOwVERsE では当面は純正 MessagePipe を使い、フォーク採用はプロセス間／UDP の要否が決まる MV5 以降で判断する。

---
本書の承認をもって、旧設計の言語前提（Python）は C#/.NET へ置き換える。

---

## 追記（2026-11-11、boss 承認）: オニオンアーキテクチャにおけるゆるさの許容ライン

本追記は、とりすーぷ「Unityでオニオンアーキテクチャ」と PoppoLibrary の実践を .NET に適用する際の判断基準を定める。本質的な知識と実装都合を分けることが目的であり、層数や interface の数を増やすこと自体は目的ではない。ガチガチに締めて実装が煩雑になるのは本末転倒であり、本追記の許容範囲内での実装選択は新たな承認を要しない。

### 厳守する本質
- 責任の所有者とユビキタス言語を明確にする。業務の不変条件と共有プロトコル規則を、保存・伝送・UI の実装都合に埋め込まない。
- 責任間の直接参照は下位方向のみとし、ProjectReference を循環させない。兄弟責任の直接参照を禁じ、連携はグループ Core の公開契約か境界メッセージで行う。Global は特定グループの内部や全体 Common に依存しない。
- Presentation は業務への発行・購読だけを行う（Application への参照を、業務メソッドの直接呼び出しの許可と解釈しない）。
- 境界メッセージの方向遷移・履歴追記・ペイロード不変・最終宛先でのデコード・相関 ID による応答を守る。責任内・基盤ローカルの PubSub にまでエンベロープを強制しない。
- 状態の所有者と寿命を明示し、DI で共有する。mutable static や隠れたサービス探索で常駐処理へアクセスしない。
- 保存・通信・外部プロセス等の具体処理は Infrastructure に置き、実装の選択は Host／モジュール登録に集める。

### 責任・層とアセンブリ粒度（MV9 追記2 と対）
- 各責任の層はフォルダと名前空間で区別し、原則として1つの責任を1つのアセンブリにまとめる。入口（Host/Cli/Mcp/Web）は実行形式・配布・SDK/TFM の必要に応じて分離する。
- 同じアセンブリに置いても、Domain から実装型・外部操作へ依存すること、Presentation から業務 API を直接呼ぶことは許可しない。アセンブリ内の層方向・禁止依存・公開面は Tests.Contract のアーキテクチャテストで担保し、変更の前に必ず実行する。
- 実装詳細は原則 internal にし、公開するのは必要な契約とモジュール登録口だけとする。InternalsVisibleTo は層別制御ではなくアセンブリ全体への許可であるため、必要なテスト等へ限定する。
- 別アセンブリへの分離が必要になったら、理由と範囲を記録して個別に決める（全責任への自動適用はしない）。

### 許容する緩和
- Domain が依存してはならないのは上位責任・実装層・プラットフォーム実体である。下位 Domain の契約、BCL の値・計算、Task/ValueTask/CancellationToken、Guid 等の常用型は利用してよい。「System 名前空間だから」という理由だけで時計・IO の直接利用を許可しない（時刻・IO の観測と操作は Infrastructure/Host、業務判定の時計は注入する）。
- interface は能力と共有する意味の所有者に置く。複数層で共有する能力契約は原則 Domain に置く。Application 固有の局所的な協調ポートは、署名が Domain/BCL 型で閉じ、Domain から不要で、責任境界や依存グラフを破らない場合に限り Application 定義を許容する。
- Application はライフサイクル、常駐ノード、手続き API の interface を実装してよい。具体的な IO は別の能力へ委譲する。
- 不変条件・状態遷移・共有配送規則は原則 Domain に一元化する。単一ユースケース内の小さな判定・変換・分岐は Application に置いてよく、純粋関数であることだけを理由に移動しない。
- CentralHub、打刻カウンタ、バッファ等の手続き上の状態は Application が所有してよい。業務状態は Domain のエンティティ／集約、外部資源の状態は Infrastructure が所有する。
- ServiceNode 型の抽象基底で起動・初期化・終了の共通プロトコルを再利用してよい。基底は万能サービスにせず、不要なサービスに継承を強制しない。
- MessagePipe/R3 の通知・観測型は、意味のある契約を簡潔に表す場合に Domain でも利用してよい。ただし Domain に broker の構築、購読の常駐管理、UI scheduler は持ち込まない。現に使わないライブラリを各プロジェクトに配布しない。
- Domain の DTO の MessagePack 属性を許容する。serializer/codec が実装都合で変わる場合は Application の発行・受信支援または Infrastructure に分ける。
- 使用するパッケージは利用する責任のプロジェクトに明示し、版は中央 props で管理する。型の使用許可と ProjectReference の許可は別に判断する。
- テストは検証対象の全層と fake を参照してよい。src から tests への参照は禁じる。テストのためだけに本番の公開 API や責任間参照を増やさない。

### 参照と変更の扱い
- MV9 の参照許可表は本追記の条件を併記して読む。全体 Common と自グループ Common を区別する。Host／モジュール登録は必要な具象を選択するための参照を持てるが、業務処理の迂回路にしない。
- 許容範囲を超える緩和が必要な場合は、対象の型／参照、用途、契約の所有者、参照グラフと実行時依存への影響を短く記録し、監査者と boss が判断する。
