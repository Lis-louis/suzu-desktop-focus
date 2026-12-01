using System.Text.Json.Serialization;

namespace Suzu.Core;

/// <summary>デスクトップに置ける物（家具・食べ物・飲み物）</summary>
public enum ObjectKind { Desk, Chair, Sushi, Meat, Rice, Cake, Drink }

public static class ObjectKindExtensions
{
    public static readonly ObjectKind[] Foods = [ObjectKind.Sushi, ObjectKind.Meat, ObjectKind.Rice, ObjectKind.Cake, ObjectKind.Drink];

    public static FoodInfo? Food(this ObjectKind k) => FoodInfo.Catalog.TryGetValue(k, out var f) ? f : null;
    public static bool IsFood(this ObjectKind k) => k.Food() != null;
    public static bool IsFurniture(this ObjectKind k) => k is ObjectKind.Desk or ObjectKind.Chair;
    /// <summary>manifest などで使う名前（"desk" など）</summary>
    public static string RawName(this ObjectKind k) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(k.ToString());
    /// <summary>画像の名前（manifest の objects に登録すると、その画像で描く。なければ仮の絵）</summary>
    public static string ImageName(this ObjectKind k) => "obj_" + k.RawName();

    /// <summary>大きさ（鈴の身長に対する比）</summary>
    public static (double Width, double Height) Size(this ObjectKind k, double h) => k switch
    {
        ObjectKind.Desk => (h * 0.95, h * 0.42),
        ObjectKind.Chair => (h * 0.4, h * 0.5),
        ObjectKind.Drink => (h * 0.13, h * 0.2),
        ObjectKind.Cake => (h * 0.22, h * 0.17),
        _ => (h * 0.28, h * 0.15),
    };
}

/// <summary>食べ物の個性（数値とルールで判断する）</summary>
/// <param name="HungerRecovery">空腹の回復量（0〜100）</param>
/// <param name="EatDuration">1 人前を食べるのにかかる時間（現実の秒）</param>
/// <param name="Liking">好き度（0〜100。90 以上は大好物）</param>
/// <param name="Servings">何回食べられるか（1 回の食事で 1 人前）</param>
/// <param name="IsSnack">おやつ・飲み物（おやつの時間に選ばれやすい）</param>
public sealed record FoodInfo(ObjectKind Kind, string NameJa, string NameEn, double HungerRecovery, double EatDuration,
                              double Liking, int Servings, bool IsSnack)
{
    public bool IsFavorite => Liking >= 90;

    public static readonly IReadOnlyDictionary<ObjectKind, FoodInfo> Catalog = new Dictionary<ObjectKind, FoodInfo>
    {
        [ObjectKind.Sushi] = new(ObjectKind.Sushi, "お寿司", "Sushi", 45, 28, 95, 1, false),
        [ObjectKind.Meat] = new(ObjectKind.Meat, "お肉", "Steak", 50, 32, 85, 1, false),
        [ObjectKind.Rice] = new(ObjectKind.Rice, "ご飯", "Rice", 35, 24, 70, 2, false),
        [ObjectKind.Cake] = new(ObjectKind.Cake, "ケーキ", "Cake", 20, 18, 100, 1, true),
        [ObjectKind.Drink] = new(ObjectKind.Drink, "飲み物", "Drink", 8, 10, 75, 3, true),
    };
}

/// <summary>置かれている物 1 つ。X, Y は「底辺の中央」をシミュレーション座標（y 上向き）で表す。</summary>
public sealed record WorldObject
{
    public int Id { get; set; }
    public ObjectKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>残りの人前（食べ物のみ）</summary>
    public int ServingsLeft { get; set; }
    /// <summary>食べ終わって空になった</summary>
    public bool Consumed { get; set; }
    /// <summary>鈴が自分で用意した</summary>
    public bool PreparedBySuzu { get; set; }

    public WorldObject() { }
    public WorldObject(int id, ObjectKind kind, PointD position, bool preparedBySuzu = false)
    {
        Id = id; Kind = kind; X = position.X; Y = position.Y;
        ServingsLeft = kind.Food()?.Servings ?? 0;
        PreparedBySuzu = preparedBySuzu;
    }

    [JsonIgnore]
    public PointD Position
    {
        get => new(X, Y);
        set { X = value.X; Y = value.Y; }
    }

    /// <summary>まだ食べられる食べ物か</summary>
    [JsonIgnore]
    public bool IsEdible => Kind.IsFood() && !Consumed && ServingsLeft > 0;
}

/// <summary>食事のときに鈴が行く場所</summary>
/// <param name="X">鈴の足の位置（x）</param>
/// <param name="AtDesk">机で食べるか（机の後ろに座る）</param>
/// <param name="Facing">食べ物のある向き</param>
public readonly record struct Seat(double X, double FloorY, bool AtDesk, Facing Facing);

/// <summary>
/// 家具・食べ物の管理（WorldObjectManager）。配置・移動・削除・座る位置・食べ物の予約と消費を受け持つ。
/// 表示は App 層が Objects と Revision を見て行う。（macOS 版 WorldObjects.swift と同じ内容）
/// </summary>
public sealed class WorldObjects
{
    private readonly List<WorldObject> _objects = new();
    public IReadOnlyList<WorldObject> Objects => _objects;
    /// <summary>変更のたびに増える（App 層が表示を作り直す合図）</summary>
    public int Revision { get; private set; }
    private double _bodyHeight = 180;
    /// <summary>物の大きさの基準（鈴の身長）</summary>
    public double BodyHeight
    {
        get => _bodyHeight;
        set { if (value != _bodyHeight) { _bodyHeight = value; RestackFoods(); } }
    }
    private int _nextId = 1;
    /// <summary>食べ物 ID → 予約した食事の番号（同じ食べ物を 2 回食べないように）</summary>
    private readonly Dictionary<int, int> _reservations = new();
    /// <summary>空になった時刻（少ししたら片付ける）</summary>
    private readonly Dictionary<int, double> _emptiedAt = new();
    private double _clock;
    /// <summary>空になった食べ物を片付けるまでの秒数</summary>
    public double ClearEmptyAfter { get; set; } = 4;

    public WorldObject? Get(int id) => _objects.FirstOrDefault(o => o.Id == id);
    public IEnumerable<WorldObject> Desks => _objects.Where(o => o.Kind == ObjectKind.Desk);
    public IEnumerable<WorldObject> Chairs => _objects.Where(o => o.Kind == ObjectKind.Chair);
    public IEnumerable<WorldObject> EdibleFoods => _objects.Where(o => o.IsEdible);

    // ---- 置く・動かす・消す ----

    /// <summary>置く（足場に合わせて位置を整える）。食べ物は机の上に落とすと机の上に載る。</summary>
    public int Add(ObjectKind kind, PointD p, Terrain terrain, bool preparedBySuzu = false)
    {
        int id = _nextId++;
        var o = new WorldObject(id, kind, p, preparedBySuzu);
        o.Position = Snapped(o, p, terrain);
        _objects.Add(o);
        Changed();
        return id;
    }

    /// <summary>ドラッグ中の移動（足場には合わせない）。食事の予約は取り消す。机を動かすと上の食べ物も一緒に動く。</summary>
    public void Move(int id, PointD p)
    {
        if (Get(id) is not { } o) return;
        var old = o.Position;
        _reservations.Remove(id);
        o.Position = p;
        if (o.Kind == ObjectKind.Desk) ShiftFoods(old, p.X - old.X, p.Y - old.Y, id);
        Changed();
    }

    /// <summary>ドラッグを終えて置いた（足場に合わせる）</summary>
    public void Drop(int id, PointD p, Terrain terrain)
    {
        if (Get(id) is not { } o) return;
        _reservations.Remove(id);
        var old = o.Position;
        var snapped = Snapped(o, p, terrain);
        o.Position = snapped;
        if (o.Kind == ObjectKind.Desk) ShiftFoods(old, snapped.X - old.X, snapped.Y - old.Y, id);
        Changed();
    }

    public void Remove(int id)
    {
        if (_objects.RemoveAll(o => o.Id == id) == 0) return;
        _reservations.Remove(id);
        _emptiedAt.Remove(id);
        Changed();
    }

    public void RemoveAll()
    {
        _objects.Clear();
        _reservations.Clear();
        _emptiedAt.Clear();
        Changed();
    }

    /// <summary>画面の構成が変わったとき：床からずれた物を置き直す</summary>
    public void Resnap(Terrain terrain)
    {
        bool moved = false;
        foreach (var pass in new[] { false, true })
            foreach (var o in _objects.Where(o => o.Kind.IsFood() == pass))
            {
                var p = Snapped(o, o.Position, terrain);
                if (p != o.Position) { o.Position = p; moved = true; }
            }
        if (moved) Changed();
    }

    /// <summary>毎フレーム：空になった食べ物を少ししたら片付ける</summary>
    public void Step(double dt)
    {
        _clock += dt;
        var expired = _emptiedAt.Where(kv => _clock - kv.Value >= ClearEmptyAfter).Select(kv => kv.Key).ToList();
        if (expired.Count == 0) return;
        foreach (var id in expired) _emptiedAt.Remove(id);
        _objects.RemoveAll(o => expired.Contains(o.Id));
        Changed();
    }

    // ---- 机・座る位置 ----

    /// <summary>机の天板の高さ</summary>
    public double DeskTop(WorldObject desk) => desk.Y + ObjectKind.Desk.Size(BodyHeight).Height;

    public (double Lo, double Hi) DeskSpan(WorldObject desk)
    {
        double w = ObjectKind.Desk.Size(BodyHeight).Width;
        return (desk.X - w / 2, desk.X + w / 2);
    }

    /// <summary>食べ物が載っている机</summary>
    public WorldObject? DeskUnder(WorldObject food) => Desks.FirstOrDefault(d => FoodOn(food, d.Position));

    private bool FoodOn(WorldObject food, PointD deskAt)
    {
        if (!food.Kind.IsFood()) return false;
        var s = ObjectKind.Desk.Size(BodyHeight);
        return Math.Abs(food.Y - (deskAt.Y + s.Height)) < 2 && Math.Abs(food.X - deskAt.X) <= s.Width / 2 + 1;
    }

    /// <summary>机の近くの椅子（机の幅の中にある椅子）</summary>
    public WorldObject? ChairNear(WorldObject desk)
    {
        var (lo, hi) = DeskSpan(desk);
        return Chairs.Where(c => Math.Abs(c.Y - desk.Y) < 2 && c.X >= lo && c.X <= hi)
                     .OrderBy(c => Math.Abs(c.X - desk.X)).FirstOrDefault();
    }

    /// <summary>その食べ物を食べるときに鈴が行く場所。机の上なら机の後ろ（椅子があれば椅子）、床なら食べ物の隣。</summary>
    public Seat SeatFor(WorldObject food, double fromX, double bodyWidth)
    {
        if (DeskUnder(food) is { } d)
            return new Seat(ChairNear(d)?.X ?? food.X, d.Y, true, Facing.Front);
        double w = food.Kind.Size(BodyHeight).Width;
        double side = fromX <= food.X ? -1 : 1;
        return new Seat(food.X + side * (bodyWidth * 0.45 + w * 0.5), food.Y, false, side < 0 ? Facing.Right : Facing.Left);
    }

    /// <summary>鈴が自分で食べ物を出すときの置き場所：近くの机の上（なければ足元の横）</summary>
    public PointD PlaceForNewFood(PointD p, Facing facing, double bodyWidth, double lo, double hi)
    {
        var desk = Desks.Where(d => Math.Abs(d.Y - p.Y) < 2 && d.X >= lo && d.X <= hi)
                        .OrderBy(d => Math.Abs(d.X - p.X)).FirstOrDefault();
        if (desk != null)
        {
            // 先に載っている物と重ならないよう、少しずらす
            int n = EdibleFoods.Count(f => DeskUnder(f)?.Id == desk.Id);
            var (slo, shi) = DeskSpan(desk);
            double x = Math.Min(Math.Max(desk.X + (n % 3 - 1) * BodyHeight * 0.25, slo + BodyHeight * 0.15), shi - BodyHeight * 0.15);
            return new PointD(x, DeskTop(desk));
        }
        double dir = facing == Facing.Left ? -1 : 1;
        double fx = p.X + dir * bodyWidth * 0.9;
        if (fx < lo || fx > hi) fx = p.X - dir * bodyWidth * 0.9;
        return new PointD(Math.Min(Math.Max(fx, lo + bodyWidth * 0.3), hi - bodyWidth * 0.3), p.Y);
    }

    // ---- 食事の予約と消費（二重消費を防ぐ） ----

    /// <summary>食べる前に予約する。ほかの食事が予約中・食べられない物なら false。</summary>
    public bool Reserve(int id, int token)
    {
        if (Get(id) is not { IsEdible: true }) return false;
        if (_reservations.TryGetValue(id, out var t) && t != token) return false;
        _reservations[id] = token;
        return true;
    }

    public bool IsReserved(int id, int token) => _reservations.TryGetValue(id, out var t) && t == token;
    public bool IsReserved(int id) => _reservations.ContainsKey(id);

    /// <summary>予約を取り消す（食事の中断）</summary>
    public void Release(int token)
    {
        foreach (var id in _reservations.Where(kv => kv.Value == token).Select(kv => kv.Key).ToList()) _reservations.Remove(id);
    }

    /// <summary>1 人前を食べ終えた。予約した本人だけが 1 回だけ消費できる（予約はここで消える）。</summary>
    public FoodInfo? ConsumeServing(int id, int token)
    {
        if (!IsReserved(id, token) || Get(id) is not { IsEdible: true } o || o.Kind.Food() is not { } info) return null;
        _reservations.Remove(id);
        o.ServingsLeft--;
        if (o.ServingsLeft <= 0)
        {
            o.ServingsLeft = 0;
            o.Consumed = true;
            _emptiedAt[id] = _clock;
        }
        Changed();
        return info;
    }

    // ---- 保存と復元 ----

    public sealed record Saved
    {
        public List<WorldObject> Objects { get; init; } = [];
        [JsonPropertyName("nextID")]
        public int NextId { get; init; } = 1;
    }

    public Saved ToSaved() => new() { Objects = _objects.Select(o => o with { }).ToList(), NextId = _nextId };

    /// <summary>復元。空になっていた物は片付け、予約は持ち越さない。</summary>
    public void Restore(Saved s)
    {
        _objects.Clear();
        _objects.AddRange(s.Objects.Where(o => !(o.Kind.IsFood() && (o.Consumed || o.ServingsLeft <= 0))).Select(o => o with { }));
        _nextId = Math.Max(s.NextId, (_objects.Count > 0 ? _objects.Max(o => o.Id) : 0) + 1);
        _reservations.Clear();
        _emptiedAt.Clear();
        Changed();
    }

    // ---- 内部 ----

    private void Changed() => Revision++;

    /// <summary>画面の床（ウィンドウの上は動くので使わない）のうち、p の真下にある一番高いもの</summary>
    private static Floor? ScreenFloorBelow(PointD p, Terrain terrain)
    {
        var floors = terrain.Floors.Where(f => !f.Owner.IsWindow).ToList();
        var below = floors.Where(f => f.Contains(p.X) && f.Y <= p.Y + 2).OrderByDescending(f => f.Y).Select(f => (Floor?)f).FirstOrDefault();
        if (below != null) return below;
        // 画面の外に落とされたときは、いちばん近い床へ
        return floors.OrderBy(f => Dist(f, p)).Select(f => (Floor?)f).FirstOrDefault();
    }

    private static double Dist(Floor f, PointD p)
    {
        double dx = p.X < f.MinX ? f.MinX - p.X : (p.X > f.MaxX ? p.X - f.MaxX : 0);
        return dx + Math.Abs(p.Y - f.Y) * 0.5;
    }

    private PointD Snapped(WorldObject o, PointD p, Terrain terrain)
    {
        var size = o.Kind.Size(BodyHeight);
        if (o.Kind.IsFood())
        {
            // 机の上（天板より少し下に落としても載せる）
            var desk = Desks.Where(d => d.Id != o.Id && p.X >= DeskSpan(d).Lo && p.X <= DeskSpan(d).Hi && p.Y >= d.Y + 4)
                            .OrderByDescending(DeskTop).FirstOrDefault();
            if (desk != null)
            {
                var (lo, hi) = DeskSpan(desk);
                return new PointD(Math.Min(Math.Max(p.X, lo + size.Width / 2), hi - size.Width / 2), DeskTop(desk));
            }
        }
        if (ScreenFloorBelow(p, terrain) is not { } f) return p;
        double half = size.Width / 2;
        double x = f.Width > size.Width ? Math.Min(Math.Max(p.X, f.MinX + half), f.MaxX - half) : (f.MinX + f.MaxX) / 2;
        return new PointD(x, f.Y);
    }

    /// <summary>位置 deskPos にあった机の上の食べ物を、机と一緒にずらす（予約は取り消す）</summary>
    private void ShiftFoods(PointD deskPos, double dx, double dy, int deskId)
    {
        double newTop = (deskPos.Y + dy) + ObjectKind.Desk.Size(BodyHeight).Height;
        foreach (var f in _objects.Where(f => f.Id != deskId && FoodOn(f, deskPos)).ToList())
        {
            f.X += dx;
            f.Y = newTop;
            _reservations.Remove(f.Id);
        }
    }

    /// <summary>大きさが変わったとき：机の上の食べ物を新しい天板の高さに載せ直す</summary>
    private void RestackFoods()
    {
        foreach (var d in Desks)
        {
            var (lo, hi) = DeskSpan(d);
            double top = DeskTop(d);
            foreach (var f in _objects.Where(f => f.Kind.IsFood() && f.X >= lo && f.X <= hi && f.Y > d.Y + 1 && f.Y < d.Y + BodyHeight))
                f.Y = top;
        }
        Revision++;
    }
}
