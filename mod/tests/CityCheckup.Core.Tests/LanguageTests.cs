namespace CityCheckup.Core.Tests;

[TestClass]
public sealed class LanguageTests
{
    [TestMethod]
    public void Findings_AreWrittenInEnglishWhenAsked()
    {
        var texts = Fixtures.HeavyCity(UiLanguage.English).Findings().Select(f => f.Text).ToList();
        Assert.AreEqual(5, texts.Count, string.Join("\n", texts));
        Assert.IsTrue(texts[2].Contains("75% of pathfinding work is \"Job search\""), texts[2]);
        Assert.IsTrue(texts[2].Contains("Only 20% find a destination"), texts[2]);
        // 英語の文に日本語が混ざっていない（総合判定と所見のすべて）。
        foreach (var text in texts.Append(Fixtures.HeavyCity(UiLanguage.English).Verdict().Text))
        {
            Assert.IsFalse(text.Any(c => c >= 0x3040 && c <= 0x9FFF), text);
        }

        // 速度が落ちていない街でも、経路探しの偏りの所見は出る（遅れの判定の内側に入れない）。
        var steady = new LoadReport
        {
            SelectedSpeed = 1,
            ActualSpeed = 1,
            Pathfind = Fixtures.HeavyCity(UiLanguage.English).Pathfind,
            Language = UiLanguage.English,
        }.Findings().Single();
        Assert.IsTrue(steady.Text.Contains("75% of pathfinding work is \"Job search\""), steady.Text);
    }

    [TestMethod]
    public void HealthyCity_SaysSoInBothLanguages()
    {
        // 計測がそろい、設定どおりの速度で動いている街では「原因なし」だけを出す。
        var english = Fixtures.HealthyCity(UiLanguage.English);
        var japanese = Fixtures.HealthyCity(UiLanguage.Japanese);
        Assert.AreEqual(0, english.Findings().Count);
        Assert.IsTrue(english.Verdict().Text.EndsWith("No major cause of load was found.", StringComparison.Ordinal), english.Verdict().Text);
        Assert.IsTrue(japanese.Verdict().Text.EndsWith("目立った負荷の原因は見つかっていません。", StringComparison.Ordinal), japanese.Verdict().Text);
    }
}
