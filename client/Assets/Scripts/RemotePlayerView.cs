using UnityEngine;

namespace SystemClient
{
    /// <summary>Moves toward the latest server pose with exponential smoothing.</summary>
    public sealed class RemotePlayerView : MonoBehaviour
    {
        [SerializeField] float sharpness = 12f;

        Vector3 targetPosition;
        Quaternion targetRotation = Quaternion.identity;

        public void SetTarget(Vector3 position, Quaternion rotation, bool snap)
        {
            targetPosition = position;
            targetRotation = rotation;
            if (snap) transform.SetPositionAndRotation(position, rotation);
        }

        void Update()
        {
            float t = 1f - Mathf.Exp(-sharpness * Time.deltaTime);
            transform.SetPositionAndRotation(
                Vector3.Lerp(transform.position, targetPosition, t),
                Quaternion.Slerp(transform.rotation, targetRotation, t));
        }
    }
}
