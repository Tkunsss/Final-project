using UnityEngine;

[DisallowMultipleComponent]
public sealed class TrafficLightTrigger : MonoBehaviour
{
    [SerializeField] private TrafficLightController controller = null;
    [SerializeField, Range(-1, 1)] private int approachSign = 1;
    [SerializeField, Min(0.1f)] private float halfRoadWidth = 8f;
    [SerializeField, Min(1f)] private float rearmDistance = 22f;

    private VehicleController vehicleController;
    private Rigidbody vehicleBody;
    private GameManager gameManager;
    private Vector3 approachDirection;
    private Vector3 intersectionCenter;
    private Vector3 previousPosition;
    private bool initialized;
    private bool crossingConsumed;

    public TrafficLightController Controller { get { return controller; } }
    public int ApproachSign { get { return approachSign; } }
    public Vector3 ApproachDirection { get { return approachDirection; } }

    public bool Initialize(
        VehicleController playerVehicle,
        GameManager manager,
        Vector3 worldApproachDirection,
        Vector3 stopLinePosition,
        Vector3 junctionPosition)
    {
        if (controller == null || playerVehicle == null || manager == null)
        {
            Debug.LogError(name + " is missing its controller, player vehicle, or GameManager.", this);
            return false;
        }

        vehicleController = playerVehicle;
        vehicleBody = playerVehicle.GetComponent<Rigidbody>();
        if (vehicleBody == null)
        {
            Debug.LogError(name + " could not find a Rigidbody on the player vehicle.", this);
            return false;
        }

        gameManager = manager;
        approachDirection = Vector3.ProjectOnPlane(worldApproachDirection, Vector3.up).normalized;
        if (approachDirection.sqrMagnitude < 0.9f)
        {
            Debug.LogError(name + " has an invalid approach direction.", this);
            return false;
        }

        transform.position = stopLinePosition;
        intersectionCenter = junctionPosition;
        previousPosition = vehicleBody.position;
        crossingConsumed = false;
        initialized = true;
        return true;
    }

    private void FixedUpdate()
    {
        if (!initialized)
            return;

        Vector3 currentPosition = vehicleBody.position;
        Vector3 flatFromIntersection = Vector3.ProjectOnPlane(
            currentPosition - intersectionCenter,
            Vector3.up);

        if (crossingConsumed && flatFromIntersection.magnitude > rearmDistance)
            crossingConsumed = false;

        if (!crossingConsumed
            && gameManager.State == DemoGameState.Playing
            && CrossedStopLine(previousPosition, currentPosition)
            && Vector3.Dot(vehicleBody.linearVelocity, approachDirection) > 0.5f
            && IsWithinRoadWidth(currentPosition))
        {
            crossingConsumed = true;
            ReportSignalState();
        }

        previousPosition = currentPosition;
    }

    private bool CrossedStopLine(Vector3 previous, Vector3 current)
    {
        float previousSide = Vector3.Dot(previous - transform.position, approachDirection);
        float currentSide = Vector3.Dot(current - transform.position, approachDirection);
        return previousSide < 0f && currentSide >= 0f;
    }

    private bool IsWithinRoadWidth(Vector3 position)
    {
        Vector3 lateral = Vector3.Cross(Vector3.up, approachDirection).normalized;
        float lateralDistance = Mathf.Abs(Vector3.Dot(position - transform.position, lateral));
        return lateralDistance <= halfRoadWidth;
    }

    private void ReportSignalState()
    {
        switch (controller.State)
        {
            case TrafficSignalState.Red:
                gameManager.ReportRedLightViolation();
                break;
            case TrafficSignalState.Yellow:
                gameManager.ReportYellowLightWarning();
                break;
        }
    }
}
