import Foundation

/// 生活サイクルの長さ（現実の何分を鈴の 1 日とするか）。
/// 初期設定は 60 分で 1 日：活動 50 分（6:00〜22:00 の 16 時間）＋夜の睡眠 10 分（22:00〜6:00 の 8 時間）。
/// Windows 版 `LifeClock.cs` と同じ内容。
public struct LifeCycleConfig: Codable, Equatable, Sendable {
    /// 現実の何分で 1 日が進むか
    public var cycleMinutes: Double
    /// そのうち夜の睡眠（22:00〜6:00）に充てる現実の分数
    public var sleepMinutes: Double
    /// 起床と就寝の時刻（仮想時刻・時）
    public var wakeHour: Double
    public var bedHour: Double

    public init(cycleMinutes: Double = 60, sleepMinutes: Double = 10, wakeHour: Double = 6, bedHour: Double = 22) {
        self.cycleMinutes = cycleMinutes; self.sleepMinutes = sleepMinutes
        self.wakeHour = wakeHour; self.bedHour = bedHour
    }

    public static let standard = LifeCycleConfig()
    /// 設定画面で選べる長さ（分）。睡眠は 1/6（60 分なら 10 分）
    public static let presetMinutes: [Double] = [30, 60, 120]
    public static let cycleRange: ClosedRange<Double> = 10...1440

    public static func preset(_ minutes: Double) -> LifeCycleConfig {
        LifeCycleConfig(cycleMinutes: minutes, sleepMinutes: minutes / 6)
    }

    /// 範囲外の値を丸めたもの（カスタム設定・保存データの読み込み用）
    public var validated: LifeCycleConfig {
        var c = self
        if !c.cycleMinutes.isFinite { c.cycleMinutes = 60 }
        c.cycleMinutes = min(max(c.cycleMinutes, Self.cycleRange.lowerBound), Self.cycleRange.upperBound)
        if !c.sleepMinutes.isFinite { c.sleepMinutes = c.cycleMinutes / 6 }
        c.sleepMinutes = min(max(c.sleepMinutes, 1), c.cycleMinutes * 0.5)
        if !(0..<24).contains(c.wakeHour) { c.wakeHour = 6 }
        if !(0..<24).contains(c.bedHour) || c.bedHour == c.wakeHour { c.bedHour = 22 }
        return c
    }

    public var activeMinutes: Double { cycleMinutes - sleepMinutes }
    /// 起きている時間の長さ（仮想の分）。6:00〜22:00 なら 960
    var awakeSpan: Double { (bedHour - wakeHour + 24).truncatingRemainder(dividingBy: 24) * 60 }
    var nightSpan: Double { 1440 - awakeSpan }
}

/// 鈴の生活時計（LifeCycleManager）。現実の経過秒から仮想時刻を進める。
/// phase は 1 日の中での経過（現実の秒）で、0 が起床時刻。
public struct LifeClock: Codable, Equatable, Sendable {
    public private(set) var config: LifeCycleConfig
    public private(set) var phase: Double
    /// 何日目か（起床時刻をまたぐたびに 1 増える）
    public private(set) var day: Int

    public init(config: LifeCycleConfig = .standard, minuteOfDay: Double? = nil, day: Int = 1) {
        self.config = config.validated
        self.phase = 0
        self.day = day
        set(minuteOfDay: minuteOfDay ?? self.config.wakeHour * 60)
    }

    public var cycleSeconds: Double { config.cycleMinutes * 60 }
    public var activeSeconds: Double { config.activeMinutes * 60 }
    public var sleepSeconds: Double { config.sleepMinutes * 60 }

    /// 夜の睡眠時間帯（就寝〜起床）
    public var isNight: Bool { phase >= activeSeconds }

    /// 仮想時刻（0..<1440 分）
    public var minuteOfDay: Double { Self.minute(phase: phase, config: config) }
    public var hour: Int { Int(minuteOfDay / 60) % 24 }

    static func minute(phase: Double, config c: LifeCycleConfig) -> Double {
        let active = c.activeMinutes * 60, sleep = c.sleepMinutes * 60
        let offset = phase < active
            ? phase / active * c.awakeSpan
            : c.awakeSpan + (phase - active) / sleep * c.nightSpan
        return (c.wakeHour * 60 + offset).truncatingRemainder(dividingBy: 1440)
    }

    /// 仮想時刻 → phase
    public func phase(forMinute m: Double) -> Double {
        let c = config
        var offset = (m - c.wakeHour * 60).truncatingRemainder(dividingBy: 1440)
        if offset < 0 { offset += 1440 }
        return offset < c.awakeSpan
            ? offset / c.awakeSpan * activeSeconds
            : activeSeconds + (offset - c.awakeSpan) / c.nightSpan * sleepSeconds
    }

    /// 現実の 1 秒で進む仮想の分（昼と夜で違う）
    public var virtualMinutesPerSecond: Double {
        isNight ? config.nightSpan / sleepSeconds : config.awakeSpan / activeSeconds
    }

    /// 時計を進める。進めた仮想の時間（時間単位）と、日付が変わった回数を返す。
    @discardableResult
    public mutating func advance(_ seconds: Double) -> (hours: Double, newDays: Int) {
        guard seconds > 0 else { return (0, 0) }
        var left = seconds, hours = 0.0, days = 0
        // 昼と夜で進み方が違うので、境目で区切って計算する
        while left > 0 {
            let boundary = isNight ? cycleSeconds : activeSeconds
            let step = min(left, boundary - phase)
            hours += step * virtualMinutesPerSecond / 60
            phase += step
            left -= step
            if phase >= cycleSeconds - 1e-9 { phase = 0; day += 1; days += 1 }
        }
        return (hours, days)
    }

    /// 仮想時刻を合わせる（日付は変えない）
    public mutating func set(minuteOfDay m: Double) {
        phase = min(max(0, phase(forMinute: m)), cycleSeconds - 0.001)
    }

    /// サイクルの長さを変える。仮想時刻はそのまま保つ。
    public mutating func setConfig(_ c: LifeCycleConfig) {
        let m = minuteOfDay
        config = c.validated
        set(minuteOfDay: m)
    }

    /// 仮想時刻 a から b まで（前向き）に、現実で何秒かかるか
    public func realSeconds(fromMinute a: Double, toMinute b: Double) -> Double {
        let pa = phase(forMinute: a), pb = phase(forMinute: b)
        return pb >= pa ? pb - pa : cycleSeconds - pa + pb
    }

    /// 時刻の表示用（"7:05" など）
    public var timeText: String {
        let m = Int(minuteOfDay)
        return String(format: "%d:%02d", m / 60, m % 60)
    }
}

/// 1 日の予定（LifeEvent）。仮想時刻（分）で表す。
public enum LifeEvent: String, Codable, CaseIterable, Sendable {
    case wakeUp, groom, breakfast, free, lunch, afternoon, snack, dinner, evening, bedtime

    /// 基準の時刻（分）
    public var baseMinute: Double {
        switch self {
        case .wakeUp: 360
        case .groom: 390
        case .breakfast: 420
        case .free: 540
        case .lunch: 720
        case .afternoon: 780
        case .snack: 900
        case .dinner: 1080
        case .evening: 1200
        case .bedtime: 1320
        }
    }

    public var isMeal: Bool { [.breakfast, .lunch, .snack, .dinner].contains(self) }

    /// 食事の受付時間（分）：この時間を過ぎたらその食事は飛ばす
    public var mealWindow: Double {
        switch self {
        case .breakfast: 120
        case .lunch: 90
        case .snack: 60
        case .dinner: 100
        default: 0
        }
    }
}

/// その日の予定時刻。日ごとに少しずらす（毎日まったく同じにならないように）が、大きくはずらさない。
public struct DaySchedule: Equatable, Sendable {
    public var minutes: [LifeEvent: Double]
    /// 予定をずらす最大幅（分）
    public static let maxJitter: Double = 15

    public init(minutes: [LifeEvent: Double]) { self.minutes = minutes }

    public static let base = DaySchedule(minutes: Dictionary(uniqueKeysWithValues: LifeEvent.allCases.map { ($0, $0.baseMinute) }))

    /// 日付と種から決まる予定（同じ日なら何度作っても同じ）
    public static func make(day: Int, seed: UInt64) -> DaySchedule {
        var rng = SplitMix64(seed: seed &+ UInt64(truncatingIfNeeded: day) &* 0x9E3779B97F4A7C15)
        var m: [LifeEvent: Double] = [:]
        for e in LifeEvent.allCases {
            let j: Double
            switch e {
            case .wakeUp: j = Double.random(in: 0...10, using: &rng)         // 寝坊は少しだけ
            case .free, .afternoon, .evening: j = 0
            default: j = Double.random(in: -maxJitter...maxJitter, using: &rng)
            }
            m[e] = e.baseMinute + j
        }
        return DaySchedule(minutes: m)
    }

    public subscript(_ e: LifeEvent) -> Double { minutes[e] ?? e.baseMinute }

    /// 今の時刻がその食事の受付時間内か
    public func inMealWindow(_ e: LifeEvent, minute: Double) -> Bool {
        let start = self[e]
        return minute >= start && minute < start + e.mealWindow
    }

    /// 夜の就寝時間帯か（就寝予定〜起床予定）
    public func isBedtime(minute m: Double) -> Bool {
        let bed = self[.bedtime], wake = self[.wakeUp]
        return m >= bed || m < wake
    }
}
