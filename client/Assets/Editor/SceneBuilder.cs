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
        const string GlowShaderName = "SYSTEM/GlowAdditive";
        const string DiscShaderName = "SYSTEM/DiscBody";
        const string TextShaderName = "SYSTEM/TextWorld";
        const string ProbeSettingsPath = "Assets/Settings/ProbeSettings.asset";
        const string GlowSettingsPath = "Assets/Settings/GlowSettings.asset";
        const string SkyShaderName = "SYSTEM/LatticeSky";
        const string SkySettingsPath = "Assets/Settings/SkySettings.asset";
        const string EnvironmentReflectionPath = "Assets/Settings/EnvironmentReflection.cubemap";

        [MenuItem("SYSTEM/Build World Scene")]
        public static void BuildWorldScene()
        {
            ProjectSetup.Apply();

            var worldMat = GetOrCreateMaterial("World", new Color(0.32f, 0.36f, 0.42f)); // fallback
            var worldEnergyMat = GetOrCreateShaderMaterial("WorldSphereEnergy", WorldShaderName);
            var glow = GetGlowSettings();
            // Visuals pass 1: discs, trails, halos and nodes share the glow shader; per-renderer
            // values come from GlowSettings through MaterialPropertyBlocks.
            var ringMat = GlowMaterial("TunnelRing", glow.haloIntensity, cull: 2f, soft: 0.3f);
            var nodeMat = GlowMaterial("NodeGlow", glow.nodeIntensity, cull: 2f, soft: 1f);
            var worldMesh = AssetDatabase.LoadAssetAtPath<UnityEngine.Mesh>(WorldMeshPath)
                ?? throw new System.InvalidOperationException($"Missing {WorldMeshPath}");
            var spherePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SpherePrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {SpherePrefabPath}");
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {SourcePrefabPath}");
            var circuitPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CircuitPrefabPath)
                ?? throw new System.InvalidOperationException($"Missing {CircuitPrefabPath}");
            // Visuals pass 3: discs get a semi-opaque body under the glow (SYSTEM/DiscBody).
            var discMat = DiscMaterial("WavePacketDisc", glow.discIntensity, cull: 2f, soft: 0f);
            var orbitalMat = DiscMaterial("StorageOrbital", 1f, cull: 2f, soft: 0.5f);
            var textMat = GetOrCreateShaderMaterial("TextWorld", TextShaderName);
            var probeSolidMat = GetOrCreateShaderMaterial("ProbeSolid", "Universal Render Pipeline/Unlit");
            var probeGlowMat = GlowMaterial("ProbeGlow", 1f, cull: 2f, soft: 1f);
            var probeVisorMat = GlowMaterial("ProbeVisor", 1f, cull: 0f, soft: 0f);
            var labelFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var probeSettings = GetProbeSettings();
            var probePrefab = ProbeAssets.BuildProbePrefab(probeSettings, probeSolidMat, probeGlowMat, probeVisorMat, textMat, labelFont)
                .GetComponent<PlayerProbeView>();
            var storagePrefab = ProbeAssets.BuildStoragePrefab(orbitalMat, textMat, labelFont);
            var trailMat = GlowMaterial("DiscTrail", glow.trailIntensity, cull: 0f, soft: 0f);
            var beamMat = GetOrCreateShaderMaterial("MiningBeam", "Universal Render Pipeline/Unlit");
            var volumeProfile = GetVolumeProfile();
            // Visuals pass 2: the lattice sky replaces the default skybox.
            var skyMat = GetOrCreateShaderMaterial("LatticeSky", SkyShaderName);
            var sky = GetSkySettings();
            GetEnvironmentReflection(sky);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Load again after NewScene: a just-created asset can be unloaded by it.
            glow = GetGlowSettings();
            probePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbeAssets.ProbePrefabPath).GetComponent<PlayerProbeView>();
            storagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ProbeAssets.StoragePrefabPath);
            sky = GetSkySettings();
            var reflection = GetEnvironmentReflection(sky);

            // Lighting: the dark sky must not darken lit objects (players, devices, circuits), so
            // ambient is a fixed trilight matching the old default sky's ambient probe, and
            // reflections come from a small fixed cubemap of the same colors (not from the sky).
            RenderSettings.skybox = skyMat;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky.ambientSkyColor.gamma; // fields are sRGB
            RenderSettings.ambientEquatorColor = sky.ambientEquatorColor.gamma;
            RenderSettings.ambientGroundColor = sky.ambientGroundColor.gamma;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = reflection;
            RenderSettings.reflectionIntensity = 1f;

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
            Set(volumeGo.AddComponent<GlowPostFx>(), "settings", glow);

            // Camera: starts looking at the spawn area near the north pole.
            var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraGo.AddComponent<Camera>();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 3000f;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = sky.baseColor; // unused with Skybox clear; matches the sky
            cameraGo.AddComponent<AudioListener>();
            cameraGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = true; // bloom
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
            var currentWorld = bootGo.AddComponent<CurrentWorld>();
            Set(bootstrap, "networkManager", networkManager);
            Set(currentWorld, "bootstrap", bootstrap);
            Set(registry, "bootstrap", bootstrap);
            Set(registry, "currentWorld", currentWorld);
            Set(registry, "cameraFollow", cameraFollow);
            Set(registry, "probePrefab", probePrefab);

            // Spires: distribution spheres and tunnel rings, parented under this object.
            var spiresGo = new GameObject("Spires");
            var spires = spiresGo.AddComponent<SpireRegistry>();
            Set(spires, "bootstrap", bootstrap);
            Set(spires, "currentWorld", currentWorld);
            Set(spires, "settings", glow);
            Set(spires, "spherePrefab", spherePrefab);
            Set(spires, "ringMaterial", ringMat);
            Set(spires, "nodeMaterial", nodeMat);

            // Circuits: the legacy WorldCircuit visual at the six cardinal surface points.
            var circuitsGo = new GameObject("Circuits");
            var circuits = circuitsGo.AddComponent<CircuitView>();
            Set(circuits, "bootstrap", bootstrap);
            Set(circuits, "currentWorld", currentWorld);
            Set(circuits, "circuitPrefab", circuitPrefab);

            // Sources: wave packet discs, positions computed from the server state fields.
            var sourcesGo = new GameObject("Sources");
            var sources = sourcesGo.AddComponent<SourceRegistry>();
            Set(sources, "bootstrap", bootstrap);
            Set(sources, "currentWorld", currentWorld);
            Set(sources, "sourcePrefab", sourcePrefab);
            Set(sources, "discMaterial", discMat);
            Set(sources, "settings", glow);

            // Mining: beams for every session, discs for every packet flight.
            var beamsGo = new GameObject("Mining Beams");
            var beams = beamsGo.AddComponent<MiningBeams>();
            Set(beams, "bootstrap", bootstrap);
            Set(beams, "currentWorld", currentWorld);
            Set(beams, "registry", registry);
            Set(beams, "beamMaterial", beamMat);

            var flightsGo = new GameObject("Flights");
            var flights = flightsGo.AddComponent<FlightRegistry>();
            Set(flights, "bootstrap", bootstrap);
            Set(flights, "currentWorld", currentWorld);
            Set(flights, "registry", registry);
            Set(flights, "discMaterial", discMat);
            Set(flights, "trailMaterial", trailMat);
            Set(flights, "settings", glow);

            // Storage: a device visual per storage_device row, a disc per transfer.
            var storageGo = new GameObject("Storage");
            var storage = storageGo.AddComponent<StorageRegistry>();
            Set(storage, "bootstrap", bootstrap);
            Set(storage, "currentWorld", currentWorld);
            Set(storage, "settings", glow);
            Set(storage, "devicePrefab", storagePrefab);
            Set(storage, "textMaterial", textMat);

            var transfersGo = new GameObject("Transfers");
            var transfers = transfersGo.AddComponent<TransferRegistry>();
            Set(transfers, "bootstrap", bootstrap);
            Set(transfers, "currentWorld", currentWorld);
            Set(transfers, "discMaterial", discMat);
            Set(transfers, "trailMaterial", trailMat);
            Set(transfers, "settings", glow);
            Set(transfers, "spires", spires);

            // Sky: feeds the LatticeSky skybox with the lattice entries (visuals pass 2).
            var skyGo = new GameObject("Sky");
            var skyView = skyGo.AddComponent<LatticeSkyView>();
            Set(skyView, "bootstrap", bootstrap);
            Set(skyView, "currentWorld", currentWorld);
            Set(skyView, "settings", sky);
            Set(skyView, "skyMaterial", skyMat);

            BuildUi(bootstrap, registry, currentWorld);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SampleScenePath) != null)
                AssetDatabase.DeleteAsset(SampleScenePath);

            AssetDatabase.SaveAssets();
            Debug.Log($"SceneBuilder: wrote {ScenePath} and set it as the only build scene.");
        }

        static void BuildUi(Bootstrap bootstrap, PlayerRegistry registry, CurrentWorld currentWorld)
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
            srt.sizeDelta = new Vector2(900f, 100f);
            var status = canvasGo.AddComponent<StatusLabel>();
            Set(status, "bootstrap", bootstrap);
            Set(status, "registry", registry);
            Set(status, "currentWorld", currentWorld);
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

            BuildCrystalPanel(res, font, canvasGo, bootstrap, registry);
            BuildMiningUi(res, font, canvasGo, bootstrap, registry, currentWorld);
        }

        static readonly (string Name, float Frequency)[] BaseColors =
        {
            // Visuals pass 3: starting crystals are primaries only.
            ("Red", FrequencyInfo.Red), ("Green", FrequencyInfo.Green), ("Blue", FrequencyInfo.Blue),
        };

        /// <summary>M1a final: the charge menu (ChargeMenu): a centered panel with source buttons and a scroll list.</summary>
        static void BuildChargeMenu(DefaultControls.Resources res, Font font, GameObject canvasGo, Bootstrap bootstrap,
            PlayerRegistry registry, CurrentWorld currentWorld, HudMessage hudMessage)
        {
            var panelGo = DefaultControls.CreatePanel(res);
            panelGo.name = "Charge Menu";
            panelGo.transform.SetParent(canvasGo.transform, false);
            var prt = panelGo.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(860f, 640f);
            panelGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.82f);

            var title = MakeText(res, font, panelGo.transform, "Title", "Charge", 26,
                new Vector2(0f, 290f), new Vector2(820f, 40f));
            title.alignment = TextAnchor.MiddleCenter;

            Button SourceButton(string name, string label, float x)
            {
                var b = DefaultControls.CreateButton(res);
                b.name = name;
                b.transform.SetParent(panelGo.transform, false);
                Place(b, new Vector2(x, 248f), new Vector2(220f, 34f));
                var t = b.GetComponentInChildren<Text>(true);
                t.font = font; t.fontSize = 18; t.text = label;
                return b.GetComponent<Button>();
            }
            var inv = SourceButton("Inventory Button", "From inventory (C)", -120f);
            var dev = SourceButton("Device Button", "From device (V)", 120f);

            var header = MakeText(res, font, panelGo.transform, "Header", "", 18,
                new Vector2(0f, 210f), new Vector2(820f, 30f));
            header.alignment = TextAnchor.MiddleCenter;
            header.color = new Color(0.8f, 0.85f, 1f);

            var scrollGo = DefaultControls.CreateScrollView(res);
            scrollGo.name = "List";
            scrollGo.transform.SetParent(panelGo.transform, false);
            Place(scrollGo, new Vector2(0f, -40f), new Vector2(820f, 470f));
            scrollGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.05f);
            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 30f;
            var content = scroll.content;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            var vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.spacing = 4f;
            vlg.childControlWidth = vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var hint = MakeText(res, font, panelGo.transform, "Hint", "Esc closes.  X cancels an inventory send, B a device send.", 16,
                new Vector2(0f, -296f), new Vector2(820f, 28f));
            hint.alignment = TextAnchor.MiddleCenter;
            hint.color = new Color(1f, 1f, 1f, 0.6f);

            var menu = canvasGo.AddComponent<ChargeMenu>();
            Set(menu, "bootstrap", bootstrap);
            Set(menu, "registry", registry);
            Set(menu, "currentWorld", currentWorld);
            Set(menu, "message", hudMessage);
            Set(menu, "panelRoot", panelGo);
            Set(menu, "titleText", title);
            Set(menu, "headerText", header);
            Set(menu, "inventoryButton", inv);
            Set(menu, "deviceButton", dev);
            Set(menu, "rowsParent", content);
            Set(menu, "font", font);
        }

        /// <summary>Centered panel with six color buttons (CrystalPanel).</summary>
        static void BuildCrystalPanel(DefaultControls.Resources res, Font font, GameObject canvasGo,
            Bootstrap bootstrap, PlayerRegistry registry)
        {
            var panelGo = DefaultControls.CreatePanel(res);
            panelGo.name = "Crystal Panel";
            panelGo.transform.SetParent(canvasGo.transform, false);
            var prt = panelGo.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(760f, 300f);
            panelGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);

            var title = MakeText(res, font, panelGo.transform, "Title", "Choose your starting crystal", 28,
                new Vector2(0f, 100f), new Vector2(700f, 50f));
            title.alignment = TextAnchor.MiddleCenter;
            var hint = MakeText(res, font, panelGo.transform, "Hint", "You can mine packets of your crystal's color.", 20,
                new Vector2(0f, 60f), new Vector2(700f, 36f));
            hint.alignment = TextAnchor.MiddleCenter;

            var buttons = new Button[BaseColors.Length];
            for (int i = 0; i < BaseColors.Length; i++)
            {
                var b = DefaultControls.CreateButton(res);
                b.name = $"{BaseColors[i].Name} Button";
                b.transform.SetParent(panelGo.transform, false);
                Place(b, new Vector2((i - (BaseColors.Length - 1) * 0.5f) * 140f, -10f), new Vector2(120f, 70f));
                var color = FrequencyInfo.HueColor(BaseColors[i].Frequency);
                b.GetComponent<Image>().color = color;
                var text = b.GetComponentInChildren<Text>(true);
                text.font = font;
                text.fontSize = 20;
                text.text = BaseColors[i].Name;
                text.color = color.grayscale > 0.5f ? Color.black : Color.white;
                buttons[i] = b.GetComponent<Button>();
            }

            var error = MakeText(res, font, panelGo.transform, "Error", "", 20,
                new Vector2(0f, -95f), new Vector2(700f, 50f));
            error.alignment = TextAnchor.MiddleCenter;
            error.color = new Color(1f, 0.45f, 0.4f);

            var panel = canvasGo.AddComponent<CrystalPanel>();
            Set(panel, "bootstrap", bootstrap);
            Set(panel, "registry", registry);
            Set(panel, "panelRoot", panelGo);
            SetArray(panel, "colorButtons", buttons);
            Set(panel, "errorText", error);
        }

        /// <summary>Mining message (bottom center) and inventory HUD (top right).</summary>
        static void BuildMiningUi(DefaultControls.Resources res, Font font, GameObject canvasGo,
            Bootstrap bootstrap, PlayerRegistry registry, CurrentWorld currentWorld)
        {
            var message = MakeText(res, font, canvasGo.transform, "Mining Message", "", 26,
                Vector2.zero, new Vector2(1200f, 50f));
            var mrt = message.GetComponent<RectTransform>();
            mrt.anchorMin = mrt.anchorMax = mrt.pivot = new Vector2(0.5f, 0f);
            mrt.anchoredPosition = new Vector2(0f, 120f);
            message.alignment = TextAnchor.MiddleCenter;
            message.color = new Color(1f, 0.9f, 0.5f);
            var hint = MakeText(res, font, canvasGo.transform, "Mining Hint",
                "E: mine / stop     P: place storage     T: stream inventory to storage     C: charge menu (inventory)     V: charge menu (device)     X: cancel stream     B: cancel device send     F: travel", 20,
                Vector2.zero, new Vector2(1700f, 36f));
            var hrt = hint.GetComponent<RectTransform>();
            hrt.anchorMin = hrt.anchorMax = hrt.pivot = new Vector2(0.5f, 0f);
            hrt.anchoredPosition = new Vector2(0f, 24f);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.color = new Color(1f, 1f, 1f, 0.7f);

            var hudMessage = canvasGo.AddComponent<HudMessage>();
            Set(hudMessage, "messageText", message);

            var mining = canvasGo.AddComponent<MiningController>();
            Set(mining, "bootstrap", bootstrap);
            Set(mining, "registry", registry);
            Set(mining, "currentWorld", currentWorld);
            Set(mining, "message", hudMessage);

            var storageInput = canvasGo.AddComponent<StorageController>();
            Set(storageInput, "bootstrap", bootstrap);
            Set(storageInput, "message", hudMessage);

            // M1a: isolation countdown banner (top center) and the collapse message.
            var banner = MakeText(res, font, canvasGo.transform, "World Status Banner", "", 28,
                Vector2.zero, new Vector2(1100f, 40f));
            var brt = banner.GetComponent<RectTransform>();
            brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0.5f, 1f);
            brt.anchoredPosition = new Vector2(0f, -16f);
            banner.alignment = TextAnchor.MiddleCenter;
            banner.color = new Color(1f, 0.55f, 0.1f);
            BuildChargeMenu(res, font, canvasGo, bootstrap, registry, currentWorld, hudMessage);

            var worldStatus = canvasGo.AddComponent<WorldStatusHud>();
            Set(worldStatus, "bootstrap", bootstrap);
            Set(worldStatus, "currentWorld", currentWorld);
            Set(worldStatus, "message", hudMessage);
            Set(worldStatus, "bannerText", banner);

            var travelInput = canvasGo.AddComponent<TravelController>();
            Set(travelInput, "bootstrap", bootstrap);
            Set(travelInput, "registry", registry);
            Set(travelInput, "currentWorld", currentWorld);
            Set(travelInput, "message", hudMessage);

            var hudGo = DefaultControls.CreatePanel(res);
            hudGo.name = "Inventory HUD";
            hudGo.transform.SetParent(canvasGo.transform, false);
            var hrt2 = hudGo.GetComponent<RectTransform>();
            hrt2.anchorMin = hrt2.anchorMax = hrt2.pivot = new Vector2(1f, 1f);
            hrt2.anchoredPosition = new Vector2(-16f, -12f);
            hrt2.sizeDelta = new Vector2(430f, 0f);
            hudGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.55f);
            var vlg = hudGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 10, 10);
            vlg.spacing = 6f;
            vlg.childControlWidth = vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            hudGo.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var header = HudText(res, font, hudGo.transform, "Header", "Crystal: none", 24);
            var rowsGo = new GameObject("Rows", typeof(RectTransform));
            rowsGo.transform.SetParent(hudGo.transform, false);
            var rvlg = rowsGo.AddComponent<VerticalLayoutGroup>();
            rvlg.spacing = 4f;
            rvlg.childControlWidth = rvlg.childControlHeight = true;
            rvlg.childForceExpandWidth = true;
            rvlg.childForceExpandHeight = false;
            var total = HudText(res, font, hudGo.transform, "Total", "0 / 300", 24);
            var storageLine = HudText(res, font, hudGo.transform, "Storage", "Storage: none (P to place)", 20);
            storageLine.GetComponent<LayoutElement>().preferredHeight = 2 * 20 + 12f;
            var tunnelLine = HudText(res, font, hudGo.transform, "Tunnel", "", 20);
            // Up to four lines: the tunnel, the linked world for Active tunnels, what C and V would add.
            tunnelLine.GetComponent<LayoutElement>().preferredHeight = 4 * 20 + 16f;
            var outboundLine = HudText(res, font, hudGo.transform, "Outbound", "", 20);
            outboundLine.color = new Color(1f, 0.85f, 0.4f);
            var deviceStreamLine = HudText(res, font, hudGo.transform, "Device Stream", "", 20);
            deviceStreamLine.color = new Color(1f, 0.85f, 0.4f);

            var hud = canvasGo.AddComponent<InventoryHud>();
            Set(hud, "bootstrap", bootstrap);
            Set(hud, "panelRoot", hudGo);
            Set(hud, "headerText", header);
            Set(hud, "totalText", total);
            Set(hud, "rowsParent", rowsGo.GetComponent<RectTransform>());
            Set(hud, "font", font);
            Set(hud, "registry", registry);
            Set(hud, "storageText", storageLine);
            Set(hud, "tunnelText", tunnelLine);
            Set(hud, "currentWorld", currentWorld);
            Set(hud, "outboundText", outboundLine);
            Set(hud, "deviceStreamText", deviceStreamLine);
        }

        static Text HudText(DefaultControls.Resources res, Font font, Transform parent, string name, string text, int size)
        {
            var go = DefaultControls.CreateText(res);
            go.name = name;
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.color = Color.white;
            t.text = text;
            go.AddComponent<LayoutElement>().preferredHeight = size + 8f;
            return t;
        }

        /// <summary>Assigns a private [SerializeField] array of references.</summary>
        static void SetArray(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null || !prop.isArray) throw new System.InvalidOperationException($"{target.GetType().Name} has no array '{field}'");
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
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

        /// <summary>A material on the glow shader; its defaults match GlowSettings (renderers override per frame).</summary>
        static Material GlowMaterial(string name, float intensity, float cull, float soft)
        {
            var mat = GetOrCreateShaderMaterial(name, GlowShaderName);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Intensity", intensity);
            mat.SetFloat("_Fade", 1f);
            mat.SetFloat("_Cull", cull);
            mat.SetFloat("_Soft", soft);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>A SYSTEM/DiscBody material (body under glow) with the glow's per-material values.</summary>
        static Material DiscMaterial(string name, float intensity, float cull, float soft)
        {
            var mat = GetOrCreateShaderMaterial(name, DiscShaderName);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Intensity", intensity);
            mat.SetFloat("_Fade", 1f);
            mat.SetFloat("_Cull", cull);
            mat.SetFloat("_Soft", soft);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static ProbeSettings GetProbeSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<ProbeSettings>(ProbeSettingsPath);
            if (settings != null) return settings;
            settings = ScriptableObject.CreateInstance<ProbeSettings>();
            AssetDatabase.CreateAsset(settings, ProbeSettingsPath);
            return settings;
        }

        static GlowSettings GetGlowSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<GlowSettings>(GlowSettingsPath);
            if (settings != null) return settings;
            settings = ScriptableObject.CreateInstance<GlowSettings>();
            AssetDatabase.CreateAsset(settings, GlowSettingsPath);
            return settings;
        }

        static SkySettings GetSkySettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<SkySettings>(SkySettingsPath);
            if (settings != null) return settings;
            settings = ScriptableObject.CreateInstance<SkySettings>();
            AssetDatabase.CreateAsset(settings, SkySettingsPath);
            return settings;
        }

        /// <summary>A small fixed reflection cubemap in the ambient colors (+Y sky, -Y ground, sides
        /// equator, linear half floats), rewritten from SkySettings on every build.</summary>
        static Cubemap GetEnvironmentReflection(SkySettings sky)
        {
            const int size = 16;
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(EnvironmentReflectionPath);
            bool create = cube == null;
            if (create) cube = new Cubemap(size, TextureFormat.RGBAHalf, false);
            var pixels = new Color[size * size];
            foreach (CubemapFace face in new[] { CubemapFace.PositiveX, CubemapFace.NegativeX,
                         CubemapFace.PositiveY, CubemapFace.NegativeY, CubemapFace.PositiveZ, CubemapFace.NegativeZ })
            {
                var c = face == CubemapFace.PositiveY ? sky.ambientSkyColor
                    : face == CubemapFace.NegativeY ? sky.ambientGroundColor : sky.ambientEquatorColor;
                c.a = 1f;
                for (int i = 0; i < pixels.Length; i++) pixels[i] = c;
                cube.SetPixels(pixels, face);
            }
            cube.Apply(false);
            if (create) AssetDatabase.CreateAsset(cube, EnvironmentReflectionPath);
            else EditorUtility.SetDirty(cube);
            return cube;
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
