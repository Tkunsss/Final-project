using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Collider))]
public sealed class BarrierCollisionTrigger : MonoBehaviour
{
    private GameManager gameManager;

    public void Configure(GameManager manager)
    {
        gameManager = manager;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (gameManager == null || other == null)
            return;

        VehicleController entrant =
            other.GetComponentInParent<VehicleController>();
        if (entrant != null)
            gameManager.ReportBarrierCollisionViolation();
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (gameManager == null || collision == null)
            return;

        VehicleController entrant =
            collision.collider == null
                ? null
                : collision.collider.GetComponentInParent<VehicleController>();
        if (entrant != null)
            gameManager.ReportBarrierCollisionViolation();
    }
}
