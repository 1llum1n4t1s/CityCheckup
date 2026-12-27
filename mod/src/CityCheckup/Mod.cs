using System;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Modding;
using Game.SceneFlow;
using CityCheckup.Analysis;
using CityCheckup.Dlc;
using CityCheckup.Missing;
using CityCheckup.Ui;
using UnityEngine;

namespace CityCheckup;

/// <summary>
/// mod の入口。ゲームが Mods フォルダーの DLL を読み込むと OnLoad が呼ばれ、ここで自前のシステムを登録する。
/// </summary>
/// <remarks>
/// ゲームの処理を変えるシステムはここで登録しない方針。分析・表示は読み取り専用、
/// 削除・付け替えはプレイヤーが UI で選んだときだけ行う。
/// </remarks>
public sealed class Mod : IMod
{
    /// <summary>Player.log でこの mod の行を見分けるための接頭辞。</summary>
    public const string LogPrefix = "[CityCheckup]";

    /// <summary>設定（開閉キー）。登録に失敗したら null で、診断の機能はそのまま使える。</summary>
    internal static CheckupSettings? Settings { get; private set; }

    public void OnLoad(UpdateSystem updateSystem)
    {
        Settings = RegisterSettings();
        // UI のバインディングは UIUpdate の段で更新する（ゲーム本体の UI システムと同じ段）。
        updateSystem.UpdateAt<PanelUISystem>(SystemUpdatePhase.UIUpdate);
        // 欠落アセットの検出と削除。探す・消すはプレイヤーが UI で選んだときだけ動く。
        updateSystem.UpdateAt<MissingAssetSystem>(SystemUpdatePhase.UIUpdate);
        // セーブが DLC を要求する原因の診断（読み取り専用）。目印ファイル debug-dlc があるときだけ動く。
        updateSystem.UpdateAt<DlcDiagnosticSystem>(SystemUpdatePhase.UIUpdate);
        // 「DLC」タブ。DLC を要求する原因を探し、プレイヤーが選んだときだけ取り除く（削除・ブランドの付け替え・路線の車両指定の解除）。
        updateSystem.UpdateAt<DlcRemovalSystem>(SystemUpdatePhase.UIUpdate);
        // 速度の内訳と経路探しの作業量を、画面のフレームごとに読む（パネルを開いている間だけ）。
        // シミュレーションの後に動く UIUpdate の段で読むので、そのフレームの frameDuration が取れる。
        updateSystem.UpdateBefore<LoadProbeSystem, PanelUISystem>(SystemUpdatePhase.UIUpdate);
        Debug.Log($"{LogPrefix} loaded");
    }

    public void OnDispose()
    {
        Settings?.UnregisterInOptionsUI();
        Settings = null;
    }

    private CheckupSettings? RegisterSettings()
    {
        try
        {
            // ゲームは最後に作った設定を「この mod の設定」として覚えるので、比較用の既定値を先に作る。
            var defaults = new CheckupSettings(this);
            var settings = new CheckupSettings(this);
            settings.RegisterInOptionsUI();
            var localization = GameManager.instance.localizationManager;
            // ほかの言語ではゲームが英語の文言を代わりに使う。
            localization.AddSource("en-US", new CheckupSettingsText(settings, "City Checkup", "Open or close the panel", "Opens or closes the City Checkup panel while you are playing a city."));
            localization.AddSource("ja-JP", new CheckupSettingsText(settings, "街の診断（City Checkup）", "パネルを開く・閉じる", "街を遊んでいる間に、「街の診断」のパネルを開閉します。"));
            settings.RegisterKeyBindings();
            AssetDatabase.global.LoadSettings("CityCheckup", settings, defaults);
            return settings;
        }
        catch (Exception e)
        {
            Debug.LogError($"{LogPrefix} settings are not available: {e}");
            return null;
        }
    }
}
