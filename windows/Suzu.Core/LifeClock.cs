namespace Suzu.Core;

/// <summary>
/// 生活サイクルの長さ（現実の何分を鈴の 1 日とするか）。
/// 初期設定は 60 分で 1 日：活動 50 分（6:00〜22:00 の 16 時間）＋夜の睡眠 10 分（22:00〜6:00 の 8 時間）。
/// （macOS 版 Sources/SuzuCore/LifeClock.swift と同じ内容）
/// </summary>
public sealed record LifeCycleConfig
{
    /// <summary>現実の何分で 1 日が進むか</summary>
    public double CycleMinutes { get; init; } = 60;
    /// <summary>そのうち夜の睡眠（22:00〜6:00）に充てる現実の分数</summary>
    public double SleepMinutes { get; init; } = 10;
    /// <summary>起床と就寝の時刻（仮想時刻・時）</summary>
    public double WakeHour { get; init; } = 6;
    public double BedHour { get; init; } = 22;

    public static readonly LifeCycleConfig Standard = new();
    /// <summary>設定画面で選べる長さ（分）。睡眠は 1/6（60 分なら 10 分）</summary>
    public static readonly double[] PresetMinutes = [30, 60, 120];
    public const double MinCycle = 10, MaxCycle = 1440;

    public static LifeCycleConfig Preset(double minutes) => new() { CycleMinutes = minutes, SleepMinutes = minutes / 6 };

    /// <summary>範囲外の値を丸めたもの（カスタム設定・保存データの読み込み用）</summary>
    public LifeCycleConfig Validated()
    {
        double cycle = double.IsFinite(CycleMinutes) ? Math.Clamp(CycleMinutes, MinCycle, MaxCycle) : 60;
        double sleep = double.IsFinite(SleepMinutes) ? SleepMinutes : cycle / 6;
        sleep = Math.Clamp(sleep, 1, cycle * 0.5);
        double wake = WakeHour is >= 0 and < 24 ? WakeHour : 6;
        double bed = BedHour is >= 0 and < 24 && BedHour != wake ? BedHour : 22;
        return new LifeCycleConfig { CycleMinutes = cycle, SleepMinutes = sleep, WakeHour = wake, BedHour = bed };
    }

    public double ActiveMinutes => CycleMinutes - SleepMinutes;
    /// <summary>起きている時間の長さ（仮想の分）。6:00〜22:00 なら 960</summary>
    internal double AwakeSpan => (BedHour - WakeHour + 24) % 24 * 60;
    internal double NightSpan => 1440 - AwakeSpan;
}

/// <summary>
/// 鈴の生活時計（LifeCycleManager）。現実の経過秒から仮想時刻を進める。
/// Phase は 1 日の中での経過（現実の秒）で、0 が起床時刻。
/// </summary>
public sealed class LifeClock
{
    public LifeCycleConfig Config { get; private set; }
    public double Phase { get; private set; }
    /// <summary>何日目か（起床時刻をまたぐたびに 1 増える）</summary>
    public int Day { get; private set; }

    public LifeClock(LifeCycleConfig? config = null, double? minuteOfDay = null, int day = 1)
    {
        Config = (config ?? LifeCycleConfig.Standard).Validated();
        Day = day;
        SetMinuteOfDay(minuteOfDay ?? Config.WakeHour * 60);
    }

    public double CycleSeconds => Config.CycleMinutes * 60;
    public double ActiveSeconds => Config.ActiveMinutes * 60;
    public double SleepSeconds => Config.SleepMinutes * 60;

    /// <summary>夜の睡眠時間帯（就寝〜起床）</summary>
    public bool IsNight => Phase >= ActiveSeconds;

    /// <summary>仮想時刻（0..1440 分未満）</summary>
    public double MinuteOfDay => MinuteFor(Phase, Config);
    public int Hour => (int)(MinuteOfDay / 60) % 24;

    internal static double MinuteFor(double phase, LifeCycleConfig c)
    {
        double active = c.ActiveMinutes * 60, sleep = c.SleepMinutes * 60;
        double offset = phase < active ? phase / active * c.AwakeSpan : c.AwakeSpan + (phase - active) / sleep * c.NightSpan;
        return (c.WakeHour * 60 + offset) % 1440;
    }

    /// <summary>仮想時刻 → Phase</summary>
    public double PhaseForMinute(double m)
    {
        var c = Config;
        double offset = (m - c.WakeHour * 60) % 1440;
        if (offset < 0) offset += 1440;
        return offset < c.AwakeSpan
            ? offset / c.AwakeSpan * ActiveSeconds
            : ActiveSeconds + (offset - c.AwakeSpan) / c.NightSpan * SleepSeconds;
    }

    /// <summary>現実の 1 秒で進む仮想の分（昼と夜で違う）</summary>
    public double VirtualMinutesPerSecond => IsNight ? Config.NightSpan / SleepSeconds : Config.AwakeSpan / ActiveSeconds;

    /// <summary>時計を進める。進めた仮想の時間（時間単位）と、日付が変わった回数を返す。</summary>
    public (double Hours, int NewDays) Advance(double seconds)
    {
        if (seconds <= 0) return (0, 0);
        double left = seconds, hours = 0;
        int days = 0;
        // 昼と夜で進み方が違うので、境目で区切って計算する
        while (left > 0)
        {
            double boundary = IsNight ? CycleSeconds : ActiveSeconds;
            double step = Math.Min(left, boundary - Phase);
            hours += step * VirtualMinutesPerSecond / 60;
            Phase += step;
            left -= step;
            if (Phase >= CycleSeconds - 1e-9) { Phase = 0; Day++; days++; }
        }
        return (hours, days);
    }

    /// <summary>仮想時刻を合わせる（日付は変えない）</summary>
    public void SetMinuteOfDay(double m) => Phase = Math.Clamp(PhaseForMinute(m), 0, CycleSeconds - 0.001);

    /// <summary>サイクルの長さを変える。仮想時刻はそのまま保つ。</summary>
    public void SetConfig(LifeCycleConfig c)
    {
        double m = MinuteOfDay;
        Config = c.Validated();
        SetMinuteOfDay(m);
    }

    /// <summary>仮想時刻 a から b まで（前向き）に、現実で何秒かかるか</summary>
    public double RealSeconds(double fromMinute, double toMinute)
    {
        double pa = PhaseForMinute(fromMinute), pb = PhaseForMinute(toMinute);
        return pb >= pa ? pb - pa : CycleSeconds - pa + pb;
    }

    /// <summary>時刻の表示用（"7:05" など）</summary>
    public string TimeText
    {
        get
        {
            int m = (int)MinuteOfDay;
            return $"{m / 60}:{m % 60:00}";
        }
    }
}

/// <summary>1 日の予定。仮想時刻（分）で表す。</summary>
public enum LifeEvent { WakeUp, Groom, Breakfast, Free, Lunch, Afternoon, Snack, Dinner, Evening, Bedtime }

public static class LifeEventExtensions
{
    /// <summary>基準の時刻（分）</summary>
    public static double BaseMinute(this LifeEvent e) => e switch
    {
        LifeEvent.WakeUp => 360,
        LifeEvent.Groom => 390,
        LifeEvent.Breakfast => 420,
        LifeEvent.Free => 540,
        LifeEvent.Lunch => 720,
        LifeEvent.Afternoon => 780,
        LifeEvent.Snack => 900,
        LifeEvent.Dinner => 1080,
        LifeEvent.Evening => 1200,
        LifeEvent.Bedtime => 1320,
        _ => 0,
    };

    public static bool IsMeal(this LifeEvent e) => e is LifeEvent.Breakfast or LifeEvent.Lunch or LifeEvent.Snack or LifeEvent.Dinner;

    /// <summary>食事の受付時間（分）：この時間を過ぎたらその食事は飛ばす</summary>
    public static double MealWindow(this LifeEvent e) => e switch
    {
        LifeEvent.Breakfast => 120,
        LifeEvent.Lunch => 90,
        LifeEvent.Snack => 60,
        LifeEvent.Dinner => 100,
        _ => 0,
    };
}

/// <summary>その日の予定時刻。日ごとに少しずらす（毎日まったく同じにならないように）が、大きくはずらさない。</summary>
public sealed class DaySchedule : IEquatable<DaySchedule>
{
    public IReadOnlyDictionary<LifeEvent, double> Minutes { get; }
    /// <summary>予定をずらす最大幅（分）</summary>
    public const double MaxJitter = 15;

    public DaySchedule(IReadOnlyDictionary<LifeEvent, double> minutes) { Minutes = minutes; }

    public static readonly DaySchedule Base = new(Enum.GetValues<LifeEvent>().ToDictionary(e => e, e => e.BaseMinute()));

    /// <summary>日付と種から決まる予定（同じ日なら何度作っても同じ）</summary>
    public static DaySchedule Make(int day, ulong seed)
    {
        var rng = new SplitMix64(unchecked(seed + (ulong)day * 0x9E3779B97F4A7C15));
        var m = new Dictionary<LifeEvent, double>();
        foreach (var e in Enum.GetValues<LifeEvent>())
        {
            double j = e switch
            {
                LifeEvent.WakeUp => rng.Range(0, 10),         // 寝坊は少しだけ
                LifeEvent.Free or LifeEvent.Afternoon or LifeEvent.Evening => 0,
                _ => rng.Range(-MaxJitter, MaxJitter),
            };
            m[e] = e.BaseMinute() + j;
        }
        return new DaySchedule(m);
    }

    public double this[LifeEvent e] => Minutes.TryGetValue(e, out var v) ? v : e.BaseMinute();

    /// <summary>今の時刻がその食事の受付時間内か</summary>
    public bool InMealWindow(LifeEvent e, double minute) => minute >= this[e] && minute < this[e] + e.MealWindow();

    /// <summary>夜の就寝時間帯か（就寝予定〜起床予定）</summary>
    public bool IsBedtime(double m) => m >= this[LifeEvent.Bedtime] || m < this[LifeEvent.WakeUp];

    public bool Equals(DaySchedule? other) =>
        other != null && Enum.GetValues<LifeEvent>().All(e => this[e] == other[e]);
    public override bool Equals(object? obj) => Equals(obj as DaySchedule);
    public override int GetHashCode() => Enum.GetValues<LifeEvent>().Aggregate(0, (h, e) => HashCode.Combine(h, this[e]));
}
