using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SystemClient
{
    /// <summary>
    /// Moves the local player along the sphere surface with WASD, turns with mouse X,
    /// and sends update_position at most SendHz times a second, only while moving or turning.
    /// Rotation uses Unity's convention: LookRotation(forward, surface normal), same as the bots.
    /// Cursor: a click locks and hides it (a user gesture, so it also works in WebGL); Esc
    /// releases it. Mouse look only while locked. This component exists only once the local
    /// player has joined, so the cursor stays free while the join panel shows.
    /// Travel: from the Travel call until the player row arrives with the new world, the avatar
    /// holds still and sends no position (a pre-travel position would move the player back on
    /// the server). ArriveAt then places it at the row's pose.
    /// </summary>
    public sealed class LocalPlayerController : MonoBehaviour
    {
        const float Radius = WorldConstants.PlayerRadius;
        const float WalkSpeed = 10f;      // units per second along the surface
        const float TurnDegreesPerPixel = 0.2f;
        const float SendHz = 10f;
        /// <summary>A hold that no row update ends (lost reply) lifts itself after this long.</summary>
        const float HoldTimeoutSeconds = 5f;

        DbConnection connection;
        Vector3 position;
        Quaternion rotation;
        bool dirty;
        float lastSendTime = float.NegativeInfinity;
        float lockRequestedAt = float.NegativeInfinity;
        float holdUntil = float.NegativeInfinity;
        int lockRequestFrame = -1;

        /// <summary>True while waiting for a travel to land: no movement, no position sends.</summary>
        public bool Holding => Time.unscaledTime < holdUntil;

        /// <summary>Called right before the Travel reducer is invoked.</summary>
        public void BeginHold()
        {
            holdUntil = Time.unscaledTime + HoldTimeoutSeconds;
            dirty = false;
        }

        /// <summary>Travel failed: walk on from where the avatar is.</summary>
        public void EndHold() => holdUntil = float.NegativeInfinity;

        /// <summary>The player row moved to another world: take its pose and end the hold.</summary>
        public void ArriveAt(Vector3 rowPosition, Quaternion rowRotation)
        {
            Place(rowPosition, rowRotation);
            dirty = false;
            EndHold();
        }

        /// <summary>
        /// False while a panel needs the mouse (e.g. the crystal panel): the cursor is released
        /// and clicks don't lock it.
        /// </summary>
        public bool CursorLockAllowed { get; set; } = true;

        /// <summary>
        /// A panel closed (visuals pass 3): allow the lock again, lock and hide the cursor. Esc in
        /// the same frame is ignored (it was the panel's close key). In WebGL the browser grants
        /// the lock on the next key or mouse release.
        /// </summary>
        public void RequestLock()
        {
            CursorLockAllowed = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            lockRequestedAt = Time.unscaledTime;
            lockRequestFrame = Time.frameCount;
            PointerLock.RequestOnNextInput();
        }

        public void Init(DbConnection conn, Vector3 startPosition, Quaternion startRotation)
        {
            PointerLock.InstallFullscreenKeyboardLock();
            connection = conn;
            Place(startPosition, startRotation);
        }

        void Place(Vector3 rowPosition, Quaternion rowRotation)
        {
            position = rowPosition.normalized * Radius;
            Vector3 up = position.normalized;
            Vector3 forward = Vector3.ProjectOnPlane(rowRotation * Vector3.forward, up);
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
            UpdateCursorLock(keyboard, mouse);
            if (Holding) return;
            if (mouse != null && PointerLock.IsLocked) yaw = mouse.delta.ReadValue().x * TurnDegreesPerPixel;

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

        void UpdateCursorLock(Keyboard keyboard, Mouse mouse)
        {
            // WebGL: the browser drops pointer lock on Esc without Unity seeing it. Bring
            // Cursor.lockState back in step so the next click requests the lock again. Skip a
            // short window after a request, while the browser is still granting it.
            bool browserUnlocked = !PointerLock.IsLocked && Time.unscaledTime - lockRequestedAt > 0.5f;
            if (Cursor.lockState == CursorLockMode.Locked && browserUnlocked)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            if (!CursorLockAllowed)
            {
                if (Cursor.lockState != CursorLockMode.None || PointerLock.IsLocked)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    PointerLock.Cancel(); // WebGL: drop a pending request, release the lock
                }
                return;
            }

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && Time.frameCount != lockRequestFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                lockRequestedAt = Time.unscaledTime;
            }
        }

        void OnDisable()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
