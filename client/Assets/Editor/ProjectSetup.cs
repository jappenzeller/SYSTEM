using UnityEditor;
using UnityEngine;

namespace SystemClient.Editor
{
    /// <summary>Player settings for SYSTEM. Idempotent; run from the menu or with -executeMethod.</summary>
    public static class ProjectSetup
    {
        [MenuItem("SYSTEM/Apply Project Settings")]
        public static void Apply()
        {
            PlayerSettings.companyName = "String Tech";
            PlayerSettings.productName = "SYSTEM";
            PlayerSettings.runInBackground = true;

            // No compression, so any plain static file server can host the WebGL build.
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.emscriptenArgs = "";

            // Enter Play Mode options: left at the Unity 6.7 default (domain reload off).
            // Active input handler: already Input System only (activeInputHandler: 1).

            AssetDatabase.SaveAssets();
            Debug.Log("ProjectSetup: applied company, product, run in background, WebGL compression off.");
        }
    }
}
