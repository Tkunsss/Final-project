using System.Collections.Generic;
using UnityEngine;

public enum TrafficSignalState
{
    Red,
    Green,
    Yellow
}

[DisallowMultipleComponent]
public sealed class TrafficLightController : MonoBehaviour
{
    private static int EmissionColorId;
    private static int BaseColorId;
    private static int LegacyColorId;

    [SerializeField] private int intersectionIndex = 0;
    [SerializeField, Min(0.1f)] private float greenDuration = 15f;
    [SerializeField, Min(0.1f)] private float yellowDuration = 3f;
    [SerializeField, Min(0.1f)] private float redDuration = 15f;

    private MeshRenderer[] redRenderers;
    private MeshRenderer[] yellowRenderers;
    private MeshRenderer[] greenRenderers;
    private MeshRenderer[] allRenderers;
    private MeshRenderer[] horizontalRedRenderers;
    private MeshRenderer[] horizontalYellowRenderers;
    private MeshRenderer[] horizontalGreenRenderers;
    private MeshRenderer[] horizontalAllRenderers;
    private bool[] originalEnabledStates;
    private MaterialPropertyBlock[] originalPropertyBlocks;
    private MaterialPropertyBlock propertyBlock;
    private float phaseElapsed;
    private bool isRunning;
    private bool visualStateApplied;

    public int IntersectionIndex { get { return intersectionIndex; } }
    public TrafficSignalState State { get; private set; }

    private void Awake()
    {
        EmissionColorId = Shader.PropertyToID("_EmissionColor");
        BaseColorId = Shader.PropertyToID("_BaseColor");
        LegacyColorId = Shader.PropertyToID("_Color");
        propertyBlock = new MaterialPropertyBlock();
    }

    public void Initialize(
        MeshRenderer[] red,
        MeshRenderer[] yellow,
        MeshRenderer[] green)
    {
        redRenderers = red;
        yellowRenderers = yellow;
        greenRenderers = green;

        List<MeshRenderer> uniqueRenderers = new List<MeshRenderer>();
        HashSet<MeshRenderer> seen = new HashSet<MeshRenderer>();
        AddRenderers(redRenderers, uniqueRenderers, seen);
        AddRenderers(yellowRenderers, uniqueRenderers, seen);
        AddRenderers(greenRenderers, uniqueRenderers, seen);

        allRenderers = uniqueRenderers.ToArray();
        originalEnabledStates = new bool[allRenderers.Length];
        originalPropertyBlocks = new MaterialPropertyBlock[allRenderers.Length];
        for (int i = 0; i < allRenderers.Length; i++)
        {
            originalEnabledStates[i] = allRenderers[i].enabled;
            originalPropertyBlocks[i] = new MaterialPropertyBlock();
            allRenderers[i].GetPropertyBlock(originalPropertyBlocks[i]);
        }

        ConfigureHorizontalVisuals();

        for (int i = 0; i < allRenderers.Length; i++)
        {
            if (allRenderers[i] != null)
                allRenderers[i].enabled = false;
        }
    }

    private void ConfigureHorizontalVisuals()
    {
        horizontalRedRenderers = FindHorizontalRenderers("Red");
        horizontalYellowRenderers = FindHorizontalRenderers("Yellow");
        horizontalGreenRenderers = FindHorizontalRenderers("Green");

        if (horizontalRedRenderers.Length != 2
            || horizontalYellowRenderers.Length != 2
            || horizontalGreenRenderers.Length != 2)
        {
            horizontalRedRenderers = redRenderers;
            horizontalYellowRenderers = yellowRenderers;
            horizontalGreenRenderers = greenRenderers;
            horizontalAllRenderers = allRenderers;
        }
        else
        {
            redRenderers = horizontalRedRenderers;
            yellowRenderers = horizontalYellowRenderers;
            greenRenderers = horizontalGreenRenderers;

            List<MeshRenderer> all = new List<MeshRenderer>();
            HashSet<MeshRenderer> seen = new HashSet<MeshRenderer>();
            AddRenderers(horizontalRedRenderers, all, seen);
            AddRenderers(horizontalYellowRenderers, all, seen);
            AddRenderers(horizontalGreenRenderers, all, seen);
            horizontalAllRenderers = all.ToArray();
        }
    }

    private MeshRenderer[] FindHorizontalRenderers(string colorName)
    {
        string prefix = "HorizontalTrafficLight_I"
            + intersectionIndex.ToString()
            + "_"
            + colorName
            + "_";
        MeshRenderer[] renderers = Object.FindObjectsByType<MeshRenderer>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        List<MeshRenderer> matches = new List<MeshRenderer>(2);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i].gameObject.name.StartsWith(prefix, System.StringComparison.Ordinal))
                matches.Add(renderers[i]);
        }
        return matches.ToArray();
    }

    public void SetRunning(bool running)
    {
        if (isRunning == running && visualStateApplied)
            return;

        isRunning = running;
        phaseElapsed = 0f;
        ApplyState(running ? TrafficSignalState.Green : TrafficSignalState.Red);
        visualStateApplied = true;
    }

    public void RestoreOriginalVisuals()
    {
        isRunning = false;
        phaseElapsed = 0f;
        if (!visualStateApplied)
            return;

        if (horizontalAllRenderers != null)
        {
            for (int i = 0; i < horizontalAllRenderers.Length; i++)
            {
                if (horizontalAllRenderers[i] != null)
                    horizontalAllRenderers[i].enabled = false;
            }
        }

        if (allRenderers != null)
        {
            for (int i = 0; i < allRenderers.Length; i++)
            {
                if (allRenderers[i] == null)
                    continue;

                if (originalPropertyBlocks != null
                    && i < originalPropertyBlocks.Length
                    && originalPropertyBlocks[i] != null)
                    allRenderers[i].SetPropertyBlock(originalPropertyBlocks[i]);
                if (originalEnabledStates != null
                    && i < originalEnabledStates.Length)
                    allRenderers[i].enabled = originalEnabledStates[i];
            }
        }

        visualStateApplied = false;
    }

    private void Update()
    {
        if (!isRunning)
            return;

        phaseElapsed += Time.deltaTime;
        while (phaseElapsed >= GetDuration(State))
        {
            phaseElapsed -= GetDuration(State);
            ApplyState(GetNextState(State));
        }
    }

    private float GetDuration(TrafficSignalState state)
    {
        switch (state)
        {
            case TrafficSignalState.Green:
                return Mathf.Max(0.1f, greenDuration);
            case TrafficSignalState.Yellow:
                return Mathf.Max(0.1f, yellowDuration);
            default:
                return Mathf.Max(0.1f, redDuration);
        }
    }

    private static TrafficSignalState GetNextState(TrafficSignalState state)
    {
        switch (state)
        {
            case TrafficSignalState.Green:
                return TrafficSignalState.Yellow;
            case TrafficSignalState.Yellow:
                return TrafficSignalState.Red;
            default:
                return TrafficSignalState.Green;
        }
    }

    private void ApplyState(TrafficSignalState state)
    {
        State = state;
        SetRenderers(redRenderers, state == TrafficSignalState.Red, Color.red);
        SetRenderers(yellowRenderers, state == TrafficSignalState.Yellow, Color.yellow);
        SetRenderers(greenRenderers, state == TrafficSignalState.Green, Color.green);
    }

    private void EnsurePropertyBlock()
    {
        if (EmissionColorId == 0)
            EmissionColorId = Shader.PropertyToID("_EmissionColor");
        if (BaseColorId == 0)
            BaseColorId = Shader.PropertyToID("_BaseColor");
        if (LegacyColorId == 0)
            LegacyColorId = Shader.PropertyToID("_Color");
        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();
    }

    private void SetRenderers(MeshRenderer[] renderers, bool active, Color color)
    {
        if (renderers == null)
            return;
        EnsurePropertyBlock();

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer renderer = renderers[i];
            if (renderer == null)
                continue;

            renderer.GetPropertyBlock(propertyBlock);
            Color signalColor = active ? color * 2f : Color.black;
            propertyBlock.SetColor(BaseColorId, signalColor);
            propertyBlock.SetColor(LegacyColorId, signalColor);
            propertyBlock.SetColor(EmissionColorId, signalColor);
            renderer.SetPropertyBlock(propertyBlock);
            renderer.enabled = active;
        }
    }

    private static void AddRenderers(
        MeshRenderer[] renderers,
        List<MeshRenderer> results,
        HashSet<MeshRenderer> seen)
    {
        if (renderers == null)
            return;

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer renderer = renderers[i];
            if (renderer != null && seen.Add(renderer))
                results.Add(renderer);
        }
    }
}
