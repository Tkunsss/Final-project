using System;
using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class TrafficLightManager : MonoBehaviour
{
    private const float PoleExtensionWorldUnits = 10f;

    [SerializeField] private string signalModelRootName = "PhnomPenh_Unity_READY";
    [SerializeField, Min(1f)] private float maximumSignalPairDistance = 100f;
    private static int previewBaseColorId;
    private static int previewLegacyColorId;
    private static int previewEmissionColorId;

    private TrafficLightController[] controllers;
    private TrafficLightTrigger[] triggers;
    private GameManager gameManager;
    private bool initialized;
    private int lastSelectedLevel = -1;
    private bool lastGameplayState;

    private void OnEnable()
    {
        if (!Application.isPlaying)
            PreviewSignalMeshes();
    }

    private void Start()
    {
        if (!Application.isPlaying)
            return;

        InitializeSceneSignals();
    }

    private void Update()
    {
        if (!Application.isPlaying || !initialized)
            return;

        int selectedLevel = gameManager.SelectedLevel;
        bool gameplayActive = gameManager.State == DemoGameState.Playing;
        bool levelChanged = lastSelectedLevel != selectedLevel;
        if (!levelChanged && gameplayActive == lastGameplayState)
            return;

        for (int i = 0; i < controllers.Length; i++)
        {
            if (levelChanged)
                controllers[i].SetRunning(false);
            if (gameplayActive)
                controllers[i].SetRunning(true);
            else if (!levelChanged)
                controllers[i].SetRunning(false);
        }

        lastSelectedLevel = selectedLevel;
        lastGameplayState = gameplayActive;
    }

    private void PreviewSignalMeshes()
    {
        GameObject signalRootObject = GameObject.Find(signalModelRootName);
        if (signalRootObject == null)
            return;

        if (previewBaseColorId == 0)
        {
            previewBaseColorId = Shader.PropertyToID("_BaseColor");
            previewLegacyColorId = Shader.PropertyToID("_Color");
            previewEmissionColorId = Shader.PropertyToID("_EmissionColor");
        }

        List<MeshRenderer> red = FindSignalRenderers(signalRootObject.transform, "Red_Light");
        List<MeshRenderer> yellow = FindSignalRenderers(signalRootObject.transform, "Yellow_Light");
        List<MeshRenderer> green = FindSignalRenderers(signalRootObject.transform, "Green_Light");
        if (red.Count != 4 || yellow.Count != 4 || green.Count != 4)
        {
            Debug.LogWarning("Edit Mode preview could not find all imported traffic-light meshes.", this);
            return;
        }

        MaterialPropertyBlock previewBlock = new MaterialPropertyBlock();
        List<MeshRenderer> horizontalRed = FindHorizontalPreviewRenderers("Red");
        List<MeshRenderer> horizontalYellow = FindHorizontalPreviewRenderers("Yellow");
        List<MeshRenderer> horizontalGreen = FindHorizontalPreviewRenderers("Green");

        if (horizontalRed.Count == 4
            && horizontalYellow.Count == 4
            && horizontalGreen.Count == 4)
        {
            SetPreviewRenderers(horizontalRed, true, Color.red, previewBlock);
            SetPreviewRenderers(horizontalYellow, false, Color.yellow, previewBlock);
            SetPreviewRenderers(horizontalGreen, false, Color.green, previewBlock);
        }
        else
        {
            SetPreviewRenderers(red, true, Color.red, previewBlock);
            SetPreviewRenderers(yellow, false, Color.yellow, previewBlock);
            SetPreviewRenderers(green, false, Color.green, previewBlock);
        }
    }

    private static List<MeshRenderer> FindHorizontalPreviewRenderers(string colorName)
    {
        MeshRenderer[] allRenderers = FindObjectsByType<MeshRenderer>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        List<MeshRenderer> result = new List<MeshRenderer>(4);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            if (allRenderers[i].gameObject.name.StartsWith(
                "HorizontalTrafficLight_I",
                StringComparison.Ordinal)
                && allRenderers[i].gameObject.name.Contains(
                    "_" + colorName + "_",
                    StringComparison.Ordinal))
            {
                result.Add(allRenderers[i]);
            }
        }
        return result;
    }

    private static void SetPreviewRenderers(
        List<MeshRenderer> renderers,
        bool active,
        Color color,
        MaterialPropertyBlock previewBlock)
    {
        Color signalColor = active ? color * 2f : Color.black;
        for (int i = 0; i < renderers.Count; i++)
        {
            MeshRenderer renderer = renderers[i];
            if (renderer == null)
                continue;

            renderer.GetPropertyBlock(previewBlock);
            previewBlock.SetColor(previewBaseColorId, signalColor);
            previewBlock.SetColor(previewLegacyColorId, signalColor);
            previewBlock.SetColor(previewEmissionColorId, signalColor);
            renderer.SetPropertyBlock(previewBlock);
            renderer.enabled = active;
        }
    }

    private void InitializeSceneSignals()
    {
        GameObject signalRootObject = GameObject.Find(signalModelRootName);
        gameManager = FindFirstObjectByType<GameManager>();
        VehicleController vehicle = FindFirstObjectByType<VehicleController>();
        controllers = GetComponentsInChildren<TrafficLightController>(true);
        triggers = GetComponentsInChildren<TrafficLightTrigger>(true);

        if (signalRootObject == null || gameManager == null || vehicle == null)
        {
            Debug.LogError(
                "Traffic-light setup needs the imported signal model, GameManager, and player vehicle.",
                this);
            return;
        }

        if (controllers.Length != 2 || triggers.Length != 4)
        {
            Debug.LogError(
                "Traffic-light setup needs two controllers and four stop-line detectors.",
                this);
            return;
        }

        Array.Sort(controllers, delegate(TrafficLightController left, TrafficLightController right)
        {
            return left.IntersectionIndex.CompareTo(right.IntersectionIndex);
        });

        if (controllers[0].IntersectionIndex != 0 || controllers[1].IntersectionIndex != 1)
        {
            Debug.LogError("Traffic-light intersection indices must be 0 and 1.", this);
            return;
        }

        List<MeshRenderer> red = FindSignalRenderers(signalRootObject.transform, "Red_Light");
        List<MeshRenderer> yellow = FindSignalRenderers(signalRootObject.transform, "Yellow_Light");
        List<MeshRenderer> green = FindSignalRenderers(signalRootObject.transform, "Green_Light");
        if (red.Count != 4 || yellow.Count != 4 || green.Count != 4)
        {
            Debug.LogError(
                "Expected four red, four yellow, and four green signal mesh renderers in the imported model.",
                this);
            return;
        }

        List<SignalCluster> clusters;
        if (!TryPairSignalHeads(red, out clusters))
            return;

        clusters.Sort(delegate(SignalCluster left, SignalCluster right)
        {
            return left.Center.x.CompareTo(right.Center.x);
        });

        AttachHorizontalHeadsToPoles(signalRootObject.transform);

        Vector3 corridorAxis = Vector3.ProjectOnPlane(
            clusters[1].Center - clusters[0].Center,
            Vector3.up).normalized;
        if (corridorAxis.sqrMagnitude < 0.9f)
        {
            Debug.LogError("The two signal intersections do not define a usable road direction.", this);
            return;
        }

        List<MeshRenderer>[] redByIntersection = GroupRenderers(red, clusters);
        List<MeshRenderer>[] yellowByIntersection = GroupRenderers(yellow, clusters);
        List<MeshRenderer>[] greenByIntersection = GroupRenderers(green, clusters);

        for (int i = 0; i < controllers.Length; i++)
        {
            if (redByIntersection[i].Count != 2
                || yellowByIntersection[i].Count != 2
                || greenByIntersection[i].Count != 2)
            {
                Debug.LogError(
                    "Each Level 1 intersection must have two meshes for each signal color.",
                    this);
                return;
            }

            TrafficLightController controller = controllers[i];
            float groundY = controller.transform.position.y;
            controller.transform.position = new Vector3(
                clusters[i].Center.x,
                groundY,
                clusters[i].Center.z);
            controller.transform.rotation = Quaternion.LookRotation(corridorAxis, Vector3.up);
            controller.Initialize(
                redByIntersection[i].ToArray(),
                yellowByIntersection[i].ToArray(),
                greenByIntersection[i].ToArray());
        }

        for (int i = 0; i < triggers.Length; i++)
        {
            TrafficLightTrigger trigger = triggers[i];
            TrafficLightController controller = trigger.Controller;
            if (controller == null
                || controller.IntersectionIndex < 0
                || controller.IntersectionIndex >= controllers.Length
                || controllers[controller.IntersectionIndex] != controller)
            {
                Debug.LogError(trigger.name + " references the wrong intersection controller.", trigger);
                return;
            }

            int intersectionIndex = controller.IntersectionIndex;
            float upstreamOffset;
            if (!TryGetUpstreamHeadOffset(
                clusters[intersectionIndex],
                corridorAxis,
                trigger.ApproachSign,
                out upstreamOffset))
            {
                Debug.LogError(trigger.name + " could not be matched to an approach signal head.", trigger);
                return;
            }

            Vector3 stopLinePosition = controller.transform.position
                + corridorAxis * upstreamOffset;
            Vector3 approachDirection = corridorAxis * trigger.ApproachSign;
            if (!trigger.Initialize(
                vehicle,
                gameManager,
                approachDirection,
                stopLinePosition,
                controller.transform.position))
            {
                return;
            }
        }

        initialized = true;
        Debug.Log(
            "Initialized traffic lights at "
            + controllers[0].transform.position.ToString("F2")
            + " and "
            + controllers[1].transform.position.ToString("F2")
            + ". Both main-road intersections share synchronized phases.",
            this);
    }

    private void AttachHorizontalHeadsToPoles(Transform signalRoot)
    {
        Transform[] modelTransforms =
            signalRoot.GetComponentsInChildren<Transform>(true);
        List<Transform> poles = new List<Transform>(4);
        for (int i = 0; i < modelTransforms.Length; i++)
        {
            if (modelTransforms[i].name.StartsWith(
                "Traffic_Pole",
                StringComparison.Ordinal))
            {
                poles.Add(modelTransforms[i]);
            }
        }

        if (poles.Count < 4)
        {
            int modelPoleCount = poles.Count;
            poles.Clear();
            Transform[] sceneTransforms = FindObjectsByType<Transform>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < sceneTransforms.Length; i++)
            {
                if (sceneTransforms[i].name.StartsWith(
                    "Traffic_Pole",
                    StringComparison.Ordinal))
                {
                    poles.Add(sceneTransforms[i]);
                }
            }

            if (poles.Count >= 4)
            {
                Debug.Log(
                    "Found " + poles.Count + " Traffic_Pole objects in the scene "
                    + "after finding " + modelPoleCount + " under the signal model root.",
                    this);
            }
        }

        if (poles.Count < 4)
        {
            Debug.LogWarning(
                "Could not find four Traffic_Pole objects for the Level 1 signal heads "
                + "(found " + poles.Count + "); "
                + "keeping their current positions.",
                this);
            return;
        }

        for (int intersectionIndex = 0; intersectionIndex < 2; intersectionIndex++)
        {
            for (int headIndex = 0; headIndex < 2; headIndex++)
            {
                string headName = "HorizontalTrafficHead_I"
                    + intersectionIndex + "_" + headIndex;
                GameObject head = GameObject.Find(headName);
                if (head == null)
                {
                    Debug.LogWarning(
                        "Could not find traffic signal head " + headName + ".",
                        this);
                    continue;
                }

                int nearestPoleIndex = 0;
                float nearestDistance = float.PositiveInfinity;
                Vector3 headPosition = head.transform.position;
                for (int poleIndex = 0; poleIndex < poles.Count; poleIndex++)
                {
                    float distance = FlatDistanceSquared(
                        headPosition,
                        poles[poleIndex].position);
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearestPoleIndex = poleIndex;
                    }
                }

                Transform pole = poles[nearestPoleIndex];
                poles.RemoveAt(nearestPoleIndex);
                bool isWestNorthHead = intersectionIndex == 0 && headIndex == 0;
                Vector3 headMountPosition = ExtendPoleUpward(
                    pole,
                    isWestNorthHead ? 18.84f : float.NegativeInfinity);
                Quaternion headRotation = isWestNorthHead
                    ? Quaternion.Euler(0f, 45f, 0f)
                    : head.transform.rotation;
                head.transform.SetParent(pole, true);
                if (isWestNorthHead)
                    headMountPosition.y = 18.84f;
                head.transform.SetPositionAndRotation(
                    headMountPosition,
                    headRotation);
                Debug.Log(
                    "Attached " + headName + " to " + pole.name
                    + " at " + headMountPosition.ToString("F2") + ".",
                    head);
            }
        }
    }

    private static Vector3 ExtendPoleUpward(Transform pole, float minimumTopY)
    {
        Renderer[] poleRenderers = pole.GetComponentsInChildren<Renderer>(true);
        float bottomY = float.PositiveInfinity;
        float topY = float.NegativeInfinity;
        for (int i = 0; i < poleRenderers.Length; i++)
        {
            if (poleRenderers[i] != null)
            {
                bottomY = Mathf.Min(bottomY, poleRenderers[i].bounds.min.y);
                topY = Mathf.Max(topY, poleRenderers[i].bounds.max.y);
            }
        }

        float poleHeight = topY - bottomY;
        if (float.IsPositiveInfinity(bottomY) || poleHeight <= 0.01f)
        {
            Debug.LogWarning("Could not measure the height of " + pole.name + ".", pole);
            return pole.position;
        }

        float targetTopY = float.IsNegativeInfinity(minimumTopY)
            ? topY + PoleExtensionWorldUnits
            : Mathf.Max(topY, minimumTopY);
        if (targetTopY <= topY)
            return new Vector3(pole.position.x, topY, pole.position.z);

        Vector3 scale = pole.localScale;
        scale.y *= (targetTopY - bottomY) / poleHeight;
        pole.localScale = scale;

        float extendedBottomY = float.PositiveInfinity;
        float extendedTopY = float.NegativeInfinity;
        for (int i = 0; i < poleRenderers.Length; i++)
        {
            if (poleRenderers[i] != null)
            {
                extendedBottomY = Mathf.Min(extendedBottomY, poleRenderers[i].bounds.min.y);
                extendedTopY = Mathf.Max(extendedTopY, poleRenderers[i].bounds.max.y);
            }
        }

        if (float.IsPositiveInfinity(extendedBottomY))
        {
            Debug.LogWarning("Could not find the extended bounds of " + pole.name + ".", pole);
            return pole.position;
        }

        float baseCorrection = bottomY - extendedBottomY;
        pole.position += Vector3.up * baseCorrection;
        return new Vector3(pole.position.x, extendedTopY + baseCorrection, pole.position.z);
    }

    private bool TryPairSignalHeads(List<MeshRenderer> red, out List<SignalCluster> clusters)
    {
        clusters = new List<SignalCluster>(2);
        List<Vector3> remaining = new List<Vector3>(red.Count);
        for (int i = 0; i < red.Count; i++)
            remaining.Add(red[i].transform.position);

        while (remaining.Count > 0)
        {
            int first = -1;
            int second = -1;
            float nearestDistance = float.PositiveInfinity;
            for (int i = 0; i < remaining.Count; i++)
            {
                for (int j = i + 1; j < remaining.Count; j++)
                {
                    float distance = HorizontalDistance(remaining[i], remaining[j]);
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        first = i;
                        second = j;
                    }
                }
            }

            if (first < 0 || nearestDistance > maximumSignalPairDistance)
            {
                Debug.LogError("Could not group the imported signal heads into two intersections.", this);
                return false;
            }

            Vector3 center = (remaining[first] + remaining[second]) * 0.5f;
            center.y = 0f;
            clusters.Add(new SignalCluster(center, remaining[first], remaining[second]));
            remaining.RemoveAt(second);
            remaining.RemoveAt(first);
        }

        return clusters.Count == 2;
    }

    private static List<MeshRenderer>[] GroupRenderers(
        List<MeshRenderer> renderers,
        List<SignalCluster> clusters)
    {
        List<MeshRenderer>[] result =
        {
            new List<MeshRenderer>(2),
            new List<MeshRenderer>(2)
        };

        for (int i = 0; i < renderers.Count; i++)
        {
            Vector3 position = renderers[i].transform.position;
            int closest = HorizontalDistance(position, clusters[0].Center)
                <= HorizontalDistance(position, clusters[1].Center) ? 0 : 1;
            result[closest].Add(renderers[i]);
        }

        return result;
    }

    private static List<MeshRenderer> FindSignalRenderers(Transform root, string baseName)
    {
        MeshRenderer[] allRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
        List<MeshRenderer> result = new List<MeshRenderer>(4);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            string objectName = allRenderers[i].gameObject.name;
            if (objectName == baseName
                || objectName.StartsWith(baseName + ".", StringComparison.Ordinal))
            {
                result.Add(allRenderers[i]);
            }
        }

        return result;
    }

    private static bool TryGetUpstreamHeadOffset(
        SignalCluster cluster,
        Vector3 corridorAxis,
        int approachSign,
        out float offset)
    {
        offset = 0f;
        if (approachSign != -1 && approachSign != 1)
            return false;

        Vector3 firstOffset = Vector3.ProjectOnPlane(
            cluster.FirstHead - cluster.Center,
            Vector3.up);
        Vector3 secondOffset = Vector3.ProjectOnPlane(
            cluster.SecondHead - cluster.Center,
            Vector3.up);
        float firstAlong = Vector3.Dot(firstOffset, corridorAxis);
        float secondAlong = Vector3.Dot(secondOffset, corridorAxis);

        if (firstAlong * approachSign < 0f)
            offset = firstAlong;
        else if (secondAlong * approachSign < 0f)
            offset = secondAlong;
        else
            return false;

        return Mathf.Abs(offset) >= 1f;
    }

    private static float HorizontalDistance(Vector3 left, Vector3 right)
    {
        Vector3 difference = Vector3.ProjectOnPlane(left - right, Vector3.up);
        return difference.magnitude;
    }

    private static float FlatDistanceSquared(Vector3 left, Vector3 right)
    {
        float deltaX = left.x - right.x;
        float deltaZ = left.z - right.z;
        return deltaX * deltaX + deltaZ * deltaZ;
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
