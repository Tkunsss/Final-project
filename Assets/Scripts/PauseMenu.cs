using UnityEngine;

public sealed class PauseMenu : MonoBehaviour
{
    [SerializeField] private VehicleInput vehicleInput;
    [SerializeField] private GameObject pausePanel;

    private bool isPaused;

    public void Configure(VehicleInput input, GameObject panel)
    {
        vehicleInput = input;
        pausePanel = panel;
        SetPaused(false);
    }

    public bool IsPaused { get { return isPaused; } }

    public void SetPaused(bool paused)
    {
        isPaused = paused;
        Time.timeScale = paused ? 0f : 1f;
        if (pausePanel != null)
            pausePanel.SetActive(paused);
    }

    private void OnDisable()
    {
        SetPaused(false);
    }

    private void OnDestroy()
    {
        SetPaused(false);
    }

}
