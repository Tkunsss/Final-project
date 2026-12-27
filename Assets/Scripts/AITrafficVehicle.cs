using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class AITrafficVehicle : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float cruiseSpeed = 9f;
    [SerializeField, Min(0.1f)] private float acceleration = 4f;
    [SerializeField, Min(0.5f)] private float stoppingDistance = 5f;
    [SerializeField, Min(0.1f)] private float laneOffset = 3.2f;

    private readonly List<Vector3> route = new List<Vector3>();
    private readonly List<TrafficLightTrigger> trafficLightTriggers =
        new List<TrafficLightTrigger>();
    private readonly List<TrafficSignData> stopSigns =
        new List<TrafficSignData>();
    private readonly RaycastHit[] obstacleHits = new RaycastHit[8];
    private Renderer[] vehicleRenderers;
    private Collider[] vehicleColliders;
    private Rigidbody body;
    private VehicleController playerVehicle;
    private Rigidbody playerBody;
    private List<AITrafficVehicle> allTraffic;
    private int waypointIndex;
    private float currentSpeed;
    private float routeProgress;
    private float vehicleFrontOffset;
    private bool active;
    private Vector3 routeDirection = Vector3.forward;
    private Vector3 loopPosition;
    private Quaternion loopRotation;
    private int loopWaypointIndex;
    private int updateTier;
    private float nextSpacingCheck;
    private float cachedSpacingLimit = float.PositiveInfinity;
    private int activeStopSignId;
    private int clearedStopSignId;
    private float stopSignReleaseTime;
    private bool isRecycling;
    private float recycleReadyTime;
    private float collisionRecoveryTime;
    private float nextCollisionViolationTime;

    private const float SpacingCheckInterval = 0.12f;
    private const float LaneLateralLimit = 3.2f;
    private const float StopSignDwellDuration = 2f;
    private const float RecycleHiddenDuration = 0.5f;
    private const float MinimumVehicleFollowingDistance = 5f;
    private const float FollowingDistancePerSpeed = 0.4f;
    private const float ObstacleClearance = 3.5f;
    private const float WaypointArrivalDistance = 0.5f;
    private const float MaximumTurnRateDegreesPerSecond = 240f;

    public float RouteProgress { get { return routeProgress; } }
    public float CurrentSpeed { get { return currentSpeed; } }

    public void Configure(
        List<Vector3> routePoints,
        float offset,
        float speed,
        float initialProgress,
        List<TrafficLightTrigger> lightTriggers,
        List<TrafficSignData> stopSignData,
        VehicleController player,
        List<AITrafficVehicle> traffic)
    {
        route.Clear();
        route.AddRange(routePoints);
        laneOffset = Mathf.Max(0.5f, offset);
        cruiseSpeed = Mathf.Max(0.1f, speed);
        routeProgress = Mathf.Clamp(initialProgress, 0f, 1f);
        trafficLightTriggers.Clear();
        trafficLightTriggers.AddRange(lightTriggers);
        stopSigns.Clear();
        stopSigns.AddRange(stopSignData);
        playerVehicle = player;
        playerBody = player == null ? null : player.GetComponent<Rigidbody>();
        allTraffic = traffic;
        nextSpacingCheck = 0f;
        cachedSpacingLimit = float.PositiveInfinity;

        if (route.Count >= 2)
        {
            Vector3 routeVector =
                Vector3.ProjectOnPlane(route[1] - route[0], Vector3.up);
            if (routeVector.sqrMagnitude < 0.001f)
            {
                for (int i = 1; i < route.Count; i++)
                {
                    routeVector = Vector3.ProjectOnPlane(
                        route[i] - route[i - 1],
                        Vector3.up);
                    if (routeVector.sqrMagnitude >= 0.001f)
                        break;
                }
            }

            if (routeVector.sqrMagnitude < 0.001f)
            {
                Debug.LogError("AI traffic route has no horizontal direction.", this);
                return;
            }

            float routeLength = GetRouteLength();
            float spawnDistance = routeLength * routeProgress;
            Vector3 spawnPosition = GetRoutePosition(spawnDistance);
            waypointIndex = GetWaypointIndexAtDistance(spawnDistance);
            routeVector = GetDirectionToWaypoint(spawnPosition, waypointIndex);
            if (routeVector.sqrMagnitude < 0.001f)
            {
                Debug.LogError("AI traffic could not find a direction from its spawn point.", this);
                return;
            }

            routeDirection = routeVector.normalized;
            loopPosition = spawnPosition;
            loopWaypointIndex = waypointIndex;
            loopRotation = Quaternion.LookRotation(routeDirection, Vector3.up);
            if (body == null)
                body = GetComponent<Rigidbody>();
            body.position = loopPosition;
            body.rotation = loopRotation;
        }
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        vehicleRenderers = GetComponentsInChildren<Renderer>(true);
        vehicleColliders = GetComponentsInChildren<Collider>(true);
        BoxCollider vehicleCollider = GetComponent<BoxCollider>();
        if (vehicleCollider != null)
        {
            float longitudinalScale = Mathf.Abs(transform.lossyScale.z);
            vehicleFrontOffset =
                (Mathf.Abs(vehicleCollider.center.z)
                    + vehicleCollider.size.z * 0.5f)
                * longitudinalScale;
        }
        body.isKinematic = true;
        body.useGravity = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }

    public void SetActive(bool value)
    {
        active = value;
        if (!value)
            currentSpeed = 0f;
    }

    public void SetPlayerDistance(float distance)
    {
        updateTier = distance <= 40f ? 0 : distance <= 100f ? 1 : 2;
    }

    private void FixedUpdate()
    {
        if (!active || body == null || route.Count < 2)
            return;

        if (Time.time < collisionRecoveryTime)
        {
            body.MovePosition(
                body.position - routeDirection * 1.25f * Time.fixedDeltaTime);
            currentSpeed = 0f;
            return;
        }

        AdvanceWaypointIndex();
        Vector3 target = route[waypointIndex];
        Vector3 currentPosition = body.position;
        Vector3 toTarget = target - currentPosition;
        Vector3 flatToTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        float distance = flatToTarget.magnitude;
        Vector3 endDirection = Vector3.ProjectOnPlane(
            route[route.Count - 1] - route[route.Count - 2],
            Vector3.up).normalized;
        bool passedRouteEnd = endDirection.sqrMagnitude >= 0.001f
            && Vector3.Dot(
                currentPosition - route[route.Count - 1],
                endDirection) >= -WaypointArrivalDistance;
        bool reachedRouteEnd = waypointIndex == route.Count - 1
            && (distance < WaypointArrivalDistance || passedRouteEnd);
        if (reachedRouteEnd)
        {
            if (!isRecycling)
            {
                isRecycling = true;
                recycleReadyTime = Time.time + RecycleHiddenDuration;
                SetRecyclingVisibility(false);
            }

            if (Time.time < recycleReadyTime
                || !IsSpawnPointClear(loopPosition))
            {
                currentSpeed = 0f;
                return;
            }

            body.position = loopPosition;
            body.rotation = loopRotation;
            waypointIndex = loopWaypointIndex;
            routeDirection = loopRotation * Vector3.forward;
            currentPosition = body.position;
            target = route[waypointIndex];
            toTarget = target - currentPosition;
            flatToTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
            distance = flatToTarget.magnitude;
            currentSpeed = 0f;
            nextSpacingCheck = 0f;
            cachedSpacingLimit = float.PositiveInfinity;
            isRecycling = false;
            SetRecyclingVisibility(true);
        }

        Vector3 targetDirection = flatToTarget.normalized;
        float desiredSpeed = cruiseSpeed;
        desiredSpeed = ApplyTrafficLightStop(desiredSpeed);
        desiredSpeed = ApplyStopSignStop(desiredSpeed);
        desiredSpeed = Mathf.Min(desiredSpeed, GetCachedSpacingLimit());
        if (updateTier < 2)
        {
            desiredSpeed = ApplyPlayerSpacing(desiredSpeed);
        }

        if (targetDirection.sqrMagnitude >= 0.001f
            && (currentSpeed > 0.05f || desiredSpeed > 0.05f))
        {
            routeDirection = Vector3.RotateTowards(
                routeDirection,
                targetDirection,
                MaximumTurnRateDegreesPerSecond
                    * Mathf.Deg2Rad
                    * Time.fixedDeltaTime,
                0f).normalized;
        }

        float movementDelta = Time.fixedDeltaTime;
        currentSpeed = Mathf.MoveTowards(
            currentSpeed,
            desiredSpeed,
            acceleration * movementDelta);
        if (routeDirection.sqrMagnitude >= 0.001f)
        {
            body.MovePosition(
                currentPosition + routeDirection * currentSpeed * movementDelta);
            body.MoveRotation(
                Quaternion.LookRotation(routeDirection, Vector3.up));
        }

        float routePosition = GetNearestRouteIndex(body.position);
        routeProgress = Mathf.Clamp01(routePosition / Mathf.Max(1, route.Count - 1));
    }

    private void AdvanceWaypointIndex()
    {
        waypointIndex = Mathf.Clamp(waypointIndex, 1, route.Count - 1);
        while (waypointIndex < route.Count - 1)
        {
            Vector3 target = route[waypointIndex];
            Vector3 toTarget = Vector3.ProjectOnPlane(
                target - body.position,
                Vector3.up);
            Vector3 segmentDirection = Vector3.ProjectOnPlane(
                target - route[waypointIndex - 1],
                Vector3.up).normalized;
            bool reached = toTarget.sqrMagnitude
                <= WaypointArrivalDistance * WaypointArrivalDistance;
            bool passed = segmentDirection.sqrMagnitude >= 0.001f
                && Vector3.Dot(body.position - target, segmentDirection) > 0f;
            if (!reached && !passed)
                break;

            waypointIndex++;
        }
    }

    private int GetWaypointIndexAtDistance(float distance)
    {
        float remainingDistance = Mathf.Max(0f, distance);
        for (int i = 1; i < route.Count; i++)
        {
            float segmentLength = Vector3.Distance(route[i - 1], route[i]);
            if (segmentLength <= Mathf.Epsilon)
                continue;

            if (remainingDistance < segmentLength)
                return i;

            remainingDistance -= segmentLength;
        }

        return route.Count - 1;
    }

    private Vector3 GetDirectionToWaypoint(
        Vector3 position,
        int targetWaypointIndex)
    {
        for (int i = Mathf.Clamp(targetWaypointIndex, 1, route.Count - 1);
             i < route.Count;
             i++)
        {
            Vector3 direction = Vector3.ProjectOnPlane(
                route[i] - position,
                Vector3.up);
            if (direction.sqrMagnitude >= 0.001f)
                return direction.normalized;

            position = route[i];
        }

        for (int i = route.Count - 1; i > 0; i--)
        {
            Vector3 direction = Vector3.ProjectOnPlane(
                route[i] - route[i - 1],
                Vector3.up);
            if (direction.sqrMagnitude >= 0.001f)
                return direction.normalized;
        }

        return Vector3.zero;
    }

    private float ApplyTrafficLightStop(float desiredSpeed)
    {
        for (int i = 0; i < trafficLightTriggers.Count; i++)
        {
            TrafficLightTrigger trigger = trafficLightTriggers[i];
            TrafficLightController controller =
                trigger == null ? null : trigger.Controller;
            if (controller == null
                || controller.State == TrafficSignalState.Green)
                continue;

            if (Vector3.Dot(routeDirection, trigger.ApproachDirection) < 0.9f)
                continue;

            Vector3 toStopLine = Vector3.ProjectOnPlane(
                trigger.transform.position - body.position,
                Vector3.up);
            float ahead = Vector3.Dot(toStopLine, routeDirection);
            float lateral = Mathf.Abs(Vector3.Dot(
                toStopLine,
                Vector3.Cross(Vector3.up, routeDirection).normalized));
            if (ahead <= 0f || ahead > 35f || lateral > 9f)
                continue;

            if (controller.State == TrafficSignalState.Red
                || controller.State == TrafficSignalState.Yellow)
            {
                desiredSpeed = ApplyBrakingLimit(
                    desiredSpeed,
                    ahead - stoppingDistance - vehicleFrontOffset);
            }
        }
        return desiredSpeed;
    }

    private float ApplyStopSignStop(float desiredSpeed)
    {
        TrafficSignData nearestStopSign = null;
        float nearestAhead = float.PositiveInfinity;
        for (int i = 0; i < stopSigns.Count; i++)
        {
            TrafficSignData sign = stopSigns[i];
            if (sign == null
                || sign.SignCode != "R3-01"
                || Vector3.Dot(routeDirection, -sign.transform.forward) < 0.9f)
            {
                continue;
            }

            Vector3 toSign = Vector3.ProjectOnPlane(
                sign.transform.position - body.position,
                Vector3.up);
            float ahead = Vector3.Dot(toSign, routeDirection);
            float lateral = Mathf.Abs(Vector3.Dot(
                toSign,
                Vector3.Cross(Vector3.up, routeDirection).normalized));
            int signId = sign.GetInstanceID();
            if (signId == clearedStopSignId && ahead < -2f)
                clearedStopSignId = 0;

            if (ahead < -2f || ahead > 35f || lateral > 9f)
                continue;

            if (signId == clearedStopSignId)
            {
                continue;
            }

            if (ahead < nearestAhead)
            {
                nearestAhead = ahead;
                nearestStopSign = sign;
            }
        }

        if (nearestStopSign == null)
        {
            activeStopSignId = 0;
            stopSignReleaseTime = 0f;
            return desiredSpeed;
        }

        int nearestId = nearestStopSign.GetInstanceID();
        float distanceToStop =
            nearestAhead - stoppingDistance - vehicleFrontOffset;
        if (activeStopSignId == nearestId
            && Mathf.Abs(distanceToStop) <= 0.75f
            && currentSpeed <= 0.15f)
        {
            if (stopSignReleaseTime <= 0f)
                stopSignReleaseTime = Time.time + StopSignDwellDuration;

            if (Time.time < stopSignReleaseTime)
                return 0f;

            clearedStopSignId = nearestId;
            activeStopSignId = 0;
            stopSignReleaseTime = 0f;
            return desiredSpeed;
        }

        activeStopSignId = nearestId;
        if (Mathf.Abs(distanceToStop) > 0.75f)
            stopSignReleaseTime = 0f;
        return ApplyBrakingLimit(desiredSpeed, distanceToStop);
    }

    private float ApplyBrakingLimit(float desiredSpeed, float availableDistance)
    {
        float safeSpeed = Mathf.Sqrt(
            2f * acceleration * Mathf.Max(0f, availableDistance));
        return Mathf.Min(desiredSpeed, safeSpeed);
    }

    private float GetCachedSpacingLimit()
    {
        if (Time.fixedTime >= nextSpacingCheck)
        {
            nextSpacingCheck = Time.fixedTime + SpacingCheckInterval;
            cachedSpacingLimit = Mathf.Min(
                CalculateForwardVehicleLimit(),
                CalculateForwardObstacleLimit());
        }
        return cachedSpacingLimit;
    }

    private float CalculateForwardObstacleLimit()
    {
        Vector3 origin = body.position + Vector3.up * 0.85f;
        int hitCount = Physics.SphereCastNonAlloc(
            origin,
            0.65f,
            routeDirection,
            obstacleHits,
            35f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float limit = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            Collider obstacle = obstacleHits[i].collider;
            if (obstacle == null || obstacle.transform.IsChildOf(transform))
                continue;

            float availableDistance =
                obstacleHits[i].distance - ObstacleClearance;
            float safeSpeed = Mathf.Sqrt(
                2f * acceleration * Mathf.Max(0f, availableDistance));
            limit = Mathf.Min(limit, safeSpeed);
        }
        return limit;
    }

    private float CalculateForwardVehicleLimit()
    {
        if (allTraffic == null)
            return float.PositiveInfinity;

        float limit = float.PositiveInfinity;
        for (int i = 0; i < allTraffic.Count; i++)
        {
            AITrafficVehicle other = allTraffic[i];
            if (other == null || other == this || other.isRecycling)
                continue;

            Vector3 toOther =
                Vector3.ProjectOnPlane(
                    other.body == null
                        ? other.transform.position - body.position
                        : other.body.position - body.position,
                    Vector3.up);
            float ahead = Vector3.Dot(toOther, routeDirection);
            if (ahead <= -1f || ahead > 35f)
                continue;

            float lateral = Mathf.Abs(Vector3.Dot(
                toOther,
                Vector3.Cross(Vector3.up, routeDirection).normalized));
            if (lateral >= LaneLateralLimit)
                continue;

            float speedBasedDistance =
                MinimumVehicleFollowingDistance
                + currentSpeed * FollowingDistancePerSpeed;
            if (ahead < speedBasedDistance)
            {
                if (ahead <= MinimumVehicleFollowingDistance)
                    limit = 0f;
                else
                {
                    float scale =
                        Mathf.Clamp01(
                            (ahead - MinimumVehicleFollowingDistance)
                            / Mathf.Max(
                                1f,
                                speedBasedDistance
                                    - MinimumVehicleFollowingDistance));
                    limit = Mathf.Min(
                        limit,
                        cruiseSpeed * scale);
                }
            }
        }
        return limit;
    }

    private bool IsSpawnPointClear(Vector3 spawnPosition)
    {
        if (allTraffic == null)
            return true;

        for (int i = 0; i < allTraffic.Count; i++)
        {
            AITrafficVehicle other = allTraffic[i];
            if (other == null || other == this || other.isRecycling)
                continue;

            Vector3 flatOffset =
                Vector3.ProjectOnPlane(
                    other.body == null
                        ? other.transform.position - spawnPosition
                        : other.body.position - spawnPosition,
                    Vector3.up);
            if (flatOffset.magnitude < 3f)
                return false;
        }
        return true;
    }

    private void SetRecyclingVisibility(bool visible)
    {
        if (vehicleRenderers != null)
        {
            for (int i = 0; i < vehicleRenderers.Length; i++)
            {
                if (vehicleRenderers[i] != null)
                    vehicleRenderers[i].enabled = visible;
            }
        }

        if (vehicleColliders != null)
        {
            for (int i = 0; i < vehicleColliders.Length; i++)
            {
                if (vehicleColliders[i] != null)
                    vehicleColliders[i].enabled = visible;
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!active || collision == null)
            return;

        Collider otherCollider = collision.collider;
        VehicleController player = otherCollider == null
            ? null
            : otherCollider.GetComponentInParent<VehicleController>();
        if (player == null)
            return;

        collisionRecoveryTime = Time.time + 0.35f;
        currentSpeed = 0f;

        if (Time.time >= nextCollisionViolationTime)
        {
            nextCollisionViolationTime =
                Time.time + 0.5f;
            GameManager gameManager =
                FindFirstObjectByType<GameManager>();
            if (gameManager != null)
                gameManager.ReportAIVehicleCollisionViolation();
        }
    }

    private float ApplyPlayerSpacing(float desiredSpeed)
    {
        if (playerBody == null)
            return desiredSpeed;

        Vector3 toPlayer = Vector3.ProjectOnPlane(
            playerBody.position - body.position,
            Vector3.up);
        float ahead = Vector3.Dot(toPlayer, routeDirection);
        float lateral = Mathf.Abs(Vector3.Dot(
            toPlayer,
            Vector3.Cross(Vector3.up, routeDirection).normalized));

        if (ahead > 0f && ahead < 7f && lateral < 4.5f)
        {
            float speedScale = Mathf.Clamp01((ahead - 2.5f) / 4.5f);
            desiredSpeed = Mathf.Min(desiredSpeed, cruiseSpeed * speedScale);
        }
        return desiredSpeed;
    }

    private int GetNearestRouteIndex(Vector3 position)
    {
        int nearest = 0;
        float nearestDistance = float.PositiveInfinity;
        for (int i = 0; i < route.Count; i++)
        {
            float distance = (route[i] - position).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = i;
            }
        }
        return nearest;
    }

    private float GetRouteLength()
    {
        float length = 0f;
        for (int i = 1; i < route.Count; i++)
            length += Vector3.Distance(route[i - 1], route[i]);
        return length;
    }

    private Vector3 GetRoutePosition(float distance)
    {
        for (int i = 1; i < route.Count; i++)
        {
            float segmentLength = Vector3.Distance(route[i - 1], route[i]);
            if (distance <= segmentLength)
                return Vector3.Lerp(route[i - 1], route[i], distance / segmentLength);
            distance -= segmentLength;
        }
        return route[route.Count - 1];
    }

    private void OnDrawGizmosSelected()
    {
        if (route.Count < 2)
            return;

        Gizmos.color = Color.cyan;
        for (int i = 0; i < route.Count - 1; i++)
            Gizmos.DrawLine(route[i] + Vector3.up * 0.5f, route[i + 1] + Vector3.up * 0.5f);
    }
}
