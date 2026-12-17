using Il2Cpp;
using Il2CppTLD.OptionalContent;
using UnityEngine;

namespace TTAirship;

internal static class R4IronRoad
{
    static OptionalContentManager? cachedManager;
    static OptionalContentConfig? dlc01Config, dlc02Config;
    static float nextRefresh;

    internal static bool ContentAvailable(string name)
    {
        var content = OptionalContentManager.Instance;
        if (content == null || !content.IsReadyToBeUsed) return false;
        if (cachedManager != content)
        {
            cachedManager = content;
            dlc01Config = null;
            dlc02Config = null;
            if (content.m_Configs != null)
            {
                foreach (var config in content.m_Configs)
                {
                    if (config == null) continue;
                    if (config.name == "DLC01") dlc01Config = config;
                    else if (config.name == "DLC02") dlc02Config = config;
                }
            }
        }
        OptionalContentConfig? target = name switch
        {
            "DLC01" => dlc01Config,
            "DLC02" => dlc02Config,
            _ => null
        };
        if (target != null) return content.CanUseContent(target);
        if (content.m_Configs != null)
            foreach (var config in content.m_Configs)
                if (config != null && config.name == name) return content.CanUseContent(config);
        return false;
    }

    internal static void Reset()
    {
        cachedManager = null;
        dlc01Config = null;
        dlc02Config = null;
        nextRefresh = 0;
        R4AirRoutes.SetIronRoadEnabled(false);
        R4AirRoutes.SetFarTerritoryEnabled(true);
    }

    internal static bool Refresh(string scene)
    {
        if (Time.unscaledTime < nextRefresh) return false;
        nextRefresh = Time.unscaledTime + 2f;
        var content = OptionalContentManager.Instance;
        if (content == null || !content.IsReadyToBeUsed) return false;
        return R4AirRoutes.SetIronRoadEnabled(ContentAvailable("DLC02")) |
               R4AirRoutes.SetFarTerritoryEnabled(ContentAvailable("DLC01"));
    }
}
