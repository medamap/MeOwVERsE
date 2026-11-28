# 999000 オペレーター向けコマンド・オプション詳細

2026年11月21日の本枝の Program.cs、サービス実装、Release ビルドの help を照合しています。`kk` は [README のソース版シェル関数](../../README.md)又は導入済み CLI を使います。以下の ID、パス、モデル、session、本文は実値へ置き換えます。`--help` は project／Actor の設定前でも使えます。

## 共通指定とパス

以後の例では次を設定したものとします。ファイルやディレクトリが存在することを確認してから実行します。

```sh
export MEOWVERSE_DB=/absolute/path/to/project/datastore/project.db
export MEOWVERSE_WORKSPACE=/absolute/path/to/project
export MEOWVERSE_MEW_MEW="$MEOWVERSE_WORKSPACE/MewMew"
kk --actor operator --json show KKT-0123
```

- `--db <path>` は project DB を明示します。省略時は MEOWVERSE_DB を使います。対象の取り違えを防ぐため、複数プロジェクトを扱うときは明示指定が役立ちます。
- `--registry-db <path>` は installation DB（初期化と保存先の台帳）です。明示した絶対パス、`MEOWVERSE_REGISTRY_DB`、既定 `~/.local/share/meowverse/installation.db` の順です。通常操作の対象は明示 `--db` / `MEOWVERSE_DB` → 最寄りの `.meowverse/project.json` → `--project <id>` と登録簿の順で、決まらなければ案内エラーです。`project switch` は legacy・情報用です。渡された対象の root と ID を確認し、登録簿なしの旧 `.mewmew` 探索は互換経路として扱います。
- `--workspace <dir>` は作業場所です。省略時は MEOWVERSE_WORKSPACE、root marker または `--project` の情報や自動探索を使い、それもなければ cwd（現在地）です。実行と検証を別の場所に向けないよう確認します。
- `--mew-mew <dir>` は文書の置き場です。省略時は MEOWVERSE_MEW_MEW 等で解決します。workspace に対する相対指定もできます。指示書の参照はこの下からの相対です。
- 互換経路では不足パスを補います。登録簿なしの旧探索では、現在地から親へ `.mewmew` ディレクトリのある最寄りルートを探して補います。探索時は DB=`.mewmew/project.db`、workspace=ルート、文書=`MewMew/`。探索もなければ文書の既定は workspace 下の `.mewmew` です。カスタム配置では3つを明示します。
- `--actor <id>` は登録済み操作主体です。通常操作で必須で、環境変数からの Actor 補完はありません。spawn/resume は担当 worker、一次確認はその担当 Actor、boss 専用操作は実際の人間 boss が行います。ID の指定は OS 認証ではなく、boss の名乗りを許すものでもありません。snapshot は Actor 必須の対象外です。
- `--json` は値なしのフラグです。機械処理向けの JSON を出します。失敗時は code/kind/message/details の DTO、終了コード1を確認します。通常モードでもコマンドによって JSON や短い一覧を返すため、表示の見た目で成功を決めません。
- `--fake-script <path>` と `--fake-scenario <name>` は検証用 Fake worker の指定です。既定は CLI 配置先の `fake-cli/fake-cli.sh` と success。実 worker の代わりに成果を証明する設定ではありません。`--git-cli`／`--github-cli`／`--gitlab-cli` の既定は git／gh／glab で、VCS 連携用です。通常の worker 選択には使いません。

## register — 単発登録

```sh
kk --actor operator register --title '表示修正' --kind implement --instruction Instructions/display.md --assignee worker --blocked-by '["KKT-0122"]'
```

- `--title` は必須の題名です。目的が読める短文にし、指示全文の代わりにはしません。
- `--kind` は省略なら implement。implement／survey／question／design／debug／document／chore が定義されています。調査と実装など、求める成果の違いを記録します。
- `--instruction` は省略可で既定 null の MewMew 相対参照です。登録できても spawn には指示参照が必要なので、投入前に非空の実ファイルを確認します。絶対パスや置き場の外への逸脱は使いません。本枝の採取は登録と同じトランザクションに参加し、採取失敗は登録をロールバックします。古い運用記述の document-uncaptured 警告による登録維持とは異なります。
- `--assignee` は省略なら未割当です。指定する担当は登録済み Actor。実行には Active な CLI/API worker 等の条件も別途必要で、ID を書くだけでは利用可能になりません。
- `--milestone` は省略なら所属なし。開発のまとまりへ所属させると一覧や監査対象をまとめやすくなります。
- `--blocked-by` はこの仕事が待つ既存チケット群、`--blocks` はこの仕事を待つチケット群です。どちらも省略時なし。同時使用できます。ready は blocker 全件の accepted を要求し、完了率や監査 Accept だけでは足りません。
- `--requires-info` は本文組立時に最新報告を参照したい相手、`--relates` は関連相手です。省略時なし。いずれも登録チケットから相手への関係で、blocks の着手制約と混同しません。

配列は JSON／カンマ形式で受けます。シェルでは上例のように JSON 配列を引用すると境界が分かります。登録で得た ID を保存し、例の ID をそのまま次へ使わないでください。

## register-batch — まとめて登録

```sh
kk --actor operator --json register-batch /work/plan/tickets.json
```

位置引数の JSON ファイルは必須です。名前を付ける追加オプションはありません。形式の例は次のとおりです。

```json
{
  "tickets": [
    {"key":"base","title":"表示調査","kind":"survey","instruction_ref":"Instructions/survey.md","assignee":"worker"},
    {"key":"fix","title":"表示修正","kind":"implement","instruction_ref":"Instructions/fix.md","assignee":"worker"}
  ],
  "relations": [{"from":"fix","to":"base","kind":"blocks"}]
}
```

key は同じバッチ内で参照する名前で、返却される正式 ID との対応を保存します。title を用意し、kind は省略なら implement です。assignee／instruction_ref／milestone は省略なら null で、必要に応じて指定します。relations は省略できます。チケット項目に register の `blocks` 等をそのまま置かず、from/to/kind で指定します。既存関係を含む循環検証に通らなければ全件をロールバックします。

## relation add／remove — 計画の関係を編集

```sh
kk --actor operator relation add KKT-0123 KKT-0122 --kind blocks
kk --actor operator relation remove KKT-0123 KKT-0122 --kind blocks
```

from、to の位置引数と `--kind` は必須です。kind は blocks／requires-info（requires_info も可）／relates。blocks は **from が to を待つ** 向きです。requires-info と relates は from→to を保持します。登録済み非 system Actor が編集でき、両端へイベントを記録します。重複追加、存在しない関係の削除、不明チケット、自己依存を含む blocks 循環は保存しません。ready にするためだけに依存を削らず、計画の合意を確認します。

## ready／hold／unhold／transition — 状態を扱う

```sh
kk --actor operator ready KKT-0123
kk --actor operator hold KKT-0123 --reason 'question: 仕様の回答待ち'
kk --actor operator unhold KKT-0123
kk --actor operator transition KKT-0123 --to interrupted --reason '記録済み会話で未確認項目を継続する'
```

ready、hold、unhold はチケット ID が必須です。ready は追加オプションなしで着手条件を確認します。hold の `--reason` は必須で、待つ理由を記録します。unhold に理由オプションはなく、内部理由 Unhold で復帰を要求します。保留を解除しても不確定な実行の問題は解消しません。

transition の `--to` と `--reason` は必須、`--session` は省略なら null です。session は手動操作の文脈を記録するために使い、会話 ID の新規登録にはなりません。通常は boss 専用ですが、Active な非 system Actor が in_progress かつ外部セッション本体ありのチケットを interrupted にする bridge は例外です。停止させたい実プロセスには interrupt を使います。accepted へはこの操作で進めません。cancel や force は [Administrator 巻](../Administrator/999000_Administrator_Appendix_監査者向けコマンド・オプション詳細.md)の権限手順へ渡します。

## spawn — worker を起動して完了まで待つ

```sh
kk --actor worker --json spawn KKT-0123 --model actual-probed-model --sandbox workspace-write --prompt '確認済みパッケージ全文' --progress-wind breeze
```

- 位置引数 ID は必須。ready のチケットを、割当先 worker の Actor として起動します。manual Operator の ID で worker を代用できません。
- `--model` は省略可ですが、probe 由来の許可モデルの先頭を使います。候補がなければ指定を要求します。実行モデルを固定したいときは取得済みの正確な名前を指定し、不明なモデルを代替選択に任せません。
- `--sandbox` は既定 workspace-write の文字列です。Codex では sandbox として渡され、OpenCode/API では助言扱いで host 側の隔離が必要です。指定しただけで全 worker に同じ制限が掛かるわけではありません。
- `--prompt` は既定 null。省略時は指示参照文字列が使われます。本文全文を使いたい場合は prompt／generate_prompt で組み立てて渡します。参照ファイルを一律に自動読込みするオプションではありません。失敗経験や言語の指示が追加される経路もあります。
- `--progress-wind` は省略時プロジェクト設定（未設定なら calm）。calm／breeze／gout のいずれかで、その実行だけを上書きします。breeze/gout は報告方法を prompt に追加しますが、進捗を自動測定しません。

開始基準、確定した外部 ID、worker・CLI・model・設定来歴が保存されます。終了コード0だけで成果物完成とはせず、試行の結果と ticket 状態を show で照合します。

## progress／project wind — 実行途中を知らせる

```sh
kk --actor operator project wind
kk --actor operator project wind gout
kk --actor worker progress KKT-0123 --percent 42 --note '[42%] 描画修正中。空データ時は未確認'
```

progress の ID、`--percent`、`--note` は必須です。percent は0〜100の整数、note は空白だけを除く1〜500文字。in_progress だけが対象で、進捗は状態を遷移させません。完了の100も report より前に記録します。

project wind の位置引数を省略すると現設定を読み、値を渡すと保存します。未設定は calm。設定には Active な登録済み非 system Actor が必要で boss 専用ではありません。spawn の上書きはこの保存値を変えません。breeze は現在の作業を一行、gout は問題・所感・現在の状態も促します。頻度は小50%又は完了時、中25%、大10%又は5%ごとの目安で、worker 自身が規模を判断します。

## resume／interrupt — 同じ会話を継続・停止

```sh
kk --actor worker resume KKT-0123
kk --actor worker resume KKT-0123 --prompt '直した指示: テストを先に直せ'
kk --actor worker resume KKT-0123 --prompt-file ./correction.md
kk --actor worker resume KKT-0123 --model fake-model-secondary
kk --actor operator interrupt KKT-0123
```

どちらも位置引数 ID が必須です。resume は rejected／interrupted の記録済み会話を同じ worker・CLI で継続します。保存された sandbox・作業場所を用い、任意 session／`--last`／`--sandbox` は受けません。再開用の報告・差し戻し参照ファイルを作り、その参照を渡します。

`--prompt` と `--prompt-file` は排他で、どちらも省略できます。指示文はそのまま `MewMew/Context/<ticket>/resume-<生成ID>.json` の `operator_instruction` に原文で残り、worker が読むプロンプト本文にも含まれます。空白だけの指示は引数エラーです。`--prompt-file` は UTF-8 として読み、ファイルは移動しません。読めないファイルは状態を何も変えずに明示的に失敗します。

`--model` は前回セッションの記録モデルではなく指定モデルで再開します。指定モデルはその actor の probe が返したモデルの一つでなければならず、外れると `resume_model_not_allowed` で何も起動せずに失敗します。適用できない輸送（モデルの変更手段を持たない ACP など）では `resume_model_unsupported` で明示的に失敗し、旧モデルのまま進むことはありません。

interrupt は別 CLI から待機中の管理 CLI へ停止を要求します。クラッシュ後の自動接続や、API 提供側での課金停止を保証する操作ではありません。応答と show を確認し、不確定なら次の復旧へ進みます。

## execution — 起動結果が不確定なとき

```sh
kk --actor operator execution reconcile
kk --actor operator execution show actual-intent-id
```

reconcile に固有引数はなく、旧 owner の消失を確認できる reserved を abandoned、その他の未確定 phase を uncertain にし、legacy_unowned を記録します。show は intent ID が必須です。自動 kill・再起動・TTL（時間経過）での解除はしません。生存不明ならここで止め、Maintenance と調べます。

不在を確認できた場合にだけ使う解決の構文は次のとおりです。

```text
kk --actor operator execution resolve <intent-id> --version <current-version> --kind <resolution-kind> --reason '<理由>' --evidence '<観測根拠>' --execution-absent
kk --actor operator execution resolve-legacy <attempt-id> --kind <resolution-kind> --reason '<理由>' --evidence '<観測根拠>' --execution-absent
```

- resolve の ID は intent、resolve-legacy の ID は旧試行 UUID です。`--version` は resolve に必須で、show の現在版を使います。版の照合失敗時は読直し、古い値で押し通しません。resolve-legacy に version オプションはありません。
- `--kind` は必須。未受理の要求は not_started（未起動の証拠あり）又は stopped_before_accept（停止・隔離と不在の証拠あり）、受理済み／legacy は result_unknown 又は completed_with_evidence を使います。都合のよい成功を推測しません。
- `--reason` と `--evidence` は必須です。何を見てどの要求／試行と結び付けたかを具体的に記します。
- `--execution-absent` は既定 false の値なしフラグですが、解決には不在の確認が必要です。worker・子孫・実行要求の不在を調べたという表明で、自動検査ではありません。
- `--exit-code` は省略なら null の整数、`--process-exit-observed-at` は省略なら null の日時です。completed_with_evidence では両方と終了をその試行へ結ぶ証拠が必要です。観測日時は実際の UTC を使います。result_unknown に成功値を埋めません。

result_unknown は結果を unknown にして interrupted とします。記録する終了時刻は解決時刻で、観測していないプロセス終了時刻ではありません。completed_with_evidence の正常終了でも in_progress のままで、報告・監査は省略できません。

## report／review — 報告登録と一次確認

```sh
kk --actor worker --json report KKT-0123 --file /work/results/report.md --claims /work/results/claims.json
kk --actor operator --json review KKT-0123 --model actual-model --session actual-session --reason '確認内容と未解決事項を具体的に記す'
```

report は ID と `--file` が必須です。file は読み取る報告本文で、MewMew へコピーします。`--claims` は JSON ファイルのパス、既定 null では空 claims です。claim の種類は file_exists／line_count／file_hash／set_equals／command_rerun。証拠パスは workspace 基準で用意し、command_rerun は許可リストなしに成功を期待しません。各型の入力は [プロトコル設計](../../docs/MeOwVERsE_MV5_プロトコル設計.md)と実検証に合わせます。空 claims は未検証部分がないという意味ではありません。

review は ID が必須で、最新 report の検証処理が完了している必要があります。`--model` は既定 human、`--session` は省略時に UUID を生成、`--reason` は既定 Stage 1 reviewed です。AI が確認した場合はその実モデルとセッションを明示し、何を照合したかを理由に残します。Stage1 Accept のみを記録し、最終判定の選択肢を与えるオプションはありません。

いずれも自動アーカイブの archive／archive_warning を読みます。警告があっても確定済み操作は巻き戻りません。再保全の手順は [Administrator の MewMew](../Administrator/004000_Administrator_信頼と証跡_MewMewと自動アーカイブ.md)へ渡します。Operator の通常手順では最終 verdict／accept を代行しません。

## actor register／actor probe／probe／actor list

```sh
kk --actor boss actor register worker --kind cli --cli codex --display-name '作業担当'
kk --actor boss --json probe worker
kk --actor operator --json actor list
```

actor register は位置引数 ID と `--kind` が必須です。通常 human／manual／cli／api を使い、system の登録・変更は通常経路では行いません。`--cli` は既定 null ですが cli/api に必須、他種別には指定できません。定義名は codex／open_code／claude_code／gemini／other／fake／open_ai_compatible。種別名があっても実行経路の対応を保証しません。

`--display-name` は省略なら ID です。登録は boss 専用で、cli/api は Disabled、human/manual は Active で作られます。Codex/OpenCode の実行名は codex/opencode に結び付けられます。endpoint、タグ、boss、並列数を指定する追加オプションはありません。

actor probe と probe は ID が必須で同じ処理です。boss が認証済み・error なしの結果を得ると Disabled を Active にできます。診断を返せれば終了コード0のため、is_authenticated と error の確認を省きません。actor list は固有引数なしで登録一覧を表示します。状態と has_authenticated_probe が見られ、モデル一覧を確認するには probe の snapshot を保管します。

## prompt／list／show／context — 指示と状態を読む

```sh
kk --actor operator --json prompt KKT-0123
kk --actor operator --json list --status in_progress --assignee worker
kk --actor operator --json show KKT-0123
kk --actor operator context
```

prompt は ID 必須、追加オプションなしです。Active な非 system Actor が指示書・関連報告・6文脈を組み立てます。通常出力はコードブロック、JSON は ticket_id／instruction_ref／context_stamp／text。提案を承認したり generated_prompts 行を保存したりしません。JSON アダプターの generate_prompt（承認済み proposal UUID が入力）と使い分けます。CLI に pull_context や generate_prompt というコマンドはありません。

list は位置引数なし。`--status`／`--assignee`／`--milestone` はいずれも既定 null で、指定した条件をすべて満たすものへ絞ります。status は in_progress 等の実状態名を使います。show は ID 必須で固有オプションなし。ticket、relations、sessions、reports と検証、verdicts、events、vcs_links、force_operations を返し、要約だけでは分からない経過を調べられます。

context は固有引数なしで ContextFiles を再生成します。00_purpose、10_status、20_decisions、30_open_items、40_next、50_memory の6文脈を読み、生成時刻だけでなく最終イベント ID／連番のスタンプを確認します。生成ファイルの保持世代を片付ける context gc は保全手順に従うため、ここでは通常操作に含めません。

## handoff／handoff-confirm／handoff-status — 次の担当へ渡す

```sh
kk --actor operator handoff KKT-0123 --output /work/handoff/KKT-0123-audit-01
kk --actor auditor handoff-confirm /work/handoff/KKT-0123-audit-01 --session actual-audit-session --summary '実際に読んだ内容を自分の言葉で要約する'
kk --actor auditor --json handoff-status /work/handoff/KKT-0123-audit-01 --session actual-audit-session
```

handoff の ID と `--output` は必須です。output は workspace 基準で絶対化される出力先で、未存在にします。実在する指示書・参照アーカイブをそろえます。

confirm/status の位置引数 directory と `--session` は必須です。confirm には `--summary` も必須。受領担当が読み、目的・原則・再開点を記します。status に summary はありません。確認はパッケージ・Actor・session に結び付きます。audit_ready が false なら no_handoff／not_confirmed／stale の理由を調べます。Operator が最終監査者の読了確認を代筆しません。

## snapshot／project outbox — 画面へ出す

```sh
kk snapshot --out /work/viewer/snapshot.json
kk snapshot --out /work/viewer/snapshot.json --full
kk --actor operator project outbox
```

snapshot の `--out` は必須の出力ファイルです。help には `--out-path` も表示されますが、本枝の入口は `--out` の存在を確認するため `--out` を使います。相対パスは cwd 基準です。既存で書込み可能な親を用意し、datastore と MewMew の外へ出します。Actor 指定は必須でなく、読み取り専用で format 2 を出力し、DB の移行・イベント追加は行いません。

`--full` は既定 false のフラグで、watermark が同じでも再生成します。通常は watermark が変わらなければ既存ファイルを維持します。現在の指示ファイルだけを編集した等でイベントが増えないときは、必要を判断して full を使います。成功が状態の更新を意味するコマンドではありません。

project outbox の位置引数 path は省略時に現在値を表示します。Active な登録済み非 system Actor が閲覧でき、設定・解除は人間 boss 専用です。boss が path を渡すと設定して初回出力を試み、off を渡すと解除して既存ファイルは残します。相対 path は workspace 基準です。設定しても親ディレクトリは自動作成しません。

設定後、イベント watermark を進めた成功 CLI が自動出力します。snapshot 自体は自分の out だけへ出し、outbox 更新の対象外です。出力失敗の警告は元操作の終了コードを変えません。次のイベントを増やす成功 CLI 又は同じ path の再設定で再試行し、読み取りだけの CLI に再出力を期待しません。Host のパネル変更だけではこのフックは動きません。

根拠: [Program.cs](../../src/Cli/Program.cs)、[WorkflowCommands](../../src/Cli/Application/WorkflowCommands.cs)、[SnapshotExporter](../../src/Cli/Infrastructure/SnapshotExporter.cs)、[運用手順](../../docs/operations.md)。本巻の報告にビルド・help 照合結果を記録しています。
