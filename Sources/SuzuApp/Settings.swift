import Foundation
import ServiceManagement
import SwiftUI
import SuzuCore

/// ユーザー設定（UserDefaults に保存）
final class AppSettings: ObservableObject {
    private let d: UserDefaults = Snapshot.folder == nil ? .standard : UserDefaults(suiteName: "local.suzu.snapshot")!

    /// 鈴の大きさ（1.0 = 標準）。範囲外や半端な値は丸める。
    @Published var scale: Double {
        didSet {
            let v = Self.clampScale(scale)
            if v != scale { scale = v; return }
            d.set(scale, forKey: "scale")
        }
    }
    /// 鈴の不透明度（1.0 = 不透明）
    @Published var opacity: Double {
        didSet {
            let v = min(max((opacity * 20).rounded() / 20, Self.opacityRange.lowerBound), Self.opacityRange.upperBound)
            if v != opacity { opacity = v; return }
            d.set(opacity, forKey: "opacity")
        }
    }
    /// ほかのウィンドウより手前に表示する
    @Published var alwaysOnTop: Bool { didSet { d.set(alwaysOnTop, forKey: "alwaysOnTop") } }
    /// 描画の上限フレームレート（0 = モニターのリフレッシュレートに合わせる）
    @Published var frameRate: Int { didSet { d.set(frameRate, forKey: "frameRate") } }
    /// 歩く・登る速さの倍率（1.0 = 標準）
    @Published var moveSpeed: Double {
        didSet {
            let v = min(max((moveSpeed * 10).rounded() / 10, Self.speedRange.lowerBound), Self.speedRange.upperBound)
            if v != moveSpeed { moveSpeed = v; return }
            d.set(moveSpeed, forKey: "moveSpeed")
        }
    }
    @Published var interactWithWindows: Bool { didSet { d.set(interactWithWindows, forKey: "interactWithWindows") } }
    @Published var paused: Bool { didSet { d.set(paused, forKey: "paused") } }
    /// ボール遊びをする（ときどき自分でボールを出して遊ぶ）
    @Published var allowBallPlay: Bool { didSet { d.set(allowBallPlay, forKey: "allowBallPlay") } }
    /// 左向きの素材がないため、右向きを反転して代用する（髪飾りの位置が逆になる）
    @Published var allowMirroring: Bool { didSet { d.set(allowMirroring, forKey: "allowMirroring") } }
    /// 素材が未完成の行動（座る・眠る・登る等）を立ち姿＋吹き出しで試す
    @Published var allowPlaceholders: Bool { didSet { d.set(allowPlaceholders, forKey: "allowPlaceholders") } }
    /// 生活リズム（食事・睡眠・昼寝など）に従って過ごす
    @Published var lifeEnabled: Bool { didSet { d.set(lifeEnabled, forKey: "lifeEnabled") } }
    /// 鈴の 1 日の長さ（現実の分）。30・60・120 のほかは「カスタム」
    @Published var lifeCycleMinutes: Double {
        didSet {
            let v = min(max(lifeCycleMinutes.rounded(), LifeCycleConfig.cycleRange.lowerBound), LifeCycleConfig.cycleRange.upperBound)
            if v != lifeCycleMinutes { lifeCycleMinutes = v; return }
            d.set(lifeCycleMinutes, forKey: "lifeCycleMinutes")
            if lifeSleepMinutes > lifeCycleMinutes * 0.5 { lifeSleepMinutes = (lifeCycleMinutes / 6).rounded() }
        }
    }
    /// そのうち夜の睡眠の長さ（現実の分）
    @Published var lifeSleepMinutes: Double {
        didSet {
            let v = min(max(lifeSleepMinutes.rounded(), 1), max(1, (lifeCycleMinutes * 0.5).rounded(.down)))
            if v != lifeSleepMinutes { lifeSleepMinutes = v; return }
            d.set(lifeSleepMinutes, forKey: "lifeSleepMinutes")
        }
    }
    /// アプリを閉じている間も鈴の時間を進める（既定は止める）
    @Published var lifeAdvanceWhileClosed: Bool { didSet { d.set(lifeAdvanceWhileClosed, forKey: "lifeAdvanceWhileClosed") } }

    var lifeCycle: LifeCycleConfig { LifeCycleConfig(cycleMinutes: lifeCycleMinutes, sleepMinutes: lifeSleepMinutes).validated }

    /// 長さの選択肢（30・60・120 分なら睡眠は 1/6 にそろえる）
    func setLifePreset(_ minutes: Double) {
        lifeCycleMinutes = minutes
        lifeSleepMinutes = (minutes / 6).rounded()
    }

    /// 生活の保存データ（仮想時刻・状態・家具と食べ物）
    var lifeData: Data? {
        get { d.data(forKey: "lifeData") }
        set { d.set(newValue, forKey: "lifeData") }
    }

    /// 鈴をデスクトップに表示して動かすか（コントロールパネルの起動/停止）
    @Published var mascotRunning: Bool { didSet { d.set(mascotRunning, forKey: "mascotRunning") } }
    @Published var showControlPanelOnLaunch: Bool { didSet { d.set(showControlPanelOnLaunch, forKey: "showControlPanelOnLaunch") } }
    /// 表示言語（既定は日本語）
    @Published var language: AppLanguage { didSet { d.set(language.rawValue, forKey: "language") } }
    /// 「ログイン時に起動」を変えられなかった
    @Published private(set) var launchAtLoginFailed = false
    private var syncingLogin = false
    @Published var launchAtLogin: Bool {
        didSet {
            guard launchAtLogin != oldValue, !syncingLogin else { return }
            launchAtLoginFailed = false
            do {
                if launchAtLogin { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            } catch {
                NSLog("[Suzu] ログイン項目の変更に失敗: \(error.localizedDescription)（.app として起動している必要があります）")
                // 変えられなかったら、スイッチを本当の状態に戻して知らせる
                DispatchQueue.main.async { [self] in
                    syncingLogin = true
                    launchAtLogin = SMAppService.mainApp.status == .enabled
                    syncingLogin = false
                    launchAtLoginFailed = true
                }
            }
        }
    }

    static let baseBodyHeight: Double = 180
    static let scaleRange: ClosedRange<Double> = 0.4...2.0
    static let scaleStep: Double = 0.05
    /// メニューから選べる大きさ
    static let scalePresets: [Double] = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0]
    static let opacityRange: ClosedRange<Double> = 0.3...1.0
    static let speedRange: ClosedRange<Double> = 0.5...2.0
    /// 選べるフレームレート（モニターの上限を超えるものは画面に出さない）
    static let frameRateChoices = [30, 60, 90, 120, 144, 165, 180, 240]

    static func clampScale(_ v: Double) -> Double {
        min(max((v / scaleStep).rounded() * scaleStep, scaleRange.lowerBound), scaleRange.upperBound)
    }

    /// 大きさを 1 段階ずつ変える（steps が正なら大きく）
    func adjustScale(by steps: Int) { scale = Self.clampScale(scale + Double(steps) * Self.scaleStep) }

    /// 見た目・行動の設定を初期値に戻す（言語・起動・位置はそのまま）
    func resetToDefaults() {
        scale = 1.0
        opacity = 1.0
        alwaysOnTop = true
        moveSpeed = 1.0
        frameRate = 0
        interactWithWindows = true
        paused = false
        allowBallPlay = true
        allowMirroring = false
        allowPlaceholders = false
        lifeEnabled = true
        setLifePreset(60)
        lifeAdvanceWhileClosed = false
    }

    init() {
        d.register(defaults: ["scale": 1.0, "opacity": 1.0, "alwaysOnTop": true, "moveSpeed": 1.0, "frameRate": 0, "interactWithWindows": true, "paused": false, "allowBallPlay": true,
                              "allowMirroring": false, "allowPlaceholders": false,
                              "lifeEnabled": true, "lifeCycleMinutes": 60.0, "lifeSleepMinutes": 10.0, "lifeAdvanceWhileClosed": false,
                              "mascotRunning": true, "showControlPanelOnLaunch": true, "language": "ja"])
        scale = Self.clampScale(d.double(forKey: "scale"))
        opacity = d.double(forKey: "opacity")
        alwaysOnTop = d.bool(forKey: "alwaysOnTop")
        moveSpeed = d.double(forKey: "moveSpeed")
        frameRate = max(0, d.integer(forKey: "frameRate"))
        interactWithWindows = d.bool(forKey: "interactWithWindows")
        paused = d.bool(forKey: "paused")
        allowBallPlay = d.bool(forKey: "allowBallPlay")
        allowMirroring = d.bool(forKey: "allowMirroring")
        allowPlaceholders = d.bool(forKey: "allowPlaceholders")
        lifeEnabled = d.bool(forKey: "lifeEnabled")
        lifeCycleMinutes = d.double(forKey: "lifeCycleMinutes")
        lifeSleepMinutes = d.double(forKey: "lifeSleepMinutes")
        lifeAdvanceWhileClosed = d.bool(forKey: "lifeAdvanceWhileClosed")
        mascotRunning = d.bool(forKey: "mascotRunning")
        showControlPanelOnLaunch = d.bool(forKey: "showControlPanelOnLaunch")
        language = AppLanguage(rawValue: d.string(forKey: "language") ?? "ja") ?? .ja
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    var bodyHeight: CGFloat { CGFloat(Self.baseBodyHeight * scale) }

    var savedPosition: CGPoint? {
        get {
            guard let a = d.array(forKey: "position") as? [Double], a.count == 2 else { return nil }
            return CGPoint(x: a[0], y: a[1])
        }
        set { d.set(newValue.map { [Double($0.x), Double($0.y)] }, forKey: "position") }
    }
}

struct SettingsView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var status: MascotStatus
    @ObservedObject var updater: Updater
    let missingAssets: [String]
    @State private var confirmReset = false

    var body: some View {
        let L = settings.language
        VStack(spacing: 0) {
            Picker(L.pick("設定の種類", "Settings category"), selection: $status.settingsTab) {
                ForEach(SettingsTab.allCases) { Text($0.title(L)).tag($0) }
            }
            .pickerStyle(.segmented).labelsHidden()
            .padding(.horizontal, 20).padding(.top, 12)
            Form {
                switch status.settingsTab {
                case .appearance:
                    Section {
                        ScaleSlider(settings: settings)
                        HStack {
                            Text(L.pick("不透明度", "Opacity"))
                            Slider(value: $settings.opacity, in: AppSettings.opacityRange, step: 0.05).accessibilityLabel(L.pick("不透明度", "Opacity"))
                            Text("\(Int((settings.opacity * 100).rounded()))%").monospacedDigit().frame(width: 44, alignment: .trailing)
                        }
                        Toggle(L.pick("ほかのウィンドウより手前に表示", "Keep above other windows"), isOn: $settings.alwaysOnTop)
                        Picker(L.pick("フレームレート", "Frame rate"), selection: $settings.frameRate) {
                            Text(L.pick("モニターに合わせる（\(status.refreshRate)Hz）", "Match monitor (\(status.refreshRate) Hz)")).tag(0)
                            ForEach(frameRateChoices, id: \.self) { Text("\($0) fps").tag($0) }
                        }
                        LabeledContent(L.pick("いまの表示", "Currently")) {
                            Text(status.running
                                 ? L.pick("\(status.measuredFPS) fps（鈴のいるモニター：\(status.refreshRate)Hz）", "\(status.measuredFPS) fps (Suzu's monitor: \(status.refreshRate) Hz)")
                                 : L.pick("停止中", "Stopped"))
                                .monospacedDigit().foregroundStyle(.secondary)
                        }
                    } header: {
                        Text(L.pick("表示", "Appearance"))
                    } footer: {
                        Text(L.pick("鈴の上で ⌘ を押しながらスクロールしても大きさを変えられます。フレームレートは高いほど動きがなめらかになりますが、電力を少し多く使います。",
                                    "You can also resize Suzu by scrolling over Suzu while holding ⌘. A higher frame rate makes movement smoother but uses a little more power."))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                case .behavior:
                    Section(L.pick("行動", "Behavior")) {
                        Toggle(L.pick("ウィンドウの上に乗る・飛び降りる", "Climb onto and jump off windows"), isOn: $settings.interactWithWindows)
                        Toggle(L.pick("ボール遊びをする（ときどき自分でボールを出して遊びます）", "Play with a ball (sometimes brings one out on her own)"), isOn: $settings.allowBallPlay)
                        Toggle(L.pick("自律行動を一時停止", "Pause autonomous behavior"), isOn: $settings.paused)
                        HStack {
                            Text(L.pick("動く速さ", "Movement speed"))
                            Slider(value: $settings.moveSpeed, in: AppSettings.speedRange, step: 0.1).accessibilityLabel(L.pick("動く速さ", "Movement speed"))
                            Text(String(format: "×%.1f", settings.moveSpeed)).monospacedDigit().frame(width: 44, alignment: .trailing)
                        }
                    }
                    LifeSettingsSection(settings: settings, status: status)
                case .app:
                    Section(L.pick("言語", "Language")) {
                        Picker(L.pick("表示言語", "Display language"), selection: $settings.language) {
                            ForEach(AppLanguage.allCases) { Text($0.displayName).tag($0) }
                        }
                    }
                    Section(L.pick("起動", "Startup")) {
                        LaunchAtLoginToggle(settings: settings)
                    }
                    Section {
                        LabeledContent(L.pick("バージョン", "Version"), value: updater.current.description)
                        HStack {
                            let note = updater.describe(L)
                            Text(note.isEmpty ? L.pick("新しいバージョンは自動で確認し、ダウンロードします。", "New versions are checked for and downloaded automatically.") : note)
                                .font(.callout).foregroundStyle(.secondary)
                            Spacer()
                            if updater.state == .ready {
                                Button(L.pick("インストール…", "Install…")) { updater.install() }
                            } else {
                                Button(L.pick("アップデートを確認", "Check for Updates")) { updater.check(manual: true) }
                                    .disabled(updater.state == .checking || updater.state == .downloading)
                            }
                        }
                    } header: {
                        Text(L.pick("アプリ", "App"))
                    } footer: {
                        if !updater.enabled {
                            Text(L.pick("開発中の起動（swift run）ではアップデートを確認しません。", "Updates aren't checked when running from source (swift run)."))
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    Section {
                        HStack {
                            Spacer()
                            Button(L.pick("見た目と行動の設定を初期値に戻す", "Reset appearance and behavior to defaults")) { confirmReset = true }
                        }
                    }
                    Section {
                        Toggle(L.pick("左向きに右向き画像を反転して使う（仮）", "Mirror the right-facing image for the left (temporary)"), isOn: $settings.allowMirroring)
                        Toggle(L.pick("素材が未完成の行動も試す（立ち姿＋吹き出しで代用）", "Try behaviors with unfinished assets (standing pose + bubble)"), isOn: $settings.allowPlaceholders)
                    } header: {
                        Text(L.pick("素材が揃うまでの暫定設定", "Temporary options until the assets are ready"))
                    } footer: {
                        Text(L.pick("反転すると髪飾りが反対側に移るため、デザイン資料とは異なります。既定ではオフです。",
                                    "Mirroring moves the hair ornament to the other side, which differs from the character sheets. Off by default."))
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    if !missingAssets.isEmpty {
                        Section(L.pick("不足している画像素材", "Missing image assets") + " (\(missingAssets.count))") {
                            Text(missingAssets.joined(separator: L.pick("、", ", "))).font(.caption).foregroundStyle(.secondary)
                                .textSelection(.enabled)
                        }
                    }
                }
            }
            .formStyle(.grouped)
        }
        .confirmationDialog(L.pick("見た目と行動の設定を初期値に戻しますか？", "Reset appearance and behavior to defaults?"), isPresented: $confirmReset) {
            Button(L.pick("初期値に戻す", "Reset"), role: .destructive) { settings.resetToDefaults() }
        } message: {
            Text(L.pick("大きさ・速さ・生活などの設定が戻ります。言語・起動・置いた物はそのままです。",
                        "Size, speed, daily life and similar settings go back. Language, startup and placed items stay as they are."))
        }
        .onAppear { status.settingsVisible = true }
        .onDisappear { status.settingsVisible = false }
        // 中身はスクロールする Form なので、高さを決めておかないとウィンドウが潰れて（タイトルバーだけになって）しまう
        .frame(minWidth: 440, idealWidth: 440, minHeight: 360, idealHeight: 680)
        .padding(.vertical, 8)
    }
}

extension SettingsView {
    /// モニターの上限までの選択肢（保存済みの値は上限を超えていても残す）
    var frameRateChoices: [Int] {
        let limit = max(60, status.maxRefreshRate)
        var list = AppSettings.frameRateChoices.filter { $0 <= limit }
        if settings.frameRate > 0, !list.contains(settings.frameRate) { list.append(settings.frameRate); list.sort() }
        return list
    }
}

/// 大きさのスライダー（設定画面・コントロールパネル共通）
struct ScaleSlider: View {
    @ObservedObject var settings: AppSettings

    var body: some View {
        let L = settings.language
        HStack {
            Text(L.pick("大きさ", "Size"))
            Button { settings.adjustScale(by: -1) } label: { Image(systemName: "minus") }
                .buttonStyle(.borderless).disabled(settings.scale <= AppSettings.scaleRange.lowerBound)
                .help(L.pick("小さくする", "Smaller")).accessibilityLabel(L.pick("小さくする", "Smaller"))
            Slider(value: $settings.scale, in: AppSettings.scaleRange, step: AppSettings.scaleStep)
                .accessibilityLabel(L.pick("大きさ", "Size"))
            Button { settings.adjustScale(by: 1) } label: { Image(systemName: "plus") }
                .buttonStyle(.borderless).disabled(settings.scale >= AppSettings.scaleRange.upperBound)
                .help(L.pick("大きくする", "Larger")).accessibilityLabel(L.pick("大きくする", "Larger"))
            Text("\(Int((settings.scale * 100).rounded()))%").monospacedDigit().frame(width: 44, alignment: .trailing)
            Button { settings.scale = 1.0 } label: { Image(systemName: "arrow.counterclockwise") }
                .buttonStyle(.borderless).disabled(settings.scale == 1.0)
                .help(L.pick("標準の大きさ（100%）に戻す", "Reset to the standard size (100%)"))
                .accessibilityLabel(L.pick("標準の大きさ（100%）に戻す", "Reset to the standard size (100%)"))
        }
    }
}

/// 「ログイン時に起動」（設定画面・コントロールパネル共通）。変えられなかったときは理由を出す
struct LaunchAtLoginToggle: View {
    @ObservedObject var settings: AppSettings

    var body: some View {
        let L = settings.language
        Toggle(L.pick("ログイン時に起動", "Launch at login"), isOn: $settings.launchAtLogin)
        if settings.launchAtLoginFailed {
            Text(L.pick("変えられませんでした。「アプリケーション」に入れた鈴から、もう一度試してください。",
                        "Couldn't change this. Try again from the copy of Suzu in your Applications folder."))
                .font(.caption).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
        }
    }
}


/// 設定画面の「生活」の欄
struct LifeSettingsSection: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var status: MascotStatus

    var body: some View {
        let L = settings.language
        let isPreset = LifeCycleConfig.presetMinutes.contains(settings.lifeCycleMinutes)
            && settings.lifeSleepMinutes == (settings.lifeCycleMinutes / 6).rounded()
        Section {
            Toggle(L.pick("生活リズムに従って過ごす（食事・お昼寝・夜の睡眠）", "Follow a daily routine (meals, naps, sleeping at night)"), isOn: $settings.lifeEnabled)
            Picker(L.pick("鈴の 1 日の長さ", "Length of Suzu's day"), selection: Binding(
                get: { isPreset ? settings.lifeCycleMinutes : -1 },
                set: { v in if v > 0 { settings.setLifePreset(v) } else if isPreset { settings.lifeSleepMinutes = settings.lifeSleepMinutes + 1 } })) {
                ForEach(LifeCycleConfig.presetMinutes, id: \.self) { m in
                    Text(L.pick("現実の \(Int(m)) 分（睡眠 \(Int((m / 6).rounded())) 分）", "\(Int(m)) real minutes (sleep \(Int((m / 6).rounded())) min)")).tag(m)
                }
                Text(L.pick("カスタム", "Custom")).tag(-1.0)
            }
            .disabled(!settings.lifeEnabled)
            if !isPreset {
                Stepper(value: $settings.lifeCycleMinutes, in: LifeCycleConfig.cycleRange, step: 5) {
                    Text(L.pick("1 日の長さ：\(Int(settings.lifeCycleMinutes)) 分", "Day length: \(Int(settings.lifeCycleMinutes)) min")).monospacedDigit()
                }
                Stepper(value: $settings.lifeSleepMinutes, in: 1...max(1, (settings.lifeCycleMinutes * 0.5).rounded(.down)), step: 1) {
                    Text(L.pick("そのうち夜の睡眠：\(Int(settings.lifeSleepMinutes)) 分", "Night sleep: \(Int(settings.lifeSleepMinutes)) min")).monospacedDigit()
                }
            }
            Toggle(L.pick("アプリを閉じている間も鈴の時間を進める", "Keep Suzu's time running while the app is closed"), isOn: $settings.lifeAdvanceWhileClosed)
                .disabled(!settings.lifeEnabled)
            if settings.lifeEnabled && status.running {
                LabeledContent(L.pick("鈴の時刻", "Suzu's time"), value: status.lifeTimeText)
            }
        } header: {
            Text(L.pick("生活", "Daily life"))
        } footer: {
            Text(L.pick("起きている間（6:00〜22:00）と夜の睡眠（22:00〜6:00）に分けて時間が進みます。机・椅子・食べ物はメニューやコントロールパネルから置けます。",
                        "Time runs in two parts: awake (6:00–22:00) and night sleep (22:00–6:00). Place a desk, chair and food from the menu or the Control Panel."))
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}
