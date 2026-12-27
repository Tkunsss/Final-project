using System;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public sealed class VehicleController : MonoBehaviour
{
    [SerializeField] private VehicleInput vehicleInput;
    [SerializeField] private Rigidbody vehicleBody;
    [SerializeField] private WheelCollider[] allWheels;
    [SerializeField] private WheelCollider[] driveWheels;
    [SerializeField] private WheelCollider[] steeringWheels;
    [SerializeField] private Transform centerOfMassPoint;
    [SerializeField] private Transform resetPoint;

    [SerializeField, Min(0f)] private float maxMotorTorque = 900f;
    [SerializeField, Min(0f)] private float maxReverseTorque = 560f;
    [SerializeField, Min(0f)] private float maxBrakeTorque = 1800f;
    [SerializeField, Min(0f)] private float handbrakeTorque = 3200f;
    [SerializeField, Min(0f)] private float torqueResponse = 1700f;
    [SerializeField, Min(0f)] private float maxSteeringAngle = 36f;
    [SerializeField, Min(1f)] private float topSpeedKph = 65f;
    [SerializeField, Min(1f)] private float reverseTopSpeedKph = 24f;
    [SerializeField, Min(0f)] private float collisionVelocityThreshold = 1f;

    private float currentMotorTorque;

    public float SpeedKph { get; private set; }
    public string Gear { get; private set; } = "N";
    public float SteeringInput { get; private set; }
    public bool IsBraking { get; private set; }

    public event Action<Collision> CollisionEntered;
    public event Action<Collision> CollisionExited;

    public void Configure(
        VehicleInput input,
        Rigidbody body,
        WheelCollider[] allVehicleWheels,
        WheelCollider[] vehicleDriveWheels,
        WheelCollider[] vehicleSteeringWheels,
        Transform centerOfMass,
        Transform spawnPoint)
    {
        vehicleInput = input;
        vehicleBody = body;
        allWheels = allVehicleWheels ?? Array.Empty<WheelCollider>();
        driveWheels = vehicleDriveWheels ?? Array.Empty<WheelCollider>();
        steeringWheels = vehicleSteeringWheels ?? Array.Empty<WheelCollider>();
        centerOfMassPoint = centerOfMass;
        resetPoint = spawnPoint;
        InitializeBody();
    }

    public void SetResetPoint(Transform spawnPoint)
    {
        resetPoint = spawnPoint;
    }

    public void ResetVehicle()
    {
        if (vehicleBody == null || resetPoint == null)
            return;

        ResetVehicleAt(resetPoint.position, resetPoint.rotation);
    }

    public void ResetVehicleAt(Vector3 worldPosition, Quaternion worldRotation)
    {
        if (vehicleBody == null)
            return;

        if (vehicleBody.isKinematic)
            vehicleBody.isKinematic = false;

        vehicleBody.Sleep();
        vehicleBody.position = worldPosition;
        vehicleBody.rotation = worldRotation;
        vehicleBody.linearVelocity = Vector3.zero;
        vehicleBody.angularVelocity = Vector3.zero;

        currentMotorTorque = 0f;
        SetWheelMotorTorque(0f);
        SetWheelBrakeTorque(0f);
        vehicleBody.Sleep();
        vehicleBody.WakeUp();
    }

    private void Awake()
    {
        if (vehicleBody == null)
            vehicleBody = GetComponent<Rigidbody>();
        if (vehicleInput == null)
            vehicleInput = GetComponent<VehicleInput>();
        InitializeBody();
    }

    private void Update()
    {
        if (vehicleInput != null && vehicleInput.ResetPressed)
            ResetVehicle();
    }

    private void FixedUpdate()
    {
        if (vehicleBody == null || vehicleInput == null)
            return;

        float throttle = vehicleInput.Throttle;
        float steer = vehicleInput.Steering;
        float forwardSpeed = Vector3.Dot(vehicleBody.linearVelocity, transform.forward);
        float topSpeedMetersPerSecond = topSpeedKph / 3.6f;
        float reverseTopSpeedMetersPerSecond = reverseTopSpeedKph / 3.6f;

        float targetMotorTorque = 0f;
        float brakeTorque = 0f;
        IsBraking = false;

        if (vehicleInput.Handbrake)
        {
            brakeTorque = handbrakeTorque;
            IsBraking = true;
        }
        else if (throttle > 0f)
        {
            if (forwardSpeed < -0.2f)
            {
                brakeTorque = maxBrakeTorque;
                IsBraking = true;
            }
            else if (forwardSpeed < topSpeedMetersPerSecond)
            {
                targetMotorTorque = maxMotorTorque * throttle;
            }
        }
        else if (throttle < 0f)
        {
            if (forwardSpeed > 0.2f)
            {
                brakeTorque = maxBrakeTorque;
                IsBraking = true;
            }
            else if (forwardSpeed > -reverseTopSpeedMetersPerSecond)
            {
                targetMotorTorque = -maxReverseTorque * -throttle;
            }
        }

        currentMotorTorque = Mathf.MoveTowards(
            currentMotorTorque,
            targetMotorTorque,
            torqueResponse * Time.fixedDeltaTime);

        SetWheelMotorTorque(currentMotorTorque);
        SetWheelBrakeTorque(brakeTorque);

        float speedFactor = Mathf.Clamp01(
            1f - Mathf.Abs(forwardSpeed) / Mathf.Max(0.01f, topSpeedMetersPerSecond));
        float steeringFactor = Mathf.Lerp(0.35f, 1f, speedFactor);
        float steeringAngle = steer * maxSteeringAngle * steeringFactor;
        SteeringInput = steer;

        for (int i = 0; i < steeringWheels.Length; i++)
        {
            if (steeringWheels[i] != null)
                steeringWheels[i].steerAngle = steeringAngle;
        }

        SpeedKph = vehicleBody.linearVelocity.magnitude * 3.6f;
        Gear = throttle < 0f ? "R" : throttle > 0f ? "D" : "N";
    }

    private void InitializeBody()
    {
        if (vehicleBody == null)
            return;

        vehicleBody.constraints = RigidbodyConstraints.FreezeRotationX
            | RigidbodyConstraints.FreezeRotationZ;
        vehicleBody.linearDamping = 0.05f;
        vehicleBody.angularDamping = 2f;
        vehicleBody.interpolation = RigidbodyInterpolation.Interpolate;
        vehicleBody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        if (centerOfMassPoint != null)
            vehicleBody.centerOfMass = centerOfMassPoint.localPosition;
    }

    private void SetWheelMotorTorque(float torque)
    {
        for (int i = 0; i < driveWheels.Length; i++)
        {
            if (driveWheels[i] != null)
                driveWheels[i].motorTorque = torque;
        }
    }

    private void SetWheelBrakeTorque(float torque)
    {
        for (int i = 0; i < allWheels.Length; i++)
        {
            if (allWheels[i] != null)
                allWheels[i].brakeTorque = torque;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        bool hitAITraffic = collision.collider != null
            && collision.collider.GetComponentInParent<AITrafficVehicle>() != null;
        if (!hitAITraffic
            && collision.relativeVelocity.magnitude < collisionVelocityThreshold)
            return;

        Action<Collision> handler = CollisionEntered;
        if (handler != null)
            handler(collision);
    }

    private void OnCollisionExit(Collision collision)
    {
        Action<Collision> handler = CollisionExited;
        if (handler != null)
            handler(collision);
    }
}
