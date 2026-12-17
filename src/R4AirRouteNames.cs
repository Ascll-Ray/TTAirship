namespace TTAirship;

internal static partial class R4AirRoutes
{
    internal sealed partial record Endpoint
    {
        internal string DisplayName => AirshipOptions.English ? EnglishRegionName(Destination, Name) : Name;
    }

    internal static string EnglishRegionName(string scene, string fallbackName) => scene switch
    {
        "AirfieldRegion" => "Forsaken Airfield",
        "AshCanyonRegion" => "Ash Canyon",
        "BlackrockPrisonSurvivalZone" => "Blackrock Prison Yard",
        "BlackrockRegion" => "Blackrock",
        "BlackrockTransitionZone" => "Keeper's Pass North",
        "CanneryRegion" => "Bleak Inlet",
        "CanyonRoadTransitionZone" => "Keeper's Pass South",
        "CoastalRegion" => "Coastal Highway",
        "CrashMountainRegion" => "Timberwolf Mountain",
        "DamRiverTransitionZoneB" => "Winding River",
        "HighwayTransitionZone" => "Crumbling Highway",
        "HubRegion" => "Transfer Pass",
        "LakeRegion" => "Mystery Lake",
        "LongRailTransitionZone" => "Far Range Branch Line",
        "MarshRegion" => "Forlorn Muskeg",
        "MiningRegion" => "Zone of Contamination",
        "MountainPassRegion" => "Sundered Pass",
        "MountainTownRegion" => "Mountain Town",
        "RavineTransitionZone" => "Ravine",
        "RiverValleyRegion" => "Hushed River Valley",
        "RuralRegion" => "Pleasant Valley",
        "TracksRegion" => "Broken Railroad",
        "PortRemnantRegion" => "Port Remnant",
        "IslandATrackSection1" => "Anna Island Track Section 1",
        "IslandATrackSection2" => "Anna Island Track Section 2",
        "IslandATrackSection3" => "Anna Island Track Section 3",
        "IslandATrackSection4" => "Anna Island Track Section 4",
        "IslandATrackSection5" => "Anna Island Track Section 5",
        "IslandATrackSection6" => "Anna Island Track Section 6",
        MainlandPort => "Desolation Point",
        _ when fallbackName == "巨釜岛港口" => "Port Remnant",
        _ => fallbackName
    };
}
