import AppKit
import Sparkle
import SuzuCore

/// アプリの自動更新（Mac 版）。Sparkle が Release の appcast.xml を見て、新しい版を裏でダウンロードする。
/// 準備ができたら知らせ、「更新する」を押すと入れ替えて鈴が起動し直す。押さずに終了しても入れ替わる。
/// アプリの持ち主が管理者のとき（.pkg で入れたとき）は、Sparkle が画面を出して Mac の許可を求める。
/// 受け取ったものは、Info.plist の SUPublicEDKey と対になる鍵の署名で確かめる。出し方は scripts/publish_mac_update.sh。
final class Updater: NSObject, ObservableObject, SPUUpdaterDelegate {
    /// 入れ替えの準備ができた新しい版。なければ nil
    @Published private(set) var ready: String?
    let current = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0.0.0"
    /// .app として起動しているときだけ確認する（swift run の開発中は確認しない）
    let enabled = Bundle.main.bundleURL.pathExtension == "app"
    /// 新しい版の準備ができたとき
    var onReady: ((String) -> Void)?

    private var replace: (() -> Void)?
    private lazy var controller = SPUStandardUpdaterController(startingUpdater: false, updaterDelegate: self, userDriverDelegate: nil)

    func start() {
        guard enabled else { return }
        controller.startUpdater()
        let updater = controller.updater
        // 3 時間ごと（Info.plist）に加えて、起動して 10 秒後にも確かめる
        DispatchQueue.main.asyncAfter(deadline: .now() + 10) {
            if updater.automaticallyChecksForUpdates, !updater.sessionInProgress { updater.checkForUpdatesInBackground() }
        }
    }

    /// 自分で確かめる。結果は Sparkle の画面に出る
    func check() {
        guard enabled, ready == nil else { return }
        controller.checkForUpdates(nil)
    }

    func install() { replace?() }

    func updater(_ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem, immediateInstallationBlock: @escaping () -> Void) -> Bool {
        replace = immediateInstallationBlock
        ready = item.displayVersionString
        onReady?(item.displayVersionString)
        // 確かめる試験用：open … --args -installUpdateWhenReady YES
        if UserDefaults.standard.bool(forKey: "installUpdateWhenReady") { install() }
        return true
    }

    func describe(_ version: String, _ L: AppLanguage) -> String {
        L.pick("新しいバージョン \(version) の準備ができました", "Version \(version) is ready")
    }
}
