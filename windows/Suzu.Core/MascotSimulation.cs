namespace Suzu.Core;

/// <summary>鈴の物理的な状態</summary>
public abstract record Motion
{
    public sealed record Grounded(Floor Floor) : Motion;
    public sealed record Falling(PointD Velocity) : Motion;
    public sealed record Dragged : Motion { public static readonly Dragged Instance = new(); }
    public sealed record Climbing(Wall Wall, double TargetY) : Motion;
    public sealed record Hanging(Floor Floor, WallSide Side) : Motion;
}

/// <summary>
/// 鈴の状態（行動・物理・表情）を進める中核。Windows API に依存せず、テストから直接動かせる。
/// Position は「両足の中心」を y 上向きのグローバル座標で表す。
/// （macOS 版 Sources/SuzuCore/MascotSimulation.swift の移植）
/// </summary>
public sealed class MascotSimulation
{
    public sealed class Config
    {
        public double WalkSpeed { get; set; } = 42;
        public double ClimbSpeed { get; set; } = 28;
        public double Gravity { get; set; } = 2200;
        public double MaxFallSpeed { get; set; } = 1800;
        public double BodyHeight { get; set; } = 180;
        public double BodyWidth { get; set; } = 70;
        /// <summary>素材がない行動も立ち姿＋吹き出しで試す（開発用）</summary>
        public bool AllowPlaceholders { get; set; }
        /// <summary>自律行動を止める</summary>
        public bool Paused { get; set; }
        /// <summary>
        /// 速度・重力などの倍率。Windows 版は物理ピクセルで計算するため、
        /// 表示倍率（DPI）に合わせて動きの速さをそろえるのに使う。
        /// </summary>
        public double SpeedScale { get; set; } = 1;
        /// <summary>ボール遊びをする（ときどき自分でボールを出して遊ぶ）</summary>
        public bool AllowBallPlay { get; set; } = true;
        /// <summary>生活リズム（食事・睡眠・昼寝など）に従って過ごす（アプリの設定では既定でオン）</summary>
        public bool LifeEnabled { get; set; }
        /// <summary>昼寝の長さ（現実の秒）</summary>
        public double NapMin { get; set; } = 60;
        public double NapMax { get; set; } = 180;
        /// <summary>夜中に起こされてから眠りに戻るまでの秒数</summary>
        public double StayAwakeAfterWaking { get; set; } = 25;
    }

    /// <summary>食事の段階</summary>
    public enum MealPhase { Approach, SitDown, Eating, Finished }

    /// <summary>生活の出来事の種類（App 層が吹き出しを出すのに使う）</summary>
    public enum NoticeKind { GoingToSleep, WokeUp, Napping, Grooming, Preparing, StartedEating, Ate, SkippedMeal, MealInterrupted, FoundFood }

    /// <summary>生活の出来事</summary>
    public readonly record struct LifeNotice(NoticeKind Kind, ObjectKind Object = ObjectKind.Rice, bool Favorite = false, LifeEvent? Slot = null);

    private sealed class MealSession
    {
        public int FoodId;
        public int Token;
        public LifeEvent? Slot;
        public MealPhase Phase = MealPhase.Approach;
        public double PhaseLeft;
        public double EatLeft;
        public bool Biting = true;
        public Seat Seat;
    }

    public readonly record struct Snapshot(PointD Position, Pose Pose, Facing Facing, Emote Emote, Activity Activity, double BobOffset);

    public Config Cfg { get; }
    public SpriteCatalog Catalog { get; }
    public PointD Position { get; private set; } = PointD.Zero;
    public Motion Motion { get; private set; } = new Motion.Falling(PointD.Zero);
    public Activity Activity { get; private set; } = Activity.Idle;
    public Facing Facing { get; private set; } = Facing.Front;
    /// <summary>元気度（0〜1）。生活リズムがオンのときは生活状態の体力</summary>
    public double Energy => Cfg.LifeEnabled ? Life.State.EnergyRatio : _baseEnergy;
    private double _baseEnergy = 0.8;
    public Terrain Terrain { get; private set; } = Terrain.Empty;
    /// <summary>生活リズムがオフのときの時刻（オンのときは生活時計の時刻を使う）</summary>
    public Func<int> HourProvider { get; set; } = () => DateTime.Now.Hour;
    /// <summary>生活（時計・状態・家具と食べ物）</summary>
    public LifeSystem Life { get; }
    public WorldObjects World => Life.World;
    /// <summary>食事中ならその段階</summary>
    public MealPhase? CurrentMealPhase => _meal?.Phase;
    /// <summary>食べている食べ物</summary>
    public int? MealFoodId => _meal?.FoodId;
    /// <summary>夜の睡眠中</summary>
    public bool SleepingAtNight { get; private set; }
    /// <summary>今出ているボール（App 層が出し入れする）。Step で一緒に動かす。</summary>
    public Ball? Ball { get; set; }
    /// <summary>ボール遊びを始めたがボールがない（App 層がボールを出す合図）</summary>
    public bool WantsBall => Activity == Activity.PlayBall && Ball == null && Motion is Motion.Grounded;
    /// <summary>これまでに蹴った回数（表示・テスト用）</summary>
    public int Kicks { get; private set; }

    private readonly BehaviorPlanner _planner = new();
    private readonly SplitMix64 _rng;
    private double _clock;
    private double _timeLeft = 2;
    private Activity? _lastActivity;
    private double? _targetX;
    private Pose _reactionPose = Pose.Surprise;
    private Emote _reactionEmote = Emote.Surprise;
    private double _lookTimer;
    private double _walkDistance;
    private PointD? _mouse;
    private double _hoverTime;
    private (Emote Emote, double Seconds)? _transientEmote;
    private double _kickCooldown;
    /// <summary>跳び乗る先の窓と着地点</summary>
    private (Floor Floor, double LandX)? _jumpTarget;
    private bool _running;
    // 生活
    private MealSession? _meal;
    private int _mealToken;
    private double _lifeCheckTimer = 1;
    private double _stayAwakeUntil = -1;
    private bool _justAte;
    private (ObjectKind Kind, LifeEvent? Slot)? _pendingDish;
    private int? _interactTarget;
    private bool _interactLooking;
    private bool _walkingNow;
    private readonly List<LifeNotice> _notices = new();

    public MascotSimulation(Config config, SpriteCatalog catalog, ulong? seed = null, LifeSystem? life = null)
    {
        Cfg = config;
        Catalog = catalog;
        _rng = new SplitMix64(seed ?? (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Life = life ?? new LifeSystem(seed: seed);
        Life.World.BodyHeight = config.BodyHeight;
    }

    /// <summary>たまった生活の出来事を取り出す</summary>
    public List<LifeNotice> DrainNotices()
    {
        var list = _notices.ToList();
        _notices.Clear();
        return list;
    }

    private void Notice(LifeNotice n)
    {
        _notices.Add(n);
        if (_notices.Count > 10) _notices.RemoveAt(0);
    }

    private double S => Cfg.SpeedScale;

    // ---- 外部入力 ----

    public void Place(PointD p)
    {
        Position = p;
        if (Terrain.FloorBelow(p) is { } f && Math.Abs(f.Y - p.Y) < 2)
        {
            Position = p with { Y = f.Y };
            Motion = new Motion.Grounded(f);
        }
        else
        {
            Motion = new Motion.Falling(PointD.Zero);
            Activity = Activity.Falling;
        }
    }

    public void UpdateTerrain(Terrain next)
    {
        var old = Terrain;
        Terrain = next;
        // 画面の床の高さが変わった（タスクバー・Dock が出た・隠れた、全画面になった）ら、ボールと家具も一緒に動かす
        if (ScreenFloorsChanged(old, next))
        {
            Ball?.FollowScreenFloor(old, next);
            if (old.Floors.Count > 0) World.Resnap(next);
        }
        switch (Motion)
        {
            case Motion.Grounded g:
                if (Follow(g.Floor, old) is { } nf) Motion = new Motion.Grounded(nf);
                else StartFalling(PointD.Zero);
                break;
            case Motion.Hanging h:
                if (Follow(h.Floor, old) is { } hf)
                {
                    Position = new PointD(h.Side == WallSide.Left ? hf.MinX : hf.MaxX, hf.Y - Cfg.BodyHeight * 0.85);
                    Motion = new Motion.Hanging(hf, h.Side);
                }
                else StartFalling(PointD.Zero);
                break;
            case Motion.Climbing c:
                var nw = next.Walls.Where(w => w.Owner == c.Wall.Owner && w.Side == c.Wall.Side).Select(w => (Wall?)w).FirstOrDefault();
                if (nw is { } wall)
                {
                    Position = Position with { X = wall.X + (c.Wall.Side == WallSide.Left ? Cfg.BodyWidth / 2 : -Cfg.BodyWidth / 2) };
                    Motion = new Motion.Climbing(wall, Math.Min(c.TargetY, wall.MaxY - Cfg.BodyHeight));
                }
                else StartFalling(PointD.Zero);
                break;
        }
        // 落下中（隣の画面へ跳び移っている途中を含む）は着地か Step 側の救済に任せる
        if (Terrain.Screens.Count > 0 && Terrain.ScreenContaining(Position) == null && Motion is not (Motion.Dragged or Motion.Falling))
            Rescue();
    }

    internal static bool ScreenFloorsChanged(Terrain a, Terrain b) =>
        !a.Floors.Where(f => !f.Owner.IsWindow).SequenceEqual(b.Floors.Where(f => !f.Owner.IsWindow));

    /// <summary>足場が動いた・消えたときの追従。見つからなければ null（＝落下）。</summary>
    private Floor? Follow(Floor f, Terrain old)
    {
        if (!f.Owner.IsWindow)
        {
            var found = Terrain.Floors.Where(x => x.Owner == f.Owner).Select(x => (Floor?)x).FirstOrDefault();
            if (found is not { } nf) return null;
            Position = new PointD(Math.Clamp(Position.X, nf.MinX, nf.MaxX), nf.Y);
            return nf;
        }
        uint id = f.Owner.Id;
        if (!old.WindowFrames.TryGetValue(id, out var oldFrame) || !Terrain.WindowFrames.TryGetValue(id, out var newFrame))
        {
            // 初回など旧情報がない場合は同じ高さで探す
            return Terrain.FloorAt(Position.X, Position.Y, 2);
        }
        double dx = newFrame.MinX - oldFrame.MinX;
        double nx = Position.X + dx;
        var moved = Terrain.Floors.Where(x => x.Owner == f.Owner && x.Contains(nx)).Select(x => (Floor?)x).FirstOrDefault();
        if (moved is not { } mf) return null;
        Position = Motion is Motion.Hanging ? Position with { X = nx } : new PointD(nx, mf.Y);
        if (_targetX is { } tx) _targetX = tx + dx;
        return mf;
    }

    public void ObserveMouse(PointD? p) => _mouse = p;

    /// <summary>クリック</summary>
    public void Poke()
    {
        if (Activity is Activity.Dragged or Activity.Falling) return;
        // 食事中にクリックされたら中断する（食べ物は残る）
        if (Activity is Activity.Eat or Activity.PrepareMeal)
        {
            if (_meal != null) Notice(new LifeNotice(NoticeKind.MealInterrupted));
            React(Pose.Surprise, Emote.Surprise, 1.4);
            return;
        }
        if (Activity is Activity.Sleep or Activity.Doze or Activity.Nap)
        {
            if (Cfg.LifeEnabled)
            {
                // 起こされた：夜ならしばらく起きていて、また眠る
                if (SleepingAtNight) _stayAwakeUntil = _clock + Cfg.StayAwakeAfterWaking;
                Life.State.Mood = Math.Max(0, Life.State.Mood - 3);
            }
            React(Pose.Surprise, Emote.Surprise, 1.6);
            _baseEnergy = Math.Min(1, _baseEnergy + 0.15);
            return;
        }
        (Pose, Emote)[] options = [(Pose.Joy, Emote.Joy), (Pose.Surprise, Emote.Surprise), (Pose.Joy, Emote.Heart), (Pose.Troubled, Emote.Question)];
        var o = options[_rng.NextInt(options.Length)];
        React(o.Item1, o.Item2, 1.8);
    }

    public void React(Pose pose, Emote emote, double duration)
    {
        if (Motion is not Motion.Grounded) { ShowEmote(emote, duration); return; }
        _reactionPose = pose; _reactionEmote = emote;
        SetActivity(Activity.React, duration);
        Facing = Facing.Front;
    }

    public void ShowEmote(Emote e, double seconds) => _transientEmote = (e, seconds);

    /// <summary>ボールが投げられた・出てきたことに気付いて、遊び始める</summary>
    public void NoticeBall()
    {
        if (!Cfg.AllowBallPlay || Cfg.Paused || Ball == null || Motion is not Motion.Grounded) return;
        if (Activity is Activity.Sleep or Activity.Nap or Activity.Eat or Activity.PrepareMeal or Activity.WakeUp
            or Activity.PlayBall or Activity.Dragged or Activity.Falling) return;
        SetActivity(Activity.PlayBall, _rng.Range(30, 60));
        _kickCooldown = 0.4;
        ShowEmote(Emote.Joy, 1.5);
    }

    public void BeginDrag()
    {
        if (_meal != null) Notice(new LifeNotice(NoticeKind.MealInterrupted));
        if (SleepingAtNight) _stayAwakeUntil = _clock + Cfg.StayAwakeAfterWaking;
        LeaveActivity(Activity.Dragged);
        Motion = Motion.Dragged.Instance;
        Activity = Activity.Dragged;
        Facing = Facing.Front;
    }

    public void DragTo(PointD p)
    {
        if (Motion is not Motion.Dragged) return;
        Position = p;
    }

    public void EndDrag(PointD velocity)
    {
        if (Motion is not Motion.Dragged) return;
        double lim = 900 * S;
        StartFalling(new PointD(Math.Clamp(velocity.X, -lim, lim), Math.Clamp(velocity.Y, -lim, lim)));
    }

    // ---- 時間発展 ----

    public void Step(double dt)
    {
        dt = Math.Min(dt, 0.1);
        _clock += dt;
        if (_transientEmote is { } te) _transientEmote = te.Seconds - dt > 0 ? (te.Emote, te.Seconds - dt) : null;
        UpdateEnergy(dt);
        if (Life.World.BodyHeight != Cfg.BodyHeight) Life.World.BodyHeight = Cfg.BodyHeight;
        Life.World.Step(dt);
        Ball?.Step(dt, Terrain, Cfg.Gravity, S);

        switch (Motion)
        {
            case Motion.Dragged:
                return;
            case Motion.Falling fall:
            {
                var v = fall.Velocity;
                double vy = Math.Max(v.Y - Cfg.Gravity * S * dt, -Cfg.MaxFallSpeed * S);
                double vx = v.X * Math.Pow(0.6, dt);
                var prev = Position;
                Position = new PointD(Position.X + vx * dt, Position.Y + vy * dt);
                ClampToScreensHorizontally();
                if (vy <= 0 && Landing(prev, Position) is { } f)
                {
                    Position = Position with { Y = f.Y };
                    Motion = new Motion.Grounded(f);
                    bool hard = vy < -1200 * S;
                    if (hard) React(Pose.Surprise, Emote.Surprise, 1.2); else SetActivity(Activity.Idle, 1.5);
                }
                else
                {
                    Motion = new Motion.Falling(new PointD(vx, vy));
                    if (Terrain.Floors.Count > 0 && Position.Y < Terrain.Floors.Min(x => x.Y) - 400 * S) Rescue();
                }
                return;
            }
            case Motion.Climbing c:
                if (Position.Y < c.TargetY)
                {
                    Position = Position with { Y = Math.Min(c.TargetY, Position.Y + Cfg.ClimbSpeed * S * dt) };
                    _walkDistance += Cfg.ClimbSpeed * dt;
                }
                _timeLeft -= dt;
                if (_timeLeft <= 0) StartFalling(new PointD((c.Wall.Side == WallSide.Left ? 120 : -120) * S, 0));
                return;
            case Motion.Hanging h:
                _timeLeft -= dt;
                if (_timeLeft <= 0)
                {
                    if (_rng.NextBool())
                    {
                        // よじ登って戻る
                        Position = new PointD(h.Side == WallSide.Left ? h.Floor.MinX + Cfg.BodyWidth / 2 : h.Floor.MaxX - Cfg.BodyWidth / 2, h.Floor.Y);
                        Motion = new Motion.Grounded(h.Floor);
                        SetActivity(Activity.Idle, 2);
                    }
                    else StartFalling(PointD.Zero);
                }
                return;
            case Motion.Grounded g:
                StepGrounded(g.Floor, dt);
                return;
        }
    }

    private void StepGrounded(Floor floor, double dt)
    {
        if (Activity is Activity.Falling or Activity.Dragged) SetActivity(Activity.Idle, 1);
        _timeLeft -= dt;
        _walkingNow = false;
        if (CheckLifeInterrupt(floor, dt)) return;

        switch (Activity)
        {
            case Activity.Walk or Activity.GoToEdge or Activity.JumpDown or Activity.Climb or Activity.Hang or Activity.CrossScreen or Activity.JumpUp:
            {
                if (_targetX is not { } tx) { FinishActivity(); return; }
                double dir = tx > Position.X ? 1 : -1;
                Facing = dir > 0 ? Facing.Right : Facing.Left;
                double stepLen = Cfg.WalkSpeed * S * dt;
                double nx = Position.X + dir * stepLen;
                _walkDistance += Cfg.WalkSpeed * dt;
                // 床の乗り継ぎ（隣接ディスプレイ・同じ高さの足場）
                if (!floor.Contains(nx) && Activity != Activity.JumpDown)
                {
                    if (Terrain.FloorAt(nx, floor.Y) is { } next) Motion = new Motion.Grounded(next);
                    else if (Activity == Activity.CrossScreen && HopToNeighborScreen(floor, dir)) return;
                    else { Position = Position with { X = Math.Clamp(nx, floor.MinX, floor.MaxX) }; Arrive(); return; }
                }
                if (Activity == Activity.JumpDown && !floor.Contains(nx))
                {
                    Position = Position with { X = nx };
                    StartFalling(new PointD(dir * 140 * S, 260 * S));
                    return;
                }
                Position = Position with { X = nx };
                if (Math.Abs(tx - Position.X) <= stepLen) { Position = Position with { X = tx }; Arrive(); }
                // 散歩だけは時間切れで途中終了（目的地へ瞬間移動はしない）
                else if (Activity == Activity.Walk && _timeLeft <= 0) FinishActivity();
                break;
            }
            case Activity.PlayBall:
                StepPlayBall(floor, dt);
                break;
            case Activity.Eat:
                StepEat(floor, dt);
                break;
            case Activity.PrepareMeal:
                if (_timeLeft <= 0) ServeDish(floor);
                break;
            case Activity.Interact:
                StepInteract(floor, dt);
                break;
            case Activity.Sleep when SleepingAtNight:
                // 朝になったら起きる（生活リズムをオフにしたときも起きる）
                if (!Cfg.LifeEnabled || !Life.Schedule.IsBedtime(Life.Minute))
                {
                    Life.MarkDone(LifeEvent.WakeUp);
                    SetActivity(Activity.WakeUp, 3);
                    Facing = Facing.Front;
                    Notice(new LifeNotice(NoticeKind.WokeUp));
                }
                break;
            case Activity.Nap:
                if (_timeLeft <= 0) { SetActivity(Activity.WakeUp, 2.5); Facing = Facing.Front; }
                break;
            case Activity.LookAround:
                _lookTimer -= dt;
                if (_lookTimer <= 0)
                {
                    var options = new[] { Facing.Front, Facing.Right, Facing.Left, Facing.Back }
                        .Where(f => Catalog.Has(Pose.Stand, f) && f != Facing).ToArray();
                    if (options.Length > 0) Facing = options[_rng.NextInt(options.Length)];
                    _lookTimer = _rng.Range(1.0, 2.2);
                }
                if (_timeLeft <= 0) FinishActivity();
                break;
            default:
                if (Activity == Activity.Idle) TrackMouse(dt);
                if (_timeLeft <= 0) FinishActivity();
                break;
        }
    }

    /// <summary>ボールを追いかけ、届いたら蹴る。時間が来たら、ボールが止まったところで終わる。</summary>
    private void StepPlayBall(Floor floor, double dt)
    {
        _running = false;
        _kickCooldown -= dt;
        bool timeUp = _timeLeft <= 0;
        if (Ball is not { } b)
        {
            // App 層がボールを出すのを待つ（出てこなければ時間で終わる）
            if (timeUp) FinishActivity();
            return;
        }
        double dx = b.Position.X - Position.X;
        var toward = Math.Abs(dx) < Cfg.BodyWidth * 0.3 ? Facing.Front : (dx > 0 ? Facing.Right : Facing.Left);
        if (b.Held)
        {
            // つかまれている間は見上げて待つ
            Facing = Catalog.Has(Pose.Stand, toward) ? toward : Facing.Front;
            if (timeUp) FinishActivity();
            return;
        }
        double bottom = b.Position.Y - b.Radius;
        bool sameLevel = bottom >= Position.Y - 20 * S && bottom <= Position.Y + Cfg.BodyHeight * 0.5;
        double reach = Cfg.BodyWidth * 0.45 + b.Radius;
        var (lo, hi) = ReachableRange(floor);
        double margin = Cfg.BodyWidth / 2;
        double target = Math.Clamp(b.Position.X, lo + margin, Math.Max(lo + margin, hi - margin));

        if (!timeUp && sameLevel && Math.Abs(dx) <= reach && _kickCooldown <= 0)
        {
            KickBall(b, lo, hi);
        }
        else if (!timeUp && Math.Abs(target - Position.X) > reach * 0.6)
        {
            // 小走りで追いかける
            double dir = target > Position.X ? 1 : -1;
            Facing = dir > 0 ? Facing.Right : Facing.Left;
            double stepLen = Math.Min(Cfg.WalkSpeed * 1.8 * S * dt, Math.Abs(target - Position.X));
            double nx = Position.X + dir * stepLen;
            _walkDistance += stepLen / S;
            if (!floor.Contains(nx))
            {
                if (Terrain.FloorAt(nx, floor.Y) is { } next) Motion = new Motion.Grounded(next);
                else nx = Math.Clamp(nx, floor.MinX, floor.MaxX);
            }
            Position = Position with { X = nx };
            _running = true;
        }
        else
        {
            Facing = Catalog.Has(Pose.Stand, toward) ? toward : Facing.Front;
        }
        // 時間が来たら、ボールが止まるのを見届けて終わる（弾み続けても 10 秒で切り上げる）
        if (timeUp && (b.IsResting(S) || _timeLeft < -10)) FinishActivity();
    }

    private void KickBall(Ball b, double lo, double hi)
    {
        // 広い方へ蹴ることが多い（壁際で蹴り続けないように）
        double dir = _rng.NextDouble() < 0.7 ? (Position.X < (lo + hi) / 2 ? 1 : -1) : (_rng.NextBool() ? 1 : -1);
        b.Kick(new PointD(dir * _rng.Range(220, 560) * S, _rng.Range(380, 820) * S));
        Facing = dir > 0 ? Facing.Right : Facing.Left;
        _kickCooldown = 0.8;
        Kicks++;
        if (_rng.NextDouble() < 0.35) ShowEmote(_rng.NextBool() ? Emote.Joy : Emote.Heart, 1.2);
    }

    /// <summary>歩行の目的地に到着</summary>
    private void Arrive()
    {
        if (Motion is not Motion.Grounded { Floor: var f }) return;
        switch (Activity)
        {
            case Activity.Climb:
            {
                double edge = Position.X < (f.MinX + f.MaxX) / 2 ? f.MinX : f.MaxX;
                var found = Terrain.Walls.Where(w => Math.Abs(w.X - edge) < 1 && w.MinY <= f.Y + 1).Select(w => (Wall?)w).FirstOrDefault();
                if (found is not { } wall) { FinishActivity(); return; }
                double top = wall.MaxY - Cfg.BodyHeight;
                double ty = f.Y + _rng.Range(0.3, 0.8) * Math.Max(0, top - f.Y);
                Facing = wall.Side == WallSide.Left ? Facing.Left : Facing.Right;
                Motion = new Motion.Climbing(wall, ty);
                _timeLeft = Math.Max(0, ty - f.Y) / (Cfg.ClimbSpeed * S) + _rng.Range(2, 6);
                break;
            }
            case Activity.Hang:
            {
                if (!f.Owner.IsWindow) { FinishActivity(); return; }
                var side = Position.X - f.MinX < f.MaxX - Position.X ? WallSide.Left : WallSide.Right;
                Position = new PointD(side == WallSide.Left ? f.MinX : f.MaxX, f.Y - Cfg.BodyHeight * 0.85);
                Motion = new Motion.Hanging(f, side);
                Facing = Facing.Front;
                break;
            }
            case Activity.JumpUp:
                JumpUpOntoWindow(f);
                break;
            default:
                FinishActivity();
                break;
        }
    }

    /// <summary>高さの違う隣の画面の床へ跳び移る（下なら飛び降り、上ならジャンプ）。隣がなければ false。</summary>
    private bool HopToNeighborScreen(Floor floor, double dir)
    {
        if (floor.Owner.IsWindow || Terrain.ScreenById(floor.Owner.Id) is not { } s) return false;
        if (Terrain.AdjacentScreen(s, dir > 0 ? WallSide.Right : WallSide.Left) is not { } n) return false;
        if (Terrain.ScreenFloor(n) is not { } nf || nf.Width <= Cfg.BodyWidth * 2) return false;
        double inset = Cfg.BodyWidth / 2 + 40 * S;
        double landX = dir > 0 ? nf.MinX + inset : nf.MaxX - inset;
        Jump(floor, nf.Y, landX);
        Facing = dir > 0 ? Facing.Right : Facing.Left;
        return true;
    }

    /// <summary>跳び乗れる窓（今の床より上にあり、歩いて真下まで行けるもの）</summary>
    private List<(Floor Floor, double Lo, double Hi)> JumpUpCandidates(Floor f)
    {
        var (lo0, hi0) = ReachableRange(f);
        double margin = Cfg.BodyWidth / 2;
        var list = new List<(Floor, double, double)>();
        foreach (var o in Terrain.Floors)
        {
            if (!o.Owner.IsWindow || o.Y <= f.Y + 20 * S || o.Y - f.Y > Cfg.BodyHeight * 6 || o.Width < Cfg.BodyWidth * 1.5) continue;
            double lo = Math.Max(o.MinX + margin, lo0 + margin), hi = Math.Min(o.MaxX - margin, hi0 - margin);
            if (lo < hi) list.Add((o, lo, hi));
        }
        return list;
    }

    /// <summary>窓へ跳び乗る（Arrive から）。窓が動いた・消えたときは跳ばずに終わる。</summary>
    private void JumpUpOntoWindow(Floor f)
    {
        if (_jumpTarget is not { } t) { FinishActivity(); return; }
        _jumpTarget = null;
        var dest = Terrain.Floors.Where(x => x.Owner == t.Floor.Owner && x.Contains(t.LandX) && x.Y > f.Y + 20 * S)
                                 .Select(x => (Floor?)x).FirstOrDefault();
        if (dest is not { } d) { FinishActivity(); return; }
        Facing = t.LandX >= Position.X ? Facing.Right : Facing.Left;
        Jump(f, d.Y, t.LandX);
    }

    /// <summary>床から跳んで、高さ toY の床の landX に降りる</summary>
    private void Jump(Floor floor, double toY, double landX)
    {
        double g = Cfg.Gravity * S;
        double rise = toY - floor.Y;
        double peak = Math.Max(rise, 0) + 40 * S;   // 床より少し高く跳んでから降りる
        // 画面の上端より上へは行けない（頭がつかえる）ので、跳ぶ高さを抑える
        if (Terrain.ScreenInColumn(Position) is { } s)
            peak = Math.Min(peak, Math.Max(rise + 5 * S, s.VisibleFrame.MaxY - Cfg.BodyHeight - floor.Y));
        // 1 コマずつ進める計算では頂点が理論より少し低くなる（30fps で約 g/60 ぶん）ので、初速を少し足す
        double vy = Math.Sqrt(2 * g * peak) + g / 60;
        double flight = vy / g + Math.Sqrt(2 * (peak - rise) / g);
        // 空中では横速度が 0.6^t で減衰するので、その分を見込んで初速を決める
        double decay = 1 - Math.Pow(0.6, flight);
        double vx = (landX - Position.X) * -Math.Log(0.6) / Math.Max(decay, 0.05);
        StartFalling(new PointD(vx, vy));
    }

    /// <summary>スクリーンの床にいるとき、隣の画面がつながっている側</summary>
    private List<WallSide> NeighborSides(Floor f)
    {
        var sides = new List<WallSide>();
        if (f.Owner.IsWindow || Terrain.ScreenById(f.Owner.Id) is not { } s) return sides;
        foreach (var side in new[] { WallSide.Left, WallSide.Right })
            if (Terrain.AdjacentScreen(s, side) is { } n && Terrain.ScreenFloor(n) is { } nf && nf.Width > Cfg.BodyWidth * 2)
                sides.Add(side);
        return sides;
    }

    private void TrackMouse(double dt)
    {
        if (_mouse is not { } m) { _hoverTime = 0; return; }
        double dx = m.X - Position.X, dy = m.Y - Position.Y;
        bool near = Math.Abs(dx) < 260 * S && dy > -40 * S && dy < Cfg.BodyHeight + 160 * S;
        if (!near) { _hoverTime = 0; return; }
        // 鈴の上にカーソルが留まっていたら気付く
        if (Math.Abs(dx) < Cfg.BodyWidth / 2 && dy > 0 && dy < Cfg.BodyHeight)
        {
            _hoverTime += dt;
            if (_hoverTime > 1.5 && _transientEmote == null) { ShowEmote(Energy > 0.4 ? Emote.Heart : Emote.Question, 2); _hoverTime = -6; }
        }
        var want = Math.Abs(dx) < Cfg.BodyWidth ? Facing.Front : (dx > 0 ? Facing.Right : Facing.Left);
        if (Catalog.Has(Pose.Stand, want)) Facing = want;
    }

    private void FinishActivity()
    {
        _lastActivity = Activity;
        // ボール遊びは（投げてもらって始めた場合も）終わったらしばらく休む
        if (Activity == Activity.PlayBall && _planner.Spec(Activity.PlayBall) is { } ps)
            _planner.CooldownUntil[Activity.PlayBall] = _clock + ps.Cooldown;
        if (Cfg.Paused) { SetActivity(Activity.Idle, 3); return; }
        if (Motion is not Motion.Grounded { Floor: var f }) return;
        if (Cfg.LifeEnabled && DecideLife(f) is { } intent && Begin(intent, f)) return;
        _justAte = false;
        var ctx = new BehaviorContext(Energy, Cfg.LifeEnabled ? Life.Clock.Hour : HourProvider(), f.Owner.IsWindow, _lastActivity,
            s => Cfg.AllowPlaceholders || Catalog.Has(s.Pose), NeighborSides(f).Count > 0, Cfg.AllowBallPlay,
            JumpUpCandidates(f).Count > 0);
        if (Cfg.LifeEnabled)
            ctx = ctx with
            {
                Life = true, Mood = Life.State.Mood / 100, Curiosity = Life.State.Curiosity / 100,
                HasObjects = InteractCandidates(f).Count > 0,
            };
        var (a, d) = _planner.Choose(ctx, _clock, _rng);
        SetActivity(a, d);
        Prepare(a, f);
    }

    private void Prepare(Activity a, Floor f)
    {
        var (lo0, hi0) = ReachableRange(f);
        double margin = Cfg.BodyWidth / 2;
        switch (a)
        {
            case Activity.Walk:
            {
                double maxDist = _rng.Range(80, 420) * S;
                double lo = Math.Max(lo0 + margin, Position.X - maxDist);
                double hi = Math.Min(hi0 - margin, Position.X + maxDist);
                _targetX = lo < hi ? _rng.Range(lo, hi) : null;
                break;
            }
            case Activity.GoToEdge:
                _targetX = _rng.NextBool() ? lo0 + margin : hi0 - margin;
                break;
            case Activity.Climb:
            {
                // 近い方の壁へ（隣の画面とつながっている辺には壁がないので、その場合は反対側へ）
                bool HasWall(double x) => Terrain.Walls.Any(w => Math.Abs(w.X - x) < 1 && w.MinY <= f.Y + 1);
                bool toLeft = Position.X - lo0 < hi0 - Position.X;
                if (!HasWall(toLeft ? lo0 : hi0)) toLeft = !toLeft;
                _targetX = HasWall(toLeft ? lo0 : hi0) ? (toLeft ? lo0 + margin : hi0 - margin) : null;
                break;
            }
            case Activity.CrossScreen:
            {
                _targetX = null;
                var sides = NeighborSides(f);
                if (sides.Count == 0 || Terrain.ScreenById(f.Owner.Id) is not { } s) break;
                var side = sides[_rng.NextInt(sides.Count)];
                if (Terrain.AdjacentScreen(s, side) is not { } n || Terrain.ScreenFloor(n) is not { } nf) break;
                double depth = _rng.Range(160, 480) * S;
                _targetX = side == WallSide.Right ? Math.Min(nf.MinX + depth, nf.MaxX - margin) : Math.Max(nf.MaxX - depth, nf.MinX + margin);
                break;
            }
            case Activity.JumpDown:
            {
                bool toLeft = Position.X - f.MinX < f.MaxX - Position.X;
                _targetX = toLeft ? f.MinX - Cfg.BodyWidth : f.MaxX + Cfg.BodyWidth;
                break;
            }
            case Activity.Hang:
            {
                bool toLeft = Position.X - f.MinX < f.MaxX - Position.X;
                _targetX = toLeft ? f.MinX + margin : f.MaxX - margin;
                break;
            }
            case Activity.TurnAway:
                if (Catalog.Has(Pose.Stand, Facing.Back)) Facing = Facing.Back;
                break;
            case Activity.JumpUp:
            {
                // 窓を 1 つ選び、その真下（少し手前）まで歩いてから跳ぶ
                _targetX = null;
                _jumpTarget = null;
                var cands = JumpUpCandidates(f);
                if (cands.Count == 0) break;
                var c = cands[_rng.NextInt(cands.Count)];
                double landX = _rng.Range(c.Lo, c.Hi);
                double side = Position.X < landX ? -1 : 1;
                _targetX = Math.Clamp(landX + side * Cfg.BodyWidth * 0.6, lo0 + margin, Math.Max(lo0 + margin, hi0 - margin));
                _jumpTarget = (c.Floor, landX);
                break;
            }
            case Activity.PlayBall:
                _targetX = null;
                _kickCooldown = 0.6;
                ShowEmote(Emote.Joy, 1.5);
                break;
            case Activity.Interact:
            {
                // 置いてある物（食べ物を優先）を 1 つ選んで、隣まで見に行く
                _targetX = null;
                var cands = InteractCandidates(f);
                var foods = cands.Where(o => o.Kind.IsFood()).ToList();
                var pool = foods.Count > 0 ? foods : cands;
                if (pool.Count == 0) break;
                var o = pool[_rng.NextInt(pool.Count)];
                double w = o.Kind.Size(Cfg.BodyHeight).Width;
                double side = Position.X <= o.X ? -1 : 1;
                _targetX = Math.Clamp(o.X + side * (w / 2 + Cfg.BodyWidth * 0.5), lo0 + margin, Math.Max(lo0 + margin, hi0 - margin));
                _interactTarget = o.Id;
                _interactLooking = false;
                break;
            }
            case Activity.Idle or Activity.Sit or Activity.Sleep or Activity.Doze or Activity.Stretch or Activity.Joy or Activity.Rest:
                Facing = Facing.Front;
                break;
            default:
                _targetX = null;
                break;
        }
        if (a == Activity.LookAround) _lookTimer = 0;
    }

    /// <summary>同じ高さで連続している床をまとめた歩行可能範囲</summary>
    private (double Lo, double Hi) ReachableRange(Floor f)
    {
        double lo = f.MinX, hi = f.MaxX;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var o in Terrain.Floors)
            {
                if (Math.Abs(o.Y - f.Y) >= 1) continue;
                if (o.MaxX >= lo - 1 && o.MinX < lo) { lo = o.MinX; changed = true; }
                if (o.MinX <= hi + 1 && o.MaxX > hi) { hi = o.MaxX; changed = true; }
            }
        }
        return (lo, hi);
    }

    private void SetActivity(Activity a, double duration)
    {
        LeaveActivity(a);
        Activity = a;
        _timeLeft = duration;
        if (a is not (Activity.Walk or Activity.GoToEdge or Activity.JumpDown or Activity.Climb or Activity.Hang or Activity.CrossScreen or Activity.JumpUp)) _targetX = null;
    }

    private void StartFalling(PointD v)
    {
        LeaveActivity(Activity.Falling);
        Motion = new Motion.Falling(v);
        Activity = Activity.Falling;
        _targetX = null;
    }

    private Floor? Landing(PointD a, PointD b)
    {
        Floor? best = null;
        foreach (var f in Terrain.Floors)
            if (f.Contains(b.X) && f.Y <= a.Y + 0.5 && f.Y >= b.Y && (best is null || f.Y > best.Value.Y)) best = f;
        return best;
    }

    private void ClampToScreensHorizontally()
    {
        // 隣の画面とつながっている辺は素通りできる
        if (Terrain.ScreenInColumn(Position) is not { } screen) return;
        double half = Cfg.BodyWidth / 2;
        var v = screen.VisibleFrame;
        double lo = Terrain.AdjacentScreen(screen, WallSide.Left) == null ? v.MinX + half : double.NegativeInfinity;
        double hi = Terrain.AdjacentScreen(screen, WallSide.Right) == null ? v.MaxX - half : double.PositiveInfinity;
        double x = Math.Min(Math.Max(Position.X, lo), hi);
        double y = Position.Y > v.MaxY - Cfg.BodyHeight ? v.MaxY - Cfg.BodyHeight : Position.Y;
        Position = new PointD(x, y);
    }

    /// <summary>画面外に出てしまったときに最寄りの画面の床に戻す</summary>
    private void Rescue()
    {
        if (Terrain.NearestScreen(Position) is not { } s) return;
        var found = Terrain.Floors.Where(x => x.Owner == SurfaceOwner.Screen(s.Id)).Select(x => (Floor?)x).FirstOrDefault();
        if (found is not { } f) return;
        Position = new PointD(Math.Min(Math.Max(Position.X, f.MinX + Cfg.BodyWidth), f.MaxX - Cfg.BodyWidth), f.Y);
        Motion = new Motion.Grounded(f);
        SetActivity(Activity.Idle, 2);
    }

    private void UpdateEnergy(double dt)
    {
        if (Cfg.LifeEnabled)
        {
            var kind = Motion switch
            {
                Motion.Grounded => Activity == Activity.Eat && _meal?.Phase == MealPhase.Approach ? LifeActivityKind.Light : Activity.LifeKind(),
                Motion.Climbing or Motion.Hanging => LifeActivityKind.Active,
                _ => LifeActivityKind.Light,
            };
            Life.Advance(dt, kind);
            return;
        }
        switch (Activity)
        {
            case Activity.Sleep:
                _baseEnergy = Math.Min(1, _baseEnergy + dt / 120);
                if (_baseEnergy >= 1 && _timeLeft > 3) _timeLeft = 3;
                break;
            case Activity.Doze or Activity.Sit:
                _baseEnergy = Math.Min(1, _baseEnergy + dt / 900);
                break;
            default:
                _baseEnergy = Math.Max(0, _baseEnergy - dt / 2700);
                break;
        }
    }

    // ---- 表示用 ----

    public Snapshot GetSnapshot()
    {
        Pose pose;
        var emote = Emote.None;
        switch (Motion)
        {
            case Motion.Falling: pose = Pose.Fall; break;
            case Motion.Dragged: pose = Pose.Dragged; emote = Emote.Surprise; break;
            case Motion.Climbing: pose = Pose.Climb; break;
            case Motion.Hanging: pose = Pose.Hang; break;
            default:
                switch (Activity)
                {
                    case Activity.Walk or Activity.GoToEdge or Activity.JumpDown or Activity.Climb or Activity.Hang or Activity.CrossScreen or Activity.JumpUp:
                        pose = _targetX == null ? Pose.Stand : Pose.Walk; break;
                    case Activity.Sit: pose = Pose.Sit; break;
                    case Activity.Sleep: pose = Pose.Sleep; emote = Emote.Sleepy; break;
                    case Activity.Doze: pose = Pose.Stand; emote = Emote.Sleepy; break;
                    case Activity.Stretch: pose = Pose.Stretch; emote = Emote.Stretch; break;
                    case Activity.Joy: pose = Pose.Joy; emote = Emote.Joy; break;
                    case Activity.React: pose = _reactionPose; emote = _reactionEmote; break;
                    case Activity.PlayBall: pose = _running ? Pose.Walk : Pose.Stand; break;
                    case Activity.Eat:
                        switch (_meal?.Phase)
                        {
                            case MealPhase.Approach: pose = _walkingNow ? Pose.Walk : Pose.Stand; break;
                            case MealPhase.SitDown: pose = Pose.Sit; break;
                            case MealPhase.Eating: pose = _meal.Biting ? Pose.Eat : Pose.Chew; emote = _meal.Biting ? Emote.None : Emote.Munch; break;
                            case MealPhase.Finished: pose = Pose.EatFinished; break;
                            default: pose = Pose.Stand; break;
                        }
                        break;
                    case Activity.PrepareMeal: pose = Pose.PrepareMeal; emote = Emote.Joy; break;
                    case Activity.Nap: pose = Pose.Nap; emote = Emote.Sleepy; break;
                    case Activity.WakeUp: pose = Pose.WakeUp; emote = Emote.Yawn; break;
                    case Activity.Groom: pose = Pose.Groom; emote = Emote.Sparkle; break;
                    case Activity.Rest: pose = Pose.Rest; break;
                    case Activity.Interact: pose = _interactLooking ? Pose.Interested : (_walkingNow ? Pose.Walk : Pose.Stand); break;
                    default: pose = Pose.Stand; break;
                }
                break;
        }
        if (_transientEmote is { } te) emote = te.Emote;
        var resolved = Catalog.Resolve(pose, Facing);
        // 揺れは基準サイズ（180pt 相当）で 2.5、実寸に合わせて拡大する
        double bob = resolved.Bob && pose == Pose.Walk ? Math.Abs(Math.Sin(_walkDistance / 14 * Math.PI)) * 2.5 * S : 0;
        return new Snapshot(Position, pose, Facing, emote, Activity, bob);
    }

    /// <summary>テスト用：現在の活動を強制する</summary>
    public void Force(Activity a, double duration = 10)
    {
        if (Motion is not Motion.Grounded { Floor: var f }) return;
        SetActivity(a, duration);
        Prepare(a, f);
    }

    // ---- 生活（食事・睡眠・昼寝・物との関わり） ----

    /// <summary>置かれた・動かされた食べ物に気付く（App 層がユーザーの操作のあとに呼ぶ）</summary>
    public void NoticeFood(int id)
    {
        if (!Cfg.LifeEnabled || Cfg.Paused || Motion is not Motion.Grounded) return;
        if (!(Activity.IsInterruptibleByLife() || Activity == Activity.React)) return;
        if (World.Get(id) is not { IsEdible: true } o || o.Kind.Food() is not { } info) return;
        Life.State.Curiosity = Math.Min(100, Life.State.Curiosity + 8);
        double dx = o.X - Position.X;
        var look = Math.Abs(dx) < Cfg.BodyWidth ? Facing.Front : (dx > 0 ? Facing.Right : Facing.Left);
        React(Pose.Interested, info.IsFavorite ? Emote.Heart : Emote.Surprise, 1.5);
        if (Catalog.Has(Pose.Stand, look)) Facing = look;
        Notice(new LifeNotice(NoticeKind.FoundFood, o.Kind, info.IsFavorite));
        _lifeCheckTimer = 0;
    }

    /// <summary>生活の用事を今すぐ始める（テスト・デバッグ用）。始められなければ false。</summary>
    public bool BeginLife(LifeIntent intent) => Motion is Motion.Grounded { Floor: var f } && Begin(intent, f);

    /// <summary>今の状況で生活の判断をする（テスト用にも公開）</summary>
    public LifeIntent? CurrentLifeIntent() => Motion is Motion.Grounded { Floor: var f } ? DecideLife(f) : null;

    private LifeIntent? DecideLife(Floor f) =>
        Life.Planner.Decide(new LifeContext(Life.Minute, Life.State, Life.Schedule, Life.Done, Life.NapsToday,
                                            ReachableFoods(f), _clock < _stayAwakeUntil, _justAte), _rng);

    /// <summary>1 秒ごと：急ぎの用事（就寝・食事）があれば、今の行動を切り上げる</summary>
    private bool CheckLifeInterrupt(Floor f, double dt)
    {
        if (!Cfg.LifeEnabled || Cfg.Paused) return false;
        _lifeCheckTimer -= dt;
        if (_lifeCheckTimer > 0) return false;
        _lifeCheckTimer = 1;
        if (!Activity.IsInterruptibleByLife() || DecideLife(f) is not { IsUrgent: true } intent) return false;
        _lastActivity = Activity;
        return Begin(intent, f);
    }

    /// <summary>用事を始める。始めなかった（食事を見送った など）ときは false。</summary>
    private bool Begin(LifeIntent intent, Floor f)
    {
        switch (intent.Kind)
        {
            case LifeIntentKind.SleepNight:
                SetActivity(Activity.Sleep, double.MaxValue);
                SleepingAtNight = true;
                Facing = Facing.Front;
                Notice(new LifeNotice(NoticeKind.GoingToSleep));
                return true;
            case LifeIntentKind.Groom:
                Life.MarkDone(LifeEvent.Groom);
                SetActivity(Activity.Groom, _rng.Range(8, 12));
                Facing = Facing.Front;
                Notice(new LifeNotice(NoticeKind.Grooming));
                return true;
            case LifeIntentKind.Eat:
                // 食べ物は画面の床か机の上にあるので、窓の上にいたら先に降りる
                if (f.Owner.IsWindow) return StartJumpDown(f);
                return BeginEat(intent.FoodId, intent.Slot, f);
            case LifeIntentKind.PrepareMeal:
                if (f.Owner.IsWindow) return StartJumpDown(f);
                SetActivity(Activity.PrepareMeal, 3);
                _pendingDish = (intent.Dish, intent.Slot);
                Facing = Facing.Front;
                Notice(new LifeNotice(NoticeKind.Preparing, intent.Dish));
                return true;
            case LifeIntentKind.SkipMeal:
                if (intent.Slot is { } slot) { Life.MarkDone(slot); Notice(new LifeNotice(NoticeKind.SkippedMeal, Slot: slot)); }
                return false;
            case LifeIntentKind.Nap:
                Life.CountNap();
                SetActivity(Activity.Nap, _rng.Range(Cfg.NapMin, Cfg.NapMax));
                Facing = Facing.Front;
                Notice(new LifeNotice(NoticeKind.Napping));
                return true;
            case LifeIntentKind.Rest:
            {
                _justAte = false;
                var spec = _planner.Spec(Activity.Rest);
                SetActivity(Activity.Rest, spec is { } r ? _rng.Range(r.MinDuration, r.MaxDuration) : 30);
                Facing = Facing.Front;
                return true;
            }
        }
        return false;
    }

    private bool StartJumpDown(Floor f)
    {
        SetActivity(Activity.JumpDown, 30);
        Prepare(Activity.JumpDown, f);
        return true;
    }

    // 食事

    private bool BeginEat(int foodId, LifeEvent? slot, Floor f)
    {
        if (World.Get(foodId) is not { } food || food.Kind.Food() is not { } info) return false;
        _mealToken++;
        if (!World.Reserve(foodId, _mealToken)) return false;
        var seat = World.SeatFor(food, Position.X, Cfg.BodyWidth);
        var (lo, hi) = ReachableRange(f);
        double margin = Cfg.BodyWidth / 2;
        seat = seat with { X = Math.Clamp(seat.X, lo + margin, Math.Max(lo + margin, hi - margin)) };
        SetActivity(Activity.Eat, 120);   // 歩いて行くのにかかる時間の上限
        _meal = new MealSession { FoodId = foodId, Token = _mealToken, Slot = slot, Seat = seat };
        if (info.IsFavorite) ShowEmote(Emote.Heart, 1.5);
        Notice(new LifeNotice(NoticeKind.StartedEating, food.Kind));
        return true;
    }

    private void StepEat(Floor f, double dt)
    {
        if (_meal is not { } m) { FinishActivity(); return; }
        // 食べ物を動かされた・消された（予約が外れた）ら中断
        if (!World.IsReserved(m.FoodId, m.Token) || World.Get(m.FoodId) is not { } food || food.Kind.Food() is not { } info)
        {
            AbortMeal(Emote.Question);
            return;
        }
        switch (m.Phase)
        {
            case MealPhase.Approach:
                if (WalkStep(m.Seat.X, f, dt, 1.2))
                {
                    // 行き止まりで届かなかった
                    if (Math.Abs(m.Seat.X - Position.X) > Cfg.BodyWidth || Math.Abs(m.Seat.FloorY - Position.Y) >= 2)
                    {
                        AbortMeal(Emote.Question);
                        return;
                    }
                    m.Phase = MealPhase.SitDown;
                    m.PhaseLeft = 0.8;
                    Facing = Facing.Front;
                }
                else if (_timeLeft <= 0) AbortMeal(Emote.Dots);
                break;
            case MealPhase.SitDown:
                m.PhaseLeft -= dt;
                if (m.PhaseLeft <= 0)
                {
                    m.Phase = MealPhase.Eating;
                    m.EatLeft = info.EatDuration;
                    m.Biting = true;
                    m.PhaseLeft = 1.0;
                }
                break;
            case MealPhase.Eating:
                m.EatLeft -= dt;
                m.PhaseLeft -= dt;
                if (m.PhaseLeft <= 0) { m.Biting = !m.Biting; m.PhaseLeft = m.Biting ? 1.0 : 1.4; }
                if (m.EatLeft <= 0)
                {
                    if (World.ConsumeServing(m.FoodId, m.Token) is not { } eaten) { AbortMeal(Emote.Question); return; }
                    Life.State.Eat(eaten, Life.Rates);
                    if (m.Slot is { } slot) Life.MarkDone(slot);
                    _justAte = true;
                    m.Phase = MealPhase.Finished;
                    m.PhaseLeft = 2.5;
                    ShowEmote(eaten.IsFavorite ? Emote.Heart : Emote.Yummy, 2.5);
                    Notice(new LifeNotice(NoticeKind.Ate, food.Kind, eaten.IsFavorite));
                }
                break;
            case MealPhase.Finished:
                m.PhaseLeft -= dt;
                if (m.PhaseLeft <= 0)
                {
                    _meal = null;
                    FinishActivity();
                }
                break;
        }
    }

    private void AbortMeal(Emote emote)
    {
        if (_meal is { } m) World.Release(m.Token);
        _meal = null;
        SetActivity(Activity.Idle, 2);
        ShowEmote(emote, 1.5);
    }

    /// <summary>用意した料理を置いて、食べ始める</summary>
    private void ServeDish(Floor f)
    {
        if (_pendingDish is not { } dish) { FinishActivity(); return; }
        _pendingDish = null;
        var (lo, hi) = ReachableRange(f);
        var p = World.PlaceForNewFood(Position, Facing, Cfg.BodyWidth, lo, hi);
        int id = World.Add(dish.Kind, p, Terrain, preparedBySuzu: true);
        if (!BeginEat(id, dish.Slot, f)) FinishActivity();
    }

    /// <summary>歩いて行ける食べ物（予約されていないもの）</summary>
    private List<FoodOption> ReachableFoods(Floor f)
    {
        var (lo, hi) = ReachableRange(f);
        var list = new List<FoodOption>();
        foreach (var o in World.EdibleFoods)
        {
            if (World.IsReserved(o.Id) || o.Kind.Food() is not { } info) continue;
            var seat = World.SeatFor(o, Position.X, Cfg.BodyWidth);
            // 窓の上にいるときは、降りれば届く画面の床の物も候補にする
            if (!f.Owner.IsWindow)
            {
                if (Math.Abs(seat.FloorY - f.Y) >= 2 || seat.X < lo - 1 || seat.X > hi + 1) continue;
            }
            else if (Terrain.ScreenInColumn(new PointD(seat.X, seat.FloorY)) != Terrain.ScreenInColumn(Position)) continue;
            list.Add(new FoodOption(o.Id, info, Math.Abs(seat.X - Position.X)));
        }
        return list;
    }

    // 物を見に行く

    private List<WorldObject> InteractCandidates(Floor f)
    {
        var (lo, hi) = ReachableRange(f);
        return World.Objects.Where(o => !o.Consumed && !World.IsReserved(o.Id) && o.X >= lo && o.X <= hi
                                        && Math.Abs((World.DeskUnder(o)?.Y ?? o.Y) - f.Y) < 2).ToList();
    }

    private void StepInteract(Floor f, double dt)
    {
        if (_interactLooking)
        {
            if (_timeLeft <= 0) FinishActivity();
            return;
        }
        if (_targetX is not { } tx || _interactTarget is not { } id || World.Get(id) is not { } o) { FinishActivity(); return; }
        if (WalkStep(tx, f, dt))
        {
            _interactLooking = true;
            _targetX = null;
            _timeLeft = _rng.Range(3, 5);
            double dx = o.X - Position.X;
            Facing = Math.Abs(dx) < Cfg.BodyWidth * 0.3 ? Facing.Front : (dx > 0 ? Facing.Right : Facing.Left);
            if (!Catalog.Has(Pose.Stand, Facing) && !Catalog.Has(Pose.Interested, Facing)) Facing = Facing.Front;
            Life.State.Curiosity = Math.Max(0, Life.State.Curiosity - 15);
            ShowEmote(o.Kind.Food()?.IsFavorite == true ? Emote.Heart : Emote.Question, 2);
        }
        else if (_timeLeft <= 0) FinishActivity();
    }

    // 共通

    /// <summary>tx へ向かって 1 コマ歩く。着いた（またはそれ以上進めない）ら true。</summary>
    private bool WalkStep(double tx, Floor floor, double dt, double speed = 1)
    {
        if (Math.Abs(tx - Position.X) < 0.5) { Position = Position with { X = tx }; return true; }
        double dir = tx > Position.X ? 1 : -1;
        Facing = dir > 0 ? Facing.Right : Facing.Left;
        double stepLen = Math.Min(Cfg.WalkSpeed * speed * S * dt, Math.Abs(tx - Position.X));
        double nx = Position.X + dir * stepLen;
        _walkDistance += stepLen / S;
        if (!floor.Contains(nx))
        {
            if (Terrain.FloorAt(nx, floor.Y) is { } next) Motion = new Motion.Grounded(next);
            else { Position = Position with { X = Math.Clamp(nx, floor.MinX, floor.MaxX) }; return true; }
        }
        Position = Position with { X = nx };
        _walkingNow = true;
        return Math.Abs(tx - Position.X) < 0.5;
    }

    /// <summary>行動が変わるときの後片付け（食事の予約を外す など）</summary>
    private void LeaveActivity(Activity next)
    {
        if (next != Activity.Eat && _meal is { } m)
        {
            World.Release(m.Token);
            _meal = null;
        }
        if (next != Activity.Sleep) SleepingAtNight = false;
        if (next != Activity.PrepareMeal) _pendingDish = null;
        if (next != Activity.Interact) { _interactTarget = null; _interactLooking = false; }
    }
}
