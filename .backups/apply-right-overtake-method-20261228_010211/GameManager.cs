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
    private float missionElapsed;
    private float missionStartTime;
    private float collisionCooldown;
    private float offRoadGameOverTimer;
    private bool offRoadViolationActive;
    private bool wrongWayViolationActive;
    private bool speedViolationActive;
    private readonly Dictionary<AITrafficVehicle, HashSet<AIVehicleContact>>
        activeAIVehicleContacts = new Dictionary<AITrafficVehicle, HashSet<AIVehicleContact>>();
    private readonly Dictionary<AITrafficVehicle, float> aiCollisionCooldowns =
        new Dictionary<AITrafficVehicle, float>();
    private readonly Dictionary<AITrafficVehicle, OvertakeObservation>
        overtakeObservations = new Dictionary<AITrafficVehicle, OvertakeObservation>();
    private readonly List<AITrafficVehicle> staleOvertakeVehicles =
        new List<AITrafficVehicle>();
    private readonly Dictionary<AITrafficVehicle, float>
        nextOvertakeVehicleDiagnosticTime =
            new Dictionary<AITrafficVehicle, float>();
    private readonly List<string> violationDetails = new List<string>();
    private const int StartingScore = 12;
    private const float OffRoadGameOverGraceSeconds = 1.5f;
    private const float FallBelowRoadMargin = 5f;
    private const float OvertakeCheckInterval = 0.12f;
    private const float MinimumPlayerOvertakeSpeed = 1.5f;
    private const float MinimumAIVehicleOvertakeSpeed = 1f;
    private const float OvertakeDirectionAlignment = 0.8f;
    private const float OvertakeRoadAlignment = 0.65f;
    private const float OvertakePassMargin = 0.5f;
    private const float OvertakeRightSideMargin = 0.8f;
    private const float OvertakeMaximumLongitudinalDistance = 20f;
    private const float OvertakeMaximumLateralDistance = 9f;
    private const float OvertakeJunctionClearance = 14f;
    private const int RightSideOvertakeViolationDeduction = 3;
    private const float MinimumOvertakeRelativeSpeed = 0.5f;
    private int score = StartingScore;
    private int trafficViolations;
    private string violationFeedback = "No violations";
    private float nextOvertakeCheckTime;
    private float nextOvertakeDiagnosticTime;
    private float nextOvertakeGateDiagnosticTime;
    private float nextOvertakeRoadDiagnosticTime;
    private float nextPlayerProjectionDiagnosticTime;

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
    private int selectedLevel;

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

    private sealed class OvertakeObservation
    {
        public RoadSegment Road;
        public Vector3 RoadForward;
        public float PreviousLongitudinal;
        public float PreviousLateral;
        public bool PassCompleted;
        public bool ApproachConfirmed;

        public OvertakeObservation(
            RoadSegment road,
            Vector3 roadForward,
            float longitudinal,
            float lateral)
        {
            Road = road;
            RoadForward = roadForward;
            PreviousLongitudinal = longitudinal;
            PreviousLateral = lateral;
        }
    }

    public DemoGameState State { get { return state; } }
    public int Score { get { return score; } }
    public int TrafficViolations { get { return trafficViolations; } }
    public int SelectedLevel { get { return selectedLevel; } }

    private void Awake()
    {
        ResolveReferences();
        ConfigureNoTurnSignTriggers();
        ConfigureLevel1FinishEndpoint();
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

        missionDestination = FindNamedTransform("Point_04");
        if (missionDestination == null)
            missionDestination = FindNamedTransform("Destination_B");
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
            CheckRightSideOvertaking();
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

        mainMenuPanel.SetActive(false);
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
        offRoadGameOverTimer = 0f;
        offRoadViolationActive = false;
        wrongWayViolationActive = false;
        speedViolationActive = false;
        activeAIVehicleContacts.Clear();
        aiCollisionCooldowns.Clear();
        overtakeObservations.Clear();
        nextOvertakeVehicleDiagnosticTime.Clear();
        nextOvertakeCheckTime = Time.time;
        nextOvertakeDiagnosticTime = Time.time;
        nextOvertakeGateDiagnosticTime = Time.time;
        nextOvertakeRoadDiagnosticTime = Time.time;
        nextPlayerProjectionDiagnosticTime = Time.time;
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
            Transform destination = FindNamedTransform("Destination_B");

            if (level2Graph != null)
            {
                missionStart = level2Spawn;
                missionDestination = destination;
                if (missionDestination == null)
                    missionDestination = FindGraphJunction(level2Graph, "L2_DESTINATION");
            }

        }
        else
        {
            missionStart = FindNamedTransform("VehicleSpawn_Level1");
            missionDestination = FindNamedTransform("Point_04");
            if (missionStart == null)
                missionStart = FindNamedTransform("Point_01");
        }

        if (!ApplySelectedLevelReset())
            return;

        Physics.SyncTransforms();
        if (roadDetector != null)
            roadDetector.ScanNow();
        if (limitText != null)
            limitText.gameObject.SetActive(selectedLevel != 1);

        briefingPanel.SetActive(false);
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

    public void SelectLevel(int level)
    {
        if (state != DemoGameState.MainMenu)
            return;

        selectedLevel = level == 2 ? 2 : 1;
        if (selectedLevelText != null)
        {
            selectedLevelText.text = selectedLevel == 1
                ? "LEVEL 1 SELECTED"
                : "LEVEL 2 SELECTED";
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

        mainMenuPanel.SetActive(nextState == DemoGameState.MainMenu);
        briefingPanel.SetActive(false);
        hudPanel.SetActive(nextState == DemoGameState.Playing || nextState == DemoGameState.Paused);
        pausePanel.SetActive(nextState == DemoGameState.Paused);
        resultsPanel.SetActive(
            nextState == DemoGameState.MissionCompleted || nextState == DemoGameState.GameOver);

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
        if (resultsPanel.activeSelf)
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
        scoreText.text = "Score: " + score.ToString() + "/" + StartingScore.ToString();
        violationText.text = "Violations: " + trafficViolations.ToString();
        feedbackText.text = violationFeedback;

        if (vehicleController == null)
            return;

        speedText.text = "Speed: " + Mathf.RoundToInt(vehicleController.SpeedKph).ToString() + " km/h";

        bool showSpeedLimit = selectedLevel != 1;
        limitText.gameObject.SetActive(showSpeedLimit);
        if (showSpeedLimit)
        {
            int limit = 0;
            if (roadDetector != null && roadDetector.CurrentRoad != null)
                limit = roadDetector.CurrentRoad.SpeedLimitKph;
            limitText.text = limit > 0
                ? "Limit: " + limit.ToString() + " km/h"
                : "Limit: Not configured";
        }

        if (missionDestination != null)
        {
            float distance = Vector3.Distance(
                vehicleController.transform.position,
                missionDestination.position);
            targetText.text = "Destination: " +
                Mathf.Max(0f, distance).ToString("F0") + " m";
        }
        else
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
        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            MeshCollider surface = road == null ? null : road.RoadSurface;
            if (surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy)
                continue;

            lowestRoadHeight = Mathf.Min(lowestRoadHeight, surface.bounds.min.y);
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
            || roadDetector == null || roadDetector.CurrentRoad == null
            || vehicleController == null || roadDetector.CurrentRoad.SpeedLimitKph <= 0)
            return;

        int limit = roadDetector.CurrentRoad.SpeedLimitKph;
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

    private void CheckRightSideOvertaking()
    {
        if (Time.time < nextOvertakeCheckTime)
            return;

        nextOvertakeCheckTime = Time.time + OvertakeCheckInterval;
        AITrafficVehicle[] traffic =
            FindObjectsByType<AITrafficVehicle>(FindObjectsSortMode.None);
        RoadNetworkGraph activeGraph =
            selectedLevel == 2 ? level2Graph : level1Graph;
        if (roadDetector != null
            && activeGraph != null
            && roadDetector.ActiveNetwork != activeGraph)
        {
            roadDetector.SetNetwork(activeGraph);
        }
        if (roadDetector != null
            && activeGraph != null
            && !roadDetector.HasFreshScan)
        {
            roadDetector.ScanNow();
        }
        RoadSegment road = roadDetector == null ? null : roadDetector.CurrentRoad;
        Vector3 diagnosticPlayerPosition = vehicleBody == null
            ? Vector3.zero
            : vehicleBody.position;
        Vector3 diagnosticPlayerVelocity = vehicleBody == null
            ? Vector3.zero
            : Vector3.ProjectOnPlane(vehicleBody.linearVelocity, Vector3.up);
        if (Time.time >= nextOvertakeDiagnosticTime)
        {
            nextOvertakeDiagnosticTime = Time.time + 1f;
            Debug.Log(
                "[OvertakeDiag] detection running; state=" + state
                + ", level=" + selectedLevel
                + ", active AI found=" + traffic.Length
                + ", playerPosition=" + diagnosticPlayerPosition.ToString("F2")
                + ", playerVelocity=" + diagnosticPlayerVelocity.ToString("F2")
                + ", detectorOnRoad="
                + (roadDetector == null ? "missing" : roadDetector.IsOnRoad.ToString())
                + ", detectorRoad="
                + (road == null ? "missing" : road.name)
                + ", detectorNetwork="
                + (roadDetector == null || roadDetector.ActiveNetwork == null
                    ? "missing"
                    : roadDetector.ActiveNetwork.NetworkId)
                + ", detectorFreshScan="
                + (roadDetector == null ? "missing" : roadDetector.HasFreshScan.ToString()));
        }

        if (activeGraph == null || vehicleBody == null
            || vehicleController == null
            || (roadDetector != null && !roadDetector.IsOnRoad
                && road == null))
        {
            LogOvertakeGateRejection(
                "player setup rejected: graph=" + (activeGraph != null)
                + ", body=" + (vehicleBody != null)
                + ", controller=" + (vehicleController != null)
                + ", detectorOffRoadWithoutRoad="
                + (roadDetector != null && !roadDetector.IsOnRoad && road == null));
            overtakeObservations.Clear();
            return;
        }

        IReadOnlyList<RoadSegment> roads = activeGraph.Roads;
        Vector3 playerPosition = vehicleBody.position;
        float nearestPlayerDistanceSquared = float.PositiveInfinity;
        RoadSegment nearestRoad = null;
        RoadProjection nearestPlayerProjection = default(RoadProjection);
        bool logPlayerProjection =
            Time.time >= nextPlayerProjectionDiagnosticTime;
        if (logPlayerProjection)
            nextPlayerProjectionDiagnosticTime = Time.time + 1f;
        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment candidate = roads[i];
            if (candidate == null)
            {
                if (logPlayerProjection)
                    Debug.Log("[PlayerProjectionDiag] candidate null");
                continue;
            }

            RoadProjection candidateProjection;
            if (!candidate.TryProject(playerPosition, out candidateProjection))
            {
                if (logPlayerProjection)
                {
                    Debug.Log(
                        "[PlayerProjectionDiag] " + candidate.name
                        + " rejected: TryProject=false"
                        + ", centerlinePoints="
                        + candidate.CenterlinePoints.Count);
                }
                continue;
            }
            if (candidateProjection.lateralDistance
                > candidate.RoadWidth * 0.5f + 1f)
            {
                if (logPlayerProjection)
                {
                    Debug.Log(
                        "[PlayerProjectionDiag] " + candidate.name
                        + " rejected: lateralDistance="
                        + candidateProjection.lateralDistance.ToString("F2")
                        + ", limit="
                        + (candidate.RoadWidth * 0.5f + 1f).ToString("F2")
                        + ", projectedPoint="
                        + candidateProjection.nearestPoint.ToString("F2"));
                }
                continue;
            }

            float distanceSquared =
                candidateProjection.lateralDistance
                * candidateProjection.lateralDistance;
            if (distanceSquared < nearestPlayerDistanceSquared)
            {
                nearestPlayerDistanceSquared = distanceSquared;
                nearestRoad = candidate;
                nearestPlayerProjection = candidateProjection;
                if (logPlayerProjection)
                {
                    Debug.Log(
                        "[PlayerProjectionDiag] " + candidate.name
                        + " accepted: projectedPoint="
                        + candidateProjection.nearestPoint.ToString("F2")
                        + ", lateralDistance="
                        + candidateProjection.lateralDistance.ToString("F2")
                        + ", roadWidth="
                        + candidate.RoadWidth.ToString("F2"));
                }
            }
        }

        road = nearestRoad;
        bool roadBelongsToLevel = road != null;

        Vector3 playerVelocity = Vector3.ProjectOnPlane(
            vehicleBody.linearVelocity,
            Vector3.up);
        RoadProjection playerProjection = nearestPlayerProjection;
        if (!roadBelongsToLevel || road == null
            || playerVelocity.sqrMagnitude
                < MinimumPlayerOvertakeSpeed * MinimumPlayerOvertakeSpeed
            || Vector3.Dot(
                playerVelocity.normalized,
                vehicleController.transform.forward) < OvertakeRoadAlignment
            || playerProjection.lateralDistance > road.RoadWidth * 0.5f + 1f
            || IsNearJunction(activeGraph, playerPosition))
        {
            RoadProjection diagnosticProjection = default(RoadProjection);
            bool diagnosticProjectionValid = road != null
                && road.TryProject(playerPosition, out diagnosticProjection);
            float diagnosticForwardAlignment = Vector3.Dot(
                playerVelocity.normalized,
                vehicleController.transform.forward);
            LogOvertakeGateRejection(
                "player eligibility rejected: roadBelongs=" + roadBelongsToLevel
                + ", road=" + (road == null ? "missing" : road.name)
                + ", playerSpeed=" + playerVelocity.magnitude.ToString("F2")
                + ", minSpeed=" + MinimumPlayerOvertakeSpeed.ToString("F2")
                + ", forwardAlignment=" + diagnosticForwardAlignment.ToString("F2")
                + ", projectionValid=" + diagnosticProjectionValid
                + ", lateralDistance="
                + (diagnosticProjectionValid
                    ? diagnosticProjection.lateralDistance.ToString("F2")
                    : "unavailable")
                + ", nearJunction=" + IsNearJunction(activeGraph, playerPosition));
            overtakeObservations.Clear();
            return;
        }

        Vector3 playerDirection = playerVelocity.normalized;
        Vector3 roadTangent = Vector3.ProjectOnPlane(
            playerProjection.tangent,
            Vector3.up).normalized;
        float playerRoadAlignment = Vector3.Dot(roadTangent, playerDirection);
        if (roadTangent.sqrMagnitude < 0.001f
            || Mathf.Abs(playerRoadAlignment) < OvertakeRoadAlignment)
        {
            LogOvertakeGateRejection(
                "player road alignment rejected: tangent="
                + roadTangent.ToString("F2")
                + ", alignment=" + playerRoadAlignment.ToString("F2")
                + ", minimum=" + OvertakeRoadAlignment.ToString("F2"));
            overtakeObservations.Clear();
            return;
        }

        Vector3 roadForward = playerRoadAlignment < 0f
            ? -roadTangent
            : roadTangent;
        Vector3 roadRight =
            Vector3.Cross(Vector3.up, roadForward).normalized;
        float playerSpeed = playerVelocity.magnitude;
        if (Time.time >= nextOvertakeRoadDiagnosticTime)
        {
            nextOvertakeRoadDiagnosticTime = Time.time + 1f;
            Debug.Log(
                "[OvertakeDiag] road basis valid; road=" + road.name
                + ", tangent=" + roadTangent.ToString("F2")
                + ", roadForward=" + roadForward.ToString("F2")
                + ", roadRight=" + roadRight.ToString("F2")
                + ", playerRoadAlignment=" + playerRoadAlignment.ToString("F2"));
        }

        for (int i = 0; i < traffic.Length; i++)
        {
            AITrafficVehicle aiVehicle = traffic[i];
            if (aiVehicle == null)
                continue;

            Vector3 aiPosition = aiVehicle.transform.position;
            Vector3 relativePosition = Vector3.ProjectOnPlane(
                aiPosition - playerPosition,
                Vector3.up);
            if (aiVehicle.CurrentSpeed < MinimumAIVehicleOvertakeSpeed
                || IsNearJunction(activeGraph, aiPosition))
            {
                LogOvertakeVehicleRejection(
                    aiVehicle,
                    "AI rejected: currentSpeed="
                    + aiVehicle.CurrentSpeed.ToString("F2")
                    + ", minimumSpeed=" + MinimumAIVehicleOvertakeSpeed.ToString("F2")
                    + ", nearJunction=" + IsNearJunction(activeGraph, aiPosition));
                overtakeObservations.Remove(aiVehicle);
                continue;
            }

            RoadProjection aiProjection = default(RoadProjection);
            Vector3 aiDirection = Vector3.ProjectOnPlane(
                aiVehicle.transform.forward,
                Vector3.up).normalized;
            bool aiOnRoad = aiDirection.sqrMagnitude >= 0.001f
                && road.TryProject(aiPosition, out aiProjection)
                && aiProjection.lateralDistance
                    <= road.RoadWidth * 0.5f + 1f;
            if (!aiOnRoad)
            {
                float nearestDistanceSquared = float.PositiveInfinity;
                aiOnRoad = false;
                for (int roadIndex = 0; roadIndex < roads.Count; roadIndex++)
                {
                    RoadSegment candidate = roads[roadIndex];
                    if (candidate == null)
                        continue;

                    RoadProjection candidateProjection;
                    if (!candidate.TryProject(aiPosition, out candidateProjection))
                        continue;
                    float candidateLimit =
                        candidate.RoadWidth * 0.5f + 1f;
                    if (candidateProjection.lateralDistance > candidateLimit)
                        continue;

                    float candidateDistanceSquared =
                        candidateProjection.lateralDistance
                        * candidateProjection.lateralDistance;
                    if (candidateDistanceSquared < nearestDistanceSquared)
                    {
                        nearestDistanceSquared = candidateDistanceSquared;
                        aiProjection = candidateProjection;
                        aiOnRoad = true;
                    }
                }
            }

            if (!aiOnRoad)
            {
                LogOvertakeVehicleRejection(
                    aiVehicle,
                    "AI rejected: not on any projected road");
                overtakeObservations.Remove(aiVehicle);
                continue;
            }

            Vector3 aiRoadTangent = Vector3.ProjectOnPlane(
                aiProjection.tangent,
                Vector3.up).normalized;
            float aiRoadAlignment = Vector3.Dot(aiRoadTangent, aiDirection);
            if (Mathf.Abs(aiRoadAlignment) < OvertakeRoadAlignment)
            {
                LogOvertakeVehicleRejection(
                    aiVehicle,
                    "AI rejected: road alignment="
                    + aiRoadAlignment.ToString("F2")
                    + ", minimum=" + OvertakeRoadAlignment.ToString("F2"));
                overtakeObservations.Remove(aiVehicle);
                continue;
            }

            Vector3 aiRoadForward = aiRoadAlignment < 0f
                ? -aiRoadTangent
                : aiRoadTangent;
            if (Vector3.Dot(roadForward, aiRoadForward)
                    < OvertakeDirectionAlignment
                || Vector3.Dot(playerDirection, aiDirection)
                    < OvertakeDirectionAlignment)
            {
                LogOvertakeVehicleRejection(
                    aiVehicle,
                    "AI rejected: road direction dot="
                    + Vector3.Dot(roadForward, aiRoadForward).ToString("F2")
                    + ", player/AI direction dot="
                    + Vector3.Dot(playerDirection, aiDirection).ToString("F2")
                    + ", required=" + OvertakeDirectionAlignment.ToString("F2"));
                overtakeObservations.Remove(aiVehicle);
                continue;
            }

            float longitudinal = Vector3.Dot(relativePosition, roadForward);
            float lateral = Vector3.Dot(relativePosition, roadRight);
            if (Mathf.Abs(longitudinal) > OvertakeMaximumLongitudinalDistance
                || Mathf.Abs(lateral) > OvertakeMaximumLateralDistance)
            {
                LogOvertakeVehicleRejection(
                    aiVehicle,
                    "AI rejected: outside distance window; relativeForward="
                    + longitudinal.ToString("F2")
                    + ", relativeLateral=" + lateral.ToString("F2"));
                overtakeObservations.Remove(aiVehicle);
                continue;
            }

            OvertakeObservation observation;
            if (!overtakeObservations.TryGetValue(aiVehicle, out observation)
                || observation.Road != road
                || Vector3.Dot(observation.RoadForward, roadForward)
                    < OvertakeDirectionAlignment)
            {
                overtakeObservations[aiVehicle] =
                    new OvertakeObservation(
                        road,
                        roadForward,
                        longitudinal,
                        lateral);
                Debug.Log(
                    "[OvertakeDiag] observation created for " + aiVehicle.name
                    + "; relativeForward=" + longitudinal.ToString("F2")
                    + ", relativeLateral=" + lateral.ToString("F2")
                    + ", roadRight=" + roadRight.ToString("F2"),
                    aiVehicle);
                continue;
            }

            bool approachSpeedCondition = longitudinal > OvertakePassMargin
                && playerSpeed > aiVehicle.CurrentSpeed
                    + MinimumOvertakeRelativeSpeed
                && Mathf.Abs(lateral) <= OvertakeMaximumLateralDistance;

            if (observation.PassCompleted)
            {
                if (longitudinal > OvertakePassMargin)
                {
                    observation.PassCompleted = false;
                    observation.ApproachConfirmed = false;
                }
                else
                {
                    observation.ApproachConfirmed = false;
                }
            }

            if (!observation.PassCompleted)
            {
                if (approachSpeedCondition)
                    observation.ApproachConfirmed = true;
                else if (longitudinal < -OvertakePassMargin)
                    observation.ApproachConfirmed = false;
            }

            bool completedPassCondition =
                !observation.PassCompleted
                && observation.ApproachConfirmed
                && observation.PreviousLongitudinal > OvertakePassMargin
                && longitudinal < -OvertakePassMargin;

            LogOvertakeVehicleState(
                aiVehicle,
                "observation updated; relativeForward=" + longitudinal.ToString("F2")
                + ", relativeLateral=" + lateral.ToString("F2")
                + ", roadRight=" + roadRight.ToString("F2")
                + ", playerSpeed=" + playerSpeed.ToString("F2")
                + ", AI speed=" + aiVehicle.CurrentSpeed.ToString("F2")
                + ", approachSpeedCondition=" + approachSpeedCondition
                + ", approachConfirmed=" + observation.ApproachConfirmed
                + ", previousForward="
                + observation.PreviousLongitudinal.ToString("F2")
                + ", completionCondition=" + completedPassCondition);

            if (completedPassCondition)
            {
                float crossingProgress = observation.PreviousLongitudinal
                    / (observation.PreviousLongitudinal - longitudinal);
                float crossingLateral = Mathf.Lerp(
                    observation.PreviousLateral,
                    lateral,
                    crossingProgress);
                observation.PassCompleted = true;
                Debug.Log(
                    "[OvertakeDiag] completed-overtake event for "
                    + aiVehicle.name
                    + "; crossingLateral=" + crossingLateral.ToString("F2")
                    + ", rightSide="
                    + (crossingLateral < -OvertakeRightSideMargin),
                    aiVehicle);
                if (crossingLateral < -OvertakeRightSideMargin)
                {
                    int deduction = RightSideOvertakeViolationDeduction;
                    string points = deduction == 1 ? "point" : "points";
                    Debug.LogWarning(
                        "Illegal overtaking on the right: player passed "
                        + aiVehicle.name
                        + " on the right side.",
                        aiVehicle);
                    ApplyViolation(
                        "Illegal overtaking on the right! -" + deduction
                        + " " + points,
                        deduction);
                    if (state != DemoGameState.Playing)
                        return;
                }
            }

            if (longitudinal < -OvertakePassMargin)
                observation.ApproachConfirmed = false;

            observation.PreviousLongitudinal = longitudinal;
            observation.PreviousLateral = lateral;
            observation.RoadForward = roadForward;
        }

        staleOvertakeVehicles.Clear();
        foreach (KeyValuePair<AITrafficVehicle, OvertakeObservation> entry
                 in overtakeObservations)
        {
            if (entry.Key == null)
                staleOvertakeVehicles.Add(entry.Key);
        }

        for (int i = 0; i < staleOvertakeVehicles.Count; i++)
            overtakeObservations.Remove(staleOvertakeVehicles[i]);
    }

    private void LogOvertakeGateRejection(string rejection)
    {
        if (Time.time >= nextOvertakeGateDiagnosticTime)
        {
            nextOvertakeGateDiagnosticTime = Time.time + 1f;
            Debug.Log("[OvertakeDiag] " + rejection);
        }
    }

    private bool ShouldLogOvertakeVehicle(AITrafficVehicle aiVehicle)
    {
        float nextLogTime;
        if (nextOvertakeVehicleDiagnosticTime.TryGetValue(
                aiVehicle,
                out nextLogTime)
            && Time.time < nextLogTime)
        {
            return false;
        }

        nextOvertakeVehicleDiagnosticTime[aiVehicle] = Time.time + 1f;
        return true;
    }

    private void LogOvertakeVehicleRejection(
        AITrafficVehicle aiVehicle,
        string rejection)
    {
        LogOvertakeVehicleState(aiVehicle, rejection);
    }

    private void LogOvertakeVehicleState(
        AITrafficVehicle aiVehicle,
        string detail)
    {
        if (!ShouldLogOvertakeVehicle(aiVehicle))
            return;

        Rigidbody aiBody = aiVehicle.GetComponent<Rigidbody>();
        Vector3 bodyVelocity = aiBody == null
            ? Vector3.zero
            : aiBody.linearVelocity;
        Vector3 estimatedVelocity =
            aiVehicle.transform.forward * aiVehicle.CurrentSpeed;
        Debug.Log(
            "[OvertakeDiag] " + aiVehicle.name
            + "; position=" + aiVehicle.transform.position.ToString("F2")
            + ", estimatedVelocity=" + estimatedVelocity.ToString("F2")
            + ", bodyVelocity=" + bodyVelocity.ToString("F2")
            + "; " + detail,
            aiVehicle);
    }

    private static bool IsNearJunction(
        RoadNetworkGraph graph,
        Vector3 position)
    {
        IReadOnlyList<RoadJunction> junctions = graph.Junctions;
        float clearanceSquared =
            OvertakeJunctionClearance * OvertakeJunctionClearance;
        for (int i = 0; i < junctions.Count; i++)
        {
            RoadJunction junction = junctions[i];
            if (junction == null)
                continue;

            Vector3 junctionPosition =
                graph.transform.TransformPoint(junction.localPosition);
            Vector3 offset = Vector3.ProjectOnPlane(
                position - junctionPosition,
                Vector3.up);
            if (offset.sqrMagnitude <= clearanceSquared)
                return true;
        }

        return false;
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
        if (!contacts.Add(contact) || contacts.Count > 1)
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
        return collision.collider == null
            ? null
            : collision.collider.GetComponentInParent<AITrafficVehicle>();
    }

    private void ApplyViolation(string message, int deduction)
    {
        if (message.StartsWith("Illegal overtaking", StringComparison.Ordinal))
        {
            Debug.Log(
                "[OvertakeDiag] ApplyViolation called; message=" + message
                + ", deduction=" + deduction
                + ", state=" + state);
        }

        trafficViolations++;
        score = Mathf.Max(0, score - deduction);
        violationFeedback = message;
        violationDetails.Add(message + " (-" + deduction.ToString() + ")");
        UpdateHud();
        if (score == 0)
            TriggerGameOver();
    }

    public void ReportAIVehicleCollisionViolation()
    {
        if (state != DemoGameState.Playing)
            return;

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

        SetState(DemoGameState.MissionCompleted);
    }

    private void UpdateResults(DemoGameState resultState)
    {
        resultsTitleText.text = resultState == DemoGameState.GameOver
            ? "GAME OVER"
            : "MISSION COMPLETED";
        resultsRestartButtonText.text = "REPLAY LEVEL " + selectedLevel.ToString();
        resultsNextLevelButton.gameObject.SetActive(
            resultState == DemoGameState.MissionCompleted
            && selectedLevel == 1
            && score > StartingScore / 2f
            && level2Graph != null);
        resultsScoreText.text = "Final score: " + score.ToString()
            + "/" + StartingScore.ToString();
        resultsViolationsText.text = "Total violations: " + trafficViolations.ToString();
        resultsTimeText.text = "Mission time: " + missionElapsed.ToString("F1") + " s";
        resultsDetailsText.text = violationDetails.Count == 0
            ? "No violations"
            : string.Join("\n", violationDetails.ToArray());
    }

    private void CreateUi()
    {
        EnsureCanvas();

        mainMenuPanel = CreateFullPanel("MainMenu", canvas.transform);
        CreateText(mainMenuPanel.transform, "MainMenuTitle",
            "PHNOM PENH\nDRIVING EDUCATION", 68f,
            new Vector2(0.5f, 0.72f), new Vector2(0.75f, 0.88f),
            TextAlignmentOptions.Center);
        selectedLevelText = CreateText(mainMenuPanel.transform, "SelectedLevelText",
            "SELECT A LEVEL", 34f,
            new Vector2(0.5f, 0.62f), new Vector2(0.68f, 0.70f),
            TextAlignmentOptions.Center);
        Button level1Button = CreateButton(mainMenuPanel.transform, "Level1Button",
            "LEVEL 1", new Vector2(0.30f, 0.45f),
            new Vector2(0.48f, 0.55f), () => SelectLevel(1));
        Button level2Button = CreateButton(mainMenuPanel.transform, "Level2Button",
            "LEVEL 2", new Vector2(0.52f, 0.45f),
            new Vector2(0.70f, 0.55f), () => SelectLevel(2));
        Button startGameButton = CreateButton(mainMenuPanel.transform, "StartGameButton",
            "START SELECTED LEVEL", new Vector2(0.34f, 0.31f),
            new Vector2(0.66f, 0.39f), StartBriefing);
        mainMenuButtons = new[] { level1Button, level2Button, startGameButton };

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
        image.color = new Color(0.03f, 0.07f, 0.12f, 0.92f);
        image.raycastTarget = true;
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

        speedText = CreateText(panel.transform, "SpeedText", "Speed: 0 km/h", 34f,
            new Vector2(0.02f, 0.86f), new Vector2(0.18f, 0.94f),
            TextAlignmentOptions.Left);
        limitText = CreateText(panel.transform, "LimitText", "Limit: Not configured", 30f,
            new Vector2(0.02f, 0.78f), new Vector2(0.20f, 0.86f),
            TextAlignmentOptions.Left);
        scoreText = CreateText(panel.transform, "ScoreText", "Score: 12/12", 30f,
            new Vector2(0.80f, 0.86f), new Vector2(0.98f, 0.94f),
            TextAlignmentOptions.Right);
        violationText = CreateText(panel.transform, "ViolationText", "Violations: 0", 30f,
            new Vector2(0.80f, 0.78f), new Vector2(0.98f, 0.86f),
            TextAlignmentOptions.Right);
        targetText = CreateText(panel.transform, "TargetText", "Destination: --", 30f,
            new Vector2(0.35f, 0.86f), new Vector2(0.65f, 0.94f),
            TextAlignmentOptions.Center);
        feedbackText = CreateText(panel.transform, "FeedbackText", "No violations", 28f,
            new Vector2(0.30f, 0.08f), new Vector2(0.70f, 0.16f),
            TextAlignmentOptions.Center);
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
        tmp.color = Color.white;
        tmp.alignment = alignment;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        return tmp;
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
        image.color = new Color(0.12f, 0.36f, 0.58f, 1f);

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
