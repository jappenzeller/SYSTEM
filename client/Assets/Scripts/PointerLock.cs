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

        public static bool IsLocked => SystemIsPointerLocked() != 0;
#else
        public static bool IsLocked => Cursor.lockState == CursorLockMode.Locked;
#endif
    }
}
