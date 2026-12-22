using SpacetimeDB;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SystemClient.Editor
{
    /// <summary>
    /// Builds Assets/Scenes/World.unity from scratch. Run from the menu or with
    /// -executeMethod SystemClient.Editor.SceneBuilder.BuildWorldScene.
    /// </summary>
    public static class SceneBuilder
    {
        const string ScenePath = "Assets/Scenes/World.unity";
        const string SampleScenePath = "Assets/Scenes/SampleScene.unity";
        const string MaterialsFolder = "Assets/Materials";
        const string VolumeProfilePath = "Assets/Settings/WorldVolumeProfile.asset";
        const string SampleVolumeProfilePath = "Assets/Settings/SampleSceneProfile.asset";
        const string WorldMeshPath = "Assets/Legacy/Meshes/HighResSphere_LOD1.asset";
        const string WorldShaderName = "SYSTEM/WorldSphereEnergy";
        const string SpherePrefabPath = "Assets/Legacy/Prefabs/DistributionSpherePrefab.prefab";
        const string SourcePrefabPath = "Assets/Legacy/Prefabs/WavePacketSource_Prefab.prefab";
        const string CircuitPrefabPath = "Assets/Legacy/Prefabs/WorldCircuit.prefab";
        const string DiscShaderName = "SYSTEM/WavePacketDisc";

        [MenuItem("SYSTEM/Build World Scene")]
        public static void BuildWorldScene()
        {
            ProjectSetup.Apply();

            var worldMat = GetOrCreateMaterial("World", new Color(0.32f, 0.36f, 0.42f)); // fallback
            var worldEnergyMat = GetOrCreateShaderMaterial("WorldSphereEnergy", WorldShaderName);
            var ringMat = GetOrCreateShaderMaterial("TunnelRing", "Universal Render Pipeline/Unlit");
            var worldMesh = AssetDatabase.LoadAssetAtPath<UnityEngine.Mesh>(WorldMeshPath)
                ?? throw new System.InvalidOperationException($"Missing {WorldMeshPath}");
            var spherePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SpherePrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {SpherePrefabPath}");
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {SourcePrefabPath}");
            var circuitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CircuitPrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {CircuitPrefabPath}");
            var discMat = GetOrCreateShaderMaterial("WavePacketDisc", DiscShaderName);
            var localMat = GetOrCreateMaterial("LocalPlayer", new Color(0.95f, 0.65f, 0.15f));
            var remoteMat = GetOrCreateMaterial("RemotePlayer", new Color(0.2f, 0.6f, 0.95f));
            var volumeProfile = GetVolumeProfile();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // World sphere: radius-1 legacy mesh; WorldView scales it to the world radius
            // and picks the WorldSphereEnergy material (or the plain fallback).
            var worldGo = new GameObject("World (genesis)");
            worldGo.AddComponent<MeshFilter>().sharedMesh = worldMesh;
            worldGo.AddComponent<MeshRenderer>().sharedMaterial = worldEnergyMat;
            worldGo.transform.localScale = Vector3.one * WorldConstants.WorldRadius;
            var worldView = worldGo.AddComponent<WorldView>();
            Set(worldView, "worldMaterial", worldEnergyMat);
            Set(worldView, "fallbackMaterial", worldMat);

            // Light.
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // Global volume.
            var volumeGo = new GameObject("Global Volume");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = volumeProfile;

            // Camera: starts looking at the spawn area near the north pole.
            var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraGo.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 3000f;
            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<UniversalAdditionalCameraData>();
            cameraGo.transform.position = new Vector3(0f, 400f, -160f);
            cameraGo.transform.LookAt(new Vector3(0f, 301f, 0f), Vector3.up);
            var cameraFollow = cameraGo.AddComponent<CameraFollow>();

            // SDK network manager: needed for WebGL message parsing (see Bootstrap).
            var sdkGo = new GameObject("SpacetimeDB Network Manager");
            var networkManager = sdkGo.AddComponent<SpacetimeDBNetworkManager>();

            // Bootstrap: owns the connection; PlayerRegistry parents the capsules under it.
            var bootGo = new GameObject("Bootstrap");
            var bootstrap = bootGo.AddComponent<Bootstrap>();
            var registry = bootGo.AddComponent<PlayerRegistry>();
            Set(bootstrap, "networkManager", networkManager);
            Set(registry, "bootstrap", bootstrap);
            Set(registry, "cameraFollow", cameraFollow);
            Set(registry, "localMaterial", localMat);
            Set(registry, "remoteMaterial", remoteMat);

            // Spires: distribution spheres and tunnel rings, parented under this object.
            var spiresGo = new GameObject("Spires");
            var spires = spiresGo.AddComponent<SpireRegistry>();
            Set(spires, "bootstrap", bootstrap);
            Set(spires, "spherePrefab", spherePrefab);
            Set(spires, "ringMaterial", ringMat);

            // Circuits: the legacy WorldCircuit visual at the six cardinal surface points.
            var circuitsGo = new GameObject("Circuits");
            var circuits = circuitsGo.AddComponent<CircuitView>();
            Set(circuits, "bootstrap", bootstrap);
            Set(circuits, "circuitPrefab", circuitPrefab);

            // Sources: wave packet discs, positions computed from the server state fields.
            var sourcesGo = new GameObject("Sources");
            var sources = sourcesGo.AddComponent<SourceRegistry>();
            Set(sources, "bootstrap", bootstrap);
            Set(sources, "sourcePrefab", sourcePrefab);
            Set(sources, "discMaterial", discMat);

            BuildUi(bootstrap, registry);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SampleScenePath) != null)
                AssetDatabase.DeleteAsset(SampleScenePath);

            AssetDatabase.SaveAssets();
            Debug.Log($"SceneBuilder: wrote {ScenePath} and set it as the only build scene.");
        }

        static void BuildUi(Bootstrap bootstrap, PlayerRegistry registry)
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var res = new DefaultControls.Resources
            {
                standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
                background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
                inputField = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/InputFieldBackground.psd"),
                knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
                checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd"),
                dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd"),
                mask = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UIMask.psd"),
            };

            // Event system driven by the Input System (the only active input handler).
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();

            var canvasGo = new GameObject("UI");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Status label, top-left.
            var statusGo = DefaultControls.CreateText(res);
            statusGo.name = "Status";
            statusGo.transform.SetParent(canvasGo.transform, false);
            var statusText = statusGo.GetComponent<Text>();
            statusText.font = font;
            statusText.fontSize = 24;
            statusText.color = Color.white;
            statusText.text = "Connecting";
            var srt = statusGo.GetComponent<RectTransform>();
            srt.anchorMin = srt.anchorMax = srt.pivot = new Vector2(0f, 1f);
            srt.anchoredPosition = new Vector2(16f, -12f);
            srt.sizeDelta = new Vector2(900f, 70f);
            var status = canvasGo.AddComponent<StatusLabel>();
            Set(status, "bootstrap", bootstrap);
            Set(status, "registry", registry);
            Set(status, "label", statusText);

            // Join panel, centered.
            var panelGo = DefaultControls.CreatePanel(res);
            panelGo.name = "Join Panel";
            panelGo.transform.SetParent(canvasGo.transform, false);
            var prt = panelGo.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(520f, 280f);
            panelGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);

            var title = MakeText(res, font, panelGo.transform, "Title", "Enter a name to join SYSTEM", 28,
                new Vector2(0f, 95f), new Vector2(480f, 50f));
            title.alignment = TextAnchor.MiddleCenter;

            var fieldGo = DefaultControls.CreateInputField(res);
            fieldGo.name = "Name Field";
            fieldGo.transform.SetParent(panelGo.transform, false);
            Place(fieldGo, new Vector2(0f, 25f), new Vector2(400f, 50f));
            var field = fieldGo.GetComponent<InputField>();
            field.characterLimit = 20;
            foreach (var t in fieldGo.GetComponentsInChildren<Text>(true)) { t.font = font; t.fontSize = 24; }
            var placeholder = field.placeholder as Text;
            if (placeholder != null) placeholder.text = "Name (3 to 20 characters)";

            var buttonGo = DefaultControls.CreateButton(res);
            buttonGo.name = "Join Button";
            buttonGo.transform.SetParent(panelGo.transform, false);
            Place(buttonGo, new Vector2(0f, -45f), new Vector2(200f, 50f));
            var buttonText = buttonGo.GetComponentInChildren<Text>(true);
            buttonText.font = font;
            buttonText.fontSize = 24;
            buttonText.text = "Join";

            var error = MakeText(res, font, panelGo.transform, "Error", "", 20,
                new Vector2(0f, -105f), new Vector2(480f, 50f));
            error.alignment = TextAnchor.MiddleCenter;
            error.color = new Color(1f, 0.45f, 0.4f);

            var join = canvasGo.AddComponent<JoinPanel>();
            Set(join, "bootstrap", bootstrap);
            Set(join, "registry", registry);
            Set(join, "panelRoot", panelGo);
            Set(join, "nameField", field);
            Set(join, "joinButton", buttonGo.GetComponent<Button>());
            Set(join, "errorText", error);
        }

        static Text MakeText(DefaultControls.Resources res, Font font, Transform parent, string name, string text,
            int size, Vector2 pos, Vector2 sizeDelta)
        {
            var go = DefaultControls.CreateText(res);
            go.name = name;
            go.transform.SetParent(parent, false);
            Place(go, pos, sizeDelta);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = Color.white;
            t.text = text;
            return t;
        }

        static void Place(GameObject go, Vector2 pos, Vector2 size)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        /// <summary>Assigns a private [SerializeField] reference.</summary>
        static void Set(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) throw new System.InvalidOperationException($"{target.GetType().Name} has no field '{field}'");
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static Material GetOrCreateMaterial(string name, Color color)
        {
            if (!AssetDatabase.IsValidFolder(MaterialsFolder)) AssetDatabase.CreateFolder("Assets", "Materials");
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) throw new System.InvalidOperationException("URP Lit shader not found");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material GetOrCreateShaderMaterial(string name, string shaderName)
        {
            if (!AssetDatabase.IsValidFolder(MaterialsFolder)) AssetDatabase.CreateFolder("Assets", "Materials");
            string path = $"{MaterialsFolder}/{name}.mat";
            var shader = Shader.Find(shaderName)
                ?? throw new System.InvalidOperationException($"Shader '{shaderName}' not found");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static VolumeProfile GetVolumeProfile()
        {
            // Reuse the template's profile under a scene-neutral name (keeps its GUID).
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath) == null
                && AssetDatabase.LoadAssetAtPath<VolumeProfile>(SampleVolumeProfilePath) != null)
            {
                string err = AssetDatabase.MoveAsset(SampleVolumeProfilePath, VolumeProfilePath);
                if (!string.IsNullOrEmpty(err)) throw new System.InvalidOperationException(err);
            }
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }
            return profile;
        }
    }
}
