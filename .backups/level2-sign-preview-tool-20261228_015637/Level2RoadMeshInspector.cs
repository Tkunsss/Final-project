using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public sealed class Level2RoadMeshInspector : EditorWindow
{
    private static readonly string[] RoadNames =
    {
        "L2_Main_Connecting_Road",
        "L2_East_Street",
        "L2_North_Street_2",
        "L2_North_Street_3",
        "L2_South_Street_1",
        "L2_South_Street_2",
        "L2_South_Street_3"
    };

    private const string ClosureName = "L2_Middle_Closure_Base";
    private const float ContactTolerance = 0.15f;
    private const float ElevationTolerance = 0.35f;
    private const float GridCellSize = 8f;
    private const float RoadShapeSampleRadius = 8f;
    private const int MaximumGridCellsPerElement = 256;

    private float candidateGap = 10f;
    private Vector2 resultScroll;
    private string report = "Press Inspect Roads to analyze the loaded scene.";
    private readonly List<InspectionMarker> markers = new List<InspectionMarker>();

    [MenuItem("Tools/Level 2/Road Mesh Inspector")]
    private static void OpenWindow()
    {
        GetWindow<Level2RoadMeshInspector>("Level 2 Road Mesh Inspector");
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += DrawMarkers;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= DrawMarkers;
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Level 2 Physical Road Connectivity", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Read-only Editor mesh inspection, including meshes whose isReadable property is false. " +
            "No scene objects, meshes, colliders, or import settings are changed.",
            MessageType.Info);

        candidateGap = Mathf.Max(
            0.1f,
            EditorGUILayout.FloatField("Candidate gap limit (m)", candidateGap));

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Inspect Roads", GUILayout.Height(28f)))
                InspectRoads();

            if (GUILayout.Button("Clear Inspection Markers", GUILayout.Height(28f)))
            {
                markers.Clear();
                SceneView.RepaintAll();
            }
        }

        EditorGUILayout.LabelField("Results", EditorStyles.boldLabel);
        resultScroll = EditorGUILayout.BeginScrollView(resultScroll);
        EditorGUILayout.TextArea(report, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
    }

    private void InspectRoads()
    {
        markers.Clear();
        StringBuilder output = new StringBuilder(8192);
        output.AppendLine("Level 2 road mesh inspection (Unity world space)");
        output.AppendLine(
            "Confirmed requires active non-trigger, non-convex MeshColliders whose triangle surfaces overlap " +
            "at compatible elevations or whose boundary edges meet within "
            + ContactTolerance.ToString("F2") + " m.");
        output.AppendLine(
            "Triangle data is acquired through UnityEditor.MeshUtility read-only MeshData; isReadable is informational only. " +
            "Uncertain means a projected crossing, a near-gap, visual-only geometry, or unavailable mesh data. " +
            "Local road width and undirected axis alignment are estimated from surface triangles near each candidate. " +
            "Disconnected means no connection was found within the configured candidate gap.");
        output.AppendLine();

        Transform[] sceneTransforms =
            FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Dictionary<string, List<Transform>> namedObjects = IndexSceneObjects(sceneTransforms);
        Dictionary<string, RoadInfo> roads = new Dictionary<string, RoadInfo>();

        for (int i = 0; i < RoadNames.Length; i++)
        {
            string roadName = RoadNames[i];
            List<Transform> matches;
            if (!namedObjects.TryGetValue(roadName, out matches) || matches.Count == 0)
            {
                output.AppendLine("MISSING ROAD: " + roadName);
                roads.Add(roadName, new RoadInfo(roadName));
                continue;
            }

            if (matches.Count > 1)
            {
                output.AppendLine(
                    "AMBIGUOUS ROAD: " + roadName + " has " + matches.Count
                    + " scene objects; no instance selected.");
                roads.Add(roadName, new RoadInfo(roadName));
                continue;
            }

            RoadInfo info = ReadRoad(matches[0], output);
            roads.Add(roadName, info);
        }

        output.AppendLine();
        output.AppendLine("Pairwise physical surface candidates");
        int confirmedCount = 0;
        int uncertainCount = 0;
        int disconnectedCount = 0;

        for (int firstIndex = 0; firstIndex < RoadNames.Length; firstIndex++)
        {
            RoadInfo first = roads[RoadNames[firstIndex]];
            for (int secondIndex = firstIndex + 1;
                 secondIndex < RoadNames.Length;
                 secondIndex++)
            {
                RoadInfo second = roads[RoadNames[secondIndex]];
                PairResult result = AnalyzePair(first, second, candidateGap);
                output.AppendLine(result.Description);

                if (result.Confidence == ConnectionConfidence.Confirmed)
                {
                    confirmedCount++;
                    AddMarker(result);
                }
                else if (result.Confidence == ConnectionConfidence.Uncertain)
                {
                    uncertainCount++;
                    if (result.HasCoordinate)
                        AddMarker(result);
                }
                else
                {
                    disconnectedCount++;
                }
            }
        }

        output.AppendLine();
        output.AppendLine(
            "Pair totals: confirmed " + confirmedCount
            + ", uncertain " + uncertainCount
            + ", disconnected within " + candidateGap.ToString("F1") + " m: "
            + disconnectedCount + ".");
        output.AppendLine();
        AppendClosureReport(output, namedObjects, roads);

        report = output.ToString();
        Debug.Log(report, this);
        Repaint();
        SceneView.RepaintAll();
    }

    private static Dictionary<string, List<Transform>> IndexSceneObjects(
        Transform[] transforms)
    {
        Dictionary<string, List<Transform>> result =
            new Dictionary<string, List<Transform>>(StringComparer.Ordinal);

        for (int i = 0; i < transforms.Length; i++)
        {
            Transform current = transforms[i];
            if (current == null)
                continue;

            Scene scene = current.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded || EditorUtility.IsPersistent(current))
                continue;

            List<Transform> matches;
            if (!result.TryGetValue(current.name, out matches))
            {
                matches = new List<Transform>();
                result.Add(current.name, matches);
            }
            matches.Add(current);
        }

        return result;
    }

    private static RoadInfo ReadRoad(Transform roadTransform, StringBuilder output)
    {
        RoadInfo info = new RoadInfo(roadTransform.name);
        info.GameObject = roadTransform.gameObject;
        info.MeshFilter = roadTransform.GetComponent<MeshFilter>();
        if (info.MeshFilter == null)
        {
            MeshFilter[] childFilters =
                roadTransform.GetComponentsInChildren<MeshFilter>(true);
            if (childFilters.Length == 1)
                info.MeshFilter = childFilters[0];
            else if (childFilters.Length > 1)
                info.Limitations.Add(
                    "Multiple child MeshFilters; the visual mesh is ambiguous.");
        }

        RoadSegment roadSegment = roadTransform.GetComponent<RoadSegment>();
        info.MeshCollider = roadSegment != null ? roadSegment.RoadSurface : null;
        if (info.MeshCollider == null)
            info.MeshCollider = roadTransform.GetComponent<MeshCollider>();
        if (info.MeshCollider == null)
        {
            MeshCollider[] childColliders =
                roadTransform.GetComponentsInChildren<MeshCollider>(true);
            if (childColliders.Length == 1)
                info.MeshCollider = childColliders[0];
            else if (childColliders.Length > 1)
                info.Limitations.Add(
                    "Multiple child MeshColliders; the collision mesh is ambiguous.");
        }

        Mesh visualMesh = info.MeshFilter != null
            ? info.MeshFilter.sharedMesh
            : null;
        Mesh collisionMesh = info.MeshCollider != null
            ? info.MeshCollider.sharedMesh
            : null;

        if (info.MeshFilter == null)
            info.Limitations.Add("MeshFilter not found.");
        else if (visualMesh == null)
            info.Limitations.Add("MeshFilter.sharedMesh is missing.");

        if (info.MeshCollider == null)
            info.Limitations.Add("MeshCollider not found.");
        else
        {
            if (collisionMesh == null)
                info.Limitations.Add("MeshCollider.sharedMesh is missing.");
            if (!info.MeshCollider.enabled || !info.MeshCollider.gameObject.activeInHierarchy)
                info.Limitations.Add("MeshCollider is disabled or inactive.");
            if (info.MeshCollider.isTrigger)
                info.Limitations.Add("MeshCollider is a trigger.");
            if (info.MeshCollider.convex)
                info.Limitations.Add(
                    "MeshCollider is convex; its cooked collision shape may differ from the source triangles.");
        }

        if (visualMesh != null && collisionMesh != null && visualMesh != collisionMesh)
            info.Limitations.Add(
                "MeshFilter.sharedMesh differs from MeshCollider.sharedMesh; collider geometry is analyzed.");

        Mesh selectedMesh = collisionMesh != null ? collisionMesh : visualMesh;
        Transform meshTransform = collisionMesh != null && info.MeshCollider != null
            ? info.MeshCollider.transform
            : info.MeshFilter != null
                ? info.MeshFilter.transform
                : roadTransform;

        bool colliderMatches = info.MeshCollider != null
            && collisionMesh != null
            && collisionMesh == selectedMesh
            && info.MeshCollider.enabled
            && info.MeshCollider.gameObject.activeInHierarchy
            && !info.MeshCollider.isTrigger
            && !info.MeshCollider.convex;

        info.Surface = ReadSurface(
            roadTransform.name,
            selectedMesh,
            meshTransform,
            colliderMatches,
            info.Limitations);
        if (info.Surface != null
            && !info.Surface.HasBounds
            && info.MeshCollider != null
            && info.MeshCollider.enabled
            && info.MeshCollider.gameObject.activeInHierarchy)
        {
            info.Surface.WorldBounds = info.MeshCollider.bounds;
            info.Surface.HasBounds = true;
            info.Limitations.Add(
                "World bounds come from MeshCollider.bounds only; triangle geometry is unavailable.");
        }

        output.AppendLine(
            roadTransform.name
            + ": MeshFilter=" + DescribeMesh(visualMesh)
            + "; MeshCollider=" + DescribeMesh(collisionMesh)
            + "; collider enabled=" + (info.MeshCollider != null
                && info.MeshCollider.enabled
                && info.MeshCollider.gameObject.activeInHierarchy)
            + "; collider trigger=" + (info.MeshCollider != null && info.MeshCollider.isTrigger)
            + "; collider convex=" + (info.MeshCollider != null && info.MeshCollider.convex)
            + "; world bounds=" + DescribeBounds(info.Surface));

        for (int i = 0; i < info.Limitations.Count; i++)
            output.AppendLine("  LIMITATION: " + info.Limitations[i]);

        return info;
    }

    private static string DescribeMesh(Mesh mesh)
    {
        if (mesh == null)
            return "missing";
        return mesh.name + " (vertices " + mesh.vertexCount
            + ", submeshes " + mesh.subMeshCount
            + ", isReadable property " + mesh.isReadable + ")";
    }

    private static string DescribeBounds(SurfaceData surface)
    {
        if (surface == null || !surface.HasBounds)
            return "unavailable";
        return "min " + surface.WorldBounds.min.ToString("F2")
            + ", max " + surface.WorldBounds.max.ToString("F2");
    }

    private static SurfaceData ReadSurface(
        string label,
        Mesh mesh,
        Transform meshTransform,
        bool isUsableCollider,
        List<string> limitations)
    {
        SurfaceData data = new SurfaceData(label);
        data.IsUsableCollider = isUsableCollider;
        data.Mesh = mesh;
        if (mesh == null)
        {
            data.Error = "No mesh is assigned.";
            return data;
        }

        try
        {
            using (Mesh.MeshDataArray meshDataArray =
                   MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                if (meshDataArray.Length != 1)
                {
                    data.Error = "MeshData acquisition returned an unexpected mesh count.";
                    return data;
                }

                Mesh.MeshData meshData = meshDataArray[0];
                if (!meshData.HasVertexAttribute(VertexAttribute.Position))
                {
                    data.Error = "Mesh has no position vertex attribute.";
                    return data;
                }

                if (meshData.vertexCount < 3)
                {
                    data.Error = "Mesh contains fewer than three vertices.";
                    return data;
                }

                NativeArray<Vector3> localVertices = default(NativeArray<Vector3>);
                try
                {
                    localVertices = new NativeArray<Vector3>(
                        meshData.vertexCount,
                        Allocator.Temp,
                        NativeArrayOptions.UninitializedMemory);
                    meshData.GetVertices(localVertices);

                    Vector3[] worldVertices = new Vector3[localVertices.Length];
                    for (int i = 0; i < localVertices.Length; i++)
                    {
                        worldVertices[i] = meshTransform.TransformPoint(localVertices[i]);
                        if (!data.HasBounds)
                        {
                            data.WorldBounds = new Bounds(worldVertices[i], Vector3.zero);
                            data.HasBounds = true;
                        }
                        else
                        {
                            data.WorldBounds.Encapsulate(worldVertices[i]);
                        }
                    }

                    Dictionary<ulong, int> edgeUseCounts =
                        new Dictionary<ulong, int>();
                    int triangleCount = 0;
                    int invalidTriangleCount = 0;
                    for (int subMesh = 0; subMesh < meshData.subMeshCount; subMesh++)
                    {
                        SubMeshDescriptor descriptor = meshData.GetSubMesh(subMesh);
                        if (descriptor.topology != MeshTopology.Triangles)
                        {
                            limitations.Add(
                                "Submesh " + subMesh + " uses non-triangle topology and was not analyzed.");
                            continue;
                        }

                        if (descriptor.indexCount < 0)
                        {
                            limitations.Add(
                                "Submesh " + subMesh + " has a negative index count and was not analyzed.");
                            continue;
                        }
                        if (descriptor.indexCount == 0)
                            continue;

                        NativeArray<int> indices = default(NativeArray<int>);
                        try
                        {
                            indices = new NativeArray<int>(
                                descriptor.indexCount,
                                Allocator.Temp,
                                NativeArrayOptions.UninitializedMemory);
                            meshData.GetIndices(indices, subMesh, true);

                            if (indices.Length % 3 != 0)
                            {
                                limitations.Add(
                                    "Submesh " + subMesh
                                    + " has trailing indices that do not form a complete triangle.");
                            }

                            for (int i = 0; i + 2 < indices.Length; i += 3)
                            {
                                int a = indices[i];
                                int b = indices[i + 1];
                                int c = indices[i + 2];
                                if (a < 0 || b < 0 || c < 0
                                    || a >= worldVertices.Length
                                    || b >= worldVertices.Length
                                    || c >= worldVertices.Length)
                                {
                                    invalidTriangleCount++;
                                    continue;
                                }

                                WorldTriangle triangle = new WorldTriangle(
                                    worldVertices[a],
                                    worldVertices[b],
                                    worldVertices[c]);
                                if (triangle.ProjectedArea > 0.000001f)
                                    data.Triangles.Add(triangle);

                                AddEdgeUse(edgeUseCounts, a, b);
                                AddEdgeUse(edgeUseCounts, b, c);
                                AddEdgeUse(edgeUseCounts, c, a);
                                triangleCount++;
                            }
                        }
                        finally
                        {
                            if (indices.IsCreated)
                                indices.Dispose();
                        }
                    }

                    if (invalidTriangleCount > 0)
                    {
                        limitations.Add(
                            invalidTriangleCount
                            + " triangle(s) referenced vertex indices outside the available vertex data.");
                    }

                    foreach (KeyValuePair<ulong, int> edgeUse in edgeUseCounts)
                    {
                        if (edgeUse.Value != 1)
                            continue;

                        int first = (int)(edgeUse.Key >> 32);
                        int second = (int)(edgeUse.Key & 0xffffffff);
                        data.BoundaryEdges.Add(
                            new WorldEdge(worldVertices[first], worldVertices[second]));
                    }

                    data.HasReadableTriangles =
                        triangleCount > 0 && data.Triangles.Count > 0;
                    if (!data.HasReadableTriangles)
                        data.Error = "No usable projected triangles were found.";
                }
                finally
                {
                    if (localVertices.IsCreated)
                        localVertices.Dispose();
                }
            }
        }
        catch (UnityException exception)
        {
            ClearPartialSurfaceData(data);
            data.Error = "Unity could not acquire or read MeshData: " + exception.Message;
        }
        catch (ArgumentException exception)
        {
            ClearPartialSurfaceData(data);
            data.Error = "Mesh triangle data is invalid: " + exception.Message;
        }
        catch (IndexOutOfRangeException exception)
        {
            ClearPartialSurfaceData(data);
            data.Error = "MeshData contains out-of-range data: " + exception.Message;
        }
        catch (InvalidOperationException exception)
        {
            ClearPartialSurfaceData(data);
            data.Error = "MeshData is unsupported or unavailable: " + exception.Message;
        }
        catch (NotSupportedException exception)
        {
            ClearPartialSurfaceData(data);
            data.Error = "MeshData format is unsupported: " + exception.Message;
        }

        return data;
    }

    private static void ClearPartialSurfaceData(SurfaceData data)
    {
        data.Triangles.Clear();
        data.BoundaryEdges.Clear();
        data.HasReadableTriangles = false;
        data.HasBounds = false;
        data.Error = null;
    }

    private static void AddEdgeUse(
        Dictionary<ulong, int> edgeUseCounts,
        int first,
        int second)
    {
        uint low = (uint)Mathf.Min(first, second);
        uint high = (uint)Mathf.Max(first, second);
        ulong key = ((ulong)low << 32) | high;
        int count;
        edgeUseCounts.TryGetValue(key, out count);
        edgeUseCounts[key] = count + 1;
    }

    private PairResult AnalyzePair(RoadInfo first, RoadInfo second, float gapLimit)
    {
        if (first == null || second == null
            || first.Surface == null || second.Surface == null
            || !first.Surface.HasReadableTriangles
            || !second.Surface.HasReadableTriangles)
        {
            return CreateUnavailableResult(first, second, gapLimit);
        }

        SurfaceData a = first.Surface;
        SurfaceData b = second.Surface;
        PairResult result = new PairResult(first.Name, second.Name);
        bool foundProjectedOverlap = FindProjectedOverlap(
            a,
            b,
            result,
            ElevationTolerance);

        if (foundProjectedOverlap)
        {
            PopulateRoadShapeComparison(result, a, b);
            if (result.MaximumElevationDifference <= ElevationTolerance
                && a.IsUsableCollider
                && b.IsUsableCollider)
            {
                result.Confidence = ConnectionConfidence.Confirmed;
                result.Description = FormatPairResult(
                    result,
                    "CONFIRMED",
                    "triangle surface overlap");
            }
            else
            {
                result.Confidence = ConnectionConfidence.Uncertain;
                string reason = !a.IsUsableCollider || !b.IsUsableCollider
                    ? "projected triangle overlap, but one source is not an active non-convex collider"
                    : "triangles overlap in XZ but elevation differs";
                result.Description = FormatPairResult(result, "UNCERTAIN", reason);
            }
            return result;
        }

        EdgeCandidate edgeCandidate;
        if (TryFindBoundaryCandidate(a, b, gapLimit, out edgeCandidate))
        {
            result.HasCoordinate = true;
            result.Coordinate = edgeCandidate.Position;
            result.XzDistance = edgeCandidate.XzDistance;
            result.ElevationDifference = edgeCandidate.ElevationDifference;
            result.MaximumElevationDifference = edgeCandidate.ElevationDifference;
            PopulateRoadShapeComparison(result, a, b);

            if (edgeCandidate.XzDistance <= ContactTolerance
                && edgeCandidate.ElevationDifference <= ElevationTolerance
                && a.IsUsableCollider
                && b.IsUsableCollider)
            {
                result.Confidence = ConnectionConfidence.Confirmed;
                result.Description = FormatPairResult(
                    result,
                    "CONFIRMED",
                    "boundary edges meet");
            }
            else
            {
                result.Confidence = ConnectionConfidence.Uncertain;
                result.Description = FormatPairResult(
                    result,
                    "UNCERTAIN",
                    "boundary-edge gap or elevation mismatch");
            }
            return result;
        }

        result.Confidence = ConnectionConfidence.Disconnected;
        result.Description = first.Name + " <-> " + second.Name
            + ": DISCONNECTED within " + gapLimit.ToString("F2")
            + " m; no projected triangle overlap or boundary-edge candidate was found."
            + " Bounds XZ lower-bound separation="
            + GetBoundsGapXZ(a.WorldBounds, b.WorldBounds).ToString("F2") + " m.";
        return result;
    }

    private PairResult CreateUnavailableResult(
        RoadInfo first,
        RoadInfo second,
        float gapLimit)
    {
        string firstName = first != null ? first.Name : "unknown";
        string secondName = second != null ? second.Name : "unknown";
        PairResult result = new PairResult(firstName, secondName);
        result.Confidence = ConnectionConfidence.Uncertain;

        string firstIssue = GetSurfaceIssue(first);
        string secondIssue = GetSurfaceIssue(second);
        float boundsGap = first != null && second != null
            && first.Surface != null && second.Surface != null
            && first.Surface.HasBounds && second.Surface.HasBounds
                ? GetBoundsGapXZ(first.Surface.WorldBounds, second.Surface.WorldBounds)
                : float.PositiveInfinity;

        result.Description = firstName + " <-> " + secondName
            + ": UNCERTAIN; triangle analysis unavailable ("
            + firstIssue + "; " + secondIssue + ")."
            + (float.IsPositiveInfinity(boundsGap)
                ? string.Empty
                : " Bounds XZ lower-bound separation="
                    + boundsGap.ToString("F2") + " m; candidate limit="
                    + gapLimit.ToString("F2") + " m.");
        return result;
    }

    private static string GetSurfaceIssue(RoadInfo road)
    {
        if (road == null || road.Surface == null)
            return "surface missing";
        if (road.Surface.Mesh == null)
            return "mesh missing";
        if (!road.Surface.HasReadableTriangles)
            return road.Surface.Error ?? "no usable triangles";
        return "collider unsuitable";
    }

    private bool FindProjectedOverlap(
        SurfaceData first,
        SurfaceData second,
        PairResult result,
        float elevationLimit)
    {
        SpatialGrid grid = new SpatialGrid(GridCellSize);
        for (int i = 0; i < second.Triangles.Count; i++)
            grid.Add(i, second.Triangles[i].Bounds);

        HashSet<int> candidates = new HashSet<int>();
        bool found = false;
        float bestElevation = float.PositiveInfinity;
        float bestMaximumElevation = float.PositiveInfinity;

        for (int firstIndex = 0; firstIndex < first.Triangles.Count; firstIndex++)
        {
            WorldTriangle firstTriangle = first.Triangles[firstIndex];
            candidates.Clear();
            grid.Query(firstTriangle.Bounds, candidates);

            foreach (int secondIndex in candidates)
            {
                WorldTriangle secondTriangle = second.Triangles[secondIndex];
                if (!firstTriangle.Bounds.Overlaps(secondTriangle.Bounds))
                    continue;

                List<Vector2> overlap;
                float area;
                if (!TryClipTriangle(firstTriangle, secondTriangle, out overlap, out area)
                    || area <= 0.01f)
                {
                    continue;
                }

                Vector2 sample = AveragePoint(overlap);
                float firstHeight;
                float secondHeight;
                if (!TryGetHeight(firstTriangle, sample, out firstHeight)
                    || !TryGetHeight(secondTriangle, sample, out secondHeight))
                {
                    continue;
                }

                float elevationDifference = Mathf.Abs(firstHeight - secondHeight);
                if (elevationDifference > bestElevation)
                    continue;

                float maximumDifference = elevationDifference;
                for (int pointIndex = 0; pointIndex < overlap.Count; pointIndex++)
                {
                    float h1;
                    float h2;
                    if (TryGetHeight(firstTriangle, overlap[pointIndex], out h1)
                        && TryGetHeight(secondTriangle, overlap[pointIndex], out h2))
                    {
                        maximumDifference = Mathf.Max(
                            maximumDifference,
                            Mathf.Abs(h1 - h2));
                    }
                }

                if (!found || elevationDifference < bestElevation
                    || (Mathf.Approximately(elevationDifference, bestElevation)
                        && area > result.OverlapArea))
                {
                    found = true;
                    bestElevation = elevationDifference;
                    bestMaximumElevation = maximumDifference;
                    result.Coordinate = new Vector3(
                        sample.x,
                        (firstHeight + secondHeight) * 0.5f,
                        sample.y);
                    result.HasCoordinate = true;
                    result.XzDistance = 0f;
                    result.ElevationDifference = elevationDifference;
                    result.OverlapArea = area;
                }
            }
        }

        if (found)
        {
            result.MaximumElevationDifference = bestMaximumElevation;
            return true;
        }

        return false;
    }

    private bool TryFindBoundaryCandidate(
        SurfaceData first,
        SurfaceData second,
        float gapLimit,
        out EdgeCandidate best)
    {
        best = default(EdgeCandidate);
        best.TotalDistance = float.PositiveInfinity;
        if (first.BoundaryEdges.Count == 0 || second.BoundaryEdges.Count == 0)
            return false;

        SpatialGrid grid = new SpatialGrid(GridCellSize);
        for (int i = 0; i < second.BoundaryEdges.Count; i++)
            grid.Add(i, second.BoundaryEdges[i].Bounds);

        HashSet<int> candidates = new HashSet<int>();
        bool found = false;
        for (int firstIndex = 0; firstIndex < first.BoundaryEdges.Count; firstIndex++)
        {
            WorldEdge firstEdge = first.BoundaryEdges[firstIndex];
            candidates.Clear();
            grid.Query(firstEdge.Bounds.Expanded(gapLimit), candidates);

            foreach (int secondIndex in candidates)
            {
                WorldEdge secondEdge = second.BoundaryEdges[secondIndex];
                Vector3 pointA;
                Vector3 pointB;
                float firstT;
                float secondT;
                float xzDistance = ClosestSegmentPointsXZ(
                    firstEdge.A,
                    firstEdge.B,
                    secondEdge.A,
                    secondEdge.B,
                    out pointA,
                    out pointB,
                    out firstT,
                    out secondT);

                if (xzDistance > gapLimit)
                    continue;

                float yA = Mathf.Lerp(firstEdge.A.y, firstEdge.B.y, firstT);
                float yB = Mathf.Lerp(secondEdge.A.y, secondEdge.B.y, secondT);
                float elevationDifference = Mathf.Abs(yA - yB);
                float totalDistance = Mathf.Sqrt(
                    xzDistance * xzDistance
                    + elevationDifference * elevationDifference);
                if (totalDistance >= best.TotalDistance)
                    continue;

                found = true;
                best.XzDistance = xzDistance;
                best.ElevationDifference = elevationDifference;
                best.TotalDistance = totalDistance;
                best.Position = new Vector3(
                    (pointA.x + pointB.x) * 0.5f,
                    (yA + yB) * 0.5f,
                    (pointA.z + pointB.z) * 0.5f);
            }
        }

        return found;
    }

    private static string FormatPairResult(
        PairResult result,
        string confidence,
        string reason)
    {
        return result.FirstName + " <-> " + result.SecondName
            + ": " + confidence + " (" + reason + ")"
            + "; world contact/candidate=" + result.Coordinate.ToString("F2")
            + "; XZ distance=" + result.XzDistance.ToString("F3") + " m"
            + "; elevation difference=" + result.ElevationDifference.ToString("F3") + " m"
            + (result.OverlapArea > 0f
                ? "; projected overlap area=" + result.OverlapArea.ToString("F2") + " m2"
                : string.Empty)
            + "; estimated local widths="
            + (result.FirstShape.HasWidth
                ? result.FirstShape.Width.ToString("F2") + " m"
                : "unavailable")
            + " / "
            + (result.SecondShape.HasWidth
                ? result.SecondShape.Width.ToString("F2") + " m"
                : "unavailable")
            + "; local axis alignment="
            + (result.HasAlignment
                ? result.AlignmentAngle.ToString("F1") + " deg"
                : "unavailable")
            + "; maximum sampled elevation difference="
            + result.MaximumElevationDifference.ToString("F3") + " m.";
    }

    private static void PopulateRoadShapeComparison(
        PairResult result,
        SurfaceData first,
        SurfaceData second)
    {
        result.FirstShape = EstimateRoadShape(first, result.Coordinate);
        result.SecondShape = EstimateRoadShape(second, result.Coordinate);
        if (!result.FirstShape.HasDirection || !result.SecondShape.HasDirection)
            return;

        float angle = Vector2.Angle(
            result.FirstShape.Direction,
            result.SecondShape.Direction);
        result.AlignmentAngle = Mathf.Min(angle, 180f - angle);
        result.HasAlignment = true;
    }

    private static RoadShapeEstimate EstimateRoadShape(
        SurfaceData surface,
        Vector3 candidate)
    {
        RoadShapeEstimate estimate = new RoadShapeEstimate();
        Vector2 center = new Vector2(candidate.x, candidate.z);
        float sampleRadiusSquared = RoadShapeSampleRadius * RoadShapeSampleRadius;
        double sumX = 0d;
        double sumZ = 0d;
        double sumXX = 0d;
        double sumZZ = 0d;
        double sumXZ = 0d;
        int sampleCount = 0;

        for (int i = 0; i < surface.Triangles.Count; i++)
        {
            WorldTriangle triangle = surface.Triangles[i];
            AccumulateShapeSample(
                new Vector2(triangle.A.x, triangle.A.z),
                center,
                sampleRadiusSquared,
                ref sampleCount,
                ref sumX,
                ref sumZ,
                ref sumXX,
                ref sumZZ,
                ref sumXZ);
            AccumulateShapeSample(
                new Vector2(triangle.B.x, triangle.B.z),
                center,
                sampleRadiusSquared,
                ref sampleCount,
                ref sumX,
                ref sumZ,
                ref sumXX,
                ref sumZZ,
                ref sumXZ);
            AccumulateShapeSample(
                new Vector2(triangle.C.x, triangle.C.z),
                center,
                sampleRadiusSquared,
                ref sampleCount,
                ref sumX,
                ref sumZ,
                ref sumXX,
                ref sumZZ,
                ref sumXZ);
        }

        if (sampleCount < 6)
            return estimate;

        double meanX = sumX / sampleCount;
        double meanZ = sumZ / sampleCount;
        double covarianceXX = sumXX / sampleCount - meanX * meanX;
        double covarianceZZ = sumZZ / sampleCount - meanZ * meanZ;
        double covarianceXZ = sumXZ / sampleCount - meanX * meanZ;
        double discriminant = Math.Sqrt(
            (covarianceXX - covarianceZZ) * (covarianceXX - covarianceZZ)
            + 4d * covarianceXZ * covarianceXZ);
        double majorVariance = Math.Max(
            0d,
            (covarianceXX + covarianceZZ + discriminant) * 0.5d);
        double minorVariance = Math.Max(
            0d,
            (covarianceXX + covarianceZZ - discriminant) * 0.5d);

        if (majorVariance <= 0.0001d)
            return estimate;

        Vector2 direction;
        if (Math.Abs(covarianceXZ) > 0.000001d)
        {
            direction = new Vector2(
                (float)(majorVariance - covarianceZZ),
                (float)covarianceXZ).normalized;
        }
        else
        {
            direction = covarianceXX >= covarianceZZ
                ? Vector2.right
                : Vector2.up;
        }

        estimate.Direction = direction;
        estimate.HasDirection = true;
        estimate.Width = (float)Math.Sqrt(minorVariance * 12d);
        estimate.HasWidth = minorVariance > 0.0001d;
        return estimate;
    }

    private static void AccumulateShapeSample(
        Vector2 point,
        Vector2 center,
        float sampleRadiusSquared,
        ref int sampleCount,
        ref double sumX,
        ref double sumZ,
        ref double sumXX,
        ref double sumZZ,
        ref double sumXZ)
    {
        if ((point - center).sqrMagnitude > sampleRadiusSquared)
            return;

        double x = point.x;
        double z = point.y;
        sumX += x;
        sumZ += z;
        sumXX += x * x;
        sumZZ += z * z;
        sumXZ += x * z;
        sampleCount++;
    }

    private void AddMarker(PairResult result)
    {
        if (!result.HasCoordinate)
            return;

        markers.Add(new InspectionMarker
        {
            Position = result.Coordinate,
            Label = result.FirstName + " / " + result.SecondName
                + " [" + result.Confidence.ToString().ToUpperInvariant() + "]",
            Confidence = result.Confidence
        });
    }

    private void DrawMarkers(SceneView sceneView)
    {
        for (int i = 0; i < markers.Count; i++)
        {
            InspectionMarker marker = markers[i];
            Handles.color = marker.Confidence == ConnectionConfidence.Confirmed
                ? Color.green
                : new Color(1f, 0.65f, 0.05f, 1f);

            float size = HandleUtility.GetHandleSize(marker.Position) * 0.12f;
            Handles.SphereHandleCap(
                0,
                marker.Position,
                Quaternion.identity,
                size,
                EventType.Repaint);
            Handles.Label(
                marker.Position + Vector3.up * Mathf.Max(0.5f, size * 1.5f),
                marker.Label);
        }
    }

    private void AppendClosureReport(
        StringBuilder output,
        Dictionary<string, List<Transform>> namedObjects,
        Dictionary<string, RoadInfo> roads)
    {
        output.AppendLine("Existing closure check");
        List<Transform> matches;
        if (!namedObjects.TryGetValue(ClosureName, out matches) || matches.Count == 0)
        {
            output.AppendLine(
                ClosureName + " was not found in loaded scenes; physical blocking is unverified.");
            return;
        }

        if (matches.Count != 1)
        {
            output.AppendLine(
                ClosureName + " has " + matches.Count
                + " scene matches; closure analysis is ambiguous.");
            return;
        }

        Transform closure = matches[0];
        Collider[] colliders = closure.GetComponentsInChildren<Collider>(true);
        output.AppendLine(
            ClosureName + " world position=" + closure.position.ToString("F2")
            + "; colliders in this object hierarchy=" + colliders.Length + ".");

        RoadInfo mainRoad = roads["L2_Main_Connecting_Road"];
        bool hasAabbOverlap = false;
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            bool active = collider != null
                && collider.enabled
                && collider.gameObject.activeInHierarchy;
            output.AppendLine(
                "  " + (collider != null ? collider.GetType().Name : "Missing collider")
                + " on " + (collider != null ? collider.name : ClosureName)
                + "; active=" + active
                + "; bounds=" + (collider != null
                    ? "min " + collider.bounds.min.ToString("F2")
                        + ", max " + collider.bounds.max.ToString("F2")
                    : "unavailable"));

            if (active && mainRoad != null && mainRoad.MeshCollider != null
                && collider.bounds.Intersects(mainRoad.MeshCollider.bounds))
            {
                hasAabbOverlap = true;
            }
        }

        output.AppendLine(
            hasAabbOverlap
                ? "  Closure/main-road collider AABBs overlap. This is broad-phase evidence only; it does not prove the closure spans the full drivable width."
                : "  No active closure collider AABB overlaps the main-road collider AABB. Other nearby barrier objects are not included in this exact-name check.");
        output.AppendLine(
            "  Full closure blocking is not confirmed by bounds alone. A readable closure mesh and a full-width intersection test are required.");
    }

    private static float GetBoundsGapXZ(Bounds first, Bounds second)
    {
        float dx = Mathf.Max(
            0f,
            Mathf.Max(first.min.x - second.max.x, second.min.x - first.max.x));
        float dz = Mathf.Max(
            0f,
            Mathf.Max(first.min.z - second.max.z, second.min.z - first.max.z));
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static bool TryClipTriangle(
        WorldTriangle subject,
        WorldTriangle clip,
        out List<Vector2> result,
        out float area)
    {
        result = new List<Vector2>
        {
            subject.Axz,
            subject.Bxz,
            subject.Cxz
        };
        area = 0f;

        Vector2[] clipPoints = { clip.Axz, clip.Bxz, clip.Cxz };
        float orientation = Cross(
            clipPoints[1] - clipPoints[0],
            clipPoints[2] - clipPoints[0]);
        if (Mathf.Abs(orientation) <= 0.000001f)
            return false;
        float sign = orientation > 0f ? 1f : -1f;

        for (int edgeIndex = 0; edgeIndex < 3; edgeIndex++)
        {
            Vector2 edgeStart = clipPoints[edgeIndex];
            Vector2 edgeEnd = clipPoints[(edgeIndex + 1) % 3];
            List<Vector2> input = result;
            result = new List<Vector2>();
            if (input.Count == 0)
                return false;

            Vector2 previous = input[input.Count - 1];
            bool previousInside =
                sign * Cross(edgeEnd - edgeStart, previous - edgeStart) >= -0.0001f;
            for (int i = 0; i < input.Count; i++)
            {
                Vector2 current = input[i];
                bool currentInside =
                    sign * Cross(edgeEnd - edgeStart, current - edgeStart) >= -0.0001f;

                if (currentInside != previousInside)
                {
                    Vector2 intersection;
                    if (TryLineIntersection(
                        previous,
                        current,
                        edgeStart,
                        edgeEnd,
                        out intersection))
                    {
                        result.Add(intersection);
                    }
                }

                if (currentInside)
                    result.Add(current);

                previous = current;
                previousInside = currentInside;
            }
        }

        area = PolygonArea(result);
        return result.Count >= 3 && area > 0f;
    }

    private static bool TryLineIntersection(
        Vector2 lineStart,
        Vector2 lineEnd,
        Vector2 clipStart,
        Vector2 clipEnd,
        out Vector2 intersection)
    {
        Vector2 lineDirection = lineEnd - lineStart;
        Vector2 clipDirection = clipEnd - clipStart;
        float denominator = Cross(lineDirection, clipDirection);
        if (Mathf.Abs(denominator) <= 0.000001f)
        {
            intersection = lineEnd;
            return false;
        }

        float t = Cross(clipStart - lineStart, clipDirection) / denominator;
        intersection = lineStart + lineDirection * t;
        return true;
    }

    private static float PolygonArea(List<Vector2> polygon)
    {
        if (polygon == null || polygon.Count < 3)
            return 0f;

        float twiceArea = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 first = polygon[i];
            Vector2 second = polygon[(i + 1) % polygon.Count];
            twiceArea += first.x * second.y - second.x * first.y;
        }
        return Mathf.Abs(twiceArea) * 0.5f;
    }

    private static Vector2 AveragePoint(List<Vector2> points)
    {
        Vector2 average = Vector2.zero;
        for (int i = 0; i < points.Count; i++)
            average += points[i];
        return average / points.Count;
    }

    private static bool TryGetHeight(
        WorldTriangle triangle,
        Vector2 point,
        out float height)
    {
        Vector2 a = triangle.Axz;
        Vector2 b = triangle.Bxz;
        Vector2 c = triangle.Cxz;
        float denominator = Cross(b - a, c - a);
        if (Mathf.Abs(denominator) <= 0.000001f)
        {
            height = 0f;
            return false;
        }

        float weightB = Cross(point - a, c - a) / denominator;
        float weightC = Cross(b - a, point - a) / denominator;
        float weightA = 1f - weightB - weightC;
        height = weightA * triangle.A.y
            + weightB * triangle.B.y
            + weightC * triangle.C.y;
        return true;
    }

    private static float ClosestSegmentPointsXZ(
        Vector3 firstStart,
        Vector3 firstEnd,
        Vector3 secondStart,
        Vector3 secondEnd,
        out Vector3 firstPoint,
        out Vector3 secondPoint,
        out float firstT,
        out float secondT)
    {
        Vector2 p1 = new Vector2(firstStart.x, firstStart.z);
        Vector2 q1 = new Vector2(firstEnd.x, firstEnd.z);
        Vector2 p2 = new Vector2(secondStart.x, secondStart.z);
        Vector2 q2 = new Vector2(secondEnd.x, secondEnd.z);
        Vector2 d1 = q1 - p1;
        Vector2 d2 = q2 - p2;
        Vector2 r = p1 - p2;
        float a = Vector2.Dot(d1, d1);
        float e = Vector2.Dot(d2, d2);
        float f = Vector2.Dot(d2, r);

        if (a <= Mathf.Epsilon && e <= Mathf.Epsilon)
        {
            firstT = 0f;
            secondT = 0f;
        }
        else if (a <= Mathf.Epsilon)
        {
            firstT = 0f;
            secondT = Mathf.Clamp01(f / e);
        }
        else
        {
            float c = Vector2.Dot(d1, r);
            if (e <= Mathf.Epsilon)
            {
                secondT = 0f;
                firstT = Mathf.Clamp01(-c / a);
            }
            else
            {
                float b = Vector2.Dot(d1, d2);
                float denominator = a * e - b * b;
                firstT = denominator > Mathf.Epsilon
                    ? Mathf.Clamp01((b * f - c * e) / denominator)
                    : 0f;
                secondT = (b * firstT + f) / e;

                if (secondT < 0f)
                {
                    secondT = 0f;
                    firstT = Mathf.Clamp01(-c / a);
                }
                else if (secondT > 1f)
                {
                    secondT = 1f;
                    firstT = Mathf.Clamp01((b - c) / a);
                }
            }
        }

        Vector2 closestFirst = p1 + d1 * firstT;
        Vector2 closestSecond = p2 + d2 * secondT;
        firstPoint = new Vector3(closestFirst.x, 0f, closestFirst.y);
        secondPoint = new Vector3(closestSecond.x, 0f, closestSecond.y);
        return Vector2.Distance(closestFirst, closestSecond);
    }

    private static float Cross(Vector2 first, Vector2 second)
    {
        return first.x * second.y - first.y * second.x;
    }

    private enum ConnectionConfidence
    {
        Confirmed,
        Uncertain,
        Disconnected
    }

    private sealed class RoadInfo
    {
        public readonly string Name;
        public GameObject GameObject;
        public MeshFilter MeshFilter;
        public MeshCollider MeshCollider;
        public SurfaceData Surface;
        public readonly List<string> Limitations = new List<string>();

        public RoadInfo(string name)
        {
            Name = name;
        }
    }

    private sealed class SurfaceData
    {
        public readonly string Name;
        public Mesh Mesh;
        public bool HasReadableTriangles;
        public bool IsUsableCollider;
        public bool HasBounds;
        public Bounds WorldBounds;
        public string Error;
        public readonly List<WorldTriangle> Triangles = new List<WorldTriangle>();
        public readonly List<WorldEdge> BoundaryEdges = new List<WorldEdge>();

        public SurfaceData(string name)
        {
            Name = name;
        }
    }

    private sealed class PairResult
    {
        public readonly string FirstName;
        public readonly string SecondName;
        public ConnectionConfidence Confidence;
        public bool HasCoordinate;
        public Vector3 Coordinate;
        public float XzDistance;
        public float ElevationDifference;
        public float MaximumElevationDifference;
        public float OverlapArea;
        public RoadShapeEstimate FirstShape;
        public RoadShapeEstimate SecondShape;
        public bool HasAlignment;
        public float AlignmentAngle;
        public string Description;

        public PairResult(string firstName, string secondName)
        {
            FirstName = firstName;
            SecondName = secondName;
        }
    }

    private struct RoadShapeEstimate
    {
        public bool HasWidth;
        public float Width;
        public bool HasDirection;
        public Vector2 Direction;
    }

    private struct InspectionMarker
    {
        public Vector3 Position;
        public string Label;
        public ConnectionConfidence Confidence;
    }

    private struct EdgeCandidate
    {
        public Vector3 Position;
        public float XzDistance;
        public float ElevationDifference;
        public float TotalDistance;
    }

    private struct WorldTriangle
    {
        public Vector3 A;
        public Vector3 B;
        public Vector3 C;
        public Vector2 Axz;
        public Vector2 Bxz;
        public Vector2 Cxz;
        public XzBounds Bounds;
        public float ProjectedArea;

        public WorldTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            A = a;
            B = b;
            C = c;
            Axz = new Vector2(a.x, a.z);
            Bxz = new Vector2(b.x, b.z);
            Cxz = new Vector2(c.x, c.z);
            Bounds = new XzBounds(Axz, Bxz, Cxz);
            ProjectedArea = Mathf.Abs(Cross(Bxz - Axz, Cxz - Axz)) * 0.5f;
        }
    }

    private struct WorldEdge
    {
        public Vector3 A;
        public Vector3 B;
        public XzBounds Bounds;

        public WorldEdge(Vector3 a, Vector3 b)
        {
            A = a;
            B = b;
            Bounds = new XzBounds(
                new Vector2(a.x, a.z),
                new Vector2(b.x, b.z));
        }
    }

    private struct XzBounds
    {
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;

        public XzBounds(Vector2 a, Vector2 b)
        {
            MinX = Mathf.Min(a.x, b.x);
            MaxX = Mathf.Max(a.x, b.x);
            MinZ = Mathf.Min(a.y, b.y);
            MaxZ = Mathf.Max(a.y, b.y);
        }

        public XzBounds(Vector2 a, Vector2 b, Vector2 c)
        {
            MinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
            MaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            MinZ = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            MaxZ = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
        }

        public bool Overlaps(XzBounds other)
        {
            return MinX <= other.MaxX && MaxX >= other.MinX
                && MinZ <= other.MaxZ && MaxZ >= other.MinZ;
        }

        public XzBounds Expanded(float amount)
        {
            return new XzBounds(
                new Vector2(MinX - amount, MinZ - amount),
                new Vector2(MaxX + amount, MaxZ + amount));
        }
    }

    private struct CellKey : IEquatable<CellKey>
    {
        public int X;
        public int Z;

        public CellKey(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(CellKey other)
        {
            return X == other.X && Z == other.Z;
        }

        public override bool Equals(object obj)
        {
            return obj is CellKey && Equals((CellKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (X * 397) ^ Z;
            }
        }
    }

    private sealed class SpatialGrid
    {
        private readonly float cellSize;
        private readonly Dictionary<CellKey, List<int>> cells =
            new Dictionary<CellKey, List<int>>();
        private readonly List<int> overflow = new List<int>();
        private readonly List<int> allIndices = new List<int>();

        public SpatialGrid(float cellSize)
        {
            this.cellSize = Mathf.Max(0.1f, cellSize);
        }

        public void Add(int index, XzBounds bounds)
        {
            allIndices.Add(index);
            int minX;
            int maxX;
            int minZ;
            int maxZ;
            GetCellRange(bounds, out minX, out maxX, out minZ, out maxZ);
            long cellCount = (long)(maxX - minX + 1) * (maxZ - minZ + 1);
            if (cellCount > MaximumGridCellsPerElement)
            {
                overflow.Add(index);
                return;
            }

            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    CellKey key = new CellKey(x, z);
                    List<int> bucket;
                    if (!cells.TryGetValue(key, out bucket))
                    {
                        bucket = new List<int>();
                        cells.Add(key, bucket);
                    }
                    bucket.Add(index);
                }
            }
        }

        public void Query(XzBounds bounds, HashSet<int> result)
        {
            for (int i = 0; i < overflow.Count; i++)
                result.Add(overflow[i]);

            int minX;
            int maxX;
            int minZ;
            int maxZ;
            GetCellRange(bounds, out minX, out maxX, out minZ, out maxZ);
            long cellCount = (long)(maxX - minX + 1) * (maxZ - minZ + 1);
            if (cellCount > MaximumGridCellsPerElement * 2L)
            {
                for (int i = 0; i < allIndices.Count; i++)
                    result.Add(allIndices[i]);
                return;
            }

            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    List<int> bucket;
                    if (!cells.TryGetValue(new CellKey(x, z), out bucket))
                        continue;
                    for (int i = 0; i < bucket.Count; i++)
                        result.Add(bucket[i]);
                }
            }
        }

        private void GetCellRange(
            XzBounds bounds,
            out int minX,
            out int maxX,
            out int minZ,
            out int maxZ)
        {
            minX = Mathf.FloorToInt(bounds.MinX / cellSize);
            maxX = Mathf.FloorToInt(bounds.MaxX / cellSize);
            minZ = Mathf.FloorToInt(bounds.MinZ / cellSize);
            maxZ = Mathf.FloorToInt(bounds.MaxZ / cellSize);
        }
    }
}
