# TOWER-4-PHP 作業報告 (MCT-0024)

対象指示書: `docs/instructions/TOWER-4-PHP_instruction.md`
対象ブランチ: `ticket/MCT-0024`（**コミット・push・merge はしていない**）

---

## 1. 結論

| 項目 | 結果 |
|---|---|
| ギャップ監査 | **10 件のギャップ**を特定（修正前）。うち **9 件が実装の穴**、**1 件が物差し（フィクスチャ）の穴** |
| 実装 | `src/TowerPhp/` に追加・修正。**URL ルーティング**（貪欲解決・マイルストーンは末尾だけ）・**公開射影**・**認証された全量ビュー**・**認証プロバイダ境界**・**マウント表示**・**差し替え可能な描画層** |
| フィクスチャ | **新ファイル `tests/conformance/v1/front.golden.json`（22 件のケース）** を追加。既存 7 ファイルの**ケースとアサーションは 1 文字も変更していない**（`conformance_version` の値のみ 1.3.0 → 1.4.0） |
| フィクスチャ版 | **1.3.0 → 1.4.0（MINOR）**、manifest の sha256 を再計算済み |
| 適合ハーネス（PHP タワー・全新 DB） | **102/102 通過、0 失敗**（元の 80 + 新規 22） |
| フィクスチャ自己検査（`--self-test`） | **290/290 通過、0 失敗**（元の 240 + 新規 50） |
| ハーネス検証（`--verify-harness`） | **13 種すべての注入欠陥を検出**（既存 11 種 + 新規 2 種 `front` / `routing`）、参照タワーは全ケース通過 |
| 構文検査（`php -l`） | `src/TowerPhp` 配下 **全 74 ファイル**エラーなし（変更・追加した 29 ファイルも個別に検査） |
| セキュリティ条件の実演 | **具体性の各段階**（個別チケット／ラベル／マイルストーン／ドメイン／リポジトリ既定）と**同一対象の競合**で、未認証ビューに非公開品が出ないことを実演。認証ビューは全件を含む |
| C# タワー（`src/Tower/`）・kk（`src/KittenKitten/`） | **未変更**（`git status --porcelain src/Tower/ src/KittenKitten/` は空） |
| 仕様文書 2 種（`TOWER_spec.md` / `TOWER_domain_design.md`） | **未変更**（指示書で禁止） |
| `docs/tower/conformance.md` | **変更**（§7.5 節の決定 4 項目と改訂履歴の追記。指示書が §7 形式で記録することを求めたため） |

---

## 2. ギャップ監査（修正前）

指示書 1 項目の指定どおり、ルーティング・公開射影・認証の 3 系統を、基本仕様第9章・第5章とドメイン設計第3章・第5章に対して 1 項目ずつ突き合わせた。

### 2.1 監査の結果（一覧）

| # | ギャップ | 区分 | 根拠（仕様） | 実測（修正前） |
|---|---|---|---|---|
| **G1** | **フロントの URL ルーティングが存在しない。** `Route::parse()` は `/{name}.mewmew/api/v1/…` しか読めず、`/{name}.mewmew`（リポジトリのトップ）・`/{name}.mewmew/{domain}`・`/{name}.mewmew/{domain}/{milestone}` に対応が全く無かった。ドメインテリーの**貪欲解決**（spec 9.2 規則1、ドメイン設計 3.2）と**マイルストーンが末尾だけ**という規則（ドメイン設計 3.2 規則4）が、実装のどこにもなかった。 | 実装の穴 | 基本仕様第9章 9.2／ドメイン設計第3章 3.1・3.2 | `GET /cscp.mewmew` → **404 not_found**（API のルートとして解釈されて 404） |
| **G2** | **公開射影（射影サービス）そのものが存在しない。** `VisibilityEvaluator`（評価器）は存在し `/api/v1/visibility` プローブから呼ばれていたが、**未認証のフロントが読むものを一つも作っていなかった**。仕様 9.1 のいう「読み取り面」とフロントが別物だった。 | 実装の穴 | 基本仕様第9章 9.1 | `GET /cscp.mewmew` → **404**。射影を返す面が存在しない。 |
| **G3** | **認証された全量ビューが存在しない。** `AuthenticationService` は actor トークン（機械の資格）のみ。**人間フロントの資格**は 1 つも無く、認証されたユーザが見る全量面も無かった。 | 実装の穴 | 基本仕様第9章 9.1／第5章 5.1・5.5 | フロントに認証の経路が存在しない |
| **G4** | **認証プロバイダ境界が存在しない。** 仕様 5.5 は「フロントのユーザー認証は差し替え可能な認証プロバイダ境界にする。最初はローカルアカウント。企業導入時は OIDC／SAML／LDAP へ委譲し、**タワーはパスワードを持たない**」と決めるが、境界（インタフェース）が無く、**将来 IdP に差し替える口が開いていなかった**。 | 実装の穴 | 基本仕様第5章 5.5／第13章 項目13 | `grep -rn "provider" src/TowerPhp` → 該当なし |
| **G5** | **可視性ルールの設定権限が検査されていない。** `PushService` は `visibility-rule` エントリを**誰でも**受け入れていた。仕様 4.2 の権限表は「公開の印付け」「可視性ルールの設定」を **boss／トップ監査のみ**と決めるが、**この検査がどこにも無かった**。 | 実装の穴 | 基本仕様第4章 4.2／第9章 9.3 | `token-full`（actor `actor:worker:mc`）で `visibility-rule` を push → **accepted**（拒否されるべき） |
| **G6** | **マウントの表示が無い。** 委譲済みドメインの `DomainNode::isMounted()` と `authorityRepository` は既にあるが、**フロントが見せる形に変換する場所が無い**。委譲先への参照だけを示す形も無い。 | 実装の穴 | ドメイン設計第3章 3.4／第7章 7.4（指示書 Scope 4） | フロント自体が無いので確認の手段も無い |
| **G7** | **描画層が無い。** 応答はすべて JSON で、**差し替え可能な描画層**の境界が無い。指示書 Scope 5 は「薄い・差し替え可能な描画層に置き、視覚設計は未決」と求める。 | 実装の穴 | 指示書 Scope 5／基本仕様第9章 9.5 | `HttpResponse` の body は array 固定 |
| **G8** | **フロントと API の経路の分離が無い。** `HttpKernel` は全て `TowerController` に流しており、**フロントの経路を識別する仕組み**が無かった。 | 実装の穴 | 基本仕様第9章 9.2 | フロントの URL が API として解釈される |
| **G9** | **物差しにルーティング・射影・認証のケースが無い。** v1.3.0 のフィクスチャは Push/Pull/Queue/Dequeue/Lease と規則ケースのみで、**フロントの何一つも固定していない**。 | 物差しの穴 | 基本仕様第9章／指示書 Conformance | 該当ケースなし |
| **G10** | **権限表の細部が仕様で未決だが、実装で勝手に決めていないかを確認する必要がある。** 仕様 13 項目6 は「ロールごとの遷移可否」を未決とする。可視性ルールのみ**仕様 4.2 が明示的に決めている**ので、そこだけ実装して他は触らない。 | 実装の穴 | 基本仕様第4章 4.2／第13章 項目6 | — |

### 2.2 監査で「穴ではない」と判断した箇所（参考）

- **`VisibilityEvaluator` の評価順序と private 優先** — 既に仕様どおり（`ORDER` = ticket > label > milestone > domain、同一段階の private 優先、既定は private、祖先ドメインからの継承）。**そのまま使わせた**。公開射影の切り出しはこの評価器の上に乗せる形にした。
- **ドメインテリーの `DomainTree` と `DomainNode`** — 既に slug・parent・state・authority を持ち、名前衝突の検査も `PushService` にある。**作り直さず再利用した**。
- **`PushService` の検査順序** — 仕様 3.3／ドメイン設計 4.2 の順序（冪等 → sha256 → スコープ → 正本 → 状態遷移）に**手を触れていない**。追加した権限の検査は**形状の検査の後・冪等性の検査の前**に置いてある。
- **機械 plane の認証** — `AuthenticationService`（actor トークン）は仕様 5.2 のどおり（SHA-256 ハッシュのみ保持・90 日期限）。**触っていない**。
- **`Rule` の `visibility_rules` テーブル** — 既に `ordinal` 順に保存され、`visibilityRules()` で読み出せる。**そのまま利用した**。

---

## 3. 実装（Scope 項目ごとの）

### 3.1 Scope 1 — URL ルーティング

**追加したファイル**

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/FrontRoute.php` | URL の**形**を読む。`/{name}.mewmew/…` のリポジトリ名と、その下のセグメント列を返す。**規則を持たない**（どのセグメントが何を意味するかは↓の解決器が判断する）。 |
| `src/TowerPhp/Domain/Front/FrontResolver.php` | **貪欲解決アルゴリズム**（ドメイン設計 3.2）。現在ノード＝ルートから、セグメントが**子ドメインの slug**なら降りる／一致せず**最後のセグメント**で**マイルストーンの slug**ならマイルストーンとして解決／どちらでもなければ null（＝404）。**マイルストーンの後にセグメントが続くパスは 404**。 |
| `src/TowerPhp/Domain/Front/FrontTarget.php` | 解決の結果（リポジトリ／ドメイン／マイルストーンの 3 種）。domain_id・slug path・マイルストーン slug を持つ。 |

**`HttpKernel` の変更**（`src/TowerPhp/Infrastructure/Http/HttpKernel.php`）

`/{name}.mewmew/api/…` はプロトコル（`TowerController`）へ、**それ以外の `/{name}.mewmew/…` はフロント**（`FrontController`）へ分離した。応答の content type は controller が決めた（フロントは HTML か JSON のどちらかを **query で選ぶ**）。

**名前衝突について（指示書 Scope 1 の指示）**

「子ドメインの slug とマイルストーンの slug が同じものは登録時の衝突（レジストリの規則が既に防ぐ）であるから、経路はこの通りでよい」という指示に従い、**既存の登録時検査（`PushService::nameConflict()` と `NameRules`）をそのまま使った**。**新しい検査は足していない**。解決側ではマイルストーンの分岐は**子ドメイン優先**（貪欲）であり、衝突しない限り結果は一意になる（ドメイン設計 3.2 の「曖昧さが生じないことの根拠」）。

**実測（貪欲解決と末尾規則）**

```
GET /front.mewmew                       → 200  target: repository path=
GET /front.mewmew/emulator               → 200  target: domain      path=emulator
GET /front.mewmew/emulator/sound         → 200  target: domain      path=emulator/sound   ← 貪欲（emulator の子ドメイン）
GET /front.mewmew/emulator/m6            → 200  target: milestone   path=emulator/m6      ← 末尾のマイルストーン
GET /front.mewmew/emulator/sound/m18     → 200  target: milestone   path=emulator/sound/m18
GET /front.mewmew/emulator/nosuchthing   → 404  {"code":"not_found"}
GET /front.mewmew/emulator/m6/anything   → 404  {"code":"not_found"}   ← マイルストーンは末尾だけ
```

### 3.2 Scope 2 — 公開射影（未認証）

**追加したファイル**

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Application/Front/ProjectionService.php` | **射影の構築**。公開射影と全量ビューを**同じコード**で作り、違うのは**可視性で切る一点**だけ。 |
| `src/TowerPhp/Domain/Front/Projection.php` | 射影（節点・マイルストーン・項目）。 |
| `src/TowerPhp/Domain/Front/ProjectionNode.php` | ドメンノードの表示形。**マウントの参照**（`mount_repository`）を持つ。 |
| `src/TowerPhp/Domain/Front/ProjectionMilestone.php` | マイルストーンの表示形。 |
| `src/TowerPhp/Domain/Front/ProjectionItem.php` | 作業項目の表示形。 |

**セキュリティ上の要点（ハード条件）**

1. **生エントリもペイロードも返さない。** 射影の項目は `id`・`kind`・`title`・`ticket_id`・`domain_id`・`domain_path`・`milestone`・`created_at`・`watermark`・`state`・`labels` だけで、**ペイロードは含まない**。仕様 9.1 の「射影と全量は同じタワーの読み取り面から作り、リポジトリの生エントリを未認証側へ出す経路は作らない」に従った。
2. **公開射影と全量ビューは同じ `ProjectionService::project()`** で"`

```php
$complete = $user !== null;
$projection = $this->projection->project($repository, $target, $complete);
```

**である**。_cut は 1 箇所だけであり、**片方の道に穴があっても他方に漏れる経路は無い**。
3. **既定は非公開。** `VisibilityEvaluator` の既定は private（既存実装のまま）。規則が 1 つも無いものは出ない。
4. **評価順序** — `VisibilityEvaluator::ORDER` = ticket > label > milestone > domain、同一段階で **private が勝つ**（既存実装のまま）。規則は `visibility_rules` テーブルから ordinal 順に読み出して評価する。
5. **継承** — ドメインノードに規則が無いときは**最も近い祖先のドメイン規則**が効く（既存実装のまま。ドメイン設計 5 の「親から継承は評価順そのもの」）。

**拡張した読み取り面**（`ILedgerRepository` と `SqliteLedgerRepository`）

射影の構築には「どのチケットがどのドメインに属し、どのマイルストーンとラベルを持ち、現在の状態が何か」が要るため、読み取りの操作を 5 つ足した（**書き込みの操作は足していない**）。

| 追加した操作 | 用途 |
|---|---|
| `milestones()` | マイルストーンのエントリ（ドメイン帰属と表示名） |
| `milestoneOf($domainId, $slug)` | 経路解决用 |
| `domainOfMilestone($id)` | マイルストーンのドメイン帰属 |
| `tickets()` | チケットのエントリ |
| `stateOfTicket($id)` / `milestoneOfTicket($id)` / `labelsOfTicket($id)` | チケットの状態・マイルストーン・ラベル（**最新の遷移が勝つ**） |

### 3.3 Scope 3 — 認証された全量ビューと認証プロバイダ境界

**追加したファイル**

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Domain/Front/FrontAuthProvider.php` | **認証プロバイダ境界**（インタフェース）。`authenticate(?string): ?FrontUser` と `name(): string` を持つだけ。 |
| `src/TowerPhp/Domain/Front/FrontUser.php` | 人間の身元（user_id・表示名・ロール・担当ドメイン）。`maySetVisibility()` を持つ。 |
| `src/TowerPhp/Application/Front/FrontAuthenticationService.php` | 境界を**呼ぶ**側。資格を素通しでプロバイダに渡し、**解決された身分**を受け取るだけ。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php` | **最初の実装**（ローカルアカウント）。セッション token を解決する。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccountStore.php` | アカウントとセッションの保存。**パスワードもトークンも平文では持���ない**（ハッシュのみ）。 |
| `src/TowerPhp/Infrastructure/Front/LocalAccount.php` | アカウントの値オブジェクト。定数時間比較（`hash_equals`）。 |
| `src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php` | 適合実行用のシード（boss / viewer のアカウントと、boss のセッション token）。 |
| `src/TowerPhp/Domain/Auth/ActorRole.php` | actor 身分の**ロール**を読む（`actor:{role}:{name}` の 2 番目）。**boss／トップ監査だけが可視性を設定できる**の判定に使う。 |

**IdP 委譲はここに挿さる（指示書 Scope 3 の要求）**

```
FrontController
  └─ FrontAuthenticationService ── FrontAuthProvider  ★ 境界（インタフェース）
                                          ├─ LocalAccountProvider   （実装 1: 現況）
                                          ├─ OidcProvider            （実装 2: 企業導入時。OIDC / SAML）
                                          └─ LdapProvider            （実装 3: オンプレ AD）
```

- **境界は `FrontAuthProvider` の 1 個所だけ**。`FrontController` と `FrontAuthenticationService` は**実装の型を知らない**（`LocalAccountProvider` の型判定は `sign-in` の 1 箇所だけで、境界の外側にある）。
- **タワーはパスワードを持たない。** ローカルアカウントでも**ハッシュのみ**保持し、`LocalAccountProvider` の外にはパスワード在做がない。OIDC／SAML／LDAP のプロバイダに差し替えた場合、**アカウントとセッションはそのプロバイダの側のもの**になり、タワーには何も残らない。
- **AD グループ → ロール／スコープの写像**（仕様 5.5 の本題）は、`FrontUser` の `role` と `domainIds` に**写像済み**の形で渡される前提にした。写像規則は仕様 13 項目12 のとおり未決なので、**規則そのものは実装していない**（Provider の中で行う）。
- **機械 plane と人間 plane の分離**（仕様 5.1・5.5）。actor トークンは `actor_tokens` テーブルの別名前空間、フロントのセッション token は `front_sessions` テーブルの別名前空間。**同じ `Authorization: Bearer` ヘッダに載る**ので、どちらの名前空間に入るかで身分が分かれる。**トークンを相互に受理しない**。

**`sign-in`**

`POST /{name}.mewmew/sign-in`（要求 `{"user_name","password"}` → 応答 `{"token","provider"}`）。**パスワードを扱のはこの操作だけ**で、**扱わない**（保持しない）。パスワードが違えば 401。

### 3.4 Scope 3 の続き — 可視性ルールの権限（Gap G5 の修正）

`PushService::inspect()` に**権限の検査**を足した。

- 対象は `visibility-rule` エントリ**だけ**（他の kind は今まで通り）。
- 検査は**形状の検査の後**（形が崩れたエントリは `invalid_entry` として報告する方が先）和、**冪等性の検査の前**。
- 判定は `ActorRole::maySetVisibility($caller->actorId)`（`actor:boss` と `actor:auditor:*` の上位が対象）。
- 拒否は**エントリ単位**、理由コードは **`permission_denied`**（`RejectionReason::PERMISSION_DENIED` を新設）。

**検査順序は仕様 3.3 の順序を変えていない**（冪等 → sha256 → スコープ → 正本 → 状態遷移）。

**実測**

```
POST /front.mewmew/api/v1/push   Authorization: Bearer token-full       (actor:worker:mc)
  → {"id":"...3020","status":"rejected","reason":"permission_denied","detail":"Only the boss and the top audit may set the visibility."}

POST /front.mewmew/api/v1/push   Authorization: Bearer token-boss       (actor:boss)
  → {"id":"...3020","status":"accepted","watermark":20}
```

### 3.5 Scope 4 — マウントの表示

`ProjectionNode` が `mount_repository` を持つ。委譲済みノード（`DomainNode::isMounted()`）は**移転先リポジトリの参照だけ**を持ち、**マウントを辿らない**（統合ビューは TOWER-M2 の範囲外）。

**移転先への参照は `authorityRepository`** を使う。委譲では**正本（書き込み権）が移転先へ移り**、元リポジトリにはマウント参照が残る（ドメイン設計 7.1・第11章 11.2）。公開範囲の決定権も正本と一緒に移る（ドメイン設計 5）ので、**表示すべき移転先は権限の値そのものである**。

**実測**

```
GET /front.mewmew   Authorization: Bearer front-session-boss
  → domains: [ ('', None), ('emulator', None), ('sound', None),
               ('split-sound', 'sound.mewmew'), ('frozen', None) ]
  → HTML: <li data-path="split-sound">Sound (split repository)
           <span class="state">mounted</span>
           <span class="mount">delegated to sound.mewmew</span></li>
```

### 3.6 Scope 5 — 差し替え可能な描画層（暫定）

| ファイル | 責務 |
|---|---|
| `src/TowerPhp/Presentation/Front/FrontRenderer.php` | 描画の**境界**（インタフェース）。`render(array $projection, string $title): string` と `name(): string`。 |
| `src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php` | **現況の実装**。素の HTML。**スタイルを持たない**（`(X-Tower-Front-Renderer: plain-html)` と応答に記録される）。 |
| `src/TowerPhp/Presentation/Front/FrontController.php` | フロントの入口。 |

- 描画層は**規則を持たない**。何を出すかは**射影が決めている**ので、別のデザインでも**同じ内容を別の見せ方**で出せる。
- **Nest 入れ替え**は `TowerBootstrap::frontRenderer()` の 1 箇所。指示書 Scope 5 の「視覚設計は未決（boss が新規か既存のプログレスビューアーの拡張かを選んでいる）」に対する**受け皿**。
- **CSS・レイアウトの決定はしていない**。`<section>` と `<ul>` だけの素の HTML。

### 3.7 指示書 Scope 5 のデザインノート（CSCP テナントの表示要件）

**CSCP テナントのフロントは、チケット件数や進捗率の数字ではなく「機能ごとの進捗の物語」（どの機能がどこまで来たか、マイルストンの塊ごとの動き）を伝える表示が要件である**（基本仕様第9章 9.5）。

- 本チケットでは**その表示は作らない**（視覚設計が未決）。
- ただし**射影は物語を語るのに足る情報を持つ**：マイルストーン（塊）と、その下のチケットの状態とラベル。
- `PlainHtmlRenderer` のソース-code docblock にこの要件を**デザインノートとして明記**した（「The requirement of the CSCP tenant is recorded as a design note here」）。**実装ではなくノート**として残した。理由は、、visual design の決定は boss の手にあり、本チケットは**その判断の材料を用意するところ**までである。

---

## 4. 認証プロバイダ境界の設計（指示書 Scope 3 の明示要求）

### 4.1 インタフェース

```php
namespace MeOwVERsE\TowerPhp\Domain\Front;

interface FrontAuthProvider
{
    /** 資格から人間の身元を返す。解決できなければ null。 */
    public function authenticate(?string $credential): ?FrontUser;

    /** プロバイダの名前（応答の X-Tower-Front-Provider に記録される）。 */
    public function name(): string;

    /**
     * ユーザ名とパスワードからセッションを開く。プロバイダが IdP へ委譲している場合は
     * リダイレクトを返す。失敗（ユーザ名やパスワードが違う）は null。
     */
    public function signIn(string $userName, string $password): ?FrontSignIn;
}
```

`FrontSignIn` は**セッションの token**か**IdP へのリダイレクト先**のどちらかを持つ（**パスワードは持たない**）。

`FrontUser` は `userId` / `displayName` / `role` / `domainIds` / `attributes` を持つ。`role` は仕様 4.2 が名指しするロール（`boss`, `top-auditor`, `auditor`, `operator`, `worker`, `viewer`）で、**AD グループからこのロールと `domainIds` へ写像する**のはプロバイダの責任になる（写像規則は仕様 13 項目12 で未決）。

### 4.2 IdP 委譲はここに挿さる

| 段階 | 実装 | タワーが持つもの |
|---|---|---|
| 現況 | `LocalAccountProvider` | アカウント（**ハッシュのみ**）とセッション（**ハッシュのみ**） |
| 企業導入（OIDC / SAML） | `OidcProvider` を追加して `TowerBootstrap::frontAuthProvider()` で差し替え | **何も無い**（アカウントもセッションも IdP 側） |
| オンプレ（LDAP） | `LdapProvider` を追加して同様に差し替え | **何も無い** |

**差し替えの手で触るのは 1 箇所だけ**である。

`TowerBootstrap::frontAuthProvider()` — プロバイダの生成（**インスタンスを 1 個作る**）。

**境界の外側（`FrontController`・`FrontAuthenticationService`）はプロバイダの実装の型を一切知らない。** sign-in も境界のメソッド越しに呼ぶので、**IdP プロバイダは `signIn()` でリダイレクトを返す**だけで済む（`FrontSignIn::hasRedirect()`）。**502/501 のような実装別の分岐は必要ない**。

**既定の挙動**：`LocalAccountProvider` の `signIn()` は**セッショントークンを発行する**。IdP プロバイダでは `authenticate()` が**外部のセッション**（IdP の cookie など）を**そのまま**解決し、タワーは**何も保存しない**。どちらでも**タワーはパスワードを持たない**。

### 4.3 機械 plane との分離

| | 機械 plane | 人間 plane |
|---|---|---|
| 資格 | actor トークン（256 bit 不透明・SHA-256 ハッシュのみ保持・90 日） | セッションの token（SHA-256 ハッシュのみ保持） |
| 保存 | `actor_tokens` テーブル | `front_sessions` テーブル |
| 主体 | ノード（actor + 機械/クラウド） | 人間ユーザ |
| 役割 | 同期・作業 | 閲覧 |
| 相互受理 | **しない** | **しない** |

同じ `Authorization: Bearer` ヘッダに載るが、**どちらの名前空間に入るかで身分が分かれる**。actor トークンをフロントに提示しても**公開射影**しか見えない（別名前空間なので解決できない）。

---

## 5. 新たなフィクスチャケースと決定項目

### 5.1 新ファイル `tests/conformance/v1/front.golden.json`（22 件）

リポジトリは **`front.mewmew`**（他とは別台帳）。`setup` がドメインテリー（root / `emulator` / `emulator.sound` / `split-sound`（委譲済み）/ `frozen`）、マイルストーン（`m6`（emulator）・`m18`（sound）・`m19`（規則なし））、チケット 6 件、可視性ルール 6 件を push する（**boss のトークンで**、可视性の設定は boss だけができるため）。

**ルーティング（8 件）**

| ケース | 固定すること |
|---|---|
| `front.routing.repository_top` | `/{name}.mewmew` はリポジトリのトップ |
| `front.routing.domain` | 1 段下去るとドメイン |
| `front.routing.greedy_domain_resolution` | **貪欲解決**：`/emulator/sound` は sound ドメイン（emulator の子）であって milestone ではない |
| `front.routing.milestone_is_the_final_segment` | マイルストーンは**末尾**で解決する |
| `front.routing.milestone_of_a_subdomain` | サブドメインのマイルストーンも末尾で解決する |
| `front.routing.unknown_segment_is_not_found` | 未知のセグメントは 404 |
| `front.routing.milestone_is_not_a_parent` | **マイルストーンの下にドメインはぶら下がらない**（`/emulator/m6/anything` は 404） |
| `front.routing.api_is_not_a_domain` | `api` は予約語でドメインではない（API が答え、資格が無ければ 401） |

**公開射影（9 件）— セキュリティ条件の物差し**

| ケース | 固定すること |
|---|---|
| `front.projection.default_is_private` | **既定は非公開**（規則の無い FRONT-0005 は出ない） |
| `front.projection.ticket_level_publishes` | 個別チケットの規則は公開する（FRONT-0001） |
| `front.projection.label_level_publishes` | ラベルの規則は公開する（FRONT-0002） |
| `front.projection.milestone_level_publishes` | マイルストーンの規則は公開する（FRONT-0003） |
| `front.projection.domain_level_publishes` | ドメインの規則は公開する（FRONT-0004） |
| `front.projection.conflict_resolves_to_private` | **同一対象・同一段階の競合は private が勝つ**（FRONT-0006） |
| `front.projection.domain_view_holds_the_tree` | ドメインビューの木（公開される節点だけ） |
| `front.projection.repository_view_holds_the_published_tree` | リポジトリビューの木 |
| `front.projection.milestone_view_holds_the_milestone` | マイルストーンビューのマイルストーンと項目 |

**マウント（1 件）** — `front.mount.shows_the_reference_only`：委譲済みドメインは**移転先への参照だけ**を示す。

**認証（4 件）** — `front.authentication.full_view` / `full_view_of_a_domain` / `anonymous_is_the_public_view` / `an_unknown_credential_is_the_public_view`。

### 5.2 追加したアサーション演算子（4 つ）

`array_contains_ticket` / `array_excludes_ticket`（射影の項目の配列の**チケット**の成否）、`array_contains_slug` / `array_excludes_slug`（射影のノード／マイルストーンの配列の **slug** の成否）。既��の `array_contains_entry` は `id` で測るので**射影の項目を測れなかった**。

### 5.3 決定項目（`docs/tower/conformance.md` §7.5、4 項目）

| ID | 決めること | なぜ形が必要だったか |
|---|---|---|
| `tower-front-projection-endpoint-v1` | 射影の入口 `GET /{repository}.mewmew/{path}`。**応答の形式は query で選ぶ**（`format=json` で JSON、無指定で HTML） | 仕様 9.2 は入口の形を決めたが、応答が JSON か HTML かを**決めていなかった**。フロントはブラウザの文書と機械の射影の両方を提供する必要があり、**どちらを返すかは要求で選ばせる**形にした |
| `tower-front-sign-in-endpoint-v1` | sign-in の入口 `POST /{repository}.mewmew/sign-in`、要求 `{user_name,password}`、応答 `{token,provider}` | 仕様 5.5 は「差し替え可能な認証プロバイダ境界」を求めたが、入口のパスと要求の形を決めていなかった |
| `tower-front-credential-v1` | フロントの資格は**プロバイダのセッション token**で、**authorization ヘッダ**で運ぶ。**解決できない資格は公開射影**（全量にはしない） | 仕様 9.1 は全量ビューを決めるが、「認証した利用者」の資格が actor トークンと**区別される**ことを明示していない。仕様 5.1・5.5 の「2 つの身分平面を混ぜない」を実装するための**最小の形**として固定した |
| `tower-visibility-permission-v1` | **boss／トップ監査だけが可視性を設定できる**。他の actor の `visibility-rule` は理由 **`permission_denied`** で**エントリ単位に却下** | 仕様 4.2 の権限表は決めているが、**機械可読な形（理由コードと単位）**にしていない。他の検査と同じ**エントリ単位**の却下であることを Together に固定した |

**規則そのものは決めていない**（上の表は形だけを決める）。**既存の 7 ファイル**（entries.canonical / push / pull / queue / dequeue / lease / rules.cases）の**ケースとアサーションは 1 文字も変えていない**（`conformance_version` の値のみ 1.3.0 → 1.4.0）。

### 5.4 版を上げる根拠

`docs/tower/conformance.md` 5.2 の表より、**「ケースの追加。既存のケースの意味が変わらない」→ PATCH**。ただし**新しいアサーション演算子を 4 つ追加した**（「プローブの形式が変わる」に相当する要素がある）ため、1.3.0 と同じ扱いで **MINOR → 1.4.0** に上げた（TOWER-3 が同じ理由で MINOR を上げた前例がある）。

### 5.5 参照タワー（StubTower）の合わせ

`--verify-harness` を緑に保つため、参照タワーに**フロントの意味論**を実装した（ルーティングの解決、公開射影の切り分け、マウントの参照、フロントの資格）。

- **既存の欠陥注入 11 種**はそのまま**検出される**（既存ケースの意味を変えていないため）。
- **新しい欠陥 2 種**を追加した：
  - `front` — **公開射影に全部を出す**（可視性を無視するタワー）。→ セキュリティ条件のケースが**必ず落ちる**ことを証明する。
  - `routing` — **マイルストーンの下にドメインをぶら下がらせる**（末尾規則を破るタワー）。→ ルーティングのケースが必ず落ちることを証明する。

---

## 6. セキュリティ条件の実演（指示書 Completion 3）

### 6.1 状態（シードの全 6 チケット）

```
FRONT-0001  domain=emulator      milestone=m6   labels=[feature-a]  → 個別チケットの規則で公開
FRONT-0002  domain=emulator      milestone=m6   labels=[feature-b]  → ラベルの規則で公開
FRONT-0003  domain=emulator      milestone=m6   labels=[feature-c]  → マイルストーンの規則で公開
FRONT-0004  domain=emulator/sound milestone=m18 labels=[feature-d]  → ドメインの規則で公開
FRONT-0005  domain=emulator      milestone=m19  labels=[feature-e]  → 規則が 1 つも無い（既定が private）
FRONT-0006  domain=emulator      milestone=m6   labels=[feature-f]  → 同一対象・同一段階の競合（private が勝つ）
```

### 6.2 未認証の要求（具体性の各段階）

**要求**：`GET /front.mewmew?format=json`（**資格なし**）

```
complete=False
tickets in the public view: ['FRONT-0001', 'FRONT-0002', 'FRONT-0003', 'FRONT-0004']
```

| 段階 | 検証 | 結果 |
|---|---|---|
| 個別チケット | FRONT-0001 が**出る** | ✅ present=True（規則がある） |
| ラベル | FRONT-0002 が**出る** | ✅ present=True（規則がある） |
| マイルストーン | FRONT-0003 が**出る** | ✅ present=True（規則がある） |
| ドメイン | FRONT-0004 が**出る** | ✅ present=True（規則がある） |
| **リポジトリ既定** | FRONT-0005 が**出ない** | ✅ **present=False** |
| **同一対象の競合** | FRONT-0006 が**出ない** | ✅ **present=False** |

**加えて**：`raw payload leaked? False` — **生ペイロードは出ない**（仕様 9.1 の「生エントリを未認証側へ出す経路は作らない」）。

### 6.3 認証済みの要求（全量ビュー）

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
```

FRONT-0005・FRONT-0006 が**出ている**（未認証では出ないもの）。

**実際の sign-in を通した(full view)**

```
POST /front.mewmew/sign-in   {"user_name":"boss","password":"tower-boss"}
  → {"token":"3604336a78bd12f7…","provider":"local"}
GET /front.mewmew?format=json   Authorization: Bearer <その token>
  → complete: True   tickets: [FRONT-0001..FRONT-0006]

POST /front.mewmew/sign-in   {"user_name":"boss","password":"wrong"}
  → HTTP 401
```

### 6.4 解決できない資格は安全側

```
GET /front.mewmew?format=json   Authorization: Bearer no-such-session
  → complete=False   （公開ビュー）
```

### 6.5 可視性の設定は boss だけ

```
POST /front.mewmew/api/v1/push   Authorization: Bearer token-full    (actor:worker:mc)
  → {"status":"rejected","reason":"permission_denied"}
POST /front.mewmew/api/v1/push   Authorization: Bearer token-boss    (actor:boss)
  → {"status":"accepted"}
```

---

## 7. 最終結果（正確なコマンド）

すべて**リポジトリのルート**から実行した。**dotnet** には指示書どおり
`NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US`
を設定した。

### 7.1 構文検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
for f in $(find src/TowerPhp -name "*.php"); do php -l "$f"; done
```

**結果**: `src/TowerPhp` 配下 **74 ファイルすべて `No syntax errors detected`**（追加 20・変更 9 の合計 29 ファイルも個別に検査済み）。

### 7.2 PHP タワー（**全新 DB**）と適合ハーネス

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
rm -f /tmp/tower-verify.sqlite && \
TOWER_DATABASE_PATH=/tmp/tower-verify.sqlite TOWER_SEED=1 \
  php -S 127.0.0.1:8090 src/TowerPhp/public/router.php &

cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- \
  --base-url http://127.0.0.1:8090 --token "token-full" \
  --scope-token emulator="token-emulator" --scope-token sound="token-sound" \
  --scope-token external="token-external" --scope-token frozen="token-frozen" \
  --scope-token boss="token-boss" --scope-token auditor="token-auditor" \
  --report artifacts/conformance-php.json --verbose
```

**結果**:

```
conformance: 102/102 passed, 0 failed (target http://127.0.0.1:8090)
```

（元の **80** ＋ 新規 **22** ＝ **102**。**報告 JSON**: `artifacts/conformance-php.json`）

### 7.3 フィクスチャの自己検査

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
dotnet run --project tests/conformance/ConformanceHarness -- --self-test
```

**結果**:

```
conformance: 290/290 passed, 0 failed (target self-test)
```

### 7.4 ハーネス自体の検証

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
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

### 7.5 最終集計

| 指標 | 修正前 | 修正後 |
|---|---|---|
| 適合ハーネス（PHP タワー・全新 DB） | 80/80 | **102/102** |
| フィクスチャ自己検査 | 240/240 | **290/290** |
| 注入欠陥の検出 | 11 種 | **13 種** |
| フィクスチャセット版 | 1.3.0 | **1.4.0** |
| フィクスチャファイル数 | 7 | **8**（`front.golden.json` を追加） |
| `src/TowerPhp` の PHP ファイル数 | 54 | **74** |

### 7.6 触らなかったもの

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
git status --porcelain src/Tower/ src/KittenKitten/
```

**結果**: **空**（C# タワーと kk は未変更）。

```sh
cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && \
git status --porcelain docs/tower/TOWER_spec.md docs/tower/TOWER_domain_design.md
```

**結果**: **空**（仕様文書 2 種は未変更）。

---

## 8. 変更ファイルの一覧

### 8.1 新規（PHP、20 ファイル）

```
src/TowerPhp/Domain/Front/FrontTarget.php
src/TowerPhp/Domain/Front/FrontResolver.php
src/TowerPhp/Domain/Front/FrontUser.php
src/TowerPhp/Domain/Front/FrontAuthProvider.php
src/TowerPhp/Domain/Front/FrontSignIn.php
src/TowerPhp/Domain/Front/Projection.php
src/TowerPhp/Domain/Front/ProjectionNode.php
src/TowerPhp/Domain/Front/ProjectionMilestone.php
src/TowerPhp/Domain/Front/ProjectionItem.php
src/TowerPhp/Application/Front/ProjectionService.php
src/TowerPhp/Application/Front/FrontAuthenticationService.php
src/TowerPhp/Infrastructure/Front/LocalAccount.php
src/TowerPhp/Infrastructure/Front/LocalAccountStore.php
src/TowerPhp/Infrastructure/Front/LocalAccountProvider.php
src/TowerPhp/Domain/Auth/ActorRole.php
src/TowerPhp/Presentation/FrontRoute.php
src/TowerPhp/Presentation/Front/FrontController.php
src/TowerPhp/Presentation/Front/FrontRenderer.php
src/TowerPhp/Presentation/Front/PlainHtmlRenderer.php
src/TowerPhp/Bootstrap/Seed/FrontSeedPlan.php
```

### 8.2 変更（PHP、9 ファイル）

```
src/TowerPhp/Application/Push/PushService.php          可視性ルールの権限検査を追加
src/TowerPhp/Bootstrap/Seed/SeedPlan.php               boss / auditor のノードを追加
src/TowerPhp/Bootstrap/TowerBootstrap.php               フロントの配線・プロバイダ・描画器
src/TowerPhp/Domain/Entries/RejectionReason.php        permission_denied を追加
src/TowerPhp/Domain/Repositories/ILedgerRepository.php  射影のための読み取り操作を追加
src/TowerPhp/Infrastructure/Http/HttpKernel.php        フロントと API の経路の分離
src/TowerPhp/Infrastructure/Persistence/SqliteLedgerRepository.php  読み取り操作の実装
src/TowerPhp/Infrastructure/Persistence/TowerDatabase.php  front_accounts / front_sessions の表
src/TowerPhp/public/index.php                          フロントのシード
```

### 8.3 変更（適合ハーネス、5 ファイル）

```
tests/conformance/ConformanceHarness/Application/AssertionEvaluator.cs      演算子 4 つ
tests/conformance/ConformanceHarness/Application/FixtureConsistencyChecker.cs  演算子の登録
tests/conformance/ConformanceHarness/Domain/Fixtures.cs                    front.golden.json を追加
tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs           フロントの意味論・欠陥 2 つ
tests/conformance/ConformanceHarness/Presentation/Program.cs               boss / auditor のスコープ・欠陥 2 つ
```

### 8.4 変更（フィクスチャとドキュメント）

```
tests/conformance/v1/front.golden.json        （新規・22 ケース）
tests/conformance/v1/manifest.json            版の更新と digest の再計算
tests/conformance/v1/{entries.canonical,push,pull,queue,dequeue,lease,rules.cases}.json
                                               conformance_version のみ 1.3.0 → 1.4.0
tests/conformance/README.md                    新しいファイルの記載
docs/tower/conformance.md                       §7.5 節と改訂履歴
tools/bump_conformance_fixture_version.py       manifest への新ファイルの追加
tools/add_front_conformance_cases.py            （新規）フィクスチャの生成
```

---

## 9. 未解決・ escalate した事項

### 9.1 boss の判断が要るもの（指示書 Scope 5）

- **フロントの視覚設計** — 新規か、既存のプログレスビューアーの拡張か。指示書どおり**未決のまま薄い層に置いてある**。**決まれば `FrontRenderer` の実装を差し替えるだけ**で、規則は動かない。
- **CSCP テナントの表示要件**（基本仕様 9.5）— 「機能ごとの進捗の物語」を**出すか否か**。**本チケットでは実装していない**（視��設計が未決）。射影は**物語を語るのに足る情報**（マイルストーンと、その下のチケットの状態とラベル）を持っているので、**次の設計は実装可能な状態にある**。

### 9.2 仕様が未決で、**決めなかった**もの

| 項目 | 仕様上の状態 | 本チケットでの扱い |
|---|---|---|
| AD グループ → ロール／スコープの写像規則 | 第13章 項目12 で未決 | **決めなかった**。`FrontUser` に `role` と `domainIds` を持ち、**写像はプロバイダの責任**とした |
| フロント認証の内側（セッション管理・パスワードポリシー） | 第13章 項目13 で未決 | ローカルアカウントの**最小限**（ハッシュ・定数時間比較・90 日相当のセッション期限）のみ。**ポリシーは決めていない** |
| ロールごとの遷移可否（verdict / accept / cancel / force） | 第13章 項目6 で未決 | **触っていない**。可視性ルールの設定だけが仕様 4.2 で明示的に決まっているので、**そこだけ**実装した |
| マウントを辿る統合ビュー | 第7章 7.4／TOWER-M2 | **範囲外**。マウントは**参照だけ**を示す |
| どちらの URL が正（canonical）か（委譲先と元リポジトリ） | ドメイン設計 第10章 項目6 | **範囲外**。元のリポジトリの URL を変えていない（ドメイン設計 3.4 のとおり） |

### 9.3  Escalate もの

- **権限検査の位置（陳腐化）** — 可視性ルールの権限検査は**形状の検査の後**に置いた。**冪等性の検査の前**である。仕様 3.3 の順序（冪等 → sha256 → スコープ → 正本 → 状態遷移）は**変えていない**。**「権限は冪等性の前か後か」は仕様が明示していない**ので、**C# 実装（TOWER-4-CS）で同じ順序に揃える必要がある**。順序が違うと**片方だけ通る物差し**になる（適合ハーネスの第6章 4 の(diff) の運用）。
- **`permission_denied` という理由コード** — 新たに**形**として決めた（§7.5）。**C# 側でも同じ名前・同じ拒絶単位（エントリ単位）で実装する**必要がある。
- **フロントの資格の名前空間** — フロントのセッション token と actor トークンは**同じヘッダ**に載る。**C# 側も同じ名前空間の分離**を持つ必要がある。**素朴に「actor トークンなら認証済み」**とすると、**機械の資格で人間の全量ビューが見える**ことになる（本次は見ていない）。
- **`front` / `routing` の欠陥注入** — 新しい欠陥 2 種は**参照タワー**に実装した。**C# 側の参照タワー（TOWER-4-CS が作るなら）に同じ欠陥が要る**。C# 側に**ない**と、`--verify-harness` が**その 2 種を検出できない**。

### 9.4 未検証の事項（ anybody の言うことを信じるな）

- **PHP 8.3 での動作**は**未検証**だ。実行した PHP は **8.6.0**（Homebrew）。書いたコードは 8.3 の機能（`readonly` プロパティ、`enum` なしの match、`str_ends_with`）だけで書けているが、**8.3 実機での確認はしていない**。8.3 が要るなら**CI で 8.3 を指定して回す**べきである。
- **負荷と並行性**は**未検証**。フロントは読み取りだけだが、**複数プロセスからの同時読み取り**を実測していない。
- **PostgreSQL バックエンド**（仕様 6.3）は**対象外**。新規に書いた読み取り操作（`milestones()` / `tickets()` / `stateOfTicket()` など）は **SQLite 固有の書き方**（`entries` テーブルの生いなり読み）に依っている。**バックエンド境界の抽象化を破るので**、PostgreSQL を実装する時に**ここを直す必要**がある。

---

## 10. 完了条件の対照

| # | 完了条件 | 結果 |
|---|---|---|
| 1 | PHP タワー（seeded・全新 DB）と適合ハーネスをリポジトリのルートから実行し、**全ケース通過**（元の 80 ＋ 新規）。最終件数と新しいフィクスチャ版を記録 | ✅ **102/102 通過**。版 **1.4.0**（§7.2・§7.5） |
| 2 | `--self-test` と `--verify-harness` が**両方とも完全に緑** | ✅ **290/290** と **13 欠陥すべて検出**（§7.3・§7.4） |
| 3 | セキュリティ条件|report で具体要求により実演：未認証要求を**各 specificity 段階に 1 つ以上**、および認証要求 1 つ | ✅ §6.2 に 5 段階＋競合、§6.3 に認証要求 |
| 4 | 作業報告を `docs/instructions/TOWER-4-PHP_worker-report.md` に書く（ギャップ監査・実装・認証プロバイダ境界・新しいケースと決定項目・セキュリティ実演・最終結果・未解決） | ✅ 本書 |

以上。
