using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Il2Cpp;
using MelonLoader;
using MelonLoader.Utils;
using ModSettings;

[assembly: MelonOptionalDependencies("ModSettings")]

namespace TTAirship;

internal static class AirshipOptions
{
    // 0 follows the game, 1 selects Chinese and 2 selects English.
    internal sealed record Choices(int Language = 0, bool WoodworkingTools = false,
        bool HeavyHammer = false, bool Hacksaw = false, bool Prybar = false,
        int MasterVolume = 100, int EngineVolume = 100, int PropellerVolume = 100)
    {
        public int LightTone { get; init; } = 1;
        public float BoilerFuelMultiplier { get; init; } = 1f;
        public float CabinHeatRetention { get; init; } = 1f;
    }

    static Choices confirmed = new();
    static bool gameEnglish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
    static long nextLanguageCheck;
    static bool menuRegistered;
    static bool languageReadFailed;
    static StringTable? labeledTable;
    static bool labeledEnglish;
    const string LabelPrefix = "TT_Airship_Options_";
    internal const string No = LabelPrefix + "No", Yes = LabelPrefix + "Yes";
    internal const string ToneWarm = LabelPrefix + "ToneWarm", ToneMedium = LabelPrefix + "ToneMedium", ToneCool = LabelPrefix + "ToneCool";
    static readonly (string Key, string Chinese, string English)[] menuLabels =
    {
        (LabelPrefix + "LanguageDesc", "控制飞艇操作提示、仪表文字、房间标牌、航图与设置菜单的显示语言。默认跟随游戏语言。", "Sets the display language for airship prompts, gauges, room plaques, charts, and this menu. Defaults to the game language."),
        (LabelPrefix + "Audio", "飞艇音量", "Airship volume"),
        (LabelPrefix + "MasterVolume", "飞艇总音量", "Master volume"),
        (LabelPrefix + "MasterVolumeDesc", "缩放所有飞艇专属音效的总音量（0% 为静音）。", "Scales the overall volume of all custom airship sound effects (0% mutes)."),
        (LabelPrefix + "EngineVolume", "蒸汽机音量", "Steam engine volume"),
        (LabelPrefix + "EngineVolumeDesc", "单独调节蒸汽机运转音量，并与飞艇总音量相乘生效。", "Adjusts steam engine volume independently; multiplied by Master volume."),
        (LabelPrefix + "PropellerVolume", "螺旋桨音量", "Propeller volume"),
        (LabelPrefix + "PropellerVolumeDesc", "单独调节螺旋桨转动音量，并与飞艇总音量相乘生效。", "Adjusts propeller volume independently; multiplied by Master volume."),
        (LabelPrefix + "CabinSection", "灯光、锅炉与舱温", "Lighting, boiler & cabin"),
        (LabelPrefix + "LightTone", "飞艇整体灯光色调", "Airship lighting tone"),
        (LabelPrefix + "LightToneDesc", "同步调整舱内灯光、夜间窗光与探照灯的整体色温。", "Adjusts cabin lamps, night window glow, and searchlights together."),
        (ToneWarm, "偏暖", "Warm"),
        (ToneMedium, "适中（默认）", "Balanced (default)"),
        (ToneCool, "偏冷", "Cool"),
        (LabelPrefix + "BoilerFuel", "蒸汽锅炉燃料持续倍率（越大越耐用）", "Steam boiler fuel duration (higher lasts longer)"),
        (LabelPrefix + "BoilerFuelDesc", "仅作用于飞艇蒸汽锅炉；数值越大燃料越耐用（3.0x 为三倍时长，0.1x 消耗更快）。", "Applies only to the airship steam boiler. Higher values extend fuel duration (3.0x lasts three times longer; 0.1x burns faster)."),
        (LabelPrefix + "CabinHeat", "船舱保温倍率（越大降温越慢）", "Cabin heat retention (higher cools slower)"),
        (LabelPrefix + "CabinHeatDesc", "控制船舱散热速度，数值越大降温越慢；敞开外舱门仍会温和散热。", "Controls how quickly the cabin cools. Higher values cool more slowly; leaving the exterior door open still cools gradually."),
        (LabelPrefix + "Tools", "新艇初始工具", "Tools on new airships"),
        (LabelPrefix + "Woodworking", "木工工具", "Woodworking Tools"),
        (LabelPrefix + "WoodworkingDesc", "仅在首次召唤新飞艇时固定放置一套木工工具，不影响已召唤的飞艇。", "Places Woodworking Tools aboard only when summoning a new airship for the first time. Does not affect existing ships."),
        (LabelPrefix + "Hammer", "重锤", "Heavy Hammer"),
        (LabelPrefix + "HammerDesc", "仅在首次召唤新飞艇时固定放置一把重锤，不影响已召唤的飞艇。", "Places a Heavy Hammer aboard only when summoning a new airship for the first time. Does not affect existing ships."),
        (LabelPrefix + "Hacksaw", "钢锯", "Hacksaw"),
        (LabelPrefix + "HacksawDesc", "仅在首次召唤新飞艇时固定放置一把钢锯，不影响已召唤的飞艇。", "Places a Hacksaw aboard only when summoning a new airship for the first time. Does not affect existing ships."),
        (LabelPrefix + "Prybar", "撬棍", "Prybar"),
        (LabelPrefix + "PrybarDesc", "仅在首次召唤新飞艇时固定放置一根撬棍，不影响已召唤的飞艇。", "Places a Prybar aboard only when summoning a new airship for the first time. Does not affect existing ships."),
        (No, "否", "No"),
        (Yes, "是", "Yes")
    };
    static string SettingsFile => Path.Combine(MelonEnvironment.ModsDirectory, "TTAirship.json");

    public static bool English => confirmed.Language switch { 1 => false, 2 => true, _ => gameEnglish };
    public static float MasterVolume => confirmed.MasterVolume * .01f;
    public static float EngineVolume => confirmed.EngineVolume * .01f;
    public static float PropellerVolume => confirmed.PropellerVolume * .01f;
    public static int LightTone => confirmed.LightTone;
    public static float BoilerFuelMultiplier => confirmed.BoilerFuelMultiplier;
    public static float CabinHeatRetention => confirmed.CabinHeatRetention;
    internal static Choices Current => confirmed;

    static float NormalizeScale(float value)
        => float.IsFinite(value) && value > 0f ? MathF.Round(Math.Clamp(value, 0.1f, 3.0f), 1) : 1.0f;

    internal static Choices Normalize(Choices value) => value with
    {
        Language = value.Language is < 0 or > 2 ? 0 : value.Language,
        MasterVolume = Math.Clamp(value.MasterVolume, 0, 100),
        EngineVolume = Math.Clamp(value.EngineVolume, 0, 100),
        PropellerVolume = Math.Clamp(value.PropellerVolume, 0, 100),
        LightTone = value.LightTone is < 0 or > 2 ? 1 : value.LightTone,
        BoilerFuelMultiplier = NormalizeScale(value.BoilerFuelMultiplier),
        CabinHeatRetention = NormalizeScale(value.CabinHeatRetention)
    };

    public static int StarterTools() => (confirmed.WoodworkingTools ? 1 : 0) | (confirmed.HeavyHammer ? 2 : 0)
        | (confirmed.Hacksaw ? 4 : 0) | (confirmed.Prybar ? 8 : 0);

    public static void Initialize()
    {
        try
        {
            if (File.Exists(SettingsFile))
                confirmed = JsonSerializer.Deserialize<Choices>(File.ReadAllText(SettingsFile)) ?? new();
            confirmed = Normalize(confirmed);
        }
        catch (Exception ex) { MelonLogger.Warning($"TTAirship settings could not be read: {ex.Message}"); }

        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "ModSettings"))
        {
            try { RegisterMenu(); menuRegistered = true; }
            catch (Exception ex) { MelonLogger.Warning($"TTAirship settings menu unavailable: {ex.Message}"); }
        }
    }

    // Keep the optional base type out of the JIT path when ModSettings is absent.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterMenu() => new AirshipSettingsMenu(confirmed).AddToModSettings("TTAirship");

    public static void PollGameLanguage()
    {
        long now = Environment.TickCount64;
        if ((!menuRegistered && confirmed.Language != 0) || now < nextLanguageCheck) return;
        nextLanguageCheck = now + 1000;
        try
        {
            if (confirmed.Language == 0)
            {
                string language = Localization.Language;
                if (!string.IsNullOrWhiteSpace(language))
                    gameEnglish = !language.Contains("Chinese", StringComparison.OrdinalIgnoreCase)
                        && !language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) && !language.Contains("中文");
            }
            if (menuRegistered) RefreshMenuLabels();
            languageReadFailed = false;
        }
        catch (Exception ex)
        {
            // An unavailable native settings panel must not interrupt flight or a region crossing.
            if (!languageReadFailed) MelonLogger.Warning($"TTAirship localization will retry: {ex.Message}");
            languageReadFailed = true;
        }
    }

    static void RefreshMenuLabels()
    {
        var table = Localization.s_CurrentLanguageStringTable;
        bool english = English;
        if (table == null || (table == labeledTable && labeledEnglish == english) || !table.IsInitialized()) return;
        foreach (var item in menuLabels)
        {
            var entry = table.GetEntryFromKey(item.Key) ?? table.AddEntryForKey(item.Key);
            var languages = entry.m_Languages;
            for (int i = 0; i < languages.Count; i++)
                languages[i] = english ? item.English : item.Chinese;
        }
        if (InterfaceManager.IsPanelEnabled<Panel_OptionsMenu>())
        {
            var panel = InterfaceManager.GetPanel<Panel_OptionsMenu>();
            foreach (var label in panel.GetComponentsInChildren<UILocalize>(true))
            {
                if (label == null || label.key?.StartsWith(LabelPrefix, StringComparison.Ordinal) != true) continue;
                label.OnLocalize();
                if (label.transform != null && label.transform.parent != null)
                {
                    var combo = label.transform.parent.GetComponent<ConsoleComboBox>();
                    if (combo != null) combo.OnLocalize();
                }
            }
        }
        labeledTable = table;
        labeledEnglish = english;
    }

    internal static void Confirm(Choices selection)
    {
        selection = Normalize(selection);
        if (selection == confirmed) return;
        string path = SettingsFile;
        string tempPath = path + ".tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(selection, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempPath, path, true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); }
            catch { }
            throw;
        }
        confirmed = selection;
        nextLanguageCheck = 0;
        PollGameLanguage();
    }
}

internal sealed class AirshipSettingsMenu : ModSettingsBase
{
    [Name("语言 / Language")]
    [Description("TT_Airship_Options_LanguageDesc", Localize = true)]
    [Choice("跟随游戏 / Use game language", "中文", "English")]
    public int language;

    [Section("TT_Airship_Options_Audio", Localize = true)]
    [Name("TT_Airship_Options_MasterVolume", Localize = true)]
    [Description("TT_Airship_Options_MasterVolumeDesc", Localize = true)]
    [Slider(0, 100, 101, NumberFormat = "{0:0}%")]
    public int masterVolume = 100;

    [Name("TT_Airship_Options_EngineVolume", Localize = true)]
    [Description("TT_Airship_Options_EngineVolumeDesc", Localize = true)]
    [Slider(0, 100, 101, NumberFormat = "{0:0}%")]
    public int engineVolume = 100;

    [Name("TT_Airship_Options_PropellerVolume", Localize = true)]
    [Description("TT_Airship_Options_PropellerVolumeDesc", Localize = true)]
    [Slider(0, 100, 101, NumberFormat = "{0:0}%")]
    public int propellerVolume = 100;

    [Section("TT_Airship_Options_CabinSection", Localize = true)]
    [Name("TT_Airship_Options_LightTone", Localize = true)]
    [Description("TT_Airship_Options_LightToneDesc", Localize = true)]
    [Choice(AirshipOptions.ToneWarm, AirshipOptions.ToneMedium, AirshipOptions.ToneCool, Localize = true)]
    public int lightTone = 1;

    [Name("TT_Airship_Options_BoilerFuel", Localize = true)]
    [Description("TT_Airship_Options_BoilerFuelDesc", Localize = true)]
    [Slider(0.1f, 3.0f, 30, NumberFormat = "{0:0.0}x")]
    public float boilerFuelMultiplier = 1.0f;

    [Name("TT_Airship_Options_CabinHeat", Localize = true)]
    [Description("TT_Airship_Options_CabinHeatDesc", Localize = true)]
    [Slider(0.1f, 3.0f, 30, NumberFormat = "{0:0.0}x")]
    public float cabinHeatRetention = 1.0f;

    [Section("TT_Airship_Options_Tools", Localize = true)]
    [Name("TT_Airship_Options_Woodworking", Localize = true)]
    [Description("TT_Airship_Options_WoodworkingDesc", Localize = true)]
    [Choice(AirshipOptions.No, AirshipOptions.Yes, Localize = true)]
    public bool woodworkingTools;

    [Name("TT_Airship_Options_Hammer", Localize = true)]
    [Description("TT_Airship_Options_HammerDesc", Localize = true)]
    [Choice(AirshipOptions.No, AirshipOptions.Yes, Localize = true)]
    public bool heavyHammer;

    [Name("TT_Airship_Options_Hacksaw", Localize = true)]
    [Description("TT_Airship_Options_HacksawDesc", Localize = true)]
    [Choice(AirshipOptions.No, AirshipOptions.Yes, Localize = true)]
    public bool hacksaw;

    [Name("TT_Airship_Options_Prybar", Localize = true)]
    [Description("TT_Airship_Options_PrybarDesc", Localize = true)]
    [Choice(AirshipOptions.No, AirshipOptions.Yes, Localize = true)]
    public bool prybar;

    internal AirshipSettingsMenu(AirshipOptions.Choices settings) => Show(settings);

    void Show(AirshipOptions.Choices settings)
    {
        language = settings.Language;
        masterVolume = settings.MasterVolume;
        engineVolume = settings.EngineVolume;
        propellerVolume = settings.PropellerVolume;
        lightTone = settings.LightTone;
        boilerFuelMultiplier = settings.BoilerFuelMultiplier;
        cabinHeatRetention = settings.CabinHeatRetention;
        woodworkingTools = settings.WoodworkingTools;
        heavyHammer = settings.HeavyHammer;
        hacksaw = settings.Hacksaw;
        prybar = settings.Prybar;
    }

    protected override void OnConfirm()
    {
        try
        {
            AirshipOptions.Confirm(new(language, woodworkingTools, heavyHammer, hacksaw, prybar, masterVolume, engineVolume, propellerVolume)
            {
                LightTone = lightTone,
                BoilerFuelMultiplier = boilerFuelMultiplier,
                CabinHeatRetention = cabinHeatRetention
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(AirshipOptions.Current);
            RefreshGUI();
            MelonLogger.Warning($"TTAirship settings could not be saved: {ex.Message}");
            Mod.ShowNotice(L10n.Pick(
                "TTAirship 设置保存失败，已恢复原设置，请检查 Mods/TTAirship.json 权限或只读状态。",
                "Could not save TTAirship settings; previous settings were restored. Check Mods/TTAirship.json permissions or read-only status."));
        }
    }
}
