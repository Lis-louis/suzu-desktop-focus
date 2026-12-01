using Suzu.Core;
using Xunit;

namespace Suzu.Core.Tests;

// 生活システム（時計・状態・食事・睡眠・家具と食べ物・保存）のテスト。
// macOS 版 Tests/SuzuCoreTests/LifeTests.swift と同じ内容。

public class LifeClockTests
{
    [Fact]
    public void StandardCycleMapsRealMinutesToADay()
    {
        var c = new LifeClock();
        Assert.Equal(360, c.MinuteOfDay, 2);                 // 6:00 に起きる
        c.Advance(25 * 60);                                   // 活動 50 分の半分 = 8 時間
        Assert.Equal(840, c.MinuteOfDay, 2);                 // 14:00
        Assert.False(c.IsNight);
        c.Advance(25 * 60);
        Assert.Equal(1320, c.MinuteOfDay, 2);                // 22:00
        Assert.True(c.IsNight);
        c.Advance(5 * 60);                                    // 睡眠 10 分の半分 = 4 時間
        Assert.Equal(120, c.MinuteOfDay, 2);                 // 2:00
        var (hours, newDays) = c.Advance(5 * 60);
        Assert.Equal(360, c.MinuteOfDay, 2);                 // 翌朝 6:00
        Assert.Equal(2, c.Day);
        Assert.Equal(1, newDays);
        Assert.Equal(4, hours, 3);
    }

    [Fact]
    public void OneFullCycleIsTwentyFourHours()
    {
        var c = new LifeClock();
        Assert.Equal(24, c.Advance(3600).Hours, 3);
        Assert.Equal(2, c.Day);
    }

    [Fact]
    public void SwitchingCycleKeepsTimeOfDay()
    {
        var c = new LifeClock();
        c.SetMinuteOfDay(720);
        c.SetConfig(LifeCycleConfig.Preset(120));
        Assert.Equal(720, c.MinuteOfDay, 2);
        Assert.Equal(7200, c.CycleSeconds);
        Assert.Equal(1200, c.SleepSeconds);                  // 120 分なら睡眠 20 分
        c.Advance(50 * 60);                                   // 活動 100 分の半分 = 8 時間
        Assert.Equal(1200, c.MinuteOfDay, 2);                // 20:00
        c.SetConfig(LifeCycleConfig.Preset(30));
        Assert.Equal(1200, c.MinuteOfDay, 2);
        Assert.Equal(300, c.SleepSeconds);
    }

    [Fact]
    public void CustomConfigIsValidated()
    {
        var c = new LifeCycleConfig { CycleMinutes = 1, SleepMinutes = 100 }.Validated();
        Assert.Equal(10, c.CycleMinutes);
        Assert.Equal(5, c.SleepMinutes);
        var n = new LifeCycleConfig { CycleMinutes = double.NaN, SleepMinutes = -1 }.Validated();
        Assert.Equal(60, n.CycleMinutes);
        Assert.Equal(1, n.SleepMinutes);
    }

    [Fact]
    public void ScheduleVariesButStaysClose()
    {
        bool differs = false;
        for (int day = 1; day <= 60; day++)
        {
            var s = DaySchedule.Make(day, 7);
            Assert.Equal(s, DaySchedule.Make(day, 7));       // 同じ日は同じ予定
            foreach (var e in Enum.GetValues<LifeEvent>())
            {
                Assert.True(Math.Abs(s[e] - e.BaseMinute()) <= DaySchedule.MaxJitter, e.ToString());
                if (s[e] != e.BaseMinute()) differs = true;
            }
            Assert.True(s[LifeEvent.WakeUp] >= 360);          // 早起きはしない（寝坊は少しだけ）
        }
        Assert.True(differs);
    }
}

public class LifeStateTests
{
    private static readonly LifeRates R = LifeRates.Standard;

    [Fact]
    public void HungerGrowsAndFullnessFallsOverTime()
    {
        var s = new LifeState(10, 60, 80, 10, 60, 50);
        s.Update(3, LifeActivityKind.Light, R);
        Assert.Equal(34, s.Hunger, 2);
        Assert.Equal(33, s.Fullness, 2);
        Assert.True(s.Energy < 80);
        Assert.True(s.Sleepiness > 10);
    }

    [Fact]
    public void EatingLowersHungerAndRaisesFullness()
    {
        var s = new LifeState(60, 10, 50, 10, 50, 50);
        s.Eat(FoodInfo.Catalog[ObjectKind.Sushi], R);
        Assert.Equal(15, s.Hunger, 2);
        Assert.Equal(10 + 45 * 0.9, s.Fullness, 2);
        Assert.True(s.Mood > 50);                              // 大好物で機嫌がよくなる
    }

    [Fact]
    public void SleepRestoresEnergyAndClearsSleepiness()
    {
        var s = new LifeState(20, 20, 30, 85, 50, 50);
        s.Update(8, LifeActivityKind.Sleeping, R);
        Assert.True(s.Energy > 95);
        Assert.True(s.Sleepiness < 5);
    }

    [Fact]
    public void NapRecoversFasterThanStanding()
    {
        var a = new LifeState(20, 20, 30, 70, 50, 50);
        var b = a.Copy();
        a.Update(0.6, LifeActivityKind.Napping, R);
        b.Update(0.6, LifeActivityKind.Light, R);
        Assert.True(a.Energy > b.Energy + 10);
        Assert.True(a.Sleepiness < b.Sleepiness - 15);
    }

    [Fact]
    public void RestingImprovesMood()
    {
        var a = new LifeState(20, 20, 50, 20, 40, 50);
        var b = a.Copy();
        a.Update(1, LifeActivityKind.Resting, R);
        b.Update(1, LifeActivityKind.Light, R);
        Assert.True(a.Mood > b.Mood);
    }

    [Fact]
    public void ValuesStayInRange()
    {
        var s = new LifeState(99, 1, 1, 99, 1, 99);
        s.Update(50, LifeActivityKind.Active, R);
        foreach (var v in new[] { s.Hunger, s.Fullness, s.Energy, s.Sleepiness, s.Mood, s.Curiosity }) Assert.InRange(v, 0, 100);
        for (int i = 0; i < 3; i++) s.Eat(FoodInfo.Catalog[ObjectKind.Meat], R);
        Assert.Equal(0, s.Hunger);
        Assert.Equal(100, s.Fullness);
    }
}

public class LifePlannerTests
{
    private readonly SplitMix64 _rng = new(3);
    private static readonly FoodInfo RiceInfo = FoodInfo.Catalog[ObjectKind.Rice];
    private static readonly FoodInfo CakeInfo = FoodInfo.Catalog[ObjectKind.Cake];
    private static readonly FoodInfo SushiInfo = FoodInfo.Catalog[ObjectKind.Sushi];

    private static LifeState State(double hunger = 40, double fullness = 20, double energy = 70, double sleepiness = 20) =>
        new(hunger, fullness, energy, sleepiness, 60, 50);

    private LifeIntent? Decide(double m, LifeState s, LifeEvent[]? done = null, int naps = 0, FoodOption[]? foods = null,
                               bool stayAwake = false, bool justAte = false) =>
        new LifePlanner().Decide(new LifeContext(m, s, DaySchedule.Base, new HashSet<LifeEvent>(done ?? [LifeEvent.Groom]), naps,
                                                 foods ?? [], stayAwake, justAte), _rng);

    [Fact]
    public void MealsAtMealTimes()
    {
        Assert.Equal(LifeIntent.Eat(1, LifeEvent.Breakfast), Decide(430, State(), foods: [new(1, RiceInfo, 100)]));
        Assert.Equal(LifeIntent.Eat(1, LifeEvent.Lunch), Decide(730, State(), foods: [new(1, RiceInfo, 100)]));
        Assert.Equal(LifeIntent.Eat(1, LifeEvent.Dinner), Decide(1090, State(), foods: [new(1, RiceInfo, 100)]));
        Assert.Equal(LifeIntent.Eat(1, LifeEvent.Snack), Decide(910, State(hunger: 15), foods: [new(1, CakeInfo, 100)]));
    }

    [Fact]
    public void PreparesMealWithoutFood()
    {
        var lunch = Decide(730, State());
        Assert.Equal(LifeIntentKind.PrepareMeal, lunch?.Kind);
        Assert.Equal(LifeEvent.Lunch, lunch?.Slot);
        Assert.True(lunch!.Value.Dish.IsFood());
        var snack = Decide(910, State(hunger: 20));
        Assert.Equal(LifeIntentKind.PrepareMeal, snack?.Kind);
        Assert.True(snack!.Value.Dish.Food()!.IsSnack);
    }

    [Fact]
    public void FullAtMealTimeSkipsMeal()
    {
        Assert.Equal(LifeIntent.SkipMeal(LifeEvent.Lunch), Decide(730, State(hunger: 30, fullness: 90), foods: [new(1, RiceInfo, 100)]));
        Assert.Equal(LifeIntent.SkipMeal(LifeEvent.Lunch), Decide(730, State(hunger: 10, fullness: 20), foods: [new(1, RiceInfo, 100)]));
    }

    [Fact]
    public void DoneMealIsNotRepeated()
    {
        Assert.NotEqual(LifeIntent.Eat(1, LifeEvent.Lunch),
                        Decide(730, State(), [LifeEvent.Groom, LifeEvent.Lunch], foods: [new(1, RiceInfo, 100)]));
    }

    [Fact]
    public void HungryEatsFoundFoodOffSchedule()
    {
        Assert.Equal(LifeIntent.Eat(1, null), Decide(600, State(hunger: 70, fullness: 20), foods: [new(1, RiceInfo, 100)]));
        Assert.Null(Decide(600, State(hunger: 10, fullness: 20), foods: [new(1, RiceInfo, 100)]));
        // 大好物なら少し空いていれば食べる
        Assert.Equal(LifeIntent.Eat(2, null), Decide(600, State(hunger: 35, fullness: 20), foods: [new(1, RiceInfo, 50), new(2, SushiInfo, 300)]));
    }

    [Fact]
    public void SnackTimePrefersSweets()
    {
        Assert.Equal(LifeIntent.Eat(2, LifeEvent.Snack), Decide(910, State(hunger: 30), foods: [new(1, RiceInfo, 50), new(2, CakeInfo, 80)]));
    }

    [Fact]
    public void BedtimeAndWakingAtNight()
    {
        Assert.Equal(LifeIntent.SleepNight, Decide(1330, State()));
        Assert.Equal(LifeIntent.SleepNight, Decide(100, State()));
        Assert.NotEqual(LifeIntent.SleepNight, Decide(1330, State(), stayAwake: true));   // 起こされた直後
    }

    [Fact]
    public void GroomInTheMorning()
    {
        Assert.Equal(LifeIntent.Groom, Decide(395, State(hunger: 10), []));
        Assert.NotEqual(LifeIntent.Groom, Decide(395, State(hunger: 10), [LifeEvent.Groom]));
    }

    [Fact]
    public void NapInAfternoonWhenSleepy()
    {
        LifeEvent[] ate = [LifeEvent.Groom, LifeEvent.Breakfast, LifeEvent.Lunch];
        Assert.Equal(LifeIntent.Nap, Decide(800, State(sleepiness: 50), ate));
        Assert.Null(Decide(800, State(sleepiness: 10), ate));
        Assert.Null(Decide(800, State(sleepiness: 50), ate, naps: 1));
    }

    [Fact]
    public void MealComesBeforeNap()
    {
        // 12:00〜13:30 の昼食と 13:00〜の昼寝が重なっても、まず食べる
        Assert.Equal(LifeIntent.Eat(1, LifeEvent.Lunch), Decide(790, State(hunger: 50, sleepiness: 70), foods: [new(1, RiceInfo, 10)]));
    }

    [Fact]
    public void RestsAfterEating()
    {
        Assert.Equal(LifeIntent.Rest, Decide(600, State(hunger: 5, fullness: 60), justAte: true));
    }
}

public class WorldObjectTests
{
    private static readonly Terrain T = Terrain.Build([new ScreenInfo(1, new RectD(0, 80, 1600, 900))],
                                                     [new WindowInfo(5, new RectD(1000, 300, 400, 300))], 200);

    [Fact]
    public void PlacedOnScreenFloorAndDesk()
    {
        var w = new WorldObjects();
        int desk = w.Add(ObjectKind.Desk, new PointD(500, 400), T);
        Assert.Equal(new PointD(500, 80), w.Get(desk)!.Position);
        double top = w.DeskTop(w.Get(desk)!);
        int food = w.Add(ObjectKind.Sushi, new PointD(520, 300), T);
        Assert.Equal(top, w.Get(food)!.Y);
        Assert.Equal(desk, w.DeskUnder(w.Get(food)!)?.Id);
        int floorFood = w.Add(ObjectKind.Cake, new PointD(200, 500), T);
        Assert.Equal(80, w.Get(floorFood)!.Y);
        // 窓の上には置かない（窓は動くので画面の床へ）
        int onWindow = w.Add(ObjectKind.Drink, new PointD(1100, 700), T);
        Assert.Equal(80, w.Get(onWindow)!.Y);
    }

    [Fact]
    public void MovingDeskCarriesFoodAndDeleteWorks()
    {
        var w = new WorldObjects();
        int desk = w.Add(ObjectKind.Desk, new PointD(500, 80), T);
        int food = w.Add(ObjectKind.Rice, new PointD(500, 400), T);
        w.Move(desk, new PointD(700, 200));
        w.Drop(desk, new PointD(700, 200), T);
        Assert.Equal(new PointD(700, 80), w.Get(desk)!.Position);
        Assert.Equal(700, w.Get(food)!.X);
        Assert.Equal(w.DeskTop(w.Get(desk)!), w.Get(food)!.Y);
        w.Remove(food);
        Assert.Null(w.Get(food));
        Assert.Single(w.Objects);
    }

    [Fact]
    public void SeatAtDeskUsesChair()
    {
        var w = new WorldObjects();
        w.Add(ObjectKind.Desk, new PointD(500, 80), T);
        int food = w.Add(ObjectKind.Meat, new PointD(540, 300), T);
        Assert.Equal(540, w.SeatFor(w.Get(food)!, 100, 70).X);
        w.Add(ObjectKind.Chair, new PointD(480, 80), T);
        var seat = w.SeatFor(w.Get(food)!, 100, 70);
        Assert.Equal(480, seat.X);
        Assert.True(seat.AtDesk);
        Assert.Equal(80, seat.FloorY);
    }

    [Fact]
    public void NoDoubleConsumption()
    {
        var w = new WorldObjects();
        int id = w.Add(ObjectKind.Sushi, new PointD(300, 80), T);
        Assert.True(w.Reserve(id, 1));
        Assert.False(w.Reserve(id, 2));                       // ほかの食事は予約できない
        Assert.Null(w.ConsumeServing(id, 2));                 // 予約していない人は食べられない
        Assert.NotNull(w.ConsumeServing(id, 1));
        Assert.Null(w.ConsumeServing(id, 1));                 // 同じ予約で 2 回は食べられない
        Assert.True(w.Get(id)!.Consumed);
        Assert.False(w.Reserve(id, 3));                       // 空になったら予約できない
        w.Step(5);                                            // 少しして片付く
        Assert.Null(w.Get(id));
    }

    [Fact]
    public void ServingsCountDown()
    {
        var w = new WorldObjects();
        int id = w.Add(ObjectKind.Rice, new PointD(300, 80), T);
        Assert.True(w.Reserve(id, 1));
        Assert.NotNull(w.ConsumeServing(id, 1));
        Assert.Equal(1, w.Get(id)!.ServingsLeft);
        Assert.False(w.Get(id)!.Consumed);
        Assert.True(w.Reserve(id, 2));
        Assert.NotNull(w.ConsumeServing(id, 2));
        Assert.True(w.Get(id)!.Consumed);
    }

    [Fact]
    public void MovingFoodCancelsReservation()
    {
        var w = new WorldObjects();
        int id = w.Add(ObjectKind.Cake, new PointD(300, 80), T);
        Assert.True(w.Reserve(id, 1));
        w.Move(id, new PointD(400, 200));
        Assert.False(w.IsReserved(id));
        Assert.Null(w.ConsumeServing(id, 1));
    }
}

public class LifePersistenceTests
{
    private static readonly Terrain T = Terrain.Build([new ScreenInfo(1, new RectD(0, 80, 1600, 900))], [], 200);

    private static LifeSystem MakeLife()
    {
        var l = new LifeSystem(seed: 11);
        l.SetTime(800);
        l.State = new LifeState(42, 33, 55, 44, 66, 77);
        l.MarkDone(LifeEvent.Breakfast);
        l.MarkDone(LifeEvent.Lunch);
        l.World.Add(ObjectKind.Desk, new PointD(500, 80), T);
        int f = l.World.Add(ObjectKind.Rice, new PointD(500, 300), T);
        Assert.True(l.World.Reserve(f, 9));
        l.World.ConsumeServing(f, 9);
        int cake = l.World.Add(ObjectKind.Cake, new PointD(200, 80), T);
        Assert.True(l.World.Reserve(cake, 10));
        return l;
    }

    [Fact]
    public void RestoreAfterRestart()
    {
        var a = MakeLife();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
        string json = a.Encode(now);
        var b = new LifeSystem(seed: 1);
        Assert.True(b.Restore(json, now.AddSeconds(3600), advanceWhileClosed: false));
        Assert.Equal(a.Minute, b.Minute, 2);                  // 初期設定では閉じている間は止まっている
        Assert.Equal(a.State, b.State);
        Assert.Equal(a.Done.OrderBy(e => e), b.Done.OrderBy(e => e));
        Assert.Equal(a.Schedule, b.Schedule);
        Assert.Equal(a.World.Objects, b.World.Objects);
        Assert.Equal(1, b.World.Objects.First(o => o.Kind == ObjectKind.Rice).ServingsLeft);
        // 予約は持ち越さない（食事の途中で終了しても、食べ物が取られたままにならない）
        Assert.DoesNotContain(b.World.Objects, o => b.World.IsReserved(o.Id));
        // 新しく置く物の番号は重ならない
        int n = b.World.Add(ObjectKind.Drink, new PointD(900, 80), T);
        Assert.DoesNotContain(n, a.World.Objects.Select(o => o.Id));
    }

    [Fact]
    public void AdvanceWhileClosedWhenEnabled()
    {
        var a = MakeLife();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
        var b = new LifeSystem(seed: 1);
        b.Restore(a.Encode(now), now.AddSeconds(1800), advanceWhileClosed: true);
        // 30 分 = 半日進む（13:20 → 翌 1:20 ごろ）
        Assert.True(Math.Abs(b.Minute - a.Minute) > 30);
        Assert.True(b.Done.Contains(LifeEvent.Dinner) || b.Clock.Day > a.Clock.Day);
        Assert.True(b.State.Hunger < 90);                     // 閉じている間も食事はしたことにする
    }

    [Fact]
    public void RestoreUsesConfigFromSettings()
    {
        var a = MakeLife();
        var b = new LifeSystem(seed: 1);
        b.Restore(a.Encode(DateTimeOffset.UtcNow), DateTimeOffset.UtcNow, false, LifeCycleConfig.Preset(120));
        Assert.Equal(120, b.Clock.Config.CycleMinutes);
        Assert.Equal(a.Minute, b.Minute, 2);
    }

    [Fact]
    public void BrokenDataIsRejected()
    {
        Assert.False(new LifeSystem().Restore("{", DateTimeOffset.UtcNow, false));
    }
}

/// <summary>鈴の行動として生活が進むか（シミュレーション全体）</summary>
public class LifeSimulationTests
{
    private static readonly ScreenInfo Screen = new(1, new RectD(0, 80, 1600, 900));
    private static readonly SpriteManifest Manifest = new([
        new(Pose.Stand, Facing.Front, ["front"]),
        new(Pose.Walk, Facing.Right, ["side_right"], bob: true),
    ]);

    private static MascotSimulation MakeSim(double minute, LifeState? state = null, LifeEvent[]? done = null, WindowInfo[]? windows = null)
    {
        var c = new MascotSimulation.Config { LifeEnabled = true, NapMin = 20, NapMax = 20 };
        var life = new LifeSystem(seed: 5);
        life.SetTime(minute);
        foreach (var e in done ?? [LifeEvent.Groom, LifeEvent.WakeUp]) life.MarkDone(e);
        if (state != null) life.State = state;
        var sim = new MascotSimulation(c, new SpriteCatalog(Manifest), seed: 42, life: life);
        sim.UpdateTerrain(Terrain.Build([Screen], windows ?? [], 200));
        sim.Place(new PointD(300, 80));
        return sim;
    }

    private static LifeState Hungry() => new(55, 10, 80, 20, 60, 50);

    /// <summary>条件を満たすまで進める（最大 seconds 秒）。満たしたら true。</summary>
    private static bool Run(MascotSimulation sim, double seconds, Func<bool>? until = null)
    {
        for (int i = 0; i < (int)(seconds * 30); i++)
        {
            sim.Step(1.0 / 30);
            if (until?.Invoke() == true) return true;
        }
        return false;
    }

    [Fact]
    public void EatsLunchAtTheDesk()
    {
        var sim = MakeSim(735, Hungry());
        int desk = sim.World.Add(ObjectKind.Desk, new PointD(900, 80), sim.Terrain);
        int food = sim.World.Add(ObjectKind.Meat, new PointD(900, 300), sim.Terrain);
        var poses = new HashSet<Pose>();
        Assert.True(Run(sim, 120, () => { poses.Add(sim.GetSnapshot().Pose); return sim.Life.Done.Contains(LifeEvent.Lunch); }));
        Assert.Superset(new HashSet<Pose> { Pose.Walk, Pose.Sit, Pose.Eat, Pose.Chew }, poses);
        Assert.Equal(900, sim.Position.X, 0);                 // 机の後ろに座った
        Assert.True(sim.World.Get(food)!.Consumed);
        Assert.True(sim.Life.State.Hunger < 20);
        Assert.True(sim.Life.State.Fullness > 40);
        Assert.Equal(Pose.EatFinished, sim.GetSnapshot().Pose);
        Run(sim, 6);
        Assert.Null(sim.World.Get(food));                     // 空のお皿は片付く
        Assert.NotNull(sim.World.Get(desk));
    }

    [Fact]
    public void PreparesBreakfastWhenNothingIsOut()
    {
        var sim = MakeSim(430, Hungry());
        bool prepared = false;
        Assert.True(Run(sim, 90, () =>
        {
            if (sim.Activity == Activity.PrepareMeal) prepared = true;
            return sim.Life.Done.Contains(LifeEvent.Breakfast);
        }));
        Assert.True(prepared);
        Assert.True(sim.Life.State.Hunger < 30);
        // ご飯は 2 人前なので 1 人前残る
        var rice = sim.World.Objects.First(o => o.Kind == ObjectKind.Rice);
        Assert.Equal(1, rice.ServingsLeft);
        Assert.True(rice.PreparedBySuzu);
    }

    [Fact]
    public void SkipsMealWhenFull()
    {
        var sim = MakeSim(735, new LifeState(20, 90, 80, 20, 60, 50));
        int food = sim.World.Add(ObjectKind.Rice, new PointD(600, 80), sim.Terrain);
        Run(sim, 10);
        Assert.Contains(LifeEvent.Lunch, sim.Life.Done);
        Assert.Equal(2, sim.World.Get(food)!.ServingsLeft);
        Assert.NotEqual(Activity.Eat, sim.Activity);
    }

    [Fact]
    public void EatsFoundFoodOffScheduleWhenHungry()
    {
        var sim = MakeSim(600, new LifeState(75, 5, 80, 20, 60, 50));
        int food = sim.World.Add(ObjectKind.Sushi, new PointD(700, 80), sim.Terrain);
        sim.NoticeFood(food);
        Assert.Equal(Pose.Interested, sim.GetSnapshot().Pose);
        Assert.True(Run(sim, 90, () => sim.World.Get(food)?.Consumed ?? true));
        Assert.True(sim.Life.State.Hunger < 40);
    }

    [Fact]
    public void IgnoresFoodWhenNotHungry()
    {
        var sim = MakeSim(600, new LifeState(5, 60, 80, 20, 60, 0));
        int food = sim.World.Add(ObjectKind.Rice, new PointD(700, 80), sim.Terrain);
        Run(sim, 30);
        Assert.Equal(2, sim.World.Get(food)!.ServingsLeft);
    }

    private static (MascotSimulation Sim, int Food) EatingSim()
    {
        var sim = MakeSim(735, Hungry());
        int food = sim.World.Add(ObjectKind.Cake, new PointD(420, 80), sim.Terrain);
        Assert.True(Run(sim, 60, () => sim.CurrentMealPhase == MascotSimulation.MealPhase.Eating));
        return (sim, food);
    }

    [Fact]
    public void ClickInterruptsMealAndFoodStays()
    {
        var (sim, food) = EatingSim();
        double before = sim.Life.State.Hunger;
        sim.Poke();
        Assert.Equal(Activity.React, sim.Activity);
        Assert.Null(sim.CurrentMealPhase);
        Assert.False(sim.World.IsReserved(food));             // 予約は外れる
        Assert.Equal(1, sim.World.Get(food)!.ServingsLeft);    // 食べ物は残る
        Assert.True(sim.Life.State.Hunger >= before);
        Assert.Contains(sim.DrainNotices(), n => n.Kind == MascotSimulation.NoticeKind.MealInterrupted);
        // まだお腹が空いているので、少しすると食べ直す
        Assert.True(Run(sim, 90, () => sim.World.Get(food)?.Consumed ?? true));
    }

    [Fact]
    public void DraggingInterruptsMeal()
    {
        var (sim, food) = EatingSim();
        sim.BeginDrag();
        Assert.Null(sim.CurrentMealPhase);
        Assert.False(sim.World.IsReserved(food));
        sim.DragTo(new PointD(800, 500));
        sim.EndDrag(PointD.Zero);
        Assert.Equal(1, sim.World.Get(food)!.ServingsLeft);
    }

    [Fact]
    public void MovingFoodDuringMealStopsEating()
    {
        var (sim, food) = EatingSim();
        sim.World.Move(food, new PointD(1200, 400));
        sim.Step(1.0 / 30);
        Assert.NotEqual(Activity.Eat, sim.Activity);
        Assert.Equal(1, sim.World.Get(food)!.ServingsLeft);
    }

    [Fact]
    public void DeletingFoodDuringMealStopsEating()
    {
        var (sim, food) = EatingSim();
        sim.World.Remove(food);
        sim.Step(1.0 / 30);
        Assert.NotEqual(Activity.Eat, sim.Activity);
        Assert.True(sim.Life.State.Fullness < 30);             // 食べていないので満腹にならない
    }

    [Fact]
    public void SleepsAtNightAndWakesInTheMorning()
    {
        var sim = MakeSim(1335, new LifeState(20, 30, 30, 85, 60, 50));
        Run(sim, 5);
        Assert.Equal(Activity.Sleep, sim.Activity);
        Assert.True(sim.SleepingAtNight);
        Assert.Equal(Pose.Sleep, sim.GetSnapshot().Pose);
        Assert.Equal(Emote.Sleepy, sim.GetSnapshot().Emote);
        // 眠っている間はボールにも反応しない
        sim.Ball = new Ball(new PointD(400, 200), 18);
        sim.NoticeBall();
        Assert.Equal(Activity.Sleep, sim.Activity);
        sim.Ball = null;
        bool woke = false;
        Assert.True(Run(sim, 700, () => { if (sim.Activity == Activity.WakeUp) woke = true; return woke; }));
        Assert.InRange(sim.Life.Minute, 360, 400);
        Assert.Equal(2, sim.Life.Clock.Day);
        Assert.Equal(Pose.WakeUp, sim.GetSnapshot().Pose);
        Assert.True(sim.Life.State.Energy > 90);
        Assert.True(sim.Life.State.Sleepiness < 10);
        // 起きたら身支度をする
        Assert.True(Run(sim, 240, () => sim.Activity == Activity.Groom));
    }

    [Fact]
    public void ClickWakesAtNightThenSleepsAgain()
    {
        var sim = MakeSim(1380);
        Run(sim, 3);
        Assert.Equal(Activity.Sleep, sim.Activity);
        sim.Poke();
        Assert.Equal(Activity.React, sim.Activity);
        Assert.False(sim.SleepingAtNight);
        Run(sim, 10);
        Assert.NotEqual(Activity.Sleep, sim.Activity);         // しばらくは起きている
        Assert.True(Run(sim, 40, () => sim.Activity == Activity.Sleep));   // また眠る
    }

    [Fact]
    public void NapsInTheAfternoon()
    {
        var sim = MakeSim(800, new LifeState(10, 50, 40, 60, 60, 50),
                          [LifeEvent.Groom, LifeEvent.WakeUp, LifeEvent.Breakfast, LifeEvent.Lunch]);
        Assert.True(Run(sim, 15, () => sim.Activity == Activity.Nap));
        Assert.Equal(Pose.Nap, sim.GetSnapshot().Pose);
        double sleepy = sim.Life.State.Sleepiness;
        Assert.True(Run(sim, 30, () => sim.Activity == Activity.WakeUp));
        Assert.True(sim.Life.State.Sleepiness < sleepy);
        Assert.Equal(1, sim.Life.NapsToday);
    }

    [Fact]
    public void BedtimeInterruptsWalking()
    {
        var sim = MakeSim(1310, new LifeState(10, 50, 80, 60, 60, 50),
                          Enum.GetValues<LifeEvent>().Where(e => e != LifeEvent.Bedtime).ToArray());
        sim.Force(Activity.Walk, 300);
        Assert.True(Run(sim, 120, () => sim.Activity == Activity.Sleep));
        Assert.True(sim.Life.Schedule.IsBedtime(sim.Life.Minute));
    }

    [Fact]
    public void UserDragOverridesSleep()
    {
        var sim = MakeSim(1380);
        Run(sim, 3);
        Assert.Equal(Activity.Sleep, sim.Activity);
        sim.BeginDrag();
        Assert.Equal(Activity.Dragged, sim.Activity);
        Assert.False(sim.SleepingAtNight);
    }

    [Fact]
    public void JumpsDownFromWindowToEat()
    {
        var sim = MakeSim(735, Hungry(), windows: [new WindowInfo(9, new RectD(200, 200, 500, 300))]);
        sim.Place(new PointD(400, 500));
        var g = Assert.IsType<Motion.Grounded>(sim.Motion);
        Assert.Equal(SurfaceOwner.Window(9), g.Floor.Owner);
        int food = sim.World.Add(ObjectKind.Rice, new PointD(1000, 80), sim.Terrain);
        Assert.True(Run(sim, 120, () => (sim.World.Get(food)?.ServingsLeft ?? 0) < 2));
    }

    [Fact]
    public void LifeOffKeepsOldBehavior()
    {
        var sim = new MascotSimulation(new MascotSimulation.Config { LifeEnabled = false }, new SpriteCatalog(Manifest), seed: 1);
        sim.UpdateTerrain(Terrain.Build([Screen], [], 200));
        sim.Place(new PointD(300, 80));
        double m = sim.Life.Minute;
        Run(sim, 60);
        Assert.Equal(m, sim.Life.Minute);                     // 生活の時計は進まない
        Assert.DoesNotContain(sim.Activity, new[] { Activity.Eat, Activity.Nap, Activity.PrepareMeal, Activity.Groom });
    }

    [Fact]
    public void LongRunFollowsADay()
    {
        // 30 分で 1 日の設定で丸 1 日動かすと、3 食とおやつ・睡眠・起床をひととおり行う
        var life = new LifeSystem(LifeCycleConfig.Preset(30), 9);
        var sim = new MascotSimulation(new MascotSimulation.Config { LifeEnabled = true }, new SpriteCatalog(Manifest), seed: 3, life: life);
        sim.UpdateTerrain(Terrain.Build([Screen], [], 200));
        sim.Place(new PointD(800, 80));
        sim.World.Add(ObjectKind.Desk, new PointD(1200, 80), sim.Terrain);
        var seen = new HashSet<Activity>();
        int ate = 0;
        for (int i = 0; i < 30 * 60 * 10; i++)
        {
            sim.Step(0.1);
            seen.Add(sim.Activity);
            ate += sim.DrainNotices().Count(n => n.Kind == MascotSimulation.NoticeKind.Ate);
            Assert.InRange(sim.Life.State.Hunger, 0, 100);
            Assert.InRange(sim.Life.State.Energy, 0, 100);
            Assert.NotNull(sim.Terrain.ScreenContaining(sim.Position));
        }
        Assert.Equal(2, sim.Life.Clock.Day);
        Assert.Superset(new HashSet<Activity> { Activity.Eat, Activity.Sleep, Activity.WakeUp, Activity.Groom }, seen);
        Assert.True(ate >= 3, $"ate={ate}");
    }
}

public class LifeSpriteTests
{
    [Fact]
    public void LifePosesFallBackToNearestAvailable()
    {
        var c = new SpriteCatalog(new SpriteManifest([
            new(Pose.Stand, Facing.Front, ["front"]),
            new(Pose.Sit, Facing.Front, ["sit"]),
        ]));
        Assert.Equal(["sit"], c.Resolve(Pose.Chew, Facing.Front).Frames);   // もぐもぐ → 食べる → 座る
        Assert.True(c.Resolve(Pose.Chew, Facing.Front).IsFallback);
        Assert.Equal(["front"], c.Resolve(Pose.Nap, Facing.Front).Frames);   // 昼寝 → 眠る → （なし）→ 立ち姿
        Assert.Equal(["front"], c.Resolve(Pose.Interested, Facing.Front).Frames);
    }

    [Fact]
    public void ObjectImagesAreOptional()
    {
        var m = SpriteManifest.Parse("""{"version":1,"entries":[{"pose":"stand","facing":"front","frames":["front"]}],"objects":[{"kind":"desk","frames":["obj_desk"]}]}""");
        var c = new SpriteCatalog(m);
        Assert.Equal(["obj_desk"], c.ObjectFrames(ObjectKind.Desk));
        Assert.Null(c.ObjectFrames(ObjectKind.Sushi));
        Assert.Contains(ObjectKind.Sushi, c.MissingObjects());
        Assert.Equal(["obj_desk"], c.MissingFiles(new HashSet<string> { "front" }));
    }

    [Fact]
    public void LifeActivitiesWorkWithoutAssets()
    {
        // 生活の行動は絵がなくても選ばれる（近いポーズと吹き出しで代用）
        var p = new BehaviorPlanner();
        var ctx = new BehaviorContext(0.2, 14, false, null, s => s.Pose == Pose.Stand, Life: true, HasObjects: true);
        Assert.True(p.Weight(p.Spec(Activity.Rest)!.Value, ctx, 0) > 0);
        Assert.True(p.Weight(p.Spec(Activity.Interact)!.Value, ctx, 0) > 0);
        Assert.Equal(0, p.Weight(p.Spec(Activity.Sleep)!.Value, ctx, 0));   // 夜の睡眠は予定で決まる
        Assert.Equal(0, p.Weight(p.Spec(Activity.Rest)!.Value, ctx with { Life = false }, 0));
    }
}
