using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class Level1TrafficSignPlacementUtility
{

    private const string ScenePath = "Assets/Scenes/PhnomPenhDriving.unity";
    private const string ParentName = "TrafficSigns_Level1";
    private const string SessionRunKey = "Level1TrafficSignPlacementUtility.Completed";
    private const float ProposedY = 0.13f;
    private const float GroundBoundsHeightLimit = 0.5f;

    private static readonly Placement[] Placements =
    {
        new Placement("R3-05", "R3-05_Level1_MainRoad", 5f, -11.5f, 90f),
        new Placement("W1-34", "W1-34_Level1_Crossing_Eastbound_1", 140f, -11.5f, 90f),
        new Placement("W1-34", "W1-34_Level1_Crossing_Westbound_1", 190f, 11.5f, 270f),
        new Placement("W1-34", "W1-34_Level1_Crossing_Eastbound_2", 310f, -11.5f, 90f),
        new Placement("W1-34", "W1-34_Level1_Crossing_Westbound_2", 360f, 11.5f, 270f),
        new Placement("W1-42", "W1-42_Level1_Lights_Eastbound_1", 130f, -11.5f, 90f),
        new Placement("W1-42", "W1-42_Level1_Lights_Westbound_1", 200f, 11.5f, 270f),
        new Placement("W1-42", "W1-42_Level1_Lights_Eastbound_2", 300f, -11.5f, 90f),
        new Placement("W1-42", "W1-42_Level1_Lights_Westbound_2", 370f, 11.5f, 270f)
    };

    static Level1TrafficSignPlacementUtility()
    {
        EditorApplication.delayCall += PlaceOnceForCurrentScene;
    }

    [MenuItem("Tools/Traffic Signs/Place Level 1 Signs")]
    private static void PlaceLevel1Signs()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("Open " + ScenePath + " before placing Level 1 traffic signs.");
            return;
        }

        if (GameObject.Find(ParentName) != null)
        {
            Debug.LogError("A " + ParentName + " object already exists. No signs were placed.");
            return;
        }

        List<Renderer> sceneRenderers = GetSceneRenderers(scene);
        List<ValidatedPlacement> validated = new List<ValidatedPlacement>();
        List<string> skipped = new List<string>();

        for (int i = 0; i < Placements.Length; i++)
        {
            Placement placement = Placements[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/TrafficSigns/Prefabs/" + placement.SignCode + ".prefab");

            if (prefab == null)
            {
                skipped.Add(placement.Name + ": prefab is missing.");
                continue;
            }

            TrafficSignData data = prefab.GetComponent<TrafficSignData>();
            string prefabIssue = ValidatePrefab(prefab, placement.SignCode, data);
            if (prefabIssue != null)
            {
                skipped.Add(placement.Name + ": " + prefabIssue);
                continue;
            }

            float groundY;
            Renderer groundRenderer;
            if (!TryFindGround(sceneRenderers, placement.X, placement.Z, out groundY, out groundRenderer))
            {
                skipped.Add(placement.Name + ": no supporting ground surface was found at the proposed X/Z.");
                continue;
            }

            Bounds signBounds = GetPlacementBounds(
                prefab,
                new Vector3(placement.X, groundY, placement.Z),
                Quaternion.Euler(0f, placement.Yaw, 0f));
            string clearanceIssue = CheckClearance(
                sceneRenderers,
                groundRenderer,
                signBounds,
                placement,
                groundY);
            if (clearanceIssue != null)
            {
                skipped.Add(placement.Name + ": " + clearanceIssue);
                continue;
            }

            validated.Add(new ValidatedPlacement(placement, prefab, groundY));
        }

        if (validated.Count == 0)
        {
            Debug.LogError(
                "No Level 1 signs passed placement checks. The scene was not changed.\n"
                + string.Join("\n", skipped.ToArray()));
            return;
        }

        GameObject parent = new GameObject(ParentName);
        SceneManager.MoveGameObjectToScene(parent, scene);
        Undo.RegisterCreatedObjectUndo(parent, "Place Level 1 traffic signs");

        for (int i = 0; i < validated.Count; i++)
        {
            ValidatedPlacement item = validated[i];
            GameObject instance = PrefabUtility.InstantiatePrefab(item.Prefab, scene) as GameObject;
            if (instance == null)
            {
                Undo.DestroyObjectImmediate(parent);
                Debug.LogError("Could not instantiate " + item.Placement.SignCode + ". Scene was not saved.");
                return;
            }

            instance.name = item.Placement.Name;
            Undo.RegisterCreatedObjectUndo(instance, "Place " + item.Placement.SignCode);
            instance.transform.SetParent(parent.transform, false);
            instance.transform.localPosition = new Vector3(
                item.Placement.X,
                item.GroundY,
                item.Placement.Z);
            instance.transform.localRotation = Quaternion.Euler(0f, item.Placement.Yaw, 0f);
            instance.transform.localScale = Vector3.one;
        }

        string validationIssue = ValidateCreatedObjects(parent, validated);
        if (validationIssue != null)
        {
            Undo.DestroyObjectImmediate(parent);
            Debug.LogError(validationIssue + " The scene was not saved.");
            return;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            Debug.LogError("Unity could not save " + ScenePath + ".");
            return;
        }

        List<string> report = new List<string>();
        for (int i = 0; i < validated.Count; i++)
        {
            ValidatedPlacement item = validated[i];
            report.Add(
                item.Placement.Name
                + ": position=(" + item.Placement.X.ToString("F3") + ", "
                + item.GroundY.ToString("F3") + ", "
                + item.Placement.Z.ToString("F3") + "), rotation=(0, "
                + item.Placement.Yaw.ToString("F1") + ", 0)");
        }

        Debug.Log(
            "Placed " + validated.Count + " Level 1 signs and saved " + ScenePath + ".\n"
            + string.Join("\n", report.ToArray())
            + (skipped.Count == 0 ? "" : "\nSkipped:\n" + string.Join("\n", skipped.ToArray())));
    }

    private static void PlaceOnceForCurrentScene()
    {
        if (SessionState.GetBool(SessionRunKey, false))
            return;

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            return;

        SessionState.SetBool(SessionRunKey, true);
        if (GameObject.Find(ParentName) == null)
            PlaceLevel1Signs();
    }

    private static string ValidatePrefab(GameObject prefab, string expectedCode, TrafficSignData data)
    {
        if (data == null
            || data.SignCode != expectedCode
            || string.IsNullOrWhiteSpace(data.SignName)
            || string.IsNullOrWhiteSpace(data.Category)
            || data.AssociatedTexture == null)
            return "sign metadata or associated texture is invalid.";
        if (prefab.transform.localPosition != Vector3.zero
            || prefab.transform.localRotation != Quaternion.identity
            || prefab.transform.localScale != Vector3.one)
        {
            return "prefab root is not at its expected identity pivot.";
        }
        if (prefab.GetComponentsInChildren<Collider>(true).Length != 0)
            return "prefab unexpectedly contains a collider.";

        Transform post = prefab.transform.Find("MetalPost");
        Transform board = prefab.transform.Find("BackingBoard");
        Transform face = prefab.transform.Find("SignFace");
        if (post == null || board == null || face == null)
            return "post, backing board, or sign face is missing.";
        if (post.localRotation != Quaternion.identity
            || board.localRotation != Quaternion.identity
            || face.localRotation != Quaternion.identity
            || face.localPosition.z <= 0f)
        {
            return "the sign assembly is not upright with its artwork facing local +Z.";
        }

        Bounds postBounds = GetLocalMeshBounds(prefab.transform, post);
        Bounds boardBounds = GetLocalMeshBounds(prefab.transform, board);
        Bounds fullBounds = GetLocalBounds(prefab);
        if (Mathf.Abs(postBounds.min.y) > 0.01f
            || Mathf.Abs(postBounds.size.y - 2.7f) > 0.02f
            || Mathf.Abs(boardBounds.size.x - 1.08f) > 0.02f
            || Mathf.Abs(boardBounds.size.y - 1.08f) > 0.02f
            || Mathf.Abs(fullBounds.min.y) > 0.01f)
        {
            return "prefab pivot or sign dimensions differ from the validated upright layout.";
        }

        MeshRenderer faceRenderer = face.GetComponent<MeshRenderer>();
        Texture texture = faceRenderer == null || faceRenderer.sharedMaterial == null
            ? null
            : faceRenderer.sharedMaterial.mainTexture;
        if (texture != data.AssociatedTexture)
            return "the face material texture does not match the metadata texture.";

        return null;
    }

    private static Bounds GetLocalMeshBounds(Transform root, Transform part)
    {
        MeshFilter filter = part.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null)
            return new Bounds(Vector3.zero, Vector3.zero);

        return TransformBounds(
            root.worldToLocalMatrix * part.localToWorldMatrix,
            filter.sharedMesh.bounds);
    }

    private static Bounds GetLocalBounds(GameObject prefab)
    {
        MeshFilter[] filters = prefab.GetComponentsInChildren<MeshFilter>(true);
        Bounds result = new Bounds(Vector3.zero, Vector3.zero);
        bool found = false;
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i].sharedMesh == null)
                continue;

            Bounds partBounds = TransformBounds(
                prefab.transform.worldToLocalMatrix * filters[i].transform.localToWorldMatrix,
                filters[i].sharedMesh.bounds);
            if (!found)
            {
                result = partBounds;
                found = true;
            }
            else
            {
                result.Encapsulate(partBounds);
            }
        }

        return result;
    }

    private static Bounds TransformBounds(Matrix4x4 matrix, Bounds bounds)
    {
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        Vector3 first = matrix.MultiplyPoint3x4(new Vector3(min.x, min.y, min.z));
        Bounds result = new Bounds(first, Vector3.zero);

        for (int x = 0; x <= 1; x++)
        {
            for (int y = 0; y <= 1; y++)
            {
                for (int z = 0; z <= 1; z++)
                {
                    Vector3 corner = new Vector3(
                        x == 0 ? min.x : max.x,
                        y == 0 ? min.y : max.y,
                        z == 0 ? min.z : max.z);
                    result.Encapsulate(matrix.MultiplyPoint3x4(corner));
                }
            }
        }

        return result;
    }

    private static List<Renderer> GetSceneRenderers(Scene scene)
    {
        Renderer[] all = Resources.FindObjectsOfTypeAll<Renderer>();
        List<Renderer> result = new List<Renderer>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].gameObject.scene == scene && all[i].enabled && all[i].gameObject.activeInHierarchy)
                result.Add(all[i]);
        }

        return result;
    }

    private static bool TryFindGround(
        List<Renderer> renderers,
        float x,
        float z,
        out float groundY,
        out Renderer groundRenderer)
    {
        groundY = 0f;
        groundRenderer = null;
        float bestDifference = float.MaxValue;

        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer renderer = renderers[i];
            Bounds bounds = renderer.bounds;
            if (bounds.size.y > GroundBoundsHeightLimit
                || bounds.max.y < -0.5f
                || bounds.max.y > 1f
                || x < bounds.min.x || x > bounds.max.x
                || z < bounds.min.z || z > bounds.max.z
                || IsRoadOrWalk(renderer.gameObject.name))
            {
                continue;
            }

            float difference = Mathf.Abs(bounds.max.y - ProposedY);
            if (difference < bestDifference)
            {
                bestDifference = difference;
                groundY = bounds.max.y;
                groundRenderer = renderer;
            }
        }

        return groundRenderer != null;
    }

    private static string CheckClearance(
        List<Renderer> renderers,
        Renderer groundRenderer,
        Bounds signBounds,
        Placement placement,
        float groundY)
    {
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == groundRenderer)
                continue;

            Bounds other = renderer.bounds;
            string objectName = renderer.gameObject.name;
            if (IsRoadOrWalk(objectName))
            {
                if (OverlapsXZ(signBounds, other))
                    return "sign footprint overlaps " + objectName + ".";
                continue;
            }

            if (IsLowGround(renderer))
                continue;

            if (signBounds.Intersects(other))
                return "sign intersects nearby scene geometry " + objectName + ".";
        }

        Vector3 forward = Quaternion.Euler(0f, placement.Yaw, 0f) * Vector3.forward;
        Vector3 approach = new Vector3(
            placement.X,
            groundY + 1.6f,
            placement.Z - Mathf.Sign(placement.Z) * 8f) - forward * 15f;
        Vector3 target = new Vector3(placement.X, groundY + 2.35f, placement.Z);
        Vector3 direction = target - approach;
        float distance = direction.magnitude;
        Ray ray = new Ray(approach, direction / distance);

        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == groundRenderer || IsRoadOrWalk(renderer.gameObject.name) || IsLowGround(renderer))
                continue;

            float hitDistance;
            if (renderer.bounds.IntersectRay(ray, out hitDistance)
                && hitDistance > 0.05f
                && hitDistance < distance - 0.5f)
            {
                return "approach sightline is obstructed by " + renderer.gameObject.name + ".";
            }
        }

        return null;
    }

    private static bool IsRoadOrWalk(string name)
    {
        return name.IndexOf("Road", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Sidewalk", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Zebra", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Crossing", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsLowGround(Renderer renderer)
    {
        Bounds bounds = renderer.bounds;
        return bounds.size.y <= GroundBoundsHeightLimit
            && bounds.max.y <= 1f
            && bounds.min.y >= -0.5f;
    }

    private static bool OverlapsXZ(Bounds first, Bounds second)
    {
        return first.min.x < second.max.x && first.max.x > second.min.x
            && first.min.z < second.max.z && first.max.z > second.min.z;
    }

    private static Bounds GetPlacementBounds(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        Bounds localBounds = GetLocalBounds(prefab);
        Matrix4x4 matrix = Matrix4x4.TRS(position, rotation, Vector3.one);
        return TransformBounds(matrix, localBounds);
    }

    private static string ValidateCreatedObjects(GameObject parent, List<ValidatedPlacement> expected)
    {
        if (parent.transform.childCount != expected.Count)
            return "Created sign count did not match the validated placements.";

        for (int i = 0; i < expected.Count; i++)
        {
            ValidatedPlacement item = expected[i];
            Transform child = parent.transform.Find(item.Placement.Name);
            if (child == null
                || child.position != new Vector3(item.Placement.X, item.GroundY, item.Placement.Z)
                || Vector3.Angle(child.forward, Quaternion.Euler(0f, item.Placement.Yaw, 0f) * Vector3.forward) > 0.01f)
            {
                return "Created transform validation failed for " + item.Placement.Name + ".";
            }

            TrafficSignData data = child.GetComponent<TrafficSignData>();
            if (data == null || data.SignCode != item.Placement.SignCode)
                return "Created sign metadata validation failed for " + item.Placement.Name + ".";
        }

        return null;
    }

    private sealed class Placement
    {
        public readonly string SignCode;
        public readonly string Name;
        public readonly float X;
        public readonly float Z;
        public readonly float Yaw;

        public Placement(string signCode, string name, float x, float z, float yaw)
        {
            SignCode = signCode;
            Name = name;
            X = x;
            Z = z;
            Yaw = yaw;
        }
    }

    private sealed class ValidatedPlacement
    {
        public readonly Placement Placement;
        public readonly GameObject Prefab;
        public readonly float GroundY;

        public ValidatedPlacement(Placement placement, GameObject prefab, float groundY)
        {
            Placement = placement;
            Prefab = prefab;
            GroundY = groundY;
        }
    }
}
