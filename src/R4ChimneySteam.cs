using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace TTAirship;

internal readonly record struct ExhaustDrive(
    bool Active,
    float SpawnRate,
    float ExitSpeed,
    float Buoyancy,
    float StartSize,
    float GrowthRate,
    float Lifetime,
    float Opacity,
    float Whiteness,
    float Turbulence,
    bool ChuffActive,
    float ChuffBeat);

internal sealed class R4ChimneySteam : IDisposable
{
    internal static readonly Vector3 StackCenter = new(6.6458f, 4.865f, 11.9167f);
    internal const float CapBottomY = 4.965f, CapTopY = 5.045f, CapRadius = 0.33f;
    internal const int MaxPuffs = 72;

    struct Puff
    {
        public bool Active;
        public Vector3 WorldPos;
        public Vector3 WorldVel;
        public float Age;
        public float Life;
        public float Size;
        public float Growth;
        public float Opacity;
        public float Whiteness;
        public float Turbulence;
        public float Rotation;
        public float Spin;
        public int Tile;
    }

    readonly Transform hull;
    readonly GameObject holder;
    readonly Mesh mesh;
    readonly MeshRenderer renderer;
    readonly Material material;
    readonly Texture2D texture;

    readonly Puff[] puffs = new Puff[MaxPuffs];
    readonly int[] drawOrder = new int[MaxPuffs];
    readonly float[] sortDistSq = new float[MaxPuffs];

    readonly Vector3[] meshVertices = new Vector3[MaxPuffs * 4];
    readonly Vector2[] meshUvs = new Vector2[MaxPuffs * 4];
    readonly Color32[] meshColors = new Color32[MaxPuffs * 4];

    readonly Il2CppStructArray<Vector3> nativeVertices = new(MaxPuffs * 4);
    readonly Il2CppStructArray<Vector2> nativeUvs = new(MaxPuffs * 4);
    readonly Il2CppStructArray<Color32> nativeColors = new(MaxPuffs * 4);

    float spawnAccumulator;
    Vector3 lastHullPosition;
    bool hasLastHullPosition;
    Vector3 lastStackWorld, smoothedStackVel;
    bool hasLastStackWorld;
    bool disposed;
    uint rng = 0x5A17D3u;
    int lastAliveCount;
    float lastDaylight = 1f;
    Vector3 lastCamPos, lastHullPosRender;
    Quaternion lastCamRot = Quaternion.identity, lastHullRotRender = Quaternion.identity;

    internal bool RendererEnabled => !disposed && renderer != null && renderer.enabled;
    internal int HolderLayer => holder != null ? holder.layer : -1;
    internal Mesh SharedMesh => mesh;

    internal R4ChimneySteam(Transform hullRoot, Action<UObject> own)
    {
        hull = hullRoot;
        lastHullPosition = hull.position;
        hasLastHullPosition = true;

        holder = new GameObject("R4_ChimneySteam");
        // Attach to hullRoot so active state, scene transitions and layer stay synchronized;
        // vertices are transformed into hull local space while puffs step in world space.
        holder.layer = hullRoot.gameObject.layer;
        holder.transform.SetParent(hullRoot, false);

        texture = CreateCloudAtlas();
        own(texture);

        var shader = Shader.Find("Sprites/Default");
        if (shader == null || !shader.isSupported)
        {
            var fallback = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            if (fallback != null && fallback.isSupported) shader = fallback;
            else shader ??= fallback;
        }
        if (shader == null || !shader.isSupported)
            throw new InvalidOperationException("Missing supported chimney steam shader.");
        MelonLoader.MelonLogger.Msg($"R4 chimney steam shader: {shader.name}");
        material = new Material(shader)
        {
            name = "R4_ChimneySteamMat",
            mainTexture = texture,
            renderQueue = 3000
        };
        if (material.HasProperty("_TintColor"))
            material.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        material.SetInt("_ZWrite", 0);
        own(material);

        mesh = new Mesh { name = "R4_ChimneySteamMesh" };
        mesh.MarkDynamic();
        own(mesh);

        var triangles = new int[MaxPuffs * 6];
        for (int i = 0; i < MaxPuffs; i++)
        {
            int vi = i * 4;
            int ti = i * 6;
            triangles[ti] = vi;
            triangles[ti + 1] = vi + 3;
            triangles[ti + 2] = vi + 2;
            triangles[ti + 3] = vi;
            triangles[ti + 4] = vi + 2;
            triangles[ti + 5] = vi + 1;
            ClearQuad(i);
        }

        CopyToNative();
        mesh.vertices = nativeVertices;
        mesh.uv = nativeUvs;
        mesh.colors32 = nativeColors;
        mesh.triangles = new Il2CppStructArray<int>(triangles);
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(120f, 120f, 120f));

        holder.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = holder.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
    }

    internal static float HullOuterHalfWidth(float y, float z)
    {
        if (y <= 4.77f)
        {
            float axialCabin = Math.Clamp(1f - MathF.Pow(MathF.Abs(z - 4f) / 22f, 2.2f), 0.35f, 1f);
            return 5.55f * axialCabin;
        }
        float dy = (y - 7.3f) / 5.2f;
        float yProfile = Math.Clamp(1f - 0.14f * dy * dy, 0.55f, 1f);
        float zScale = Math.Clamp(1f - 0.04f * MathF.Pow(MathF.Abs(z) / 12f, 1.8f), 0.35f, 1.02f);
        if (z > 15f) zScale *= Math.Clamp(1f - (z - 15f) / 14f, 0.25f, 1f);
        else if (z < -12f) zScale *= Math.Clamp(1f - (-12f - z) / 20f, 0.25f, 1f);

        float tBelly = Math.Clamp((y - 4.77f) / 1.15f, 0f, 1f);
        tBelly = tBelly * tBelly * (3f - 2f * tBelly);
        float roofWidth = 5.55f * zScale;
        float bellyWidth = 7.18f * yProfile * zScale;
        return roofWidth + (bellyWidth - roofWidth) * tBelly;
    }

    internal static ExhaustDrive EvaluateDrive(SteamPlant plant, bool fireBurning, float airspeedMps)
    {
        bool residualHeat = (plant.Temperature > 105f || plant.Pressure > 5f) && plant.BoilerLitres > 0.05f;
        bool engineSteam = plant.SupplyingSteam && (plant.EngineRunning || plant.MainSteamWheel > 0.05f);
        bool reliefBlow = plant.Relief > 0.01f && plant.Pressure > 1f;
        bool heatActive = fireBurning || residualHeat;

        if (!heatActive && !engineSteam && !reliefBlow)
            return default;

        float tempNorm = Math.Clamp((plant.Temperature - 95f) / 500f, 0f, 1f);
        float airFactor = fireBurning ? (0.35f + 0.65f * Math.Clamp(plant.Air, 0f, 1f)) : 0.25f;
        if (plant.FireDamped) airFactor *= 0.45f;
        if (!fireBurning && residualHeat)
            airFactor *= Math.Clamp(Math.Max(tempNorm, plant.Pressure / 45f), 0.18f, 0.75f);

        float heatLevel = heatActive
            ? Math.Clamp(tempNorm * airFactor + (fireBurning ? 0.22f * airFactor : 0f), 0.12f, 1f)
            : 0f;

        float spawnRate = heatActive ? (3.5f + 5.5f * heatLevel) : 0f;
        float exitSpeed = heatActive ? (0.55f + 0.45f * heatLevel) : 0.5f;
        float buoyancy = heatActive ? (0.65f + 0.45f * heatLevel) : 0.6f;
        float startSize = heatActive ? (0.42f + 0.16f * heatLevel) : 0.44f;
        float growthRate = heatActive ? (0.72f + 0.28f * heatLevel) : 0.78f;
        float lifetime = heatActive ? (1.6f + 0.75f * heatLevel) : 1.7f;
        float opacity = heatActive ? (0.10f + 0.09f * heatLevel) : 0f;
        float whiteness = heatActive
            ? (fireBurning && plant.BoilerLitres <= 0.05f ? 0.56f : 0.70f + 0.08f * heatLevel)
            : 0.85f;
        float turbulence = heatActive ? (0.28f + 0.15f * heatLevel) : 0.25f;

        bool chuffActive = false;
        float chuffBeat = 0f;

        if (engineSteam)
        {
            float valve = Math.Clamp(plant.MainSteamWheel, 0f, 1f);
            float pressureFactor = Math.Clamp(plant.Pressure / 55f, 0.15f, 1f);
            float rpmNorm = Math.Clamp(plant.EngineRpm / 220f, 0f, 1f);
            float loadNorm = Math.Clamp(plant.EngineLoad / 100f, 0f, 1f);
            float engineLevel = Math.Clamp(valve * (0.25f + 0.45f * rpmNorm + 0.30f * loadNorm) * (0.45f + 0.55f * pressureFactor), 0.15f, 1f);

            // 2 piston beats per crank revolution at low RPM, smoothing into a steady wake at cruise RPM.
            float radians = plant.EnginePhase * (MathF.PI / 180f);
            float cos = MathF.Cos(radians);
            chuffBeat = cos * cos;
            float chuffBlend = plant.EngineRpm > 0.5f ? Math.Clamp(1f - (plant.EngineRpm - 45f) / 130f, 0f, 1f) : 0f;
            chuffActive = chuffBlend > 0.02f;

            float pulseMult = 1f + chuffBlend * (chuffBeat * 1.4f - 0.55f);
            float engineSpawn = (13f + 12f * engineLevel) * pulseMult;
            float engineSpeed = (1.15f + 1.05f * engineLevel) * (1f + 0.30f * chuffBlend * (chuffBeat - 0.4f));

            // Target ~24-32 m visible wake at 16.7 m/s (60 km/h) cruise speed.
            float wakeLife = Math.Clamp(1.65f + 0.28f * engineLevel - Math.Clamp((airspeedMps - 14f) * 0.015f, 0f, 0.18f), 1.45f, 1.95f);

            spawnRate = MathF.Max(spawnRate * 0.5f + engineSpawn, engineSpawn);
            exitSpeed = MathF.Max(exitSpeed, engineSpeed);
            buoyancy = MathF.Max(buoyancy, 0.95f + 0.70f * engineLevel);
            startSize = MathF.Max(startSize, 0.56f + 0.22f * engineLevel);
            growthRate = MathF.Max(growthRate, 1.15f + 0.52f * engineLevel);
            lifetime = MathF.Max(lifetime, wakeLife);
            opacity = MathF.Max(opacity, (0.23f + 0.13f * engineLevel) * (0.86f + 0.14f * pulseMult));
            whiteness = MathF.Max(whiteness, 0.90f + 0.05f * engineLevel);
            turbulence = MathF.Max(turbulence, 0.34f + 0.20f * engineLevel);
        }

        if (reliefBlow)
        {
            float reliefScale = Math.Clamp(plant.Relief, 0f, 1f) * Math.Clamp(plant.Pressure / 70f, 0.25f, 1f);
            spawnRate += 14f * reliefScale;
            exitSpeed += 1.65f * reliefScale;
            buoyancy += 1.15f * reliefScale;
            startSize = MathF.Max(startSize, 0.52f + 0.20f * reliefScale);
            growthRate += 0.55f * reliefScale;
            lifetime = MathF.Max(lifetime, 1.45f + 0.45f * reliefScale);
            opacity = Math.Clamp(opacity + 0.16f * reliefScale, 0.16f, 0.50f);
            whiteness = MathF.Max(whiteness, 0.95f);
            turbulence += 0.25f * reliefScale;
        }

        return new ExhaustDrive(
            true,
            MathF.Min(spawnRate, 44f),
            exitSpeed,
            buoyancy,
            startSize,
            growthRate,
            lifetime,
            Math.Clamp(opacity, 0.05f, 0.52f),
            Math.Clamp(whiteness, 0.4f, 0.98f),
            turbulence,
            chuffActive,
            chuffBeat);
    }

    internal static (byte r, byte g, byte b, byte a) ComputeTintRgbA(float whiteness, float opacity, float daylight, float normalizedAge)
    {
        float age = Math.Clamp(normalizedAge, 0f, 1f);
        float day = Math.Clamp(daylight, 0f, 1f);
        float w = Math.Clamp(whiteness, 0f, 1f);

        float fadeIn = Math.Clamp(age / 0.08f, 0f, 1f);
        float light = day * day * (3f - 2f * day);
        float tail = MathF.Pow(Math.Clamp((1f - age) / 0.92f, 0f, 1f), 1.55f);
        float envelope = fadeIn * tail;
        float alphaFloat = Math.Clamp(opacity * envelope * (0.52f + 0.48f * light), 0f, 1f);

        float baseLum = (0.145f + 0.815f * light) * (0.74f + 0.24f * w);
        float nightCool = (1f - light) * 0.07f;
        float rf = Math.Clamp(baseLum * (1f - nightCool), 0f, 1f);
        float gf = Math.Clamp(baseLum * (0.97f + 0.03f * w), 0f, 1f);
        float bf = Math.Clamp(baseLum * (0.93f + 0.07f * w + nightCool), 0f, 1f);

        return (
            (byte)Math.Clamp((int)MathF.Round(rf * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(gf * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(bf * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(alphaFloat * 255f), 0, 255));
    }

    internal void Tick(float dt, SteamPlant plant, bool fireBurning, float airspeedMps, Vector3 windWorld, float daylight, Camera? camera)
    {
        if (disposed || hull == null) return;

        var hullPos = hull.position;
        var hullRot = hull.rotation;
        bool teleported = hasLastHullPosition && (hullPos - lastHullPosition).sqrMagnitude > 25f * 25f;
        lastHullPosition = hullPos;
        hasLastHullPosition = true;

        var stackVel = UpdateStackVelocity(hullPos, hullRot, teleported, dt,
            ref lastStackWorld, ref hasLastStackWorld, ref smoothedStackVel);
        var drive = EvaluateDrive(plant, fireBurning, airspeedMps);
        bool useCabinGuard = true;
        int aliveCount = StepPuffs(puffs, ref spawnAccumulator, ref rng, hullPos, hullRot, teleported, dt, drive, windWorld, stackVel, useCabinGuard);

        if (aliveCount == 0 && !drive.Active)
        {
            lastAliveCount = 0;
            if (renderer.enabled)
            {
                for (int i = 0; i < MaxPuffs; i++) ClearQuad(i);
                CopyToNative();
                mesh.vertices = nativeVertices;
                mesh.colors32 = nativeColors;
                renderer.enabled = false;
            }
            return;
        }

        if (camera == null || !camera.gameObject.activeInHierarchy)
        {
            if (renderer.enabled) renderer.enabled = false;
            return;
        }

        RenderBillboards(aliveCount, hullPos, hullRot, daylight, camera);
        if (!renderer.enabled) renderer.enabled = true;
    }

    internal void PrepareRender(Camera? worldCamera)
    {
        if (disposed || hull == null || renderer == null || !renderer.enabled || lastAliveCount <= 0)
            return;
        if (worldCamera == null || !worldCamera.gameObject.activeInHierarchy)
            return;
        var camT = worldCamera.transform;
        var camP = camT.position;
        var camR = camT.rotation;
        var hP = hull.position;
        var hR = hull.rotation;
        float camDot = MathF.Abs(camR.x * lastCamRot.x + camR.y * lastCamRot.y + camR.z * lastCamRot.z + camR.w * lastCamRot.w);
        float hullDot = MathF.Abs(hR.x * lastHullRotRender.x + hR.y * lastHullRotRender.y + hR.z * lastHullRotRender.z + hR.w * lastHullRotRender.w);
        if ((camP - lastCamPos).sqrMagnitude > 1e-6f || camDot < 0.999995f ||
            (hP - lastHullPosRender).sqrMagnitude > 1e-6f || hullDot < 0.999995f)
        {
            RenderBillboards(lastAliveCount, hP, hR, lastDaylight, worldCamera);
        }
    }

    internal void Hide()
    {
        if (!disposed && renderer != null && renderer.enabled)
            renderer.enabled = false;
    }

    internal void Clear()
    {
        for (int i = 0; i < MaxPuffs; i++)
        {
            puffs[i].Active = false;
            ClearQuad(i);
        }
        spawnAccumulator = 0f;
        lastAliveCount = 0;
        hasLastHullPosition = false;
        hasLastStackWorld = false;
        smoothedStackVel = Vector3.zero;
        if (!disposed && renderer != null && renderer.enabled)
        {
            CopyToNative();
            mesh.vertices = nativeVertices;
            mesh.colors32 = nativeColors;
            renderer.enabled = false;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (holder != null) UObject.Destroy(holder);
        if (mesh != null) UObject.Destroy(mesh);
        if (material != null) UObject.Destroy(material);
        if (texture != null) UObject.Destroy(texture);
    }

    static Vector3 UpdateStackVelocity(Vector3 hullPos, Quaternion hullRot, bool teleported, float dt,
        ref Vector3 lastStackWorld, ref bool hasLastStackWorld, ref Vector3 smoothedStackVel)
    {
        var stackWorld = hullPos + hullRot * StackCenter;
        if (teleported || !hasLastStackWorld)
        {
            lastStackWorld = stackWorld;
            hasLastStackWorld = true;
            smoothedStackVel = Vector3.zero;
            return Vector3.zero;
        }
        if (dt > 1e-5f)
        {
            float clampedDt = Math.Min(dt, 0.1f);
            var raw = (stackWorld - lastStackWorld) / dt;
            float sqr = raw.sqrMagnitude;
            if (!float.IsFinite(sqr))
                raw = Vector3.zero;
            else if (sqr > 35f * 35f)
                raw *= 35f / MathF.Sqrt(sqr);
            float blend = 1f - MathF.Exp(-clampedDt * 12f);
            smoothedStackVel += (raw - smoothedStackVel) * blend;
            lastStackWorld = stackWorld;
        }
        return smoothedStackVel;
    }

    static int StepPuffs(Puff[] puffs, ref float spawnAccumulator, ref uint rng,
        Vector3 hullPos, Quaternion hullRot, bool teleported, float dt, ExhaustDrive drive, Vector3 windWorld, Vector3 stackVelWorld, bool useCabinGuard)
    {
        if (teleported)
        {
            for (int i = 0; i < MaxPuffs; i++) puffs[i].Active = false;
            spawnAccumulator = 0f;
        }

        var invRot = Quaternion.Inverse(hullRot);

        if (dt > 0f)
        {
            float clampedDt = Math.Min(dt, 0.1f);
            float dragBlend = 1f - MathF.Exp(-clampedDt * 1.45f);
            float horizSpeed = MathF.Sqrt(stackVelWorld.x * stackVelWorld.x + stackVelWorld.z * stackVelWorld.z);
            float windWeight = Math.Clamp(1f - horizSpeed / 0.8f, 0f, 1f);
            windWeight *= windWeight;
            var effectiveWind = windWorld * windWeight;
            float speedLayback = 1f - 0.42f * Math.Clamp(horizSpeed / 14f, 0f, 1f);

            for (int i = 0; i < MaxPuffs; i++)
            {
                ref var p = ref puffs[i];
                if (!p.Active) continue;
                p.Age += clampedDt;
                if (p.Age >= p.Life)
                {
                    p.Active = false;
                    continue;
                }

                // Aerodynamic drag into ambient air/wind plus thermal buoyancy and soft curl eddy.
                p.WorldVel.x += (effectiveWind.x - p.WorldVel.x) * dragBlend;
                p.WorldVel.z += (effectiveWind.z - p.WorldVel.z) * dragBlend;
                p.WorldVel.y += (drive.Active ? drive.Buoyancy : 0.7f) * speedLayback * clampedDt - p.WorldVel.y * (0.65f * dragBlend);

                float eddyAngle = (p.Age * 2.4f + i * 0.73f);
                p.WorldVel.x += MathF.Sin(eddyAngle) * p.Turbulence * clampedDt;
                p.WorldVel.z += MathF.Cos(eddyAngle * 1.3f) * p.Turbulence * clampedDt;

                p.WorldPos += p.WorldVel * clampedDt;
                p.Size += p.Growth * clampedDt;
                p.Rotation += p.Spin * clampedDt;

                // Keep puffs out from under the rain cap and off the port gasbag & cabin walls.
                var lp = invRot * (p.WorldPos - hullPos);
                bool pushed = false;

                if (lp.y >= CapBottomY - 0.10f && lp.y <= CapTopY + 0.24f)
                {
                    float dx = lp.x - StackCenter.x;
                    float dz = lp.z - StackCenter.z;
                    float rSq = dx * dx + dz * dz;
                    float minR = CapRadius + 0.16f;
                    if (rSq < minR * minR)
                    {
                        float r = MathF.Sqrt(rSq);
                        float nx = r > 0.001f ? dx / r : 1f;
                        float nz = r > 0.001f ? dz / r : 0f;
                        if (nx < -0.15f)
                        {
                            nx = 0.15f;
                            nz = nz >= 0f ? 0.9887f : -0.9887f;
                        }
                        lp.x = StackCenter.x + nx * minR;
                        lp.z = StackCenter.z + nz * minR;
                        pushed = true;
                    }
                }

                if (lp.y > 0.4f && lp.z > -32f && lp.z < 26f)
                {
                    float minX = HullOuterHalfWidth(lp.y, lp.z) + 0.42f * p.Size;
                    if (lp.x < minX)
                    {
                        lp.x = minX;
                        var localVel = invRot * p.WorldVel;
                        if (localVel.x < 0.25f)
                        {
                            localVel.x = 0.25f;
                            p.WorldVel = hullRot * localVel;
                        }
                        pushed = true;
                    }
                }

                if (useCabinGuard && R4CabinShape.Contains(lp))
                {
                    lp.x = MathF.Max(lp.x, HullOuterHalfWidth(lp.y, lp.z) + 0.45f * p.Size);
                    pushed = true;
                }

                if (pushed) p.WorldPos = hullPos + hullRot * lp;
            }

            if (drive.Active)
            {
                spawnAccumulator = Math.Min(spawnAccumulator + drive.SpawnRate * clampedDt, 6f);
                while (spawnAccumulator >= 1f)
                {
                    spawnAccumulator -= 1f;
                    int slot = FindFreeOrOldestSlot(puffs);
                    SpawnPuff(ref puffs[slot], ref rng, hullPos, hullRot, drive, effectiveWind, stackVelWorld);
                }
            }
            else
            {
                spawnAccumulator = 0f;
            }
        }

        int alive = 0;
        for (int i = 0; i < MaxPuffs; i++)
            if (puffs[i].Active) alive++;
        return alive;
    }

    static int FindFreeOrOldestSlot(Puff[] puffs)
    {
        int oldest = 0;
        float maxRatio = -1f;
        for (int i = 0; i < MaxPuffs; i++)
        {
            if (!puffs[i].Active) return i;
            float ratio = puffs[i].Age / puffs[i].Life;
            if (ratio > maxRatio)
            {
                maxRatio = ratio;
                oldest = i;
            }
        }
        return oldest;
    }

    static void SpawnPuff(ref Puff p, ref uint rng, Vector3 hullPos, Quaternion hullRot, ExhaustDrive drive, Vector3 effectiveWind, Vector3 stackVelWorld)
    {
        float azimuth = (NextRandom01(ref rng) - 0.5f) * 2.2f; // favor +X/outboard around rain cap
        float rx = MathF.Cos(azimuth);
        float rz = MathF.Sin(azimuth);
        float rOff = 0.14f + 0.10f * NextRandom01(ref rng);

        var localSpawn = new Vector3(
            StackCenter.x + rx * rOff,
            StackCenter.y + 0.04f + 0.03f * NextRandom01(ref rng),
            StackCenter.z + rz * rOff);

        float speed = stackVelWorld.magnitude;
        float horizSpeed = MathF.Sqrt(stackVelWorld.x * stackVelWorld.x + stackVelWorld.z * stackVelWorld.z);
        float moveBlend = Math.Clamp(horizSpeed / 3.5f, 0f, 1f);
        float radialScale = 1f - 0.55f * moveBlend;

        var localVel = new Vector3(
            rx * (0.38f + 0.30f * drive.ExitSpeed) * radialScale,
            drive.ExitSpeed * (0.78f + 0.34f * NextRandom01(ref rng)) * (1f - 0.35f * Math.Clamp(horizSpeed / 12f, 0f, 1f)),
            rz * (0.30f + 0.22f * drive.ExitSpeed) * radialScale);

        var slipWash = speed > 0.15f
            ? (-stackVelWorld / speed) * Math.Min(speed * 0.26f, 1.25f)
            : Vector3.zero;

        p = new Puff
        {
            Active = true,
            WorldPos = hullPos + hullRot * localSpawn,
            WorldVel = hullRot * localVel + slipWash + effectiveWind * 0.18f,
            Age = 0f,
            Life = drive.Lifetime * (0.88f + 0.24f * NextRandom01(ref rng)),
            Size = drive.StartSize * (0.90f + 0.22f * NextRandom01(ref rng)),
            Growth = drive.GrowthRate * (0.85f + 0.30f * NextRandom01(ref rng)),
            Opacity = drive.Opacity,
            Whiteness = drive.Whiteness,
            Turbulence = drive.Turbulence,
            Rotation = NextRandom01(ref rng) * (MathF.PI * 2f),
            Spin = (NextRandom01(ref rng) - 0.5f) * 0.9f,
            Tile = (int)(NextRandom01(ref rng) * 4f) & 3
        };
    }

    void RenderBillboards(int aliveCount, Vector3 hullPos, Quaternion hullRot, float daylight, Camera camera)
    {
        var camTransform = camera.transform;
        var camPos = camTransform.position;
        var invHull = Quaternion.Inverse(hullRot);
        var localRight = invHull * camTransform.right;
        var localUp = invHull * camTransform.up;

        int n = 0;
        for (int i = 0; i < MaxPuffs; i++)
        {
            if (!puffs[i].Active) continue;
            var d = puffs[i].WorldPos - camPos;
            float distSq = d.x * d.x + d.y * d.y + d.z * d.z;
            drawOrder[n] = i;
            sortDistSq[n] = distSq;
            n++;
        }

        // Back-to-front insertion sort for deterministic alpha blending (n <= 72, zero GC).
        for (int i = 1; i < n; i++)
        {
            int idx = drawOrder[i];
            float key = sortDistSq[i];
            int j = i - 1;
            while (j >= 0 && sortDistSq[j] < key)
            {
                drawOrder[j + 1] = drawOrder[j];
                sortDistSq[j + 1] = sortDistSq[j];
                j--;
            }
            drawOrder[j + 1] = idx;
            sortDistSq[j + 1] = key;
        }

        for (int q = 0; q < n; q++)
        {
            ref readonly var p = ref puffs[drawOrder[q]];
            var center = invHull * (p.WorldPos - hullPos);
            float half = p.Size * 0.5f;
            float c = MathF.Cos(p.Rotation);
            float s = MathF.Sin(p.Rotation);
            var rx = (localRight * c + localUp * s) * half;
            var ry = (-localRight * s + localUp * c) * half;

            int vi = q * 4;
            meshVertices[vi] = center - rx - ry;
            meshVertices[vi + 1] = center + rx - ry;
            meshVertices[vi + 2] = center + rx + ry;
            meshVertices[vi + 3] = center - rx + ry;

            float u0 = (p.Tile & 1) * 0.5f;
            float v0 = ((p.Tile >> 1) & 1) * 0.5f;
            meshUvs[vi] = new Vector2(u0 + 0.01f, v0 + 0.01f);
            meshUvs[vi + 1] = new Vector2(u0 + 0.49f, v0 + 0.01f);
            meshUvs[vi + 2] = new Vector2(u0 + 0.49f, v0 + 0.49f);
            meshUvs[vi + 3] = new Vector2(u0 + 0.01f, v0 + 0.49f);

            var tint = ComputeTintRgbA(p.Whiteness, p.Opacity, daylight, p.Age / p.Life);
            var c32 = new Color32(tint.r, tint.g, tint.b, tint.a);
            meshColors[vi] = c32;
            meshColors[vi + 1] = c32;
            meshColors[vi + 2] = c32;
            meshColors[vi + 3] = c32;
        }

        for (int q = n; q < MaxPuffs; q++) ClearQuad(q);

        CopyToNative();
        mesh.vertices = nativeVertices;
        mesh.uv = nativeUvs;
        mesh.colors32 = nativeColors;

        // Expand local bounds dynamically around hullRoot so puffs trailing 30m behind never frustum-cull.
        var minLocal = new Vector3(-25f, -15f, -50f);
        var maxLocal = new Vector3(30f, 40f, 30f);
        for (int q = 0; q < n; q++)
        {
            var lp = invHull * (puffs[drawOrder[q]].WorldPos - hullPos);
            float pad = puffs[drawOrder[q]].Size;
            minLocal = new Vector3(MathF.Min(minLocal.x, lp.x - pad), MathF.Min(minLocal.y, lp.y - pad), MathF.Min(minLocal.z, lp.z - pad));
            maxLocal = new Vector3(MathF.Max(maxLocal.x, lp.x + pad), MathF.Max(maxLocal.y, lp.y + pad), MathF.Max(maxLocal.z, lp.z + pad));
        }
        mesh.bounds = new Bounds((minLocal + maxLocal) * 0.5f, maxLocal - minLocal);

        lastAliveCount = n;
        lastDaylight = daylight;
        lastCamPos = camPos;
        lastCamRot = camTransform.rotation;
        lastHullPosRender = hullPos;
        lastHullRotRender = hullRot;
    }

    void ClearQuad(int quadIndex)
    {
        int vi = quadIndex * 4;
        meshVertices[vi] = meshVertices[vi + 1] = meshVertices[vi + 2] = meshVertices[vi + 3] = Vector3.zero;
        meshUvs[vi] = meshUvs[vi + 1] = meshUvs[vi + 2] = meshUvs[vi + 3] = Vector2.zero;
        var empty = new Color32(0, 0, 0, 0);
        meshColors[vi] = meshColors[vi + 1] = meshColors[vi + 2] = meshColors[vi + 3] = empty;
    }

    void CopyToNative()
    {
        for (int i = 0; i < meshVertices.Length; i++)
        {
            nativeVertices[i] = meshVertices[i];
            nativeUvs[i] = meshUvs[i];
            nativeColors[i] = meshColors[i];
        }
    }

    static float NextRandom01(ref uint rng)
    {
        uint x = rng;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        rng = x;
        return (x & 0x00FFFFFFu) / 16777216f;
    }

    static Texture2D CreateCloudAtlas()
    {
        const int Size = 256;
        const int Half = 128;
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = "R4_ChimneySteamAtlas",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[Size * Size];

        for (int ty = 0; ty < 2; ty++)
        {
            for (int tx = 0; tx < 2; tx++)
            {
                int tile = (ty << 1) | tx;
                float p1 = 0.7f + tile * 1.43f;
                float p2 = 1.9f + tile * 2.11f;
                float p3 = 0.4f + tile * 2.87f;

                for (int ly = 0; ly < Half; ly++)
                {
                    float ny = (ly + 0.5f) / Half * 2f - 1f;
                    for (int lx = 0; lx < Half; lx++)
                    {
                        float nx = (lx + 0.5f) / Half * 2f - 1f;
                        float r = MathF.Sqrt(nx * nx + ny * ny);
                        float theta = MathF.Atan2(ny, nx);

                        float warp = 0.14f * MathF.Sin(theta * 3f + p1)
                                   + 0.09f * MathF.Cos(theta * 5f - p2)
                                   + 0.05f * MathF.Sin(theta * 7f + p3);
                        float dr = Math.Clamp(r / (0.80f + warp * (1f - MathF.Min(1f, r))), 0f, 1f);

                        // Soft multi-lobe cloud density fading cleanly to 0 before tile edges.
                        float baseFade = MathF.Max(0f, 1f - dr * dr);
                        float radialSoft = MathF.Pow(baseFade, 1.65f);
                        float innerLobe = 0.78f
                            + 0.09f * MathF.Sin(nx * 4.2f + p1) * MathF.Cos(ny * 3.8f + p2)
                            + 0.05f * MathF.Cos((nx + ny) * 6.5f - p3);

                        float a = Math.Clamp(radialSoft * innerLobe, 0f, 1f);
                        // Pre-softened radial border safety
                        if (lx <= 2 || lx >= Half - 3 || ly <= 2 || ly >= Half - 3)
                            a = 0f;

                        // Gentle 3D volumetric shading (warm sunlit crown vs cool silver-mist underside)
                        float topLit = Math.Clamp(0.52f + 0.48f * ny, 0f, 1f);
                        float coreLit = 1f - 0.55f * dr;
                        float shadeT = Math.Clamp(0.45f * topLit + 0.55f * coreLit, 0f, 1f);
                        byte rByte = (byte)Math.Clamp((int)MathF.Round(172f + (250f - 172f) * shadeT), 0, 255);
                        byte gByte = (byte)Math.Clamp((int)MathF.Round(184f + (251f - 184f) * shadeT), 0, 255);
                        byte bByte = (byte)Math.Clamp((int)MathF.Round(198f + (253f - 198f) * shadeT), 0, 255);
                        byte alpha = (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
                        int px = tx * Half + lx;
                        int py = ty * Half + ly;
                        pixels[py * Size + px] = new Color32(rByte, gByte, bByte, alpha);
                    }
                }
            }
        }

        tex.SetPixels32(new Il2CppStructArray<Color32>(pixels));
        tex.Apply(false, false);
        return tex;
    }

    // Headless simulation helper used by VerifyWallCargo without GPU or shader instantiation.
    internal sealed class HeadlessSimulator
    {
        readonly Puff[] puffs = new Puff[MaxPuffs];
        float spawnAccumulator;
        uint rng = 0x5A17D3u;
        Vector3 lastStackWorld, smoothedStackVel;
        bool hasLastStackWorld;

        internal int LiveCount { get; private set; }
        internal Vector3[] LocalPositions { get; } = new Vector3[MaxPuffs];
        internal float[] Sizes { get; } = new float[MaxPuffs];

        internal void Step(Vector3 hullPos, Quaternion hullRot, float dt, SteamPlant plant, bool fireBurning, float airspeedMps, Vector3 windWorld, bool checkCabinShape = false)
        {
            var stackVel = UpdateStackVelocity(hullPos, hullRot, false, dt,
                ref lastStackWorld, ref hasLastStackWorld, ref smoothedStackVel);
            var drive = EvaluateDrive(plant, fireBurning, airspeedMps);
            StepPuffs(puffs, ref spawnAccumulator, ref rng, hullPos, hullRot, false, dt, drive, windWorld, stackVel, checkCabinShape);
            var invRot = Quaternion.Inverse(hullRot);
            int n = 0;
            for (int i = 0; i < MaxPuffs; i++)
            {
                if (!puffs[i].Active) continue;
                LocalPositions[n] = invRot * (puffs[i].WorldPos - hullPos);
                Sizes[n] = puffs[i].Size;
                n++;
            }
            LiveCount = n;
        }
    }
}
