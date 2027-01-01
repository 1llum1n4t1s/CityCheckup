using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CityCheckup.Core;

/// <summary>
/// 負荷分析パネルに出す内容をまとめ、気づいた点（所見）を判定して JSON にする。
/// </summary>
/// <remarks>
/// 所見は「実測した値から言えること」だけにする。CPU 使用率のように mod で測っていない値は推測で書かない。
/// しきい値はゆろしてぃ（重い街）とミチャタウン（軽い街）の比較から決めた目安。
/// </remarks>
public sealed class LoadReport
{
    /// <summary>実際の速度が設定速度のこの割合を下回ったら「追いついていない」とみなす。</summary>
    public const double SlowSpeedRatio = 0.8;

    /// <summary>ひとつの依頼元が経路探しの作業量のこの割合以上なら、主な負荷として知らせる。</summary>
    public const double PathfindWorkShareWarning = 0.25;

    /// <summary>経路探し待ちで速度を絞られた時間がこの割合以上なら、遅れの主な原因とみなす。</summary>
    public const double PathfindWaitWarning = 0.2;

    /// <summary>一時停止していない時間をこの秒数以上測った区間だけで、速度を判定する。</summary>
    public const double MinMeasuredSeconds = 5;

    /// <summary>
    /// 画面がこのフレームレートを下回ると、ゲームは設定速度に追いつけない
    /// （画面 1 フレームで進めるのは「速度 × 2」までで、設定速度には毎秒「60 × 速度」が要るため）。
    /// </summary>
    public const double MinFramesPerSecond = 30;

    /// <summary>空き職場のある地区までこの距離（m）以上なら「職が遠い」とみなす。</summary>
    public const double FarJobsMeters = 4000;

    /// <summary>この人数以上の失業者がいる地区だけを「職の足りない地区」として扱う。</summary>
    public const long HotspotMinUnemployed = 1000;

    public float SelectedSpeed { get; set; }

    public float ActualSpeed { get; set; }

    public long Citizens { get; set; }

    public long HomelessHouseholds { get; set; }

    public long MovingAwayHouseholds { get; set; }

    /// <summary>直近の経路探しの集計。パネルを開いたばかりで区間が締まっていなければ null。</summary>
    public PathfindWindow? Pathfind { get; set; }

    /// <summary>直近の区間の速度の内訳（経路探し待ち・処理時間）。まだ締まっていなければ null。</summary>
    public SpeedWindow? Speed { get; set; }

    /// <summary>職と失業者の集計。まだ数えていなければ null。</summary>
    public JobMarket? Jobs { get; set; }

    /// <summary>街づくりの助言の元になる集計。まだ数えていなければ null。</summary>
    public CityNeeds? Needs { get; set; }

    /// <summary>助言の集計にかかった時間。</summary>
    public double NeedsScanMilliseconds { get; set; }

    /// <summary>直近の集計（職・世帯）にかかった時間。mod 自身の負荷を隠さず見せるため。</summary>
    public double ScanMilliseconds { get; set; }

    /// <summary>所見の文の言語（ゲームの言語設定に合わせて mod 側が設定する）。</summary>
    public UiLanguage Language { get; set; } = UiLanguage.Japanese;

    /// <summary>計測中の区間が締まるまでの残り秒数（切り上げ）。分からなければ null。</summary>
    public int? SecondsUntilWindow { get; set; }

    private string L(string japanese, string english) => Language == UiLanguage.English ? english : japanese;

    /// <summary>十分な時間を測った区間の速度。まだ無ければ null。</summary>
    private SpeedWindow? MeasuredSpeed => Speed is { RunningSeconds: >= MinMeasuredSeconds } s ? s : null;

    // 遅れの判定は、その瞬間の値ではなく区間の平均で行う（一瞬の揺れで警告が出たり消えたりしないように）。
    private bool IsSlow => MeasuredSpeed is { } s && s.AverageActualSpeed < s.AverageSelectedSpeed * SlowSpeedRatio;

    /// <summary>
    /// 総合判定。一時停止中と計測が終わる前は、問題の有無を判断できないので「原因なし」とは言わない。
    /// </summary>
    public Verdict Verdict() => VerdictFor(Findings());

    private Verdict VerdictFor(IReadOnlyList<Finding> findings)
    {
        if (SelectedSpeed <= 0)
        {
            return new Verdict(VerdictKind.Paused, L("一時停止中は速度を診断できません。ゲームを再生してください。", "Speed cannot be checked while the game is paused. Unpause the game."));
        }
        if (MeasuredSpeed is not { } s || Pathfind is null || Jobs is null)
        {
            return new Verdict(VerdictKind.Measuring, SecondsUntilWindow is { } left
                ? string.Format(CultureInfo.InvariantCulture, L("計測中です（あと約 {0} 秒）。", "Measuring (about {0} s left)."), left)
                : L("計測中です。", "Measuring."));
        }
        if (IsSlow)
        {
            var text = string.Format(
                CultureInfo.InvariantCulture,
                L("設定した速度 ×{0:0.#} に追いついていません。実際は平均 ×{1:0.00} です。", "The simulation cannot keep up with ×{0:0.#}. It averages ×{1:0.00}."),
                s.AverageSelectedSpeed, s.AverageActualSpeed);
            return new Verdict(VerdictKind.Slow, findings.Any(f => f.IsMainCause)
                ? text
                : text + L("測った範囲では主な原因を特定できませんでした。", " No main cause was identified from what was measured."));
        }
        return findings.Count > 0
            ? new Verdict(VerdictKind.Attention, L("設定どおりの速度で動いています。負荷の元になりうる点があります。", "Running at the speed you set. Some things could still add load."))
            : new Verdict(VerdictKind.Good, L("設定どおりの速度で動いています。目立った負荷の原因は見つかっていません。", "Running at the speed you set. No major cause of load was found."));
    }

    /// <summary>負荷について気づいた点。何も無ければ空（問題の有無の文は <see cref="Verdict()"/> が出す）。</summary>
    public IReadOnlyList<Finding> Findings()
    {
        var list = new List<Finding>();
        AddSpeedFindings(list);
        AddPathfindFinding(list);
        AddJobFindings(list);
        return list;
    }

    private void AddSpeedFindings(List<Finding> list)
    {
        if (SelectedSpeed > 0 && IsSlow && MeasuredSpeed is { } s)
        {
            // 遅れの原因を、ゲームが速度を落とす仕組みごとに分けて伝える。先に当てはまった方を主因にする。
            if (s.PathfindWaitShare >= PathfindWaitWarning)
            {
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("経路探しの結果待ちで、時間の {0:0}% は速度を落としています。「経路探しの作業量」が多い依頼を減らすと改善します。", "The game slowed down {0:0}% of the time to wait for pathfinding results. Reducing the requests with the most pathfinding work will help."),
                    s.PathfindWaitShare * 100), isMainCause: true));
            }
            if (s.SimFrameMilliseconds > s.SimFrameBudgetMilliseconds)
            {
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("シミュレーション 1 フレームの処理に平均 {0:0.0} ms かかり、設定速度に必要な {1:0.0} ms を超えています。街の人や物の多さで処理が重くなっています。", "A simulation frame takes {0:0.0} ms on average, more than the {1:0.0} ms this speed needs. The number of people and objects in the city makes the simulation heavy."),
                    s.SimFrameMilliseconds, s.SimFrameBudgetMilliseconds), isMainCause: list.Count == 0));
            }
            // 上の 2 つが重いと画面のフレームレートも下がるので、どちらでもないときだけ挙げる。
            // 出せる速度はおよそ「fps ÷ 30」なので、それだけで「遅い」になる低さのときだけ主因とする。
            if (list.Count == 0 && s.FramesPerSecond < MinFramesPerSecond)
            {
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("画面のフレームレートが平均 {0:0} fps と低く、街の時間を進める回数が足りません。画質の設定を下げると改善することがあります。", "The frame rate averages only {0:0} fps, which limits how often the simulation can advance. Lowering the graphics settings may help."),
                    s.FramesPerSecond), isMainCause: s.FramesPerSecond < MinFramesPerSecond * SlowSpeedRatio));
            }
        }
    }

    private void AddPathfindFinding(List<Finding> list)
    {
        if (Pathfind is { } p && p.Total.Work > 0)
        {
            // 件数ではなく、ゲームが記録している探索の作業量で、いちばん重い依頼元を示す。
            var top = p.BySource.OrderByDescending(x => x.Value.Work).First().Key;
            var share = p.WorkShare(top);
            if (share >= PathfindWorkShareWarning)
            {
                var success = p.SuccessRate(top);
                var detail = top == PathfindSource.JobSearch
                    ? string.Format(CultureInfo.InvariantCulture, L("行き先が見つかったのは {0:0}% で、見つからなかった人は繰り返し探します。", "{0:0}% find a destination, and the rest keep searching again."), success * 100)
                    : string.Format(CultureInfo.InvariantCulture, L("行き先が見つかったのは {0:0}% です。", "{0:0}% find a destination."), success * 100);
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("経路探しの作業量の {0:0}% は「{1}」です。{2}", "{0:0}% of pathfinding work is \"{1}\". {2}"),
                    share * 100, SourceLabel(top, Language), detail)));
            }
        }
    }

    private void AddJobFindings(List<Finding> list)
    {
        if (Jobs is { } jobs)
        {
            if (jobs.TotalUnemployed > jobs.TotalVacancies)
            {
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("職を探している人 {0:#,0} 人に対して、空き職場は {1:#,0} 件です。商業・工業・オフィスを増やすと職探しが減ります。", "Job seekers: {0:#,0}, but open jobs: only {1:#,0}. More commercial, industrial and office zones will reduce job searching."),
                    jobs.TotalUnemployed, jobs.TotalVacancies)));
            }
            // 地区には名前が無いので、一覧（ToJson の hotspots）と同じ順番の番号で呼ぶ。ここで見るのは一覧の先頭だけ。
            var far = jobs.Hotspots(1, HotspotMinUnemployed).FirstOrDefault(h => h.JobsReachMeters is null or >= FarJobsMeters);
            if (far is not null)
            {
                var distance = far.JobsReachMeters is { } m
                    ? string.Format(CultureInfo.InvariantCulture, L("足りない職の半分を埋める空きが約 {0:0.#} km 先まで行かないとありません", "enough open jobs to cover half of the shortage are about {0:0.#} km away"), m / 1000)
                    : L("市内の空きを全部合わせても足りない職を埋められません", "all open jobs in the city together cannot cover the shortage");
                list.Add(new Finding(string.Format(
                    CultureInfo.InvariantCulture,
                    L("地区 1（失業者 {0:#,0} 人）では、{1}。近くに職場を置くか、速い公共交通でつなぐと改善します。", "In district 1, with {0:#,0} unemployed people, {1}. Placing workplaces nearby or connecting it with fast public transport will help."),
                    far.Unemployed, distance), district: far));
            }
        }
    }

    public string ToJson(bool collecting)
    {
        var json = new JsonText().BeginObject();
        json.Key("collecting").Value(collecting);
        WriteSpeed(json);
        json.Key("citizens").Value(Citizens);
        json.Key("households").BeginObject()
            .Key("homeless").Value(HomelessHouseholds)
            .Key("movingAway").Value(MovingAwayHouseholds)
            .EndObject();
        json.Key("scanMs").Value(ScanMilliseconds);
        json.Key("adviceMs").Value(Needs is null ? double.NaN : NeedsScanMilliseconds);
        WritePathfind(json);
        WriteJobs(json);
        WriteFindings(json);
        WriteAdvice(json);
        return json.EndObject().ToString();
    }

    private void WriteSpeed(JsonText json)
    {
        json.Key("speed").BeginObject()
            .Key("selected").Value(SelectedSpeed)
            .Key("actual").Value(ActualSpeed);
        json.Key("window");
        if (Speed is { } s)
        {
            json.BeginObject()
                .Key("actual").Value(s.AverageActualSpeed)
                .Key("pathfindWait").Value(s.PathfindWaitShare)
                .Key("simFrameMs").Value(s.SimFrameMilliseconds)
                .Key("budgetMs").Value(s.SimFrameBudgetMilliseconds)
                .Key("pending").Value(s.AveragePendingRequests)
                .Key("fps").Value(s.FramesPerSecond)
                .EndObject();
        }
        else
        {
            json.Value((string?)null);
        }
        json.EndObject();
    }

    private void WritePathfind(JsonText json)
    {
        json.Key("pathfind");
        if (Pathfind is { } p)
        {
            json.BeginObject()
                .Key("perFrame").Value(p.PerFrame(p.Total.Queries))
                .Key("sources").BeginArray();
            // 作業量の多い順に並べる（件数が少なくても 1 件が重い依頼を上に出す）。
            foreach (var pair in p.BySource.Where(c => c.Value.Queries > 0).OrderByDescending(c => c.Value.Work))
            {
                json.BeginObject()
                    .Key("key").Value(PathfindSources.Key(pair.Key))
                    .Key("count").Value(pair.Value.Queries)
                    .Key("perFrame").Value(p.PerFrame(pair.Value.Queries))
                    .Key("workShare").Value(p.WorkShare(pair.Key))
                    .Key("successRate").Value(p.SuccessRate(pair.Key))
                    .EndObject();
            }
            json.EndArray().EndObject();
        }
        else
        {
            json.Value((string?)null);
        }
    }

    private void WriteJobs(JsonText json)
    {
        json.Key("jobs");
        if (Jobs is { } jobs)
        {
            json.BeginObject();
            WriteArray(json.Key("unemployed"), jobs.Unemployed);
            WriteArray(json.Key("vacancies"), jobs.Vacancies);
            WriteArray(json.Key("reachable"), jobs.ReachableVacancies());
            json.Key("commuters").Value(jobs.UnemployedCommuters);
            json.Key("hotspots").BeginArray();
            foreach (var h in jobs.Hotspots(5, HotspotMinUnemployed))
            {
                json.BeginObject()
                    .Key("unemployed").Value(h.Unemployed)
                    .Key("vacancies").Value(h.Vacancies)
                    .Key("reachKm").Value(h.JobsReachMeters is { } m ? m / 1000 : double.NaN)
                    .Key("x").Value(h.X)
                    .Key("y").Value(h.Y)
                    .Key("z").Value(h.Z)
                    .EndObject();
            }
            json.EndArray().EndObject();
        }
        else
        {
            json.Value((string?)null);
        }
    }

    private void WriteFindings(JsonText json)
    {
        var findings = Findings();
        var verdict = VerdictFor(findings);
        json.Key("verdict").BeginObject()
            .Key("kind").Value(KindKey(verdict.Kind))
            .Key("text").Value(verdict.Text)
            .EndObject();
        json.Key("findings").BeginArray();
        foreach (var f in findings)
        {
            json.BeginObject()
                .Key("main").Value(f.IsMainCause)
                .Key("text").Value(f.Text);
            WriteAt(json, f.District is { } d ? (d.X, d.Y, d.Z) : null);
            json.EndObject();
        }
        json.EndArray();
    }

    private void WriteAdvice(JsonText json)
    {
        json.Key("advice");
        if (Needs is { } needs)
        {
            json.BeginArray();
            foreach (var a in CityAdvice.Build(needs, Jobs, HomelessHouseholds, Language))
            {
                json.BeginObject()
                    .Key("title").Value(a.Title)
                    .Key("text").Value(a.Text);
                WriteAt(json, a.At is { } place ? (place.X, place.Y, place.Z) : null);
                json.EndObject();
            }
            json.EndArray();
        }
        else
        {
            json.Value((string?)null);
        }
    }

    /// <summary>「見に行く」先。無ければ null。</summary>
    private static void WriteAt(JsonText json, (float X, float Y, float Z)? at)
    {
        json.Key("at");
        if (at is { } p)
        {
            json.BeginArray().Value(p.X).Value(p.Y).Value(p.Z).EndArray();
        }
        else
        {
            json.Value((string?)null);
        }
    }

    private static string KindKey(VerdictKind kind) => kind switch
    {
        VerdictKind.Paused => "paused",
        VerdictKind.Measuring => "measuring",
        VerdictKind.Slow => "slow",
        VerdictKind.Attention => "attention",
        _ => "good",
    };

    /// <summary>所見の文に使う依頼元の表示名（mod/ui/src/i18n.ts の sources と同じ言い方にそろえる）。</summary>
    public static string SourceLabel(PathfindSource source, UiLanguage language) => language == UiLanguage.English
        ? source switch
        {
            PathfindSource.JobSearch => "Job search",
            PathfindSource.Shopping => "Shopping",
            PathfindSource.ResidentRepath => "Pedestrian rerouting",
            PathfindSource.Trips => "Trips and leisure",
            PathfindSource.School => "School search",
            PathfindSource.Home => "Home search",
            PathfindSource.ServiceDispatch => "Service vehicle dispatch",
            PathfindSource.VehicleRepath => "Vehicle rerouting",
            _ => "Other",
        }
        : source switch
    {
        PathfindSource.JobSearch => "職探し",
        PathfindSource.Shopping => "市民の買い物",
        PathfindSource.ResidentRepath => "歩行者の経路の引き直し",
        PathfindSource.Trips => "外出・レジャー",
        PathfindSource.School => "学校探し",
        PathfindSource.Home => "住まい探し",
        PathfindSource.ServiceDispatch => "サービス車両の配車",
        PathfindSource.VehicleRepath => "車両の経路の引き直し",
        _ => "その他",
    };

    private static void WriteArray(JsonText json, IEnumerable<long> values)
    {
        json.BeginArray();
        foreach (var v in values)
        {
            json.Value(v);
        }
        json.EndArray();
    }
}

/// <summary>総合判定の種類。</summary>
public enum VerdictKind
{
    /// <summary>一時停止中（速度は判断できない）。</summary>
    Paused,

    /// <summary>計測が終わっていない。</summary>
    Measuring,

    /// <summary>設定した速度に追いついていない。</summary>
    Slow,

    /// <summary>速度は設定どおりだが、負荷の元になりうる点がある。</summary>
    Attention,

    /// <summary>速度は設定どおりで、気づいた点も無い。</summary>
    Good,
}

public sealed class Verdict
{
    public Verdict(VerdictKind kind, string text)
    {
        Kind = kind;
        Text = text ?? throw new ArgumentNullException(nameof(text));
    }

    public VerdictKind Kind { get; }

    public string Text { get; }
}

public sealed class Finding
{
    public Finding(string text, bool isMainCause = false, JobHotspot? district = null)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        IsMainCause = isMainCause;
        District = district;
    }

    public string Text { get; }

    /// <summary>速度が落ちている主な原因か（多くても 1 件）。パネルで強調する。</summary>
    public bool IsMainCause { get; }

    /// <summary>文が指している地区（「見に行く」先）。地区の話でなければ null。</summary>
    public JobHotspot? District { get; }
}
