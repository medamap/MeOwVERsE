# 999000 監査者向けコマンド・オプション詳細

以下は、この枝の `src/Cli/Program.cs` と Release ビルドの `--help` を照合した説明です。`kk` の準備は [README](../../README.md)、背景は[運用手順](../../docs/operations.md)を参照してください。`<...>` は実値に置き換える記号で、そのまま入力しません。位置引数はコマンドの後ろに順番どおり置き、オプションは名前と値を組にします。必須と書いた項目に既定値はありません。bool のスイッチは省略時 false、付けると true です。

## 共通指定と出力

通常のプロジェクト操作では、次のように対象を明示できます。

```text
kk --db <project.db> --workspace <project-root> --mew-mew <project-root>/MewMew --actor <registered-id> --json doctor
```

- `--db <path>` は対象 DB です。明示オプション、次いで `MEOWVERSE_DB` が優先します。未指定なら最寄りの root marker `.meowverse/project.json` の project_id を登録簿で解決し、marker がなければ `--project <id>` を登録簿で解決します。対象が決まらなければ案内エラーです。空の別 DB を作らないよう、実在と用途を先に確認します。
- `--project <id>` はグローバルオプションです。案件外から ID を指定して登録簿の datastore・LocalPath・MewMew を使えます。明示 DB と root marker が優先するため、別案件の root 内では切替手段にしません。
- `--registry-db <path>` は installation DB です。明示した絶対パス → `MEOWVERSE_REGISTRY_DB` → 既定 `~/.local/share/meowverse/installation.db` の順です。`project init/list/show/present/approve/resume/abandon/mark/switch` は root marker より先に登録簿を使いますが、明示 `--db` / `MEOWVERSE_DB` は引き続き優先します。`project wind/language/outbox` と通常操作・snapshot は案件側です。登録簿は directory・台帳であり、`project_selection` を対象決定に使いません。
- `--workspace <dir>` は作業ルートです。明示値、`MEOWVERSE_WORKSPACE`、marker の root または `--project` の LocalPath、旧探索、最後に cwd の順で不足値を補います。
- `--mew-mew <dir>` は文書ルートです。明示値、`MEOWVERSE_MEW_MEW` が優先し、marker／`--project`／旧探索なら root 配下の `MewMew/`、それでもなければ workspace 配下の `.mewmew` です。相対パスは workspace 基準です。anchor projection は独立した固定 `MewMew/anchor-projection.json` です。
- marker 探索は cwd から祖先へ進み、最寄りの `.meowverse/project.json` を読みます。不正 marker や不明 ID はエラーです。互換経路として登録簿なしでは旧 `.mewmew` ディレクトリの探索で `.mewmew/project.db` を補います。明示 DB でも不足 workspace・MewMew の旧探索は残ります。任意の datastore 名を探す機能ではありません。
- `--actor <id>` は実行者として記録する登録済み Actor ID です。通常操作では必須で、既定 Actor はありません。必要な Active 状態や boss 権限は操作ごとに検査されます。snapshot と help・version は Actor なしで使えます。AI が boss を名乗るための指定ではありません。
- `--json` は機械処理向け JSON 出力を求めます。省略時は通常表示です。通常表示も操作によっては整形 JSON です。JSON 失敗応答は `code/kind/message/details`、引数の不備等は終了1です。以前の外側の `error` キーを前提にしません。probe の診断結果内の `error` は別です。
- `--help`／`-h` はヘルプ表示で、DB と Actor の準備前でも使えます。`kk verdict --help` のように対象を指定します。情報の版は `kk version` で確認できます。後者の独自追加オプションはありません。
- `--git-cli`、`--github-cli`、`--gitlab-cli` は VCS 連携で使う実行ファイルで、既定はそれぞれ `git`、`gh`、`glab` です。別配置が必要なときだけパスを指定します。実行ファイルの指定は認証・承認の代わりになりません。
- `--fake-script` は試験用 Fake adapter のスクリプトです。既定は CLI 実行ディレクトリの `fake-cli/fake-cli.sh`、`--fake-scenario` の既定は `success` です。隔離した動作確認用で、実 Worker の成功証拠にはしません。

## project：導入とプロジェクト設定

初期化群は installation DB を指定します。開始・再開・放棄は boss、switch は Active な登録済み非 system Actor の経路です。

`project init` は、次のいずれか一つを選びます。

- `--plan <json>` は新しい計画ファイルです。既定 null、`--resume` と二者択一で必須です。新規開始に使い、snake_case の JSON に実際の配置と固定 ref を記します。開始は最初の提示までです。
- `--resume <id>` は保存済みの初期化 ID です。既定 null、plan と排他的です。段の承認後や失敗原因解消後に使います。初期化 ID を作り直して副作用を重複させないでください。
- `--existing` は既存 checkout を採用する開始モードです。既定 false。plan と一緒に使います。origin と plan の一致、未初期化等の条件があり、remote 作成や clone をしません。resume のモードを切り替えるための指定ではありません。

`project resume <id>` は位置引数に必須の初期化 ID を取り、init の resume と同じ継続処理を呼びます。独自オプションはありません。`project show <id>` は保存状態を読むとき、`project present <id>` は現在の段を提示するときに使い、いずれも必須 ID、独自オプションなしです。present は単なるファイル閲覧ではありません。

`project approve <presentation>` は必須の提示イベント UUID を位置引数に取り、次を使います。

- `--result <text>` は必須の確認結果です。読んだ配置と影響を具体的に残します。空欄や定型句だけで判断の内容を代替しないでください。
- `--decision <text>` は必須の判断です。次段を実行させる承認は `approve` を指定します。理由を書くだけでは段は進まず、その後 resume が必要です。同じ提示を二度完了にはできません。

`project abandon <id>` は未完了の初期化 ID または project ID が必須で、`--reason <text>` も必須です。計画を放棄する理由を残し、既存 checkout と DB は削除しません。完了済み・不明 ID は拒否し、段の実行中なら終了を待ちます。

`project list` は一覧と `selected`（最後に switch した ID）を読みます。`project switch <id>` は完了案件の ID を記録する legacy・情報用で、操作対象は変わりません。案件内の root marker、案件外の `--project <id>`、または明示 DB を使います。

`project mark --project-id <id> [--root <dir>] [--force]` は既存登録案件の root に `.meowverse/project.json` を作ります。project-id は必須、root は既定 cwd、force は既定 false です。同じ ID は保持し、異なる ID は force なしでは拒否します。不正 marker は読取エラーになります。初期化完了時には自動作成されます。

`project wind [value]` は位置引数省略で表示、`calm/breeze/gout` の指定で保存します。未設定の値は calm です。boss 専用ではありません。実行1回だけを変えたいときは spawn の上書きを使います。

`project language [code]` は省略で現在値と出所・確信度を表示します。初回未判定は undetermined で、code は ja や pt-BR 等の認識可能な言語・文化コードです。指定時は手動上書きを保存します。

- `--detect` は既定 false。自動判定を明示再実行したいときに付けます。手動上書きは消しません。
- `--clear-override` は既定 false。上書きを解除し、自動判定に戻すときに使います。code、detect、clear-override は相互に併用できません。いずれも Active な非 system Actor が操作できます。

`project outbox [path]` は省略で表示、パスで保存、`off` で解除します。既定は未設定です。相対パスは workspace 基準で、親を先に用意します。変更は boss 専用で設定時は初回出力を試みます。解除は既存ファイルを消しません。失敗時の扱いは[outbox 節](005001_Administrator_可視化_outboxと自動反映.md)を参照してください。

## milestone：戦略と開発の区切り

`milestone strategy` は boss がブランチ戦略を保存します。次の4項目はすべて省略可能ですが、呼ぶときは変更後の戦略全体を意識します。

- `--main <name>` は主系列名で、既定 `main` です。既存リポジトリの主系列が別名のときに合わせます。これだけで Git の既存ブランチを改名しません。
- `--develop <name>` は集約系列名で、既定 `develop` です。プロジェクトの実際の系列に合わせ、main と役割を取り違えません。
- `--milestone-pattern <pattern>` は開発単位の名前で、既定 `milestone/<id>` です。`<id>` を必ず含め、シェルでは引用します。後から作るマイルストーンのブランチ名を導きます。
- `--ticket-pattern <pattern>` はチケットの名前で、既定 `ticket/<ticket-id>` です。`<ticket-id>` が必須です。VCS のチケットブランチ検査にも関わるため、単なる表示名と考えないでください。

`milestone create <id>` は新しい一意 ID が必須で、`--name <text>` は必須の人間向け名称です。目的が分かる名前を付けます。戦略の定義が先に必要で、保存する repository は workspace です。Active な非 system Actor が使えます。

`milestone list` は全体を読み、`milestone tickets <id>` は必須 ID の所属チケットを読みます。独自オプションはありません。`milestone assign <id> --ticket <ticket-id>` は active のマイルストーン ID と必須のチケット ID を取り、所属を変えます。別の単位へ移すときは、過去のイベントの所属は書き換わらない点も確認します。

`milestone note <id> <note>` は両方が必須の位置引数です。複数語を含む所感は引用します。前後を trim した1〜2000文字で、既定の本文はありません。active の単位に使い、最新欄と更新イベントが残ります。

`milestone close <id>` は必須 ID の active 単位を閉じます。独自オプションも自動全件受理検査もありません。close 前に人間が未解決のチケットを確認します。マイルストーン終了期限の委任にも影響します。

## wizard：節目の提示と人間の判断

`wizard list` は節目を検出して一覧にします。`--missing` は既定 false、付けると未提示のものに絞ります。これは全種類を対象とする一覧で、Doctor が必須提示として警告する種類だけの一覧ではありません。

`wizard show <id>` は必須の節目 ID を受け取り、雛形から提示を記録します。独自オプションはありません。返った presentation のイベント ID を判断に使います。

`wizard complete <presentation>` は必須の提示イベント UUID と、必須の `--result <text>`（確認結果）、`--decision <text>`（boss の判断）を取ります。project approve と同じ判断記録の処理を使います。boss 専用で、提示を読んで判断を残すために使い、チケットの受理やマージ承認を置き換えません。

`wizard prepare-delivery --reason <text>` は必須の理由を付け、配送前の意思を記録して BeforeDelivery を検出可能にします。実配送するコマンドではありません。既定理由はありません。

`wizard template --kind <kind>` は必須の節目種類の雛形を読みます。種類は ProjectStart、MilestoneStart、MilestoneEnd、TicketStart、TicketComplete、BeforeMerge、BeforeDelivery です。既定の種類はありません。

`wizard set-template` は boss が雛形を変更します。

- `--kind <kind>` は必須の適用先です。上記の種類を指定し、別の節目を上書きしないよう確認します。
- `--id <id>` は必須の雛形識別子です。組込み用の `builtin/` は予約されていて使えません。
- `--version <text>` は必須の版です。以後の提示に使用版を残すため、内容を変更するときに版を区別します。
- `--file <path>` は必須の本文ファイルです。実ファイルを読み込みます。パスだけを提示に保存するものではなく、空の雛形は使えません。

## review／verdict／accept：三つの区切り

いずれも必須の位置引数はチケット ID です。各成功後に自動アーカイブを試みるので、終了コードに加え archive_warning を読みます。

`review` は processed の最新報告に検証完了があることを確認して、Stage1 Accept を記録し in_review へ進めます。

- `--model <text>` は一次確認者のモデルで、既定 `human` です。AI による確認では実モデルを明示し、既定値で人間の確認を装わないでください。
- `--session <text>` は一次確認のセッション参照で、既定 null の場合は新しい UUID を生成します。後から証拠へ戻れるよう実セッションを指定する用途です。
- `--reason <text>` は根拠で、既定 `Stage 1 reviewed` です。不一致が残る場合も検証完了とは区別し、実際に何を確かめたかを上書きして残します。handoff の最終判定ゲートはこの操作の対象外です。

`verdict` は最終監査です。最新 handoff の audit_ready が必要です。

- `--result <value>` は必須で accept／reject／fail の小文字を選びます。accept は in_review を維持し、reject／fail は対応する状態へ進めます。reverse 単独は受け付けません。
- `--reason <text>` は必須の根拠です。再実測と要求との関係を書き、結論だけの一語にしません。
- `--model <text>` は必須の実モデルです。都合のよいモデル名を推定して補わず、監査に使ったものを記します。
- `--session <text>` は必須の実セッションです。handoff 確認と一致する Actor・session を使います。別 session の確認を使うと拒否されます。
- `--reason-code <text>` は既定 null ですが、reject では必須です。同種の差し戻しを識別できる理由の分類に使います。
- `--reason-location <text>` は既定 null ですが、reject では必須です。直すべき文書節やファイル箇所等を具体的に指します。
- `--reverses <uuid>` は既定 null。以前と異なる最終判断を出すとき、同じチケットの元判定 UUID を指定します。ticket ID や別チケットの判定は指定しません。以前のレコードを変更せず理由付きで追記します。

`accept` は最終受理です。通常は Active な人間 boss、委任経路では範囲内の Actor が使います。直近の判定が FinalAudit Accept であり、in_review である必要があります。

- `--reason <text>` は受理理由で、既定 `Boss final acceptance` です。どの監査と成果物を受け入れたかを明示するため、具体的な理由にします。
- `--session <text>` は受理を記録するセッションで、既定 null は新しい UUID になります。受理者の記録を追える参照を明示できます。verdict の handoff session と同じものを強制する指定ではありません。
- `--auth <id>` は既定 null、その場合は boss 経路です。委任を使う場合は acceptance を含む有効な委任 ID を指定します。force 用の一回限り承認では代用できません。

## delegation と force：承認の範囲

`delegation grant` は boss 専用です。

- `--operations <list>` は必須のカンマ区切りで、acceptance／force／push／merge／rollback から選びます。実際に任せる操作だけを並べます。金銭に関わる操作は追加できません。
- `--reason <text>` は必須の発行理由です。どこまで任せるかを人間があとから読める言葉で書きます。
- `--milestone <id>` は既定 null。指定するとこのプロジェクトの active なマイルストーンに範囲と終了期限を絞ります。閉じた単位には発行できません。
- `--expires <datetime>` は既定 null。時差付きの将来日時を使うと期限を曖昧にしません。milestone と少なくとも一方が必須で、期限ちょうどから無効になります。両方なら早い方が限界です。

`delegation list` は有効な委任を一覧にし、失効の再評価も行います。単なる不変のファイル閲覧ではありません。独自オプションはありません。`delegation revoke <id>` は必須の委任 ID を boss が取り消します。独自オプションはなく、過去の操作を取り消す効果はありません。受任者指定のオプションもありません。

`force-grant --reason <text>` は必須の理由で boss が一回限りの承認を発行します。返った ID を次の force に使います。

`force <ticket>` は必須の ticket ID を取り、次のすべてが必須です。

- `--to <state>` は修復先の状態です。11状態から選び、実結果を確かめて決めます。同じ状態への変更はしません。
- `--reason <text>` は具体的な修復理由です。過去の事実を置き換える説明ではなく、なぜ通常経路で扱えないかを残します。
- `--auth <id>` は一回限りの force 承認 ID、または force 範囲の有効な委任 ID です。発行した理由・範囲と合わせて使い、勝手な ID は使いません。

`transition <ticket>` は必須 ticket に、必須 `--to <state>` と `--reason <text>`、任意の `--session <text>` を取ります。session の既定は null で、遷移に必要な保存セッション参照を渡す用途です。通常は boss の手動経路で、accepted への指定は拒否されます。狭い interrupted への橋渡し条件は[権限の節](003003_Administrator_監査の作法_force操作と権限の境界.md)を参照し、Worker 停止は interrupt と区別します。

## handoff：作成、読了、鮮度

`handoff <ticket>` は必須 ticket ID を取り、`--output <directory>` も必須です。未存在の出力先を選び、相対パスは workspace 基準です。実在する指示と参照アーカイブが必要です。既存パッケージを上書きして確認記録を流用しません。

`handoff-confirm <directory>` は必須のパッケージディレクトリを取り、次が必須です。

- `--session <text>` は新担当の実セッションです。Actor とともに確認に結び付き、verdict の session に一致させます。
- `--summary <text>` は読んだ目的・原則・再開点の実際の要約です。本文を読む代わりに定型句を入れる機能ではなく、正しさの自動採点もありません。

`handoff-status <directory>` は必須 directory と必須 `--session <text>` で、実行 Actor／session の確認状態を調べます。confirmed と audit_ready の両方を読み、古い場合は新たに生成・読了・確認します。directory はいずれも相対なら workspace 基準です。

## doctor／snapshot／anchor：読む、写す、確定する

`doctor` に独自オプションはありません。Active な登録済み非 system Actor で対象 DB を読み、所見を返します。read-only で修復はしません。終了0と所見0件を区別します。

`snapshot` は Actor 不要です。

- `--out <path>` は必須の JSON 出力先です。ヘルプは `--out-path` の別名も表示しますが、現在の入口は明示的に `--out` の存在を検査するため、この綴りを使います。相対指定は cwd 基準です。親が存在し、datastore と MewMew の外である必要があります。
- `--full` は既定 false。同じイベント連番でも再生成したいときに付けます。形式1の既存ファイルから2への更新、イベントなしの指示書変更にも使います。省略すると同じ watermark の既存ファイルは保持します。

`anchor init` と `anchor checkpoint` に独自オプションはありません。Active な登録済み非 system Actor、対象 DB・workspace を明示して使います。前者は未導入時だけ、後者は記録を確定して Git projection を出すときです。異常を初期化で消さないでください。[保証範囲](004001_Administrator_信頼と証跡_TRUST-ANCHOR.md)を先に読みます。

## actor／relation：主体と依存

`actor register <id>` は boss が一意の必須 ID を登録します。

- `--kind <kind>` は必須の種類です。Human／Manual／Cli／Api 等の列挙値を使います。System は予約主体で通常登録を拒否します。Human というだけで boss にはなりません。
- `--cli <kind>` は既定 null、Cli／Api では必須、それ以外では指定不可です。利用する adapter の種類を指定します。たとえば Codex や OpenCode で、プローブ済みモデル名そのものを入れる欄ではありません。この CLI は任意の endpoint 設定や実行パスの登録をすべて公開しているわけではありません。
- `--display-name <text>` は既定 null で、その場合 ID を表示名に使います。人間が一覧で識別できる名前を付けられます。Cli／Api は Disabled で作り、成功 probe 後に有効にします。タグや IsBoss をこのコマンドでは設定できません。

`actor list` は一覧で、独自オプションはありません。`actor probe <id>`（同じ経路の `probe <id>`）は必須対象 ID を boss が調べ、認証と能力の観測を保存します。独自オプションはありません。認証成功かつ error なしなら Disabled を Active にします。終了0だけで成功とせず、is_authenticated と error を確認します。

`relation add <from> <to>`／`relation remove <from> <to>` は両端の ticket ID が必須です。`--kind <kind>` も必須で blocks／requires-info（requires_info も可）／relates を指定します。登録済み非 system Actor の計画編集用です。blocks の from は「to に阻まれる側」です。requires-info と relates は保存された from→to の向きです。重複追加、存在しない削除、不明端点、blocks の循環は失敗し、変更・イベントを残しません。

```sh
kk --actor auditor relation add KKT-0124 KKT-0123 --kind blocks
```

これは KKT-0124 が KKT-0123 を待つ指定です。新規登録時の `register --blocks` は「この ticket が指定先を阻む」、`--blocked-by` は「この ticket が指定先に阻まれる」という入力側の向きなので混同しません。

## progress と補助的な読取り

`progress <ticket>` は必須 ticket ID に次の二つを必須指定します。

- `--percent <int>` は0〜100の自己申告値です。現在の見積りを伝えるために使い、下がることもあります。受理率ではありません。
- `--note <text>` は空白だけでない1〜500文字です。今していることや問題を具体的に記します。in_progress 以外では報告できず、報告による状態遷移はありません。

`spawn <ticket>` の進捗上書き `--progress-wind <value>` は既定 null で、その場合プロジェクト値を使います。calm／breeze／gout を実行1回だけ変える用途で、保存値は変更しません。spawn 全体の実行管理は Operator に渡します。

`show <ticket>` は必須 ID の報告・検証・判定・イベント等を読み、独自オプションはありません。`list` は省略時すべて、`--status <state>`、`--assignee <actor-id>`、`--milestone <id>` はそれぞれ既定 null の絞込みです。複数指定はすべてに合う対象だけになるため、空の結果を「仕事なし」と即断しません。`context` は独自オプションなしで6文脈を再生成します。読取りだけの doctor と区別してください。

この付録は Administrator が扱う CLI の範囲です。MCP の pull_context／rollup_memory／get_memory、JSON アダプターの submit_verdict 等は CLI 名として呼びません。実行、保全・復元、VCS の詳細は[運用手順](../../docs/operations.md)と他巻の対象です。

根拠: [CLI コマンド定義](../../src/Cli/Program.cs)、[snapshot 定義](../../src/Cli/Infrastructure/SnapshotExporter.cs)、[運用手順](../../docs/operations.md)、本枝のビルド済み CLI の各 `--help`（2026-11-21 確認）。
