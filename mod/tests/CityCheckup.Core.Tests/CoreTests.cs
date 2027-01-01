using System.Text.Json;

namespace CityCheckup.Core.Tests;

[TestClass]
public sealed class PathfindSourcesTests
{
    [TestMethod]
    public void Snapshot_DiffGroupsSystemsAndWeighsByWork()
    {
        var before = new PathfindSnapshot(new Dictionary<string, PathfindCounter>
        {
            ["FindJobSystem"] = new(100, 20, 5.0),
            ["ResourceBuyerSystem"] = new(50, 50, 1.0),
        }, frame: 1000);
        var after = new PathfindSnapshot(new Dictionary<string, PathfindCounter>
        {
            ["FindJobSystem"] = new(200, 40, 11.0),
            ["ResourceBuyerSystem"] = new(250, 250, 3.0),
            ["TaxiDispatchSystem"] = new(10, 10, 0.5),
        }, frame: 1100);

        var w = after.Since(before);
        Assert.AreEqual(100u, w.SimulationFrames);
        Assert.AreEqual(310, w.Total.Queries);
        // 件数は買い物のほうが多いが、作業量は職探しが 6 / 8.5 を占める。
        Assert.AreEqual(6.0 / 8.5, w.WorkShare(PathfindSource.JobSearch), 1e-9);
        Assert.AreEqual(0.2, w.SuccessRate(PathfindSource.JobSearch), 1e-9);
        Assert.AreEqual(1.0, w.PerFrame(w.Of(PathfindSource.JobSearch).Queries), 1e-9);
        // 前回に無かったシステムは、今回の値がそのまま区間の値になる。
        Assert.AreEqual(10, w.Of(PathfindSource.ServiceDispatch).Queries);
    }

    [TestMethod]
    public void Snapshot_TreatsResetCountersAsFreshValues()
    {
        // 街を読み込み直すとゲームの累計は 0 に戻る。減っていたら、戻った後の値をそのまま使う。
        var before = new PathfindSnapshot(new Dictionary<string, PathfindCounter> { ["FindJobSystem"] = new(500, 10, 9.0) }, 10);
        var after = new PathfindSnapshot(new Dictionary<string, PathfindCounter> { ["FindJobSystem"] = new(30, 3, 1.0) }, 20);
        Assert.AreEqual(30, after.Since(before).Of(PathfindSource.JobSearch).Queries);
    }
}

[TestClass]
public sealed class SpeedSamplerTests
{
    [TestMethod]
    public void Close_ReportsWaitShareBudgetAndIgnoresPause()
    {
        var s = new SpeedSampler();
        // 1 秒は速度を半分に絞られ、1 秒は全速。一時停止の 1 秒は数えない。
        s.Add(1.0, 1f, 0.5f, 0.5, 0.010, 4);
        s.Add(1.0, 1f, 1f, 1.0, 0.020, 0);
        s.Add(1.0, 0f, 0f, 0.0, 0.0, 100);
        var w = s.Close();
        Assert.AreEqual(2.0, w.RunningSeconds, 1e-9);
        Assert.AreEqual(0.25, w.PathfindWaitShare, 1e-9);
        Assert.AreEqual(15.0, w.SimFrameMilliseconds, 1e-9);
        Assert.AreEqual(1000.0 / 60, w.SimFrameBudgetMilliseconds, 1e-9);
        Assert.AreEqual(0.75, w.AverageActualSpeed, 1e-9);
        Assert.AreEqual(2.0, w.AveragePendingRequests, 1e-9);
        Assert.AreEqual(1.0, w.FramesPerSecond, 1e-9);
    }
}

[TestClass]
public sealed class LoadReportTests
{
    [TestMethod]
    public void Findings_ExplainSlowdownHeaviestPathfindAndJobs()
    {
        var report = Fixtures.HeavyCity(UiLanguage.Japanese);

        var texts = report.Findings().Select(f => f.Text).ToList();
        Assert.AreEqual(5, texts.Count, string.Join("\n", texts));
        Assert.AreEqual(VerdictKind.Slow, report.Verdict().Kind);
        Assert.IsTrue(report.Verdict().Text.Contains("×0.50"), report.Verdict().Text);
        // 強調する主因は 1 件だけ。
        CollectionAssert.AreEqual(new[] { true, false, false, false, false }, report.Findings().Select(f => f.IsMainCause).ToList());
        // 経路探し待ちで 40% の時間速度を落とし、1 フレーム 30 ms は上限 16.7 ms を超えている。
        Assert.IsTrue(texts[0].Contains("40%"), texts[0]);
        Assert.IsTrue(texts[1].Contains("30.0 ms") && texts[1].Contains("16.7 ms"), texts[1]);
        // 件数では買い物が多いが、作業量では職探しが 75%、成功は 20%。
        Assert.IsTrue(texts[2].Contains("75%") && texts[2].Contains("職探し") && texts[2].Contains("20%"), texts[2]);
        // 成功率が高いときにも同じ文を使うので、少ないと決めつける言い方はしない。
        Assert.IsFalse(texts[2].Contains("だけ"), texts[2]);
        Assert.IsTrue(texts[3].Contains("2,000"));
        Assert.IsTrue(texts[4].Contains("全部合わせても"));
        // 「見に行く」は地区の所見にだけ付き、一覧の 1 番目の地区を指す。
        using var doc = JsonDocument.Parse(report.ToJson(collecting: true));
        var findings = doc.RootElement.GetProperty("findings");
        Assert.AreEqual(JsonValueKind.Null, findings[3].GetProperty("at").ValueKind);
        var first = doc.RootElement.GetProperty("jobs").GetProperty("hotspots")[0];
        Assert.AreEqual(first.GetProperty("x").GetDouble(), findings[4].GetProperty("at")[0].GetDouble());
        Assert.AreEqual("slow", doc.RootElement.GetProperty("verdict").GetProperty("kind").GetString());
    }

    [TestMethod]
    public void Verdict_DoesNotSayGoodWhilePausedOrMeasuring()
    {
        var report = Fixtures.HealthyCity(UiLanguage.Japanese);
        Assert.AreEqual(VerdictKind.Good, report.Verdict().Kind);

        report.SelectedSpeed = 0;
        Assert.AreEqual(VerdictKind.Paused, report.Verdict().Kind);

        // 再生した直後は、止まっていた区間しか無いので計測中のまま。
        report.SelectedSpeed = 1;
        report.Speed = new SpeedSampler().Close();
        report.SecondsUntilWindow = 7;
        Assert.AreEqual(VerdictKind.Measuring, report.Verdict().Kind);
        Assert.IsTrue(report.Verdict().Text.Contains("7 秒"), report.Verdict().Text);

        // 一瞬しか測っていない区間でも判定しない。
        var brief = new SpeedSampler();
        brief.Add(LoadReport.MinMeasuredSeconds - 0.1, 1f, 0.1f, 1, 0.005, 0);
        report.Speed = brief.Close();
        Assert.AreEqual(VerdictKind.Measuring, report.Verdict().Kind);

        // 重い街でも、一時停止中は速度の所見を出さない（職や経路探しの所見は残す）。
        var heavy = Fixtures.HeavyCity(UiLanguage.Japanese);
        heavy.SelectedSpeed = 0;
        Assert.AreEqual(3, heavy.Findings().Count);
        Assert.IsFalse(heavy.Findings().Any(f => f.IsMainCause));
    }

    [TestMethod]
    // 画面 1 フレームで進む量に上限があるため、処理が軽くても 30 fps を下回ると追いつけない。
    // 24〜30 fps は、それだけでは「遅い」にならないので、主因とは言い切らない。
    [DataRow(20, true, true)]
    [DataRow(27, true, false)]
    [DataRow(30, false, false)]
    public void Findings_BlameLowFrameRateOnlyBelowLimit(int fps, bool mentioned, bool blamed)
    {
        var speed = new SpeedSampler();
        for (var i = 0; i < fps * 10; i++)
        {
            speed.Add(1.0 / fps, 1f, 0.6f, 1, 0.005, 0);
        }
        var report = Fixtures.HealthyCity(UiLanguage.Japanese);
        report.Speed = speed.Close();
        Assert.AreEqual(VerdictKind.Slow, report.Verdict().Kind);
        Assert.AreEqual(mentioned, report.Findings().Any(f => f.Text.Contains($"{fps} fps")));
        Assert.AreEqual(blamed, report.Findings().Any(f => f.IsMainCause));
        Assert.AreEqual(!blamed, report.Verdict().Text.Contains("特定できませんでした"));
    }

    [TestMethod]
    public void ToJson_IsValidAndUsesNullForMissingParts()
    {
        var report = new LoadReport { SelectedSpeed = 3, ActualSpeed = float.NaN, ScanMilliseconds = 12.5 };
        using var doc = JsonDocument.Parse(report.ToJson(collecting: true));
        var root = doc.RootElement;
        Assert.IsTrue(root.GetProperty("collecting").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, root.GetProperty("pathfind").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, root.GetProperty("jobs").ValueKind);
        // NaN は JSON に書けないので null になる。
        Assert.AreEqual(JsonValueKind.Null, root.GetProperty("speed").GetProperty("actual").ValueKind);
        Assert.AreEqual(3, root.GetProperty("speed").GetProperty("selected").GetDouble());
    }
}

[TestClass]
public sealed class JsonTextTests
{
    [TestMethod]
    public void EscapesControlCharactersAndKeepsJapanese()
    {
        var text = new JsonText().BeginObject().Key("a").Value("改行\n\"引用\"\u0001\\").EndObject().ToString();
        using var doc = JsonDocument.Parse(text);
        Assert.AreEqual("改行\n\"引用\"\u0001\\", doc.RootElement.GetProperty("a").GetString());
    }
}
