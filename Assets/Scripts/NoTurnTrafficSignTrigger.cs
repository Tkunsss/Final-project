using UnityEngine;

[DisallowMultipleComponent]
public sealed class NoTurnTrafficSignTrigger : MonoBehaviour
{
    private GameManager gameManager;
    private bool prohibitsLeftTurn;
    private bool violationReported;

    public void Configure(GameManager manager, bool noTurnLeft)
    {
        gameManager = manager;
        prohibitsLeftTurn = noTurnLeft;

        BoxCollider trigger = GetComponent<BoxCollider>();
        if (trigger == null)
        {
            Debug.LogError(
                name + " needs a BoxCollider for its no-turn trigger wall.",
                this);
            return;
        }
        trigger.isTrigger = true;
    }

    public void ResetForMission()
    {
        violationReported = false;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (violationReported
            || gameManager == null
            || gameManager.State != DemoGameState.Playing
            || other == null)
        {
            return;
        }

        VehicleController entrant =
            other.GetComponentInParent<VehicleController>();
        if (entrant == null)
            return;

        violationReported = true;
        gameManager.ReportNoTurnSignViolation(prohibitsLeftTurn);
    }
}
