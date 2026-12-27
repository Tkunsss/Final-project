using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class RoadNetworkAuthoringTool : EditorWindow
{
    private const string MapRootName = "PhnomPenh_Unity_READY";
    private const string NetworkRootName = "RoadNetwork";
    private const string Level1RootName = "Level1_Roads";
    private const string Level2RootName = "Level2_Roads";

    private static readonly RoadDefinition[] Level1Roads =
    {
        new RoadDefinition("L1_MAIN_LEFT", "Main_Road_Left", RoadType.MainRoad, 40),
        new RoadDefinition("L1_MAIN_MIDDLE", "Main_Road_Middle", RoadType.MainRoad, 40),
        new RoadDefinition("L1_MAIN_RIGHT", "Main_Road_Right", RoadType.MainRoad, 40),
        new RoadDefinition("L1_VERTICAL_1", "Vertical_Road_1", RoadType.Local, 25),
        new RoadDefinition("L1_VERTICAL_2", "Vertical_Road_2", RoadType.Local, 25)
    };

    private static readonly RoadDefinition[] Level2Roads =
    {
        new RoadDefinition("L2_EAST_STREET", "L2_East_Street", RoadType.Connector, 25),
        new RoadDefinition("L2_MAIN_CONNECTING", "L2_Main_Connecting_Road", RoadType.MainRoad, 30),
        new RoadDefinition("L2_NORTH_2", "L2_North_Street_2", RoadType.ConstructionDetour, 20),
        new RoadDefinition("L2_NORTH_3", "L2_North_Street_3", RoadType.ConstructionDetour, 20),
        new RoadDefinition("L2_SOUTH_1", "L2_South_Street_1", RoadType.ConstructionDetour, 20),
        new RoadDefinition("L2_SOUTH_2", "L2_South_Street_2", RoadType.ConstructionDetour, 20),
        new RoadDefinition("L2_SOUTH_3", "L2_South_Street_3", RoadType.ConstructionDetour, 20)
    };

    private float junctionSnapDistance = 12f;

    [MenuItem("Tools/Phnom Penh/Road Network Authoring")]
    private static void Open()
    {
        GetWindow<RoadNetworkAuthoringTool>("Road Network");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Phnom Penh Road Network", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Builds scene-only road metadata and MeshColliders for the inspected FBX road meshes. " +
            "The original FBX is not changed. Centerlines remain editable in the Scene view.",
            MessageType.Info);

        junctionSnapDistance = EditorGUILayout.Slider("Endpoint snap distance", junctionSnapDistance, 2f, 20f);

        if (GUILayout.Button("Build / Refresh Both Road Networks", GUILayout.Height(32f)))
            BuildNetworks();

        using (new EditorGUI.DisabledScope(Selection.activeGameObject == null))
        {
            if (GUILayout.Button("Generate Centerline for Selected Road Mesh"))
                GenerateSelectedCenterline();
        }

        if (GUILayout.Button("Validate Level 1 and Level 2"))
            ValidateConfiguredNetworks();
    }

    public static bool BuildNetworksFromOpenScene()
    {
        RoadNetworkAuthoringTool tool = CreateInstance<RoadNetworkAuthoringTool>();
        try
        {
            return tool.BuildNetworks();
        }
        finally
        {
            DestroyImmediate(tool);
        }
    }

    public static void BuildSavedSceneFromCommandLine()
    {
        EditorSceneManager.OpenScene(
            "Assets/Scenes/PhnomPenhDriving.unity",
            OpenSceneMode.Single);
        bool success = BuildNetworksFromOpenScene();
        EditorApplication.Exit(success ? 0 : 1);
    }

    private bool BuildNetworks()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            Debug.LogError("Open the PhnomPenhDriving scene before building the road networks.");
            return false;
        }

        bool configured = false;
        try
        {
            Transform mapRoot = FindSceneRoot(scene, MapRootName);
            Transform networkRoot = FindSceneRoot(scene, NetworkRootName);
            string modelPath = GetModelPath(mapRoot);
            bool importerWasReadable = SetModelReadable(modelPath, true);

            try
            {
                mapRoot = FindSceneRoot(scene, MapRootName);
                networkRoot = FindSceneRoot(scene, NetworkRootName);
                Transform level1Root = FindOrCreateChild(networkRoot, Level1RootName);
                Transform level2Root = FindOrCreateChild(networkRoot, Level2RootName);
                AlignNetworkRoot(networkRoot, mapRoot);

                List<RoadSegment> level1Segments = BuildRoadSegments(mapRoot, Level1Roads);
                List<RoadSegment> level2Segments = BuildRoadSegments(mapRoot, Level2Roads);

                ConfigureLevel1Geometry(level1Segments);
                ConfigureLevel2Geometry(mapRoot, level2Segments);
                List<RoadJunction> level1Junctions = CollectJunctions(level1Root, level1Segments);
                List<RoadJunction> level2Junctions = CollectJunctions(level2Root, level2Segments);

                ConfigureGraph(level1Root, "Level1", level1Segments, level1Junctions);
                ConfigureGraph(level2Root, "Level2", level2Segments, level2Junctions);
                CreateLevel2MissionMarkers(level2Root, level2Segments);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                LogLevel2RouteResults(level2Root.GetComponent<RoadNetworkGraph>());
                SceneView.RepaintAll();
                configured = true;
            }
            finally
            {
                if (!importerWasReadable)
                    SetModelReadable(modelPath, false);

                Scene activeScene = EditorSceneManager.GetActiveScene();
                if (activeScene.IsValid() && activeScene.isLoaded && activeScene.isDirty)
                    EditorSceneManager.SaveScene(activeScene);
            }

            return configured;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorUtility.DisplayDialog(
                "Road network setup failed",
                exception.Message + "\n\nCheck the Console for details. No source FBX geometry was changed.",
                "OK");
            return false;
        }
    }

    private void GenerateSelectedCenterline()
    {
        GameObject selectedObject = Selection.activeGameObject;
        Scene selectedScene = selectedObject.scene;
        string selectedName = selectedObject.name;
        RoadSegment segment = selectedObject.GetComponent<RoadSegment>();
        MeshFilter meshFilter = selectedObject.GetComponent<MeshFilter>();
        if (meshFilter == null || meshFilter.sharedMesh == null)
        {
            Debug.LogError("Select a GameObject that has a MeshFilter with a mesh.");
            return;
        }

        string modelPath = AssetDatabase.GetAssetPath(meshFilter.sharedMesh);
        bool importerWasReadable = SetModelReadable(modelPath, true);
        try
        {
            if (selectedScene.IsValid() && selectedScene.isLoaded)
                selectedObject = FindUniqueDescendant(FindSceneRoot(selectedScene, MapRootName), selectedName).gameObject;
            else
                selectedObject = Selection.activeGameObject;

            meshFilter = selectedObject.GetComponent<MeshFilter>();
            segment = selectedObject.GetComponent<RoadSegment>();
            if (segment == null)
            {
                Undo.AddComponent<RoadSegment>(selectedObject);
                segment = selectedObject.GetComponent<RoadSegment>();
            }

            List<Vector3> worldPoints;
            float width;
            if (!TryGenerateCenterline(meshFilter, out worldPoints, out width))
            {
                Debug.LogError("Could not read the selected road mesh geometry.");
                return;
            }

            MeshCollider collider = EnsureRoadCollider(meshFilter);
            List<RoadCenterlinePoint> points = ToLocalPoints(segment.transform, worldPoints);
            Undo.RecordObject(segment, "Generate road centerline");
            segment.Configure(
                segment.RoadId,
                segment.RoadName,
                collider,
                width,
                segment.Type,
                segment.SpeedLimitKph,
                segment.TravelDirection,
                points);
            EditorUtility.SetDirty(segment);
            EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
            SceneView.RepaintAll();
        }
        finally
        {
            if (!importerWasReadable)
                SetModelReadable(modelPath, false);
        }
    }

    private static List<RoadSegment> BuildRoadSegments(Transform mapRoot, RoadDefinition[] definitions)
    {
        List<RoadSegment> segments = new List<RoadSegment>(definitions.Length);
        for (int i = 0; i < definitions.Length; i++)
        {
            RoadDefinition definition = definitions[i];
            Transform roadTransform = FindUniqueDescendant(mapRoot, definition.MeshName);
            MeshFilter meshFilter = roadTransform.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
                throw new InvalidOperationException("Road mesh has no MeshFilter or mesh: " + definition.MeshName);

            List<Vector3> worldPoints;
            float width;
            if (!TryGenerateCenterline(meshFilter, out worldPoints, out width))
                throw new InvalidOperationException("Could not read road mesh geometry: " + definition.MeshName);

            RoadSegment segment = roadTransform.GetComponent<RoadSegment>();
            if (segment == null)
                segment = Undo.AddComponent<RoadSegment>(roadTransform.gameObject);

            MeshCollider collider = EnsureRoadCollider(meshFilter);
            Undo.RecordObject(segment, "Configure road segment");
            segment.Configure(
                definition.Id,
                definition.MeshName,
                collider,
                width,
                definition.Type,
                definition.SpeedLimitKph,
                RoadTravelDirection.BothDirections,
                ToLocalPoints(roadTransform, worldPoints));
            EditorUtility.SetDirty(segment);
            segments.Add(segment);
        }

        return segments;
    }

    private static void ConfigureLevel1Geometry(List<RoadSegment> segments)
    {
        RoadSegment mainLeft = FindRoad(segments, "L1_MAIN_LEFT");
        RoadSegment mainMiddle = FindRoad(segments, "L1_MAIN_MIDDLE");
        RoadSegment mainRight = FindRoad(segments, "L1_MAIN_RIGHT");

        SetEndpointJunctions(mainLeft, "L1_START", "L1_JUNCTION_WEST");
        SetEndpointJunctions(mainMiddle, "L1_JUNCTION_WEST", "L1_JUNCTION_EAST");
        SetEndpointJunctions(mainRight, "L1_JUNCTION_EAST", "L1_DESTINATION");

        Vector3 westJunction = Vector3.Lerp(
            mainLeft.GetWorldPoint(mainLeft.CenterlinePoints.Count - 1),
            mainMiddle.GetWorldPoint(0),
            0.5f);
        Vector3 eastJunction = Vector3.Lerp(
            mainMiddle.GetWorldPoint(mainMiddle.CenterlinePoints.Count - 1),
            mainRight.GetWorldPoint(0),
            0.5f);
        SetNearestPointJunction(
            FindRoad(segments, "L1_VERTICAL_1"), westJunction, "L1_JUNCTION_WEST");
        SetNearestPointJunction(
            FindRoad(segments, "L1_VERTICAL_2"), eastJunction, "L1_JUNCTION_EAST");
    }

    private static void SetEndpointJunctions(
        RoadSegment road,
        string startJunctionId,
        string endJunctionId)
    {
        List<RoadCenterlinePoint> points = road.CenterlinePoints;
        if (points.Count < 2)
            throw new InvalidOperationException("Road needs at least two mesh-derived centerline points: " + road.RoadId);

        Undo.RecordObject(road, "Set Level 1 road junctions");
        points[0].junctionId = startJunctionId;
        points[points.Count - 1].junctionId = endJunctionId;
        EditorUtility.SetDirty(road);
    }

    private static void SetNearestPointJunction(
        RoadSegment road,
        Vector3 junctionPosition,
        string junctionId)
    {
        List<RoadCenterlinePoint> points = road.CenterlinePoints;
        if (points.Count < 2)
            throw new InvalidOperationException("Road needs at least two mesh-derived centerline points: " + road.RoadId);

        int nearestIndex = 0;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < points.Count; i++)
        {
            float distance = (road.GetWorldPoint(i) - junctionPosition).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestIndex = i;
            }
        }

        Undo.RecordObject(road, "Set Level 1 road junctions");
        points[nearestIndex].junctionId = junctionId;
        EditorUtility.SetDirty(road);
    }

    private void ConfigureLevel2Geometry(Transform mapRoot, List<RoadSegment> segments)
    {
        RoadSegment mainRoad = FindRoad(segments, "L2_MAIN_CONNECTING");
        Undo.RecordObject(mainRoad, "Configure Level 2 closure and endpoints");
        List<RoadCenterlinePoint> points = mainRoad.CenterlinePoints;
        if (points.Count < 2)
            throw new InvalidOperationException("The Level 2 main road needs at least two generated centerline points.");

        points[0].junctionId = "L2_DESTINATION";
        points[points.Count - 1].junctionId = "L2_START_A";

        Transform closure = FindUniqueDescendant(mapRoot, "L2_Middle_Closure_Base");
        Vector3 closurePosition = closure.position;
        float closureDistance = FindClosestDistanceOnRoad(mainRoad, closurePosition);
        float halfBlockedLength = 3f;
        float roadLength = mainRoad.GetCenterlineLength();
        float blockedStart = Mathf.Clamp(closureDistance - halfBlockedLength, 0f, roadLength);
        float blockedEnd = Mathf.Clamp(closureDistance + halfBlockedLength, 0f, roadLength);
        if (blockedEnd - blockedStart < 1f)
            throw new InvalidOperationException("Could not place a blocked interval at the existing Level 2 closure.");

        InsertPointAtDistance(mainRoad, blockedStart, "", false);
        InsertPointAtDistance(mainRoad, blockedEnd, "", true);
        ConnectRoadIntersections(segments, junctionSnapDistance);
        ConfigureLevel2RouteTopology(segments);

        for (int i = 0; i < segments.Count; i++)
            EditorUtility.SetDirty(segments[i]);
    }

    private static void ConfigureLevel2RouteTopology(List<RoadSegment> segments)
    {
        SetRoadEndpoints(FindRoad(segments, "L2_NORTH_3"), "L2_START_A", "L2_UPPER_EAST");
        SetRoadEndpoints(FindRoad(segments, "L2_EAST_STREET"), "L2_UPPER_EAST", "L2_UPPER_WEST");
        SetRoadEndpoints(FindRoad(segments, "L2_NORTH_2"), "L2_UPPER_WEST", "L2_DESTINATION");

        SetRoadEndpoints(FindRoad(segments, "L2_SOUTH_3"), "L2_START_A", "L2_LOWER_EAST");
        SetRoadEndpoints(FindRoad(segments, "L2_SOUTH_2"), "L2_LOWER_EAST", "L2_LOWER_MID");
        SetRoadEndpoints(FindRoad(segments, "L2_SOUTH_1"), "L2_LOWER_MID", "L2_DESTINATION");
    }

    private static void SetRoadEndpoints(RoadSegment road, string firstJunctionId, string lastJunctionId)
    {
        if (road.CenterlinePoints.Count < 2)
            throw new InvalidOperationException("Road needs at least two centerline points: " + road.RoadId);

        road.CenterlinePoints[0].junctionId = firstJunctionId;
        road.CenterlinePoints[road.CenterlinePoints.Count - 1].junctionId = lastJunctionId;
        EditorUtility.SetDirty(road);
    }

    private static List<RoadJunction> CollectJunctions(Transform graphRoot, List<RoadSegment> segments)
    {
        Dictionary<string, List<Vector3>> positions = new Dictionary<string, List<Vector3>>();
        for (int i = 0; i < segments.Count; i++)
        {
            RoadSegment road = segments[i];
            for (int pointIndex = 0; pointIndex < road.CenterlinePoints.Count; pointIndex++)
            {
                string junctionId = road.CenterlinePoints[pointIndex].junctionId;
                if (string.IsNullOrWhiteSpace(junctionId))
                    continue;

                List<Vector3> points;
                if (!positions.TryGetValue(junctionId, out points))
                {
                    points = new List<Vector3>();
                    positions.Add(junctionId, points);
                }

                points.Add(road.GetWorldPoint(pointIndex));
            }
        }

        List<RoadJunction> junctions = new List<RoadJunction>(positions.Count);
        foreach (KeyValuePair<string, List<Vector3>> pair in positions)
        {
            Vector3 average = Vector3.zero;
            for (int i = 0; i < pair.Value.Count; i++)
                average += pair.Value[i];
            average /= pair.Value.Count;

            junctions.Add(new RoadJunction(pair.Key, graphRoot.InverseTransformPoint(average)));
        }

        return junctions;
    }

    private static void ConfigureGraph(
        Transform graphRoot,
        string networkId,
        List<RoadSegment> segments,
        List<RoadJunction> junctions)
    {
        RoadNetworkGraph graph = graphRoot.GetComponent<RoadNetworkGraph>();
        if (graph == null)
            graph = Undo.AddComponent<RoadNetworkGraph>(graphRoot.gameObject);

        Undo.RecordObject(graph, "Configure road network graph");
        graph.Configure(networkId, segments, junctions);
        EditorUtility.SetDirty(graph);
    }

    private static void CreateLevel2MissionMarkers(Transform level2Root, List<RoadSegment> segments)
    {
        RoadSegment mainRoad = FindRoad(segments, "L2_MAIN_CONNECTING");
        Transform start = FindOrCreateChild(level2Root, "Start_A");
        Transform destination = FindOrCreateChild(level2Root, "Destination_B");
        Undo.RecordObject(start, "Set Level 2 start marker");
        Undo.RecordObject(destination, "Set Level 2 destination marker");
        start.position = mainRoad.GetWorldPoint(mainRoad.CenterlinePoints.Count - 1);
        destination.position = mainRoad.GetWorldPoint(0);
    }

    private static void LogLevel2RouteResults(RoadNetworkGraph graph)
    {
        if (graph == null)
            return;

        List<string> errors = graph.ValidateGraph();
        if (errors.Count > 0)
            Debug.LogWarning("Level 2 road graph needs correction:\n- " + string.Join("\n- ", errors));

        RoadRoute route;
        bool completeRoute = graph.TryFindShortestRoute(
            "L2_START_A", "L2_DESTINATION", out route);
        if (completeRoute)
            Debug.Log("Level 2 shortest route is connected. Distance: " + route.TotalLength.ToString("F1") + " m.");
        else
            Debug.LogWarning("Level 2 Start_A cannot yet reach Destination_B. Adjust centerline junction points in the Scene view.");

        List<string> excludeLowerRoute = new List<string>
        {
            "L2_SOUTH_1",
            "L2_SOUTH_2",
            "L2_SOUTH_3"
        };
        bool upperConnected = graph.TryFindShortestRoute(
            "L2_START_A", "L2_DESTINATION", out route, excludeLowerRoute);

        List<string> excludeUpperRoute = new List<string>
        {
            "L2_EAST_STREET",
            "L2_NORTH_2",
            "L2_NORTH_3"
        };
        bool lowerConnected = graph.TryFindShortestRoute(
            "L2_START_A", "L2_DESTINATION", out route, excludeUpperRoute);

        Debug.Log("Level 2 alternative connectivity — upper: " + upperConnected + ", lower: " + lowerConnected + ".");
    }

    private static bool TryGenerateCenterline(MeshFilter meshFilter, out List<Vector3> worldPoints, out float width)
    {
        worldPoints = new List<Vector3>();
        width = 0f;
        Vector3[] vertices = meshFilter.sharedMesh.vertices;
        if (vertices == null || vertices.Length < 4)
            return false;

        List<Vector3> samples = new List<Vector3>(vertices.Length);
        float meanX = 0f;
        float meanZ = 0f;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 world = meshFilter.transform.TransformPoint(vertices[i]);
            samples.Add(world);
            meanX += world.x;
            meanZ += world.z;
        }

        meanX /= samples.Count;
        meanZ /= samples.Count;
        float covarianceXX = 0f;
        float covarianceZZ = 0f;
        float covarianceXZ = 0f;
        for (int i = 0; i < samples.Count; i++)
        {
            float x = samples[i].x - meanX;
            float z = samples[i].z - meanZ;
            covarianceXX += x * x;
            covarianceZZ += z * z;
            covarianceXZ += x * z;
        }

        float angle = 0.5f * Mathf.Atan2(2f * covarianceXZ, covarianceXX - covarianceZZ);
        Vector2 axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        if (Mathf.Abs(axis.x) >= Mathf.Abs(axis.y))
        {
            if (axis.x < 0f)
                axis = -axis;
        }
        else if (axis.y < 0f)
        {
            axis = -axis;
        }

        float minimumProjection = float.PositiveInfinity;
        float maximumProjection = float.NegativeInfinity;
        for (int i = 0; i < samples.Count; i++)
        {
            float projection = Vector2.Dot(new Vector2(samples[i].x, samples[i].z), axis);
            minimumProjection = Mathf.Min(minimumProjection, projection);
            maximumProjection = Mathf.Max(maximumProjection, projection);
        }

        float length = maximumProjection - minimumProjection;
        if (length < 0.5f)
            return false;

        int binCount = Mathf.Clamp(Mathf.CeilToInt(length / 18f), 2, 64);
        CenterlineBin[] bins = new CenterlineBin[binCount];
        float acrossX = -axis.y;
        float acrossZ = axis.x;
        for (int i = 0; i < samples.Count; i++)
        {
            Vector3 sample = samples[i];
            float projection = Vector2.Dot(new Vector2(sample.x, sample.z), axis);
            int binIndex = Mathf.Clamp(
                Mathf.FloorToInt((projection - minimumProjection) / length * binCount),
                0,
                binCount - 1);
            bins[binIndex].Add(
                sample,
                sample.x * acrossX + sample.z * acrossZ);
        }

        List<float> widths = new List<float>();
        for (int i = 0; i < bins.Length; i++)
        {
            if (bins[i].Count == 0)
                continue;

            worldPoints.Add(bins[i].Average);
            if (bins[i].MaximumAcross > bins[i].MinimumAcross)
                widths.Add(bins[i].MaximumAcross - bins[i].MinimumAcross);
        }

        if (worldPoints.Count < 2)
            return false;

        widths.Sort();
        width = widths.Count == 0 ? 8f : widths[widths.Count / 2];
        width = Mathf.Clamp(width, 2f, 40f);
        return true;
    }

    private static MeshCollider EnsureRoadCollider(MeshFilter meshFilter)
    {
        MeshCollider collider = meshFilter.GetComponent<MeshCollider>();
        if (collider == null)
            collider = Undo.AddComponent<MeshCollider>(meshFilter.gameObject);

        Undo.RecordObject(collider, "Assign road surface collider");
        collider.sharedMesh = meshFilter.sharedMesh;
        collider.convex = false;
        collider.isTrigger = false;
        return collider;
    }

    private static List<RoadCenterlinePoint> ToLocalPoints(Transform roadTransform, List<Vector3> worldPoints)
    {
        List<RoadCenterlinePoint> result = new List<RoadCenterlinePoint>(worldPoints.Count);
        for (int i = 0; i < worldPoints.Count; i++)
            result.Add(new RoadCenterlinePoint(roadTransform.InverseTransformPoint(worldPoints[i])));
        return result;
    }

    private static RoadSegment FindRoad(List<RoadSegment> roads, string id)
    {
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i].RoadId == id)
                return roads[i];
        }

        throw new InvalidOperationException("Road segment not found in generated network: " + id);
    }

    private static void ConnectNearbyRoadEndpoints(List<RoadSegment> roads, float maximumDistance)
    {
        int junctionNumber = 0;
        for (int firstIndex = 0; firstIndex < roads.Count; firstIndex++)
        {
            RoadSegment firstRoad = roads[firstIndex];
            for (int secondIndex = firstIndex + 1; secondIndex < roads.Count; secondIndex++)
            {
                RoadSegment secondRoad = roads[secondIndex];
                ConnectEndpointToRoad(firstRoad, 0, secondRoad, maximumDistance, ref junctionNumber);
                ConnectEndpointToRoad(firstRoad, firstRoad.CenterlinePoints.Count - 1, secondRoad, maximumDistance, ref junctionNumber);
                ConnectEndpointToRoad(secondRoad, 0, firstRoad, maximumDistance, ref junctionNumber);
                ConnectEndpointToRoad(secondRoad, secondRoad.CenterlinePoints.Count - 1, firstRoad, maximumDistance, ref junctionNumber);
            }
        }
    }

    private static void ConnectEndpointToRoad(
        RoadSegment endpointRoad,
        int endpointIndex,
        RoadSegment targetRoad,
        float maximumDistance,
        ref int junctionNumber)
    {
        if (endpointIndex < 0 || endpointIndex >= endpointRoad.CenterlinePoints.Count)
            return;

        Vector3 endpoint = endpointRoad.GetWorldPoint(endpointIndex);
        PolylineProjection projection;
        if (!TryProjectToPolyline(targetRoad, endpoint, out projection) || projection.Distance > maximumDistance)
            return;

        RoadCenterlinePoint endpointPoint = endpointRoad.CenterlinePoints[endpointIndex];
        Undo.RecordObject(endpointRoad, "Connect Level 2 road junction");
        Undo.RecordObject(targetRoad, "Connect Level 2 road junction");
        RoadCenterlinePoint adjacentPoint = GetNearestExistingPoint(targetRoad, projection.Point, 1f);
        string junctionId = !string.IsNullOrWhiteSpace(endpointPoint.junctionId)
            ? endpointPoint.junctionId
            : adjacentPoint != null && !string.IsNullOrWhiteSpace(adjacentPoint.junctionId)
                ? adjacentPoint.junctionId
                : "L2_JUNCTION_" + (++junctionNumber).ToString("00");

        endpointPoint.junctionId = junctionId;
        InsertJunctionPoint(targetRoad, projection, junctionId);
        EditorUtility.SetDirty(endpointRoad);
        EditorUtility.SetDirty(targetRoad);
    }

    private static void ConnectRoadIntersections(List<RoadSegment> roads, float maximumDistance)
    {
        int junctionNumber = 100;
        for (int firstIndex = 0; firstIndex < roads.Count; firstIndex++)
        {
            RoadSegment firstRoad = roads[firstIndex];
            for (int secondIndex = firstIndex + 1; secondIndex < roads.Count; secondIndex++)
            {
                RoadSegment secondRoad = roads[secondIndex];
                for (int firstEdge = 0; firstEdge < firstRoad.CenterlinePoints.Count - 1; firstEdge++)
                {
                    for (int secondEdge = 0; secondEdge < secondRoad.CenterlinePoints.Count - 1; secondEdge++)
                    {
                        PolylineProjection firstProjection;
                        PolylineProjection secondProjection;
                        if (!TryClosestSegmentPair(
                            firstRoad,
                            firstEdge,
                            secondRoad,
                            secondEdge,
                            out firstProjection,
                            out secondProjection)
                            || firstProjection.Distance > maximumDistance)
                        {
                            continue;
                        }

                        RoadCenterlinePoint firstExistingPoint =
                            GetNearestExistingPoint(firstRoad, firstProjection.Point, 0.5f);
                        RoadCenterlinePoint secondExistingPoint =
                            GetNearestExistingPoint(secondRoad, secondProjection.Point, 0.5f);

                        string junctionId =
                            firstExistingPoint != null && !string.IsNullOrWhiteSpace(firstExistingPoint.junctionId)
                                ? firstExistingPoint.junctionId
                                : secondExistingPoint != null && !string.IsNullOrWhiteSpace(secondExistingPoint.junctionId)
                                    ? secondExistingPoint.junctionId
                                    : "L2_JUNCTION_" + (++junctionNumber).ToString("000");

                        Undo.RecordObject(firstRoad, "Connect Level 2 road intersection");
                        Undo.RecordObject(secondRoad, "Connect Level 2 road intersection");
                        InsertJunctionPoint(firstRoad, firstProjection, junctionId);
                        InsertJunctionPoint(secondRoad, secondProjection, junctionId);
                        EditorUtility.SetDirty(firstRoad);
                        EditorUtility.SetDirty(secondRoad);
                    }
                }
            }
        }
    }

    private static bool TryClosestSegmentPair(
        RoadSegment firstRoad,
        int firstEdgeIndex,
        RoadSegment secondRoad,
        int secondEdgeIndex,
        out PolylineProjection firstProjection,
        out PolylineProjection secondProjection)
    {
        firstProjection = default(PolylineProjection);
        secondProjection = default(PolylineProjection);

        Vector3 firstStart = firstRoad.GetWorldPoint(firstEdgeIndex);
        Vector3 firstEnd = firstRoad.GetWorldPoint(firstEdgeIndex + 1);
        Vector3 secondStart = secondRoad.GetWorldPoint(secondEdgeIndex);
        Vector3 secondEnd = secondRoad.GetWorldPoint(secondEdgeIndex + 1);

        Vector2 firstA = new Vector2(firstStart.x, firstStart.z);
        Vector2 firstB = new Vector2(firstEnd.x, firstEnd.z);
        Vector2 secondA = new Vector2(secondStart.x, secondStart.z);
        Vector2 secondB = new Vector2(secondEnd.x, secondEnd.z);

        Vector2 firstDirection = firstB - firstA;
        Vector2 secondDirection = secondB - secondA;
        Vector2 difference = firstA - secondA;
        float firstLengthSquared = Vector2.Dot(firstDirection, firstDirection);
        float secondLengthSquared = Vector2.Dot(secondDirection, secondDirection);
        float directionDot = Vector2.Dot(firstDirection, secondDirection);
        float differenceFirstDot = Vector2.Dot(firstDirection, difference);
        float differenceSecondDot = Vector2.Dot(secondDirection, difference);
        float denominator = firstLengthSquared * secondLengthSquared - directionDot * directionDot;

        float firstT;
        float secondT;
        if (firstLengthSquared <= Mathf.Epsilon && secondLengthSquared <= Mathf.Epsilon)
        {
            firstT = 0f;
            secondT = 0f;
        }
        else if (firstLengthSquared <= Mathf.Epsilon)
        {
            firstT = 0f;
            secondT = Mathf.Clamp01(differenceSecondDot / secondLengthSquared);
        }
        else if (secondLengthSquared <= Mathf.Epsilon)
        {
            secondT = 0f;
            firstT = Mathf.Clamp01(-differenceFirstDot / firstLengthSquared);
        }
        else if (denominator <= Mathf.Epsilon)
        {
            firstT = 0f;
            secondT = Mathf.Clamp01(differenceSecondDot / secondLengthSquared);
        }
        else
        {
            firstT = Mathf.Clamp01(
                (directionDot * differenceSecondDot - differenceFirstDot * secondLengthSquared)
                / denominator);
            secondT = Mathf.Clamp01(
                (directionDot * firstT - differenceSecondDot)
                / secondLengthSquared);
        }

        Vector2 firstPoint = firstA + firstDirection * firstT;
        Vector2 secondPoint = secondA + secondDirection * secondT;
        float distance = Vector2.Distance(firstPoint, secondPoint);
        firstProjection = new PolylineProjection(
            firstEdgeIndex,
            firstT,
            new Vector3(firstPoint.x, 0f, firstPoint.y),
            distance);
        secondProjection = new PolylineProjection(
            secondEdgeIndex,
            secondT,
            new Vector3(secondPoint.x, 0f, secondPoint.y),
            distance);
        return true;
    }

    private static void InsertJunctionPoint(RoadSegment road, PolylineProjection projection, string junctionId)
    {
        RoadCenterlinePoint exactPoint = GetNearestExistingPoint(road, projection.Point, 0.5f);
        if (exactPoint != null)
        {
            exactPoint.junctionId = junctionId;
            return;
        }

        int insertIndex = projection.EdgeIndex + 1;
        bool inheritedBlock = road.CenterlinePoints[insertIndex].blockedFromPrevious;
        road.CenterlinePoints.Insert(
            insertIndex,
            new RoadCenterlinePoint(
                road.transform.InverseTransformPoint(projection.Point),
                junctionId,
                false));
        if (inheritedBlock)
            road.CenterlinePoints[insertIndex + 1].blockedFromPrevious = true;
    }

    private static RoadCenterlinePoint GetNearestExistingPoint(RoadSegment road, Vector3 position, float maximumDistance)
    {
        for (int i = 0; i < road.CenterlinePoints.Count; i++)
        {
            if (Vector3.Distance(road.GetWorldPoint(i), position) <= maximumDistance)
                return road.CenterlinePoints[i];
        }

        return null;
    }

    private static bool TryProjectToPolyline(RoadSegment road, Vector3 position, out PolylineProjection projection)
    {
        projection = default(PolylineProjection);
        if (road.CenterlinePoints.Count < 2)
            return false;

        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < road.CenterlinePoints.Count - 1; i++)
        {
            Vector3 start = road.GetWorldPoint(i);
            Vector3 end = road.GetWorldPoint(i + 1);
            Vector3 flatStart = new Vector3(start.x, 0f, start.z);
            Vector3 flatEnd = new Vector3(end.x, 0f, end.z);
            Vector3 flatPosition = new Vector3(position.x, 0f, position.z);
            Vector3 edge = flatEnd - flatStart;
            float edgeLengthSquared = edge.sqrMagnitude;
            if (edgeLengthSquared <= Mathf.Epsilon)
                continue;

            float t = Mathf.Clamp01(Vector3.Dot(flatPosition - flatStart, edge) / edgeLengthSquared);
            Vector3 nearest = Vector3.Lerp(start, end, t);
            float distance = Vector2.Distance(
                new Vector2(position.x, position.z),
                new Vector2(nearest.x, nearest.z));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                projection = new PolylineProjection(i, t, nearest, distance);
            }
        }

        return !float.IsPositiveInfinity(bestDistance);
    }

    private static float FindClosestDistanceOnRoad(RoadSegment road, Vector3 position)
    {
        float accumulatedDistance = 0f;
        float bestDistance = float.PositiveInfinity;
        float bestDistanceAlongRoad = 0f;
        for (int i = 0; i < road.CenterlinePoints.Count - 1; i++)
        {
            Vector3 start = road.GetWorldPoint(i);
            Vector3 end = road.GetWorldPoint(i + 1);
            Vector3 flatStart = new Vector3(start.x, 0f, start.z);
            Vector3 flatEnd = new Vector3(end.x, 0f, end.z);
            Vector3 flatPosition = new Vector3(position.x, 0f, position.z);
            Vector3 edge = flatEnd - flatStart;
            float length = edge.magnitude;
            if (length <= Mathf.Epsilon)
                continue;

            float t = Mathf.Clamp01(Vector3.Dot(flatPosition - flatStart, edge) / (length * length));
            float distance = Vector3.Distance(flatPosition, flatStart + edge * t);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestDistanceAlongRoad = accumulatedDistance + length * t;
            }

            accumulatedDistance += length;
        }

        return bestDistanceAlongRoad;
    }

    private static void InsertPointAtDistance(RoadSegment road, float targetDistance, string junctionId, bool blockedFromPrevious)
    {
        float distanceFromStart = 0f;
        for (int i = 0; i < road.CenterlinePoints.Count - 1; i++)
        {
            Vector3 start = road.GetWorldPoint(i);
            Vector3 end = road.GetWorldPoint(i + 1);
            float edgeLength = Vector3.Distance(start, end);
            if (edgeLength <= Mathf.Epsilon)
                continue;

            if (distanceFromStart + edgeLength >= targetDistance)
            {
                float t = Mathf.Clamp01((targetDistance - distanceFromStart) / edgeLength);
                Vector3 worldPoint = Vector3.Lerp(start, end, t);
                road.CenterlinePoints.Insert(
                    i + 1,
                    new RoadCenterlinePoint(
                        road.transform.InverseTransformPoint(worldPoint),
                        junctionId,
                        blockedFromPrevious));
                return;
            }

            distanceFromStart += edgeLength;
        }
    }

    private static void AlignNetworkRoot(Transform networkRoot, Transform mapRoot)
    {
        Undo.RecordObject(networkRoot, "Align road network to imported map");
        networkRoot.SetPositionAndRotation(mapRoot.position, mapRoot.rotation);
        networkRoot.localScale = mapRoot.lossyScale;
        EditorUtility.SetDirty(networkRoot);
    }

    private static Transform FindOrCreateChild(Transform parent, string childName)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            if (parent.GetChild(i).name == childName)
                return parent.GetChild(i);
        }

        GameObject child = new GameObject(childName);
        Undo.RegisterCreatedObjectUndo(child, "Create road network object");
        child.transform.SetParent(parent, false);
        return child.transform;
    }

    private static Transform FindSceneRoot(Scene scene, string rootName)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        Transform result = null;
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i].name != rootName)
                continue;
            if (result != null)
                throw new InvalidOperationException("More than one scene root is named " + rootName + ".");
            result = roots[i].transform;
        }

        if (result == null)
            throw new InvalidOperationException("Could not find scene root: " + rootName);
        return result;
    }

    private static Transform FindUniqueDescendant(Transform parent, string childName)
    {
        List<Transform> matches = new List<Transform>();
        CollectNamedChildren(parent, childName, matches);
        if (matches.Count != 1)
            throw new InvalidOperationException(
                "Expected one FBX object named " + childName + ", found " + matches.Count + ".");
        return matches[0];
    }

    private static void CollectNamedChildren(Transform current, string targetName, List<Transform> matches)
    {
        if (current.name == targetName)
            matches.Add(current);

        for (int i = 0; i < current.childCount; i++)
            CollectNamedChildren(current.GetChild(i), targetName, matches);
    }

    private static string GetModelPath(Transform mapRoot)
    {
        GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(mapRoot.gameObject);
        string path = source == null ? string.Empty : AssetDatabase.GetAssetPath(source);
        if (string.IsNullOrEmpty(path))
            throw new InvalidOperationException("Could not resolve the imported FBX asset for " + mapRoot.name + ".");
        return path;
    }

    private static bool SetModelReadable(string modelPath, bool readable)
    {
        ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException("No ModelImporter was found for " + modelPath + ".");

        bool previousValue = importer.isReadable;
        if (previousValue != readable)
        {
            importer.isReadable = readable;
            importer.SaveAndReimport();
        }

        return previousValue;
    }

    private static void ValidateConfiguredNetworks()
    {
        RoadNetworkGraph[] graphs = FindObjectsByType<RoadNetworkGraph>(FindObjectsSortMode.None);
        if (graphs.Length == 0)
        {
            Debug.LogWarning("No road network graphs are configured in the open scene.");
            return;
        }

        for (int i = 0; i < graphs.Length; i++)
        {
            List<string> errors = graphs[i].ValidateGraph();
            if (errors.Count == 0)
                Debug.Log(graphs[i].NetworkId + " graph passed validation.");
            else
                Debug.LogWarning(graphs[i].NetworkId + " graph needs correction:\n- " + string.Join("\n- ", errors));
        }

        LogLevel2RouteResults(FindGraph("Level2"));
    }

    private static RoadNetworkGraph FindGraph(string id)
    {
        RoadNetworkGraph[] graphs = FindObjectsByType<RoadNetworkGraph>(FindObjectsSortMode.None);
        for (int i = 0; i < graphs.Length; i++)
        {
            if (graphs[i].NetworkId == id)
                return graphs[i];
        }

        return null;
    }

    private struct RoadDefinition
    {
        public readonly string Id;
        public readonly string MeshName;
        public readonly RoadType Type;
        public readonly int SpeedLimitKph;

        public RoadDefinition(string id, string meshName, RoadType type, int speedLimitKph)
        {
            Id = id;
            MeshName = meshName;
            Type = type;
            SpeedLimitKph = speedLimitKph;
        }
    }

    private struct PolylineProjection
    {
        public readonly int EdgeIndex;
        public readonly float T;
        public readonly Vector3 Point;
        public readonly float Distance;

        public PolylineProjection(int edgeIndex, float t, Vector3 point, float distance)
        {
            EdgeIndex = edgeIndex;
            T = t;
            Point = point;
            Distance = distance;
        }
    }

    private struct CenterlineBin
    {
        public int Count;
        public Vector3 Sum;
        public float MinimumAcross;
        public float MaximumAcross;

        public Vector3 Average { get { return Count == 0 ? Vector3.zero : Sum / Count; } }

        public void Add(Vector3 position, float across)
        {
            if (Count == 0)
            {
                MinimumAcross = across;
                MaximumAcross = across;
            }
            else
            {
                MinimumAcross = Mathf.Min(MinimumAcross, across);
                MaximumAcross = Mathf.Max(MaximumAcross, across);
            }

            Count++;
            Sum += position;
        }
    }
}

[CustomEditor(typeof(RoadSegment))]
public sealed class RoadSegmentSceneEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.HelpBox(
            "Centerline points are local to this road mesh. Select a point handle in the Scene view to adjust it.",
            MessageType.Info);
    }

    private void OnSceneGUI()
    {
        RoadSegment segment = (RoadSegment)target;
        List<RoadCenterlinePoint> points = segment.CenterlinePoints;
        if (points.Count < 2)
            return;

        Handles.color = Color.cyan;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 worldPosition = segment.GetWorldPoint(i);
            float size = HandleUtility.GetHandleSize(worldPosition) * 0.08f;
            Handles.SphereHandleCap(0, worldPosition, Quaternion.identity, size, EventType.Repaint);
            Handles.Label(worldPosition + Vector3.up * 0.5f, i.ToString());

            EditorGUI.BeginChangeCheck();
            Vector3 changedPosition = Handles.PositionHandle(worldPosition, Quaternion.identity);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(segment, "Move road centerline point");
                points[i].localPosition = segment.transform.InverseTransformPoint(changedPosition);
                EditorUtility.SetDirty(segment);
                EditorSceneManager.MarkSceneDirty(segment.gameObject.scene);
            }
        }
    }
}
