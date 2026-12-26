using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace SystemClient
{
    /// <summary>
    /// Whether mouse look is allowed: the pointer is actually locked.
    /// In WebGL the browser owns pointer lock and drops it on Esc without Unity's
    /// Cursor.lockState reliably following, so ask the browser (Plugins/WebGL/PointerLock.jslib).
    /// Elsewhere Cursor.lockState is accurate. No state of its own.
    /// </summary>
    public static class PointerLock
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern int SystemIsPointerLocked();

        [DllImport("__Internal")]
        static extern void SystemRequestPointerLockOnNextInput();

        [DllImport("__Internal")]
        static extern void SystemCancelPointerLock();

        [DllImport("__Internal")]
        static extern void SystemInstallFullscreenKeyboardLock();

        public static bool IsLocked => SystemIsPointerLocked() != 0;

        /// <summary>WebGL: lock on the next key or mouse release (a user gesture).</summary>
        public static void RequestOnNextInput() => SystemRequestPointerLockOnNextInput();

        /// <summary>WebGL: drop a pending lock request and release the lock (a panel needs the cursor).</summary>
        public static void Cancel() => SystemCancelPointerLock();

        /// <summary>WebGL: keep Esc for the game while fullscreen (Keyboard Lock).</summary>
        public static void InstallFullscreenKeyboardLock() => SystemInstallFullscreenKeyboardLock();
#else
        public static bool IsLocked => Cursor.lockState == CursorLockMode.Locked;

        /// <summary>Outside WebGL Cursor.lockState is enough.</summary>
        public static void RequestOnNextInput() { }

        public static void Cancel() { }

        public static void InstallFullscreenKeyboardLock() { }
#endif
    }
}
