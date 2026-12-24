using UnityEngine;
using UnityEngine.InputSystem;

namespace SystemClient
{
    /// <summary>
    /// Third-person camera behind and above the target, with its up vector along the
    /// surface normal under the target. With no target it keeps its scene pose.
    /// Mouse Y pitches the view while the cursor is locked: the camera orbits between
    /// minElevation (15 deg, about 3.5 units above the ground at distance 9; set by eye) and
    /// maxElevation. Pitch is camera-only and never sent.
    /// </summary>
    public sealed class CameraFollow : MonoBehaviour
    {
        [SerializeField] float distance = 9f;
        [SerializeField] float lookHeight = 1f;
        [SerializeField] float sharpness = 8f;

        [Header("Pitch (mouse Y while the cursor is locked)")]
        [SerializeField] float pitchDegreesPerPixel = 0.15f;
        [SerializeField] float startPitch = 25f;
        [SerializeField] float minElevation = 15f;
        [SerializeField] float maxElevation = 80f;

        /// <summary>Set by PlayerRegistry when the local player's capsule exists.</summary>
        public Transform Target { get; set; }

        bool snapped;
        float pitch;

        /// <summary>Jump to the target next frame instead of easing (after travel).</summary>
        public void Snap() => snapped = false;

        void Awake() => pitch = startPitch;

        void LateUpdate()
        {
            if (Target == null) { snapped = false; return; }

            var mouse = Mouse.current;
            if (mouse != null && PointerLock.IsLocked)
                pitch = Mathf.Clamp(pitch - mouse.delta.ReadValue().y * pitchDegreesPerPixel, minElevation, maxElevation);

            float elevation = pitch * Mathf.Deg2Rad;

            Vector3 up = Target.position.normalized;
            Vector3 back = -Vector3.ProjectOnPlane(Target.forward, up).normalized;
            Vector3 desired = Target.position + (back * Mathf.Cos(elevation) + up * Mathf.Sin(elevation)) * distance;

            float t = snapped ? 1f - Mathf.Exp(-sharpness * Time.deltaTime) : 1f;
            snapped = true;
            Vector3 pos = Vector3.Lerp(transform.position, desired, t);
            Vector3 lookAt = Target.position + up * lookHeight;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(lookAt - pos, up));
        }
    }
}
