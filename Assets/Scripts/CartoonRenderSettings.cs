using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public sealed class CartoonRenderSettings : MonoBehaviour
{
    private void Awake()
    {
        Apply();
    }

    public static void Apply()
    {
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.72f, 0.82f, 1f, 1f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.62f, 0.82f, 0.94f);
        RenderSettings.fogDensity = 0.0025f;
        RenderSettings.fogStartDistance = 90f;
        RenderSettings.fogEndDistance = 420f;

        Light sun = RenderSettings.sun;
        if (sun == null)
        {
            Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional)
                {
                    sun = lights[i];
                    break;
                }
            }
        }

        if (sun != null)
        {
            sun.color = new Color(1f, 0.91f, 0.72f);
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Hard;
            sun.shadowStrength = 0.82f;
        }

        Camera camera = Camera.main;
        if (camera != null)
        {
            var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData != null)
            {
                cameraData.renderPostProcessing = true;
                cameraData.antialiasing =
                    AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                cameraData.antialiasingQuality =
                    AntialiasingQuality.High;
            }
        }

        ConfigureVolume();
    }

    private static void ConfigureVolume()
    {
        Volume volume = FindFirstObjectByType<Volume>();
        if (volume == null)
        {
            GameObject volumeObject = new GameObject("Cartoon Global Volume");
            volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
        }

        VolumeProfile profile = volume.sharedProfile;
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.sharedProfile = profile;
        }

        ColorAdjustments color = profile.Add<ColorAdjustments>(true);
        color.active = true;
        color.postExposure.Override(0.18f);
        color.contrast.Override(20f);
        color.saturation.Override(28f);
        color.colorFilter.Override(new Color(1f, 0.97f, 0.92f, 1f));

        Tonemapping tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.active = true;
        tonemapping.mode.Override(TonemappingMode.Neutral);

        Bloom bloom = profile.Add<Bloom>(true);
        bloom.active = true;
        bloom.threshold.Override(1.15f);
        bloom.intensity.Override(0.18f);
        bloom.scatter.Override(0.7f);

        Vignette vignette = profile.Add<Vignette>(true);
        vignette.active = true;
        vignette.color.Override(new Color(0.12f, 0.16f, 0.22f, 1f));
        vignette.intensity.Override(0.16f);
        vignette.smoothness.Override(0.58f);

        LiftGammaGain liftGammaGain =
            profile.Add<LiftGammaGain>(true);
        liftGammaGain.active = true;
        liftGammaGain.lift.Override(new Vector4(0.035f, 0.03f, 0.02f, 0f));
        liftGammaGain.gamma.Override(new Vector4(-0.025f, -0.015f, 0f, 0f));
    }
}
