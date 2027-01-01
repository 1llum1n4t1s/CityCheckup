using System.Text.Json;

namespace CityCheckup.Core.Tests;

[TestClass]
public sealed class CityAdviceTests
{
    // 経路の 1 秒はゲーム内の約 0.33 分。600 秒で約 3.3 時間、60 秒で約 20 分。
    private const double LongTrip = 600;
    private const double ShortTrip = 60;

    private static readonly Place s_Home = new(7, "みなと", 100, 5, 100);

    private static IReadOnlyList<Advice> Build(CityNeeds needs, JobMarket? jobs = null, long homeless = 0, UiLanguage language = UiLanguage.Japanese) =>
        CityAdvice.Build(needs, jobs, homeless, language);

    private static CityNeeds Commuters(Place? work, int longTrips = 600, int shortTrips = 400)
    {
        var needs = new CityNeeds();
        needs.AddCommute(s_Home, work, LongTrip, longTrips);
        needs.AddCommute(s_Home, s_Home, ShortTrip, shortTrips);
        return needs;
    }

    [TestMethod]
    public void Commute_NamesHomeAndDestinationAndPointsAtHome()
    {
        var advice = Build(Commuters(new Place(8, "工業団地", 6100, 5, 100))).Single();
        Assert.AreEqual("「みなと」の通勤を短くしましょう", advice.Title);
        StringAssert.Contains(advice.Text, "約 1,000 人のうち、約 600 人");
        StringAssert.Contains(advice.Text, "平均 3.3 時間");
        StringAssert.Contains(advice.Text, "「工業団地」（直線で約 6.0 km）");
        StringAssert.Contains(advice.Text, "地下鉄や鉄道");
        Assert.AreEqual(100f, advice.At!.Value.X, 0.01f);
    }

    [TestMethod]
    public void Commute_ChangesActionByDestination()
    {
        StringAssert.Contains(Build(Commuters(null)).Single().Text, "市外");
        StringAssert.Contains(Build(Commuters(new Place(8, "隣", 1100, 5, 100))).Single().Text, "近道");
        StringAssert.Contains(Build(Commuters(new Place(0, null, 9100, 5, 100))).Single().Text, "約 9.0 km 離れた場所");
        StringAssert.Contains(Build(Commuters(new Place(7, "みなと", 4100, 5, 100))).Single().Text, "同じ地区の中");

        var spread = new CityNeeds();
        for (var i = 1; i <= 5; i++)
        {
            spread.AddCommute(s_Home, new Place(100 + i, $"先{i}", 9000, 0, 0), LongTrip, 200);
        }
        StringAssert.Contains(Build(spread).Single().Text, "通勤先は分かれている");
    }

    [TestMethod]
    [DataRow(499, 0, 0, DisplayName = "人数が少ない")]
    [DataRow(500, 1500, 1, DisplayName = "ちょうど 25%")]
    [DataRow(500, 1501, 0, DisplayName = "割合が小さい")]
    public void Commute_NeedsEnoughPeopleAndShare(int longTrips, int shortTrips, int expected) =>
        Assert.AreEqual(expected, Build(Commuters(null, longTrips, shortTrips)).Count);

    [TestMethod]
    public void Commute_IgnoresUnmeasuredTripsAndSeparatesUnnamedAreas()
    {
        var needs = new CityNeeds();
        needs.AddCommute(s_Home, null, 0, 10000);
        needs.AddCommute(s_Home, null, double.NaN, 10000);
        // 地区の外は 2 km 区画で分かれるので、別々の場所の 300 人ずつは合算しない。
        needs.AddCommute(new Place(0, null, 100, 0, 100), null, LongTrip, 300);
        needs.AddCommute(new Place(0, null, -100, 0, 100), null, LongTrip, 300);
        Assert.AreEqual(0, Build(needs).Count);
    }

    [TestMethod]
    public void School_AdvisesOnlyWhenSeatsAreShortAndPointsAtMostWaiting()
    {
        var needs = new CityNeeds();
        needs.AddStudent(1, 1000);
        needs.AddWaiting(1, 100, new Place(9, "やま", 0, 0, 0));
        needs.AddWaiting(1, 400, s_Home);
        needs.AddSchool(1, 1000, s_Home);
        // 高校は対象者が多くても席が足りている。
        needs.AddWaiting(2, 5000, s_Home);
        needs.AddSchool(2, 5000, s_Home);

        var advice = Build(needs).Single();
        Assert.AreEqual("小学校を増やしましょう", advice.Title);
        StringAssert.Contains(advice.Text, "約 1,500 人ですが、席は 1,000 人分");
        StringAssert.Contains(advice.Text, "「みなと」");
        Assert.IsFalse(advice.Text.Contains("職探し"), advice.Text);
    }

    [TestMethod]
    public void Jobs_AdvisesLowEducationWorkOnlyWhenVacanciesDoNotFit()
    {
        var jobs = new JobMarket();
        for (var i = 0; i < 1000; i++)
        {
            jobs.AddUnemployedWithoutPosition(0);
            jobs.AddUnemployedWithoutPosition(3);
        }
        jobs.AddVacanciesWithoutPosition(0, 200);
        jobs.AddVacanciesWithoutPosition(2, 300);
        jobs.AddVacanciesWithoutPosition(4, 1000);
        // 総数が足りない間は、職場を増やす所見に任せる。
        Assert.AreEqual(0, Build(new CityNeeds(), jobs).Count);

        jobs.AddVacanciesWithoutPosition(4, 500);
        CollectionAssert.AreEqual(new long[] { 0, 0, 0, 0, 1500 }, jobs.UnfilledVacancies());
        StringAssert.Contains(Build(new CityNeeds(), jobs).Single().Text, "1,500 人は学歴が足りず");
    }

    [TestMethod]
    [DataRow(200, 199, 1)]
    [DataRow(200, 200, 0)]
    [DataRow(199, 0, 0)]
    public void Housing_AdvisesOnlyWhenHomesAreShort(int homeless, int free, int expected) =>
        Assert.AreEqual(expected, Build(new CityNeeds { FreeHomes = free }, homeless: homeless).Count);

    private static CityNeeds Crematoriums(double deaths, int hearsesInUse = 0)
    {
        var needs = new CityNeeds { DeathsPerDay = deaths, Hearses = 40, HearsesInUse = hearsesInUse };
        for (var i = 0; i < 3; i++)
        {
            needs.AddCrematorium(100, 10, s_Home);
        }
        // 1 か所しか無い場所は、減らす候補にしない。
        needs.AddCrematorium(100, 10, new Place(9, "やま", 9000, 0, 0));
        return needs;
    }

    [TestMethod]
    [DataRow(0, 0, 0, DisplayName = "死亡数が分からない")]
    [DataRow(50, 0, 2, DisplayName = "その場所に 1 か所は残す")]
    [DataRow(101, 0, 1, DisplayName = "処理能力は 2 倍残す")]
    [DataRow(151, 0, 0, DisplayName = "1 か所も減らせない")]
    [DataRow(50, 15, 1, DisplayName = "霊柩車も 2 倍残す")]
    public void Crematorium_ExcessKeepsMargin(int deaths, int hearsesInUse, int removable)
    {
        var advice = Build(Crematoriums(deaths, hearsesInUse));
        Assert.AreEqual(removable > 0 ? 1 : 0, advice.Count);
        if (removable > 0)
        {
            Assert.AreEqual("「みなと」の火葬場は多すぎます", advice[0].Title);
            StringAssert.Contains(advice[0].Text, $"3 か所あり、小さいものから {removable} か所");
        }
    }

    [TestMethod]
    public void School_ExcessComesAfterLoadAdvice()
    {
        var needs = Commuters(null);
        needs.AddStudent(2, 1000);
        needs.AddSchool(2, 1000, s_Home);
        needs.AddSchool(2, 800, s_Home);
        // 800 人分を減らすと 1,000 人分しか残らず、1.3 倍に届かないので勧めない。
        Assert.AreEqual(1, Build(needs).Count);

        needs.AddSchool(2, 400, s_Home);
        var advice = Build(needs);
        Assert.AreEqual(2, advice.Count);
        Assert.AreEqual("「みなと」の通勤を短くしましょう", advice[0].Title);
        Assert.AreEqual("「みなと」の高校は多すぎます", advice[1].Title);
        StringAssert.Contains(advice[1].Text, "3 か所あり、小さいものから 1 か所");
    }

    [TestMethod]
    public void English_HasNoJapaneseAndLargestComesFirst()
    {
        var needs = new CityNeeds();
        var home = new Place(7, "Harbor", 100, 0, 100);
        needs.AddCommute(home, new Place(0, null, 9000, 0, 0), LongTrip, 600);
        needs.AddCommute(new Place(0, null, 5000, 0, 0), null, LongTrip, 700);
        for (var level = 1; level <= 4; level++)
        {
            needs.AddWaiting(level, 1000 * level, home);
        }
        needs.DeathsPerDay = 1;
        needs.AddCrematorium(50, 0, home);
        needs.AddCrematorium(50, 0, home);
        var advice = Build(needs, homeless: 300, language: UiLanguage.English);
        Assert.AreEqual(8, advice.Count);
        Assert.AreEqual("Add more university places", advice[0].Title);
        foreach (var text in advice.SelectMany(a => new[] { a.Title, a.Text }))
        {
            Assert.IsFalse(text.Any(c => c >= 0x3000 && c <= 0x9FFF), text);
        }
    }

    [TestMethod]
    public void ToJson_WritesAdviceOrNullBeforeScan()
    {
        var report = Fixtures.HealthyCity(UiLanguage.Japanese);
        using (var before = JsonDocument.Parse(report.ToJson(collecting: true)))
        {
            Assert.AreEqual(JsonValueKind.Null, before.RootElement.GetProperty("advice").ValueKind);
        }
        report.HomelessHouseholds = 300;
        report.Needs = Commuters(null);
        using var doc = JsonDocument.Parse(report.ToJson(collecting: true));
        var advice = doc.RootElement.GetProperty("advice");
        Assert.AreEqual(2, advice.GetArrayLength());
        Assert.AreEqual(3, advice[0].GetProperty("at").GetArrayLength());
        Assert.AreEqual(JsonValueKind.Null, advice[1].GetProperty("at").ValueKind);
    }
}
