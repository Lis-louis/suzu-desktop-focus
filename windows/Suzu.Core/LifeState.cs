namespace Suzu.Core;

/// <summary>
/// 鈴の生活状態（LifeStateManager）。どれも 0〜100。
/// 感情エンジン（将来）とは分けてあり、こちらは体の状態と気分の「数値」だけを持つ。
/// （macOS 版 Sources/SuzuCore/LifeState.swift と同じ内容）
/// </summary>
public sealed record LifeState
{
    /// <summary>空腹度（高いほどお腹が空いている）</summary>
    public double Hunger { get; set; } = 35;
    /// <summary>満腹度（食べた直後に高く、時間で下がる）</summary>
    public double Fullness { get; set; } = 30;
    /// <summary>体力</summary>
    public double Energy { get; set; } = 85;
    /// <summary>眠気</summary>
    public double Sleepiness { get; set; } = 10;
    /// <summary>機嫌</summary>
    public double Mood { get; set; } = 70;
    /// <summary>好奇心</summary>
    public double Curiosity { get; set; } = 50;

    public LifeState() { }

    public LifeState(double hunger, double fullness, double energy, double sleepiness, double mood, double curiosity)
    {
        Hunger = hunger; Fullness = fullness; Energy = energy; Sleepiness = sleepiness; Mood = mood; Curiosity = curiosity;
        Clamp();
    }

    public LifeState Copy() => this with { };

    public void Clamp()
    {
        static double C(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 100) : 50;
        Hunger = C(Hunger); Fullness = C(Fullness); Energy = C(Energy);
        Sleepiness = C(Sleepiness); Mood = C(Mood); Curiosity = C(Curiosity);
    }

    /// <summary>時間経過（仮想の時間 hours）。kind は今の過ごし方。</summary>
    public void Update(double h, LifeActivityKind kind, LifeRates r)
    {
        if (h <= 0) return;
        bool asleep = kind is LifeActivityKind.Sleeping or LifeActivityKind.Napping;
        Hunger += (asleep ? r.HungerAsleep : r.HungerAwake) * h;
        Fullness -= r.FullnessDecay * h;
        switch (kind)
        {
            case LifeActivityKind.Active: Energy += r.EnergyActive * h; Sleepiness += r.SleepinessAwake * h; break;
            case LifeActivityKind.Light: Energy += r.EnergyLight * h; Sleepiness += r.SleepinessAwake * h; break;
            case LifeActivityKind.Resting: Energy += r.EnergyRest * h; Sleepiness += r.SleepinessRest * h; break;
            case LifeActivityKind.Eating: Energy += r.EnergyRest * h; Sleepiness += r.SleepinessAwake * h; break;
            case LifeActivityKind.Sleeping: Energy += r.EnergySleep * h; Sleepiness += r.SleepinessSleep * h; break;
            case LifeActivityKind.Napping: Energy += r.EnergyNap * h; Sleepiness += r.SleepinessNap * h; break;
        }
        // 機嫌：ふだんの値へゆっくり戻る。休む・遊ぶと上がり、お腹が空きすぎ・眠すぎると下がる
        Mood += (r.MoodBaseline - Mood) * Math.Min(1, r.MoodDrift * h / 100);
        if (kind is LifeActivityKind.Resting or LifeActivityKind.Napping) Mood += r.MoodRest * h;
        if (kind == LifeActivityKind.Active) Mood += r.MoodActive * h;
        if (Hunger > 70) Mood += r.MoodHungry * h;
        if (Sleepiness > 75 && !asleep) Mood += r.MoodSleepy * h;
        // 好奇心：じっとしているとたまり、動き回ると満たされる
        Curiosity += kind switch
        {
            LifeActivityKind.Active => r.CuriosityExplore * h,
            LifeActivityKind.Sleeping or LifeActivityKind.Napping => r.CuriosityIdle * 0.3 * h,
            _ => r.CuriosityIdle * h,
        };
        Clamp();
    }

    /// <summary>食べ物を 1 人前食べた</summary>
    public void Eat(FoodInfo food, LifeRates r)
    {
        Hunger -= food.HungerRecovery;
        Fullness += food.HungerRecovery * r.FullnessPerRecovery;
        Mood += food.Liking / 100 * r.MoodPerLikedMeal;
        Energy += food.HungerRecovery * r.EnergyPerRecovery;
        Clamp();
    }

    /// <summary>0〜1 に直した体力（既存の行動選択で使う）</summary>
    public double EnergyRatio => Energy / 100;
}

/// <summary>状態の変わり方を決める、今の過ごし方</summary>
public enum LifeActivityKind
{
    /// <summary>歩く・遊ぶなど</summary>
    Active,
    /// <summary>立っている・見回すなど</summary>
    Light,
    /// <summary>座る・休む</summary>
    Resting,
    Eating,
    /// <summary>夜の睡眠</summary>
    Sleeping,
    /// <summary>昼寝・うたた寝</summary>
    Napping,
}

/// <summary>状態の変化量（仮想の 1 時間あたり）。数値の調整はここに集約する。</summary>
public sealed record LifeRates
{
    public double HungerAwake { get; init; } = 8;
    public double HungerAsleep { get; init; } = 2;
    public double FullnessDecay { get; init; } = 9;
    public double EnergyActive { get; init; } = -7;
    public double EnergyLight { get; init; } = -3;
    public double EnergyRest { get; init; } = 4;
    public double EnergySleep { get; init; } = 9.5;
    public double EnergyNap { get; init; } = 25;
    public double SleepinessAwake { get; init; } = 5;
    public double SleepinessRest { get; init; } = 2;
    public double SleepinessSleep { get; init; } = -11;
    public double SleepinessNap { get; init; } = -35;
    /// <summary>機嫌のふだんの値と、そこへ戻る速さ（%/時）</summary>
    public double MoodBaseline { get; init; } = 65;
    public double MoodDrift { get; init; } = 4;
    public double MoodRest { get; init; } = 5;
    public double MoodActive { get; init; } = 3;
    public double MoodHungry { get; init; } = -6;
    public double MoodSleepy { get; init; } = -4;
    public double CuriosityIdle { get; init; } = 6;
    public double CuriosityExplore { get; init; } = -10;
    /// <summary>食べたとき：空腹の回復量に対する満腹度・体力の増え方、好き度 100 の食べ物での機嫌の上がり方</summary>
    public double FullnessPerRecovery { get; init; } = 0.9;
    public double EnergyPerRecovery { get; init; } = 0.1;
    public double MoodPerLikedMeal { get; init; } = 10;

    public static readonly LifeRates Standard = new();
}
