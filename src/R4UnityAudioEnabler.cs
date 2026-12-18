using MelonLoader;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace TTAirship;

internal static class R4UnityAudioEnabler
{
    static bool checkedEarly;
    static bool runtimeNotified;
    static string bannerText = "";
    static float bannerUntil;

    internal static AudioEnableOutcome Outcome { get; private set; } = AudioEnableOutcome.NotChecked;

    internal static void EnsureEnabledEarly()
    {
        if (checkedEarly) return;
        checkedEarly = true;
        try
        {
            if (AppDomain.CurrentDomain.GetData("TTAirship.AudioOutcome") is int pluginOutcome &&
                Enum.IsDefined(typeof(AudioEnableOutcome), pluginOutcome))
            {
                var recorded = (AudioEnableOutcome)pluginOutcome;
                if (recorded is AudioEnableOutcome.PatchedThisBoot or AudioEnableOutcome.AlreadyEnabled)
                {
                    Outcome = recorded;
                    return;
                }
            }
            string ggmPath = R4GlobalAudioPatcher.ResolveGlobalGameManagersPath();
            Outcome = R4GlobalAudioPatcher.PatchFileIfDisabled(ggmPath, "[TTAirship]", null, static msg => MelonLogger.Msg(msg));
        }
        catch (Exception ex)
        {
            Outcome = AudioEnableOutcome.LockedOrFailed;
            try { MelonLogger.Msg($"[TTAirship] Early Unity audio check skipped: {ex.Message}"); } catch { }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static AudioEnableOutcome PatchFileIfDisabled(string ggmPath, Stream? customTpkStream = null, Action<string>? log = null)
        => R4GlobalAudioPatcher.PatchFileIfDisabled(ggmPath, "[TTAirship]", customTpkStream, log);

    internal static string ActiveBanner(float realtimeNow)
        => realtimeNow < bannerUntil ? bannerText : "";

    internal static void ClearBanner()
    {
        bannerText = "";
        bannerUntil = 0f;
    }

    internal static void CheckRuntimeOnBoard()
    {
        if (runtimeNotified) return;
        runtimeNotified = true;

        bool disabled = false;
        int sampleRate = 0;
        bool pluginLoaded = AppDomain.CurrentDomain.GetData("TTAirship.PluginLoaded") is true;
        try
        {
            disabled = AudioSettings.unityAudioDisabled;
            sampleRate = AudioSettings.GetSampleRate();
            MelonLogger.Msg($"[TTAirship] Unity audio runtime status: disabled={disabled}, sampleRate={sampleRate}, pluginLoaded={pluginLoaded}, earlyOutcome={Outcome}.");
        }
        catch (Exception ex)
        {
            MelonLogger.Msg($"[TTAirship] Unity audio runtime check skipped: {ex.Message}");
            return;
        }

        if (disabled || sampleRate <= 0)
        {
            string msg = Outcome switch
            {
                AudioEnableOutcome.PatchedThisBoot => L10n.Pick(
                    "已自动开启飞艇音效通道，重启一次游戏后即可听到全部飞艇声音。",
                    "Airship audio channel auto-enabled — restart the game once to hear all airship sounds."),
                _ when !pluginLoaded => L10n.Pick(
                    "当前未开启音效通道，飞艇专属音效静音（请确认 TTAirshipAudio.dll 已放入游戏目录的 Plugins 文件夹并重启游戏）。",
                    "Unity audio channel is disabled; custom airship sounds are muted (ensure TTAirshipAudio.dll is in TheLongDark/Plugins and restart)."),
                AudioEnableOutcome.AlreadyEnabled => L10n.Pick(
                    "音效通道已开启，但系统音频设备初始化失败（请在 Windows 声音设置中关闭当前耳机/扬声器的“独占模式”后重启游戏）。",
                    "Unity audio is enabled, but the sound device failed to initialize (disable Windows Sound 'Exclusive Mode' on your playback device and restart)."),
                AudioEnableOutcome.SkippedNoTpk => L10n.Pick(
                    "当前 MelonLoader 版本过旧，无法开启新版游戏音效通道（请升级至 MelonLoader 0.7.3 并重启游戏）。",
                    "MelonLoader is too old to unlock Unity 6 audio (please update to MelonLoader 0.7.3 and restart)."),
                AudioEnableOutcome.LockedOrFailed => L10n.Pick(
                    "无法写入游戏音效配置（请关闭占用程序，或右键 tld.exe 以管理员身份运行一次游戏）。",
                    "Could not write globalgamemanagers (run tld.exe once as Administrator to unlock custom audio)."),
                _ => L10n.Pick(
                    "未能识别当前游戏的音效配置结构，飞艇专属音效暂时静音（请查看 MelonLoader/Latest.log 中的 TTAirshipAudio 日志）。",
                    "Unrecognized globalgamemanagers audio layout; custom airship sounds are muted (check TTAirshipAudio in MelonLoader/Latest.log).")
            };

            bannerText = msg;
            bannerUntil = Time.realtimeSinceStartup + 15f;
            MelonLogger.Msg(msg);
            try { Il2Cpp.HUDMessage.AddMessage(msg, false, true); } catch { }
        }
    }
}
