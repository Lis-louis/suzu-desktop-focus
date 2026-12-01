import Foundation

/// 鈴の生活をまとめたもの：生活時計・生活状態・その日の予定・家具と食べ物。
/// MascotSimulation が 1 つ持ち、毎フレーム進める。保存と復元もここで行う。Windows 版 `LifeSystem.cs` と同じ内容。
public final class LifeSystem {
    public private(set) var clock: LifeClock
    public var state = LifeState()
    public var rates = LifeRates.standard
    public var planner = LifePlanner()
    public let world = WorldObjects()
    public private(set) var schedule: DaySchedule
    /// 今日すでに済ませた予定
    public private(set) var done: Set<LifeEvent> = []
    public private(set) var napsToday = 0
    /// 予定のずらし方の種（保存しておき、再起動しても同じ日の予定は変わらない）
    public private(set) var seed: UInt64

    public init(config: LifeCycleConfig = .standard, seed: UInt64 = UInt64(Date().timeIntervalSince1970)) {
        self.seed = seed
        clock = LifeClock(config: config)
        schedule = DaySchedule.make(day: clock.day, seed: seed)
    }

    public var minute: Double { clock.minuteOfDay }

    /// 時計と状態を進める（現実の秒）
    public func advance(_ seconds: Double, kind: LifeActivityKind) {
        let r = clock.advance(seconds)
        state.update(hours: r.hours, kind: kind, rates: rates)
        if r.newDays > 0 { startNewDay() }
    }

    public func markDone(_ e: LifeEvent) { done.insert(e) }
    public func countNap() { napsToday += 1 }

    private func startNewDay() {
        done = []
        napsToday = 0
        schedule = DaySchedule.make(day: clock.day, seed: seed)
    }

    public func setConfig(_ c: LifeCycleConfig) { clock.setConfig(c) }

    /// 仮想時刻を合わせる（設定画面・テスト用）。時刻を戻したときは、その後の予定をまだ済んでいないことにする。
    public func setTime(minute: Double) {
        clock.set(minuteOfDay: minute)
        let m = clock.minuteOfDay
        let offset = { (x: Double) in (x - self.clock.config.wakeHour * 60 + 1440).truncatingRemainder(dividingBy: 1440) }
        done = done.filter { offset(schedule[$0]) <= offset(m) }
    }

    // MARK: - 保存と復元

    public struct Saved: Codable, Equatable, Sendable {
        public var version = 1
        public var config: LifeCycleConfig
        public var phase: Double
        public var day: Int
        public var seed: UInt64
        public var state: LifeState
        public var done: [LifeEvent]
        public var napsToday: Int
        public var world: WorldObjects.Saved
        /// 保存した時刻（UNIX 秒）
        public var savedAt: Double
    }

    public func saved(at now: Date) -> Saved {
        Saved(config: clock.config, phase: clock.phase, day: clock.day, seed: seed, state: state,
              done: LifeEvent.allCases.filter { done.contains($0) }, napsToday: napsToday,
              world: world.saved, savedAt: now.timeIntervalSince1970)
    }

    public func encode(at now: Date) -> Data {
        let e = JSONEncoder()
        e.outputFormatting = [.prettyPrinted, .sortedKeys]
        return (try? e.encode(saved(at: now))) ?? Data()
    }

    /// 復元する。advanceWhileClosed が true なら、閉じていた間の時間も進める（既定では止めておく）。
    /// 設定画面で選んだサイクルの長さ（config）は、保存データより優先する。
    @discardableResult
    public func restore(from data: Data, now: Date, advanceWhileClosed: Bool, config: LifeCycleConfig? = nil) -> Bool {
        guard let s = try? JSONDecoder().decode(Saved.self, from: data) else { return false }
        restore(s, now: now, advanceWhileClosed: advanceWhileClosed, config: config)
        return true
    }

    public func restore(_ s: Saved, now: Date, advanceWhileClosed: Bool, config: LifeCycleConfig? = nil) {
        seed = s.seed
        var c = LifeClock(config: s.config, day: max(1, s.day))
        c.set(minuteOfDay: LifeClock.minute(phase: min(max(0, s.phase), c.cycleSeconds - 0.001), config: c.config))
        clock = c
        if let config { clock.setConfig(config) }
        state = s.state
        state.clamp()
        done = Set(s.done)
        napsToday = max(0, s.napsToday)
        schedule = DaySchedule.make(day: clock.day, seed: seed)
        world.restore(s.world)
        let away = now.timeIntervalSince1970 - s.savedAt
        if advanceWhileClosed && away > 1 { simulateAway(seconds: away) }
    }

    /// 閉じていた間の生活をまとめて進める（最大 7 日分）。食事の時間には食べたことにする。
    public func simulateAway(seconds: Double) {
        var left = min(seconds, clock.cycleSeconds * 7)
        while left > 0 {
            let step = min(left, 30)
            let night = schedule.isBedtime(minute: minute)
            advance(step, kind: night ? .sleeping : .light)
            if !night {
                for slot in [LifeEvent.breakfast, .lunch, .snack, .dinner]
                where !done.contains(slot) && schedule.inMealWindow(slot, minute: minute) {
                    if state.hunger >= (slot == .snack ? planner.snackHunger : planner.mealHunger) {
                        state.eat(FoodInfo.catalog[slot == .snack ? .cake : .rice]!, rates: rates)
                    }
                    done.insert(slot)
                }
                if !done.contains(.groom) && minute >= schedule[.groom] { done.insert(.groom) }
            }
            left -= step
        }
    }
}
