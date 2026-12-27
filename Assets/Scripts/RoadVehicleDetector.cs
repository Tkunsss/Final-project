using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class RoadDetectionState
{
    public RoadSegment CurrentRoad { get; private set; }
    public bool IsOnRoad { get; private set; }
    public bool IsWrongWay { get; private set; }
    public float DistanceAlongRoad { get; private set; }
    public float RoadProgress { get; private set; }

    public RoadDetectionState(
        RoadSegment currentRoad,
        bool isOnRoad,
        bool isWrongWay,
        float distanceAlongRoad,
        float roadProgress)
    {
        CurrentRoad = currentRoad;
        IsOnRoad = isOnRoad;
        IsWrongWay = isWrongWay;
        DistanceAlongRoad = distanceAlongRoad;
        RoadProgress = roadProgress;
    }
}

[DisallowMultipleComponent]
public sealed class RoadVehicleDetector : MonoBehaviour
{
    [SerializeField] private RoadNetworkGraph network;
    [SerializeField] private Rigidbody vehicleBody;
    [SerializeField, Min(0.02f)] private float scanInterval = 0.12f;
    [SerializeField, Min(0.1f)] private float raycastHeight = 3f;
    [SerializeField, Min(0.1f)] private float raycastDistance = 8f;
    [SerializeField] private LayerMask roadSurfaceLayers = ~0;

    private readonly RaycastHit[] raycastHits = new RaycastHit[24];
    private readonly List<RoadSegment> candidateRoads = new List<RoadSegment>(8);
    private float scanTimer;
    private bool hasFreshScan;
    private float nextFallbackDiagnosticTime;

    public RoadSegment CurrentRoad { get; private set; }
    public bool IsOnRoad { get; private set; }
    public bool IsWrongWay { get; private set; }
    public float DistanceAlongRoad { get; private set; }
    public float RoadProgress { get; private set; }
    public bool HasFreshScan { get { return hasFreshScan; } }
    public RoadNetworkGraph ActiveNetwork { get { return network; } }

    public event Action<RoadDetectionState> DetectionChanged;

    public void SetNetwork(RoadNetworkGraph roadNetwork)
    {
        network = roadNetwork;
        if (network != null && network.NetworkId == "Level1")
            Level1RoadAlignment.Apply(network);
        scanTimer = 0f;
        hasFreshScan = false;
        candidateRoads.Clear();

        bool changed = IsOnRoad || IsWrongWay || CurrentRoad != null;
        CurrentRoad = null;
        IsOnRoad = false;
        IsWrongWay = false;
        DistanceAlongRoad = 0f;
        RoadProgress = 0f;

        if (changed)
        {
            Action<RoadDetectionState> handler = DetectionChanged;
            if (handler != null)
                handler(new RoadDetectionState(null, false, false, 0f, 0f));
        }
    }

    public bool ScanNow()
    {
        scanTimer = 0f;
        ScanRoadSurface();
        return IsOnRoad;
    }

    private void Awake()
    {
        if (vehicleBody == null)
            vehicleBody = GetComponent<Rigidbody>();
    }

    private void FixedUpdate()
    {
        scanTimer += Time.fixedDeltaTime;
        if (scanTimer < scanInterval)
            return;

        scanTimer = 0f;
        ScanRoadSurface();
    }

    private void ScanRoadSurface()
    {
        if (network != null && network.NetworkId == "Level1")
            Level1RoadAlignment.Apply(network);

        Vector3 origin = transform.position + Vector3.up * raycastHeight;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            raycastHits,
            raycastDistance,
            roadSurfaceLayers,
            QueryTriggerInteraction.Ignore);

        candidateRoads.Clear();
        for (int i = 0; i < hitCount; i++)
        {
            Collider hitCollider = raycastHits[i].collider;
            RoadSegment road = hitCollider == null
                ? null
                : hitCollider.GetComponent<RoadSegment>();
            if (road == null && hitCollider != null)
                road = hitCollider.GetComponentInParent<RoadSegment>();
            if (road == null && hitCollider is MeshCollider)
            {
                MeshCollider hitMeshCollider = (MeshCollider)hitCollider;
                IReadOnlyList<RoadSegment> roads = network == null
                    ? null
                    : network.Roads;
                if (roads != null)
                {
                    for (int roadIndex = 0; roadIndex < roads.Count; roadIndex++)
                    {
                        RoadSegment candidate = roads[roadIndex];
                        if (candidate != null
                            && candidate.RoadSurface == hitMeshCollider)
                        {
                            road = candidate;
                            break;
                        }
                    }
                }
            }
            if (road == null || !IsInNetwork(road) || candidateRoads.Contains(road))
                continue;

            candidateRoads.Add(road);
        }

        RoadSegment selectedRoad = null;
        RoadProjection projection = default(RoadProjection);
        bool foundRoad = network != null && network.TryFindNearestRoad(
            transform.position,
            GetTravelForward(),
            candidateRoads,
            out selectedRoad,
            out projection);
        if (!foundRoad)
        {
            TryFindFallbackRoad(
                transform.position,
                GetTravelForward(),
                out selectedRoad,
                out projection);
            foundRoad = selectedRoad != null;
        }

        bool isMoving = vehicleBody == null || vehicleBody.linearVelocity.sqrMagnitude > 0.25f;
        bool isWrongWay = foundRoad && isMoving
            && network.IsDrivingAgainstConfiguredDirection(selectedRoad, transform.position, GetTravelForward());

        bool changed = IsOnRoad != foundRoad
            || CurrentRoad != selectedRoad
            || IsWrongWay != isWrongWay
            || (foundRoad && (Mathf.Abs(DistanceAlongRoad - projection.distanceFromStart) > 0.5f
                || Mathf.Abs(RoadProgress - projection.progress) > 0.01f));

        IsOnRoad = foundRoad;
        CurrentRoad = foundRoad ? selectedRoad : null;
        IsWrongWay = isWrongWay;
        DistanceAlongRoad = foundRoad ? projection.distanceFromStart : 0f;
        RoadProgress = foundRoad ? projection.progress : 0f;
        hasFreshScan = true;

        if (changed)
        {
            Action<RoadDetectionState> handler = DetectionChanged;
            if (handler != null)
            {
                handler(new RoadDetectionState(
                    CurrentRoad,
                    IsOnRoad,
                    IsWrongWay,
                    DistanceAlongRoad,
                    RoadProgress));
            }
        }
    }

    private bool IsInNetwork(RoadSegment road)
    {
        if (network == null)
            return false;
        IReadOnlyList<RoadSegment> roads = network.Roads;
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i] == road)
                return true;
        }
        return false;
    }

    private bool TryFindFallbackRoad(
        Vector3 worldPosition,
        Vector3 vehicleForward,
        out RoadSegment selectedRoad,
        out RoadProjection selectedProjection)
    {
        selectedRoad = null;
        selectedProjection = default(RoadProjection);
        if (network == null)
            return false;

        float bestDistance = float.PositiveInfinity;
        IReadOnlyList<RoadSegment> roads = network.Roads;
        Vector3 flatForward =
            Vector3.ProjectOnPlane(vehicleForward, Vector3.up).normalized;
        bool logCandidates = Time.time >= nextFallbackDiagnosticTime;
        if (logCandidates)
            nextFallbackDiagnosticTime = Time.time + 1f;

        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            if (road == null)
            {
                if (logCandidates)
                    Debug.Log("[RoadFallbackDiag] candidate null");
                continue;
            }

            int centerlineCount = road.CenterlinePoints == null
                ? 0
                : road.CenterlinePoints.Count;
            if (centerlineCount < 2)
            {
                if (logCandidates)
                {
                    Debug.Log(
                        "[RoadFallbackDiag] " + road.name
                        + " rejected: centerlinePoints=" + centerlineCount
                        + ", position=" + worldPosition.ToString("F2")
                        + ", roadWidth=" + road.RoadWidth.ToString("F2"));
                }
                continue;
            }

            RoadProjection projection;
            if (!road.TryProject(worldPosition, out projection))
            {
                if (logCandidates)
                {
                    Debug.Log(
                        "[RoadFallbackDiag] " + road.name
                        + " rejected: TryProject=false"
                        + ", centerlinePoints=" + centerlineCount
                        + ", position=" + worldPosition.ToString("F2"));
                }
                continue;
            }

            float lateralLimit = road.RoadWidth * 0.5f + 1.5f;
            if (projection.lateralDistance > lateralLimit)
            {
                if (logCandidates)
                {
                    Debug.Log(
                        "[RoadFallbackDiag] " + road.name
                        + " rejected: lateralDistance="
                        + projection.lateralDistance.ToString("F2")
                        + ", limit=" + lateralLimit.ToString("F2")
                        + ", projectedPoint=" + projection.nearestPoint.ToString("F2")
                        + ", tangent=" + projection.tangent.ToString("F2"));
                }
                continue;
            }

            float flatAlignment =
                Vector3.Dot(flatForward, projection.tangent);
            if (road.TravelDirection == RoadTravelDirection.AgainstCenterline)
                flatAlignment = -flatAlignment;
            else if (road.TravelDirection == RoadTravelDirection.BothDirections)
                flatAlignment = Mathf.Abs(flatAlignment);

            float distanceScore =
                projection.lateralDistance
                - Mathf.Max(0f, flatAlignment) * 0.1f;
            if (distanceScore < bestDistance)
            {
                bestDistance = distanceScore;
                selectedRoad = road;
                selectedProjection = projection;
                if (logCandidates)
                {
                    Debug.Log(
                        "[RoadFallbackDiag] " + road.name
                        + " accepted: projectedPoint="
                        + projection.nearestPoint.ToString("F2")
                        + ", lateralDistance="
                        + projection.lateralDistance.ToString("F2")
                        + ", limit="
                        + lateralLimit.ToString("F2")
                        + ", tangent="
                        + projection.tangent.ToString("F2"));
                }
            }
        }

        return selectedRoad != null;
    }

    private Vector3 GetTravelForward()
    {
        if (vehicleBody != null && vehicleBody.linearVelocity.sqrMagnitude > 0.25f)
            return vehicleBody.linearVelocity.normalized;

        return transform.forward;
    }
}
