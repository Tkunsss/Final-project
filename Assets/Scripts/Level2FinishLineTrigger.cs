using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class Level2FinishLineTrigger : MonoBehaviour
{
    private GameManager gameManager;

    private void Awake()
    {
        BoxCollider trigger = GetComponent<BoxCollider>();
        trigger.isTrigger = true;
        if (gameManager == null)
            gameManager = FindFirstObjectByType<GameManager>();
        if (gameManager == null)
            Debug.LogError("Level 2 finish line could not find a GameManager.", this);
    }

    public void Configure(GameManager manager)
    {
        gameManager = manager;
        GetComponent<BoxCollider>().isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (gameManager == null || other == null)
            return;

        VehicleController entrant =
            other.GetComponentInParent<VehicleController>();
        if (entrant != null)
            gameManager.OnLevel2FinishLineEntered(entrant);
    }
}
