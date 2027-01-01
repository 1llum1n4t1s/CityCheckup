using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CityCheckup.Core;

/// <summary>
/// 負荷を減らすための街づくりの助言（学校・交通・職場・住宅）を、集計から作る。
/// </summary>
/// <remarks>
/// 「何を建てるか」まで言うので、建てても解決しない場合（席や空き家が足りている場合）には出さない。
/// しきい値は小さな街の誤差で助言が出ないようにするための目安。
/// </remarks>
public static class CityAdvice
{
    /// <summary>長い通勤の人がこの人数・割合以上いる場所だけを取り上げる。</summary>
    public const double MinLongCommuters = 500;
    public const double MinLongCommuteShare = 0.25;

    /// <summary>通勤先がこの割合以上ひとつに集まっていれば、行き先を名指しする。</summary>
    public const double MainDestinationShare = 0.3;

    /// <summary>直線でこの距離（m）に満たないのに時間がかかるなら、遠さではなく道のつながりの問題とみなす。</summary>
    public const double NearWorkMeters = 2000;

    /// <summary>学校の席の不足がこの人数・割合以上なら取り上げる。</summary>
    public const double MinSeatShortage = 300;
    public const double MinSeatShortageShare = 0.1;

    /// <summary>学歴の合わない失業者と空き職場が、どちらもこの数以上なら取り上げる。</summary>
    public const long MinJobMismatch = 500;

    /// <summary>ホームレスがこの世帯数以上なら取り上げる。</summary>
    public const long MinHomeless = 200;

    /// <summary>
    /// 多すぎる施設を減らした後も、必要な量のこの倍数は残す。亡くなる人は日によって増減し、霊柩車は出動中の台数が変わるので大きめに取る。
    /// </summary>
    public const double CremationMargin = 2;
    public const double SeatMargin = 1.3;

    private const int MaxCommuteAdvice = 2;

    /// <summary>助言を、関わる人数の多い順に返す。多すぎる施設の助言は、負荷より維持費の話なので最後に置く。</summary>
    public static IReadOnlyList<Advice> Build(CityNeeds needs, JobMarket? jobs, long homelessHouseholds, UiLanguage language)
    {
        var list = new List<Advice>();
        list.AddRange(needs.LongCommutes(MaxCommuteAdvice, MinLongCommuters, MinLongCommuteShare).Select(c => Commute(c, language)));
        for (var level = 1; level <= CityNeeds.SchoolLevels; level++)
        {
            var school = needs.School(level);
            if (school.Shortage >= Math.Max(MinSeatShortage, school.Eligible * MinSeatShortageShare))
            {
                list.Add(School(school, jobs, language));
            }
            if (needs.ExcessSchools(level, SeatMargin) is { } schools)
            {
                var name = SchoolName(level, language);
                list.Add(Excess(schools, name, SeatMargin, language, Text(language,
                    "街全体の{0}の席は {1:#,0} 人分で、対象者は約 {2:#,0} 人です。",
                    "The city has {1:#,0} {0} places for about {2:#,0} eligible people.",
                    name, school.Seats, Round(school.Eligible))));
            }
        }
        if (jobs is not null && LowEducationJobs(jobs, language) is { } work)
        {
            list.Add(work);
        }
        // 空き家が足りているのにホームレスがいるなら、家を増やしても解決しないので勧めない。
        if (homelessHouseholds >= MinHomeless && needs.FreeHomes < homelessHouseholds)
        {
            list.Add(new Advice(
                homelessHouseholds,
                Text(language, "住宅を増やしましょう", "Build more housing"),
                Text(language,
                    "ホームレスが {0:#,0} 世帯いるのに、空いている住宅は {1:#,0} 戸です。住宅を増やすと、住まい探しの経路探しが減ります。",
                    "Homeless households: {0:#,0}, but vacant homes: only {1:#,0}. More housing reduces pathfinding for home searches.",
                    homelessHouseholds, needs.FreeHomes)));
        }
        if (needs.ExcessCrematoriums(CremationMargin) is { } crematoriums)
        {
            list.Add(Excess(crematoriums, Text(language, "火葬場", "crematorium"), CremationMargin, language, Text(language,
                "街全体の火葬の処理能力は 1 日 {0:#,0} 人分で、亡くなる人は 1 日 {1:#,0} 人です。",
                "The city can cremate {0:#,0} people a day, and {1:#,0} die a day.",
                needs.CremationsPerDay, needs.DeathsPerDay)));
        }
        return list.OrderByDescending(a => a.People).ToList();
    }

    private static Advice Excess(FacilityExcess e, string facility, double margin, UiLanguage language, string fact)
    {
        var area = AreaName(e.At, language);
        return new Advice(
            0,
            Text(language, "{0}の{1}は多すぎます", "Too many {1} buildings in {0}", area, facility),
            fact + Text(language,
                "{0}には {1} か所あり、小さいものから {2} か所減らしても、必要な量の {3:0.#} 倍以上が残ります。減らすと維持費を節約できます。",
                " There are {1} in {0}. Removing the smallest {2} still leaves at least {3:0.#} times what is needed, and saves upkeep.",
                area, e.Count, e.Removable, margin),
            e.At);
    }

    private static Advice Commute(CommuteNeed c, UiLanguage language)
    {
        var home = AreaName(c.Home, language);
        var fact = Text(language,
            "{0}に住んで働く約 {1:#,0} 人のうち、約 {2:#,0} 人は通勤に片道 {3:0} 時間以上（平均 {4:0.0} 時間、ゲーム内の時間）かかっています。",
            "Of about {1:#,0} workers living in {0}, about {2:#,0} need {3:0} or more in-game hours to get to work (average {4:0.0}).",
            home, Round(c.Workers), Round(c.LongWorkers), CityNeeds.LongCommuteMinutes / 60, c.AverageMinutes / 60);
        string action;
        if (c.TopShare < MainDestinationShare)
        {
            action = Text(language,
                "通勤先は分かれているので、各方面へ乗り換えられる駅を置くか、近くに職場を増やしましょう。",
                " They work in many different places, so add a station with connections across the city, or more workplaces nearby.");
        }
        else if (c.Top.IsOutsideCity)
        {
            action = Text(language,
                "主な通勤先は市外です。近くに職場を増やしましょう。",
                " Most of them work outside the city. Add workplaces nearby.");
        }
        else if (c.Top.AverageMeters < NearWorkMeters)
        {
            action = Text(language,
                "主な通勤先は直線で約 {0:0.0} km と近いので、近道になる道路や歩道を足すか、バスや路面電車でつなぎましょう。",
                " Their main workplaces are only about {0:0.0} km away in a straight line, so add more direct roads and paths, or a bus or tram line.",
                c.Top.AverageMeters / 1000);
        }
        else
        {
            var km = c.Top.AverageMeters / 1000;
            var destination = c.Top.IsHomeArea
                ? Text(language, "同じ地区の中（直線で約 {0:0.0} km）", "elsewhere in the same area (about {0:0.0} km away)", km)
                : c.Top.DistrictName is { } name
                    ? Text(language, "「{0}」（直線で約 {1:0.0} km）", "\"{0}\" (about {1:0.0} km away)", name, km)
                    : Text(language, "直線で約 {0:0.0} km 離れた場所", "an area about {0:0.0} km away", km);
            action = Text(language,
                "主な通勤先は{0}です。そこまで地下鉄や鉄道でつなぐか、近くに職場を増やしましょう。",
                " Their main destination is {0}. Connect it by subway or train, or add workplaces nearby.",
                destination);
        }
        return new Advice(
            c.LongWorkers,
            Text(language, "{0}の通勤を短くしましょう", "Shorten commutes from {0}", home),
            fact + action + Text(language, "通勤が短くなると、同時に移動している人と車が減ります。", " Shorter commutes mean fewer people and vehicles on the move at once."),
            c.Home);
    }

    private static Advice School(SchoolNeed s, JobMarket? jobs, UiLanguage language)
    {
        var name = SchoolName(s.Level, language);
        var text = Text(language,
            "{0}の対象者は約 {1:#,0} 人ですが、席は {2:#,0} 人分です（約 {3:#,0} 人分の不足）。",
            "About {1:#,0} people are eligible for {0}, but there are {2:#,0} places (about {3:#,0} short).",
            name, Round(s.Eligible), s.Seats, Round(s.Shortage));
        if (s.WaitingMost is { } place)
        {
            text += Text(language,
                "通えていない人がいちばん多いのは{0}です。",
                " The area with the most people left out is {0}.", AreaName(place, language));
        }
        text += Text(language,
            "席が増えると、入れずに学校探しを繰り返す人が減ります。",
            " More places mean fewer people searching for a school again and again.");
        // 小学校の対象は子どもだけなので、職探しには関わらない。
        if (s.Level >= 2)
        {
            text += Text(language, "在学中の人は職探しもしません。", " Students do not search for jobs either.");
            var open = jobs?.UnfilledVacancies()[s.Level] ?? 0;
            if (open >= MinJobMismatch)
            {
                text += Text(language,
                    "卒業した人が就ける空き職場も {0:#,0} 件余っています。",
                    " Open jobs waiting for graduates: {0:#,0}.", open);
            }
        }
        return new Advice(
            s.Shortage,
            Text(language, "{0}を増やしましょう", "Add more {0} places", name),
            text,
            s.WaitingMost);
    }

    /// <summary>
    /// 空き職場の数は足りているのに、学歴が足りず就けない人が多いときの助言。
    /// 空きの総数が足りないときは、職場を増やすよう所見（<see cref="LoadReport.Findings"/>）が伝えるので出さない。
    /// </summary>
    private static Advice? LowEducationJobs(JobMarket jobs, UiLanguage language)
    {
        var unfilled = jobs.UnfilledVacancies().Sum();
        var unmatched = jobs.TotalUnemployed - (jobs.TotalVacancies - unfilled);
        if (jobs.TotalVacancies < jobs.TotalUnemployed || unmatched < MinJobMismatch)
        {
            return null;
        }
        return new Advice(
            unmatched,
            Text(language, "学歴が低くても就ける職場を増やしましょう", "Add jobs that need less education"),
            Text(language,
                "空き職場の数は足りていますが、約 {0:#,0} 人は学歴が足りず就けません。工業や商業の区画を増やすと、職探しの繰り返しが減ります。",
                "There are enough open jobs, but about {0:#,0} people lack the education for them. More industrial and commercial zones will reduce repeated job searches.",
                unmatched));
    }

    private static string SchoolName(int level, UiLanguage language) => level switch
    {
        1 => Text(language, "小学校", "elementary school"),
        2 => Text(language, "高校", "high school"),
        3 => Text(language, "カレッジ", "college"),
        _ => Text(language, "大学", "university"),
    };

    /// <summary>場所の呼び名。地区の外には名前が無いので、「見に行く」で示す。</summary>
    private static string AreaName(Place place, UiLanguage language) => place.DistrictName is { } name
        ? Text(language, "「{0}」", "\"{0}\"", name)
        : Text(language, "「見に行く」で示す場所", "the area marked by \"Show\"");

    // 抜き出して数えた推定値なので、細かい端数を見せない。
    private static double Round(double people) => Math.Round(people / 10) * 10;

    private static string Text(UiLanguage language, string japanese, string english, params object[] args)
    {
        var format = language == UiLanguage.English ? english : japanese;
        return args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
    }
}

public sealed class Advice
{
    public Advice(double people, string title, string text, Place? at = null)
    {
        People = people;
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Text = text ?? throw new ArgumentNullException(nameof(text));
        At = at;
    }

    /// <summary>関わる人数（世帯数）。並べる順に使う。</summary>
    public double People { get; }

    /// <summary>何をするか。</summary>
    public string Title { get; }

    /// <summary>その根拠と効果。</summary>
    public string Text { get; }

    /// <summary>「見に行く」先。街全体の話なら null。</summary>
    public Place? At { get; }
}
