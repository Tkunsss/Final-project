using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class RoadJunction
{
    public string id;
    public Vector3 localPosition;

    public RoadJunction(string id, Vector3 localPosition)
    {
        this.id = id;
        this.localPosition = localPosition;
    }
}

[Serializable]
public sealed class RoadRouteLeg
{
    public RoadSegment road;
    public int fromPointIndex;
    public int toPointIndex;
    public float distanceOnRoadAtStart;
    public float distanceOnRoadAtEnd;
    public float length;
}

public sealed class RoadRoute
{
    public readonly List<RoadRouteLeg> Legs = new List<RoadRouteLeg>();
    public float TotalLength { get; internal set; }
}

[DisallowMultipleComponent]
public sealed class RoadNetworkGraph : MonoBehaviour
{
    [SerializeField] private string networkId;
    [SerializeField] private bool showNetworkGizmos;
    [SerializeField] private List<RoadSegment> roads = new List<RoadSegment>();
    [SerializeField] private List<RoadJunction> junctions = new List<RoadJunction>();

    public string NetworkId { get { return networkId; } }
    public IReadOnlyList<RoadSegment> Roads { get { return roads; } }
    public IReadOnlyList<RoadJunction> Junctions { get { return junctions; } }

    public void Configure(string id, List<RoadSegment> roadSegments, List<RoadJunction> roadJunctions)
    {
        networkId = id;
        roads = roadSegments ?? new List<RoadSegment>();
        junctions = roadJunctions ?? new List<RoadJunction>();
    }

    public bool TryFindShortestRoute(string startNodeId, string destinationNodeId, out RoadRoute route)
    {
        return TryFindShortestRoute(startNodeId, destinationNodeId, out route, null);
    }

    public bool TryFindShortestRoute(
        string startNodeId,
        string destinationNodeId,
        out RoadRoute route,
        ICollection<string> excludedRoadIds)
    {
        return TryFindShortestRoute(
            startNodeId,
            destinationNodeId,
            out route,
            excludedRoadIds,
            float.PositiveInfinity);
    }

    public bool TryFindShortestRoute(
        string startNodeId,
        string destinationNodeId,
        out RoadRoute route,
        ICollection<string> excludedRoadIds,
        float maximumJunctionConnectionDistance)
    {
        route = null;
        if (string.IsNullOrWhiteSpace(startNodeId) || string.IsNullOrWhiteSpace(destinationNodeId))
            return false;
        if (float.IsNaN(maximumJunctionConnectionDistance)
            || maximumJunctionConnectionDistance < 0f)
            return false;

        Dictionary<string, List<GraphEdge>> adjacency = BuildGraph(
            excludedRoadIds,
            maximumJunctionConnectionDistance);
        if (!adjacency.ContainsKey(startNodeId) || !adjacency.ContainsKey(destinationNodeId))
            return false;

        Dictionary<string, float> distances = new Dictionary<string, float>();
        Dictionary<string, GraphEdge> previousEdges = new Dictionary<string, GraphEdge>();
        HashSet<string> visited = new HashSet<string>();
        foreach (string nodeId in adjacency.Keys)
            distances[nodeId] = float.PositiveInfinity;
        distances[startNodeId] = 0f;

        while (true)
        {
            string current = null;
            float currentDistance = float.PositiveInfinity;
            foreach (KeyValuePair<string, float> pair in distances)
            {
                if (!visited.Contains(pair.Key) && pair.Value < currentDistance)
                {
                    current = pair.Key;
                    currentDistance = pair.Value;
                }
            }

            if (current == null || float.IsPositiveInfinity(currentDistance))
                return false;
            if (current == destinationNodeId)
                break;

            visited.Add(current);
            List<GraphEdge> edges = adjacency[current];
            for (int i = 0; i < edges.Count; i++)
            {
                GraphEdge edge = edges[i];
                if (visited.Contains(edge.ToNode))
                    continue;

                float candidate = currentDistance + edge.Length;
                if (candidate < distances[edge.ToNode])
                {
                    distances[edge.ToNode] = candidate;
                    previousEdges[edge.ToNode] = edge;
                }
            }
        }

        List<GraphEdge> reversedEdges = new List<GraphEdge>();
        string cursor = destinationNodeId;
        while (cursor != startNodeId)
        {
            GraphEdge edge;
            if (!previousEdges.TryGetValue(cursor, out edge))
                return false;

            reversedEdges.Add(edge);
            cursor = edge.FromNode;
        }

        route = new RoadRoute();
        for (int i = reversedEdges.Count - 1; i >= 0; i--)
        {
            GraphEdge edge = reversedEdges[i];
            route.Legs.Add(new RoadRouteLeg
            {
                road = edge.Road,
                fromPointIndex = edge.FromPointIndex,
                toPointIndex = edge.ToPointIndex,
                distanceOnRoadAtStart = edge.DistanceOnRoadAtStart,
                distanceOnRoadAtEnd = edge.DistanceOnRoadAtEnd,
                length = edge.Length
            });
        }

        route.TotalLength = distances[destinationNodeId];
        return true;
    }

    public bool TryGetRouteProgress(
        RoadRoute route,
        RoadSegment currentRoad,
        float distanceAlongCurrentRoad,
        out float progressPercent,
        out float remainingDistance,
        out bool isOnRoute)
    {
        progressPercent = 0f;
        remainingDistance = route == null ? 0f : route.TotalLength;
        isOnRoute = false;
        if (route == null || currentRoad == null || route.TotalLength <= Mathf.Epsilon)
            return false;

        float distanceBeforeLeg = 0f;
        for (int i = 0; i < route.Legs.Count; i++)
        {
            RoadRouteLeg leg = route.Legs[i];
            if (leg.road == currentRoad)
            {
                float minimum = Mathf.Min(leg.distanceOnRoadAtStart, leg.distanceOnRoadAtEnd);
                float maximum = Mathf.Max(leg.distanceOnRoadAtStart, leg.distanceOnRoadAtEnd);
                if (distanceAlongCurrentRoad >= minimum - 2f && distanceAlongCurrentRoad <= maximum + 2f)
                {
                    float distanceWithinLeg = Mathf.Clamp(
                        Mathf.Abs(distanceAlongCurrentRoad - leg.distanceOnRoadAtStart),
                        0f,
                        leg.length);
                    float travelled = distanceBeforeLeg + distanceWithinLeg;
                    progressPercent = Mathf.Clamp01(travelled / route.TotalLength) * 100f;
                    remainingDistance = Mathf.Max(0f, route.TotalLength - travelled);
                    isOnRoute = true;
                    return true;
                }
            }

            distanceBeforeLeg += leg.length;
        }

        return true;
    }

    public bool TryFindNearestRoad(
        Vector3 worldPosition,
        Vector3 vehicleForward,
        IList<RoadSegment> candidates,
        out RoadSegment selectedRoad,
        out RoadProjection selectedProjection)
    {
        selectedRoad = null;
        selectedProjection = default(RoadProjection);
        if (candidates == null)
            return false;

        Vector3 flatForward = Vector3.ProjectOnPlane(vehicleForward, Vector3.up).normalized;
        float bestScore = float.PositiveInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            RoadSegment road = candidates[i];
            if (road == null)
                continue;

            RoadProjection projection;
            if (!road.TryProject(worldPosition, out projection))
                continue;

            float alignment = Vector3.Dot(flatForward, projection.tangent);
            if (road.TravelDirection == RoadTravelDirection.AgainstCenterline)
                alignment = -alignment;
            else if (road.TravelDirection == RoadTravelDirection.BothDirections)
                alignment = Mathf.Abs(alignment);

            float score = projection.lateralDistance - Mathf.Max(0f, alignment) * 0.1f;
            if (score < bestScore)
            {
                bestScore = score;
                selectedRoad = road;
                selectedProjection = projection;
            }
        }

        return selectedRoad != null;
    }

    public bool IsDrivingAgainstConfiguredDirection(RoadSegment road, Vector3 worldPosition, Vector3 vehicleForward)
    {
        if (road == null || road.TravelDirection == RoadTravelDirection.BothDirections)
            return false;

        RoadProjection projection;
        if (!road.TryProject(worldPosition, out projection))
            return false;

        float directionDot = Vector3.Dot(
            Vector3.ProjectOnPlane(vehicleForward, Vector3.up).normalized,
            projection.tangent);

        return road.TravelDirection == RoadTravelDirection.AlongCenterline
            ? directionDot < 0f
            : directionDot > 0f;
    }

    public List<string> ValidateGraph()
    {
        List<string> errors = new List<string>();
        HashSet<string> roadIds = new HashSet<string>();

        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            if (road == null)
            {
                errors.Add("Network contains an unassigned road segment.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(road.RoadId))
                errors.Add("A road segment has no ID: " + road.name);
            else if (!roadIds.Add(road.RoadId))
                errors.Add("Duplicate road ID: " + road.RoadId);

            if (road.CenterlinePoints.Count < 2)
                errors.Add("Road needs at least two centerline points: " + road.name);
            if (road.RoadSurface == null)
                errors.Add("Road has no surface collider: " + road.name);
        }

        HashSet<string> junctionIds = new HashSet<string>();
        for (int i = 0; i < junctions.Count; i++)
        {
            RoadJunction junction = junctions[i];
            if (junction == null || string.IsNullOrWhiteSpace(junction.id))
            {
                errors.Add("Network contains a junction with no ID.");
                continue;
            }

            if (!junctionIds.Add(junction.id))
                errors.Add("Duplicate junction ID: " + junction.id);
        }

        return errors;
    }

    private void OnDrawGizmos()
    {
        if (!showNetworkGizmos)
            return;

        for (int i = 0; i < roads.Count; i++)
        {
            RoadSegment road = roads[i];
            if (road == null || road.CenterlinePoints.Count < 2)
                continue;

            Gizmos.color = road.Type == RoadType.ConstructionDetour
                ? new Color(1f, 0.55f, 0.1f, 1f)
                : new Color(0.1f, 0.8f, 1f, 1f);

            for (int pointIndex = 0; pointIndex < road.CenterlinePoints.Count - 1; pointIndex++)
            {
                Vector3 start = road.GetWorldPoint(pointIndex);
                Vector3 end = road.GetWorldPoint(pointIndex + 1);
                Gizmos.DrawLine(start, end);

                if (road.CenterlinePoints[pointIndex + 1].blockedFromPrevious)
                {
                    Gizmos.color = Color.red;
                    Gizmos.DrawLine(start + Vector3.up * 0.25f, end + Vector3.up * 0.25f);
                    Gizmos.color = new Color(1f, 0.55f, 0.1f, 1f);
                }
            }
        }

        for (int i = 0; i < junctions.Count; i++)
        {
            RoadJunction junction = junctions[i];
            if (junction == null)
                continue;

            Gizmos.color = Color.magenta;
            Gizmos.DrawSphere(transform.TransformPoint(junction.localPosition), 1f);
        }
    }

    private Dictionary<string, List<GraphEdge>> BuildGraph(
        ICollection<string> excludedRoadIds,
        float maximumJunctionConnectionDistance)
    {
        Dictionary<RoadSegment, string[]> junctionNodeIds =
            float.IsPositiveInfinity(maximumJunctionConnectionDistance)
                ? null
                : BuildJunctionNodeIds(
                    excludedRoadIds,
                    maximumJunctionConnectionDistance);
        Dictionary<string, List<GraphEdge>> adjacency = new Dictionary<string, List<GraphEdge>>();
        for (int roadIndex = 0; roadIndex < roads.Count; roadIndex++)
        {
            RoadSegment road = roads[roadIndex];
            if (road == null || road.CenterlinePoints.Count < 2)
                continue;
            if (excludedRoadIds != null && excludedRoadIds.Contains(road.RoadId))
                continue;

            float distanceFromStart = 0f;
            for (int pointIndex = 0; pointIndex < road.CenterlinePoints.Count - 1; pointIndex++)
            {
                RoadCenterlinePoint first = road.CenterlinePoints[pointIndex];
                RoadCenterlinePoint second = road.CenterlinePoints[pointIndex + 1];
                string fromNode = GetNodeId(
                    road,
                    pointIndex,
                    first,
                    junctionNodeIds);
                string toNode = GetNodeId(
                    road,
                    pointIndex + 1,
                    second,
                    junctionNodeIds);
                Vector3 worldStart = road.GetWorldPoint(pointIndex);
                Vector3 worldEnd = road.GetWorldPoint(pointIndex + 1);
                float length = Vector3.Distance(worldStart, worldEnd);

                EnsureNode(adjacency, fromNode);
                EnsureNode(adjacency, toNode);

                if (length > Mathf.Epsilon && !second.blockedFromPrevious)
                {
                    if (road.TravelDirection != RoadTravelDirection.AgainstCenterline)
                    {
                        AddEdge(adjacency, new GraphEdge(
                            fromNode, toNode, road, pointIndex, pointIndex + 1,
                            distanceFromStart, distanceFromStart + length, length));
                    }

                    if (road.TravelDirection != RoadTravelDirection.AlongCenterline)
                    {
                        AddEdge(adjacency, new GraphEdge(
                            toNode, fromNode, road, pointIndex + 1, pointIndex,
                            distanceFromStart + length, distanceFromStart, length));
                    }
                }

                distanceFromStart += length;
            }
        }

        return adjacency;
    }

    private Dictionary<RoadSegment, string[]> BuildJunctionNodeIds(
        ICollection<string> excludedRoadIds,
        float maximumJunctionConnectionDistance)
    {
        Dictionary<string, List<JunctionOccurrence>> occurrencesById =
            new Dictionary<string, List<JunctionOccurrence>>();
        for (int roadIndex = 0; roadIndex < roads.Count; roadIndex++)
        {
            RoadSegment road = roads[roadIndex];
            if (road == null || road.CenterlinePoints == null)
                continue;
            if (excludedRoadIds != null
                && excludedRoadIds.Contains(road.RoadId))
            {
                continue;
            }

            for (int pointIndex = 0;
                 pointIndex < road.CenterlinePoints.Count;
                 pointIndex++)
            {
                string junctionId = road.CenterlinePoints[pointIndex].junctionId;
                if (string.IsNullOrWhiteSpace(junctionId))
                    continue;

                List<JunctionOccurrence> occurrences;
                if (!occurrencesById.TryGetValue(junctionId, out occurrences))
                {
                    occurrences = new List<JunctionOccurrence>();
                    occurrencesById.Add(junctionId, occurrences);
                }

                occurrences.Add(new JunctionOccurrence
                {
                    Road = road,
                    PointIndex = pointIndex,
                    Position = road.GetWorldPoint(pointIndex)
                });
            }
        }

        Dictionary<RoadSegment, string[]> resolvedNodeIds =
            new Dictionary<RoadSegment, string[]>();
        foreach (KeyValuePair<string, List<JunctionOccurrence>> pair
                 in occurrencesById)
        {
            List<List<JunctionOccurrence>> clusters =
                new List<List<JunctionOccurrence>>();
            for (int occurrenceIndex = 0;
                 occurrenceIndex < pair.Value.Count;
                 occurrenceIndex++)
            {
                JunctionOccurrence occurrence = pair.Value[occurrenceIndex];
                List<JunctionOccurrence> matchingCluster = null;
                for (int clusterIndex = 0;
                     clusterIndex < clusters.Count;
                     clusterIndex++)
                {
                    List<JunctionOccurrence> cluster = clusters[clusterIndex];
                    bool isWithinRange = true;
                    for (int memberIndex = 0;
                         memberIndex < cluster.Count;
                         memberIndex++)
                    {
                        if (GetFlatDistance(
                                occurrence.Position,
                                cluster[memberIndex].Position)
                            > maximumJunctionConnectionDistance)
                        {
                            isWithinRange = false;
                            break;
                        }
                    }

                    if (isWithinRange)
                    {
                        matchingCluster = cluster;
                        break;
                    }
                }

                if (matchingCluster == null)
                {
                    matchingCluster = new List<JunctionOccurrence>();
                    clusters.Add(matchingCluster);
                }
                matchingCluster.Add(occurrence);
            }

            int primaryClusterIndex = 0;
            for (int clusterIndex = 1;
                 clusterIndex < clusters.Count;
                 clusterIndex++)
            {
                if (clusters[clusterIndex].Count
                    > clusters[primaryClusterIndex].Count)
                {
                    primaryClusterIndex = clusterIndex;
                }
            }

            for (int clusterIndex = 0;
                 clusterIndex < clusters.Count;
                 clusterIndex++)
            {
                string nodeId = clusterIndex == primaryClusterIndex
                    ? pair.Key
                    : pair.Key + ":spatial:" + clusterIndex;
                List<JunctionOccurrence> cluster = clusters[clusterIndex];
                for (int memberIndex = 0;
                     memberIndex < cluster.Count;
                     memberIndex++)
                {
                    JunctionOccurrence occurrence = cluster[memberIndex];
                    string[] nodeIds;
                    if (!resolvedNodeIds.TryGetValue(
                            occurrence.Road,
                            out nodeIds))
                    {
                        nodeIds = new string[
                            occurrence.Road.CenterlinePoints.Count];
                        resolvedNodeIds.Add(occurrence.Road, nodeIds);
                    }

                    nodeIds[occurrence.PointIndex] = nodeId;
                }
            }
        }

        return resolvedNodeIds;
    }

    private static string GetNodeId(RoadSegment road, int pointIndex, RoadCenterlinePoint point)
    {
        if (!string.IsNullOrWhiteSpace(point.junctionId))
            return point.junctionId;

        return road.RoadId + ":point:" + pointIndex;
    }

    private static string GetNodeId(
        RoadSegment road,
        int pointIndex,
        RoadCenterlinePoint point,
        Dictionary<RoadSegment, string[]> junctionNodeIds)
    {
        if (!string.IsNullOrWhiteSpace(point.junctionId))
        {
            string[] nodeIds;
            if (junctionNodeIds != null
                && junctionNodeIds.TryGetValue(road, out nodeIds)
                && pointIndex < nodeIds.Length
                && !string.IsNullOrWhiteSpace(nodeIds[pointIndex]))
            {
                return nodeIds[pointIndex];
            }
        }

        return GetNodeId(road, pointIndex, point);
    }

    private static float GetFlatDistance(Vector3 first, Vector3 second)
    {
        Vector2 firstFlat = new Vector2(first.x, first.z);
        Vector2 secondFlat = new Vector2(second.x, second.z);
        return Vector2.Distance(firstFlat, secondFlat);
    }

    private sealed class JunctionOccurrence
    {
        public RoadSegment Road;
        public int PointIndex;
        public Vector3 Position;
    }

    private static void EnsureNode(Dictionary<string, List<GraphEdge>> adjacency, string nodeId)
    {
        if (!adjacency.ContainsKey(nodeId))
            adjacency.Add(nodeId, new List<GraphEdge>());
    }

    private static void AddEdge(Dictionary<string, List<GraphEdge>> adjacency, GraphEdge edge)
    {
        adjacency[edge.FromNode].Add(edge);
    }

    private struct GraphEdge
    {
        public readonly string FromNode;
        public readonly string ToNode;
        public readonly RoadSegment Road;
        public readonly int FromPointIndex;
        public readonly int ToPointIndex;
        public readonly float DistanceOnRoadAtStart;
        public readonly float DistanceOnRoadAtEnd;
        public readonly float Length;

        public GraphEdge(
            string fromNode,
            string toNode,
            RoadSegment road,
            int fromPointIndex,
            int toPointIndex,
            float distanceOnRoadAtStart,
            float distanceOnRoadAtEnd,
            float length)
        {
            FromNode = fromNode;
            ToNode = toNode;
            Road = road;
            FromPointIndex = fromPointIndex;
            ToPointIndex = toPointIndex;
            DistanceOnRoadAtStart = distanceOnRoadAtStart;
            DistanceOnRoadAtEnd = distanceOnRoadAtEnd;
            Length = length;
        }
    }
}
