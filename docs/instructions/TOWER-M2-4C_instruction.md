# TOWER-M2-4C: アクタープロファイル（kind `actor-profile` と登録 API）

- 親: MCT-0040（TOWER-M2-4）。本書はそのピース C。A / B とは独立に駆動できる。
- 正本: `docs/tower/TOWER-M2_design.md` 第4章、5.5、5.7、第10章の裁定。ドメイン設計 2.3 の帰属表。
- 事前調査: `docs/instructions/MCT-0040_prep.md` の 1.2 ピース C と 2.2 (5)(6)(8)。本書の裁定が prep の未決に優先する。
- 担当レーン: MiniMax（Push 経路と新 kind と集約が同居するため 64K ワーカーには渡さない。監査者決定 2026-12-20）。

## 監査者裁定（2026-12-20、prep 未決 U-4 / U-5 / U-6 への確定）

- **U-4（同一性集約）: `IdentityKey::of()` に actor-profile を足さない**（null のまま ＝ 内容冪等の対象外、毎 Push が新エントリ）。「最新のエントリが各フィールドを勝つ」集約は**読み側**に置く（`LedgerIdentity` の ticket 集約と同じ流儀で、actor-profile 用の集約関数を新設する）。IdentityKey の3要素形と `splitIdentityKey()` は変更しない。
- **U-5（`actor_aliases`）: 本ピースの範囲外。** 既存アクターの移行と別名表は別チケット（TOWER-M2-ALIAS）で扱う。本ピースは新規登録と編集だけ。
- **U-6（actor_id 文法）**: 設計 4.1 のとおり英小文字・数字・ハイフン・アンダースコア、**1〜32 文字**。検証は `ActorNamespace` に追加する（C# への写しを M2-6 が行う前提で、置き場所と名前を写しやすく）。

## やること

1. kind の追加: `EntryKind::ACTOR_PROFILE = 'actor-profile'` を定数（16-31 行）と `KNOWN`（34-51 行）へ。`ticketDependent()` / `stateTransition()` には入れない。
2. 帰属: `SqliteLedgerRepository::domainOfEntry()`（313-336 行）で actor-profile は帰属なし（domain_id = null、NODE / EVENT と同じ扱い）。Pull では全スコープへ配信される（既存規則の帰結）。
3. 登録 API: `POST /{repository}.mewmew/api/v1/actors`
   - 要求: `{"actor_id":"writer","display_name":"Writer","bio":"...","kind":"writer"}`。名前空間は要求に含めない（所有者から導出。`ActorNamespace::ofUser()` 38-44 行）。
   - 登録は Push を通す（既存 `PushService` 経由で台帳エントリとして積む）。API は Push の結果を返す。payload は `namespace` / `actor_id` / `display_name` / `bio` / `icon_id` / `kind` / `owner_user_id`（所有者の user_id、設計 5.3）。
   - 応答 200: `{"status":"ok","actor_id":"actor:delegate-1:writer","namespace":"delegate-1","display_name":"Writer"}` の形。
   - 自分の名前空間の外への登録は 403 `permission_denied`。未認証は 401。actor_id 文法違反は 400。
   - 入口の置き場所: `TowerController::dispatch()`（98-135 行）の `self::USERS` 特別扱い（114-117 行）と同じ形で `self::ACTORS` を追加。資格情報は `operatorOf()`（573-598 行）の2平面の写法。
4. 編集: `PATCH /{repository}.mewmew/api/v1/actors/{namespace}/{actor_id}`。新しい actor-profile エントリとして積む（追記型、旧エントリは消えない）。他人の名前空間は 403。
5. 読み側の集約: 同一（namespace, actor_id）の複数エントリから「各フィールドは最新のエントリが勝つ」で現在のプロフィールを返す関数を、Application 層の新サービス（`ActorProfileService`）に置く。登録・編集・一覧取得はこのサービスを入口にする（画面ピース D も同じ入口を使う）。
6. アクターのアイコン入口 `POST /api/v1/actors/{namespace}/{actor_id}/icon` はピース B の IconUploadService を呼ぶ配線だけ用意する（バイトの検証・保存は B の実装）。

## やらないこと

- `actor_aliases` と既存アクターの移行（別チケット）。`actor:boss` の特別扱いの新規実装（既存 ID を壊さないことだけ守る）。
- payload 内の既存 actor 参照の書き換え（設計第10章 未決2の裁定 (a)）。
- 画面への反映（ピース D）。バッジ（M2-5）。C# は触らない。

## 適合フィクスチャ

- `front.golden.json` の decided_items に `tower-actor-profile-entry-v1` を追加し、版を上げる（手続きは conformance.md 5.2/5.3、ツール `tools/bump_conformance_fixture_version.py`）。版上げ後の self-test 件数をワーカー報告に記す。

## 受け入れ条件（機械判定）

1. `POST /api/v1/actors`（boss セッション、要求どおり）→ 200、応答が裁定の形。
2. `GET /api/v1/pull?since=0` の entries に kind `actor-profile` が見え、payload が規定の形。
3. 別の所有者が同じ actor_id `writer` を登録 → 別のアクターとして共存（namespace が異なる2エントリ）。
4. 名前空間の外への登録 → 403 `permission_denied`。未認証 → 401。文法違反（大文字・33文字・`a/b`）→ 400。
5. `PATCH` → 200、新エントリが積まれ、集約した現在値は新しい display_name / bio を返す。旧エントリは pull に残る。他人の名前空間への PATCH → 403。
6. Push の既存検査（形・sha256・スコープ・正本・冪等・名前衝突・凍結・状態遷移）が actor-profile で壊れていない: 既存の適合ケースが現行どおり通る。
7. 新規スモーク `tools/test_tower_actor_profiles.sh`（bash）全項目合格。既存スモーク（test_tower_user_registration / test_tower_bootstrap / フロント系一式）が全合格。
8. 適合: 版上げ後の `--self-test` 全件合格、PHP タワー適合 192/192。変更 PHP は全て `php -l` clean。
9. ワーカー報告を `docs/instructions/TOWER-M2-4C_worker-report.md` に書く（IdentityKey を触らなかったこと、集約関数の置き場所、版上げ後の件数を含む）。

## 作業規則

- 全ての bash は対象 repo の絶対パスへの `cd` で始める。repo 外へツールを使わない。
- commit / push / merge はしない。検証コードは repo 内に置く。
- PHP は C# へ写せる書き方で（設計 9.5、同じファイル名・クラス名・メソッド名）。
