using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SystemClient
{
    /// <summary>
    /// Applies GlowSettings' bloom values to the Global Volume at startup, on a runtime copy of
    /// the profile (the asset is not changed). Bloom is turned off where GlowSettings says so
    /// (the WebGL fallback). The camera must have post-processing on (SceneBuilder sets it).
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

        void OnDestroy()
        {
            if (runtimeProfile != null) Destroy(runtimeProfile);
        }
    }
}
