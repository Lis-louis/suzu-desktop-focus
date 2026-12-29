---
name: release
description: デスクトップの鈴（suzu-desktop-focus）の新しい版を出す・配布や自動更新の仕組みを直すときに使う。VERSION を上げて push する前、Release や GitHub Actions（installers.yml）が失敗したとき、Updater・UpdateSplash・インストーラー・.pkg を変えるとき、Mac の実機で自動更新を確かめるときに読む。
---

# デスクトップの鈴の配布と自動更新

## 配布（GitHub Releases）

- バージョンはリポジトリ直下の `VERSION` に一本化（Windows は csproj が、Mac は `scripts/build_app.sh` が読む）。
- `VERSION` を上げて main に push すると `.github/workflows/installers.yml` が
  テスト → Windows（`SuzuSetup-<v>-x64.exe`・portable zip）と Mac（`Suzu-<v>.pkg`）をビルド →
  Release（タグ `v<v>`）を**下書きで作ってファイルを全部上げてから公開**する。
  公開済みの版なら Release は作らない。失敗したら Actions → Installers → Run workflow で上げ直せる。
- Mac の機械が割り当てられず、ジョブが `runner_name` 空のまま 15 分で cancelled になることがある
  （2026-11 に `macos-15` で 2 回、2026-12 の 0.6.0・0.6.1 で `macos-latest` でも 3 回。Apple シリコンの機械が混み合っている）。
  そのため Mac のビルドは `macos-latest` と Intel の `macos-15-intel` の 2 台で同時に行い、どちらか 1 台でも .pkg ができれば
  公開へ進む（両方だめなら公開しない）。どちらでも Universal の .pkg ができる。`macos-14` は廃止された（2026-12、即座に止まる）。
- 直下の `SuzuSetup-0.1.0.exe`・`Suzu-0.1.0.pkg` は 0.1.0 を手で入れる人のために残している。新しい版は直下に置かない。

## 自動更新

### Windows 版（0.2.0 で導入）

- `windows/Suzu/App/Updater.cs`。起動 10 秒後と 3 時間ごとに
  `GET https://api.github.com/repos/Lis-louis/suzu-desktop-focus/releases/latest` を見て、
  `SuzuSetup-*-x64.exe` を `%LOCALAPPDATA%\Suzu\Updates` にダウンロード（大きさと、GitHub の `digest` の SHA-256 を確認）。
- **0.4.0 から自動で入れ替える**（アプリは開きっぱなしで使われるため）。ダウンロードが終わると鈴が吹き出しで
  「新しいバージョンが届きました！あと N 秒でアプリを更新して、すぐ戻ってきますね」と 10 秒の秒読みをし（鈴を止めているときは通知バルーン）、
  `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CLOSEAPPLICATIONS /RELAUNCH=1` でインストーラーを動かして終了する（`AppController.ScheduleAutoInstall`）。
- **入れ替え中も鈴を出しておく（0.5.1〜）**：`windows/Suzu/App/UpdateSplash.cs`。終了する直前に自分の exe と Sprites を
  `%LOCALAPPDATA%\Suzu\Splash` に複製して `--update-splash` で起動し、同じ場所に正面の鈴と「更新しています…すぐ戻りますね！」の吹き出しを出す。
  新しい鈴（二重起動防止の Mutex）が現れたら消える。入れ替えが終わって 15 秒たっても来なければ、インストール先の鈴を起動し直す。
  複製は次に起動した鈴が片付ける。
- **新しい版の調べ方（0.5.1〜）**：まず最新の Release に添付した `latest.json`
  （`releases/latest/download/latest.json`。GitHub API と同じ形でワークフローが作る）を読み、無ければ API（`releases/latest`）を使う。
  **認証なしの API は同じネットワーク全体で 1 時間 60 回まで**で、使い切ると更新を見つけられない（学校のネットワークなどで起こりうる。
  開発中に curl で何度も API を叩いても同じことになる）。Mac 版も同じ方法に変えるとよい。
- 起動し直すときはインストーラーが `--updated` を付けるので、鈴が「バージョン X になりました！」と言う（コントロールパネルは出さない）。
- 設定「新しいバージョンを自動で入れる」（`AutoInstallUpdates`・既定オン）をオフにしたとき、または Program Files に
  入れていて管理者の確認（UAC）が要るときは自動では入れ替えず、通知 → コントロールパネル上部の `UpdateBanner`・
  通知領域メニューの「再起動して更新」で入れ替える。押さずに「終了」しても `/RELAUNCH` なしで入れ替わる。
- `/RELAUNCH=1` は `windows/installer/Suzu.iss` の `[Run]`（`Check: ShouldRelaunch`）で鈴を起動し直すためのもの。
- インストーラーの「Windows へのサインイン時に鈴を起動する」は 0.4.0 から既定でオン（上書き・自動更新では前回の選択を引き継ぐ）。
- 確かめ方：`VERSION` を公開中の版より低くして `windows\build.ps1` でビルド → そのインストーラーを入れて起動すると、
  公開中の版に自動で入れ替わる（0.2.9 → 0.3.0 で確認済み）。
- インストールせずに動かしているとき（exe の隣に `unins*.exe` がない）は入れ替えず、ダウンロードページを開くだけ。
- 設定画面の「アプリ」欄にバージョンと「アップデートを確認」。
- バージョン比較と Release の JSON の読み取りは `windows/Suzu.Core/Release.cs`（テストは `CoreTests.cs` の `ReleaseTests`）。

### Mac 版（0.7.0 から Sparkle）

- `Sources/SuzuApp/Updater.swift`。Sparkle 2 が、Release の `appcast.xml` を起動 10 秒後と 3 時間ごとに見て、`Suzu-<v>-mac.zip` を裏でダウンロードする。
  `.app` として起動しているときだけ（`swift run` では確認しない）。
- 知らせ方：鈴の吹き出し ＋ メニュー先頭とコントロールパネル上部の「更新する」。押すと入れ替えて起動し直す。押さずに終了しても入れ替わる。
  `.pkg` で入れたアプリは管理者の持ち物なので、Sparkle が画面を出してパスワードを求める。
- **Release が公開されたら必ず `scripts/publish_mac_update.sh` を動かす**。GitHub が作った ZIP を手元の鍵で署名し、`appcast.xml` を Release に足す。
  忘れると Mac 版に更新が届かない。鍵は外付け SSD の `dev/devtools/mac-app-update-key/`（キャンパスハブと共通）。git・GitHub・記録に中身を書かない。
  なくすと、入れてある Mac 版に更新を届けられなくなる。
- 比べるのは `CFBundleVersion`（組み立てた UTC の日時）。手で決めた小さい番号に変えない。
- 試すとき：`SUZU_FEED`・`SUZU_FEED_KEY` を渡して `scripts/build_app.sh` で組み立てると、手元の見本の更新を使える。
  `-installUpdateWhenReady YES` を付けて開くと、準備ができしだい入れ替える。
- 0.6.2 までの Mac 版は、Release の `Suzu-*.pkg` を開く古いやり方で、最初の 1 回だけ入れ替わる。`.pkg` も出し続けること。

ほか：
- 0.2.0 以前の Mac 版には自動更新がないので、その利用者は 0.3.0 を一度だけ手で入れ直す必要がある（README に記載済み）。
- 古いブランチ `mac-auto-update`・`windows-auto-update`・`mac-updater` は使い終わったので、GitHub 上で消してよい。
