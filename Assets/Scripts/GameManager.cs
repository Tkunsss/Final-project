using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.InputSystem;

public enum DemoGameState
{
    MainMenu,
    Playing,
    Paused,
    MissionCompleted,
    GameOver
}

public sealed class GameManager : MonoBehaviour
{
    [SerializeField] private VehicleController vehicleController;
    [SerializeField] private VehicleInput vehicleInput;
    [SerializeField] private RoadVehicleDetector roadDetector;
    [SerializeField] private RoadNetworkGraph level1Graph;
    [SerializeField] private RoadNetworkGraph level2Graph;
    [SerializeField] private VehicleLevelSwitcher levelSwitcher;
    [SerializeField] private PauseMenu pauseMenu;
    [SerializeField] private Rigidbody vehicleBody;

    private DemoGameState state = DemoGameState.MainMenu;
    private Transform missionStart;
    private Transform missionDestination;
    private float missionRouteDistance;
    private float missionElapsed;
    private float missionStartTime;
    private float collisionCooldown;
    private float barrierCollisionCooldown;
    private float aiVehicleViolationCooldownUntil;
    private float offRoadGameOverTimer;
    private bool offRoadViolationActive;
    private bool wrongWayViolationActive;
    private bool speedViolationActive;
    private readonly Dictionary<AITrafficVehicle, HashSet<AIVehicleContact>>
        activeAIVehicleContacts = new Dictionary<AITrafficVehicle, HashSet<AIVehicleContact>>();
    private readonly Dictionary<AITrafficVehicle, float> aiCollisionCooldowns =
        new Dictionary<AITrafficVehicle, float>();
    private readonly List<string> violationDetails = new List<string>();
    private const int StartingScore = 12;
    private const int Level2SpeedLimitKph = 80;
    private const float OffRoadGameOverGraceSeconds = 1.5f;
    private const float FallBelowRoadMargin = 5f;
    private int score = StartingScore;
    private int trafficViolations;
    private string violationFeedback = "No violations";

    private EventSystem eventSystem;
    private Canvas canvas;
    private Button[] mainMenuButtons;
    private GameObject mainMenuPanel;
    private GameObject briefingPanel;
    private GameObject hudPanel;
    private GameObject pausePanel;
    private GameObject resultsPanel;
    private TextMeshProUGUI speedText;
    private TextMeshProUGUI limitText;
    private TextMeshProUGUI scoreText;
    private TextMeshProUGUI violationText;
    private TextMeshProUGUI feedbackText;
    private TextMeshProUGUI resultsScoreText;
    private TextMeshProUGUI resultsViolationsText;
    private TextMeshProUGUI resultsTimeText;
    private TextMeshProUGUI resultsDetailsText;
    private TextMeshProUGUI resultsTitleText;
    private TextMeshProUGUI resultsRestartButtonText;
    private TextMeshProUGUI targetText;
    private TextMeshProUGUI selectedLevelText;
    private TextMeshProUGUI briefingText;
    private Button resultsNextLevelButton;
    private Button resultsRestartButton;
    private Button level2Button;
    private int selectedLevel;
    private const string Level1CompletionKey = "PhnomPenh.Level1Completed";
    private bool level1Completed;

    private const float AIVehicleCollisionCooldownSeconds = 0.5f;

    private struct AIVehicleContact
    {
        private readonly int playerColliderId;
        private readonly int aiColliderId;

        public AIVehicleContact(Collider playerCollider, Collider aiCollider)
        {
            playerColliderId = playerCollider == null ? 0 : playerCollider.GetInstanceID();
            aiColliderId = aiCollider == null ? 0 : aiCollider.GetInstanceID();
        }

        public override bool Equals(object obj)
        {
            if (!(obj is AIVehicleContact))
                return false;

            AIVehicleContact other = (AIVehicleContact)obj;
            return playerColliderId == other.playerColliderId
                && aiColliderId == other.aiColliderId;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (playerColliderId * 397) ^ aiColliderId;
            }
        }
    }

    public DemoGameState State { get { return state; } }
    public int Score { get { return score; } }
    public int TrafficViolations { get { return trafficViolations; } }
    public int SelectedLevel { get { return selectedLevel; } }

    private void Awake()
    {
        level1Completed =
            PlayerPrefs.GetInt(Level1CompletionKey, 0) == 1;
        CartoonRenderSettings.Apply();
        ResolveReferences();
        ConfigureNoTurnSignTriggers();
        ConfigureLevel1FinishEndpoint();
        ConfigureLevel2FinishEndpoint();
        ConfigureBarrierCollisions();
        EnsureEventSystem();
        CreateUi();
        SubscribeToVehicleEvents();
        SetState(DemoGameState.MainMenu);
    }

    private void OnDestroy()
    {
        if (vehicleController != null)
        {
            vehicleController.CollisionEntered -= OnVehicleCollision;
            vehicleController.CollisionExited -= OnVehicleCollisionExit;
        }
    }

    private void ResolveReferences()
    {
        if (vehicleController == null)
            vehicleController = FindFirstObjectByType<VehicleController>();
        if (vehicleInput == null)
            vehicleInput = FindFirstObjectByType<VehicleInput>();
        if (roadDetector == null)
            roadDetector = FindFirstObjectByType<RoadVehicleDetector>();
        if (pauseMenu == null)
            pauseMenu = FindFirstObjectByType<PauseMenu>();
        if (levelSwitcher == null)
            levelSwitcher = FindFirstObjectByType<VehicleLevelSwitcher>();

        if (vehicleController != null)
            vehicleBody = vehicleController.GetComponent<Rigidbody>();

        RoadNetworkGraph[] graphs = FindObjectsByType<RoadNetworkGraph>(FindObjectsSortMode.None);
        for (int i = 0; i < graphs.Length; i++)
        {
            if (graphs[i].NetworkId == "Level1")
                level1Graph = graphs[i];
            else if (graphs[i].NetworkId == "Level2")
                level2Graph = graphs[i];
        }

        if (level1Graph != null)
        {
            Level1RoadAlignment.Apply(level1Graph);
            Vector3 level1SpawnPosition;
            Quaternion level1SpawnRotation;
            if (Level1RoadAlignment.TryGetPlayerSpawn(
                level1Graph,
                out level1SpawnPosition,
                out level1SpawnRotation))
            {
                Transform level1Spawn =
                    FindNamedTransform("VehicleSpawn_Level1");
                if (level1Spawn != null)
                {
                    level1Spawn.SetPositionAndRotation(
                        level1SpawnPosition,
                        level1SpawnRotation);
                }
                if (vehicleController != null)
                {
                    vehicleController.ResetVehicleAt(
                        level1SpawnPosition,
                        level1SpawnRotation);
                }
            }
        }

        missionStart = FindNamedTransform("Point_01");
        if (missionStart == null)
        {
            Transform spawn = FindNamedTransform("VehicleSpawn_Level1");
            if (spawn != null)
                missionStart = spawn;
        }

        missionDestination = ResolveMissionDestination(1);
    }

    private void ConfigureNoTurnSignTriggers()
    {
        Transform[] transforms =
            FindObjectsByType<Transform>(FindObjectsSortMode.None);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform sign = transforms[i];
            string signName = sign.name;
            TrafficSignData signData = sign.GetComponent<TrafficSignData>();
            if (signData != null)
                signName += signData.SignName;

            string normalizedName = signName
                .Replace(" ", string.Empty)
                .Replace("_", string.Empty)
                .Replace("-", string.Empty)
                .ToLowerInvariant();
            bool noTurnLeft =
                normalizedName.Contains("notturnleft")
                || normalizedName.Contains("noturnleft");
            bool noTurnRight =
                normalizedName.Contains("notturnright")
                || normalizedName.Contains("noturnright");
            if (!noTurnLeft && !noTurnRight)
                continue;

            if (sign.GetComponent<BoxCollider>() == null)
                continue;

            NoTurnTrafficSignTrigger trigger =
                sign.GetComponent<NoTurnTrafficSignTrigger>();
            if (trigger == null)
                trigger = sign.gameObject.AddComponent<NoTurnTrafficSignTrigger>();
            trigger.Configure(this, noTurnLeft);
        }
    }

    private void ConfigureBarrierCollisions()
    {
        Transform[] transforms =
            FindObjectsByType<Transform>(FindObjectsSortMode.None);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform barrier = transforms[i];
            if (!IsBarrierTransform(barrier))
                continue;

            Collider[] colliders = barrier.GetComponentsInChildren<Collider>(true);
            for (int colliderIndex = 0;
                 colliderIndex < colliders.Length;
                 colliderIndex++)
            {
                BarrierCollisionTrigger trigger =
                    colliders[colliderIndex].GetComponent<BarrierCollisionTrigger>();
                if (trigger == null)
                    trigger = colliders[colliderIndex].gameObject
                        .AddComponent<BarrierCollisionTrigger>();
                trigger.Configure(this);
            }
        }
    }

    private static bool IsBarrierTransform(Transform transform)
    {
        if (transform == null)
            return false;

        string normalizedName = transform.name
            .Replace(" ", string.Empty)
            .Replace("_", string.Empty)
            .Replace("-", string.Empty)
            .ToLowerInvariant();
        return normalizedName.Contains("barrier")
            || normalizedName.Contains("barricade")
            || normalizedName.Contains("closure");
    }

    private Transform FindNamedTransform(string name)
    {
        Transform[] transforms = FindObjectsByType<Transform>(FindObjectsSortMode.None);
        for (int i = 0; i < transforms.Length; i++)
        {
            if (transforms[i].name == name)
                return transforms[i];
        }
        return null;
    }

    private void ConfigureLevel1FinishEndpoint()
    {
        Transform finishPoint = FindNamedTransform("Level1EndPoint");
        if (finishPoint == null)
        {
            Debug.LogWarning("Level 1 finish line is missing from the loaded scene.", this);
            return;
        }

        BoxCollider trigger = finishPoint.GetComponent<BoxCollider>();
        if (trigger == null)
            trigger = finishPoint.gameObject.AddComponent<BoxCollider>();
        trigger.isTrigger = true;

        MeshRenderer meshRenderer = finishPoint.GetComponent<MeshRenderer>();
        if (meshRenderer != null)
            meshRenderer.enabled = false;

        Level1FinishLineTrigger finishTrigger =
            finishPoint.GetComponent<Level1FinishLineTrigger>();
        if (finishTrigger == null)
            finishTrigger = finishPoint.gameObject.AddComponent<Level1FinishLineTrigger>();
        finishTrigger.Configure(this);
    }

    private void ConfigureLevel2FinishEndpoint()
    {
        Transform finishPoint = FindNamedTransform("Level2EndPoint");
        if (finishPoint == null)
        {
            if (level2Graph != null)
                finishPoint = FindGraphJunction(level2Graph, "L2_DESTINATION");
            if (finishPoint != null)
                finishPoint.name = "Level2EndPoint";
            if (finishPoint == null)
            {
                Debug.LogWarning("Level 2 finish line could not be configured.", this);
                return;
            }
        }

        BoxCollider trigger = finishPoint.GetComponent<BoxCollider>();
        if (trigger == null)
            trigger = finishPoint.gameObject.AddComponent<BoxCollider>();
        trigger.isTrigger = true;

        MeshRenderer meshRenderer = finishPoint.GetComponent<MeshRenderer>();
        if (meshRenderer != null)
            meshRenderer.enabled = false;

        Level2FinishLineTrigger finishTrigger =
            finishPoint.GetComponent<Level2FinishLineTrigger>();
        if (finishTrigger == null)
            finishTrigger = finishPoint.gameObject.AddComponent<Level2FinishLineTrigger>();
        finishTrigger.Configure(this);
    }

    private Transform FindGraphJunction(RoadNetworkGraph graph, string junctionId)
    {
        if (graph == null)
            return null;

        RoadJunction junction = FindJunction(graph, junctionId);
        if (junction == null)
            return null;

        GameObject marker = new GameObject("RuntimeMissionDestination_" + junctionId);
        marker.transform.position = graph.transform.TransformPoint(junction.localPosition);
        return marker.transform;
    }

    private Transform ResolveMissionDestination(int level)
    {
        string endpointName = level == 2
            ? "Level2EndPoint"
            : "Level1EndPoint";
        Transform endpoint = FindNamedTransform(endpointName);
        if (endpoint != null)
            return endpoint;

        RoadNetworkGraph graph =
            level == 2 ? level2Graph : level1Graph;
        return FindGraphJunction(
            graph,
            level == 2 ? "L2_DESTINATION" : "L1_DESTINATION");
    }

    private RoadJunction FindJunction(RoadNetworkGraph graph, string junctionId)
    {
        IReadOnlyList<RoadJunction> junctions = graph.Junctions;
        for (int i = 0; i < junctions.Count; i++)
        {
            if (junctions[i].id == junctionId)
                return junctions[i];
        }
        return null;
    }

    private static RoadSegment FindRoadSegment(
        RoadNetworkGraph graph,
        string roadId)
    {
        if (graph == null)
            return null;

        IReadOnlyList<RoadSegment> roads = graph.Roads;
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i] != null && roads[i].RoadId == roadId)
                return roads[i];
        }
        return null;
    }

    private bool ApplySelectedLevelReset()
    {
        if (vehicleController == null)
        {
            Debug.LogError("Cannot reset the vehicle: the vehicle controller is missing.");
            return false;
        }

        RoadNetworkGraph graph = selectedLevel == 2 ? level2Graph : level1Graph;
        string junctionId = selectedLevel == 2 ? "L2_START_A" : "L1_START";
        string spawnName = selectedLevel == 2
            ? "VehicleSpawn_Level2"
            : "VehicleSpawn_Level1";
        Transform spawnPoint = FindNamedTransform(spawnName);
        if (graph == null)
        {
            Debug.LogError("Cannot reset the vehicle: the selected level's road graph is missing.");
            return false;
        }

        Vector3 position;
        Quaternion forwardRotation;
        RoadSegment spawnRoad;
        if (!TryFindRoadSpawn(graph, junctionId, out spawnRoad, out position, out forwardRotation))
        {
            Debug.LogError("Cannot reset the vehicle: no road collider was found at junction " + junctionId + ".");
            return false;
        }

        if (spawnPoint != null)
            spawnPoint.SetPositionAndRotation(position, forwardRotation);

        string resetMarkerName = selectedLevel == 2
            ? "RuntimeReset_Level2"
            : "RuntimeReset_Level1";
        Transform resetMarker = CreateRuntimeResetMarker(
            resetMarkerName, position, forwardRotation);
        vehicleController.SetResetPoint(resetMarker);
        vehicleController.ResetVehicleAt(position, forwardRotation);
        Debug.Log(
            "Spawned on " + spawnRoad.RoadName + " at " + position +
            " (level " + selectedLevel + ").",
            spawnRoad);
        return true;
    }

    private bool TryFindRoadSpawn(
        RoadNetworkGraph graph,
        string junctionId,
        out RoadSegment selectedRoad,
        out Vector3 spawnPosition,
        out Quaternion forwardRotation)
    {
        selectedRoad = null;
        spawnPosition = Vector3.zero;
        forwardRotation = Quaternion.identity;

        if (graph != null && graph.NetworkId == "Level1")
        {
            if (Level1RoadAlignment.TryGetPlayerSpawn(
                graph,
                out spawnPosition,
                out forwardRotation))
            {
                selectedRoad =
                    FindRoadSegment(graph, "L1_MAIN_LEFT");
                return selectedRoad != null;
            }
        }

        IReadOnlyList<RoadSegment> roads = graph.Roads;
        for (int roadIndex = 0; roadIndex < roads.Count; roadIndex++)
        {
            RoadSegment road = roads[roadIndex];
            if (road == null || road.RoadSurface == null ||
                !road.RoadSurface.enabled || !road.RoadSurface.gameObject.activeInHierarchy)
            {
                continue;
            }

            List<RoadCenterlinePoint> points = road.CenterlinePoints;
            for (int startIndex = 0; startIndex < points.Count; startIndex++)
            {
                if (points[startIndex].junctionId != junctionId)
                    continue;

                int step = startIndex == points.Count - 1 ? -1 : 1;
                int pointIndex = startIndex;
                Vector3 segmentStart = road.GetWorldPoint(pointIndex);
                float distanceFromStart = 0f;
                while (pointIndex + step >= 0 && pointIndex + step < points.Count &&
                    distanceFromStart < 8f)
                {
                    int nextIndex = pointIndex + step;
                    Vector3 segmentEnd = road.GetWorldPoint(nextIndex);
                    Vector3 flatSegment = Vector3.ProjectOnPlane(
                        segmentEnd - segmentStart, Vector3.up);
                    float segmentLength = flatSegment.magnitude;
                    if (segmentLength > Mathf.Epsilon)
                    {
                        Vector3 tangent = flatSegment / segmentLength;
                        int sampleCount = Mathf.Max(1, Mathf.CeilToInt(segmentLength / 0.5f));
                        for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
                        {
                            float fraction = (float)sampleIndex / sampleCount;
                            Vector3 sample = Vector3.Lerp(segmentStart, segmentEnd, fraction);
                            Ray ray = new Ray(sample + Vector3.up * 100f, Vector3.down);
                            RaycastHit hit;
                            if (road.RoadSurface.Raycast(ray, out hit, 200f))
                            {
                                selectedRoad = road;
                                spawnPosition = hit.point + Vector3.up * 0.05f;
                                forwardRotation = Quaternion.LookRotation(tangent, Vector3.up);
                                return true;
                            }
                        }
                        distanceFromStart += segmentLength;
                    }

                    pointIndex = nextIndex;
                    segmentStart = segmentEnd;
                }
            }
        }

        return false;
    }

    private Transform CreateRuntimeResetMarker(string name, Vector3 position, Quaternion rotation)
    {
        Transform existing = FindNamedTransform(name);
        GameObject marker;
        if (existing != null)
        {
            marker = existing.gameObject;
        }
        else
        {
            marker = new GameObject(name);
        }

        marker.transform.SetPositionAndRotation(position, rotation);
        return marker.transform;
    }

    private void EnsureEventSystem()
    {
        eventSystem = FindFirstObjectByType<EventSystem>();
        if (eventSystem == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem");
            eventSystem = eventSystemObject.AddComponent<EventSystem>();
        }

        InputSystemUIInputModule inputModule =
            eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputModule == null)
            inputModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();

        if (inputModule.point == null || inputModule.point.action == null
            || inputModule.leftClick == null || inputModule.leftClick.action == null
            || inputModule.move == null || inputModule.move.action == null
            || inputModule.submit == null || inputModule.submit.action == null)
        {
            Debug.LogWarning(
                "Required EventSystem UI actions were missing; assigning the default Input System UI actions.",
                eventSystem);
            inputModule.AssignDefaultActions();
        }
    }

    private void SubscribeToVehicleEvents()
    {
        if (vehicleController != null)
        {
            vehicleController.CollisionEntered += OnVehicleCollision;
            vehicleController.CollisionExited += OnVehicleCollisionExit;
        }
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (state == DemoGameState.MainMenu && keyboard.tabKey.wasPressedThisFrame)
            {
                CycleMainMenuSelection(
                    keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
            }

            if (keyboard.enterKey.wasPressedThisFrame)
            {
                if (state == DemoGameState.MainMenu)
                {
                    if (selectedLevel > 0)
                        StartBriefing();
                }
            }
        }

        if (vehicleInput != null && vehicleInput.PausePressed)
        {
            if (state == DemoGameState.Playing)
                SetState(DemoGameState.Paused);
            else if (state == DemoGameState.Paused)
                SetState(DemoGameState.Playing);
        }

        if (state == DemoGameState.Playing)
        {
            missionElapsed += Time.deltaTime;
            collisionCooldown = Mathf.Max(0f, collisionCooldown - Time.deltaTime);
            barrierCollisionCooldown =
                Mathf.Max(0f, barrierCollisionCooldown - Time.deltaTime);
            UpdateHud();
            CheckFallingOffRoad();
            if (state != DemoGameState.Playing)
                return;
            CheckRoadViolations();
            if (state != DemoGameState.Playing)
                return;
            CheckSpeedLimit();
            if (state != DemoGameState.Playing)
                return;
            if (selectedLevel != 1)
                CheckMissionCompletion();
        }
    }

    private void CycleMainMenuSelection(bool backwards)
    {
        if (eventSystem == null || mainMenuButtons == null || mainMenuButtons.Length == 0)
            return;

        GameObject currentSelection = eventSystem.currentSelectedGameObject;
        int currentIndex = -1;
        for (int i = 0; i < mainMenuButtons.Length; i++)
        {
            if (mainMenuButtons[i] != null
                && mainMenuButtons[i].gameObject == currentSelection)
            {
                currentIndex = i;
                break;
            }
        }

        int direction = backwards ? -1 : 1;
        int nextIndex = currentIndex < 0
            ? (backwards ? mainMenuButtons.Length - 1 : 0)
            : (currentIndex + direction + mainMenuButtons.Length) % mainMenuButtons.Length;
        eventSystem.SetSelectedGameObject(mainMenuButtons[nextIndex].gameObject);
    }

    public void StartBriefing()
    {
        if (state != DemoGameState.MainMenu)
            return;
        if (selectedLevel == 0)
            return;
        if (selectedLevel == 2 && !level1Completed)
            return;

        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(false);
        if (briefingPanel != null)
            briefingPanel.SetActive(true);
        if (briefingText != null)
        {
            briefingText.text = selectedLevel == 1
                ? "Mission: Beginner City Driving\n\nDrive through Level 1 and reach the destination safely.\nControls: W/S accelerate/brake, A/D steer, Space handbrake, R reset.\nUse Escape to pause."
                : "Mission: Level 2 City Driving\n\nSelect and drive the Level 2 route. Reach the destination safely.\nControls: W/S accelerate/brake, A/D steer, Space handbrake, R reset.\nUse Escape to pause.";
        }
    }

    public void BeginMission()
    {
        if (selectedLevel == 2 && !level1Completed)
            return;

        NoTurnTrafficSignTrigger[] noTurnTriggers =
            FindObjectsByType<NoTurnTrafficSignTrigger>(FindObjectsSortMode.None);
        for (int i = 0; i < noTurnTriggers.Length; i++)
            noTurnTriggers[i].ResetForMission();

        score = StartingScore;
        trafficViolations = 0;
        violationDetails.Clear();
        missionElapsed = 0f;
        missionStartTime = Time.time;
        collisionCooldown = 0f;
        barrierCollisionCooldown = 0f;
        aiVehicleViolationCooldownUntil = 0f;
        offRoadGameOverTimer = 0f;
        offRoadViolationActive = false;
        wrongWayViolationActive = false;
        speedViolationActive = false;
        activeAIVehicleContacts.Clear();
        aiCollisionCooldowns.Clear();
        violationFeedback = "No violations";

        if (vehicleBody != null)
            vehicleBody.isKinematic = false;

        RoadNetworkGraph selectedGraph =
            selectedLevel == 2 ? level2Graph : level1Graph;
        if (roadDetector != null)
            roadDetector.SetNetwork(selectedGraph);

        if (selectedLevel == 2)
        {
            Transform level2Spawn = FindNamedTransform("VehicleSpawn_Level2");
            missionStart = level2Spawn;
            missionDestination = ResolveMissionDestination(2);
        }
        else
        {
            missionStart = FindNamedTransform("VehicleSpawn_Level1");
            missionDestination = ResolveMissionDestination(1);
            if (missionStart == null)
                missionStart = FindNamedTransform("Point_01");
        }

        if (!ApplySelectedLevelReset())
            return;

        missionRouteDistance = missionStart != null && missionDestination != null
            ? Vector3.Distance(missionStart.position, missionDestination.position)
            : 0f;

        Physics.SyncTransforms();
        if (roadDetector != null)
            roadDetector.ScanNow();
        if (limitText != null)
            SetLimitCardVisible(selectedLevel != 1);

        if (briefingPanel != null)
            briefingPanel.SetActive(false);
        if (resultsPanel != null)
            resultsPanel.SetActive(false);
        SetState(DemoGameState.Playing);
    }

    public void RestartMission()
    {
        BeginMission();
    }

    private void StartNextLevel()
    {
        if (state != DemoGameState.MissionCompleted
            || selectedLevel != 1
            || score <= StartingScore / 2f
            || level2Graph == null)
        {
            return;
        }

        selectedLevel = 2;
        BeginMission();
    }

    public void ShowMainMenu()
    {
        SetState(DemoGameState.MainMenu);
    }

    public void ExitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    [ContextMenu("Reset Level Progress")]
    public void ResetLevelProgress()
    {
        PlayerPrefs.DeleteKey(Level1CompletionKey);
        PlayerPrefs.Save();
        level1Completed = false;
        UpdateLevel2Lock();
    }

    public void SelectLevel(int level)
    {
        if (state != DemoGameState.MainMenu)
            return;

        if (level == 2 && !level1Completed)
        {
            if (selectedLevelText != null)
                selectedLevelText.text = "COMPLETE LEVEL 1 TO UNLOCK";
            return;
        }

        selectedLevel = level == 2 ? 2 : 1;
        if (selectedLevelText != null)
        {
            selectedLevelText.text = selectedLevel == 1
                ? "LEVEL 1 SELECTED"
                : "LEVEL 2 SELECTED";
        }
    }

    private void UpdateLevel2Lock()
    {
        if (level2Button == null)
            return;

        level2Button.interactable = level1Completed;
        TextMeshProUGUI label =
            level2Button.GetComponentInChildren<TextMeshProUGUI>();
        if (label != null)
            label.text = level1Completed ? "LEVEL 2" : "LEVEL 2 - LOCKED";

        Image buttonImage = level2Button.targetGraphic as Image;
        if (buttonImage != null)
        {
            buttonImage.color = level1Completed
                ? new Color(0.12f, 0.46f, 0.78f, 1f)
                : new Color(0.28f, 0.30f, 0.34f, 1f);
        }
    }

    public void ResumeMission()
    {
        if (state == DemoGameState.Paused)
            SetState(DemoGameState.Playing);
    }

    private void SetState(DemoGameState nextState)
    {
        state = nextState;

        if (pauseMenu != null)
            pauseMenu.SetPaused(nextState == DemoGameState.Paused);

        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(nextState == DemoGameState.MainMenu);
        if (nextState == DemoGameState.MainMenu)
            UpdateLevel2Lock();
        if (briefingPanel != null)
            briefingPanel.SetActive(false);
        if (hudPanel != null)
            hudPanel.SetActive(nextState == DemoGameState.Playing || nextState == DemoGameState.Paused);
        if (pausePanel != null)
            pausePanel.SetActive(nextState == DemoGameState.Paused);
        if (resultsPanel != null)
        {
            resultsPanel.SetActive(
                nextState == DemoGameState.MissionCompleted || nextState == DemoGameState.GameOver);
        }

        if (nextState == DemoGameState.MainMenu && eventSystem != null
            && mainMenuButtons != null && mainMenuButtons.Length > 0
            && mainMenuButtons[0] != null)
        {
            eventSystem.firstSelectedGameObject = mainMenuButtons[0].gameObject;
            eventSystem.SetSelectedGameObject(mainMenuButtons[0].gameObject);
        }

        FreezeVehicle(nextState != DemoGameState.Playing);
        Time.timeScale = nextState == DemoGameState.Playing || nextState == DemoGameState.MainMenu
            ? 1f
            : 0f;
        if (resultsPanel != null && resultsPanel.activeSelf)
            UpdateResults(nextState);
    }

    private void FreezeVehicle(bool frozen)
    {
        if (vehicleBody == null)
            return;

        vehicleBody.isKinematic = frozen;
    }

    private void UpdateHud()
    {
        if (scoreText != null)
            scoreText.text = "Score: " + score.ToString() + "/" + StartingScore.ToString();
        if (violationText != null)
            violationText.text = "Violations: " + trafficViolations.ToString();
        if (feedbackText != null)
            feedbackText.text = violationFeedback;

        if (vehicleController == null)
            return;

        if (speedText != null)
            speedText.text = "Speed: " + Mathf.RoundToInt(vehicleController.SpeedKph).ToString() + " km/h";

        bool showSpeedLimit = selectedLevel != 1;
        if (limitText != null)
            SetLimitCardVisible(showSpeedLimit);
        if (showSpeedLimit)
        {
            int limit = GetEffectiveSpeedLimit();
            if (limitText != null)
            {
                limitText.text = limit > 0
                    ? "Limit: " + limit.ToString() + " km/h"
                    : "Limit: Not configured";
            }
        }

        if (targetText != null && missionDestination != null)
        {
            float distance = Vector3.Distance(
                vehicleController.transform.position,
                missionDestination.position);
            float routeDistance = missionRouteDistance > 0f
                ? missionRouteDistance
                : distance;
            targetText.text = "Finish: " +
                Mathf.Max(0f, distance).ToString("F0") +
                " m / " + routeDistance.ToString("F0") + " m";
        }
        else if (targetText != null)
        {
            targetText.text = "Destination: unavailable";
        }
    }

    private void CheckRoadViolations()
    {
        if (roadDetector == null)
            return;

        bool offRoad = missionElapsed > 2f && !roadDetector.IsOnRoad;
        if (offRoad && !offRoadViolationActive)
        {
            offRoadViolationActive = true;
            ApplyViolation("Driving off road", 1);
        }
        else if (!offRoad)
            offRoadViolationActive = false;

        if (state != DemoGameState.Playing)
            return;

        if (roadDetector.IsWrongWay && !wrongWayViolationActive)
        {
            wrongWayViolationActive = true;
            ApplyViolation("Driving on the wrong side", 2);
        }
        else if (!roadDetector.IsOnRoad
            || (vehicleBody == null || vehicleBody.linearVelocity.sqrMagnitude > 0.25f))
            wrongWayViolationActive = false;
    }

    private void CheckFallingOffRoad()
    {
        if (vehicleBody == null)
            return;

        float lowestRoadHeight;
        if (IsBelowSelectedLevelRoads(out lowestRoadHeight))
        {
            LogFallingOffRoadGameOver("below active road colliders", lowestRoadHeight);
            TriggerGameOver();
            return;
        }

        if (roadDetector == null)
        {
            offRoadGameOverTimer = 0f;
            return;
        }

        if (!roadDetector.HasFreshScan)
        {
            offRoadGameOverTimer = 0f;
            return;
        }

        if (roadDetector.IsOnRoad)
        {
            offRoadGameOverTimer = 0f;
            return;
        }

        offRoadGameOverTimer += Time.deltaTime;
        if (offRoadGameOverTimer >= OffRoadGameOverGraceSeconds)
        {
            LogFallingOffRoadGameOver("off-road grace timer expired", lowestRoadHeight);
            TriggerGameOver();
        }
    }

    private bool IsBelowSelectedLevelRoads(out float lowestRoadHeight)
    {
        RoadNetworkGraph activeGraph =
            selectedLevel == 2 ? level2Graph : level1Graph;
        lowestRoadHeight = float.PositiveInfinity;
        if (activeGraph == null)
            return false;

        IReadOnlyList<RoadSegment> roads = activeGraph.Roads;
        Vector3 playerPosition = vehicleBody.position;
        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            MeshCollider surface = road == null ? null : road.RoadSurface;
            if (surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy)
                continue;

            Bounds surfaceBounds = surface.bounds;
            float horizontalMargin = 2f;
            if (playerPosition.x < surfaceBounds.min.x - horizontalMargin
                || playerPosition.x > surfaceBounds.max.x + horizontalMargin
                || playerPosition.z < surfaceBounds.min.z - horizontalMargin
                || playerPosition.z > surfaceBounds.max.z + horizontalMargin)
            {
                continue;
            }

            Ray downwardRay = new Ray(
                new Vector3(
                    playerPosition.x,
                    surfaceBounds.max.y + 100f,
                    playerPosition.z),
                Vector3.down);
            RaycastHit hit;
            if (!surface.Raycast(downwardRay, out hit, 500f))
                continue;

            lowestRoadHeight = Mathf.Min(lowestRoadHeight, hit.point.y);
        }

        return !float.IsPositiveInfinity(lowestRoadHeight)
            && vehicleBody.position.y < lowestRoadHeight - FallBelowRoadMargin;
    }

    private void LogFallingOffRoadGameOver(string branch, float lowestRoadHeight)
    {
        RoadNetworkGraph activeGraph =
            selectedLevel == 2 ? level2Graph : level1Graph;
        string lowestHeight = float.IsPositiveInfinity(lowestRoadHeight)
            ? "unavailable"
            : lowestRoadHeight.ToString("F2");
        string networkName = activeGraph == null ? "unavailable" : activeGraph.name;
        string detectorOnRoad = roadDetector == null
            ? "unavailable"
            : roadDetector.IsOnRoad.ToString();

        Debug.LogWarning(
            "CheckFallingOffRoad triggered Game Over (" + branch
            + "): playerY=" + vehicleBody.position.y.ToString("F2")
            + ", lowestRoadColliderY=" + lowestHeight
            + ", selectedNetwork=" + networkName
            + ", detectorIsOnRoad=" + detectorOnRoad
            + ", offRoadTimer=" + offRoadGameOverTimer.ToString("F2") + "s.",
            this);
    }

    private void TriggerGameOver()
    {
        if (state != DemoGameState.Playing)
            return;

        SetState(DemoGameState.GameOver);
    }

    private void CheckSpeedLimit()
    {
        if (selectedLevel == 1
            || vehicleController == null)
            return;

        int limit = GetEffectiveSpeedLimit();
        if (limit <= 0)
            return;

        bool exceedingLimit = limit > 0 && vehicleController.SpeedKph > limit + 5f;
        if (!exceedingLimit)
        {
            speedViolationActive = false;
            return;
        }

        if (!speedViolationActive)
        {
            speedViolationActive = true;
            ApplyViolation("Slightly exceeding speed limit", 1);
        }
    }

    private int GetEffectiveSpeedLimit()
    {
        if (selectedLevel == 2)
            return Level2SpeedLimitKph;

        if (roadDetector == null || roadDetector.CurrentRoad == null)
            return 0;
        return roadDetector.CurrentRoad.SpeedLimitKph;
    }

    private void SetLimitCardVisible(bool visible)
    {
        if (limitText == null)
            return;

        Transform card = limitText.transform.parent;
        if (card != null)
            card.gameObject.SetActive(visible);
    }

    private void CheckMissionCompletion()
    {
        if (missionDestination == null || vehicleController == null)
            return;

        float distance = Vector3.Distance(
            vehicleController.transform.position,
            missionDestination.position);

        bool onRoad = roadDetector == null || roadDetector.IsOnRoad;
        if (distance <= 12f && onRoad && score > 0)
            CompleteMission();
    }

    public void OnLevel1FinishLineEntered(VehicleController entrant)
    {
        if (state != DemoGameState.Playing || selectedLevel != 1
            || entrant == null || entrant != vehicleController)
            return;

        if (score <= 0)
            TriggerGameOver();
        else
            CompleteMission();
    }

    public void OnLevel2FinishLineEntered(VehicleController entrant)
    {
        if (state != DemoGameState.Playing || selectedLevel != 2
            || entrant == null || entrant != vehicleController)
            return;

        if (score <= 0)
            TriggerGameOver();
        else
            CompleteMission();
    }

    private void OnVehicleCollision(Collision collision)
    {
        AITrafficVehicle aiVehicle = GetAITrafficVehicle(collision);
        if (aiVehicle != null)
        {
            HandleAIVehicleCollisionEnter(aiVehicle, collision);
            return;
        }

        if (state != DemoGameState.Playing || collisionCooldown > 0f
            || collision.collider == null
            || collision.collider.GetComponentInParent<VehicleController>() == null)
            return;

        collisionCooldown = 2f;
        ApplyViolation("Collision with another vehicle", 3);
    }

    private void OnVehicleCollisionExit(Collision collision)
    {
        AITrafficVehicle aiVehicle = GetAITrafficVehicle(collision);
        if (aiVehicle == null)
            return;

        HashSet<AIVehicleContact> contacts;
        if (!activeAIVehicleContacts.TryGetValue(aiVehicle, out contacts))
            return;

        contacts.Remove(GetAIVehicleContact(collision));
        if (contacts.Count == 0)
        {
            activeAIVehicleContacts.Remove(aiVehicle);
            aiCollisionCooldowns.Remove(aiVehicle);
        }
    }

    private void HandleAIVehicleCollisionEnter(
        AITrafficVehicle aiVehicle,
        Collision collision)
    {
        HashSet<AIVehicleContact> contacts;
        if (!activeAIVehicleContacts.TryGetValue(aiVehicle, out contacts))
        {
            contacts = new HashSet<AIVehicleContact>();
            activeAIVehicleContacts.Add(aiVehicle, contacts);
        }

        AIVehicleContact contact = GetAIVehicleContact(collision);
        if (!contacts.Add(contact))
            return;

        float cooldownUntil;
        if (state != DemoGameState.Playing
            || (aiCollisionCooldowns.TryGetValue(aiVehicle, out cooldownUntil)
                && Time.time < cooldownUntil))
            return;

        ReportAIVehicleCollisionViolation();
        aiCollisionCooldowns[aiVehicle] =
            Time.time + AIVehicleCollisionCooldownSeconds;
    }

    private static AIVehicleContact GetAIVehicleContact(Collision collision)
    {
        Collider playerCollider = null;
        Collider aiCollider = collision.collider;
        if (collision.contactCount > 0)
        {
            ContactPoint contact = collision.GetContact(0);
            bool thisIsAI = contact.thisCollider != null
                && contact.thisCollider.GetComponentInParent<AITrafficVehicle>() != null;
            bool otherIsAI = contact.otherCollider != null
                && contact.otherCollider.GetComponentInParent<AITrafficVehicle>() != null;
            if (thisIsAI)
            {
                aiCollider = contact.thisCollider;
                playerCollider = contact.otherCollider;
            }
            else if (otherIsAI)
            {
                aiCollider = contact.otherCollider;
                playerCollider = contact.thisCollider;
            }
        }

        return new AIVehicleContact(playerCollider, aiCollider);
    }

    private static AITrafficVehicle GetAITrafficVehicle(Collision collision)
    {
        if (collision == null)
            return null;
        if (collision.collider != null)
        {
            AITrafficVehicle vehicle =
                collision.collider.GetComponentInParent<AITrafficVehicle>();
            if (vehicle != null)
                return vehicle;
        }
        if (collision.contactCount > 0)
        {
            ContactPoint contact = collision.GetContact(0);
            if (contact.thisCollider != null)
            {
                AITrafficVehicle vehicle =
                    contact.thisCollider.GetComponentInParent<AITrafficVehicle>();
                if (vehicle != null)
                    return vehicle;
            }
            if (contact.otherCollider != null)
                return contact.otherCollider.GetComponentInParent<AITrafficVehicle>();
        }
        return null;
    }

    private void ApplyViolation(string message, int deduction)
    {
        trafficViolations++;
        score = Mathf.Max(0, score - deduction);
        violationFeedback = message;
        violationDetails.Add(message + " (-" + deduction.ToString() + ")");
        UpdateHud();
        if (score == 0)
            TriggerGameOver();
    }

    public void ReportBarrierCollisionViolation()
    {
        if (state != DemoGameState.Playing || barrierCollisionCooldown > 0f)
            return;

        barrierCollisionCooldown = 2f;
        ApplyViolation("Collision with barrier", 3);
    }

    public void ReportAIVehicleCollisionViolation()
    {
        if (state != DemoGameState.Playing
            || Time.time < aiVehicleViolationCooldownUntil)
            return;

        aiVehicleViolationCooldownUntil =
            Time.time + AIVehicleCollisionCooldownSeconds;
        ApplyViolation("Collision with another vehicle", 3);
    }

    public void ReportRedLightViolation()
    {
        if (state != DemoGameState.Playing)
            return;

        ApplyViolation("Running a red light", 2);
    }

    public void ReportNoTurnSignViolation(bool prohibitsLeftTurn)
    {
        if (state != DemoGameState.Playing)
            return;

        string direction = prohibitsLeftTurn ? "left" : "right";
        ApplyViolation(
            "No turn " + direction + " sign violated. Turn back.",
            2);
    }

    public void ReportYellowLightWarning()
    {
        if (state != DemoGameState.Playing)
            return;

        violationFeedback = "Yellow light! Proceed with caution.";
    }

    private void CompleteMission()
    {
        if (state != DemoGameState.Playing || score <= 0)
            return;

        if (selectedLevel == 1)
        {
            level1Completed = true;
            PlayerPrefs.SetInt(Level1CompletionKey, 1);
            PlayerPrefs.Save();
            UpdateLevel2Lock();
        }

        SetState(DemoGameState.MissionCompleted);
    }

    private void UpdateResults(DemoGameState resultState)
    {
        if (resultsTitleText != null)
            resultsTitleText.text = resultState == DemoGameState.GameOver
                ? "GAME OVER"
                : "MISSION COMPLETED";
        if (resultsRestartButtonText != null)
            resultsRestartButtonText.text = "REPLAY LEVEL " + selectedLevel.ToString();
        if (resultsNextLevelButton != null)
        {
            resultsNextLevelButton.gameObject.SetActive(
                resultState == DemoGameState.MissionCompleted
                && selectedLevel == 1
                && score > StartingScore / 2f
                && level2Graph != null);
        }
        if (resultsScoreText != null)
            resultsScoreText.text = "Final score: " + score.ToString()
                + "/" + StartingScore.ToString();
        if (resultsViolationsText != null)
            resultsViolationsText.text = "Total violations: " + trafficViolations.ToString();
        if (resultsTimeText != null)
            resultsTimeText.text = "Mission time: " + missionElapsed.ToString("F1") + " s";
        if (resultsDetailsText != null)
        {
            resultsDetailsText.text = violationDetails.Count == 0
                ? "No violations"
                : string.Join("\n", violationDetails.ToArray());
        }
    }

    private void CreateUi()
    {
        EnsureCanvas();

        mainMenuPanel = CreateFullPanel("MainMenu", canvas.transform);
        CreateText(mainMenuPanel.transform, "MainMenuTitle",
            "TRAFFIC SAFETY \nMINI-GAME", 68f,
            new Vector2(0.5f, 0.72f), new Vector2(0.75f, 0.88f),
            TextAlignmentOptions.Center);
        selectedLevelText = CreateText(mainMenuPanel.transform, "SelectedLevelText",
            "SELECT A LEVEL", 34f,
            new Vector2(0.5f, 0.62f), new Vector2(0.68f, 0.70f),
            TextAlignmentOptions.Center);
        Button level1Button = CreateButton(mainMenuPanel.transform, "Level1Button",
            "LEVEL 1", new Vector2(0.30f, 0.45f),
            new Vector2(0.48f, 0.55f), () => SelectLevel(1));
        level2Button = CreateButton(mainMenuPanel.transform, "Level2Button",
            "LEVEL 2", new Vector2(0.52f, 0.45f),
            new Vector2(0.70f, 0.55f), () => SelectLevel(2));
        Button startGameButton = CreateButton(mainMenuPanel.transform, "StartGameButton",
            "START SELECTED LEVEL", new Vector2(0.34f, 0.31f),
            new Vector2(0.66f, 0.39f), StartBriefing);
        CreateButton(mainMenuPanel.transform, "ExitGameButton",
            "EXIT GAME", new Vector2(0.38f, 0.19f),
            new Vector2(0.62f, 0.27f), ExitGame);
        mainMenuButtons = new[] { level1Button, level2Button, startGameButton };
        UpdateLevel2Lock();

        briefingPanel = CreateFullPanel("MissionBriefing", canvas.transform);
        briefingPanel.SetActive(false);
        CreateText(briefingPanel.transform, "BriefingTitle",
            "MISSION BRIEFING", 60f,
            new Vector2(0.5f, 0.72f), new Vector2(0.78f, 0.84f),
            TextAlignmentOptions.Center);
        briefingText = CreateText(briefingPanel.transform, "BriefingText",
            "Mission: Beginner City Driving\n\nDrive through the Level 1 road and reach the destination safely.\n" +
            "Controls: W/S accelerate and brake, A/D steer, Space handbrake, R reset.\n" +
            "Use Escape to pause.",
            30f,
            new Vector2(0.18f, 0.38f), new Vector2(0.82f, 0.66f),
            TextAlignmentOptions.Center);
        CreateButton(briefingPanel.transform, "BeginMissionButton",
            "BEGIN MISSION", new Vector2(0.38f, 0.23f),
            new Vector2(0.62f, 0.31f), BeginMission);

        hudPanel = CreateHud();
        hudPanel.SetActive(false);

        pausePanel = CreateFullPanel("PauseMenu", canvas.transform);
        pausePanel.SetActive(false);
        CreateText(pausePanel.transform, "PauseTitle", "PAUSED", 68f,
            new Vector2(0.5f, 0.68f), new Vector2(0.72f, 0.78f),
            TextAlignmentOptions.Center);
        CreateButton(pausePanel.transform, "ResumeButton", "RESUME",
            new Vector2(0.38f, 0.52f), new Vector2(0.62f, 0.60f),
            ResumeMission);
        CreateButton(pausePanel.transform, "PauseRestartButton", "RESTART",
            new Vector2(0.38f, 0.40f), new Vector2(0.62f, 0.48f),
            RestartMission);
        CreateButton(pausePanel.transform, "PauseMenuButton", "MAIN MENU",
            new Vector2(0.38f, 0.28f), new Vector2(0.62f, 0.36f),
            ShowMainMenu);

        resultsPanel = CreateFullPanel("Results", canvas.transform);
        resultsPanel.SetActive(false);
        resultsTitleText = CreateText(resultsPanel.transform, "ResultsTitle", "MISSION COMPLETED", 58f,
            new Vector2(0.5f, 0.72f), new Vector2(0.78f, 0.84f),
            TextAlignmentOptions.Center);
        resultsScoreText = CreateText(resultsPanel.transform, "ResultsScore",
            "Final score: 0/12", 38f,
            new Vector2(0.30f, 0.62f), new Vector2(0.70f, 0.69f),
            TextAlignmentOptions.Center);
        resultsViolationsText = CreateText(resultsPanel.transform, "ResultsViolations",
            "Total violations: 0", 34f,
            new Vector2(0.30f, 0.55f), new Vector2(0.70f, 0.62f),
            TextAlignmentOptions.Center);
        resultsTimeText = CreateText(resultsPanel.transform, "ResultsTime",
            "Mission time: 0.0 s", 34f,
            new Vector2(0.30f, 0.48f), new Vector2(0.70f, 0.55f),
            TextAlignmentOptions.Center);
        resultsDetailsText = CreateText(resultsPanel.transform, "ResultsDetails",
            "No violations", 24f,
            new Vector2(0.20f, 0.28f), new Vector2(0.80f, 0.45f),
            TextAlignmentOptions.Center);
        resultsDetailsText.textWrappingMode = TextWrappingModes.Normal;
        resultsRestartButton = CreateButton(
            resultsPanel.transform,
            "ResultsRestartButton",
            "REPLAY LEVEL",
            new Vector2(0.14f, 0.11f),
            new Vector2(0.37f, 0.21f),
            RestartMission);
        resultsRestartButtonText =
            resultsRestartButton.GetComponentInChildren<TextMeshProUGUI>();
        resultsNextLevelButton = CreateButton(
            resultsPanel.transform,
            "ResultsNextLevelButton",
            "PLAY LEVEL 2",
            new Vector2(0.385f, 0.11f),
            new Vector2(0.615f, 0.21f),
            StartNextLevel);
        resultsNextLevelButton.gameObject.SetActive(false);
        CreateButton(resultsPanel.transform, "ResultsMenuButton", "MAIN MENU",
            new Vector2(0.63f, 0.11f), new Vector2(0.86f, 0.21f),
            ShowMainMenu);
    }

    private void EnsureCanvas()
    {
        canvas = GetComponentInChildren<Canvas>();
        if (canvas != null)
            return;

        GameObject root = new GameObject("DemoGameCanvas");
        root.transform.SetParent(transform, false);
        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();
    }

    private GameObject CreateFullPanel(string name, Transform parent)
    {
        GameObject panel = new GameObject(name);
        panel.transform.SetParent(parent, false);

        RectTransform rect = panel.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Image image = panel.AddComponent<Image>();
        image.color = new Color(0.09f, 0.18f, 0.30f, 0.96f);
        image.raycastTarget = true;
        Outline panelOutline = panel.AddComponent<Outline>();
        panelOutline.effectColor = new Color(1f, 0.78f, 0.20f, 1f);
        panelOutline.effectDistance = new Vector2(8f, -8f);
        return panel;
    }

    private GameObject CreateHud()
    {
        GameObject panel = new GameObject("Hud");
        panel.transform.SetParent(canvas.transform, false);

        RectTransform rect = panel.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        speedText = CreateHudCardText(panel.transform, "SpeedText", "Speed: 0 km/h", 34f,
            new Vector2(0.02f, 0.86f), new Vector2(0.18f, 0.94f),
            TextAlignmentOptions.Left, new Color(0.08f, 0.42f, 0.74f, 0.92f));
        limitText = CreateHudCardText(panel.transform, "LimitText", "Limit: Not configured", 30f,
            new Vector2(0.02f, 0.78f), new Vector2(0.20f, 0.86f),
            TextAlignmentOptions.Left, new Color(0.95f, 0.48f, 0.12f, 0.92f));
        scoreText = CreateHudCardText(panel.transform, "ScoreText", "Score: 12/12", 30f,
            new Vector2(0.80f, 0.86f), new Vector2(0.98f, 0.94f),
            TextAlignmentOptions.Right, new Color(0.12f, 0.56f, 0.34f, 0.92f));
        violationText = CreateHudCardText(panel.transform, "ViolationText", "Violations: 0", 30f,
            new Vector2(0.80f, 0.78f), new Vector2(0.98f, 0.86f),
            TextAlignmentOptions.Right, new Color(0.73f, 0.18f, 0.18f, 0.92f));
        targetText = CreateHudCardText(panel.transform, "TargetText", "Destination: --", 30f,
            new Vector2(0.35f, 0.86f), new Vector2(0.65f, 0.94f),
            TextAlignmentOptions.Center, new Color(0.18f, 0.32f, 0.64f, 0.92f));
        feedbackText = CreateHudCardText(panel.transform, "FeedbackText", "No violations", 28f,
            new Vector2(0.30f, 0.08f), new Vector2(0.70f, 0.16f),
            TextAlignmentOptions.Center, new Color(0.20f, 0.20f, 0.48f, 0.92f));
        return panel;
    }

    private TextMeshProUGUI CreateText(
        Transform parent,
        string name,
        string text,
        float fontSize,
        Vector2 anchorMin,
        Vector2 anchorMax,
        TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(name);
        textObject.transform.SetParent(parent, false);

        RectTransform rect = textObject.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        TextMeshProUGUI tmp = textObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font == null)
            font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
        tmp.font = font;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = new Color(1f, 0.97f, 0.82f);
        tmp.alignment = alignment;
        tmp.fontStyle = FontStyles.Bold;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        Outline textOutline = textObject.AddComponent<Outline>();
        textOutline.effectColor = new Color(0.05f, 0.10f, 0.18f, 1f);
        textOutline.effectDistance = new Vector2(2f, -2f);
        Shadow textShadow = textObject.AddComponent<Shadow>();
        textShadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
        textShadow.effectDistance = new Vector2(4f, -4f);
        return tmp;
    }

    private TextMeshProUGUI CreateHudCardText(
        Transform parent,
        string name,
        string text,
        float fontSize,
        Vector2 anchorMin,
        Vector2 anchorMax,
        TextAlignmentOptions alignment,
        Color cardColor)
    {
        GameObject cardObject = new GameObject(name + "_Card");
        cardObject.transform.SetParent(parent, false);

        RectTransform cardRect = cardObject.AddComponent<RectTransform>();
        cardRect.anchorMin = anchorMin;
        cardRect.anchorMax = anchorMax;
        cardRect.offsetMin = Vector2.zero;
        cardRect.offsetMax = Vector2.zero;

        Image cardImage = cardObject.AddComponent<Image>();
        cardImage.color = cardColor;
        cardImage.raycastTarget = false;

        Outline cardOutline = cardObject.AddComponent<Outline>();
        cardOutline.effectColor = new Color(1f, 0.84f, 0.30f, 1f);
        cardOutline.effectDistance = new Vector2(3f, -3f);

        TextMeshProUGUI label = CreateText(
            cardObject.transform,
            name,
            text,
            fontSize,
            Vector2.zero,
            Vector2.one,
            alignment);

        RectTransform labelRect = label.rectTransform;
        labelRect.offsetMin = new Vector2(12f, 4f);
        labelRect.offsetMax = new Vector2(-12f, -4f);
        return label;
    }

    private Button CreateButton(
        Transform parent,
        string name,
        string text,
        Vector2 anchorMin,
        Vector2 anchorMax,
        UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = new GameObject(name);
        buttonObject.transform.SetParent(parent, false);

        RectTransform rect = buttonObject.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Image image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.12f, 0.46f, 0.78f, 1f);
        Outline buttonOutline = buttonObject.AddComponent<Outline>();
        buttonOutline.effectColor = new Color(1f, 0.78f, 0.18f, 1f);
        buttonOutline.effectDistance = new Vector2(5f, -5f);
        Shadow buttonShadow = buttonObject.AddComponent<Shadow>();
        buttonShadow.effectColor = new Color(0.04f, 0.08f, 0.14f, 0.75f);
        buttonShadow.effectDistance = new Vector2(7f, -7f);

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        TextMeshProUGUI label = CreateText(
            buttonObject.transform,
            name + "_Text",
            text,
            32f,
            Vector2.zero,
            Vector2.one,
            TextAlignmentOptions.Center);
        return button;
    }
}
