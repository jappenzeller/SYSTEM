using UnityEngine;

namespace SystemClient
{
    /// <summary>
    /// Third-person camera behind and above the target, with its up vector along the
    /// surface normal under the target. With no target it keeps its scene pose.
    /// </summary>
    public sealed class CameraFollow : MonoBehaviour
    {
        [SerializeField] float distance = 12f;
        [SerializeField] float height = 6f;
        [SerializeField] float lookHeight = 1f;
        [SerializeField] float sharpness = 8f;

        /// <summary>Set by PlayerRegistry when the local player's capsule exists.</summary>
        public Transform Target { get; set; }

        bool snapped;

        void LateUpdate()
        {
            if (Target == null) { snapped = false; return; }

            Vector3 up = Target.position.normalized;
            Vector3 back = -Vector3.ProjectOnPlane(Target.forward, up).normalized;
            Vector3 desired = Target.position + back * distance + up * height;

            float t = snapped ? 1f - Mathf.Exp(-sharpness * Time.deltaTime) : 1f;
            snapped = true;
            Vector3 pos = Vector3.Lerp(transform.position, desired, t);
            Vector3 lookAt = Target.position + up * lookHeight;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(lookAt - pos, up));
        }
    }
}
