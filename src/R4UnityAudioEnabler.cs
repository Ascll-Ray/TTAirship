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

    internal const string EmbeddedPluginResourceName = "TTAirship.TTAirshipAudio.dll";
    internal const string AudioPluginFileName = "TTAirshipAudio.dll";

    internal static bool SyncEmbeddedAudioPlugin(string pluginsDir, byte[]? embeddedBytes = null, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(pluginsDir)) return false;
        byte[]? bytes = embeddedBytes;
        if (bytes == null)
        {
            using var stream = typeof(R4UnityAudioEnabler).Assembly.GetManifestResourceStream(EmbeddedPluginResourceName);
            if (stream == null) return false;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            bytes = ms.ToArray();
        }
        if (bytes.Length == 0) return false;

        Directory.CreateDirectory(pluginsDir);
        string targetPath = Path.Combine(pluginsDir, AudioPluginFileName);
        string oldPath = targetPath + ".old";
        try
        {
            if (File.Exists(oldPath)) File.Delete(oldPath);
        }
        catch { }

        try
        {
            if (File.Exists(targetPath))
            {
                byte[] existing = File.ReadAllBytes(targetPath);
                if (existing.AsSpan().SequenceEqual(bytes)) return false;
            }
        }
        catch { }

        string tmpPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmpPath, bytes);
            try
            {
                File.Move(tmpPath, targetPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!File.Exists(targetPath)) throw;
                try { if (File.Exists(oldPath)) File.Delete(oldPath); } catch { }
                File.Move(targetPath, oldPath);
                File.Move(tmpPath, targetPath);
            }
            log?.Invoke($"[TTAirship] Synced embedded {AudioPluginFileName} to {pluginsDir}.");
            return true;
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
        }
    }

    internal static void EnsureEnabledEarly()
    {
        if (checkedEarly) return;
        checkedEarly = true;
        try
        {
            SyncEmbeddedAudioPlugin(MelonLoader.Utils.MelonEnvironment.PluginsDirectory, null, static msg => MelonLogger.Msg(msg));
        }
        catch (Exception ex)
        {
            try { MelonLogger.Msg($"[TTAirship] Embedded audio plugin sync skipped: {ex.Message}"); } catch { }
        }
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
                    "已自动配置飞艇音效，下次启动游戏即可听到飞艇声音。",
                    "Airship sound effects have been set up automatically and will play next time you start the game."),
                AudioEnableOutcome.AlreadyEnabled => L10n.Pick(
                    "当前电脑音频设备未响应，飞艇音效暂时静音（可检查耳机/扬声器连接，或在系统声音设置中关闭独占模式）。",
                    "Your audio device did not respond, so airship sounds are muted for now (check your headphones/speakers or turn off Exclusive Mode in Windows Sound settings)."),
                AudioEnableOutcome.SkippedNoTpk => L10n.Pick(
                    "当前模组加载器版本较旧，飞艇音效暂时静音（更新至 MelonLoader 0.7.3 后即可恢复）。",
                    "Your MelonLoader version is outdated, so airship sounds are muted (update to MelonLoader 0.7.3 to enable them)."),
                AudioEnableOutcome.LockedOrFailed => L10n.Pick(
                    "游戏目录当前无法写入音效设置，以管理员身份运行一次游戏即可开启飞艇音效。",
                    "Could not save audio settings in the game folder — run the game once as Administrator to enable airship sounds."),
                _ => L10n.Pick(
                    "飞艇专属音效暂未适配当前游戏版本，已自动静音，不影响正常飞行。",
                    "Custom airship sounds are not yet supported on this game build and have been muted safely.")
            };

            bannerText = msg;
            bannerUntil = Time.realtimeSinceStartup + 10f;
            MelonLogger.Msg($"[TTAirship] Audio notice (outcome={Outcome}, pluginLoaded={pluginLoaded}, disabled={disabled}, sampleRate={sampleRate}): {msg}");
        }
    }
}
