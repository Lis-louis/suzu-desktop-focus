import XCTest
import CoreGraphics
@testable import SuzuCore

// 生活システム（時計・状態・食事・睡眠・家具と食べ物・保存）のテスト。
// Windows 版 windows/Suzu.Core.Tests/LifeTests.cs と同じ内容。

final class LifeClockTests: XCTestCase {
    func testStandardCycleMapsRealMinutesToADay() {
        var c = LifeClock()
        XCTAssertEqual(c.minuteOfDay, 360, accuracy: 0.01)          // 6:00 に起きる
        c.advance(25 * 60)                                           // 活動 50 分の半分 = 8 時間
        XCTAssertEqual(c.minuteOfDay, 840, accuracy: 0.01)          // 14:00
        XCTAssertFalse(c.isNight)
        c.advance(25 * 60)
        XCTAssertEqual(c.minuteOfDay, 1320, accuracy: 0.01)         // 22:00
        XCTAssertTrue(c.isNight)
        c.advance(5 * 60)                                            // 睡眠 10 分の半分 = 4 時間
        XCTAssertEqual(c.minuteOfDay, 120, accuracy: 0.01)          // 2:00
        let r = c.advance(5 * 60)
        XCTAssertEqual(c.minuteOfDay, 360, accuracy: 0.01)          // 翌朝 6:00
        XCTAssertEqual(c.day, 2)
        XCTAssertEqual(r.newDays, 1)
        XCTAssertEqual(r.hours, 4, accuracy: 0.001)
    }

    func testOneFullCycleIsTwentyFourHours() {
        var c = LifeClock()
        let r = c.advance(3600)
        XCTAssertEqual(r.hours, 24, accuracy: 0.001)
        XCTAssertEqual(c.day, 2)
    }

    func testSwitchingCycleKeepsTimeOfDay() {
        var c = LifeClock()
        c.set(minuteOfDay: 720)
        c.setConfig(.preset(120))
        XCTAssertEqual(c.minuteOfDay, 720, accuracy: 0.01)
        XCTAssertEqual(c.cycleSeconds, 7200)
        XCTAssertEqual(c.sleepSeconds, 1200)                        // 120 分なら睡眠 20 分
        c.advance(50 * 60)                                           // 活動 100 分の半分 = 8 時間
        XCTAssertEqual(c.minuteOfDay, 1200, accuracy: 0.01)         // 20:00
        c.setConfig(.preset(30))
        XCTAssertEqual(c.minuteOfDay, 1200, accuracy: 0.01)
        XCTAssertEqual(c.sleepSeconds, 300)
    }

    func testCustomConfigIsValidated() {
        let c = LifeCycleConfig(cycleMinutes: 1, sleepMinutes: 100).validated
        XCTAssertEqual(c.cycleMinutes, 10)
        XCTAssertEqual(c.sleepMinutes, 5)
        let n = LifeCycleConfig(cycleMinutes: .nan, sleepMinutes: -1).validated
        XCTAssertEqual(n.cycleMinutes, 60)
        XCTAssertEqual(n.sleepMinutes, 1)
    }

    func testScheduleVariesButStaysClose() {
        var differs = false
        for day in 1...60 {
            let s = DaySchedule.make(day: day, seed: 7)
            XCTAssertEqual(s, DaySchedule.make(day: day, seed: 7))  // 同じ日は同じ予定
            for e in LifeEvent.allCases {
                XCTAssertLessThanOrEqual(abs(s[e] - e.baseMinute), DaySchedule.maxJitter, "\(e)")
                if s[e] != e.baseMinute { differs = true }
            }
            XCTAssertGreaterThanOrEqual(s[.wakeUp], 360)               // 早起きはしない（寝坊は少しだけ）
        }
        XCTAssertTrue(differs)
    }
}

final class LifeStateTests: XCTestCase {
    let r = LifeRates.standard

    func testHungerGrowsAndFullnessFallsOverTime() {
        var s = LifeState(hunger: 10, fullness: 60, energy: 80, sleepiness: 10, mood: 60, curiosity: 50)
        s.update(hours: 3, kind: .light, rates: r)
        XCTAssertEqual(s.hunger, 34, accuracy: 0.01)
        XCTAssertEqual(s.fullness, 33, accuracy: 0.01)
        XCTAssertLessThan(s.energy, 80)
        XCTAssertGreaterThan(s.sleepiness, 10)
    }

    func testEatingLowersHungerAndRaisesFullness() {
        var s = LifeState(hunger: 60, fullness: 10, energy: 50, sleepiness: 10, mood: 50, curiosity: 50)
        s.eat(FoodInfo.catalog[.sushi]!, rates: r)
        XCTAssertEqual(s.hunger, 15, accuracy: 0.01)
        XCTAssertEqual(s.fullness, 10 + 45 * 0.9, accuracy: 0.01)
        XCTAssertGreaterThan(s.mood, 50)                             // 大好物で機嫌がよくなる
    }

    func testSleepRestoresEnergyAndClearsSleepiness() {
        var s = LifeState(hunger: 20, fullness: 20, energy: 30, sleepiness: 85, mood: 50, curiosity: 50)
        s.update(hours: 8, kind: .sleeping, rates: r)
        XCTAssertGreaterThan(s.energy, 95)
        XCTAssertLessThan(s.sleepiness, 5)
    }

    func testNapRecoversFasterThanStanding() {
        var a = LifeState(hunger: 20, fullness: 20, energy: 30, sleepiness: 70, mood: 50, curiosity: 50), b = a
        a.update(hours: 0.6, kind: .napping, rates: r)
        b.update(hours: 0.6, kind: .light, rates: r)
        XCTAssertGreaterThan(a.energy, b.energy + 10)
        XCTAssertLessThan(a.sleepiness, b.sleepiness - 15)
    }

    func testRestingImprovesMood() {
        var a = LifeState(hunger: 20, fullness: 20, energy: 50, sleepiness: 20, mood: 40, curiosity: 50), b = a
        a.update(hours: 1, kind: .resting, rates: r)
        b.update(hours: 1, kind: .light, rates: r)
        XCTAssertGreaterThan(a.mood, b.mood)
    }

    func testValuesStayInRange() {
        var s = LifeState(hunger: 99, fullness: 1, energy: 1, sleepiness: 99, mood: 1, curiosity: 99)
        s.update(hours: 50, kind: .active, rates: r)
        for v in [s.hunger, s.fullness, s.energy, s.sleepiness, s.mood, s.curiosity] { XCTAssertTrue((0...100).contains(v)) }
        s.eat(FoodInfo.catalog[.meat]!, rates: r); s.eat(FoodInfo.catalog[.meat]!, rates: r); s.eat(FoodInfo.catalog[.meat]!, rates: r)
        XCTAssertEqual(s.hunger, 0); XCTAssertEqual(s.fullness, 100)
    }
}

final class LifePlannerTests: XCTestCase {
    var rng = SplitMix64(seed: 3)
    let sch = DaySchedule.base
    func state(hunger: Double = 40, fullness: Double = 20, energy: Double = 70, sleepiness: Double = 20) -> LifeState {
        LifeState(hunger: hunger, fullness: fullness, energy: energy, sleepiness: sleepiness, mood: 60, curiosity: 50)
    }
    func decide(_ m: Double, _ s: LifeState, done: Set<LifeEvent> = [.groom], naps: Int = 0,
                foods: [(id: Int, info: FoodInfo, distance: CGFloat)] = [], stayAwake: Bool = false, justAte: Bool = false) -> LifeIntent? {
        LifePlanner().decide(LifeContext(minute: m, state: s, schedule: sch, done: done, napsToday: naps, foods: foods,
                                         stayAwake: stayAwake, justAte: justAte), rng: &rng)
    }
    let rice = FoodInfo.catalog[.rice]!, cake = FoodInfo.catalog[.cake]!, sushi = FoodInfo.catalog[.sushi]!

    func testMealsAtMealTimes() {
        XCTAssertEqual(decide(430, state(), foods: [(1, rice, 100)]), .eat(foodID: 1, slot: .breakfast))
        XCTAssertEqual(decide(730, state(), foods: [(1, rice, 100)]), .eat(foodID: 1, slot: .lunch))
        XCTAssertEqual(decide(1090, state(), foods: [(1, rice, 100)]), .eat(foodID: 1, slot: .dinner))
        XCTAssertEqual(decide(910, state(hunger: 15), foods: [(1, cake, 100)]), .eat(foodID: 1, slot: .snack))
    }

    func testPreparesMealWithoutFood() {
        guard case .prepareMeal(let k, .lunch)? = decide(730, state()) else { return XCTFail() }
        XCTAssertTrue(k.isFood)
        guard case .prepareMeal(let s, .snack)? = decide(910, state(hunger: 20)) else { return XCTFail() }
        XCTAssertTrue(s.food!.isSnack)
    }

    func testFullAtMealTimeSkipsMeal() {
        XCTAssertEqual(decide(730, state(hunger: 30, fullness: 90), foods: [(1, rice, 100)]), .skipMeal(.lunch))
        XCTAssertEqual(decide(730, state(hunger: 10, fullness: 20), foods: [(1, rice, 100)]), .skipMeal(.lunch))
    }

    func testDoneMealIsNotRepeated() {
        XCTAssertNotEqual(decide(730, state(), done: [.groom, .lunch], foods: [(1, rice, 100)]), .eat(foodID: 1, slot: .lunch))
    }

    func testHungryEatsFoundFoodOffSchedule() {
        XCTAssertEqual(decide(600, state(hunger: 70, fullness: 20), foods: [(1, rice, 100)]), .eat(foodID: 1, slot: nil))
        XCTAssertNil(decide(600, state(hunger: 10, fullness: 20), foods: [(1, rice, 100)]))
        // 大好物なら少し空いていれば食べる
        XCTAssertEqual(decide(600, state(hunger: 35, fullness: 20), foods: [(1, rice, 50), (2, sushi, 300)]), .eat(foodID: 2, slot: nil))
    }

    func testSnackTimePrefersSweets() {
        XCTAssertEqual(decide(910, state(hunger: 30), foods: [(1, rice, 50), (2, cake, 80)]), .eat(foodID: 2, slot: .snack))
    }

    func testBedtimeAndWakingAtNight() {
        XCTAssertEqual(decide(1330, state()), .sleepNight)
        XCTAssertEqual(decide(100, state()), .sleepNight)
        XCTAssertNotEqual(decide(1330, state(), stayAwake: true), .sleepNight)   // 起こされた直後
    }

    func testGroomInTheMorning() {
        XCTAssertEqual(decide(395, state(hunger: 10), done: []), .groom)
        XCTAssertNotEqual(decide(395, state(hunger: 10), done: [.groom]), .groom)
    }

    func testNapInAfternoonWhenSleepy() {
        let ate: Set<LifeEvent> = [.groom, .breakfast, .lunch]
        XCTAssertEqual(decide(800, state(sleepiness: 50), done: ate), .nap)
        XCTAssertNil(decide(800, state(sleepiness: 10), done: ate))
        XCTAssertNil(decide(800, state(sleepiness: 50), done: ate, naps: 1))
    }

    func testMealComesBeforeNap() {
        // 12:00〜13:30 の昼食と 13:00〜の昼寝が重なっても、まず食べる
        XCTAssertEqual(decide(790, state(hunger: 50, sleepiness: 70), foods: [(1, rice, 10)]), .eat(foodID: 1, slot: .lunch))
    }

    func testRestsAfterEating() {
        XCTAssertEqual(decide(600, state(hunger: 5, fullness: 60), justAte: true), .rest)
    }
}

final class WorldObjectTests: XCTestCase {
    let screen = ScreenInfo(id: 1, visibleFrame: CGRect(x: 0, y: 80, width: 1600, height: 900))
    lazy var terrain = Terrain.build(screens: [screen], windows: [WindowInfo(id: 5, frame: CGRect(x: 1000, y: 300, width: 400, height: 300))], headroom: 200)

    func testPlacedOnScreenFloorAndDesk() {
        let w = WorldObjects()
        let desk = w.add(.desk, at: CGPoint(x: 500, y: 400), terrain: terrain)
        XCTAssertEqual(w.object(desk)?.position, CGPoint(x: 500, y: 80))
        let top = w.deskTop(w.object(desk)!)
        let food = w.add(.sushi, at: CGPoint(x: 520, y: 300), terrain: terrain)
        XCTAssertEqual(w.object(food)?.position.y, top)
        XCTAssertEqual(w.desk(under: w.object(food)!)?.id, desk)
        let floorFood = w.add(.cake, at: CGPoint(x: 200, y: 500), terrain: terrain)
        XCTAssertEqual(w.object(floorFood)?.position.y, 80)
        // 窓の上には置かない（窓は動くので画面の床へ）
        let onWindow = w.add(.drink, at: CGPoint(x: 1100, y: 700), terrain: terrain)
        XCTAssertEqual(w.object(onWindow)?.position.y, 80)
    }

    func testMovingDeskCarriesFoodAndDeleteWorks() {
        let w = WorldObjects()
        let desk = w.add(.desk, at: CGPoint(x: 500, y: 80), terrain: terrain)
        let food = w.add(.rice, at: CGPoint(x: 500, y: 400), terrain: terrain)
        w.move(desk, to: CGPoint(x: 700, y: 200))
        w.drop(desk, at: CGPoint(x: 700, y: 200), terrain: terrain)
        XCTAssertEqual(w.object(desk)?.position, CGPoint(x: 700, y: 80))
        XCTAssertEqual(w.object(food)?.position.x, 700)
        XCTAssertEqual(w.object(food)?.position.y, w.deskTop(w.object(desk)!))
        w.remove(food)
        XCTAssertNil(w.object(food))
        XCTAssertEqual(w.objects.count, 1)
    }

    func testSeatAtDeskUsesChair() {
        let w = WorldObjects()
        let desk = w.add(.desk, at: CGPoint(x: 500, y: 80), terrain: terrain)
        let food = w.add(.meat, at: CGPoint(x: 540, y: 300), terrain: terrain)
        XCTAssertEqual(w.seat(for: w.object(food)!, from: 100, bodyWidth: 70).x, 540)
        _ = w.add(.chair, at: CGPoint(x: 480, y: 80), terrain: terrain)
        let seat = w.seat(for: w.object(food)!, from: 100, bodyWidth: 70)
        XCTAssertEqual(seat.x, 480); XCTAssertTrue(seat.atDesk); XCTAssertEqual(seat.floorY, 80)
        _ = desk
    }

    func testNoDoubleConsumption() {
        let w = WorldObjects()
        let id = w.add(.sushi, at: CGPoint(x: 300, y: 80), terrain: terrain)
        XCTAssertTrue(w.reserve(id, token: 1))
        XCTAssertFalse(w.reserve(id, token: 2))                      // ほかの食事は予約できない
        XCTAssertNil(w.consumeServing(id, token: 2))                 // 予約していない人は食べられない
        XCTAssertNotNil(w.consumeServing(id, token: 1))
        XCTAssertNil(w.consumeServing(id, token: 1))                 // 同じ予約で 2 回は食べられない
        XCTAssertTrue(w.object(id)!.consumed)
        XCTAssertFalse(w.reserve(id, token: 3))                      // 空になったら予約できない
        w.step(5)                                                    // 少しして片付く
        XCTAssertNil(w.object(id))
    }

    func testServingsCountDown() {
        let w = WorldObjects()
        let id = w.add(.rice, at: CGPoint(x: 300, y: 80), terrain: terrain)
        XCTAssertTrue(w.reserve(id, token: 1)); XCTAssertNotNil(w.consumeServing(id, token: 1))
        XCTAssertEqual(w.object(id)?.servingsLeft, 1); XCTAssertFalse(w.object(id)!.consumed)
        XCTAssertTrue(w.reserve(id, token: 2)); XCTAssertNotNil(w.consumeServing(id, token: 2))
        XCTAssertTrue(w.object(id)!.consumed)
    }

    func testMovingFoodCancelsReservation() {
        let w = WorldObjects()
        let id = w.add(.cake, at: CGPoint(x: 300, y: 80), terrain: terrain)
        XCTAssertTrue(w.reserve(id, token: 1))
        w.move(id, to: CGPoint(x: 400, y: 200))
        XCTAssertFalse(w.isReserved(id))
        XCTAssertNil(w.consumeServing(id, token: 1))
    }
}

final class LifePersistenceTests: XCTestCase {
    let screen = ScreenInfo(id: 1, visibleFrame: CGRect(x: 0, y: 80, width: 1600, height: 900))
    lazy var terrain = Terrain.build(screens: [screen], windows: [], headroom: 200)

    func makeLife() -> LifeSystem {
        let l = LifeSystem(seed: 11)
        l.setTime(minute: 800)
        l.state = LifeState(hunger: 42, fullness: 33, energy: 55, sleepiness: 44, mood: 66, curiosity: 77)
        l.markDone(.breakfast); l.markDone(.lunch)
        let d = l.world.add(.desk, at: CGPoint(x: 500, y: 80), terrain: terrain)
        let f = l.world.add(.rice, at: CGPoint(x: 500, y: 300), terrain: terrain)
        XCTAssertTrue(l.world.reserve(f, token: 9)); _ = l.world.consumeServing(f, token: 9)
        _ = l.world.add(.cake, at: CGPoint(x: 200, y: 80), terrain: terrain)
        XCTAssertTrue(l.world.reserve(l.world.objects.last!.id, token: 10))
        _ = d
        return l
    }

    func testRestoreAfterRestart() {
        let a = makeLife()
        let now = Date(timeIntervalSince1970: 1_000_000)
        let data = a.encode(at: now)
        let b = LifeSystem(seed: 1)
        XCTAssertTrue(b.restore(from: data, now: now.addingTimeInterval(3600), advanceWhileClosed: false))
        XCTAssertEqual(b.minute, a.minute, accuracy: 0.01)         // 初期設定では閉じている間は止まっている
        XCTAssertEqual(b.state, a.state)
        XCTAssertEqual(b.done, a.done)
        XCTAssertEqual(b.schedule, a.schedule)
        XCTAssertEqual(b.world.objects, a.world.objects)
        XCTAssertEqual(b.world.objects.first { $0.kind == .rice }?.servingsLeft, 1)
        // 予約は持ち越さない（食事の途中で終了しても、食べ物が取られたままにならない）
        XCTAssertFalse(b.world.objects.contains { b.world.isReserved($0.id) })
        // 新しく置く物の番号は重ならない
        let n = b.world.add(.drink, at: CGPoint(x: 900, y: 80), terrain: terrain)
        XCTAssertFalse(a.world.objects.map(\.id).contains(n))
    }

    func testAdvanceWhileClosedWhenEnabled() {
        let a = makeLife()
        let now = Date(timeIntervalSince1970: 1_000_000)
        let b = LifeSystem(seed: 1)
        b.restore(from: a.encode(at: now), now: now.addingTimeInterval(1800), advanceWhileClosed: true)
        // 30 分 = 半日進む（13:20 → 翌 1:20 ごろ）
        XCTAssertNotEqual(b.minute, a.minute, accuracy: 30)
        XCTAssertTrue(b.done.contains(.dinner) || b.clock.day > a.clock.day)
        XCTAssertLessThan(b.state.hunger, 90)                        // 閉じている間も食事はしたことにする
    }

    func testRestoreUsesConfigFromSettings() {
        let a = makeLife()
        let b = LifeSystem(seed: 1)
        b.restore(from: a.encode(at: Date()), now: Date(), advanceWhileClosed: false, config: .preset(120))
        XCTAssertEqual(b.clock.config.cycleMinutes, 120)
        XCTAssertEqual(b.minute, a.minute, accuracy: 0.01)
    }

    func testBrokenDataIsRejected() {
        XCTAssertFalse(LifeSystem().restore(from: Data("{".utf8), now: Date(), advanceWhileClosed: false))
    }
}

/// 鈴の行動として生活が進むか（シミュレーション全体）
final class LifeSimulationTests: XCTestCase {
    let screen = ScreenInfo(id: 1, visibleFrame: CGRect(x: 0, y: 80, width: 1600, height: 900))
    let manifest = SpriteManifest(entries: [
        .init(pose: .stand, facing: .front, frames: ["front"]),
        .init(pose: .walk, facing: .right, frames: ["side_right"], bob: true),
    ])

    func makeSim(minute: Double, state: LifeState? = nil, done: Set<LifeEvent> = [.groom, .wakeUp], windows: [WindowInfo] = []) -> MascotSimulation {
        var c = MascotSimulation.Config()
        c.lifeEnabled = true
        c.napDuration = 20...20
        let life = LifeSystem(seed: 5)
        life.setTime(minute: minute)
        for e in done { life.markDone(e) }
        if let state { life.state = state }
        let sim = MascotSimulation(config: c, catalog: SpriteCatalog(manifest: manifest), seed: 42, life: life)
        sim.updateTerrain(Terrain.build(screens: [screen], windows: windows, headroom: 200))
        sim.place(at: CGPoint(x: 300, y: 80))
        return sim
    }

    func hungry() -> LifeState { LifeState(hunger: 55, fullness: 10, energy: 80, sleepiness: 20, mood: 60, curiosity: 50) }

    /// 条件を満たすまで進める（最大 seconds 秒）。満たしたら true。
    @discardableResult
    func run(_ sim: MascotSimulation, upTo seconds: Double, until: () -> Bool = { false }) -> Bool {
        for _ in 0..<Int(seconds * 30) {
            sim.step(1.0 / 30)
            if until() { return true }
        }
        return false
    }

    func testEatsLunchAtTheDesk() {
        let sim = makeSim(minute: 735, state: hungry())
        let desk = sim.world.add(.desk, at: CGPoint(x: 900, y: 80), terrain: sim.terrain)
        let food = sim.world.add(.meat, at: CGPoint(x: 900, y: 300), terrain: sim.terrain)
        var poses = Set<Pose>()
        XCTAssertTrue(run(sim, upTo: 120) { poses.insert(sim.snapshot.pose); return sim.life.done.contains(.lunch) })
        XCTAssertTrue(poses.isSuperset(of: [.walk, .sit, .eat, .chew]), "\(poses)")
        XCTAssertEqual(sim.position.x, 900, accuracy: 1)            // 机の後ろに座った
        XCTAssertTrue(sim.world.object(food)!.consumed)
        XCTAssertLessThan(sim.life.state.hunger, 20)
        XCTAssertGreaterThan(sim.life.state.fullness, 40)
        XCTAssertEqual(sim.snapshot.pose, .eatFinished)
        run(sim, upTo: 6)
        XCTAssertNil(sim.world.object(food))                         // 空のお皿は片付く
        XCTAssertNotNil(sim.world.object(desk))
    }

    func testPreparesBreakfastWhenNothingIsOut() {
        let sim = makeSim(minute: 430, state: hungry())
        var prepared = false
        XCTAssertTrue(run(sim, upTo: 90) {
            if sim.activity == .prepareMeal { prepared = true }
            return sim.life.done.contains(.breakfast)
        })
        XCTAssertTrue(prepared)
        XCTAssertLessThan(sim.life.state.hunger, 30)
        // ご飯は 2 人前なので 1 人前残る
        XCTAssertEqual(sim.world.objects.first { $0.kind == .rice }?.servingsLeft, 1)
        XCTAssertTrue(sim.world.objects.first { $0.kind == .rice }!.preparedBySuzu)
    }

    func testSkipsMealWhenFull() {
        let sim = makeSim(minute: 735, state: LifeState(hunger: 20, fullness: 90, energy: 80, sleepiness: 20, mood: 60, curiosity: 50))
        let food = sim.world.add(.rice, at: CGPoint(x: 600, y: 80), terrain: sim.terrain)
        run(sim, upTo: 10)
        XCTAssertTrue(sim.life.done.contains(.lunch))
        XCTAssertEqual(sim.world.object(food)?.servingsLeft, 2)
        XCTAssertNotEqual(sim.activity, .eat)
    }

    func testEatsFoundFoodOffScheduleWhenHungry() {
        let sim = makeSim(minute: 600, state: LifeState(hunger: 75, fullness: 5, energy: 80, sleepiness: 20, mood: 60, curiosity: 50))
        let food = sim.world.add(.sushi, at: CGPoint(x: 700, y: 80), terrain: sim.terrain)
        sim.noticeFood(food)
        XCTAssertEqual(sim.snapshot.pose, .interested)
        XCTAssertTrue(run(sim, upTo: 90) { sim.world.object(food)?.consumed ?? true })
        XCTAssertLessThan(sim.life.state.hunger, 40)
    }

    func testIgnoresFoodWhenNotHungry() {
        let sim = makeSim(minute: 600, state: LifeState(hunger: 5, fullness: 60, energy: 80, sleepiness: 20, mood: 60, curiosity: 0))
        let food = sim.world.add(.rice, at: CGPoint(x: 700, y: 80), terrain: sim.terrain)
        run(sim, upTo: 30)
        XCTAssertEqual(sim.world.object(food)?.servingsLeft, 2)
    }

    func eatingSim() -> (MascotSimulation, Int) {
        let sim = makeSim(minute: 735, state: hungry())
        let food = sim.world.add(.cake, at: CGPoint(x: 420, y: 80), terrain: sim.terrain)
        XCTAssertTrue(run(sim, upTo: 60) { sim.mealPhase == .eating })
        return (sim, food)
    }

    func testClickInterruptsMealAndFoodStays() {
        let (sim, food) = eatingSim()
        let before = sim.life.state.hunger
        sim.poke()
        XCTAssertEqual(sim.activity, .react)
        XCTAssertNil(sim.mealPhase)
        XCTAssertFalse(sim.world.isReserved(food))                   // 予約は外れる
        XCTAssertEqual(sim.world.object(food)?.servingsLeft, 1)       // 食べ物は残る
        XCTAssertGreaterThanOrEqual(sim.life.state.hunger, before)
        XCTAssertTrue(sim.drainNotices().contains(.mealInterrupted))
        // まだお腹が空いているので、少しすると食べ直す
        XCTAssertTrue(run(sim, upTo: 90) { sim.world.object(food)?.consumed ?? true })
    }

    func testDraggingInterruptsMeal() {
        let (sim, food) = eatingSim()
        sim.beginDrag()
        XCTAssertNil(sim.mealPhase)
        XCTAssertFalse(sim.world.isReserved(food))
        sim.drag(to: CGPoint(x: 800, y: 500))
        sim.endDrag(velocity: .zero)
        XCTAssertEqual(sim.world.object(food)?.servingsLeft, 1)
    }

    func testMovingFoodDuringMealStopsEating() {
        let (sim, food) = eatingSim()
        sim.world.move(food, to: CGPoint(x: 1200, y: 400))
        sim.step(1.0 / 30)
        XCTAssertNotEqual(sim.activity, .eat)
        XCTAssertEqual(sim.world.object(food)?.servingsLeft, 1)
    }

    func testDeletingFoodDuringMealStopsEating() {
        let (sim, food) = eatingSim()
        sim.world.remove(food)
        sim.step(1.0 / 30)
        XCTAssertNotEqual(sim.activity, .eat)
        XCTAssertLessThan(sim.life.state.fullness, 30)               // 食べていないので満腹にならない
    }

    func testSleepsAtNightAndWakesInTheMorning() {
        let sim = makeSim(minute: 1335, state: LifeState(hunger: 20, fullness: 30, energy: 30, sleepiness: 85, mood: 60, curiosity: 50))
        run(sim, upTo: 5)
        XCTAssertEqual(sim.activity, .sleep)
        XCTAssertTrue(sim.sleepingAtNight)
        XCTAssertEqual(sim.snapshot.pose, .sleep)
        XCTAssertEqual(sim.snapshot.emote, .sleepy)
        // 眠っている間はボールにも反応しない
        sim.ball = Ball(center: CGPoint(x: 400, y: 200), radius: 18)
        sim.noticeBall()
        XCTAssertEqual(sim.activity, .sleep)
        sim.ball = nil
        var woke = false
        XCTAssertTrue(run(sim, upTo: 700) { if sim.activity == .wakeUp { woke = true }; return woke })
        XCTAssertGreaterThanOrEqual(sim.life.minute, 360)
        XCTAssertLessThan(sim.life.minute, 400)
        XCTAssertEqual(sim.life.clock.day, 2)
        XCTAssertEqual(sim.snapshot.pose, .wakeUp)
        XCTAssertGreaterThan(sim.life.state.energy, 90)
        XCTAssertLessThan(sim.life.state.sleepiness, 10)
        // 起きたら身支度をする
        XCTAssertTrue(run(sim, upTo: 240) { sim.activity == .groom })
    }

    func testClickWakesAtNightThenSleepsAgain() {
        let sim = makeSim(minute: 1380)
        run(sim, upTo: 3)
        XCTAssertEqual(sim.activity, .sleep)
        sim.poke()
        XCTAssertEqual(sim.activity, .react)
        XCTAssertFalse(sim.sleepingAtNight)
        run(sim, upTo: 10)
        XCTAssertNotEqual(sim.activity, .sleep)                      // しばらくは起きている
        XCTAssertTrue(run(sim, upTo: 40) { sim.activity == .sleep })  // また眠る
    }

    func testNapsInTheAfternoon() {
        let sim = makeSim(minute: 800, state: LifeState(hunger: 10, fullness: 50, energy: 40, sleepiness: 60, mood: 60, curiosity: 50),
                          done: [.groom, .wakeUp, .breakfast, .lunch])
        XCTAssertTrue(run(sim, upTo: 15) { sim.activity == .nap })
        XCTAssertEqual(sim.snapshot.pose, .nap)
        let sleepy = sim.life.state.sleepiness
        XCTAssertTrue(run(sim, upTo: 30) { sim.activity == .wakeUp })
        XCTAssertLessThan(sim.life.state.sleepiness, sleepy)
        XCTAssertEqual(sim.life.napsToday, 1)
    }

    func testBedtimeInterruptsWalking() {
        let sim = makeSim(minute: 1310, state: LifeState(hunger: 10, fullness: 50, energy: 80, sleepiness: 60, mood: 60, curiosity: 50),
                          done: Set(LifeEvent.allCases).subtracting([.bedtime]))
        sim.force(.walk, duration: 300)
        XCTAssertTrue(run(sim, upTo: 120) { sim.activity == .sleep })
        XCTAssertTrue(sim.life.schedule.isBedtime(minute: sim.life.minute))
    }

    func testUserDragOverridesSleep() {
        let sim = makeSim(minute: 1380)
        run(sim, upTo: 3)
        XCTAssertEqual(sim.activity, .sleep)
        sim.beginDrag()
        XCTAssertEqual(sim.activity, .dragged)
        XCTAssertFalse(sim.sleepingAtNight)
    }

    func testJumpsDownFromWindowToEat() {
        let win = WindowInfo(id: 9, frame: CGRect(x: 200, y: 200, width: 500, height: 300))
        let sim = makeSim(minute: 735, state: hungry(), windows: [win])
        sim.place(at: CGPoint(x: 400, y: 500))
        XCTAssertEqual(sim.motion, .grounded(sim.terrain.floors.first { $0.owner == .window(9) }!))
        let food = sim.world.add(.rice, at: CGPoint(x: 1000, y: 80), terrain: sim.terrain)
        XCTAssertTrue(run(sim, upTo: 120) { (sim.world.object(food)?.servingsLeft ?? 0) < 2 })
    }

    func testLifeOffKeepsOldBehavior() {
        var c = MascotSimulation.Config(); c.lifeEnabled = false
        let sim = MascotSimulation(config: c, catalog: SpriteCatalog(manifest: manifest), seed: 1)
        sim.updateTerrain(Terrain.build(screens: [screen], windows: [], headroom: 200))
        sim.place(at: CGPoint(x: 300, y: 80))
        let m = sim.life.minute
        run(sim, upTo: 60)
        XCTAssertEqual(sim.life.minute, m)                           // 生活の時計は進まない
        XCTAssertFalse([.eat, .nap, .prepareMeal, .groom].contains(sim.activity))
    }

    func testLongRunFollowsADay() {
        // 30 分で 1 日の設定で丸 1 日動かすと、3 食とおやつ・睡眠・起床をひととおり行う
        var c = MascotSimulation.Config(); c.lifeEnabled = true
        let life = LifeSystem(config: .preset(30), seed: 9)
        let sim = MascotSimulation(config: c, catalog: SpriteCatalog(manifest: manifest), seed: 3, life: life)
        sim.updateTerrain(Terrain.build(screens: [screen], windows: [], headroom: 200))
        sim.place(at: CGPoint(x: 800, y: 80))
        _ = sim.world.add(.desk, at: CGPoint(x: 1200, y: 80), terrain: sim.terrain)
        var seen = Set<Activity>(), ate = 0
        for _ in 0..<(30 * 60 * 10) {
            sim.step(0.1)
            seen.insert(sim.activity)
            for n in sim.drainNotices() { if case .ate = n { ate += 1 } }
            for v in [sim.life.state.hunger, sim.life.state.energy] { XCTAssertTrue((0...100).contains(v)) }
            XCTAssertNotNil(sim.terrain.screen(containing: sim.position))
        }
        XCTAssertEqual(sim.life.clock.day, 2)
        XCTAssertTrue(seen.isSuperset(of: [.eat, .sleep, .wakeUp, .groom]), "\(seen)")
        XCTAssertGreaterThanOrEqual(ate, 3)
    }
}

final class LifeSpriteTests: XCTestCase {
    func testLifePosesFallBackToNearestAvailable() {
        let m = SpriteManifest(entries: [
            .init(pose: .stand, facing: .front, frames: ["front"]),
            .init(pose: .sit, facing: .front, frames: ["sit"]),
        ])
        let c = SpriteCatalog(manifest: m)
        XCTAssertEqual(c.resolve(.chew, facing: .front).frames, ["sit"])       // もぐもぐ → 食べる → 座る
        XCTAssertTrue(c.resolve(.chew, facing: .front).isFallback)
        XCTAssertEqual(c.resolve(.nap, facing: .front).frames, ["front"])      // 昼寝 → 眠る → （なし）→ 立ち姿
        XCTAssertEqual(c.resolve(.interested, facing: .front).frames, ["front"])
    }

    func testObjectImagesAreOptional() throws {
        let json = #"{"version":1,"entries":[{"pose":"stand","facing":"front","frames":["front"]}],"objects":[{"kind":"desk","frames":["obj_desk"]}]}"#
        let m = try JSONDecoder().decode(SpriteManifest.self, from: Data(json.utf8))
        let c = SpriteCatalog(manifest: m)
        XCTAssertEqual(c.objectFrames(.desk), ["obj_desk"])
        XCTAssertNil(c.objectFrames(.sushi))
        XCTAssertTrue(c.missingObjects().contains(.sushi))
        XCTAssertEqual(c.missingFiles(existing: ["front"]), ["obj_desk"])
    }

    func testLifeActivitiesWorkWithoutAssets() {
        // 生活の行動は絵がなくても選ばれる（近いポーズと吹き出しで代用）
        let p = BehaviorPlanner()
        var ctx = BehaviorContext(energy: 0.2, hour: 14, onWindow: false, last: nil) { s in s.pose == .stand }
        ctx.life = true; ctx.hasObjects = true
        XCTAssertGreaterThan(p.weight(of: p.spec(.rest)!, in: ctx, now: 0), 0)
        XCTAssertGreaterThan(p.weight(of: p.spec(.interact)!, in: ctx, now: 0), 0)
        XCTAssertEqual(p.weight(of: p.spec(.sleep)!, in: ctx, now: 0), 0)       // 夜の睡眠は予定で決まる
        ctx.life = false
        XCTAssertEqual(p.weight(of: p.spec(.rest)!, in: ctx, now: 0), 0)
    }
}
