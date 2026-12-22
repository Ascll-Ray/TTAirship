using Il2Cpp;
using UnityEngine;

namespace TTAirship;

internal static class R4NativeTravel
{
    // CameraFade can be interrupted by returning to the menu or loading another save.
    sealed record Departure(R4AirRoutes.Endpoint Gate,string Spawn,string Slot,Func<string?> Seal,
        Action<string> Failed,float Deadline);
    static Departure? fading;
    static Departure? requested;
    static SceneTransitionData? previousRequest;
    static float playableSeconds;

    internal static void Start(R4AirRoutes.Endpoint gate,string spawnPoint,string slot,Func<string?> seal,Action<string> failed)
    {
        if(fading!=null || requested!=null)throw new InvalidOperationException(L10n.Pick("正在进入航线。","The airship is already entering a route."));
        if(string.IsNullOrWhiteSpace(spawnPoint))throw new InvalidOperationException(L10n.Pick("前方航线暂不可通行。","This route is not available right now."));
        float duration=GameManager.m_SceneTransitionFadeOutTime;
        var departure=new Departure(gate,spawnPoint,slot,seal,failed,Time.realtimeSinceStartup+duration+4);
        fading=departure;
        try { CameraFade.FadeOut(duration,0,(Action)(()=>Load(departure))); }
        catch { fading=null;throw; }
    }

    internal static string CheckDeparture(R4AirRoutes.Endpoint gate,string? expectedSlot=null)
    {
        string slot=SaveGameSystem.GetCurrentSaveName();
        if(string.IsNullOrEmpty(slot) || GameManager.IsMainMenuActive() || GameManager.IsStoryMode() ||
            GameManager.m_ActiveScene!=gate.Scene || (expectedSlot!=null && slot!=expectedSlot))
            throw new InvalidOperationException(L10n.Pick("当前存档或出发地区已改变。","The active save or departure region has changed."));
        var transition=GameManager.m_SceneTransitionData;
        if(transition==null || gate.Scene==gate.Destination || !GameManager.IsOutDoorsScene(gate.Scene) ||
            !GameManager.IsOutDoorsScene(gate.Destination))
            throw new InvalidOperationException(L10n.Pick("前方地区当前无法进入。","The destination region is currently unavailable."));
        if(transition.m_PendingLifeAfterDeathSpawnPoint!=default)
            throw new InvalidOperationException(L10n.Pick("人物状态尚未就绪，请稍后再试。","Your character is not ready to travel yet. Try again shortly."));
        if(GameManager.GetPlayerManagerComponent()?.PlayerIsDead()!=false)
            throw new InvalidOperationException(L10n.Pick("当前状态无法随飞艇跨区。","You cannot travel to another region right now."));
        if(gate.Dlc=="DLC02" && !R4IronRoad.ContentAvailable("DLC02"))
            throw new InvalidOperationException(L10n.Pick("此航线需要铁路 DLC。","This route requires the Iron Road DLC."));
        if((gate.Dlc=="DLC01" || (gate.Scene=="TracksRegion" && gate.Destination=="LongRailTransitionZone")) && !R4IronRoad.ContentAvailable("DLC01"))
            throw new InvalidOperationException(L10n.Pick("此航线需要远境 DLC。","This route requires Tales from the Far Territory."));
        return slot;
    }

    // LoadScene checks AllowedToSave again and can load without saving when it is false.
    // Use the game's airborne-save option for the synchronous call only. The rider
    // remains in their actual pose and all other native save conditions still apply.
    internal static string? WaitingReason(Action? loadWhenReady=null)
    {
        if(GameManager.m_BlockSceneTransition)return L10n.Pick("游戏暂时锁定了地区切换。","The game is temporarily blocking region changes.");
        if(InterfaceManager.IsPanelLoadingEnabledOrLoading())return L10n.Pick("游戏正在显示加载界面。","A loading screen is open.");
        if(SaveGameSystem.IsRestoreInProgress())return L10n.Pick("游戏正在恢复存档。","The game is restoring your save.");
        bool enableForFlight=!GameManager.m_AllowSaveWithoutGrounding;
        bool compareGroundCheck=loadWhenReady!=null && enableForFlight && !GameManager.AllowedToSave(SaveState.InMemory);
        try {
            if(enableForFlight)GameManager.m_AllowSaveWithoutGrounding=true;
            if(!GameManager.AllowedToSave(SaveState.InMemory))return L10n.Pick("游戏暂时无法保存出发地区。","The game cannot save the departure region yet.");
            if(compareGroundCheck)MelonLoader.MelonLogger.Msg("飞艇航线：原版常规保存检查未通过，启用空中保存后已通过。");
            loadWhenReady?.Invoke();
            return null;
        }finally {if(enableForFlight)GameManager.m_AllowSaveWithoutGrounding=false;}
    }

    static void Load(Departure departure)
    {
        if(!ReferenceEquals(fading,departure))return;
        fading=null;
        try {
            CheckDeparture(departure.Gate,departure.Slot);
            var reason=departure.Seal() ?? WaitingReason(()=>RequestScene(departure));
            if(reason!=null)Abort(departure,reason);
        }catch(Exception error){Abort(departure,error.Message);}
    }

    static void RequestScene(Departure departure)
    {
        var previous=GameManager.m_SceneTransitionData;
        string sourceKey=previous.m_SceneSaveFilenameCurrent;
        if(string.IsNullOrEmpty(sourceKey))sourceKey=departure.Gate.Scene;
        // The second argument names the source save block for native LoadScene.
        GameManager.m_SceneTransitionData=new SceneTransitionData {
            m_SceneSaveFilenameCurrent=sourceKey,m_SceneSaveFilenameNextLoad=departure.Gate.Destination,
            m_SpawnPointName=departure.Spawn,m_TeleportPlayerSaveGamePosition=false,
            m_PosBeforeInteriorLoad=previous.m_PosBeforeInteriorLoad,m_GameRandomSeed=previous.m_GameRandomSeed,
            m_LastOutdoorScene=previous.m_LastOutdoorScene
        };
        requested=departure;previousRequest=previous;playableSeconds=0;
        try { GameManager.LoadScene(departure.Gate.Destination,sourceKey); }
        catch {
            // A third-party postfix may throw after the native load has taken ownership.
            if(!StillPlayingSource(departure))return;
            ForgetRequest();GameManager.m_SceneTransitionData=previous;throw;
        }
    }

    internal static void Tick()
    {
        float now=Time.realtimeSinceStartup;
        if(fading is {} fade && now>=fade.Deadline){
            fading=null;
            Abort(fade,L10n.Pick("跨区切换被打断，重新驶入航线出口即可再试。","Region travel was interrupted. Fly back into the route exit to try again."));
        }
        if(requested is not {} departure)return;
        if(GameManager.m_ActiveScene==departure.Gate.Destination){ForgetRequest();return;}
        if(!StillPlayingSource(departure)){playableSeconds=0;return;}
        // Time counts only while native gameplay is available in the old map.
        // Loading screens, additive loads and restoration can take arbitrarily long.
        // A stalled renderer or a suspended process is not four seconds of gameplay.
        playableSeconds+=Mathf.Min(Time.unscaledDeltaTime,.125f);
        if(playableSeconds<4)return;
        var previous=previousRequest;
        ForgetRequest();
        if(previous!=null)GameManager.m_SceneTransitionData=previous;
        Abort(departure,L10n.Pick("未能进入下一地区，重新驶入航线出口即可再试。","Could not enter the next region yet. Fly back into the route exit to try again."));
    }

    static bool StillPlayingSource(Departure departure)=>GameManager.m_ActiveScene==departure.Gate.Scene &&
        !GameManager.IsMainMenuActive() && !InterfaceManager.IsPanelLoadingEnabledOrLoading() &&
        !SceneManager.IsLoading() && !SaveGameSystem.IsRestoreInProgress() &&
        SaveGameSystem.GetCurrentSaveName()==departure.Slot && GameManager.GetPlayerManagerComponent()!=null;

    static void ForgetRequest(){requested=null;previousRequest=null;}

    static void Abort(Departure departure,string reason)
    {
        try {
            if(GameManager.m_ActiveScene==departure.Gate.Scene && !InterfaceManager.IsPanelLoadingEnabledOrLoading())
                CameraFade.FadeIn(.2f,0,null);
        }finally {departure.Failed(reason);}
    }

    internal static void Cancel(){fading=null;ForgetRequest();}
}
