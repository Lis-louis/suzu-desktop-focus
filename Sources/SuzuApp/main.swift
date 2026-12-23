import AppKit

// 開発用：画面の書き出しだけをして終わる（Snapshot.swift）
if let folder = Snapshot.folder {
    Snapshot.run(to: folder)
    exit(0)
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
// Dock に表示する（Dock のアイコンをクリックするとコントロールパネルが開く）
app.setActivationPolicy(.regular)
app.run()
