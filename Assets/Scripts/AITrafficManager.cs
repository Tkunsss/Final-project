using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class AITrafficManager : MonoBehaviour
{
    [SerializeField, Range(0, 60)] private int trafficDensity = 40;
    [SerializeField, Min(1f)] private float laneOffset = 3.2f;
    [SerializeField, Min(1f)] private float cruiseSpeed = 9f;
    [SerializeField, Min(1f)] private float intersectionSpawnClearance = 18f;
    [SerializeField, Min(1f)] private float playerSpawnClearance = 20f;
    [SerializeField, Min(1f)] private float vehicleSpawnSpacing = 16f;

    private readonly List<AITrafficVehicle> vehicles = new List<AITrafficVehicle>();
    private readonly List<TrafficRoute> routes = new List<TrafficRoute>();
    private readonly List<Vector3> junctionPositions = new List<Vector3>();
    private readonly List<Vector3> routeJunctionPositions = new List<Vector3>();
    private readonly List<Bounds> visibleLevel1RoadBounds =
        new List<Bounds>();
    private readonly List<RoadSegment> visibleLevel1RoadSegments =
        new List<RoadSegment>();
    private readonly List<Vector3> mainDebugCenterline = new List<Vector3>();
    private readonly List<TrafficLightTrigger> trafficLightTriggers =
        new List<TrafficLightTrigger>();
    private readonly List<TrafficSignData> stopSigns =
        new List<TrafficSignData>();
    private readonly HashSet<RoadSegment> closedRoads =
        new HashSet<RoadSegment>();
    private GameManager gameManager;
    private VehicleController playerVehicle;
    private bool initialized;
    private bool active;
    private bool useCenterlineRoadValidation;
    private int configuredLevel;
    private float nextVehicleTierUpdate;
    private bool switchingLevel;
    private const float NearPlayerDistance = 40f;
    private const float MediumPlayerDistance = 100f;
    private const float VehicleTierUpdateInterval = 0.25f;
    private const float Level2JunctionConnectionDistance = 12f;
    private static Mesh cubeMesh;
    private static Mesh cylinderMesh;
    private static Material glassMaterial;
    private static Material wheelMaterial;
    private static Material[] carMaterials;

    private sealed class TrafficRoute
    {
        public readonly string Name;
        public readonly List<Vector3> Points;
        public readonly float Length;
        public readonly int SpeedLimitKph;

        public TrafficRoute(string name, List<Vector3> points, int speedLimitKph)
        {
            Name = name;
            Points = points;
            Length = GetRouteLength(points);
            SpeedLimitKph = speedLimitKph;
        }
    }

    private bool IsLaneOnActiveRoadSurface(
        List<Vector3> lane,
        List<RoadSegment> roadSegments)
    {
        return useCenterlineRoadValidation
            ? IsRouteWithinRoadWidths(lane, roadSegments)
            : IsRouteOnRoadSurface(lane, roadSegments);
    }

    private bool IsRouteWithinRoadWidths(
        List<Vector3> route,
        List<RoadSegment> roadSegments)
    {
        if (route == null || route.Count < 2 || roadSegments == null
            || roadSegments.Count == 0)
        {
            return false;
        }

        for (int segmentIndex = 1; segmentIndex < route.Count; segmentIndex++)
        {
            Vector3 start = route[segmentIndex - 1];
            Vector3 end = route[segmentIndex];
            int sampleCount = Mathf.Max(
                1,
                Mathf.CeilToInt(Vector3.Distance(start, end) / 5f));
            for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
            {
                Vector3 point = Vector3.Lerp(
                    start,
                    end,
                    sampleIndex / (float)sampleCount);
                if (!IsPointWithinRoadWidths(point, roadSegments)
                    && !IsNearRouteJunction(point, roadSegments))
                    return false;
            }
        }

        return true;
    }

    private string DescribeRouteValidationFailure(
        List<Vector3> route,
        List<RoadSegment> roadSegments)
    {
        float junctionRadius = laneOffset;
        for (int roadIndex = 0; roadIndex < roadSegments.Count; roadIndex++)
        {
            RoadSegment road = roadSegments[roadIndex];
            if (road != null)
            {
                junctionRadius = Mathf.Max(
                    junctionRadius,
                    road.RoadWidth * 0.5f + laneOffset);
            }
        }

        for (int segmentIndex = 1; segmentIndex < route.Count; segmentIndex++)
        {
            Vector3 start = route[segmentIndex - 1];
            Vector3 end = route[segmentIndex];
            int sampleCount = Mathf.Max(
                1,
                Mathf.CeilToInt(Vector3.Distance(start, end) / 5f));
            for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
            {
                Vector3 point = Vector3.Lerp(
                    start,
                    end,
                    sampleIndex / (float)sampleCount);
                if (IsPointWithinRoadWidths(point, roadSegments)
                    || IsNearRouteJunction(point, roadSegments))
                {
                    continue;
                }

                float bestRoadMargin = float.PositiveInfinity;
                string nearestRoadId = "none";
                float nearestRoadDistance = float.PositiveInfinity;
                float nearestRoadLimit = 0f;
                for (int roadIndex = 0;
                     roadIndex < roadSegments.Count;
                     roadIndex++)
                {
                    RoadSegment road = roadSegments[roadIndex];
                    if (road == null || road.CenterlinePoints.Count < 2)
                        continue;

                    float distance = GetDistanceToRoadCenterline(road, point);
                    float limit = Mathf.Max(0.5f, road.RoadWidth * 0.5f - 1f);
                    float margin = distance - limit;
                    if (margin < bestRoadMargin)
                    {
                        bestRoadMargin = margin;
                        nearestRoadId = road.RoadId;
                        nearestRoadDistance = distance;
                        nearestRoadLimit = limit;
                    }
                }

                float nearestJunctionDistance = float.PositiveInfinity;
                for (int junctionIndex = 0;
                     junctionIndex < routeJunctionPositions.Count;
                     junctionIndex++)
                {
                    nearestJunctionDistance = Mathf.Min(
                        nearestJunctionDistance,
                        FlatDistance(
                            point,
                            routeJunctionPositions[junctionIndex]));
                }

                return "segment " + (segmentIndex - 1) + "-" + segmentIndex
                    + ", sample " + sampleIndex + "/" + sampleCount
                    + ", point " + point.ToString("F2")
                    + ", nearest road " + nearestRoadId
                    + " distance " + nearestRoadDistance.ToString("F2")
                    + " (limit " + nearestRoadLimit.ToString("F2") + ")"
                    + ", nearest route junction "
                    + nearestJunctionDistance.ToString("F2")
                    + " (radius " + junctionRadius.ToString("F2") + ", count "
                    + routeJunctionPositions.Count + ")";
            }
        }

        return "no failing sample found";
    }

    private bool IsNearRouteJunction(
        Vector3 point,
        List<RoadSegment> roadSegments)
    {
        float junctionRadius = laneOffset;
        for (int roadIndex = 0; roadIndex < roadSegments.Count; roadIndex++)
        {
            RoadSegment road = roadSegments[roadIndex];
            if (road != null)
            {
                junctionRadius = Mathf.Max(
                    junctionRadius,
                    road.RoadWidth * 0.5f + laneOffset);
            }
        }

        for (int junctionIndex = 0;
             junctionIndex < routeJunctionPositions.Count;
             junctionIndex++)
        {
            if (FlatDistance(point, routeJunctionPositions[junctionIndex])
                <= junctionRadius)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPointWithinRoadWidths(
        Vector3 point,
        List<RoadSegment> roadSegments)
    {
        for (int roadIndex = 0; roadIndex < roadSegments.Count; roadIndex++)
        {
            RoadSegment road = roadSegments[roadIndex];
            if (road == null || road.CenterlinePoints.Count < 2)
                continue;

            float maximumOffset = Mathf.Max(0.5f, road.RoadWidth * 0.5f - 1f);
            if (GetDistanceToRoadCenterline(road, point) <= maximumOffset)
                return true;
        }

        return false;
    }

    private struct VehicleSpawn
    {
        public int routeIndex;
        public float progress;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateManager()
    {
        if (FindFirstObjectByType<AITrafficManager>() != null)
            return;

        GameObject host = new GameObject("AI_Traffic_Manager");
        host.AddComponent<AITrafficManager>();
    }

    private void Start()
    {
        Initialize();
    }

    public int TrafficDensity
    {
        get { return trafficDensity; }
    }

    public void SetTrafficDensity(int density)
    {
        trafficDensity = Mathf.Clamp(density, 0, 60);
        if (initialized)
            RebuildTraffic();
    }

    private void OnValidate()
    {
        trafficDensity = Mathf.Clamp(trafficDensity, 0, 60);
        if (Application.isPlaying && initialized)
            RebuildTraffic();
    }

    private void Update()
    {
        if (!initialized)
            return;

        int selectedLevel = gameManager == null
            ? 1
            : Mathf.Clamp(gameManager.SelectedLevel, 1, 2);
        bool missionStarted = gameManager != null
            && gameManager.State == DemoGameState.Playing;
        if (missionStarted
            && selectedLevel != configuredLevel
            && !switchingLevel)
        {
            StartCoroutine(SwitchLevelRoutine(selectedLevel));
        }

        bool shouldRun = gameManager != null
            && gameManager.SelectedLevel == configuredLevel
            && gameManager.State == DemoGameState.Playing;
        if (shouldRun != active)
        {
            active = shouldRun;
            for (int i = 0; i < vehicles.Count; i++)
            {
                if (vehicles[i] != null)
                    vehicles[i].SetActive(active);
            }
        }

        if (active && Time.time >= nextVehicleTierUpdate)
        {
            nextVehicleTierUpdate = Time.time + VehicleTierUpdateInterval;
            Vector3 playerPosition = playerVehicle == null
                ? Vector3.positiveInfinity
                : playerVehicle.transform.position;
            for (int i = 0; i < vehicles.Count; i++)
            {
                AITrafficVehicle vehicle = vehicles[i];
                if (vehicle != null)
                    vehicle.SetPlayerDistance(FlatDistance(vehicle.transform.position, playerPosition));
            }
        }

    }

    private IEnumerator SwitchLevelRoutine(int level)
    {
        switchingLevel = true;
        active = false;

        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i] != null)
                vehicles[i].SetActive(false);
        }

        yield return null;

        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i] != null)
                Destroy(vehicles[i].gameObject);
        }
        vehicles.Clear();

        configuredLevel = level;
        BuildRoutesForLevel(configuredLevel);

        yield return null;

        RebuildTraffic();
        switchingLevel = false;

        if (gameManager != null
            && gameManager.State == DemoGameState.Playing
            && gameManager.SelectedLevel == configuredLevel)
        {
            active = true;
            for (int i = 0; i < vehicles.Count; i++)
            {
                if (vehicles[i] != null)
                    vehicles[i].SetActive(true);
            }
        }
    }

    private void Initialize()
    {
        gameManager = FindFirstObjectByType<GameManager>();
        playerVehicle = FindFirstObjectByType<VehicleController>();
        TrafficLightTrigger[] triggers =
            FindObjectsByType<TrafficLightTrigger>(FindObjectsSortMode.None);
        trafficLightTriggers.Clear();
        trafficLightTriggers.AddRange(triggers);

        TrafficSignData[] signs =
            FindObjectsByType<TrafficSignData>(FindObjectsSortMode.None);
        stopSigns.Clear();
        for (int i = 0; i < signs.Length; i++)
        {
            if (signs[i] != null && signs[i].SignCode == "R3-01")
                stopSigns.Add(signs[i]);
        }

        configuredLevel = gameManager == null
            ? 1
            : Mathf.Clamp(gameManager.SelectedLevel, 1, 2);
        BuildRoutesForLevel(configuredLevel);
        if (routes.Count == 0)
        {
            Debug.LogError(
                "AI traffic could not build any routes for Level "
                    + configuredLevel + ".",
                this);
            return;
        }

        List<VehicleSpawn> spawnPlan = BuildSpawnPlan();
        if (spawnPlan.Count < trafficDensity)
        {
            Debug.LogWarning(
                "AI traffic placed " + spawnPlan.Count + " of "
                + trafficDensity + " requested vehicles because safe road space was limited.",
                this);
        }

        CreateVehicles(spawnPlan);

        initialized = true;
        active = false;
        int mainRoadVehicleCount = 0;
        for (int i = 0; i < spawnPlan.Count; i++)
        {
            if (routes[spawnPlan[i].routeIndex].Name.StartsWith(
                "Main_",
                System.StringComparison.Ordinal))
            {
                mainRoadVehicleCount++;
            }
        }
        Debug.Log(
            "Initialized " + vehicles.Count
            + " Level " + configuredLevel + " AI traffic vehicles, with "
            + mainRoadVehicleCount + " on the main route.",
            this);
    }

    private void BuildRoutesForLevel(int level)
    {
        if (level == 2)
        {
            RoadNetworkGraph level2 = FindNetwork("Level2");
            if (level2 == null)
            {
                routes.Clear();
                Debug.LogError(
                    "AI traffic could not find the Level 2 road network.",
                    this);
                return;
            }

            BuildLevel2Routes(level2);
            return;
        }

        RoadNetworkGraph level1 = FindNetwork("Level1");
        if (level1 == null)
        {
            routes.Clear();
            Debug.LogError(
                "AI traffic could not find the Level 1 road network.",
                this);
            return;
        }

        BuildLevel1Routes(level1);
    }

    private RoadNetworkGraph FindNetwork(string networkId)
    {
        RoadNetworkGraph[] networks =
            FindObjectsByType<RoadNetworkGraph>(FindObjectsSortMode.None);
        for (int i = 0; i < networks.Length; i++)
        {
            if (networks[i].NetworkId == networkId)
                return networks[i];
        }
        return null;
    }

    private void BuildLevel2Routes(RoadNetworkGraph level2)
    {
        routes.Clear();
        junctionPositions.Clear();
        routeJunctionPositions.Clear();
        closedRoads.Clear();
        visibleLevel1RoadBounds.Clear();
        visibleLevel1RoadSegments.Clear();
        mainDebugCenterline.Clear();
        useCenterlineRoadValidation = true;

        for (int i = 0; i < level2.Junctions.Count; i++)
        {
            RoadJunction junction = level2.Junctions[i];
            if (junction != null)
            {
                Vector3 worldPosition =
                    level2.transform.TransformPoint(junction.localPosition);
                junctionPositions.Add(worldPosition);
            }
        }

        RoadRoute mainRoute;
        List<string> excludedRoadIds = new List<string>
        {
            "L2_NORTH_3",
            "L2_SOUTH_1",
            "L2_SOUTH_2",
            "L2_SOUTH_3"
        };
        if (!level2.TryFindShortestRoute(
            "L2_START_A",
            "L2_DESTINATION",
            out mainRoute,
            excludedRoadIds,
            Level2JunctionConnectionDistance))
        {
            Debug.LogError(
                "AI traffic could not find the Level 2 start-to-destination route.",
                this);
            return;
        }

        List<Vector3> centerline = new List<Vector3>();
        List<RoadSegment> routeRoads = new List<RoadSegment>();
        for (int legIndex = 0; legIndex < mainRoute.Legs.Count; legIndex++)
        {
            RoadRouteLeg leg = mainRoute.Legs[legIndex];
            if (leg.road == null || leg.road.CenterlinePoints.Count < 2)
                continue;

            if (!routeRoads.Contains(leg.road))
                routeRoads.Add(leg.road);

            string fromJunctionId =
                leg.road.CenterlinePoints[leg.fromPointIndex].junctionId;
            string toJunctionId =
                leg.road.CenterlinePoints[leg.toPointIndex].junctionId;
            if (!string.IsNullOrWhiteSpace(fromJunctionId))
            {
                AppendPoint(
                    routeJunctionPositions,
                    leg.road.GetWorldPoint(leg.fromPointIndex));
            }
            if (!string.IsNullOrWhiteSpace(toJunctionId))
            {
                AppendPoint(
                    routeJunctionPositions,
                    leg.road.GetWorldPoint(leg.toPointIndex));
            }

            int pointIndex = leg.fromPointIndex;
            int step = leg.toPointIndex >= leg.fromPointIndex ? 1 : -1;
            while (true)
            {
                AppendPoint(centerline, leg.road.GetWorldPoint(pointIndex));
                if (pointIndex == leg.toPointIndex)
                    break;
                pointIndex += step;
            }
        }

        if (centerline.Count < 2 || routeRoads.Count == 0)
        {
            Debug.LogError(
                "AI traffic could not build a centerline for the Level 2 route.",
                this);
            return;
        }

        for (int roadIndex = 0; roadIndex < routeRoads.Count; roadIndex++)
        {
            RoadSegment road = routeRoads[roadIndex];
            visibleLevel1RoadSegments.Add(road);
            Bounds bounds;
            if (TryGetRoadBounds(road, out bounds))
                visibleLevel1RoadBounds.Add(bounds);
        }

        mainDebugCenterline.AddRange(centerline);
        AddRoutePair(
            "Main_Level2",
            centerline,
            routeRoads,
            routeRoads,
            GetMinimumSpeedLimit(routeRoads));
    }

    private void RebuildTraffic()
    {
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i] != null)
                Destroy(vehicles[i].gameObject);
        }
        vehicles.Clear();

        if (trafficDensity == 0)
            return;
        if (routes.Count == 0)
            return;

        List<VehicleSpawn> spawnPlan = BuildSpawnPlan();
        CreateVehicles(spawnPlan);
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i] != null)
                vehicles[i].SetActive(active);
        }
    }

    private void CreateVehicles(List<VehicleSpawn> spawnPlan)
    {
        for (int i = 0; i < spawnPlan.Count; i++)
        {
            VehicleSpawn spawn = spawnPlan[i];
            TrafficRoute route = routes[spawn.routeIndex];
            AITrafficVehicle vehicle = CreateVehicle(i, route.Name);
            float vehicleCruiseSpeed =
                cruiseSpeed * (0.88f + (i % 4) * 0.04f);
            int effectiveSpeedLimit = configuredLevel == 2
                ? 80
                : route.SpeedLimitKph;
            if (effectiveSpeedLimit > 0)
            {
                vehicleCruiseSpeed = Mathf.Min(
                    vehicleCruiseSpeed,
                    effectiveSpeedLimit / 3.6f);
            }
            vehicle.Configure(
                route.Points,
                laneOffset,
                vehicleCruiseSpeed,
                spawn.progress,
                trafficLightTriggers,
                stopSigns,
                playerVehicle,
                vehicles);
            vehicles.Add(vehicle);
        }
    }

    private void BuildLevel1Routes(RoadNetworkGraph level1)
    {
        routes.Clear();
        junctionPositions.Clear();
        routeJunctionPositions.Clear();
        closedRoads.Clear();
        useCenterlineRoadValidation = false;
        IReadOnlyList<RoadSegment> level1Roads = level1.Roads;
        for (int roadIndex = 0; roadIndex < level1Roads.Count; roadIndex++)
        {
            RoadSegment road = level1Roads[roadIndex];
            if (road == null)
                continue;

            for (int pointIndex = 1;
                 pointIndex < road.CenterlinePoints.Count;
                 pointIndex++)
            {
                if (!road.CenterlinePoints[pointIndex].blockedFromPrevious)
                    continue;

                closedRoads.Add(road);
                Debug.LogWarning(
                    "AI traffic will not use road with a blocked centerline segment: "
                    + road.RoadId,
                    road);
                break;
            }
        }

        if (!Level1RoadAlignment.Apply(level1))
        {
            Debug.LogError(
                "AI traffic could not align Level 1 to the visible asphalt roads.",
                this);
            return;
        }

        for (int i = 0; i < level1.Junctions.Count; i++)
            junctionPositions.Add(level1.transform.TransformPoint(level1.Junctions[i].localPosition));

        RoadSegment left = FindRoad(level1, "L1_MAIN_LEFT");
        RoadSegment middle = FindRoad(level1, "L1_MAIN_MIDDLE");
        RoadSegment right = FindRoad(level1, "L1_MAIN_RIGHT");
        RoadSegment verticalWest = FindRoad(level1, "L1_VERTICAL_1");
        RoadSegment verticalEast = FindRoad(level1, "L1_VERTICAL_2");
        if (left == null || middle == null || right == null
            || verticalWest == null || verticalEast == null)
        {
            Debug.LogError(
                "AI traffic could not find all five Level 1 road meshes.",
                this);
            return;
        }

        LogVisibleRoadBounds(left);
        LogVisibleRoadBounds(middle);
        LogVisibleRoadBounds(right);
        LogVisibleRoadBounds(verticalWest);
        LogVisibleRoadBounds(verticalEast);

        visibleLevel1RoadBounds.Clear();
        visibleLevel1RoadSegments.Clear();
        RoadSegment[] visibleRoadSegments =
        {
            left,
            middle,
            right,
            verticalWest,
            verticalEast
        };
        for (int i = 0; i < visibleRoadSegments.Length; i++)
        {
            visibleLevel1RoadSegments.Add(visibleRoadSegments[i]);
            Bounds roadBounds;
            if (TryGetRoadBounds(visibleRoadSegments[i], out roadBounds))
                visibleLevel1RoadBounds.Add(roadBounds);
        }

        List<Vector3> mainCenterline =
            BuildVisibleMainCenterline(left, middle, right);
        if (mainCenterline.Count < 2)
        {
            Debug.LogError(
                "AI traffic could not derive a world-space Level 1 main-road centerline.",
                this);
            return;
        }

        mainDebugCenterline.Clear();
        mainDebugCenterline.AddRange(mainCenterline);
        List<RoadSegment> mainRoads = new List<RoadSegment>
        {
            left,
            middle,
            right
        };
        AddRoutePair(
            "Main",
            mainCenterline,
            mainRoads,
            visibleLevel1RoadSegments,
            GetMinimumSpeedLimit(mainRoads));

        BuildBranchRoutes(
            verticalWest,
            "WestStreet");
        BuildBranchRoutes(
            verticalEast,
            "EastStreet");

        ValidateDirectionalLaneLayout(level1);
        ValidateGeneratedRoutes(level1);
    }

    private void BuildBranchRoutes(
        RoadSegment branch,
        string routeName)
    {
        if (branch == null)
            return;

        List<Vector3> branchCenterline = BuildVisibleRoadCenterline(branch);
        if (branchCenterline.Count < 2)
            return;

        List<RoadSegment> branchRoads = new List<RoadSegment> { branch };
        AddRoutePair(
            routeName,
            branchCenterline,
            branchRoads,
            branchRoads,
            branch.SpeedLimitKph);
    }

    private void AddRoutePair(
        string name,
        List<Vector3> centerline,
        List<RoadSegment> roadSegments,
        List<RoadSegment> surfaceSegments,
        int speedLimitKph)
    {
        bool centerlineValid = useCenterlineRoadValidation
            ? IsRouteWithinRoadWidths(centerline, roadSegments)
            : IsCenterlineInsideVisibleRoadBounds(centerline);
        if (!centerlineValid
            || !AreRoadSegmentsOpen(roadSegments))
        {
            string validationDetails = !centerlineValid
                && name == "Main_Level2"
                ? ", first failing sample: "
                    + DescribeRouteValidationFailure(centerline, roadSegments)
                : string.Empty;
            Debug.LogWarning(
                "Rejected invalid or closed AI route: " + name
                    + " (centerline valid: " + centerlineValid
                    + ", roads open: " + AreRoadSegmentsOpen(roadSegments)
                    + validationDetails + ")",
                this);
            return;
        }

        List<Vector3> positive = BuildRightHandLane(centerline, false);
        if (positive.Count >= 2
            && GetRouteLength(positive) >= 20f
            && IsLaneOnActiveRoadSurface(positive, surfaceSegments))
        {
            routes.Add(new TrafficRoute(name + "_Positive", positive, speedLimitKph));
        }
        else
        {
            Debug.LogWarning(
                "Rejected AI lane outside asphalt: " + name + "_Positive",
                this);
        }

        List<Vector3> negative = BuildRightHandLane(centerline, true);
        if (negative.Count >= 2
            && GetRouteLength(negative) >= 20f
            && IsLaneOnActiveRoadSurface(negative, surfaceSegments))
        {
            routes.Add(new TrafficRoute(name + "_Negative", negative, speedLimitKph));
        }
        else
        {
            Debug.LogWarning(
                "Rejected AI lane outside asphalt: " + name + "_Negative",
                this);
        }
    }

    private static int GetMinimumSpeedLimit(List<RoadSegment> roadSegments)
    {
        int minimum = int.MaxValue;
        for (int i = 0; i < roadSegments.Count; i++)
        {
            int limit = roadSegments[i].SpeedLimitKph;
            if (limit > 0)
                minimum = Mathf.Min(minimum, limit);
        }
        return minimum == int.MaxValue ? 0 : minimum;
    }

    private bool AreRoadSegmentsOpen(List<RoadSegment> roadSegments)
    {
        for (int roadIndex = 0; roadIndex < roadSegments.Count; roadIndex++)
        {
            RoadSegment road = roadSegments[roadIndex];
            if (road == null
                || closedRoads.Contains(road)
                || road.CenterlinePoints.Count < 2)
                return false;
        }
        return true;
    }

    private static bool IsRouteOnRoadSurface(
        List<Vector3> lane,
        List<RoadSegment> roadSegments)
    {
        for (int segmentIndex = 1; segmentIndex < lane.Count; segmentIndex++)
        {
            Vector3 start = lane[segmentIndex - 1];
            Vector3 end = lane[segmentIndex];
            int sampleCount = Mathf.Max(
                1,
                Mathf.CeilToInt(Vector3.Distance(start, end) / 5f));
            for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
            {
                Vector3 point = Vector3.Lerp(
                    start,
                    end,
                    sampleIndex / (float)sampleCount);
                bool onSurface = false;
                for (int roadIndex = 0;
                     roadIndex < roadSegments.Count;
                     roadIndex++)
                {
                    Bounds roadBounds;
                    if (!TryGetRoadBounds(
                        roadSegments[roadIndex],
                        out roadBounds))
                        continue;

                    Vector3 flatPoint = new Vector3(
                        point.x,
                        roadBounds.center.y,
                        point.z);
                    if (roadBounds.Contains(flatPoint))
                    {
                        onSurface = true;
                        break;
                    }
                }

                if (!onSurface)
                    return false;
            }
        }
        return true;
    }

    private List<Vector3> BuildRightHandLane(
        List<Vector3> centerline,
        bool reverseDirection)
    {
        List<Vector3> lane = new List<Vector3>(centerline.Count);
        for (int i = 0; i < centerline.Count; i++)
        {
            int sourceIndex = reverseDirection
                ? centerline.Count - 1 - i
                : i;
            int previousIndex = reverseDirection
                ? Mathf.Min(centerline.Count - 1, sourceIndex + 1)
                : Mathf.Max(0, sourceIndex - 1);
            int nextIndex = reverseDirection
                ? Mathf.Max(0, sourceIndex - 1)
                : Mathf.Min(centerline.Count - 1, sourceIndex + 1);

            Vector3 tangent = Vector3.ProjectOnPlane(
                centerline[nextIndex] - centerline[previousIndex],
                Vector3.up).normalized;
            if (tangent.sqrMagnitude < 0.001f)
                continue;

            Vector3 rightSide = Vector3.Cross(Vector3.up, tangent).normalized;
            Vector3 point = centerline[sourceIndex]
                + rightSide * laneOffset;
            point.y += 0.35f;
            AppendPoint(lane, point);
        }
        return lane;
    }

    private static void LogVisibleRoadBounds(RoadSegment road)
    {
        Bounds bounds;
        if (!TryGetRoadBounds(road, out bounds))
        {
            Debug.LogWarning(
                "Visible Level 1 bounds unavailable for " + road.RoadId,
                road);
            return;
        }

        Debug.Log(
            "Visible Level 1 road "
            + road.RoadId
            + " object=" + road.gameObject.name
            + " min=" + bounds.min.ToString("F2")
            + " max=" + bounds.max.ToString("F2")
            + " center=" + bounds.center.ToString("F2"),
            road);
    }

    private static bool TryGetRoadBounds(RoadSegment road, out Bounds bounds)
    {
        bounds = default(Bounds);
        if (road == null)
            return false;

        if (road.RoadSurface != null)
        {
            bounds = road.RoadSurface.bounds;
            if (bounds.size.sqrMagnitude > 0.01f)
                return true;
        }

        Renderer renderer = road.GetComponent<Renderer>();
        if (renderer != null)
        {
            bounds = renderer.bounds;
            if (bounds.size.sqrMagnitude > 0.01f)
                return true;
        }

        return false;
    }

    private static List<Vector3> BuildVisibleMainCenterline(
        RoadSegment left,
        RoadSegment middle,
        RoadSegment right)
    {
        RoadSegment[] segments = { left, middle, right };
        float[] segmentCenterXs = new float[segments.Length];
        Bounds union = default(Bounds);
        Bounds middleBounds = default(Bounds);
        bool hasUnion = false;
        int segmentCenterCount = 0;
        for (int i = 0; i < segments.Length; i++)
        {
            Bounds roadBounds;
            if (!TryGetRoadBounds(segments[i], out roadBounds))
                continue;

            if (!hasUnion)
            {
                union = roadBounds;
                hasUnion = true;
            }
            else
            {
                union.Encapsulate(roadBounds);
            }

            if (segments[i] == middle)
                middleBounds = roadBounds;

            segmentCenterXs[segmentCenterCount] = roadBounds.center.x;
            segmentCenterCount++;
        }

        if (!hasUnion || segmentCenterCount == 0)
            return new List<Vector3>();

        System.Array.Sort(segmentCenterXs, 0, segmentCenterCount);
        float centerZ = middleBounds.size.sqrMagnitude > 0.01f
            ? middleBounds.center.z
            : union.center.z;

        List<Vector3> centerline = new List<Vector3>(segmentCenterCount + 2);
        AppendPoint(centerline, new Vector3(union.min.x, 0.35f, centerZ));
        for (int i = 0; i < segmentCenterCount; i++)
        {
            AppendPoint(
                centerline,
                new Vector3(segmentCenterXs[i], 0.35f, centerZ));
        }
        AppendPoint(centerline, new Vector3(union.max.x, 0.35f, centerZ));
        return centerline;
    }

    private static List<Vector3> BuildVisibleVerticalCenterline(
        RoadSegment branch)
    {
        Bounds bounds;
        if (!TryGetRoadBounds(branch, out bounds))
            return new List<Vector3>();

        List<Vector3> centerline = new List<Vector3>(4);
        AppendPoint(
            centerline,
            new Vector3(bounds.center.x, 0.35f, bounds.min.z));
        AppendPoint(
            centerline,
            new Vector3(bounds.center.x, 0.35f, bounds.max.z));
        return centerline;
    }

    private static List<Vector3> BuildVisibleRoadCenterline(RoadSegment road)
    {
        Bounds bounds;
        if (!TryGetRoadBounds(road, out bounds))
            return new List<Vector3>();

        List<Vector3> centerline = new List<Vector3>(2);
        if (bounds.size.x >= bounds.size.z)
        {
            AppendPoint(
                centerline,
                new Vector3(bounds.min.x, 0.35f, bounds.center.z));
            AppendPoint(
                centerline,
                new Vector3(bounds.max.x, 0.35f, bounds.center.z));
        }
        else
        {
            AppendPoint(
                centerline,
                new Vector3(bounds.center.x, 0.35f, bounds.min.z));
            AppendPoint(
                centerline,
                new Vector3(bounds.center.x, 0.35f, bounds.max.z));
        }
        return centerline;
    }

    private void ValidateDirectionalLaneLayout(RoadNetworkGraph level1)
    {
        IReadOnlyList<RoadSegment> roadSegments = level1.Roads;
        int validatedRoads = 0;
        for (int i = 0; i < roadSegments.Count; i++)
        {
            RoadSegment road = roadSegments[i];
            if (road == null
                || road.RoadId.StartsWith("L2_", System.StringComparison.Ordinal))
                continue;
            if (road.RoadId.IndexOf("L1_", System.StringComparison.Ordinal) != 0)
                continue;

            List<Vector3> centerline = BuildVisibleRoadCenterline(road);
            if (centerline.Count < 2)
                continue;

            List<Vector3> positiveLane =
                BuildRightHandLane(centerline, false);
            List<Vector3> negativeLane =
                BuildRightHandLane(centerline, true);
            float minimumLaneDistance =
                GetMinimumPointDistance(positiveLane, negativeLane);
            float requiredMinimumDistance =
                Mathf.Max(4f, laneOffset * 1.5f);

            if (minimumLaneDistance < requiredMinimumDistance)
            {
                Debug.LogWarning(
                    "Level 1 lane validation found insufficient separation on "
                    + road.RoadId + ": "
                    + minimumLaneDistance.ToString("F2")
                    + " m (required "
                    + requiredMinimumDistance.ToString("F2") + " m).",
                    road);
            }

            validatedRoads++;
        }

        if (validatedRoads != 5)
        {
            Debug.LogWarning(
                "Level 1 lane validation checked "
                + validatedRoads + " of 5 expected road segments.",
                level1);
        }
        else
        {
            Debug.Log(
                "Validated two directional lane paths on all 5 Level 1 road segments.",
                level1);
        }
    }

    private static float GetMinimumPointDistance(
        List<Vector3> firstLane,
        List<Vector3> secondLane)
    {
        float minimumDistanceSquared = float.PositiveInfinity;
        for (int firstIndex = 0; firstIndex < firstLane.Count; firstIndex++)
        {
            for (int secondIndex = 0; secondIndex < secondLane.Count; secondIndex++)
            {
                float distanceSquared =
                    (firstLane[firstIndex] - secondLane[secondIndex]).sqrMagnitude;
                if (distanceSquared < minimumDistanceSquared)
                    minimumDistanceSquared = distanceSquared;
            }
        }
        return float.IsPositiveInfinity(minimumDistanceSquared)
            ? float.PositiveInfinity
            : Mathf.Sqrt(minimumDistanceSquared);
    }

    private void ValidateGeneratedRoutes(RoadNetworkGraph level1)
    {
        for (int routeIndex = 0; routeIndex < routes.Count; routeIndex++)
        {
            TrafficRoute route = routes[routeIndex];
            if (route == null || route.Points.Count < 2)
                continue;

            float maximumCenterlineDistance = 0f;
            float minimumRoadSurfaceClearance = float.PositiveInfinity;
            int offRoadWaypoints = 0;
            int sampleCount = Mathf.Clamp(route.Points.Count, 2, 40);

            List<RoadSegment> intendedRoads =
                GetIntendedRoadsForRoute(level1, route.Name);
            for (int sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
            {
                float routeProgress =
                    sampleIndex / (float)(sampleCount - 1);
                Vector3 waypoint =
                    GetRoutePosition(route.Points, route.Length * routeProgress);
                float centerlineDistance =
                    GetMinimumDistanceToRoads(intendedRoads, waypoint);

                if (float.IsPositiveInfinity(centerlineDistance))
                {
                    offRoadWaypoints++;
                }
                else
                {
                    maximumCenterlineDistance =
                        Mathf.Max(maximumCenterlineDistance, centerlineDistance);
                }

                bool onAnySurface = false;
                for (int roadIndex = 0;
                     roadIndex < intendedRoads.Count;
                     roadIndex++)
                {
                    MeshCollider roadSurface =
                        intendedRoads[roadIndex].RoadSurface;
                    if (roadSurface == null)
                        continue;

                    RaycastHit hit;
                    if (!roadSurface.Raycast(
                        new Ray(
                        waypoint + Vector3.up * 20f,
                        Vector3.down),
                        out hit,
                        40f))
                    {
                        continue;
                    }

                    onAnySurface = true;
                    minimumRoadSurfaceClearance =
                        Mathf.Min(
                        minimumRoadSurfaceClearance,
                        Mathf.Abs(hit.point.y - waypoint.y));
                }
                if (!onAnySurface)
                {
                    offRoadWaypoints++;
                }

                bool insideRoadBounds = false;
                for (int roadIndex = 0;
                     roadIndex < intendedRoads.Count;
                     roadIndex++)
                {
                    Bounds roadBounds;
                    if (!TryGetRoadBounds(
                        intendedRoads[roadIndex],
                        out roadBounds))
                    {
                        continue;
                    }

                    Vector3 waypointBoundsPosition =
                        new Vector3(
                            waypoint.x,
                            roadBounds.center.y,
                            waypoint.z);
                    if (roadBounds.Contains(waypointBoundsPosition))
                    {
                        insideRoadBounds = true;
                        break;
                    }
                }
                if (!insideRoadBounds)
                {
                    offRoadWaypoints++;
                }
            }

            Debug.Log(
                "AI route " + route.Name
                + " start=" + route.Points[0].ToString("F2")
                + " end=" + route.Points[route.Points.Count - 1].ToString("F2")
                + " maxCenterlineDistance="
                + (float.IsPositiveInfinity(maximumCenterlineDistance)
                    ? "unknown"
                    : maximumCenterlineDistance.ToString("F2") + "m")
                + " offRoadWaypoints=" + offRoadWaypoints,
                this);
        }
    }

    private static List<RoadSegment> GetIntendedRoadsForRoute(
        RoadNetworkGraph level1,
        string routeName)
    {
        List<RoadSegment> roads = new List<RoadSegment>();
        if (routeName.StartsWith("WestStreet", System.StringComparison.Ordinal))
        {
            RoadSegment west = FindRoad(level1, "L1_VERTICAL_1");
            if (west != null)
                roads.Add(west);
        }
        else if (routeName.StartsWith("EastStreet", System.StringComparison.Ordinal))
        {
            RoadSegment east = FindRoad(level1, "L1_VERTICAL_2");
            if (east != null)
                roads.Add(east);
        }
        else
        {
            string[] mainIds =
            {
                "L1_MAIN_LEFT",
                "L1_MAIN_MIDDLE",
                "L1_MAIN_RIGHT"
            };
            for (int i = 0; i < mainIds.Length; i++)
            {
                RoadSegment road = FindRoad(level1, mainIds[i]);
                if (road != null)
                    roads.Add(road);
            }

            RoadSegment west = FindRoad(level1, "L1_VERTICAL_1");
            RoadSegment east = FindRoad(level1, "L1_VERTICAL_2");
            if (west != null)
                roads.Add(west);
            if (east != null)
                roads.Add(east);
        }
        return roads;
    }

    private static float GetMinimumDistanceToRoads(
        List<RoadSegment> roads,
        Vector3 waypoint)
    {
        float minimum = float.PositiveInfinity;
        for (int i = 0; i < roads.Count; i++)
        {
            float distance =
                GetDistanceToRoadCenterline(roads[i], waypoint);
            if (distance < minimum)
                minimum = distance;
        }
        return minimum;
    }

    private static float GetDistanceToRoadCenterline(
        RoadSegment road,
        Vector3 waypoint)
    {
        if (road == null || road.CenterlinePoints.Count < 2)
            return float.PositiveInfinity;

        float minimumDistanceSquared = float.PositiveInfinity;
        Vector3 flatWaypoint =
            Vector3.ProjectOnPlane(waypoint, Vector3.up);
        for (int i = 0; i < road.CenterlinePoints.Count - 1; i++)
        {
            Vector3 start = Vector3.ProjectOnPlane(
                road.GetWorldPoint(i), Vector3.up);
            Vector3 end = Vector3.ProjectOnPlane(
                road.GetWorldPoint(i + 1), Vector3.up);
            Vector3 segment = end - start;
            float segmentLengthSquared = segment.sqrMagnitude;
            float t = segmentLengthSquared <= Mathf.Epsilon
                ? 0f
                : Mathf.Clamp01(
                    Vector3.Dot(flatWaypoint - start, segment)
                    / segmentLengthSquared);
            float distanceSquared =
                (flatWaypoint - (start + segment * t)).sqrMagnitude;
            if (distanceSquared < minimumDistanceSquared)
                minimumDistanceSquared = distanceSquared;
        }
        return float.IsPositiveInfinity(minimumDistanceSquared)
            ? float.PositiveInfinity
            : Mathf.Sqrt(minimumDistanceSquared);
    }

    private static RoadSegment FindRoad(RoadNetworkGraph network, string roadId)
    {
        IReadOnlyList<RoadSegment> roads = network.Roads;
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i] != null && roads[i].RoadId == roadId)
                return roads[i];
        }
        return null;
    }

    private static void AppendRoad(List<Vector3> result, RoadSegment road)
    {
        for (int i = 0; i < road.CenterlinePoints.Count; i++)
            AppendPoint(result, road.GetWorldPoint(i));
    }

    private static void AppendPoint(List<Vector3> result, Vector3 point)
    {
        if (result.Count == 0 || (result[result.Count - 1] - point).sqrMagnitude > 0.01f)
            result.Add(point);
    }

    private List<VehicleSpawn> BuildSpawnPlan()
    {
        List<VehicleSpawn> plan = new List<VehicleSpawn>(trafficDensity);
        List<Vector3> reservedPositions = new List<Vector3>(trafficDensity);
        List<int> reservedRouteIndices = new List<int>(trafficDensity);
        if (trafficDensity == 0)
            return plan;
        if (routes.Count == 0)
            return plan;

        List<int> mainRoadRoutes = new List<int>();
        for (int routeIndex = 0; routeIndex < routes.Count; routeIndex++)
        {
            if (routes[routeIndex].Name.StartsWith(
                "Main_",
                System.StringComparison.Ordinal))
            {
                mainRoadRoutes.Add(routeIndex);
            }
        }

        if (mainRoadRoutes.Count == 0)
        {
            Debug.LogError(
                "AI traffic found no valid main-road lanes; refusing to spawn cars on vertical roads.",
                this);
            return plan;
        }

        int basePerRoute = trafficDensity / mainRoadRoutes.Count;
        int extraVehicles = trafficDensity % mainRoadRoutes.Count;
        for (int routeOffset = 0; routeOffset < mainRoadRoutes.Count; routeOffset++)
        {
            int routeIndex = mainRoadRoutes[routeOffset];
            int routeVehicleCount =
                basePerRoute + (routeOffset < extraVehicles ? 1 : 0);
            for (int vehicleIndex = 0; vehicleIndex < routeVehicleCount; vehicleIndex++)
            {
                float desiredProgress =
                    (vehicleIndex + 1f) / (routeVehicleCount + 1f);
                float spawnProgress;
                Vector3 spawnPosition;
                if (!TryFindSafeSpawn(
                    routes[routeIndex],
                    desiredProgress,
                    reservedPositions,
                    reservedRouteIndices,
                    routeIndex,
                    vehicleSpawnSpacing,
                    out spawnProgress,
                    out spawnPosition))
                {
                    continue;
                }

                plan.Add(new VehicleSpawn { routeIndex = routeIndex, progress = spawnProgress });
                reservedPositions.Add(spawnPosition);
                reservedRouteIndices.Add(routeIndex);
            }
        }

        for (int spacingTier = 0;
             spacingTier < 3 && plan.Count < trafficDensity;
             spacingTier++)
        {
            float minimumSpacing = spacingTier == 0
                ? vehicleSpawnSpacing
                : spacingTier == 1
                    ? Mathf.Max(
                        Mathf.Min(vehicleSpawnSpacing, 9f),
                        vehicleSpawnSpacing * 0.75f)
                    : Mathf.Min(vehicleSpawnSpacing, 9f);
            bool added;
            do
            {
                added = false;
                for (int routeOffset = 0;
                     routeOffset < mainRoadRoutes.Count && plan.Count < trafficDensity;
                     routeOffset++)
                {
                    int routeIndex = mainRoadRoutes[routeOffset];
                    float spawnProgress;
                    Vector3 spawnPosition;
                    if (!TryFindSafeSpawn(
                        routes[routeIndex],
                        0.5f,
                        reservedPositions,
                        reservedRouteIndices,
                        routeIndex,
                        minimumSpacing,
                        out spawnProgress,
                        out spawnPosition))
                    {
                        continue;
                    }

                    plan.Add(new VehicleSpawn
                    {
                        routeIndex = routeIndex,
                        progress = spawnProgress
                    });
                    reservedPositions.Add(spawnPosition);
                    reservedRouteIndices.Add(routeIndex);
                    added = true;
                }
            }
            while (added && plan.Count < trafficDensity);
        }

        return plan;
    }

    private bool TryFindSafeSpawn(
        TrafficRoute route,
        float desiredProgress,
        List<Vector3> reservedPositions,
        List<int> reservedRouteIndices,
        int routeIndex,
        float minimumReservedSpacing,
        out float spawnProgress,
        out Vector3 spawnPosition)
    {
        spawnProgress = 0f;
        spawnPosition = Vector3.zero;
        if (route.Length <= 2f)
            return false;

        float bestDifference = float.PositiveInfinity;
        int sampleCount = Mathf.Max(2, Mathf.CeilToInt(route.Length));
        Vector3 playerPosition = playerVehicle == null
            ? Vector3.positiveInfinity
            : playerVehicle.transform.position;

        for (int i = 1; i < sampleCount; i++)
        {
            float progress = i / (float)sampleCount;
            Vector3 candidate = GetRoutePosition(route.Points, route.Length * progress);
            if (!IsOnActiveRoad(candidate)
                || IsNearAnyJunction(candidate)
                || (playerVehicle != null
                    && FlatDistanceSquared(candidate, playerPosition)
                        < playerSpawnClearance * playerSpawnClearance)
                || IsNearReservedSpawn(
                    candidate,
                    routeIndex,
                    reservedPositions,
                    reservedRouteIndices,
                    minimumReservedSpacing))
            {
                continue;
            }

            float difference = Mathf.Abs(progress - desiredProgress);
            if (difference < bestDifference)
            {
                bestDifference = difference;
                spawnProgress = progress;
                spawnPosition = candidate;
            }
        }

        return !float.IsPositiveInfinity(bestDifference);
    }

    private bool IsNearAnyJunction(Vector3 position)
    {
        float clearanceSquared = intersectionSpawnClearance * intersectionSpawnClearance;
        for (int i = 0; i < junctionPositions.Count; i++)
        {
            if (FlatDistanceSquared(position, junctionPositions[i]) < clearanceSquared)
                return true;
        }
        return false;
    }

    private static bool IsNearReservedSpawn(
        Vector3 position,
        int routeIndex,
        List<Vector3> reservedPositions,
        List<int> reservedRouteIndices,
        float minimumSpacing)
    {
        float spacingSquared = minimumSpacing * minimumSpacing;
        for (int i = 0; i < reservedPositions.Count; i++)
        {
            if (reservedRouteIndices[i] != routeIndex)
                continue;

            if (FlatDistanceSquared(position, reservedPositions[i]) < spacingSquared)
                return true;
        }
        return false;
    }

    private bool IsOnVisibleLevel1Road(Vector3 position)
    {
        for (int i = 0; i < visibleLevel1RoadBounds.Count; i++)
        {
            Bounds bounds = visibleLevel1RoadBounds[i];
            Vector3 flatPosition =
                new Vector3(position.x, bounds.center.y, position.z);
            if (bounds.Contains(flatPosition))
                return true;
        }
        return false;
    }

    private bool IsOnActiveRoad(Vector3 position)
    {
        return useCenterlineRoadValidation
            ? IsPointWithinRoadWidths(position, visibleLevel1RoadSegments)
            : IsOnVisibleLevel1Road(position);
    }

    private bool IsPointInsideRoadCollider(Vector3 position)
    {
        for (int i = 0; i < visibleLevel1RoadBounds.Count; i++)
        {
            Bounds bounds = visibleLevel1RoadBounds[i];
            Vector3 flatPosition =
                new Vector3(position.x, bounds.center.y, position.z);
            if (bounds.Contains(flatPosition))
                return true;
        }
        return false;
    }

    private bool AreBothEndsOnSameRoadCollider(
        Vector3 first,
        Vector3 second)
    {
        for (int i = 0; i < visibleLevel1RoadBounds.Count; i++)
        {
            Bounds bounds = visibleLevel1RoadBounds[i];
            if (bounds.Contains(new Vector3(first.x, bounds.center.y, first.z))
                && bounds.Contains(new Vector3(second.x, bounds.center.y, second.z)))
            {
                return true;
            }
        }
        return false;
    }

    private bool IsCenterlineInsideVisibleRoadBounds(
        List<Vector3> centerline)
    {
        if (centerline == null || centerline.Count < 2)
            return false;

        for (int i = 0; i < centerline.Count; i++)
        {
            if (!IsOnVisibleLevel1Road(centerline[i]))
                return false;
        }
        return true;
    }

    private static float FlatDistanceSquared(Vector3 first, Vector3 second)
    {
        first.y = 0f;
        second.y = 0f;
        return (first - second).sqrMagnitude;
    }

    private static float FlatDistance(Vector3 first, Vector3 second)
    {
        return Mathf.Sqrt(FlatDistanceSquared(first, second));
    }

    private static float GetRouteLength(IReadOnlyList<Vector3> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++)
            length += Vector3.Distance(points[i - 1], points[i]);
        return length;
    }

    private static Vector3 GetRoutePosition(List<Vector3> points, float distance)
    {
        for (int i = 1; i < points.Count; i++)
        {
            float segmentLength = Vector3.Distance(points[i - 1], points[i]);
            if (distance <= segmentLength)
                return Vector3.Lerp(points[i - 1], points[i], distance / segmentLength);
            distance -= segmentLength;
        }
        return points[points.Count - 1];
    }

    private static AITrafficVehicle CreateVehicle(int index, string routeName)
    {
        GameObject car = new GameObject(
            "AI_Traffic_" + routeName + "_Car_" + (index + 1));
        car.transform.localScale = Vector3.one;

        Rigidbody body = car.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;

        int design = index % 3;
        Vector3 bodySize = design == 1
            ? new Vector3(2f, 0.85f, 3.6f)
            : design == 2
                ? new Vector3(2.25f, 1.1f, 4.6f)
                : new Vector3(2.2f, 0.9f, 4.2f);
        BoxCollider collider = car.AddComponent<BoxCollider>();
        collider.size = new Vector3(bodySize.x, bodySize.y + 0.3f, bodySize.z);
        collider.center = new Vector3(0f, (bodySize.y + 0.3f) * 0.5f, 0f);

        GameObject bodyObject = new GameObject("Body");
        bodyObject.AddComponent<MeshFilter>().sharedMesh = GetCubeMesh();
        bodyObject.AddComponent<MeshRenderer>().sharedMaterial =
            GetOrCreateCarMaterial(index);
        bodyObject.name = "Body";
        bodyObject.transform.SetParent(car.transform, false);
        bodyObject.transform.localPosition = new Vector3(0f, 0.65f + bodySize.y * 0.5f, 0f);
        bodyObject.transform.localScale = bodySize;

        GameObject cabin = new GameObject("Cabin");
        cabin.AddComponent<MeshFilter>().sharedMesh = GetCubeMesh();
        cabin.AddComponent<MeshRenderer>().sharedMaterial =
            GetOrCreateGlassMaterial();
        cabin.name = "Cabin";
        cabin.transform.SetParent(car.transform, false);
        cabin.transform.localPosition = new Vector3(0f, 1.35f + bodySize.y * 0.5f, -0.25f);
        cabin.transform.localScale = design == 2
            ? new Vector3(1.9f, 0.85f, 2.7f)
            : design == 1
                ? new Vector3(1.65f, 0.65f, 1.8f)
                : new Vector3(1.8f, 0.7f, 2.2f);

        float wheelX = bodySize.x * 0.52f;
        float wheelZ = bodySize.z * 0.32f;
        CreateWheel(car, "FrontLeft", new Vector3(-wheelX, 0.4f, wheelZ));
        CreateWheel(car, "FrontRight", new Vector3(wheelX, 0.4f, wheelZ));
        CreateWheel(car, "RearLeft", new Vector3(-wheelX, 0.4f, -wheelZ));
        CreateWheel(car, "RearRight", new Vector3(wheelX, 0.4f, -wheelZ));

        AITrafficVehicle vehicle = car.AddComponent<AITrafficVehicle>();
        return vehicle;
    }

    private static void CreateWheel(GameObject car, string name, Vector3 position)
    {
        GameObject wheel = new GameObject(name);
        wheel.AddComponent<MeshFilter>().sharedMesh = GetCylinderMesh();
        wheel.AddComponent<MeshRenderer>().sharedMaterial =
            GetOrCreateWheelMaterial();
        wheel.name = name;
        wheel.transform.SetParent(car.transform, false);
        wheel.transform.localPosition = position;
        wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        wheel.transform.localScale = new Vector3(0.9f, 0.18f, 0.9f);
    }

    private static Mesh GetCubeMesh()
    {
        if (cubeMesh == null)
        {
            GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(temp);
        }
        return cubeMesh;
    }

    private static Mesh GetCylinderMesh()
    {
        if (cylinderMesh == null)
        {
            GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinderMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(temp);
        }
        return cylinderMesh;
    }

    private static Material GetOrCreateCarMaterial(int index)
    {
        if (carMaterials == null)
        {
            Color[] colors =
            {
                new Color(0.12f, 0.38f, 0.78f),
                new Color(0.78f, 0.18f, 0.12f),
                new Color(0.12f, 0.68f, 0.32f),
                new Color(0.92f, 0.62f, 0.12f),
                new Color(0.82f, 0.84f, 0.86f),
                new Color(0.42f, 0.24f, 0.64f)
            };
            carMaterials = new Material[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                carMaterials[i] = new Material(Shader.Find("Universal Render Pipeline/Lit"))
                {
                    name = "AICar_Paint_" + (i + 1),
                    color = colors[i]
                };
            }
        }
        return carMaterials[index % carMaterials.Length];
    }

    private static Material GetOrCreateGlassMaterial()
    {
        if (glassMaterial == null)
        {
            glassMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
            {
                name = "AICar_Glass",
                color = new Color(0.08f, 0.16f, 0.22f)
            };
        }
        return glassMaterial;
    }

    private static Material GetOrCreateWheelMaterial()
    {
        if (wheelMaterial == null)
        {
            wheelMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
            {
                name = "AICar_Wheels",
                color = new Color(0.025f, 0.025f, 0.025f)
            };
        }
        return wheelMaterial;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        DrawBoundedRouteGizmos(mainDebugCenterline);

        for (int i = 0; i < routes.Count; i++)
        {
            TrafficRoute route = routes[i];
            if (route == null || route.Points.Count < 2)
                continue;

            Gizmos.color = Color.yellow;
            DrawBoundedRouteGizmos(route.Points);
        }
    }

    private void DrawBoundedRouteGizmos(List<Vector3> points)
    {
        Vector3 previous = Vector3.zero;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 point = points[i];
            point.y += 0.5f;
            Vector3 flatPoint = new Vector3(point.x, 0f, point.z);
            if (IsPointInsideRoadCollider(flatPoint))
            {
                if (i > 0
                    && IsPointInsideRoadCollider(previous)
                    && AreBothEndsOnSameRoadCollider(previous, point))
                {
                    Gizmos.DrawLine(previous, point);
                }
                Gizmos.DrawSphere(point, 0.35f);
            }
            previous = point;
        }
    }

}
