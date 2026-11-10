# MeOwVERsE 実装計画・チケット分解（MV9 成果物）

版: v1.0（2026-11-09）
位置づけ: 設計フェーズの最終成果物。MV1〜MV8 の設計を実装チケットへ分解し、依存関係・担当案・完了テストまで確定させる。本書の boss 承認をもって設計フェーズを終了し、実装フェーズへ移る。旧ドラフトの先行チケット一覧（KKT-0001〜0023、Python 前提）は本書に置き換える。
**フィックス記録（2026-11-10）**: 設計一式（MV1〜MV9、DDD 方針、UL 辞書）は、2026-11-09 夜のフォルダ／アセンブリ規律と、2026-11-10 のメッセージング方向モデル（MV5 §6〜§6.3、DDD 方針 §3.6）を含む現在内容で一旦フィックスされた。以後の設計変更は、変更理由とともに本書または当該文書へ追記する形でのみ行う。

## 1. プロジェクト構成（ソリューション）
構成の規律（2026-11-09 ユーザー指示）:
- **ドメイン責任の中では Presentation / Application / Infrastructure / Domain のフォルダをきちんと分ける**。フォルダ数が爆発してもよい（爆発を抑えるための省略はしない）。
- ドメイン責任によっては **Presentation フォルダが存在しない場合もあり得る**（無いことが正しい責任では作らない）。
- ドメイングループのフォルダの下には、ドメイン責任名のフォルダに加えて、必要に応じて **Core**（グループ内のコアドメイン）と **Common**（グループ内の共通ドメイン）のフォルダを作ってよい。これらの中にも同じ4層フォルダがある。
- **フォルダ階層がそのまま名前空間になる**ようにする（例: `MeOwVERsE.KittenKitten.Core.Domain`）。
- **アセンブリはドメイン責任×層で分ける**（2026-11-09 追加指示）。依存方向はプロジェクト参照で物理的に固定し、循環参照をコンパイル時に不可能にする。プロジェクト名は名前空間と一致させる（例: `MeOwVERsE.KittenKitten.Core.Domain.csproj`、フォルダ `src/KittenKitten/Core/Domain/`）。数が多くなることは許容する。
- アプリケーション単位の Core / Common も作ってよい。最上位には **MeOwVERsE.Global**（全体共通: エンベロープ定義、グループ間中継、基盤）を置く。

構成の型（KittenKitten グループの例。他グループも同型）:
```
src/
  Global/            MeOwVERsE.Global.{Domain, Application, Infrastructure}   … 全体共通、エンベロープ定義、ルーティング表と判定ロジック
  Common/            MeOwVERsE.Common.{Domain, Application, Infrastructure}   … アプリ共通（Identity, Time, Hashing 等）
  KittenKitten/      … ドメイングループ
    Core/            MeOwVERsE.KittenKitten.Core.{Domain, Application, Infrastructure, Presentation?}
    Common/          MeOwVERsE.KittenKitten.Common.{Domain, Application, Infrastructure}
    Registry/        MeOwVERsE.KittenKitten.Registry.{Domain, Application, Infrastructure, Presentation}
    AgentDispatch/   MeOwVERsE.KittenKitten.AgentDispatch.{Domain, Application, Infrastructure}
    Verification/    MeOwVERsE.KittenKitten.Verification.{Domain, Application, Infrastructure}
    Judgment/        MeOwVERsE.KittenKitten.Judgment.{Domain, Application, Infrastructure}
    Archive/         MeOwVERsE.KittenKitten.Archive.{Domain, Application, Infrastructure}
    Doctor/          MeOwVERsE.KittenKitten.Doctor.{Domain, Application, Infrastructure, Presentation}
    Vcs/             MeOwVERsE.KittenKitten.Vcs.{Domain, Application, Infrastructure}
  Nyajesty/          … ドメイングループ（Common / Board / Consultation / Handoff が同型に並ぶ）
  Host/              MeOwVERsE.Host                                             … 起動と DI 組み立て（サービス層ホスト）
  Cli/               MeOwVERsE.Cli                                              … kk（システム全体の Presentation）
  Mcp/               MeOwVERsE.Mcp                                              … MCP サーバ（後段）
tests/               MeOwVERsE.Tests.{Domain, Contract, E2E}
docs/                … 設計文書一式と運用ルール、雛形集
```
参照方向の固定（プロジェクト参照の許可表）:
- 責任の Domain → Global.Domain と自グループ Common.Domain のみ。
- 責任の Application → 自分の Domain、グループ Core の公開契約（Domain のインターフェイス）、Common.Application。
- 責任の Infrastructure → 自分の Domain（具象化のため）。
- 責任の Presentation → 自分の Application のみ。
- グループ Core → 自グループ Common と Global の契約のみ（責任の内部は参照しない）。
- 兄弟の責任同士は参照しない。連携は Core の Application API か、エンベロープ付きメッセージの中継（DDD 方針 §3.6）でのみ行う。

【追記 2026-11-10: 参照許可表の是正（KKT-0103 Session B の阻害報告を受け、監査者が決定）】
理由: Session A の許可表のままでは、(1) Application 層に置いたポート（インターフェイス）を Infrastructure が実装できない、(2) メッセージ契約（Global.Application）を各責任の Application が利用できない、(3) Global.Domain が Common.Domain の EntityId を使えない（循環になる）、という3点の不整合が実装段階で判明した。いずれも DDD 方針 §3.2 の階層（上位→下位、Infrastructure は最外周）の読み落としであり、方針自体は変えない。是正:
1. 責任の Infrastructure → 自分の Domain ＋ **自分の Application**（Application のポート実装のため）。グループ Common / Core / Global の Infrastructure も同型とする。
2. 責任の Application → 従来の参照に加え **Global.Application**（エンベロープ規則・ルーティング等の全体契約の利用のため）。Global は最下層であり循環は生じない。
3. エンベロープの CorrelationId は Global.Domain 内の専用値型 `CorrelationId`（Guid ラッパ）とする。Common.Domain の EntityId は Global から参照しない。
4. Global.Domain のペイロード DTO には **MessagePack.Annotations**（属性専用、依存を持たない）の PackageReference を許可する。
5. テストプロジェクトは、検証対象のアセンブリへの ProjectReference を持ってよい（参照方向の固定は src 側の規律であり、テストは対象を参照する側に立つ）。
なお Nyajesty 群に Core 責任は存在しないため、ルーティング表の他グループ宛て経路は論理アドレスとして登録し、実行可能なゲートウェイの有無とは区別する。

【追記2 2026-11-11: アセンブリ粒度の変更（案B 採用、boss 承認）】
検討経緯: KKT-0103 の実装で「責任×層」の細粒度分割と参照許可表の煩雑さが問題になり、監査者の検討指示で Codex が2本の検討レポート（ゆるさの粒度、アセンブリ粒度と担保方法）を提出、監査者が取捨選択し、boss が案B を条件つきで承認した。実測根拠: PoppoLibrary は本体全体が1アセンブリ（asmdef は本体＋Demo の2つ）であり、層分割は実践上の必須ではないこと。MeOwVERsE の現コードは手書き43ファイル・706行の骨格段階で、移行コストが最小であること。
決定:
1. アセンブリは**責任単位**とする（Global、全体 Common、各グループの Core/Common/各責任、Host、Cli、将来の Mcp 等の入口）。層（Presentation / Application / Infrastructure / Domain）はフォルダと名前空間で区別し、フォルダ＝名前空間は維持する。プロジェクト名＝責任名とし、全層の名前空間をプロジェクト名に一致させる義務は置かない。不要な Presentation は作らない。
2. 参照規律は2層に分ける: (a) 責任間の ProjectReference は下位方向のみ・循環禁止・兄弟参照禁止を維持する。(b) アセンブリ内の層方向・使用してよい名前空間/API は、Tests.Contract のアーキテクチャテストで担保する（違反 fixture でテストが実際に失敗することも確認する）。規律テストは移行と同時に整備し、実行されない運用では案B の成立条件を満たさない。
3. 追記1の是正1（Infrastructure → 自分の Application）と是正2（Application → Global.Application）は、同一責任内の統合によりプロジェクト参照としては消滅し、(b) の名前空間規律へ変換される。追記1の是正3（CorrelationId)、是正4（MessagePack.Annotations)、是正5（テストの対象参照）は維持する。
4. エンベロープの書き換えは専用操作（GatewayOperations 等）に限定する規律を、アーキテクチャテストの呼び出し規則と不変条件テストで担保する。
5. 物理分離の例外（特定の共有契約の保護、異なる TFM/配布単位 等）は、必要になった時点で理由を記録して個別に決定する。全責任への自動適用はしない。
移行は KKT-0103 の是正作業として実施する（移行完了までは現行構成が有効）。ゆるさ全般の許容ラインは DDD 方針の追記「オニオンアーキテクチャにおけるゆるさの許容ライン」を正とする。

DI 登録は責任毎の `AddXxx()` 拡張にまとめ、ホストが一括で組み立てる（LifetimeScope の読み替え）。常駐サービスは CentralHub 方式で起動する。各ドメイン責任の Application 層には、その責任の出入り口である**責任内 Core ゲートウェイ**（常駐サービス）を置く。グループ Core 責任はグループのゲートウェイを担う（方向モデルは MV5 §6.1、DDD 方針 §3.6）。

## 2. 実装の開発マイルストン（DM）
| DM | 内容 | 出口条件 |
|---|---|---|
| DM1 土台 | repo と環境、骨格、コモンドメイン、Ticketing コア | T-DOM01〜05 が通る |
| DM2 コアループ | Registry、fake adapter、Verification、Judgment、ZipDeKure、CLI 骨格 | T-E2E01 / 02 が fake で通る |
| DM3 実 adapter | Codex / OpenCode adapter と契約テストの実機確認 | T-ADP 群が実 adapter で通る |
| DM4 文脈と Nyajesty | ContextFiles、handoff、Nyajesty 最小版、相談口 | T-E2E03 / 06 / 07 が通る |
| DM5 連携と初期化 | VCS 連携、節目ウィザード、プロジェクト初期化、force／委任の運用確認 | T-E2E04 / 05 / 09 / 10 が通る |
| DM6 受け入れ | doctor 完備、MCP（スタイル1）、ドッグフーディング移行 | MV8 §6 の受け入れ基準 |

## 3. 実装チケット台帳（確定版）
担当案: 実装は Codex（難所は監査者と相談の上で振り分け）、監査は全件 Muse。粒度は1チケット＝1プロンプト1セッションで完結する大きさに切る。

### DM1 土台
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0101 | chore | MeOwVERsE 自身の repo 初期化（GitLab オリジン＋GitHub ミラー、ブランチ戦略の自プロジェクト適用、docs 配置） | - | 手順の実施記録 |
| KKT-0102 | survey | Mac 実地確認（dotnet SDK、codex / opencode の導入・認証・モデル一覧、OpenCode のセッションID取得経路の確定） | - | MV5 §4.2 の未確定欄が埋まる |
| KKT-0103 | implement | ソリューション骨格＋コモンドメイン（ID、時刻、ハッシュ、常駐サービス基盤 CentralHub 方式）＋メッセージ基盤（エンベロープ定義、方向遷移、ルーティング表 v1、責任内 Core ゲートウェイの雛形、メッセージ分類の確定） | 0101 | T-DOM05 |
| KKT-0104 | implement | Ticketing コア（Ticket 集約、遷移表、関係、循環検出、イベント記録） | 0103 | T-DOM01〜04 |
| KKT-0105 | implement | 永続化（SQLite リポジトリ、MV4 スキーマ、マイグレーション） | 0104 | T-DOM 群の永続化版 |

### DM2 コアループ
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0201 | implement | Registry（Actor、プローブ結果の取り込み、権限モデル） | 0105 | T-DOM08 |
| KKT-0202 | implement | fake adapter と失敗モードスクリプト群 | 0105 | T-ADP01〜05（fake） |
| KKT-0203 | implement | 実行管理（spawn/resume/interrupt、ベースライン、supervisor の最小形） | 0201, 0202 | T-REG01 |
| KKT-0204 | implement | Verification（claims、検証器一式、検証結果の記録） | 0105 | T-REG03, T-DOM06 |
| KKT-0205 | implement | Judgment（署名付き判定、ハッシュチェーン、覆し、差し戻し構造化） | 0105 | T-REG04, T-REG08, T-DOM07 |
| KKT-0206 | implement | ZipDeKure（ステージング構築、manifest、配置、照合） | 0105 | T-REG07 |
| KKT-0207 | implement | CLI 骨格（register 系、list/show、遷移系、force、承認グラント） | 0201〜0206 | T-E2E01, T-E2E04 |
| KKT-0208 | implement | report / review / verdict の CLI と E2E 配線 | 0207 | T-E2E01, T-E2E02 |

### DM3 実 adapter
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0301 | implement | Codex adapter（thread_id 捕捉、resume、エラー分類） | 0203, 0102 | T-ADP 群（Codex） |
| KKT-0302 | implement | OpenCode adapter（ID 取得経路は 0102 の確定結果に従う） | 0203, 0102 | T-ADP 群（OpenCode） |
| KKT-0303 | survey | Muse adapter の要否判定（導入・課金の確認の上、boss 判断） | 0102 | 判断記録 |
| KKT-0304 | design | API adapter（OpenAI 互換）のインターフェイス確定のみ | 0203 | インターフェイス文書 |

### DM4 文脈と Nyajesty
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0401 | implement | ContextFiles 生成（常駐サービス、生成スタンプ） | 0208 | T-REG09 |
| KKT-0402 | implement | handoff 生成と理解度確認の記録 | 0401 | T-REG02, T-E2E03 |
| KKT-0403 | implement | トップレベル口4操作（サービス層）と prompt 生成 | 0401 | T-E2E07 |
| KKT-0404 | implement | Nyajesty 最小版（ボード、詳細、boss 操作パネル、手動操作バナー） | 0403 | T-E2E06 |
| KKT-0405 | implement | Nyajesty 相談パネルと Doctor パネル | 0404 | MV6 の機能照合 |

### DM5 連携と初期化
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0501 | implement | VCS 連携（ブランチ、PR/MR、節目の承認、vcs_links 記録） | 0207 | T-E2E09 |
| KKT-0502 | implement | 開発マイルストン管理と節目検出、誘導プロンプト雛形集 v1 | 0501 | FR-G05 の照合 |
| KKT-0503 | implement | プロジェクト初期化ウィザードとプロジェクト登録簿 | 0502 | T-E2E10 |
| KKT-0504 | implement | 包括委任の運用配線（委任中の表示、ロールバック手順、失敗経験の文脈注入） | 0501 | T-E2E05 |
| KKT-0505 | implement | スキルパック v1（監査／オペレータ用、トップレベル口の駆動） | 0403, 0503 | 導入手順の実地確認 |

### DM6 受け入れ
| ID | 種別 | 内容 | 依存 | 完了テスト |
|---|---|---|---|---|
| KKT-0601 | implement | doctor 完備（全検査項目、節目未提示検出、固有名称チェック） | 0504 | T-REG07, T-DOM09, T-DOM10 |
| KKT-0602 | implement | MCP サーバ（スタイル1、読み取り＋限定書き込み） | 0403 | T-E2E07 の MCP 版 |
| KKT-0603 | document | README と運用ルールの docs 整備（索引登録まで） | 0601 | MV6/MV7 の照合 |
| KKT-0604 | debug | ドッグフーディング移行（残チケットを KittenKitten へ登録し、1開発マイルストン完走） | 0601〜0603 | MV8 §6 受け入れ |

注: worktree 隔離並行（旧案の Phase 2）は本台帳に含めない。必要になった時点で別途チケット化する。

## 4. ブートストラップ手順（KittenKitten が無い状態で KittenKitten を作る）
1. DM1〜DM2 のチケットは、KittenKitten の代わりに「手作業の等価手順」で回す: 指示書とレポートは MewMew 相当のフォルダ構成でファイル管理し、監査（Muse）と boss 承認は本チャットの流れで行う。ZipDeKure 相当の zip も手作業でなく、簡単なスクリプトで機械生成する（命名 drift の再発防止）。
2. 切り替え点: KKT-0208 の完了（T-E2E01/02 が fake で通過）をもって、DM3 以降のチケットを KittenKitten 自身へ登録し、自己管理へ移行する。
3. 移行時に、手作業手順で作った DM1〜DM2 の記録（指示・報告・判定）は MewMew へ取り込み、欠けた署名等は「移行前の記録」として明示する（改竄に見える補完はしない）。

## 5. 実装開始前に boss が決める事項（決定済み）
**2026-11-10、boss が「U1〜U5 は推奨どおりで OK」と一括承認した。** 以下が確定内容である。

| # | 事項 | 決定 |
|---|---|---|
| U1 | .NET の版 | .NET 10 LTS（**実測で確定: 2026-11-10、Mac に SDK 10.0.403 を導入済み**。裏付け: .NET 10 は LTS、サポート終了 2028-11-14。.NET 8/9 は 2026-11-10 でサポート終了のため対象外） |
| U2 | MeOwVERsE 自身の repo 名と公開範囲 | GitLab/poppo-farm に private で「MeOwVERsE」、GitHub へミラー（KKT-0101 で実施） |
| U3 | 最初の実装担当の振り分け | 骨格とコア（DM1〜DM2）は Codex、判断が要る箇所は都度監査者へ |
| U4 | Muse の導入 | KKT-0303 の調査結果を見てから（急がない） |
| U5 | MiniMax / OpenCode の契約 | 現行のまま保留（KKT-0102 で認証状態だけ確認） |

---
本書の承認をもって設計フェーズ（MV1〜MV9）を完了とする。
