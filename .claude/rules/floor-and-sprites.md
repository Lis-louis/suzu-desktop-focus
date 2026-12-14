---
paths:
  - "**/*Terrain*"
  - "**/EnvironmentSensor.*"
  - "Resources/Sprites/**"
  - "tools/extract_sprites.swift"
---

# 床の高さ・画像の向き

## 床の高さ（Dock・タスクバー・全画面）（0.6.1〜）

- 画面の床は可視領域（Mac `NSScreen.visibleFrame`・Windows `Screen.WorkingArea`）の下端。Dock・タスクバーの自動で隠す設定は
  これに出てくるので、1 秒ごとの地形の取り直しでそのまま追従する。
- ただし全画面のアプリ（Mac のフルスクリーン・Windows の動画全画面や F11）では Dock・タスクバーが隠れても可視領域が変わらず、
  鈴が宙に浮いていた。そこで他のアプリのウィンドウが画面をまるごと覆っていたら、その画面の床を画面の一番下にする
  （コア `ScreenInfo.applyingFullscreen`／`ApplyingFullscreen`。上端は可視領域の上まででよい＝ノッチの Mac 対策）。
  Mac は画面上の通常レベルのウィンドウすべて、Windows はいちばん手前のウィンドウ（`GetForegroundWindow`）を調べる。
- 画面の床の高さが変わったら、鈴だけでなくボール（`Ball.followScreenFloor`）と家具・食べ物（`WorldObjects.resnap`）も一緒に動かす
  （`MascotSimulation.updateTerrain`）。テストは `testFollowsDockHiddenByFullscreenApp`／`FollowsTaskbarHiddenByFullscreenApp`。
- Dock は横幅の一部にしかないが、Dock の範囲は権限なしでは取れないので、Dock のない左右の部分でも Dock の高さに立つ。

## 画像の向き

- `Resources/Sprites/side_right.png` は 0.5.0 で左右反転した。デザイン図の「Right」は右半身が見える絵（画面の左を向いている）ので、
  そのままだと右へ歩くときに後ろ歩き（ムーンウォーク）に見えていた。`tools/extract_sprites.swift` も反転して書き出すようにした。
