# TOWER-M2-6D3 (C#): アクタープロファイルの写し — 指示書

設計正本: `docs/tower/TOWER-M2_design.md`。分割と事前調査の正本は `docs/instructions/MCT-0042_prep.md`（§1.2 ピース D、§1.3 の D-1〜D-4、§2.5 の digest、§1.6・§1.7 の共通受容）。

## 範囲
D-3（PHP の TOWER-M2-4C の写し）: kind actor-profile の登録（Push 経由、名前空間は所有者から導出、他人の名前空間は 403）、POST /api/v1/actors、読み側の集約（最新が勝つ、空値で消去可）、actor_id 文法の検証。PHP 側の正本は MCT-0062 の実装。
ファイル名・クラス名・メソッド名は PHP 側と揃える（設計 9.5）。

## 監査者裁定（MCT-0042 prep の未決への確定、M2-6 共通）
- 受容ゲートは prep §1.6 の3点: (1) PHP と C# の応答の直接比較、(2) C# 用スモーク（PHP 版の項目を鏡う）、(3) 適合 self-test は回帰確認のみ（515/515、件数は増やさない）。
- 直接比較は tools/ にスクリプトを作って機械化する。
- front_accounts の列追加は PHP の前例（PRAGMA table_info + ALTER TABLE）を写し、既存行の値は変えない。bio 500文字超の拒否は PHP と同じ invalid_request。locale は列の存在のみ。
- actor-profile の同一性は PHP の実装が正本（IdentityKey は足さず、読み側で最新が勝つ集約）。

## 作業の規則（全 M2 チケット共通）
- 作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと。
- dotnet の実行は `zsh -lc` で包み、NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US を付けること。フロント系スモークは bash で実行すること。
- 検証用の使い捨てコードはリポジトリ内の tools/ かテストに置くこと。PHP 側（src/TowerPhp）は変更しないこと。
- 作業が終わるまでターンを終えないこと。完了時は対応するワーカー報告ファイルに報告を書くこと。

完了時は `docs/instructions/TOWER-M2-6D3_worker-report.md` に報告（写した範囲、スモークと直接比較の実測結果、PHP との差異があればその内容）を書くこと。報告が無い状態は未完了とみなす。
