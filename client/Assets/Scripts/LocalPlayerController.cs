using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SystemClient
{
    /// <summary>
    /// Moves the local player along the sphere surface with WASD, turns with mouse X,
    /// and sends update_position at most SendHz times a second, only while moving or turning.
    /// Rotation uses Unity's convention: LookRotation(forward, surface normal), same as the bots.
    /// </summary>
    public sealed class LocalPlayerController : MonoBehaviour
    {
        const float Radius = 301f;        // WORLD_RADIUS 300 + SPAWN_HEIGHT 1
        const float WalkSpeed = 10f;      // units per second along the surface
        const float TurnDegreesPerPixel = 0.2f;
        const float SendHz = 10f;

        DbConnection connection;
        Vector3 position;
        Quaternion rotation;
        bool dirty;
        float lastSendTime = float.NegativeInfinity;

        public void Init(DbConnection conn, Vector3 startPosition, Quaternion startRotation)
        {
            connection = conn;
            position = startPosition.normalized * Radius;
            Vector3 up = position.normalized;
            Vector3 forward = Vector3.ProjectOnPlane(startRotation * Vector3.forward, up);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(Vector3.forward, up);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(Vector3.right, up);
            rotation = Quaternion.LookRotation(forward.normalized, up);
            transform.SetPositionAndRotation(position, rotation);
        }

        void Update()
        {
            if (connection == null) return;

            var keyboard = Keyboard.current;
            var mouse = Mouse.current;

            float strafe = 0f, advance = 0f, yaw = 0f;
            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed) advance += 1f;
                if (keyboard.sKey.isPressed) advance -= 1f;
                if (keyboard.dKey.isPressed) strafe += 1f;
                if (keyboard.aKey.isPressed) strafe -= 1f;
            }
            if (mouse != null) yaw = mouse.delta.ReadValue().x * TurnDegreesPerPixel;

            bool moving = advance != 0f || strafe != 0f;
            bool turning = yaw != 0f;

            if (moving || turning)
            {
                Vector3 up = position.normalized;
                rotation = Quaternion.AngleAxis(yaw, up) * rotation;
                Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, up).normalized;
                Vector3 right = Vector3.Cross(up, forward);

                Vector3 move = forward * advance + right * strafe;
                if (move.sqrMagnitude > 1f) move.Normalize();
                position = (position + move * (WalkSpeed * Time.deltaTime)).normalized * Radius;

                // Keep heading tangent to the surface at the new point, up along the normal.
                Vector3 newUp = position.normalized;
                forward = Vector3.ProjectOnPlane(forward, newUp).normalized;
                rotation = Quaternion.LookRotation(forward, newUp);

                transform.SetPositionAndRotation(position, rotation);
                dirty = true;
            }

            // Rate-limited send; the dirty flag makes sure the final pose after stopping is sent.
            if (dirty && Time.unscaledTime - lastSendTime >= 1f / SendHz)
            {
                lastSendTime = Time.unscaledTime;
                dirty = false;
                connection.Reducers.UpdatePosition(
                    new Vec3(position.x, position.y, position.z),
                    new Quat(rotation.x, rotation.y, rotation.z, rotation.w));
            }
        }
    }
}
