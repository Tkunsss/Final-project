using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class Level2TrafficSignPreviewTool : EditorWindow
{
    private const string ScenePath = "Assets/Scenes/PhnomPenhDriving.unity";
    private const string PreviewRootName = "_Level2_TrafficSign_PREVIEW";
    private const string PermanentRootName = "TrafficSigns_Level2";
    private const float MainSetback = 12f;
    private const float MinorSetback = 10f;
    private const float ShoulderOffset = 2f;
    private const float DuplicateDistance = 3f;

    private readonly List<PreviewMarker> markers =
        new List<PreviewMarker>();
    private readonly List<GameObject> previewObjects =
        new List<GameObject>();
    private bool approvedPreview;
    private bool previewGenerated;
    private Vector2 scrollPosition;
    private string report =
        "Press Generate Preview to calculate temporary Level 2 sign placements.";

    [MenuItem("Tools/Level 2/Traffic Sign Preview")]
    private static void Open()
    {
        GetWindow<Level2TrafficSignPreviewTool>(
            "Level 2 Sign Preview");
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += DrawSceneMarkers;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= DrawSceneMarkers;
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField(
            "Level 2 Temporary Traffic Sign Preview",
            EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Generate Preview creates temporary, unsaved Scene View objects only.",
            MessageType.Info);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Generate Preview", GUILayout.Height(28f)))
                GeneratePreview();

            if (GUILayout.Button("Clear Preview", GUILayout.Height(28f)))
                ClearPreview();
        }

        approvedPreview = EditorGUILayout.ToggleLeft(
            "I have visually approved this preview",
            approvedPreview);

        EditorGUI.BeginDisabledGroup(
            !previewGenerated || !approvedPreview);
        if (GUILayout.Button("Confirm Placement", GUILayout.Height(28f)))
            ConfirmPlacement();
        EditorGUI.EndDisabledGroup();

        EditorGUILayout.LabelField("Report", EditorStyles.boldLabel);
        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
        EditorGUILayout.TextArea(
            report,
            GUILayout.ExpandHeight(true),
            GUILayout.MinHeight(180f));
        EditorGUILayout.EndScrollView();
    }

    private void GeneratePreview()
    {
        ClearPreview(false);
        approvedPreview = false;
        previewGenerated = false;

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            report = "Open " + ScenePath + " before generating the preview.";
            Repaint();
            return;
        }

        RoadNetworkGraph graph =
            FindFirstObjectByType<RoadNetworkGraph>();
        if (graph == null || graph.NetworkId != "Level2")
        {
            graph = FindNamedLevel2Graph();
        }
        if (graph == null)
        {
            report = "Could not find the active Level2 RoadNetworkGraph.";
            Repaint();
            return;
        }

        string[] junctionIds =
        {
            "L2_START_A",
            "L2_BYPASS_MAIN_EAST",
            "L2_JUNCTION_101",
            "L2_BYPASS_NORTH2_MAIN",
            "L2_JUNCTION_102",
            "L2_LOWER_MID",
            "L2_LOWER_EAST",
            "L2_DESTINATION"
        };

        GameObject previewRoot = new GameObject(PreviewRootName);
        previewRoot.hideFlags = HideFlags.DontSaveInEditor
            | HideFlags.DontSaveInBuild;
        previewRoot.tag = "EditorOnly";

        StringBuilder output = new StringBuilder();
        output.AppendLine(
            "Level 2 temporary traffic sign preview");
        output.AppendLine(
            "SignFace local +Z is rotated toward incoming traffic.");
        output.AppendLine();

        int unverifiedCount = 0;
        int overlapCount = 0;
        int duplicateCount = 0;

        for (int junctionIndex = 0;
             junctionIndex < junctionIds.Length;
             junctionIndex++)
        {
            string junctionId = junctionIds[junctionIndex];
            RoadJunction junction =
                FindJunction(graph, junctionId);
            if (junction == null)
            {
                output.AppendLine(junctionId + ": UNVERIFIED - junction missing.");
                unverifiedCount++;
                continue;
            }

            Vector3 junctionWorld =
                graph.transform.TransformPoint(junction.localPosition);
            List<RoadApproach> approaches =
                FindApproaches(graph, junctionId, junctionWorld);

            output.AppendLine(junctionId);
            for (int approachIndex = 0;
                 approachIndex < approaches.Count;
                 approachIndex++)
            {
                RoadApproach approach =
                    approaches[approachIndex];
                string signCode =
                    approach.Road.RoadId == "L2_MAIN_CONNECTING"
                        ? "R3-05"
                        : "R3-02";
                float setback =
                    signCode == "R3-05"
                        ? MainSetback
                        : MinorSetback;
                float lateralOffset =
                    approach.Road.RoadWidth * 0.5f
                    + ShoulderOffset;

                Vector3 travel =
                    Vector3.ProjectOnPlane(
                        approach.TravelDirection,
                        Vector3.up).normalized;
                Vector3 right =
                    Vector3.Cross(travel, Vector3.up).normalized;
                Vector3 position =
                    junctionWorld
                    - travel * setback
                    + right * lateralOffset;
                position.y = GetGroundY(position, junctionWorld.y);

                Quaternion rotation =
                    Quaternion.LookRotation(
                        -travel,
                        Vector3.up);

                string duplicateName;
                bool duplicate = HasExistingDuplicate(
                    position,
                    out duplicateName);
                if (duplicate)
                {
                    duplicateCount++;
                    output.AppendLine(
                        "  " + approach.Road.RoadId
                        + ": DUPLICATE near " + duplicateName
                        + "; position=" + Format(position)
                        + "; rotation=" + Format(rotation.eulerAngles));
                    continue;
                }

                string overlapIssue =
                    CheckOverlap(
                        signCode,
                        position,
                        rotation,
                        graph,
                        approach.Road);
                if (overlapIssue != null)
                {
                    overlapCount++;
                    output.AppendLine(
                        "  " + approach.Road.RoadId
                        + ": UNVERIFIED - " + overlapIssue
                        + "; position=" + Format(position)
                        + "; rotation=" + Format(rotation.eulerAngles));
                    continue;
                }

                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/TrafficSigns/Prefabs/"
                        + signCode
                        + ".prefab");
                if (prefab == null)
                {
                    unverifiedCount++;
                    output.AppendLine(
                        "  " + approach.Road.RoadId
                        + ": UNVERIFIED - prefab missing.");
                    continue;
                }

                GameObject preview =
                    PrefabUtility.InstantiatePrefab(
                        prefab,
                        scene) as GameObject;
                if (preview == null)
                {
                    unverifiedCount++;
                    continue;
                }

                preview.name =
                    "PREVIEW_" + junctionId
                    + "_" + approach.Road.RoadId
                    + "_" + signCode;
                preview.transform.SetParent(previewRoot.transform, true);
                preview.transform.SetPositionAndRotation(
                    position,
                    rotation);
                preview.transform.localScale = Vector3.one;
                preview.hideFlags =
                    HideFlags.DontSaveInEditor
                    | HideFlags.DontSaveInBuild;

                foreach (Transform transform
                         in preview.GetComponentsInChildren<Transform>(true))
                {
                    transform.gameObject.hideFlags =
                        HideFlags.DontSaveInEditor
                        | HideFlags.DontSaveInBuild;
                }

                previewObjects.Add(preview);
                markers.Add(new PreviewMarker(
                    preview.name,
                    position,
                    "Incoming: "
                        + Format(approach.TravelDirection)
                        + "\nRight shoulder"));

                output.AppendLine(
                    "  " + approach.Road.RoadId
                    + ": " + signCode
                    + ", width=" + approach.Road.RoadWidth.ToString("F3")
                    + " m, setback=" + setback.ToString("F1")
                    + " m, lateral=" + lateralOffset.ToString("F3")
                    + " m"
                    + "\n    position=" + Format(position)
                    + "\n    rotation=" + Format(rotation.eulerAngles)
                    + "\n    incoming=" + Format(approach.TravelDirection)
                    + "; overlap=none");
            }
            output.AppendLine();
        }

        previewGenerated =
            previewObjects.Count > 0;

        output.AppendLine(
            "Generated preview objects: "
            + previewObjects.Count);
        output.AppendLine(
            "Duplicates skipped: " + duplicateCount);
        output.AppendLine(
            "Overlaps/rejections: " + overlapCount);
        output.AppendLine(
            "Unverified: " + unverifiedCount);
        output.AppendLine(
            "Confirm Placement is disabled until this preview is approved.");

        report = output.ToString();
        Debug.Log(report, previewRoot);
        SceneView.RepaintAll();
        Repaint();
    }

    private void ClearPreview()
    {
        ClearPreview(true);
    }

    private void ClearPreview(bool repaint)
    {
        markers.Clear();
        for (int i = previewObjects.Count - 1;
             i >= 0;
             i--)
        {
            if (previewObjects[i] != null)
                DestroyImmediate(previewObjects[i]);
        }
        previewObjects.Clear();

        GameObject existing =
            GameObject.Find(PreviewRootName);
        if (existing != null)
            DestroyImmediate(existing);

        approvedPreview = false;
        previewGenerated = false;
        if (repaint)
        {
            report = "Preview cleared.";
            SceneView.RepaintAll();
            Repaint();
        }
    }

    private void ConfirmPlacement()
    {
        if (!previewGenerated || !approvedPreview)
            return;

        Scene scene = SceneManager.GetActiveScene();
        GameObject permanentParent =
            GameObject.Find(PermanentRootName);
        if (permanentParent == null)
        {
            permanentParent = new GameObject(PermanentRootName);
            SceneManager.MoveGameObjectToScene(permanentParent, scene);
        }

        int confirmedCount = 0;
        for (int i = previewObjects.Count - 1;
             i >= 0;
             i--)
        {
            GameObject preview = previewObjects[i];
            if (preview == null)
                continue;

            string signCode =
                preview.name.Contains("_R3-05")
                    ? "R3-05"
                    : "R3-02";
            GameObject prefab =
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/TrafficSigns/Prefabs/"
                    + signCode
                    + ".prefab");
            if (prefab == null)
                continue;

            GameObject permanent =
                PrefabUtility.InstantiatePrefab(
                    prefab,
                    scene) as GameObject;
            if (permanent == null)
                continue;

            permanent.name =
                preview.name.Replace("PREVIEW_", "L2_");
            permanent.transform.SetParent(
                permanentParent.transform,
                true);
            permanent.transform.SetPositionAndRotation(
                preview.transform.position,
                preview.transform.rotation);
            permanent.transform.localScale = Vector3.one;
            confirmedCount++;
        }

        EditorUtility.SetDirty(scene.GetRootGameObjects()[0]);
        EditorSceneManager.MarkSceneDirty(scene);
        ClearPreview(false);

        report =
            "Confirmed " + confirmedCount
            + " preview signs. The scene is dirty; save it only after review.";
        SceneView.RepaintAll();
        Repaint();
    }

    private static RoadNetworkGraph FindNamedLevel2Graph()
    {
        RoadNetworkGraph[] graphs =
            FindObjectsByType<RoadNetworkGraph>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
        for (int i = 0; i < graphs.Length; i++)
        {
            if (graphs[i].NetworkId == "Level2")
                return graphs[i];
        }
        return null;
    }

    private static RoadJunction FindJunction(
        RoadNetworkGraph graph,
        string junctionId)
    {
        IReadOnlyList<RoadJunction> junctions =
            graph.Junctions;
        for (int i = 0; i < junctions.Count; i++)
        {
            RoadJunction junction = junctions[i];
            if (junction != null
                && junction.id == junctionId)
            {
                return junction;
            }
        }
        return null;
    }

    private static List<RoadApproach> FindApproaches(
        RoadNetworkGraph graph,
        string junctionId,
        Vector3 junctionWorld)
    {
        List<RoadApproach> result =
            new List<RoadApproach>();
        IReadOnlyList<RoadSegment> roads =
            graph.Roads;

        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            if (road == null)
                continue;

            float bestDistanceSquared =
                float.PositiveInfinity;
            Vector3 travel = Vector3.zero;
            for (int pointIndex = 0;
                 pointIndex < road.CenterlinePoints.Count;
                 pointIndex++)
            {
                RoadCenterlinePoint point =
                    road.CenterlinePoints[pointIndex];
                if (point.junctionId != junctionId)
                    continue;

                Vector3 junctionPoint =
                    road.GetWorldPoint(pointIndex);
                float distance =
                    (junctionPoint - junctionWorld).sqrMagnitude;
                if (distance >= bestDistanceSquared)
                    continue;

                bestDistanceSquared = distance;
                if (pointIndex == 0
                    && road.CenterlinePoints.Count > 1)
                {
                    travel =
                        junctionPoint
                        - road.GetWorldPoint(pointIndex + 1);
                }
                else if (pointIndex > 0)
                {
                    travel =
                        junctionPoint
                        - road.GetWorldPoint(pointIndex - 1);
                }
            }

            travel =
                Vector3.ProjectOnPlane(
                    travel,
                    Vector3.up);
            if (travel.sqrMagnitude >= 0.001f)
            {
                result.Add(new RoadApproach(
                    road,
                    travel.normalized));
            }
        }

        return result;
    }

    private static float GetGroundY(
        Vector3 position,
        float fallbackY)
    {
        Ray ray =
            new Ray(
                position + Vector3.up * 20f,
                Vector3.down);
        RaycastHit[] hits =
            Physics.RaycastAll(
                ray,
                40f,
                ~0,
                QueryTriggerInteraction.Ignore);
        float bestDistance = float.PositiveInfinity;
        float groundY = fallbackY;
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance < bestDistance)
            {
                bestDistance = hit.distance;
                groundY = hit.point.y;
            }
        }
        return groundY;
    }

    private static bool HasExistingDuplicate(
        Vector3 position,
        out string duplicateName)
    {
        duplicateName = null;
        Transform[] transforms =
            FindObjectsByType<Transform>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform current = transforms[i];
            if (current == null
                || current.gameObject.scene
                    != SceneManager.GetActiveScene())
            {
                continue;
            }
            if (current.name.StartsWith(
                    "PREVIEW_",
                    StringComparison.Ordinal))
            {
                continue;
            }
            string name = current.name;
            if (!name.Contains("TrafficSign")
                && !name.StartsWith("R3-",
                    StringComparison.Ordinal)
                && !name.StartsWith("R2-",
                    StringComparison.Ordinal)
                && !name.StartsWith("W1-",
                    StringComparison.Ordinal)
                && !name.Contains("notturn",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            float distance =
                Vector3.Distance(
                    current.position,
                    position);
            if (distance <= DuplicateDistance)
            {
                duplicateName = current.name;
                return true;
            }
        }
        return false;
    }

    private static string CheckOverlap(
        string signCode,
        Vector3 position,
        Quaternion rotation,
        RoadNetworkGraph graph,
        RoadSegment approachRoad)
    {
        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/TrafficSigns/Prefabs/"
                + signCode
                + ".prefab");
        if (prefab == null)
            return "prefab missing";

        Bounds signBounds =
            GetPrefabBounds(prefab, position, rotation);

        IReadOnlyList<RoadSegment> roads =
            graph.Roads;
        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            if (road == null)
                continue;
            MeshCollider surface = road.RoadSurface;
            if (surface == null)
                continue;
            if (surface.bounds.Intersects(signBounds))
            {
                RoadProjection projection;
                if (road.TryProject(position, out projection)
                    && projection.lateralDistance
                        <= road.RoadWidth * 0.5f + 0.25f)
                {
                    return "sign or post overlaps asphalt: "
                        + road.RoadName;
                }
            }
        }

        Collider[] nearby =
            Physics.OverlapBox(
                signBounds.center,
                signBounds.extents,
                rotation,
                ~0,
                QueryTriggerInteraction.Ignore);
        for (int i = 0; i < nearby.Length; i++)
        {
            Collider collider = nearby[i];
            if (collider == null)
                continue;

            bool isRoad =
                collider is MeshCollider
                && IsLevel2RoadCollider(
                    collider as MeshCollider,
                    roads);
            if (isRoad)
                continue;

            bool isPreview =
                collider.transform.name
                    .StartsWith(
                        "PREVIEW_",
                        StringComparison.Ordinal);
            if (isPreview)
                continue;

            bool isExistingSign =
                collider.transform.name
                    .Contains("TrafficSign")
                || collider.transform.name.StartsWith(
                    "R3-",
                    StringComparison.Ordinal)
                || collider.transform.name.StartsWith(
                    "R2-",
                    StringComparison.Ordinal)
                || collider.transform.name.StartsWith(
                    "W1-",
                    StringComparison.Ordinal);
            if (isExistingSign)
                continue;

            return "overlaps scene collider "
                + collider.name;
        }

        return null;
    }

    private static bool IsLevel2RoadCollider(
        MeshCollider collider,
        IReadOnlyList<RoadSegment> roads)
    {
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i] != null
                && roads[i].RoadSurface == collider)
            {
                return true;
            }
        }
        return false;
    }

    private static Bounds GetPrefabBounds(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation)
    {
        return new Bounds(
            position
                + Vector3.up * 2.35f,
            new Vector3(1.2f, 4.0f, 0.2f));
    }

    private static string Format(Vector3 value)
    {
        return "("
            + value.x.ToString("F3")
            + ", "
            + value.y.ToString("F3")
            + ", "
            + value.z.ToString("F3")
            + ")";
    }

    private void DrawSceneMarkers(
        SceneView sceneView)
    {
        for (int i = 0;
             i < markers.Count;
             i++)
        {
            PreviewMarker marker =
                markers[i];
            Handles.color =
                Color.cyan;
            Handles.SphereHandleCap(
                0,
                marker.Position,
                Quaternion.identity,
                1.2f,
                EventType.Repaint);
            Handles.Label(
                marker.Position
                    + Vector3.up * 3f,
                marker.Name
                    + "\n"
                    + marker.Description);
        }
    }

    private sealed class RoadApproach
    {
        public readonly RoadSegment Road;
        public readonly Vector3 TravelDirection;

        public RoadApproach(
            RoadSegment road,
            Vector3 travelDirection)
        {
            Road = road;
            TravelDirection = travelDirection;
        }
    }

    private sealed class PreviewMarker
    {
        public readonly string Name;
        public readonly Vector3 Position;
        public readonly string Description;

        public PreviewMarker(
            string name,
            Vector3 position,
            string description)
        {
            Name = name;
            Position = position;
            Description = description;
        }
    }
}
