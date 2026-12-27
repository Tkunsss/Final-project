
using UnityEngine;

public class RoadCenterline : MonoBehaviour
{
    [Header("Road Center Points")]
    public Transform[] points;

    public float GetTotalLength()
    {
        float total = 0f;

        for (int i = 0; i < points.Length - 1; i++)
        {
            total += Vector3.Distance(
                points[i].position,
                points[i + 1].position
            );
        }

        return total;
    }

    public Vector3 GetMiddlePoint()
    {
        if (points == null || points.Length == 0)
            return transform.position;

        float totalLength = GetTotalLength();
        float halfLength = totalLength / 2f;
        float distance = 0f;

        for (int i = 0; i < points.Length - 1; i++)
        {
            float segmentLength = Vector3.Distance(
                points[i].position,
                points[i + 1].position
            );

            if (distance + segmentLength >= halfLength)
            {
                float t = (halfLength - distance) / segmentLength;

                return Vector3.Lerp(
                    points[i].position,
                    points[i + 1].position,
                    t
                );
            }

            distance += segmentLength;
        }

        return points[points.Length - 1].position;
    }
}
