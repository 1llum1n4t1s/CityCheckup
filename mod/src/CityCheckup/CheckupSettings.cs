using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace CityCheckup;

/// <summary>ゲームの設定画面に出す項目。今はパネルを開閉するキーだけを持つ（プレイヤーが変えられる）。</summary>
[FileLocation("ModsSettings/CityCheckup/CityCheckup")]
public sealed class CheckupSettings : ModSetting
{
    public const string ToggleAction = "TogglePanel";

    public CheckupSettings(IMod mod)
        : base(mod)
    {
    }

    [SettingsUIKeyboardBinding(BindingKeyboard.C, ToggleAction, ctrl: true, shift: true)]
    public ProxyBinding TogglePanel { get; set; }

    /// <summary>キーの既定値はゲームが属性から作るので、ここで戻すものは無い。</summary>
    public override void SetDefaults()
    {
    }
}

/// <summary>設定画面の文言（1 言語分）。</summary>
internal sealed class CheckupSettingsText : IDictionarySource
{
    private readonly Dictionary<string, string> m_Entries;

    public CheckupSettingsText(CheckupSettings settings, string title, string label, string description)
    {
        m_Entries = new Dictionary<string, string>
        {
            [settings.GetSettingsLocaleID()] = title,
            [settings.GetBindingMapLocaleID()] = title,
            [settings.GetOptionLabelLocaleID(nameof(CheckupSettings.TogglePanel))] = label,
            [settings.GetOptionDescLocaleID(nameof(CheckupSettings.TogglePanel))] = description,
            [settings.GetBindingKeyLocaleID(CheckupSettings.ToggleAction)] = label,
            [settings.GetBindingKeyHintLocaleID(CheckupSettings.ToggleAction)] = label,
        };
    }

    public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts) => m_Entries;

    public void Unload()
    {
    }
}
