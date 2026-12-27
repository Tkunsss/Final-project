using System;
using System.Collections.Generic;
using UnityEngine;

public enum RoadType
{
    Local,
    MainRoad,
    Connector,
    ConstructionDetour
}

public enum RoadTravelDirection
{
    BothDirections,
    AlongCenterline,
    AgainstCenterline
}

[Serializable]
public sealed class RoadCenterlinePoint
{
    public Vector3 localPosition;
    public string junctionId;
    public bool blockedFromPrevious;

    public RoadCenterlinePoint(Vector3 localPosition, string junctionId = "", bool blockedFromPrevious = false)
    {
        this.localPosition = localPosition;
        this.junctionId = junctionId;
        this.blockedFromPrevious = blockedFromPrevious;
    }
}

public struct RoadProjection
{
    public float distanceFromStart;
    public float lateralDistance;
    public float progress;
    public Vector3 nearestPoint;
    public Vector3 tangent;
}

[DisallowMultipleComponent]
public sealed class RoadSegment : MonoBehaviour
{
    [SerializeField] private string roadId;
    [SerializeField] private string roadName;
    [SerializeField] private MeshCollider roadSurface;
    [SerializeField, Min(0.1f)] private float roadWidth = 8f;
    [SerializeField] private RoadType roadType = RoadType.Local;
    [SerializeField, Min(0)] private int speedLimitKph = 40;
    [SerializeField] private RoadTravelDirection travelDirection = RoadTravelDirection.BothDirections;
    [SerializeField] private List<RoadCenterlinePoint> centerlinePoints = new List<RoadCenterlinePoint>();

    public string RoadId { get { return roadId; } }
    public string RoadName { get { return roadName; } }
    public MeshCollider RoadSurface { get { return roadSurface; } }
    public float RoadWidth { get { return roadWidth; } }
    public RoadType Type { get { return roadType; } }
    public int SpeedLimitKph { get { return speedLimitKph; } }
    public RoadTravelDirection TravelDirection { get { return travelDirection; } }
    public List<RoadCenterlinePoint> CenterlinePoints { get { return centerlinePoints; } }

    public void Configure(
        string id,
        string displayName,
        MeshCollider surface,
        float width,
        RoadType type,
        int speedLimit,
        RoadTravelDirection direction,
        List<RoadCenterlinePoint> points)
    {
        roadId = id;
        roadName = displayName;
        roadSurface = surface;
        roadWidth = Mathf.Max(0.1f, width);
        roadType = type;
        speedLimitKph = Mathf.Max(0, speedLimit);
        travelDirection = direction;
        centerlinePoints = points ?? new List<RoadCenterlinePoint>();
    }

    public float GetCenterlineLength()
    {
        float length = 0f;
        for (int i = 1; i < centerlinePoints.Count; i++)
        {
            length += Vector3.Distance(
                transform.TransformPoint(centerlinePoints[i - 1].localPosition),
                transform.TransformPoint(centerlinePoints[i].localPosition));
        }

        return length;
    }

    public bool TryProject(Vector3 worldPosition, out RoadProjection projection)
    {
        projection = default(RoadProjection);
        if (centerlinePoints.Count < 2)
            return false;

        float totalLength = 0f;
        float bestDistanceSquared = float.PositiveInfinity;
        float bestDistanceAlong = 0f;
        Vector3 bestPoint = Vector3.zero;
        Vector3 bestTangent = Vector3.zero;

        for (int i = 0; i < centerlinePoints.Count - 1; i++)
        {
            Vector3 start = transform.TransformPoint(centerlinePoints[i].localPosition);
            Vector3 end = transform.TransformPoint(centerlinePoints[i + 1].localPosition);
            Vector3 startFlat = new Vector3(start.x, 0f, start.z);
            Vector3 endFlat = new Vector3(end.x, 0f, end.z);
            Vector3 positionFlat = new Vector3(worldPosition.x, 0f, worldPosition.z);
            Vector3 segment = endFlat - startFlat;
            float segmentLength = segment.magnitude;
            if (segmentLength <= Mathf.Epsilon)
                continue;

            float t = Mathf.Clamp01(Vector3.Dot(positionFlat - startFlat, segment) / (segmentLength * segmentLength));
            Vector3 nearestFlat = startFlat + segment * t;
            float distanceSquared = (positionFlat - nearestFlat).sqrMagnitude;

            if (distanceSquared < bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                bestDistanceAlong = totalLength + segmentLength * t;
                bestPoint = Vector3.Lerp(start, end, t);
                bestTangent = segment / segmentLength;
            }

            totalLength += segmentLength;
        }

        if (float.IsPositiveInfinity(bestDistanceSquared))
            return false;

        projection.distanceFromStart = bestDistanceAlong;
        projection.lateralDistance = Mathf.Sqrt(bestDistanceSquared);
        projection.progress = totalLength <= Mathf.Epsilon ? 0f : bestDistanceAlong / totalLength;
        projection.nearestPoint = bestPoint;
        projection.tangent = bestTangent;
        return true;
    }

    public Vector3 GetWorldPoint(int pointIndex)
    {
        return transform.TransformPoint(centerlinePoints[pointIndex].localPosition);
    }

    private void OnDrawGizmosSelected()
    {
        if (centerlinePoints.Count < 2)
            return;

        float halfWidth = roadWidth * 0.5f;
        for (int i = 0; i < centerlinePoints.Count - 1; i++)
        {
            Vector3 start = GetWorldPoint(i);
            Vector3 end = GetWorldPoint(i + 1);
            Vector3 tangent = Vector3.ProjectOnPlane(end - start, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, tangent) * halfWidth;

            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, end);
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(start - side, end - side);
            Gizmos.DrawLine(start + side, end + side);
        }
    }
}

public static class Level1RoadAlignment
{
    public const float LaneOffset = 3.2f;

    public static bool Apply(RoadNetworkGraph graph)
    {
        if (graph == null || graph.NetworkId != "Level1")
            return false;

        RoadSegment left = FindRoad(graph, "L1_MAIN_LEFT");
        RoadSegment middle = FindRoad(graph, "L1_MAIN_MIDDLE");
        RoadSegment right = FindRoad(graph, "L1_MAIN_RIGHT");
        RoadSegment westBranch = FindRoad(graph, "L1_VERTICAL_1");
        RoadSegment eastBranch = FindRoad(graph, "L1_VERTICAL_2");
        if (left == null || middle == null || right == null
            || westBranch == null || eastBranch == null)
            return false;

        if (!TryGetBounds(left, out Bounds leftBounds)
            || !TryGetBounds(middle, out Bounds middleBounds)
            || !TryGetBounds(right, out Bounds rightBounds)
            || !TryGetBounds(westBranch, out Bounds westBounds)
            || !TryGetBounds(eastBranch, out Bounds eastBounds))
            return false;

        float mainZ = middleBounds.center.z;

        Vector3 leftStart = new Vector3(leftBounds.min.x, 0.35f, mainZ);
        Vector3 leftEnd = new Vector3(leftBounds.max.x, 0.35f, mainZ);
        Vector3 middleStart = new Vector3(middleBounds.min.x, 0.35f, mainZ);
        Vector3 middleEnd = new Vector3(middleBounds.max.x, 0.35f, mainZ);
        Vector3 rightStart = new Vector3(rightBounds.min.x, 0.35f, mainZ);
        Vector3 rightEnd = new Vector3(rightBounds.max.x, 0.35f, mainZ);
        Vector3 westPoint = leftEnd;
        Vector3 eastPoint = middleEnd;

        SetWorldCenterline(left, "L1_START", "L1_JUNCTION_WEST",
            leftStart, leftEnd);
        SetWorldCenterline(middle, "L1_JUNCTION_WEST", "L1_JUNCTION_EAST",
            middleStart, middleEnd);
        SetWorldCenterline(right, "L1_JUNCTION_EAST", "L1_DESTINATION",
            rightStart, rightEnd);

        SetWorldCenterline(westBranch, "", "",
            new Vector3(westBounds.center.x, 0.35f, westBounds.max.z),
            westPoint,
            new Vector3(westBounds.center.x, 0.35f, westBounds.min.z));
        SetWorldCenterline(eastBranch, "", "",
            new Vector3(eastBounds.center.x, 0.35f, eastBounds.max.z),
            eastPoint,
            new Vector3(eastBounds.center.x, 0.35f, eastBounds.min.z));

        SetJunction(graph, "L1_START", leftStart);
        SetJunction(graph, "L1_JUNCTION_WEST", westPoint);
        SetJunction(graph, "L1_JUNCTION_EAST", eastPoint);
        SetJunction(graph, "L1_DESTINATION", rightEnd);

        Debug.Log(
            "Level 1 aligned to asphalt:"
            + "\nMain left " + leftStart.ToString("F2") + " -> " + leftEnd.ToString("F2")
            + "\nMain middle " + middleStart.ToString("F2") + " -> " + middleEnd.ToString("F2")
            + "\nMain right " + rightStart.ToString("F2") + " -> " + rightEnd.ToString("F2")
            + "\nWest branch X=" + westBounds.center.x.ToString("F2")
            + " Z=" + westBounds.min.z.ToString("F2") + " -> " + westBounds.max.z.ToString("F2")
            + "\nEast branch X=" + eastBounds.center.x.ToString("F2")
            + " Z=" + eastBounds.min.z.ToString("F2") + " -> " + eastBounds.max.z.ToString("F2"),
            graph);
        return true;
    }

    public static bool TryGetPlayerSpawn(
        RoadNetworkGraph graph,
        out Vector3 position,
        out Quaternion forwardRotation)
    {
        position = Vector3.zero;
        forwardRotation = Quaternion.Euler(0f, -90f, 0f);
        if (!Apply(graph))
            return false;

        RoadSegment left = FindRoad(graph, "L1_MAIN_LEFT");
        if (!TryGetBounds(left, out Bounds leftBounds))
            return false;

        Vector3 candidate = new Vector3(-5f, 0.13f, 0f);
        Vector3 flatCandidate =
            new Vector3(candidate.x, leftBounds.center.y, candidate.z);
        if (!leftBounds.Contains(flatCandidate))
            return false;

        position = candidate;
        return true;
    }

    public static bool TryGetVisibleMainCenterline(
        RoadNetworkGraph graph,
        out List<Vector3> centerline)
    {
        centerline = new List<Vector3>();
        if (!Apply(graph))
            return false;

        RoadSegment left = FindRoad(graph, "L1_MAIN_LEFT");
        RoadSegment middle = FindRoad(graph, "L1_MAIN_MIDDLE");
        RoadSegment right = FindRoad(graph, "L1_MAIN_RIGHT");
        if (left == null || middle == null || right == null)
            return false;

        Append(centerline, left.GetWorldPoint(0));
        Append(centerline, left.GetWorldPoint(left.CenterlinePoints.Count - 1));
        Append(centerline, middle.GetWorldPoint(middle.CenterlinePoints.Count - 1));
        Append(centerline, right.GetWorldPoint(right.CenterlinePoints.Count - 1));
        return centerline.Count >= 2;
    }

    private static RoadSegment FindRoad(
        RoadNetworkGraph graph,
        string roadId)
    {
        IReadOnlyList<RoadSegment> roads = graph.Roads;
        for (int i = 0; i < roads.Count; i++)
        {
            if (roads[i] != null && roads[i].RoadId == roadId)
                return roads[i];
        }
        return null;
    }

    private static bool TryGetBounds(
        RoadSegment road,
        out Bounds bounds)
    {
        bounds = default(Bounds);
        if (road == null)
            return false;

        if (road.RoadSurface != null)
        {
            bounds = road.RoadSurface.bounds;
            if (bounds.size.sqrMagnitude > 0.01f)
                return true;
        }

        Renderer renderer = road.GetComponent<Renderer>();
        if (renderer != null)
        {
            bounds = renderer.bounds;
            if (bounds.size.sqrMagnitude > 0.01f)
                return true;
        }
        return false;
    }

    private static void SetWorldCenterline(
        RoadSegment road,
        string firstJunction,
        string lastJunction,
        params Vector3[] worldPoints)
    {
        if (road == null)
            return;

        List<RoadCenterlinePoint> points =
            new List<RoadCenterlinePoint>(worldPoints.Length);
        for (int i = 0; i < worldPoints.Length; i++)
        {
            Vector3 local =
                road.transform.InverseTransformPoint(worldPoints[i]);
            points.Add(new RoadCenterlinePoint(local));
        }

        if (!string.IsNullOrEmpty(firstJunction))
            points[0].junctionId = firstJunction;
        if (!string.IsNullOrEmpty(lastJunction))
            points[points.Count - 1].junctionId = lastJunction;

        road.Configure(
            road.RoadId,
            road.RoadName,
            road.RoadSurface,
            road.RoadWidth,
            road.Type,
            road.SpeedLimitKph,
            RoadTravelDirection.BothDirections,
            points);
    }

    private static void SetJunction(
        RoadNetworkGraph graph,
        string junctionId,
        Vector3 worldPosition)
    {
        IReadOnlyList<RoadJunction> junctions = graph.Junctions;
        for (int i = 0; i < junctions.Count; i++)
        {
            if (junctions[i] == null || junctions[i].id != junctionId)
                continue;

            junctions[i].localPosition =
                graph.transform.InverseTransformPoint(worldPosition);
            return;
        }
    }

    private static void Append(
        List<Vector3> points,
        Vector3 point)
    {
        if (points.Count == 0
            || (points[points.Count - 1] - point).sqrMagnitude > 0.01f)
        {
            points.Add(point);
        }
    }
}
