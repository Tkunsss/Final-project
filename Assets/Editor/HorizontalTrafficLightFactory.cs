using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

internal sealed class HorizontalTrafficLightFactory : EditorWindow
{
    private const string ScenePath = "Assets/Scenes/PhnomPenhDriving.unity";

    [MenuItem("Tools/Traffic Lights/Create Horizontal Visuals")]
    internal static void CreateVisuals()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            Debug.LogError("Open " + ScenePath + " before creating horizontal traffic lights.");
            return;
        }

        GameObject root = GameObject.Find("PhnomPenh_Unity_READY");
        if (root == null)
        {
            Debug.LogError("Could not find PhnomPenh_Unity_READY.");
            return;
        }

        List<MeshRenderer> redHeads = FindNamedRenderers(root.transform, "Red_Light");
        if (redHeads.Count != 4)
        {
            Debug.LogError("Expected four imported Red_Light meshes.");
            return;
        }

        List<SignalCluster> clusters;
        if (!TryCreateClusters(redHeads, out clusters))
            return;

        clusters.Sort(delegate(SignalCluster left, SignalCluster right)
        {
            return left.Center.x.CompareTo(right.Center.x);
        });

        Material housingMaterial = GetOrCreateMaterial(
            "TrafficHousing_Dark",
            new Color(0.035f, 0.035f, 0.035f),
            false);
        Material lensDarkMaterial = GetOrCreateMaterial(
            "TrafficLens_Dark",
            new Color(0.025f, 0.025f, 0.025f),
            false);
        Material redMaterial = GetOrCreateMaterial(
            "TrafficLens_Red",
            new Color(1f, 0.035f, 0.02f),
            true);
        Material yellowMaterial = GetOrCreateMaterial(
            "TrafficLens_Yellow",
            new Color(1f, 0.78f, 0.03f),
            true);
        Material greenMaterial = GetOrCreateMaterial(
            "TrafficLens_Green",
            new Color(0.02f, 1f, 0.12f),
            true);

        RemoveExistingHorizontalVisuals();
        DisableImportedSignalRenderers(root);

        for (int intersectionIndex = 0; intersectionIndex < clusters.Count; intersectionIndex++)
        {
            SignalCluster cluster = clusters[intersectionIndex];
            CreateHead(
                intersectionIndex,
                0,
                cluster.FirstHead,
                cluster.Center,
                housingMaterial,
                lensDarkMaterial,
                redMaterial,
                yellowMaterial,
                greenMaterial);
            CreateHead(
                intersectionIndex,
                1,
                cluster.SecondHead,
                cluster.Center,
                housingMaterial,
                lensDarkMaterial,
                redMaterial,
                yellowMaterial,
                greenMaterial);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
        {
            Debug.LogError("Could not save the horizontal traffic-light scene changes.");
            return;
        }

        Debug.Log(
            "Created horizontal traffic-light scene visuals for "
            + clusters.Count
            + " intersections. Existing FBX materials were not modified.");
    }

    private static void CreateHead(
        int intersectionIndex,
        int headIndex,
        Vector3 redHeadPosition,
        Vector3 clusterCenter,
        Material housingMaterial,
        Material inactiveMaterial,
        Material redMaterial,
        Material yellowMaterial,
        Material greenMaterial)
    {
        Vector3 outward = Vector3.ProjectOnPlane(
            redHeadPosition - clusterCenter,
            Vector3.up).normalized;
        if (outward.sqrMagnitude < 0.1f)
            outward = Vector3.forward;

        GameObject head = new GameObject(
            "HorizontalTrafficHead_I" + intersectionIndex + "_" + headIndex);
        bool isWestNorthHead = intersectionIndex == 0 && headIndex == 0;
        head.transform.position = new Vector3(
            redHeadPosition.x,
            isWestNorthHead ? 18.84f : 16.5f,
            redHeadPosition.z);
        head.transform.rotation = isWestNorthHead
            ? Quaternion.Euler(0f, 45f, 0f)
            : Quaternion.LookRotation(outward, Vector3.up);
        head.transform.localScale = Vector3.one * 2f;

        GameObject housing = GameObject.CreatePrimitive(PrimitiveType.Cube);
        housing.name = "HorizontalTrafficHousing_I" + intersectionIndex + "_" + headIndex;
        housing.transform.SetParent(head.transform, false);
        housing.transform.localPosition = Vector3.zero;
        housing.transform.localRotation = Quaternion.identity;
        housing.transform.localScale = new Vector3(4.2f, 2.325f, 0.42f);
        housing.GetComponent<MeshRenderer>().sharedMaterial = housingMaterial;
        BoxCollider housingCollider = housing.GetComponent<BoxCollider>();
        if (housingCollider != null)
            UnityEngine.Object.DestroyImmediate(housingCollider);

        CreateLens(
            head,
            "HorizontalTrafficLight_I" + intersectionIndex + "_Red_" + headIndex,
            -1.25f,
            redMaterial,
            inactiveMaterial);
        CreateLens(
            head,
            "HorizontalTrafficLight_I" + intersectionIndex + "_Yellow_" + headIndex,
            0f,
            yellowMaterial,
            inactiveMaterial);
        CreateLens(
            head,
            "HorizontalTrafficLight_I" + intersectionIndex + "_Green_" + headIndex,
            1.25f,
            greenMaterial,
            inactiveMaterial);
    }

    private static void CreateLens(
        GameObject head,
        string name,
        float localX,
        Material activeMaterial,
        Material inactiveMaterial)
    {
        GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        lens.name = name;
        lens.transform.SetParent(head.transform, false);
        lens.transform.localPosition = new Vector3(localX, 0f, -0.23f);
        lens.transform.localScale = new Vector3(0.72f, 0.72f, 0.18f);
        lens.GetComponent<MeshRenderer>().sharedMaterial = inactiveMaterial;
        SphereCollider lensCollider = lens.GetComponent<SphereCollider>();
        if (lensCollider != null)
            UnityEngine.Object.DestroyImmediate(lensCollider);
    }

    private static void DisableImportedSignalRenderers(GameObject root)
    {
        for (int i = 0; i < 3; i++)
        {
            string baseName = i == 0 ? "Red_Light" : i == 1 ? "Yellow_Light" : "Green_Light";
            List<MeshRenderer> renderers = FindNamedRenderers(root.transform, baseName);
            for (int j = 0; j < renderers.Count; j++)
                renderers[j].enabled = false;
        }

        List<MeshRenderer> housings = FindNamedRenderers(root.transform, "Traffic_Housing");
        for (int i = 0; i < housings.Count; i++)
            housings[i].enabled = false;
    }

    private static void RemoveExistingHorizontalVisuals()
    {
        GameObject[] allObjects = UnityEngine.Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None);
        for (int i = 0; i < allObjects.Length; i++)
        {
            GameObject item = allObjects[i];
            if (item == null)
                continue;

            if (item.name.StartsWith("HorizontalTrafficHead_I", StringComparison.Ordinal)
                || item.name.StartsWith("HorizontalTrafficHousing_I", StringComparison.Ordinal)
                || item.name.StartsWith("HorizontalTrafficLight_I", StringComparison.Ordinal))
            {
                Undo.DestroyObjectImmediate(item);
            }
        }
    }

    private static Material GetOrCreateMaterial(string name, Color color, bool emissive)
    {
        const string folder = "Assets/Materials/TrafficLights";
        if (!AssetDatabase.IsValidFolder(folder))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");
            AssetDatabase.CreateFolder("Assets/Materials", "TrafficLights");
        }

        string path = folder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }

        material.SetColor("_BaseColor", color);
        material.SetColor("_Color", color);
        if (emissive)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * 2f);
        }
        else
        {
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    private static bool TryCreateClusters(
        List<MeshRenderer> redHeads,
        out List<SignalCluster> clusters)
    {
        clusters = new List<SignalCluster>(2);
        List<Vector3> remaining = new List<Vector3>(redHeads.Count);
        for (int i = 0; i < redHeads.Count; i++)
            remaining.Add(redHeads[i].transform.position);

        while (remaining.Count > 0)
        {
            int first = -1;
            int second = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < remaining.Count; i++)
            {
                for (int j = i + 1; j < remaining.Count; j++)
                {
                    float distance = HorizontalDistance(remaining[i], remaining[j]);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        first = i;
                        second = j;
                    }
                }
            }

            if (first < 0 || nearest > 100f)
            {
                Debug.LogError("Could not group the four red signal heads into two intersections.");
                return false;
            }

            Vector3 center = (remaining[first] + remaining[second]) * 0.5f;
            clusters.Add(new SignalCluster(
                center,
                remaining[first],
                remaining[second]));
            remaining.RemoveAt(second);
            remaining.RemoveAt(first);
        }

        return clusters.Count == 2;
    }

    private static List<MeshRenderer> FindNamedRenderers(Transform root, string baseName)
    {
        MeshRenderer[] all = root.GetComponentsInChildren<MeshRenderer>(true);
        List<MeshRenderer> result = new List<MeshRenderer>();
        for (int i = 0; i < all.Length; i++)
        {
            string name = all[i].gameObject.name;
            if (name == baseName
                || name.StartsWith(baseName + ".", StringComparison.Ordinal))
            {
                result.Add(all[i]);
            }
        }
        return result;
    }

    private static float HorizontalDistance(Vector3 left, Vector3 right)
    {
        Vector3 difference = Vector3.ProjectOnPlane(left - right, Vector3.up);
        return difference.magnitude;
    }

    private sealed class SignalCluster
    {
        public readonly Vector3 Center;
        public readonly Vector3 FirstHead;
        public readonly Vector3 SecondHead;

        public SignalCluster(Vector3 center, Vector3 firstHead, Vector3 secondHead)
        {
            Center = center;
            FirstHead = firstHead;
            SecondHead = secondHead;
        }
    }
}
