namespace Suzu.Core;

/// <summary>生活の用事の種類</summary>
public enum LifeIntentKind
{
    /// <summary>夜の睡眠</summary>
    SleepNight,
    /// <summary>身支度</summary>
    Groom,
    /// <summary>置いてある食べ物を食べる</summary>
    Eat,
    /// <summary>食べ物がないので自分で用意してから食べる</summary>
    PrepareMeal,
    /// <summary>食事の時間だが、お腹がいっぱいなので食べない</summary>
    SkipMeal,
    Nap,
    /// <summary>食後などに座って休む</summary>
    Rest,
}

/// <summary>
/// 生活の用事（ActivityPlanner の判断結果）。決まった台本ではなく、時刻・状態・周りの物から毎回判断する。
/// （macOS 版 LifePlanner.swift の LifeIntent と同じ内容）
/// </summary>
/// <param name="Slot">食事の予定（予定外なら null）</param>
public readonly record struct LifeIntent(LifeIntentKind Kind, int FoodId = 0, ObjectKind Dish = ObjectKind.Rice, LifeEvent? Slot = null)
{
    public static readonly LifeIntent SleepNight = new(LifeIntentKind.SleepNight);
    public static readonly LifeIntent Groom = new(LifeIntentKind.Groom);
    public static readonly LifeIntent Nap = new(LifeIntentKind.Nap);
    public static readonly LifeIntent Rest = new(LifeIntentKind.Rest);
    public static LifeIntent Eat(int foodId, LifeEvent? slot) => new(LifeIntentKind.Eat, foodId, Slot: slot);
    public static LifeIntent PrepareMeal(ObjectKind dish, LifeEvent? slot) => new(LifeIntentKind.PrepareMeal, Dish: dish, Slot: slot);
    public static LifeIntent SkipMeal(LifeEvent slot) => new(LifeIntentKind.SkipMeal, Slot: slot);

    /// <summary>今していることを切り上げてでも始める用事か</summary>
    public bool IsUrgent => Kind is LifeIntentKind.SleepNight or LifeIntentKind.Eat or LifeIntentKind.PrepareMeal or LifeIntentKind.SkipMeal;
}

/// <summary>歩いて行ける食べ物</summary>
public readonly record struct FoodOption(int Id, FoodInfo Info, double Distance);

/// <summary>判断に使う状況</summary>
public sealed record LifeContext(
    double Minute,
    LifeState State,
    DaySchedule Schedule,
    // 今日すでに済ませた予定（食事・身支度など）
    IReadOnlySet<LifeEvent> Done,
    int NapsToday = 0,
    IReadOnlyList<FoodOption>? Foods = null,
    // 夜中に起こされてから、まだ眠りに戻らない
    bool StayAwake = false,
    // 食べ終わったばかり
    bool JustAte = false);

/// <summary>
/// 生活の判断（ルールと数値による）。ここで何も返さなければ、ふだんの行動（BehaviorPlanner）から選ぶ。
/// （macOS 版 LifePlanner.swift と同じ内容）
/// </summary>
public sealed class LifePlanner
{
    /// <summary>食事の時間に食べる空腹度の下限（おやつは低め）</summary>
    public double MealHunger { get; set; } = 25;
    public double SnackHunger { get; set; } = 12;
    /// <summary>これ以上満腹なら食事の時間でも食べない</summary>
    public double FullLimit { get; set; } = 75;
    /// <summary>予定外でも食べる空腹度</summary>
    public double SpontaneousHunger { get; set; } = 60;
    /// <summary>我慢できずに自分で何か用意する空腹度</summary>
    public double StarvingHunger { get; set; } = 85;

    private static readonly LifeEvent[] Meals = [LifeEvent.Breakfast, LifeEvent.Lunch, LifeEvent.Snack, LifeEvent.Dinner];

    public LifeIntent? Decide(LifeContext c, SplitMix64 rng)
    {
        double m = c.Minute;
        var s = c.State;
        var sch = c.Schedule;
        var foods = c.Foods ?? [];
        // 1. 夜は眠る（起こされた直後を除く）。とても眠ければ少し早めに
        if (!c.StayAwake && (sch.IsBedtime(m) || (m >= sch[LifeEvent.Bedtime] - 90 && s.Sleepiness >= 95)))
            return LifeIntent.SleepNight;
        // 2. 朝の身支度
        if (!c.Done.Contains(LifeEvent.Groom) && m >= sch[LifeEvent.Groom] && m < sch[LifeEvent.Free]) return LifeIntent.Groom;
        // 3. 食事の時間
        foreach (var slot in Meals)
        {
            if (c.Done.Contains(slot) || !sch.InMealWindow(slot, m)) continue;
            double need = slot == LifeEvent.Snack ? SnackHunger : MealHunger;
            if (!(s.Hunger >= need && s.Fullness < FullLimit)) return LifeIntent.SkipMeal(slot);
            if (BestFood(foods, slot, rng) is { } f) return LifeIntent.Eat(f, slot);
            return LifeIntent.PrepareMeal(Dish(slot, rng), slot);
        }
        // 4. 予定外：お腹が空いていて食べ物があれば食べる。大好物なら少し空いていれば食べる
        var off = foods.Where(f => WantsOffSchedule(f.Info, s)).OrderByDescending(f => Score(f.Info, f.Distance, null)).ToList();
        if (off.Count > 0) return LifeIntent.Eat(off[0].Id, null);
        if (s.Hunger >= StarvingHunger && s.Fullness < 30) return LifeIntent.PrepareMeal(ObjectKind.Rice, null);
        // 5. 食後は休む
        if (c.JustAte) return LifeIntent.Rest;
        // 6. 昼寝：昼過ぎに眠い・疲れていれば。昼間でもとても眠ければ
        if (m >= sch[LifeEvent.Afternoon] && m < sch[LifeEvent.Snack] && c.NapsToday == 0 && (s.Sleepiness >= 40 || s.Energy <= 40))
            return LifeIntent.Nap;
        if (m >= sch[LifeEvent.Free] && m < sch[LifeEvent.Evening] && c.NapsToday < 2 && (s.Sleepiness >= 80 || s.Energy <= 15))
            return LifeIntent.Nap;
        return null;
    }

    internal bool WantsOffSchedule(FoodInfo f, LifeState s) =>
        (s.Hunger >= SpontaneousHunger && s.Fullness < 60) || (f.IsFavorite && s.Hunger >= 30 && s.Fullness < 50)
        || (f.Kind == ObjectKind.Drink && s.Hunger >= 20 && s.Fullness < 40);

    /// <summary>食べ物の選び方：好き度・お腹の具合・その時間に合うか・近さ</summary>
    internal static double Score(FoodInfo f, double distance, LifeEvent? slot)
    {
        double v = f.Liking * 0.5 - distance / 40;
        switch (slot)
        {
            case LifeEvent.Snack: v += f.IsSnack ? 40 : -20; break;
            case LifeEvent.Breakfast: v += f.Kind is ObjectKind.Rice or ObjectKind.Drink ? 15 : 0; break;
            case LifeEvent.Lunch or LifeEvent.Dinner: v += f.IsSnack ? -25 : f.HungerRecovery * 0.4; break;
        }
        return v;
    }

    private static int? BestFood(IReadOnlyList<FoodOption> foods, LifeEvent slot, SplitMix64 rng)
    {
        // ほとんど同点なら少しばらつかせる
        int? best = null;
        double bestScore = double.NegativeInfinity;
        foreach (var f in foods)
        {
            double sc = Score(f.Info, f.Distance, slot) + rng.Range(0, 6);
            if (sc > bestScore) { bestScore = sc; best = f.Id; }
        }
        return best;
    }

    /// <summary>自分で用意する料理</summary>
    private static ObjectKind Dish(LifeEvent slot, SplitMix64 rng)
    {
        ObjectKind[] options = slot switch
        {
            LifeEvent.Breakfast => [ObjectKind.Rice],
            LifeEvent.Snack => [ObjectKind.Cake, ObjectKind.Drink],
            LifeEvent.Dinner => [ObjectKind.Sushi, ObjectKind.Meat, ObjectKind.Meat, ObjectKind.Rice],
            _ => [ObjectKind.Rice, ObjectKind.Meat, ObjectKind.Sushi],
        };
        return options[rng.NextInt(options.Length)];
    }
}
