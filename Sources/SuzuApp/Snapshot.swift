import AppKit
import SuzuCore
import SwiftUI

/// 開発用：操作画面を PNG に書き出して終わる（鈴は出さない。本物の設定も読み書きしない）。
///   SUZU_SNAPSHOT=<出す先のフォルダ> swift run Suzu
enum Snapshot {
    static let folder = ProcessInfo.processInfo.environment["SUZU_SNAPSHOT"]

    static func run(to folder: String) {
        NSApplication.shared.setActivationPolicy(.accessory)
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let settings = AppSettings(), status = MascotStatus(), updater = Updater()
        status.activityText = "お散歩中"
        status.lifeTimeText = "7:05"
        status.objectCount = 2
        let chat = ConversationModel()
        chat.messages = [.init(fromSuzu: false, text: "おはよう"), .init(fromSuzu: true, text: "おはようございます。今日もよろしくお願いしますね")]
        for lang in AppLanguage.allCases {
            settings.language = lang
            for dark in [false, true] {
                let tag = "\(lang.rawValue)-\(dark ? "night" : "day")"
                write(ControlPanelView(status: status, settings: settings, updater: updater, onToggleRunning: {}, onSummon: {}, onToggleBall: {}, onPlace: { _ in },
                                       onClearObjects: {}, onConversation: {}, onSettings: {}, onQuit: {}), size: nil, dark: dark, to: "\(folder)/panel-\(tag).png")
                write(ConversationView(model: chat, settings: settings), size: NSSize(width: 360, height: 420), dark: dark, to: "\(folder)/chat-\(tag).png")
                settingsViews(settings, status, updater).forEach { name, view in
                    write(view, size: NSSize(width: 460, height: 720), dark: dark, to: "\(folder)/settings\(name)-\(tag).png")
                }
            }
        }
    }

    private static func write(_ view: some View, size: NSSize?, dark: Bool, to path: String) {
        let host = NSHostingView(rootView: view.background(Color(nsColor: .windowBackgroundColor)))
        let size = size ?? host.fittingSize
        let w = NSWindow(contentRect: NSRect(origin: NSPoint(x: -9000, y: -9000), size: size), styleMask: [.borderless], backing: .buffered, defer: false)
        w.isReleasedWhenClosed = false
        w.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        host.frame = NSRect(origin: .zero, size: size)
        w.contentView = host
        w.orderBack(nil)
        RunLoop.main.run(until: Date().addingTimeInterval(0.5))
        guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
        host.cacheDisplay(in: host.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
        w.orderOut(nil)
    }
}

private func settingsViews(_ settings: AppSettings, _ status: MascotStatus, _ updater: Updater) -> [(String, SettingsView)] {
    SettingsTab.allCases.map { tab in
        let st = MascotStatus()
        st.lifeTimeText = status.lifeTimeText
        st.settingsTab = tab
        return ("-\(tab.rawValue)", SettingsView(settings: settings, status: st, updater: updater, missingAssets: ["sit/left"]))
    }
}
