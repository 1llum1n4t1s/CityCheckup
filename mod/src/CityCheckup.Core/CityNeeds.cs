using System;
using System.Collections.Generic;
using System.Linq;

namespace CityCheckup.Core;

/// <summary>人の住まいや職場の場所。プレイヤーが引いた地区の中ならその名前、外なら 2 km 区画でまとめる。</summary>
public readonly struct Place
{
    public Place(int districtId, string? districtName, float x, float y, float z)
    {
        DistrictId = districtId;
        DistrictName = districtName;
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>地区を見分ける番号。地区の外なら 0。</summary>
    public int DistrictId { get; }

    public string? DistrictName { get; }

    public float X { get; }

    public float Y { get; }

    public float Z { get; }

    /// <summary>同じ場所としてまとめる単位。</summary>
    internal (int District, int CellX, int CellZ) Key => DistrictId != 0
        ? (DistrictId, 0, 0)
        : (0, (int)Math.Floor(X / JobMarket.CellSize), (int)Math.Floor(Z / JobMarket.CellSize));
}

/// <summary>
/// 街づくりの助言の元になる、通勤・学校・住宅の集計。
/// </summary>
/// <remarks>
/// 大きな街では市民の一部だけを等間隔に抜き出して数えるので、人数は重み（1 人が代表する人数）を掛けた推定値になる。
/// </remarks>
public sealed class CityNeeds
{
    /// <summary>学校の段階の数。1（小学校）〜4（大学）で、配列の 0 は使わない。</summary>
    public const int SchoolLevels = 4;

    /// <summary>片道がゲーム内の時間でこの分数以上なら「長い通勤」とみなす目安。</summary>
    public const double LongCommuteMinutes = 120;

    // ゲームの 1 日は 262144 フレームで、経路の所要時間 1 秒は 60 フレーム（WorkerSystem.GetTimeToWork と同じ換算）。
    private const double GameMinutesPerPathSecond = 60.0 * 24 * 60 / 262144;

    private readonly Dictionary<(int, int, int), HomeArea> m_Homes = new();
    private readonly double[] m_Eligible = new double[SchoolLevels + 1];
    private readonly long[] m_Seats = new long[SchoolLevels + 1];
    private readonly List<Facility>[] m_Schools = Enumerable.Range(0, SchoolLevels + 1).Select(_ => new List<Facility>()).ToArray();
    private readonly List<Facility> m_Crematoriums = new();
    private readonly Dictionary<(int, int, int), WaitingArea>[] m_Waiting =
        Enumerable.Range(0, SchoolLevels + 1).Select(_ => new Dictionary<(int, int, int), WaitingArea>()).ToArray();

    /// <summary>入居できる空きのある住宅の戸数。</summary>
    public long FreeHomes { get; set; }

    /// <summary>1 日に亡くなる人数（ゲームの統計）。まだ分からなければ 0。</summary>
    public double DeathsPerDay { get; set; }

    /// <summary>街全体の霊柩車の台数（墓地の分も含む）。</summary>
    public int Hearses { get; set; }

    /// <summary>いま出動している霊柩車の台数。</summary>
    public int HearsesInUse { get; set; }

    /// <summary>街全体の火葬の処理能力（1 日あたりの人数）。</summary>
    public double CremationsPerDay => m_Crematoriums.Sum(f => f.Capacity);

    public static double ToGameMinutes(double pathSeconds) => pathSeconds * GameMinutesPerPathSecond;

    /// <summary>働いている人 1 人（重み付き）の通勤を足す。</summary>
    /// <param name="home">住まい。</param>
    /// <param name="work">職場。市外なら null。</param>
    /// <param name="pathSeconds">ゲームが記録した直近の片道の所要時間。</param>
    /// <param name="weight">この 1 人が代表する人数。</param>
    public void AddCommute(Place home, Place? work, double pathSeconds, double weight)
    {
        // ゲームは 1 秒未満を「まだ測っていない」として扱う。
        if (!(pathSeconds >= 1))
        {
            return;
        }
        if (!m_Homes.TryGetValue(home.Key, out var area))
        {
            m_Homes[home.Key] = area = new HomeArea();
        }
        area.Center.Add(home, weight);
        area.Workers += weight;
        var minutes = ToGameMinutes(pathSeconds);
        if (minutes < LongCommuteMinutes)
        {
            return;
        }
        area.LongWorkers += weight;
        area.LongMinutes += minutes * weight;
        // 市外は、どの区画とも重ならない番号でまとめる。
        var key = work?.Key ?? (-1, 0, 0);
        if (!area.Destinations.TryGetValue(key, out var destination))
        {
            area.Destinations[key] = destination = new Destination(work?.DistrictName, work is null, key == home.Key);
        }
        destination.Workers += weight;
        if (work is { } w)
        {
            double dx = w.X - home.X;
            double dz = w.Z - home.Z;
            destination.Meters += Math.Sqrt(dx * dx + dz * dz) * weight;
        }
    }

    public void AddSchool(int level, int seats, Place at)
    {
        if (level is >= 1 and <= SchoolLevels)
        {
            m_Seats[level] += seats;
            m_Schools[level].Add(new Facility(at, seats, 0));
        }
    }

    public void AddCrematorium(double perDay, int hearses, Place at) => m_Crematoriums.Add(new Facility(at, perDay, hearses));

    /// <summary>減らしても席が対象者の <paramref name="margin"/> 倍以上残る学校。無ければ null。</summary>
    public FacilityExcess? ExcessSchools(int level, double margin) =>
        Excess(m_Schools[level], m_Eligible[level] * margin, 0, 0);

    /// <summary>減らしても処理能力が亡くなる人の、霊柩車が出動中の台数の、それぞれ <paramref name="margin"/> 倍以上残る火葬場。無ければ null。</summary>
    public FacilityExcess? ExcessCrematoriums(double margin) =>
        Excess(m_Crematoriums, DeathsPerDay * margin, Hearses, HearsesInUse * margin);

    /// <summary>
    /// 施設が 2 か所以上ある場所のうち、減らせる数がいちばん多いところを返す。
    /// </summary>
    /// <remarks>
    /// どの施設も街全体で使われるので、足りるかは街全体の能力で判断し、場所は「どこから減らすか」を示すために使う。
    /// 近くに 1 つも無い場所を作らないよう、その場所に 1 か所は残す。必要な量が分からない（0）ときは判断しない。
    /// </remarks>
    private static FacilityExcess? Excess(List<Facility> facilities, double required, int vehicles, double requiredVehicles)
    {
        if (!(required > 0))
        {
            return null;
        }
        var total = facilities.Sum(f => f.Capacity);
        FacilityExcess? best = null;
        foreach (var area in facilities.GroupBy(f => f.At.Key).Where(g => g.Count() >= 2))
        {
            var center = new Center();
            foreach (var f in area)
            {
                center.Add(f.At, 1);
            }
            var removable = 0;
            var capacityLeft = total;
            var vehiclesLeft = vehicles;
            foreach (var f in area.OrderBy(f => f.Capacity).Take(area.Count() - 1))
            {
                capacityLeft -= f.Capacity;
                vehiclesLeft -= f.Vehicles;
                if (capacityLeft < required || vehiclesLeft < requiredVehicles)
                {
                    break;
                }
                removable++;
            }
            if (removable > (best?.Removable ?? 0))
            {
                best = new FacilityExcess(center.ToPlace(), area.Count(), removable);
            }
        }
        return best;
    }

    /// <summary>在学中の人を、その段階の学校の対象として足す。</summary>
    public void AddStudent(int level, double weight)
    {
        if (level is >= 1 and <= SchoolLevels)
        {
            m_Eligible[level] += weight;
        }
    }

    /// <summary>まだ通っていない人を足す。<paramref name="expected"/> は重みに進学する見込みを掛けた人数。</summary>
    public void AddWaiting(int level, double expected, Place home)
    {
        if (level is < 1 or > SchoolLevels || !(expected > 0))
        {
            return;
        }
        m_Eligible[level] += expected;
        if (!m_Waiting[level].TryGetValue(home.Key, out var area))
        {
            m_Waiting[level][home.Key] = area = new WaitingArea();
        }
        area.People += expected;
        area.Center.Add(home, expected);
    }

    /// <summary>通勤の長い人が多い場所を、その人数の多い順に返す。</summary>
    public IReadOnlyList<CommuteNeed> LongCommutes(int limit, double minWorkers, double minShare) => m_Homes.Values
        .Where(a => a.LongWorkers >= minWorkers && a.LongWorkers >= a.Workers * minShare)
        .OrderByDescending(a => a.LongWorkers)
        .Take(limit)
        .Select(a =>
        {
            var top = a.Destinations.Values.OrderByDescending(d => d.Workers).First();
            return new CommuteNeed(a.Center.ToPlace(), a.Workers, a.LongWorkers, a.LongMinutes / a.LongWorkers, top, top.Workers / a.LongWorkers);
        })
        .ToList();

    /// <summary>段階ごとの学校の対象者・席と、通えていない人がいちばん多い場所。</summary>
    public SchoolNeed School(int level)
    {
        var top = m_Waiting[level].Values.OrderByDescending(a => a.People).FirstOrDefault();
        return new SchoolNeed(level, m_Eligible[level], m_Seats[level], top?.Center.ToPlace());
    }

    private sealed class Facility
    {
        public Facility(Place at, double capacity, int vehicles)
        {
            At = at;
            Capacity = capacity;
            Vehicles = vehicles;
        }

        public Place At { get; }

        public double Capacity { get; }

        public int Vehicles { get; }
    }

    private sealed class HomeArea
    {
        public double Workers;
        public double LongWorkers;
        public double LongMinutes;
        public readonly Center Center = new();
        public readonly Dictionary<(int, int, int), Destination> Destinations = new();
    }

    private sealed class WaitingArea
    {
        public double People;
        public readonly Center Center = new();
    }

    /// <summary>重み付きの平均位置（「見に行く」先）。</summary>
    private sealed class Center
    {
        private Place m_First;
        private double m_X;
        private double m_Y;
        private double m_Z;
        private double m_Weight;

        public void Add(Place p, double weight)
        {
            if (m_Weight == 0)
            {
                m_First = p;
            }
            m_X += p.X * weight;
            m_Y += p.Y * weight;
            m_Z += p.Z * weight;
            m_Weight += weight;
        }

        public Place ToPlace() => new(m_First.DistrictId, m_First.DistrictName, (float)(m_X / m_Weight), (float)(m_Y / m_Weight), (float)(m_Z / m_Weight));
    }
}

/// <summary>ある場所に住む、通勤の長い人の通勤先。</summary>
public sealed class Destination
{
    internal Destination(string? districtName, bool isOutsideCity, bool isHomeArea)
    {
        DistrictName = districtName;
        IsOutsideCity = isOutsideCity;
        IsHomeArea = isHomeArea;
    }

    public string? DistrictName { get; }

    public bool IsOutsideCity { get; }

    /// <summary>住まいと同じ地区（または同じ区画）か。</summary>
    public bool IsHomeArea { get; }

    public double Workers { get; internal set; }

    internal double Meters { get; set; }

    /// <summary>住まいからの直線距離の平均（m）。市外なら 0。</summary>
    public double AverageMeters => Meters / Workers;
}

/// <summary>施設が多すぎる場所。</summary>
public sealed class FacilityExcess
{
    internal FacilityExcess(Place at, int count, int removable)
    {
        At = at;
        Count = count;
        Removable = removable;
    }

    public Place At { get; }

    /// <summary>その場所にある数。</summary>
    public int Count { get; }

    /// <summary>そのうち、減らしても街全体で足りる数。</summary>
    public int Removable { get; }
}

public sealed class CommuteNeed
{
    internal CommuteNeed(Place home, double workers, double longWorkers, double averageMinutes, Destination top, double topShare)
    {
        Home = home;
        Workers = workers;
        LongWorkers = longWorkers;
        AverageMinutes = averageMinutes;
        Top = top;
        TopShare = topShare;
    }

    public Place Home { get; }

    public double Workers { get; }

    public double LongWorkers { get; }

    /// <summary>通勤の長い人の片道の平均（ゲーム内の分）。</summary>
    public double AverageMinutes { get; }

    /// <summary>通勤の長い人がいちばん多く通う先。</summary>
    public Destination Top { get; }

    /// <summary>通勤の長い人のうち <see cref="Top"/> へ通う割合。</summary>
    public double TopShare { get; }
}

public sealed class SchoolNeed
{
    internal SchoolNeed(int level, double eligible, long seats, Place? waitingMost)
    {
        Level = level;
        Eligible = eligible;
        Seats = seats;
        WaitingMost = waitingMost;
    }

    public int Level { get; }

    /// <summary>在学中の人と、進学する見込みの人の合計（ゲームの教育の情報ビューの「対象者」と同じ数え方）。</summary>
    public double Eligible { get; }

    public long Seats { get; }

    public double Shortage => Eligible - Seats;

    public Place? WaitingMost { get; }
}
