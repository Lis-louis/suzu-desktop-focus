using System.Text.Json;
using System.Text.Json.Serialization;

namespace Suzu.Core;

/// <summary>
/// 鈴の生活をまとめたもの：生活時計・生活状態・その日の予定・家具と食べ物。
/// MascotSimulation が 1 つ持ち、毎フレーム進める。保存と復元もここで行う。
/// （macOS 版 Sources/SuzuCore/LifeSystem.swift と同じ内容）
/// </summary>
public sealed class LifeSystem
{
    public LifeClock Clock { get; private set; }
    public LifeState State { get; set; } = new();
    public LifeRates Rates { get; set; } = LifeRates.Standard;
    public LifePlanner Planner { get; } = new();
    public WorldObjects World { get; } = new();
    public DaySchedule Schedule { get; private set; }
    private readonly HashSet<LifeEvent> _done = new();
    /// <summary>今日すでに済ませた予定</summary>
    public IReadOnlySet<LifeEvent> Done => _done;
    public int NapsToday { get; private set; }
    /// <summary>予定のずらし方の種（保存しておき、再起動しても同じ日の予定は変わらない）</summary>
    public ulong Seed { get; private set; }

    public LifeSystem(LifeCycleConfig? config = null, ulong? seed = null)
    {
        Seed = seed ?? (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Clock = new LifeClock(config);
        Schedule = DaySchedule.Make(Clock.Day, Seed);
    }

    public double Minute => Clock.MinuteOfDay;

    /// <summary>時計と状態を進める（現実の秒）</summary>
    public void Advance(double seconds, LifeActivityKind kind)
    {
        var (hours, newDays) = Clock.Advance(seconds);
        State.Update(hours, kind, Rates);
        if (newDays > 0) StartNewDay();
    }

    public void MarkDone(LifeEvent e) => _done.Add(e);
    public void CountNap() => NapsToday++;

    private void StartNewDay()
    {
        _done.Clear();
        NapsToday = 0;
        Schedule = DaySchedule.Make(Clock.Day, Seed);
    }

    public void SetConfig(LifeCycleConfig c) => Clock.SetConfig(c);

    /// <summary>仮想時刻を合わせる（設定画面・テスト用）。時刻を戻したときは、その後の予定をまだ済んでいないことにする。</summary>
    public void SetTime(double minute)
    {
        Clock.SetMinuteOfDay(minute);
        double m = Clock.MinuteOfDay;
        double Offset(double x) => (x - Clock.Config.WakeHour * 60 + 1440) % 1440;
        _done.RemoveWhere(e => Offset(Schedule[e]) > Offset(m));
    }

    // ---- 保存と復元 ----

    public sealed record Saved
    {
        public int Version { get; init; } = 1;
        public LifeCycleConfig Config { get; init; } = LifeCycleConfig.Standard;
        public double Phase { get; init; }
        public int Day { get; init; } = 1;
        public ulong Seed { get; init; }
        public LifeState State { get; init; } = new();
        public List<LifeEvent> Done { get; init; } = [];
        public int NapsToday { get; init; }
        public WorldObjects.Saved World { get; init; } = new();
        /// <summary>保存した時刻（UNIX 秒）</summary>
        public double SavedAt { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public Saved ToSaved(DateTimeOffset now) => new()
    {
        Config = Clock.Config,
        Phase = Clock.Phase,
        Day = Clock.Day,
        Seed = Seed,
        State = State.Copy(),
        Done = Enum.GetValues<LifeEvent>().Where(_done.Contains).ToList(),
        NapsToday = NapsToday,
        World = World.ToSaved(),
        SavedAt = now.ToUnixTimeMilliseconds() / 1000.0,
    };

    public string Encode(DateTimeOffset now) => JsonSerializer.Serialize(ToSaved(now), Json);

    /// <summary>
    /// 復元する。advanceWhileClosed が true なら、閉じていた間の時間も進める（既定では止めておく）。
    /// 設定画面で選んだサイクルの長さ（config）は、保存データより優先する。
    /// </summary>
    public bool Restore(string json, DateTimeOffset now, bool advanceWhileClosed, LifeCycleConfig? config = null)
    {
        Saved? s;
        try { s = JsonSerializer.Deserialize<Saved>(json, Json); }
        catch (JsonException) { return false; }
        if (s == null) return false;
        Restore(s, now, advanceWhileClosed, config);
        return true;
    }

    public void Restore(Saved s, DateTimeOffset now, bool advanceWhileClosed, LifeCycleConfig? config = null)
    {
        Seed = s.Seed;
        var c = new LifeClock(s.Config ?? LifeCycleConfig.Standard, day: Math.Max(1, s.Day));
        c.SetMinuteOfDay(LifeClock.MinuteFor(Math.Clamp(s.Phase, 0, c.CycleSeconds - 0.001), c.Config));
        Clock = c;
        if (config != null) Clock.SetConfig(config);
        State = (s.State ?? new LifeState()).Copy();
        State.Clamp();
        _done.Clear();
        foreach (var e in s.Done ?? []) _done.Add(e);
        NapsToday = Math.Max(0, s.NapsToday);
        Schedule = DaySchedule.Make(Clock.Day, Seed);
        World.Restore(s.World ?? new WorldObjects.Saved());
        double away = now.ToUnixTimeMilliseconds() / 1000.0 - s.SavedAt;
        if (advanceWhileClosed && away > 1) SimulateAway(away);
    }

    private static readonly LifeEvent[] Meals = [LifeEvent.Breakfast, LifeEvent.Lunch, LifeEvent.Snack, LifeEvent.Dinner];

    /// <summary>閉じていた間の生活をまとめて進める（最大 7 日分）。食事の時間には食べたことにする。</summary>
    public void SimulateAway(double seconds)
    {
        double left = Math.Min(seconds, Clock.CycleSeconds * 7);
        while (left > 0)
        {
            double step = Math.Min(left, 30);
            bool night = Schedule.IsBedtime(Minute);
            Advance(step, night ? LifeActivityKind.Sleeping : LifeActivityKind.Light);
            if (!night)
            {
                foreach (var slot in Meals)
                {
                    if (_done.Contains(slot) || !Schedule.InMealWindow(slot, Minute)) continue;
                    if (State.Hunger >= (slot == LifeEvent.Snack ? Planner.SnackHunger : Planner.MealHunger))
                        State.Eat(FoodInfo.Catalog[slot == LifeEvent.Snack ? ObjectKind.Cake : ObjectKind.Rice], Rates);
                    _done.Add(slot);
                }
                if (!_done.Contains(LifeEvent.Groom) && Minute >= Schedule[LifeEvent.Groom]) _done.Add(LifeEvent.Groom);
            }
            left -= step;
        }
    }
}
