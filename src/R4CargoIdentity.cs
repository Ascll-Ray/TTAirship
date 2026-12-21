using Il2Cpp;
using Il2CppTLD.Gameplay;
using Il2CppTLD.PDID;
using Il2CppTLD.Placement;
using UnityEngine;

namespace TTAirship;

// Serialized alongside the pose. IDs belong to the game's own save managers.
internal sealed class R4CargoKey
{
    public int InteriorId {get;set;}
    public string Kind {get;set;}="";
    public string Id {get;set;}="";
    public string Name {get;set;}="";
    // Only an authored, previously unnumbered decoration needs a second way
    // to recognize its original when the unmodified scene is loaded again.
    public string? AssetScene {get;set;}
    public string? BakedRegion {get;set;}
    public string? BakedPath {get;set;}
    public string? ScName {get;set;}
    public string? ScNativeScene {get;set;}
    public float[]? ScOrigin {get;set;}
    // These two fields belong to a region's ledger copy. The assigned ID
    // remains available to the shore or player after the authored original retires.
    public bool OriginOnly {get;set;}
    public float[]? ShorePosition {get;set;}
    public R4ShoreDecoration? ShoreDecoration {get;set;}

    internal R4CargoKey Copy()=>(R4CargoKey)MemberwiseClone();
}

internal sealed class R4ShoreDecoration
{
    public float[] Position {get;set;}=Array.Empty<float>();
    public float[] Rotation {get;set;}=Array.Empty<float>();
    public R4CargoPayload Payload {get;set;}=new();
}

internal static class R4CargoIdentity
{
    const string Gear="gear", Furniture="placeable", Decoration="decoration", DecorationBox="decoration-box";

    internal static GameObject? Root(GameObject candidate)
    {
        if(candidate==null)return null;
        DecorationItem? decoration=null;
        for(var t=candidate.transform;t!=null;t=t.parent)
        {
            var go=t.gameObject;
            var gear=go.GetComponent<GearItem>();
            if(gear!=null && (!gear.m_DisableSerialization || Stored(gear)))
                return decoration!=null?decoration.gameObject:go;
            var localDecoration=go.GetComponent<DecorationItem>();
            if(decoration!=null && (localDecoration!=null || go.GetComponent<Container>()?.m_DecorationItems?.Contains(decoration)==true))
                return decoration.gameObject;
            if(go.GetComponent<DropppedDecorationStorageCustomSpawnedItem>()!=null)
                return decoration!=null?decoration.gameObject:go;
            if(go.GetComponent<Placeable>()!=null)
                return go;
            if(localDecoration==null)continue;
            // A separate decoration stacked on furniture still has its own identity.
            // A visual child of a Placeable instead resolves to that Placeable's root.
            decoration=localDecoration;
        }
        return decoration!=null?decoration.gameObject:null;
    }

    static bool Stored(GearItem gear)=>gear.m_InPlayerInventory || gear.m_InsideContainer || gear.m_IsInSatchel;

    internal static bool TryDescribe(GameObject root,bool register,out R4CargoKey key)
        =>ReadKey(root,register?Purpose.Register:Purpose.Match,out key);

    // The native inventory/container postfix runs after the object has been hidden
    // or removed from the placement registry. Its original ID is still on the component.
    internal static bool TryReadKeyForRemoval(GameObject root,out R4CargoKey key)
        =>ReadKey(root,Purpose.Remove,out key);

    internal static string NativeId(GameObject root)
        =>TryReadKeyForRemoval(root,out var key)?key.Id:"";

    enum Purpose { Match,Register,Remove }

    static bool siInteriorLookupDone;
    static System.Reflection.MethodInfo? siUnderMasterInterior;

    internal static bool IsUnderExternalMasterInterior(Transform? t)
    {
        if(t==null)return false;
        if(!siInteriorLookupDone){
            siInteriorLookupDone=true;
            try{
                siUnderMasterInterior=Type.GetType("SeamlessInteriors.SeamlessInteriorsMod, SeamlessInteriors")
                    ?.GetMethod("IsUnderAnyMasterInteriorPublic",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static,
                        null,new[]{typeof(Transform)},null);
            }catch{siUnderMasterInterior=null;}
        }
        if(siUnderMasterInterior==null)return false;
        try{return siUnderMasterInterior.Invoke(null,new object[]{t}) is true;}
        catch{return false;}
    }

    internal static bool HasCompetingPlaceableRecord(string id,Placeable? ignore=null)
    {
        if(string.IsNullOrEmpty(id))return false;
        var registry=PlaceableManager.s_Placeables;
        if(registry==null || !registry.ContainsKey(id))return false;
        var info=registry[id];
        if(info==null)return false;
        if(ignore!=null && info.m_Handle==ignore && info.m_State is PlacementState.Active or PlacementState.Inactive)
            return false;
        return info.m_State==PlacementState.OnPlayer || (info.m_Handle!=null && info.m_Handle!=ignore);
    }

    internal static PlacementState ReadPlacementState(Placeable? placeable,out bool registeredToThisHandle)
    {
        registeredToThisHandle=false;
        if(placeable==null || string.IsNullOrEmpty(placeable.m_Guid))return PlacementState.Unregistered;
        var registry=PlaceableManager.s_Placeables;
        if(registry==null || !registry.ContainsKey(placeable.m_Guid))return PlacementState.Unregistered;
        var info=registry[placeable.m_Guid];
        if(info==null)return PlacementState.Unregistered;
        registeredToThisHandle=info.m_Handle==placeable;
        return info.m_State;
    }

    static bool ReadKey(GameObject root,Purpose purpose,out R4CargoKey key)
    {
        key=null!;
        bool world=purpose!=Purpose.Remove;
        if(root==null || world && !root.activeInHierarchy)return false;
        string kind,id;
        string? path=null,assetScene=null;
        var gear=root.GetComponent<GearItem>();
        if(world && gear!=null && Stored(gear))return false;
        if(root.GetComponent<DropppedDecorationStorageCustomSpawnedItem>() is {} box)
        {
            kind=DecorationBox;id=box.Guid??"";
            if(world && id.Length==0)return false;
        }
        else if(root.GetComponent<Placeable>() is {} placeable)
        {
            if(world){
                var decor=root.GetComponent<DecorationItem>();
                if(decor!=null && (GameManager.GetInventoryComponent()?.DecorationInInventory(decor)==true ||
                    root.GetComponentInParent<Container>()?.m_DecorationItems?.Contains(decor)==true))return false;
                var state=ReadPlacementState(placeable,out bool registeredToThisHandle);
                if(state is PlacementState.OnPlayer or PlacementState.Inactive)return false;
                bool activeRegistered=!placeable.m_Invalidated && state==PlacementState.Active &&
                    registeredToThisHandle && !string.IsNullOrEmpty(placeable.m_Guid);
                if(!activeRegistered){
                    if(purpose==Purpose.Register && IsUnderExternalMasterInterior(root.transform))return false;
                    int layoutId=R14Furnishing.LayoutId(root);
                    if(decor==null && layoutId==0)return false;
                    string addr=placeable.m_Addressable?.AssetGUID??"";
                    if(addr.Length==0 && decor!=null)addr=decor.GetDecorationPrefab()?.AssetGUID??"";
                    if(addr.Length==0 && layoutId==0)return false;
                    if(purpose==Purpose.Register){
                        string prevGuid=placeable.m_Guid??"";
                        bool prevInvalidated=placeable.m_Invalidated;
                        var prevAddr=placeable.m_Addressable;
                        string targetId=prevGuid;
                        bool collision=targetId.Length==0;
                        if(!collision && PlaceableManager.s_Placeables is {} reg && reg.ContainsKey(targetId)){
                            var existingInfo=reg[targetId];
                            bool alreadyMine=existingInfo!=null && existingInfo.m_Handle==placeable &&
                                existingInfo.m_State is PlacementState.Active or PlacementState.Inactive;
                            if(!alreadyMine)collision=true;
                        }
                        if(!collision && PdidTable.GetGameObject(targetId) is {} existingGo && existingGo!=root)
                            collision=true;
                        if(collision)targetId=Guid.NewGuid().ToString("D");
                        if(string.IsNullOrEmpty(placeable.m_Addressable?.AssetGUID) && addr.Length>0)
                            placeable.m_Addressable=new(addr);
                        placeable.m_Invalidated=false;
                        placeable.m_Guid=targetId;
                        bool added=false;
                        try{
                            PlaceableManager.Add(placeable);
                            added=ReadPlacementState(placeable,out bool nowMine)==PlacementState.Active && nowMine;
                        }catch{added=false;}
                        if(!added){
                            placeable.m_Guid=prevGuid;
                            placeable.m_Invalidated=prevInvalidated;
                            placeable.m_Addressable=prevAddr;
                            return false;
                        }
                        if(ObjectGuid.MaybeGetGuidFromGameObject(root)!=targetId)
                            ObjectGuid.MaybeAttachObjectGuidAddOrReplace(root,targetId);
                    }
                }
            }
            kind=Furniture;id=placeable.m_Guid??"";
            if(world && purpose==Purpose.Register && id.Length==0)return false;
        }
        else if(gear!=null)
        {
            if(world && (gear.m_DisableSerialization || gear.m_CookingPotItem?.IsDummyPot()==true))return false;
            kind=Gear;
            id=ObjectGuid.MaybeGetGuidFromGameObject(root)??"";
            if(purpose==Purpose.Register && id.Length==0)
            {
                // GearItem.Serialize reads its cached ObjectGuid and writes the ID to its own proxy.
                // Assign only when first admitted as cargo, before the native scene-save pass.
                id=Guid.NewGuid().ToString("D");
                ObjectGuid.MaybeAttachObjectGuidAddOrReplace(root,id);
                gear.m_ObjectGuid=root.GetComponent<ObjectGuid>();
                if(gear.m_ObjectGuid==null || ObjectGuid.MaybeGetGuidFromGameObject(root)!=id)return false;
            }
        }
        else if(root.GetComponent<DecorationItem>() is {} decoration)
        {
            kind=Decoration;
            if(world && (GameManager.GetInventoryComponent()?.DecorationInInventory(decoration)==true ||
                root.GetComponentInParent<Container>()?.m_DecorationItems?.Contains(decoration)==true))return false;
            id=ObjectGuid.MaybeGetGuidFromGameObject(root)??"";
            if(purpose==Purpose.Register && id.Length==0){
                path=BakedPath(root.transform);
                if(path!=null)assetScene=root.scene.name;
                id=Guid.NewGuid().ToString("D");
                ObjectGuid.MaybeAttachObjectGuidAddOrReplace(root,id);
                if(ObjectGuid.MaybeGetGuidFromGameObject(root)!=id)return false;
            }
        }
        else return false;
        string name=root.name;
        if(name.EndsWith("(Clone)",StringComparison.Ordinal))
            name=name[..^7].TrimEnd();
        if(name.Length==0 && (world || id.Length==0))return false;
        key=new R4CargoKey{Kind=kind,Id=id,Name=name,AssetScene=assetScene,BakedPath=path,
            BakedRegion=path==null?null:GameManager.m_ActiveScene};
        if(purpose!=Purpose.Match){
            key.InteriorId=R14Furnishing.LayoutId(root);
            if(key.InteriorId!=0)key.BakedRegion=key.BakedPath=key.AssetScene=null;
        }
        return true;
    }

    internal static string? BakedPath(Transform node,Dictionary<string,GameObject[]>? sceneRoots=null)
    {
        var path=new Stack<string>();
        for(Transform? part=node;part!=null;part=part.parent){
            string name=part.name;
            if(name.EndsWith("(Clone)",StringComparison.Ordinal))return null;
            int index=0;
            var parent=part.parent;
            if(parent!=null){
                for(int i=0;i<part.GetSiblingIndex();i++)
                    if(parent.GetChild(i).name==name)index++;
            }else{
                var sc=part.gameObject.scene;
                GameObject[] roots;
                if(sceneRoots!=null){
                    string sname=sc.name??"";
                    if(!sceneRoots.TryGetValue(sname,out roots!))
                        roots=sceneRoots[sname]=sc.GetRootGameObjects();
                }else roots=sc.GetRootGameObjects();
                foreach(var root in roots){
                    if(root==part.gameObject)break;
                    if(root.name==name)index++;
                }
            }
            path.Push(name.Length+":"+name+"#"+index);
        }
        return string.Join("/",path);
    }

    internal static Placeable? RegisteredFurniture(string id)
    {
        var registry=PlaceableManager.s_Placeables;
        // PlaceableInfo is an IL2CPP value type represented by a managed class.
        // The generic out wrapper reserves one pointer for its handle AND state.
        // The indexer returns the complete boxed value.
        return registry!=null && registry.ContainsKey(id)?registry[id]?.m_Handle:null;
    }

    internal static GameObject? TryFindSaved(R4CargoKey key)
    {
        if(key==null || string.IsNullOrEmpty(key.Id))return null;
        GameObject? found=null;
        if(key.Kind==Furniture)
        {
            var furniture=RegisteredFurniture(key.Id);
            if(furniture!=null)found=furniture.gameObject;
        }
        else if(key.Kind==DecorationBox)
        {
            var spawned=CustomSpawnedItemManager.s_Items;
            if(spawned!=null)for(int i=0;i<spawned.Count;i++)
            {
                var item=spawned[i];
                if(item==null || item.Guid!=key.Id || item.TryCast<DropppedDecorationStorageCustomSpawnedItem>()==null)continue;
                if(found!=null)return null;
                found=item.gameObject;
            }
        }
        else if(key.Kind is Gear or Decoration)
            found=PdidTable.GetGameObject(key.Id);
        if(found==null || !TryDescribe(found,false,out var actual) || actual.Kind!=key.Kind || actual.Id!=key.Id)
            return null;
        return found;
    }

    internal static bool Matches(R4CargoKey expected,R4CargoKey actual,
        Vector3 savedWorld,Quaternion savedRotation,Vector3 actualWorld,Quaternion actualRotation)
    {
        if(expected==null || actual==null || expected.Kind!=actual.Kind || expected.Id!=actual.Id ||
            string.IsNullOrEmpty(expected.Kind))return false;
        bool identified=!string.IsNullOrEmpty(expected.Id);
        if(!identified && (expected.Kind!=Decoration || string.IsNullOrEmpty(expected.Name) || expected.Name!=actual.Name))
            return false;
        // Unity and some native placement routines round a restored transform. A matching ID
        // in the backpack, on the ground elsewhere or manually placed anew is not a restore.
        float radius=identified?.35f:.035f;
        return (actualWorld-savedWorld).sqrMagnitude<=radius*radius &&
            Quaternion.Angle(savedRotation,actualRotation)<=(identified?20f:3f);
    }
}
