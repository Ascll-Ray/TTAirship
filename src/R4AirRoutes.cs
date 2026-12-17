using System.Numerics;
using System.Text.Json;

namespace TTAirship;

internal static partial class R4AirRoutes
{
    internal const float TriggerRadius = 50;

    internal sealed partial record Endpoint(string Id, string Scene, string Destination, string Name,
        string ArrivalSpawn, Vector3 Anchor, Vector3 Gate, Vector3 Outward, float MinRootY, float ApproachY,
        string SourceTarget, string SourceSpawn, string Dlc = "");

    private sealed class Row
    {
        public string Id { get; set; } = "";
        public string Scene { get; set; } = "";
        public string Destination { get; set; } = "";
        public string Name { get; set; } = "";
        public string ArrivalSpawn { get; set; } = "";
        public string SourceTarget { get; set; } = "";
        public string SourceSpawn { get; set; } = "";
        public string Dlc { get; set; } = "";
        public float[] Anchor { get; set; } = Array.Empty<float>();
        public float[] Gate { get; set; } = Array.Empty<float>();
        public float[] Outward { get; set; } = Array.Empty<float>();
        public float MinRootY { get; set; }
        public float ApproachY { get; set; }
    }

    private static readonly (Dictionary<string, Endpoint[]> All, Dictionary<string, Endpoint[]> BaseOnly) Tables = Load();

    private static (Dictionary<string, Endpoint[]> All, Dictionary<string, Endpoint[]> BaseOnly) Load()
    {
        using var stream = typeof(R4AirRoutes).Assembly.GetManifestResourceStream("TTAirship.R4AirRoutes.json")
            ?? throw new InvalidDataException("Missing aerial route resource");
        var rows = JsonSerializer.Deserialize<Row[]>(stream) ?? throw new InvalidDataException("Missing aerial route data");
        static Vector3 V(float[] v) => new(v[0], v[1], v[2]);
        var all = rows.Select(r => new Endpoint(r.Id, r.Scene, r.Destination, r.Name, r.ArrivalSpawn,
                V(r.Anchor), V(r.Gate), Vector3.Normalize(V(r.Outward)), r.MinRootY, r.ApproachY,
                r.SourceTarget, r.SourceSpawn, r.Dlc))
            .GroupBy(e => e.Scene, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        var baseOnly = new Dictionary<string, Endpoint[]>(all, StringComparer.Ordinal);
        if (all.TryGetValue(MainlandPort, out var port))
            baseOnly[MainlandPort] = port.Where(e => !string.Equals(e.Dlc, "DLC02", StringComparison.Ordinal)).ToArray();
        return (all, all);
    }

    internal const string FerryId="iron-road-fulmar";
    internal const string MainlandPort="WhalingStationRegion";
    static bool ironRoadEnabled;
    static bool farTerritoryEnabled=true;
    internal static int Revision {get;private set;}
    internal static bool SetIronRoadEnabled(bool enabled)
    {
        if(ironRoadEnabled==enabled)return false;
        ironRoadEnabled=enabled;
        Revision++;
        return true;
    }
    internal static bool SetFarTerritoryEnabled(bool enabled)
    {
        if(farTerritoryEnabled==enabled)return false;
        farTerritoryEnabled=enabled;
        Revision++;
        return true;
    }
    static bool RouteEnabled(Endpoint e)
        => (e.Scene!=MainlandPort || !string.Equals(e.Dlc,"DLC02",StringComparison.Ordinal) || ironRoadEnabled)
        && (e.Scene!="TracksRegion" || e.Destination!="LongRailTransitionZone" || farTerritoryEnabled);
    internal static Endpoint[] From(string scene)=>Tables.All.TryGetValue(scene,out var items)?items.Where(RouteEnabled).ToArray():Array.Empty<Endpoint>();
    internal static Endpoint[] AllFrom(string scene)=>Tables.All.TryGetValue(scene,out var items)?items:Array.Empty<Endpoint>();
    internal static string RegionDisplayName(string scene)
    {
        var items=AllFrom(scene);
        return items.Length>0 ? Peer(items[0]).DisplayName : scene;
    }
    internal static string DestinationSpawn(Endpoint endpoint)=>Peer(endpoint).ArrivalSpawn;

    internal static Endpoint Peer(Endpoint e) => AllFrom(e.Destination).Single(other => other.Id == e.Id && other.Destination == e.Scene);

    internal static Vector3 ArrivalCenter(Endpoint e,float distance,float lateral,float height)
    {
        // This exterior scene represents the prison yard inside the walls.
        if(e.Scene=="BlackrockPrisonSurvivalZone"){distance=55;lateral=0;}
        var inward=-e.Outward;
        return e.Gate+inward*distance+Vector3.Cross(Vector3.UnitY,inward)*lateral+Vector3.UnitY*height;
    }

    internal static float HorizontalDistanceSquared(Endpoint e, Vector3 center)
    {
        float x=center.X-e.Gate.X, z=center.Z-e.Gate.Z;
        return x*x+z*z;
    }

    internal static bool Contains(Endpoint e, Vector3 center) =>
        HorizontalDistanceSquared(e,center)<=TriggerRadius*TriggerRadius;

    internal static float LateralOffset(Endpoint e, Vector3 center) =>
        (center.X-e.Gate.X)*e.Outward.Z-(center.Z-e.Gate.Z)*e.Outward.X;

    internal static Endpoint? Nearest(Endpoint[] gates, Vector3 center, HashSet<string>? excluded, out float squaredDistance)
    {
        Endpoint? nearest=null;
        squaredDistance=float.PositiveInfinity;
        foreach(var e in gates){
            if(excluded?.Contains(e.Id)==true)continue;
            float distance=HorizontalDistanceSquared(e,center);
            if(distance<squaredDistance || distance==squaredDistance && string.CompareOrdinal(e.Id,nearest?.Id)<0){
                nearest=e;squaredDistance=distance;
            }
        }
        return nearest;
    }
}
