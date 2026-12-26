using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SystemClient
{
    /// <summary>
    /// Applies GlowSettings' bloom values to the Global Volume at startup, on a runtime copy of
    /// the profile (the asset is not changed). Bloom is turned off where GlowSettings says so
    /// (the WebGL fallback). The camera must have post-processing on (SceneBuilder sets it).
    /// Visuals pass 3: sets the disc body globals (_DiscBodyOpacity, _DiscBodyBrightness) from
    /// GlowSettings every frame, so they can be tuned live.
    /// </summary>
    [RequireComponent(typeof(Volume))]
    public sealed class GlowPostFx : MonoBehaviour
    {
        [SerializeField] GlowSettings settings;

        VolumeProfile runtimeProfile;

        void Awake()
        {
            var volume = GetComponent<Volume>();
            if (volume.sharedProfile == null) return;
            runtimeProfile = volume.profile; // instantiates a copy for this run
            if (!runtimeProfile.TryGet(out Bloom bloom)) bloom = runtimeProfile.Add<Bloom>();
            bloom.active = settings.BloomActive;
            bloom.threshold.Override(settings.bloomThreshold);
            bloom.intensity.Override(settings.bloomIntensity);
            bloom.scatter.Override(settings.bloomScatter);
        }

        static readonly int BodyOpacityId = Shader.PropertyToID("_DiscBodyOpacity");
        static readonly int BodyBrightnessId = Shader.PropertyToID("_DiscBodyBrightness");

        void Update()
        {
            Shader.SetGlobalFloat(BodyOpacityId, settings.discBodyOpacity);
            Shader.SetGlobalFloat(BodyBrightnessId, settings.discBodyBrightness);
        }

        void OnDestroy()
        {
            if (runtimeProfile != null) Destroy(runtimeProfile);
        }
    }
}
