# TOWER-M2-6B (C#): 利用者登録 API とロールの写し — 指示書

設計正本: `docs/tower/TOWER-M2_design.md`。分割と事前調査の正本は `docs/instructions/MCT-0042_prep.md`（ピース B の範囲と受容条件は §1.2 のピース B、調査 digest は §2.3、共通受容は §1.7）。

## 範囲
prep §1.2 のピース B に書かれた内容の全て。PHP 側の実装が正本の振る舞いで、C#（src/Tower）へ忠実に写す。ファイル名・クラス名・メソッド名は PHP 側と揃える（設計 9.5）。

ピース D は prep の D-1〜D-4 のサブピースに分けて駆動する（本チケットは親）。ピース C も大きければ監査者が分割する。

## 監査者裁定（2026-12-20、prep の未決への確定）
- 受容ゲートは prep §1.6 の3点: (1) PHP と C# の応答の直接比較、(2) C# 用スモーク（PHP 版の項目を鏡う）、(3) 適合 self-test は回帰確認のみ（515/515、件数は増やさない）。
- 直接比較は tools/ にスクリプトを作って機械化する（U-15）。
- actor-profile の同一性は PHP の実装が正本（IdentityKey は足さず、読み側で最新が勝つ集約）。C# は PHP の実コードを写す。
- bio 500文字超の拒否は PHP と同じ invalid_request（U-12）。locale は列の存在のみ（U-11）。
- front_accounts の列追加は PHP の前例（PRAGMA table_info + ALTER TABLE）を写し、既存行の値は変えない（U-10）。
- LocalAccount の引数順は PHP に揃え、既存の C# 呼び出し箇所も直す（U-16）。
- 徽章の report／verdicts の読みは「最新の ticket エントリの payload」から（U-13）。M2-7 のデータが無くても受容は成立する（U-14）。

## 作業の規則（全 M2 チケット共通）
- 作業場所は MeOwVERsE リポジトリ。ブランチは監査者が駆動時に用意する。ワーカーは commit / push / merge をしない。
- 全ての bash コマンドは `cd /Volumes/PoppoSSD2T/Projects/MuseProjects/MeOwVERsE && ` で始めること。リポジトリ外のパスへツールを使わないこと。
- dotnet の実行は `zsh -lc` で包み、NUGET_PACKAGES=/tmp/kkt-nuget-pkgs NUGET_HTTP_CACHE_PATH=/tmp/kkt-nuget-http DOTNET_CLI_UI_LANGUAGE=en-US を付けること。
- 検証用の使い捨てコードはリポジトリ内の tools/ かテストに置くこと。PHP 側（src/TowerPhp）は変更しないこと。
- 作業が終わるまでターンを終えないこと。完了時は対応するワーカー報告ファイルに報告を書くこと。

完了時は `docs/instructions/TOWER-M2-6B_worker-report.md` に報告（写した範囲、スモークと直接比較の実測結果、PHP との差異があればその内容）を書くこと。報告が無い状態は未完了とみなす。
