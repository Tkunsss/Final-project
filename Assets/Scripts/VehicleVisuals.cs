using System;
using UnityEngine;

[Serializable]
public struct WheelVisualPair
{
    public WheelCollider wheelCollider;
    public Transform wheelVisual;
}

public sealed class VehicleVisuals : MonoBehaviour
{
    [SerializeField] private VehicleController controller;
    [SerializeField] private WheelVisualPair[] wheelPairs;
    [SerializeField] private Transform steeringWheel;
    [SerializeField, Min(0f)] private float steeringWheelAngle = 180f;

    private Quaternion initialSteeringRotation;
    private Quaternion[] wheelRotationOffsets;

    public void Configure(
        VehicleController vehicleController,
        WheelVisualPair[] pairs,
        Transform wheel)
    {
        controller = vehicleController;
        wheelPairs = pairs ?? Array.Empty<WheelVisualPair>();
        steeringWheel = wheel;
        initialSteeringRotation = steeringWheel == null
            ? Quaternion.identity
            : steeringWheel.localRotation;
        CacheWheelRotationOffsets();
    }

    private void Awake()
    {
        CacheWheelRotationOffsets();
    }

    private void LateUpdate()
    {
        if (wheelPairs != null)
        {
            for (int i = 0; i < wheelPairs.Length; i++)
            {
                WheelVisualPair pair = wheelPairs[i];
                if (pair.wheelCollider == null || pair.wheelVisual == null)
                    continue;

                Vector3 position;
                Quaternion rotation;
                pair.wheelCollider.GetWorldPose(out position, out rotation);
                Quaternion rotationOffset = wheelRotationOffsets != null && i < wheelRotationOffsets.Length
                    ? wheelRotationOffsets[i]
                    : Quaternion.identity;
                pair.wheelVisual.SetPositionAndRotation(position, rotation * rotationOffset);
            }
        }

        if (controller != null && steeringWheel != null)
        {
            Quaternion steeringRotation = Quaternion.Euler(
                0f,
                0f,
                -controller.SteeringInput * steeringWheelAngle);
            steeringWheel.localRotation = initialSteeringRotation * steeringRotation;
        }
    }

    private void CacheWheelRotationOffsets()
    {
        if (wheelPairs == null)
        {
            wheelRotationOffsets = Array.Empty<Quaternion>();
            return;
        }

        wheelRotationOffsets = new Quaternion[wheelPairs.Length];
        for (int i = 0; i < wheelPairs.Length; i++)
        {
            WheelVisualPair pair = wheelPairs[i];
            if (pair.wheelCollider == null || pair.wheelVisual == null)
            {
                wheelRotationOffsets[i] = Quaternion.identity;
                continue;
            }

            wheelRotationOffsets[i] = Quaternion.Inverse(pair.wheelCollider.transform.rotation)
                * pair.wheelVisual.rotation;
        }
    }
}
