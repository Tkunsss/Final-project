using UnityEngine;

public sealed class VehicleLights : MonoBehaviour
{
    [SerializeField] private VehicleController controller;
    [SerializeField] private Renderer[] brakeLightRenderers;
    [SerializeField] private Light[] headlights;
    [SerializeField] private Color normalBrakeColor = new Color(0.15f, 0.01f, 0.01f);
    [SerializeField] private Color brakingColor = new Color(1f, 0.05f, 0.02f);

    private MaterialPropertyBlock propertyBlock;

    public void Configure(
        VehicleController vehicleController,
        Renderer[] brakeLights,
        Light[] vehicleHeadlights)
    {
        controller = vehicleController;
        brakeLightRenderers = brakeLights ?? new Renderer[0];
        headlights = vehicleHeadlights ?? new Light[0];
        propertyBlock = new MaterialPropertyBlock();

        for (int i = 0; i < headlights.Length; i++)
        {
            if (headlights[i] != null)
                headlights[i].enabled = true;
        }
    }

    private void Awake()
    {
        propertyBlock = new MaterialPropertyBlock();
    }

    private void Update()
    {
        if (controller == null || propertyBlock == null)
            return;

        Color color = controller.IsBraking ? brakingColor : normalBrakeColor;
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_Color", color);

        for (int i = 0; i < brakeLightRenderers.Length; i++)
        {
            Renderer renderer = brakeLightRenderers[i];
            if (renderer != null)
                renderer.SetPropertyBlock(propertyBlock);
        }

    }
}
