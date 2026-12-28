using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public sealed class ThirdPersonVehicleCamera : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private bool driverView = true;
    [SerializeField] private Vector3 driverViewOffset = new Vector3(-0.4f, 1.5f, -0.65f);
    [SerializeField] private Vector3 driverViewRotation = new Vector3(2f, 0f, 0f);
    [SerializeField] private Vector3 chaseOffset = new Vector3(0f, 12f, -30f);
    [SerializeField] private Vector3 chaseLookOffset = new Vector3(0f, 1.2f, 10f);
    [SerializeField, Min(0f)] private float mouseSensitivity = 0.15f;
    [SerializeField, Range(0f, 89f)] private float minimumOrbitPitch = 5f;
    [SerializeField, Range(0f, 89f)] private float maximumOrbitPitch = 65f;
    [SerializeField, Min(0f)] private float positionSmoothTime = 0.12f;
    [SerializeField, Min(0f)] private float rotationSmoothTime = 0.08f;

    private float orbitYawOffset;
    private float orbitPitch;
    private float orbitDistance;
    private Vector3 positionVelocity;
    private bool orbitInitialized;
    private Renderer windshieldRenderer;
    private bool windshieldWasEnabled;

    public bool IsDriverView
    {
        get { return driverView; }
    }

    public void Configure(Transform followTarget)
    {
        RestoreWindshield();
        target = followTarget;
        CacheWindshield();
        if (Application.isPlaying)
            UpdateWindshieldVisibility();
        orbitInitialized = false;
    }

    public void ToggleView()
    {
        driverView = !driverView;
        if (!driverView)
            orbitInitialized = false;
        UpdateWindshieldVisibility();
    }

    private void Awake()
    {
        CacheWindshield();
        UpdateWindshieldVisibility();
        InitializeOrbit();
    }

    private void OnDestroy()
    {
        RestoreWindshield();
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.cKey.wasPressedThisFrame)
            ToggleView();

        if (driverView)
            return;

        if (!orbitInitialized)
            InitializeOrbit();

        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.rightButton.isPressed)
            return;

        Vector2 mouseDelta = mouse.delta.ReadValue();
        orbitYawOffset += mouseDelta.x * mouseSensitivity;
        orbitPitch = Mathf.Clamp(
            orbitPitch - mouseDelta.y * mouseSensitivity,
            minimumOrbitPitch,
            maximumOrbitPitch);
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        if (driverView)
        {
            transform.position = target.TransformPoint(driverViewOffset);
            transform.rotation = target.rotation * Quaternion.Euler(driverViewRotation);
            return;
        }

        if (!orbitInitialized)
            InitializeOrbit();

        float yaw = target.eulerAngles.y + orbitYawOffset;
        Quaternion orbitRotation = Quaternion.Euler(orbitPitch, yaw, 0f);
        Vector3 desiredPosition = target.position
            + orbitRotation * (Vector3.back * orbitDistance);

        transform.position = Vector3.SmoothDamp(
            transform.position,
            desiredPosition,
            ref positionVelocity,
            positionSmoothTime);

        Vector3 lookPosition = target.TransformPoint(chaseLookOffset);
        Vector3 lookDirection = lookPosition - transform.position;
        if (lookDirection.sqrMagnitude > 0.001f)
        {
            Quaternion desiredRotation = Quaternion.LookRotation(lookDirection, Vector3.up);
            transform.rotation = rotationSmoothTime > 0f
                ? Quaternion.Slerp(
                    transform.rotation,
                    desiredRotation,
                    1f - Mathf.Exp(-Time.deltaTime / rotationSmoothTime))
                : desiredRotation;
        }
    }

    private void CacheWindshield()
    {
        if (target == null)
            return;

        Transform windshield = target.Find("VehicleWindshield");
        if (windshield == null)
            return;

        windshieldRenderer = windshield.GetComponent<Renderer>();
        if (windshieldRenderer != null)
            windshieldWasEnabled = windshieldRenderer.enabled;
    }

    private void UpdateWindshieldVisibility()
    {
        if (windshieldRenderer != null)
            windshieldRenderer.enabled = !driverView && windshieldWasEnabled;
    }

    private void RestoreWindshield()
    {
        if (windshieldRenderer != null)
            windshieldRenderer.enabled = windshieldWasEnabled;

        windshieldRenderer = null;
    }

    private void InitializeOrbit()
    {
        if (target == null)
            return;

        orbitDistance = chaseOffset.magnitude;
        if (orbitDistance <= 0.001f)
            orbitDistance = 10f;

        orbitYawOffset = Mathf.Atan2(-chaseOffset.x, -chaseOffset.z) * Mathf.Rad2Deg;
        orbitPitch = Mathf.Atan2(
            chaseOffset.y,
            Mathf.Sqrt(chaseOffset.x * chaseOffset.x + chaseOffset.z * chaseOffset.z))
            * Mathf.Rad2Deg;
        orbitPitch = Mathf.Clamp(
            orbitPitch,
            Mathf.Min(minimumOrbitPitch, maximumOrbitPitch),
            Mathf.Max(minimumOrbitPitch, maximumOrbitPitch));
        orbitInitialized = true;
    }
}
