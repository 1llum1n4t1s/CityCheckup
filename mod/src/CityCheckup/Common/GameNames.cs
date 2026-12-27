using Game.SceneFlow;

namespace CityCheckup.Common;

/// <summary>prefab の名前から、ゲームが画面に出している名前（今の言語）を引く。</summary>
/// <remarks>
/// 外した mod や無効な DLC の物は、名前の辞書も一緒に外れているので引けないことが多い。そのときは null を返し、UI が元の名前を出す。
/// </remarks>
internal static class GameNames
{
    public static string? Of(string prefabName)
    {
        var dictionary = GameManager.instance?.localizationManager?.activeDictionary;
        return prefabName.Length > 0
            && dictionary is not null
            && dictionary.TryGetValue($"Assets.NAME[{prefabName}]", out var name)
            && !string.IsNullOrWhiteSpace(name)
            ? name
            : null;
    }

    /// <summary>ゲームの表示言語。変わったら、引いてある名前を引き直すために見る。</summary>
    public static string? Locale => GameManager.instance?.localizationManager?.activeLocaleId;
}
