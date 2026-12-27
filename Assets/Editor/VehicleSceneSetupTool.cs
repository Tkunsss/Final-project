using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class VehicleSceneSetupTool
{
    private const string ScenePath = "Assets/Scenes/PhnomPenhDriving.unity";

    [MenuItem("Tools/Phnom Penh/Setup Phase 3 Vehicle Test")]
    private static void SetupMenu()
    {
        if (!SetupActiveScene())
            EditorUtility.DisplayDialog(
                "Vehicle setup failed",
                "Check the Console for details.",
                "OK");
    }

    [MenuItem("Tools/Phnom Penh/Repair TMP Settings")]
    private static void RepairTmpSettingsMenu()
    {
        EnsureTmpSettings();
        Debug.Log("TMP Settings default font asset repaired.");
    }

    public static void SetupSavedSceneFromCommandLine()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool success = SetupActiveScene();
        EditorApplication.Exit(success ? 0 : 1);
    }

    private static bool SetupActiveScene()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            Debug.LogError("Open Assets/Scenes/PhnomPenhDriving.unity before running vehicle setup.");
            return false;
        }

        try
        {
            CleanupDuplicateRoadGraphs(scene);

            RoadNetworkGraph level1Graph = FindGraph("Level1");
            RoadNetworkGraph level2Graph = FindGraph("Level2");
            if (level1Graph == null || level2Graph == null)
                throw new InvalidOperationException("Could not find valid Level1 and Level2 road graphs.");

            if (GameObject.Find("DrivingVehicle") != null)
                throw new InvalidOperationException("DrivingVehicle already exists. Remove it before rebuilding the test setup.");

            Transform roadNetworkRoot = FindSceneRoot(scene, "RoadNetwork");
            Transform level1Root = FindNamedDescendant(roadNetworkRoot, "Level1_Roads");
            Transform level2Root = FindNamedDescendant(roadNetworkRoot, "Level2_Roads");
            if (level1Root == null || level2Root == null)
                throw new InvalidOperationException("Could not find Level1_Roads or Level2_Roads under RoadNetwork.");
            Transform level1Spawn = CreateLevel1Spawn(level1Root, level1Graph);
            Transform level2Spawn = CreateLevel2Spawn(level2Root, level2Graph);

            VehicleController controller;
            VehicleInput input;
            RoadVehicleDetector detector;
            VehicleLevelSwitcher levelSwitcher;
            CreateVehicle(
                level1Spawn,
                level1Graph,
                level2Graph,
                level2Spawn,
                out controller,
                out input,
                out detector,
                out levelSwitcher);

            EnsureTmpSettings();
            CreatePauseMenu(input);
            CreateCamera(controller.transform);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            SceneView.RepaintAll();

            Debug.Log(
                "Phase 3 vehicle test setup created. Use 1/2 to switch test levels, " +
                "W/S/A/D to drive, Space for handbrake, R to reset, and Escape to pause.");
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return false;
        }
    }

    private static void CleanupDuplicateRoadGraphs(Scene scene)
    {
        Transform roadNetworkRoot = FindSceneRoot(scene, "RoadNetwork");
        Transform level1Root = FindNamedDescendant(roadNetworkRoot, "Level1_Roads");
        Transform level2Root = FindNamedDescendant(roadNetworkRoot, "Level2_Roads");
        if (level1Root == null || level2Root == null)
            throw new InvalidOperationException("Could not find Level1_Roads or Level2_Roads under RoadNetwork.");

        CleanupRoadGraphsForRoot(level1Root);
        CleanupRoadGraphsForRoot(level2Root);
    }

    private static void CleanupRoadGraphsForRoot(Transform root)
    {
        RoadNetworkGraph[] graphs = root.GetComponents<RoadNetworkGraph>();
        RoadNetworkGraph keep = null;
        for (int i = 0; i < graphs.Length; i++)
        {
            RoadNetworkGraph graph = graphs[i];
            if (keep == null && graph.Roads.Count > 0)
            {
                keep = graph;
                continue;
            }

            Undo.DestroyObjectImmediate(graph);
        }
    }

    private static RoadNetworkGraph FindGraph(string networkId)
    {
        RoadNetworkGraph[] graphs = UnityEngine.Object.FindObjectsByType<RoadNetworkGraph>(
            FindObjectsSortMode.None);
        for (int i = 0; i < graphs.Length; i++)
        {
            if (graphs[i].NetworkId == networkId)
                return graphs[i];
        }

        return null;
    }

    private static Transform CreateLevel1Spawn(Transform level1Root, RoadNetworkGraph graph)
    {
        Transform marker = FindNamedDescendant(level1Root, "VehicleSpawn_Level1");
        if (marker == null)
        {
            GameObject markerObject = new GameObject("VehicleSpawn_Level1");
            Undo.RegisterCreatedObjectUndo(markerObject, "Create Level1 vehicle spawn");
            markerObject.transform.SetParent(level1Root, false);
            marker = markerObject.transform;
        }
        else
        {
            Undo.RecordObject(marker, "Update Level1 vehicle spawn");
            marker.SetParent(level1Root, false);
        }

        RoadJunction start = FindJunction(graph, "L1_START");
        if (start == null)
            throw new InvalidOperationException("The Level 1 graph is missing junction L1_START.");

        marker.SetPositionAndRotation(
            graph.transform.TransformPoint(start.localPosition),
            Quaternion.LookRotation(Vector3.right, Vector3.up));
        return marker;
    }

    private static Transform CreateLevel2Spawn(Transform level2Root, RoadNetworkGraph graph)
    {
        Transform marker = FindNamedDescendant(level2Root, "VehicleSpawn_Level2");
        if (marker == null)
        {
            GameObject markerObject = new GameObject("VehicleSpawn_Level2");
            Undo.RegisterCreatedObjectUndo(markerObject, "Create Level2 vehicle spawn");
            markerObject.transform.SetParent(level2Root, false);
            marker = markerObject.transform;
        }
        else
        {
            Undo.RecordObject(marker, "Update Level2 vehicle spawn");
            marker.SetParent(level2Root, false);
        }

        RoadJunction start = FindJunction(graph, "L2_START_A");
        if (start == null)
            throw new InvalidOperationException("The Level 2 graph is missing junction L2_START_A.");

        marker.SetPositionAndRotation(
            graph.transform.TransformPoint(start.localPosition),
            Quaternion.Euler(0f, -90f, 0f));
        return marker;
    }

    private static RoadJunction FindJunction(RoadNetworkGraph graph, string junctionId)
    {
        IReadOnlyList<RoadJunction> junctions = graph.Junctions;
        for (int i = 0; i < junctions.Count; i++)
        {
            if (junctions[i].id == junctionId)
                return junctions[i];
        }

        return null;
    }

    private static void CreateVehicle(
        Transform level1Spawn,
        RoadNetworkGraph level1Graph,
        RoadNetworkGraph level2Graph,
        Transform level2Spawn,
        out VehicleController controller,
        out VehicleInput input,
        out RoadVehicleDetector detector,
        out VehicleLevelSwitcher levelSwitcher)
    {
        GameObject root = new GameObject("DrivingVehicle");
        Undo.RegisterCreatedObjectUndo(root, "Create driving vehicle");
        root.transform.SetPositionAndRotation(level1Spawn.position, level1Spawn.rotation);

        Rigidbody body = root.AddComponent<Rigidbody>();
        body.mass = 900f;
        body.linearDamping = 0.05f;
        body.angularDamping = 2f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        input = root.AddComponent<VehicleInput>();
        controller = root.AddComponent<VehicleController>();
        detector = root.AddComponent<RoadVehicleDetector>();
        levelSwitcher = root.AddComponent<VehicleLevelSwitcher>();
        VehicleVisuals visuals = root.AddComponent<VehicleVisuals>();
        VehicleLights lights = root.AddComponent<VehicleLights>();

        VehicleMaterialSet materials = CreateVehicleMaterials();

        GameObject bodyVisual = CreatePrimitive(
            PrimitiveType.Cube,
            root.transform,
            "VehicleBody",
            new Vector3(0f, 0.85f, 0f),
            Quaternion.identity,
            new Vector3(2.2f, 0.8f, 4.2f),
            materials.body);

        GameObject windshield = CreatePrimitive(
            PrimitiveType.Cube,
            root.transform,
            "VehicleWindshield",
            new Vector3(0f, 1.35f, 0.15f),
            Quaternion.Euler(-8f, 0f, 0f),
            new Vector3(1.75f, 0.55f, 1.35f),
            materials.glass);
        RemoveCollider(windshield);

        WheelCollider frontLeft = CreateWheelCollider(root.transform, "WheelCollider_FL", new Vector3(-1.1f, 0.45f, 1.4f));
        WheelCollider frontRight = CreateWheelCollider(root.transform, "WheelCollider_FR", new Vector3(1.1f, 0.45f, 1.4f));
        WheelCollider rearLeft = CreateWheelCollider(root.transform, "WheelCollider_RL", new Vector3(-1.1f, 0.45f, -1.4f));
        WheelCollider rearRight = CreateWheelCollider(root.transform, "WheelCollider_RR", new Vector3(1.1f, 0.45f, -1.4f));

        WheelCollider[] allWheels =
        {
            frontLeft,
            frontRight,
            rearLeft,
            rearRight
        };
        WheelCollider[] driveWheels = allWheels;
        WheelCollider[] steeringWheels =
        {
            frontLeft,
            frontRight
        };

        WheelVisualPair[] wheelPairs =
        {
            CreateWheelVisual(root.transform, frontLeft, "WheelVisual_FL", new Vector3(-1.1f, 0.45f, 1.4f), materials.wheel),
            CreateWheelVisual(root.transform, frontRight, "WheelVisual_FR", new Vector3(1.1f, 0.45f, 1.4f), materials.wheel),
            CreateWheelVisual(root.transform, rearLeft, "WheelVisual_RL", new Vector3(-1.1f, 0.45f, -1.4f), materials.wheel),
            CreateWheelVisual(root.transform, rearRight, "WheelVisual_RR", new Vector3(1.1f, 0.45f, -1.4f), materials.wheel)
        };

        Transform steeringWheel = CreateSteeringWheel(root.transform, materials.wheel);
        Transform centerOfMass = CreateCenterOfMass(root.transform);

        Renderer[] brakeLights =
        {
            CreateBrakeLight(root.transform, "BrakeLight_L", new Vector3(-0.65f, 0.85f, -2.12f), materials.brake),
            CreateBrakeLight(root.transform, "BrakeLight_R", new Vector3(0.65f, 0.85f, -2.12f), materials.brake)
        };
        Light[] headlights =
        {
            CreateHeadlight(root.transform, "Headlight_L", new Vector3(-0.65f, 0.9f, 2.12f), materials.headlight),
            CreateHeadlight(root.transform, "Headlight_R", new Vector3(0.65f, 0.9f, 2.12f), materials.headlight)
        };

        controller.Configure(
            input,
            body,
            allWheels,
            driveWheels,
            steeringWheels,
            centerOfMass,
            level1Spawn);
        visuals.Configure(controller, wheelPairs, steeringWheel);
        lights.Configure(controller, brakeLights, headlights);
        detector.SetNetwork(level1Graph);
        levelSwitcher.Configure(
            input,
            controller,
            detector,
            level1Graph,
            level2Graph,
            level1Spawn,
            level2Spawn);
        levelSwitcher.SwitchLevel(level1Graph, level1Spawn);
    }

    private static WheelCollider CreateWheelCollider(
        Transform parent,
        string name,
        Vector3 localPosition)
    {
        GameObject wheelObject = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(wheelObject, "Create wheel collider");
        wheelObject.transform.SetParent(parent, false);
        wheelObject.transform.localPosition = localPosition;

        WheelCollider wheelCollider = wheelObject.AddComponent<WheelCollider>();
        wheelCollider.radius = 0.42f;
        wheelCollider.suspensionDistance = 0.18f;
        wheelCollider.forceAppPointDistance = 0.1f;
        wheelCollider.mass = 25f;
        wheelCollider.wheelDampingRate = 0.25f;
        wheelCollider.suspensionSpring = new JointSpring
        {
            spring = 35000f,
            damper = 4500f,
            targetPosition = 0.5f
        };

        WheelFrictionCurve forward = wheelCollider.forwardFriction;
        forward.extremumSlip = 0.4f;
        forward.extremumValue = 1f;
        forward.asymptoteSlip = 0.8f;
        forward.asymptoteValue = 0.5f;
        forward.stiffness = 1f;
        wheelCollider.forwardFriction = forward;

        WheelFrictionCurve sideways = wheelCollider.sidewaysFriction;
        sideways.extremumSlip = 0.2f;
        sideways.extremumValue = 1f;
        sideways.asymptoteSlip = 0.5f;
        sideways.asymptoteValue = 0.75f;
        sideways.stiffness = 1f;
        wheelCollider.sidewaysFriction = sideways;

        wheelCollider.ConfigureVehicleSubsteps(5f, 12, 15);
        return wheelCollider;
    }

    private static WheelVisualPair CreateWheelVisual(
        Transform parent,
        WheelCollider wheelCollider,
        string name,
        Vector3 localPosition,
        Material material)
    {
        GameObject wheel = CreatePrimitive(
            PrimitiveType.Cylinder,
            parent,
            name,
            localPosition,
            Quaternion.Euler(0f, 0f, 90f),
            new Vector3(0.8f, 0.16f, 0.8f),
            material);
        RemoveCollider(wheel);
        return new WheelVisualPair
        {
            wheelCollider = wheelCollider,
            wheelVisual = wheel.transform
        };
    }

    private static Transform CreateSteeringWheel(Transform parent, Material material)
    {
        GameObject wheel = CreatePrimitive(
            PrimitiveType.Cylinder,
            parent,
            "SteeringWheel",
            new Vector3(0f, 1.32f, 0.15f),
            Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.5f, 0.06f, 0.5f),
            material);
        RemoveCollider(wheel);
        return wheel.transform;
    }

    private static Transform CreateCenterOfMass(Transform parent)
    {
        GameObject centerOfMass = new GameObject("CenterOfMass");
        Undo.RegisterCreatedObjectUndo(centerOfMass, "Create vehicle center of mass");
        centerOfMass.transform.SetParent(parent, false);
        centerOfMass.transform.localPosition = new Vector3(0f, 0.18f, 0f);
        return centerOfMass.transform;
    }

    private static Renderer CreateBrakeLight(
        Transform parent,
        string name,
        Vector3 localPosition,
        Material material)
    {
        GameObject light = CreatePrimitive(
            PrimitiveType.Cube,
            parent,
            name,
            localPosition,
            Quaternion.identity,
            new Vector3(0.28f, 0.22f, 0.12f),
            material);
        RemoveCollider(light);
        return light.GetComponent<Renderer>();
    }

    private static Light CreateHeadlight(
        Transform parent,
        string name,
        Vector3 localPosition,
        Material material)
    {
        GameObject lightObject = CreatePrimitive(
            PrimitiveType.Cube,
            parent,
            name,
            localPosition,
            Quaternion.identity,
            new Vector3(0.28f, 0.22f, 0.12f),
            material);
        RemoveCollider(lightObject);

        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Spot;
        light.range = 25f;
        light.spotAngle = 55f;
        light.intensity = 4f;
        light.color = new Color(1f, 0.9f, 0.7f);
        light.shadows = LightShadows.Soft;
        return light;
    }

    private static GameObject CreatePrimitive(
        PrimitiveType primitiveType,
        Transform parent,
        string name,
        Vector3 localPosition,
        Quaternion localRotation,
        Vector3 localScale,
        Material material)
    {
        GameObject primitive = GameObject.CreatePrimitive(primitiveType);
        Undo.RegisterCreatedObjectUndo(primitive, "Create primitive vehicle part");
        primitive.name = name;
        primitive.transform.SetParent(parent, false);
        primitive.transform.localPosition = localPosition;
        primitive.transform.localRotation = localRotation;
        primitive.transform.localScale = localScale;
        primitive.GetComponent<Renderer>().sharedMaterial = material;
        return primitive;
    }

    private static void RemoveCollider(GameObject gameObject)
    {
        Collider collider = gameObject.GetComponent<Collider>();
        if (collider != null)
            UnityEngine.Object.DestroyImmediate(collider);
    }

    private static VehicleMaterialSet CreateVehicleMaterials()
    {
        const string folder = "Assets/Materials/Vehicle";
        if (!AssetDatabase.IsValidFolder(folder))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");
            AssetDatabase.CreateFolder("Assets/Materials", "Vehicle");
        }

        return new VehicleMaterialSet
        {
            body = GetOrCreateMaterial(folder + "/VehicleBody.mat", new Color(0.12f, 0.28f, 0.55f), 0.15f, 0.45f),
            glass = GetOrCreateMaterial(folder + "/VehicleGlass.mat", new Color(0.18f, 0.42f, 0.55f), 0f, 0.75f),
            wheel = GetOrCreateMaterial(folder + "/VehicleWheel.mat", new Color(0.035f, 0.035f, 0.04f), 0f, 0.2f),
            brake = GetOrCreateMaterial(folder + "/VehicleBrake.mat", new Color(0.15f, 0.01f, 0.01f), 0f, 0.25f),
            headlight = GetOrCreateMaterial(folder + "/VehicleHeadlight.mat", new Color(1f, 0.85f, 0.55f), 0f, 0.8f)
        };
    }

    private static Material GetOrCreateMaterial(
        string assetPath,
        Color color,
        float metallic,
        float smoothness)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (material != null)
            return material;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");
        if (shader == null)
            throw new InvalidOperationException("No suitable Lit shader was found.");

        material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.SetColor("_Color", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(material, assetPath);
        return material;
    }

    private static void CreatePauseMenu(VehicleInput input)
    {
        GameObject pauseRoot = new GameObject("PauseMenuCanvas");
        Undo.RegisterCreatedObjectUndo(pauseRoot, "Create pause menu");

        Canvas canvas = pauseRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;

        CanvasScaler scaler = pauseRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        pauseRoot.AddComponent<GraphicRaycaster>();

        GameObject pausePanel = new GameObject("PausePanel");
        Undo.RegisterCreatedObjectUndo(pausePanel, "Create pause panel");
        pausePanel.transform.SetParent(pauseRoot.transform, false);
        RectTransform panelRect = pausePanel.AddComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        Image panelImage = pausePanel.AddComponent<Image>();
        panelImage.color = new Color(0f, 0f, 0f, 0.82f);
        panelImage.raycastTarget = true;

        CreateText(
            pausePanel.transform,
            "PauseTitle",
            "PAUSED",
            new Vector2(0.3f, 0.55f),
            new Vector2(0.7f, 0.68f),
            72f,
            Color.white,
            TextAlignmentOptions.Center);
        CreateText(
            pausePanel.transform,
            "PauseInstructions",
            "Press Escape to resume",
            new Vector2(0.3f, 0.40f),
            new Vector2(0.7f, 0.50f),
            34f,
            Color.white,
            TextAlignmentOptions.Center);
        pausePanel.SetActive(false);

        PauseMenu pauseMenu = pauseRoot.AddComponent<PauseMenu>();
        pauseMenu.Configure(input, pausePanel);
    }

    public static void EnsureTmpSettings()
    {
        TMP_FontAsset font = Resources.Load<TMP_FontAsset>(
            "Fonts & Materials/LiberationSans SDF");
        if (font == null)
        {
            font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        }

        if (font != null)
        {
            TMP_Settings settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(
                "Assets/TextMesh Pro/Resources/TMP Settings.asset");
            if (settings == null)
                settings = Resources.Load<TMP_Settings>("TMP Settings");
            if (settings == null)
                return;

            SerializedObject serializedSettings = new SerializedObject(settings);
            SerializedProperty fontProperty = serializedSettings.FindProperty(
                "m_defaultFontAsset");
            if (fontProperty != null)
            {
                fontProperty.objectReferenceValue = font;
                serializedSettings.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        AssetDatabase.SaveAssets();
        TMP_Settings.GetSettings();
    }

    private static TMP_Text CreateText(
        Transform parent,
        string name,
        string text,
        Vector2 anchorMin,
        Vector2 anchorMax,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(textObject, "Create HUD text");
        textObject.transform.SetParent(parent, false);

        RectTransform rect = textObject.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        TextMeshProUGUI tmp = textObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
            "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        tmp.font = font;
        tmp.font = TMP_Settings.defaultFontAsset;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static void CreateCamera(Transform vehicleTarget)
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            Camera[] cameras = UnityEngine.Object.FindObjectsByType<Camera>(
                FindObjectsSortMode.None);
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i].CompareTag("MainCamera"))
                {
                    camera = cameras[i];
                    break;
                }
            }
        }

        if (camera == null)
            throw new InvalidOperationException("The scene has no Main Camera.");

        ThirdPersonVehicleCamera followCamera = camera.GetComponent<ThirdPersonVehicleCamera>();
        if (followCamera == null)
            followCamera = Undo.AddComponent<ThirdPersonVehicleCamera>(camera.gameObject);
        followCamera.Configure(vehicleTarget);
    }

    private static Transform FindSceneRoot(Scene scene, string rootName)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i].name == rootName)
                return roots[i].transform;
        }

        throw new InvalidOperationException("Scene root not found: " + rootName);
    }

    private static Transform FindNamedDescendant(Transform parent, string targetName)
    {
        if (parent.name == targetName)
            return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform result = FindNamedDescendant(parent.GetChild(i), targetName);
            if (result != null)
                return result;
        }

        return null;
    }

    private struct VehicleMaterialSet
    {
        public Material body;
        public Material glass;
        public Material wheel;
        public Material brake;
        public Material headlight;
    }
}
