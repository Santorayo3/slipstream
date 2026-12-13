using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
namespace Slipstream.Editor
{
    /// <summary>
    /// Builds the four scenes from code so they are never hand-edited (docs/unity-plan.md,
    /// Step 1).  Run it from the Editor menu or through the CLI:
    ///
    ///   unity command script eval 'Slipstream.Editor.SceneBuilder.BuildAll();'
    /// </summary>
    public static class SceneBuilder
    {
        public const string Folder = "Assets/Scenes";
        public const string BootScene = Folder + "/00_Boot.unity";
        public const string FrontEndScene = Folder + "/10_FrontEnd.unity";
        public const string MenusScene = Folder + "/11_Menus.unity";
        public const string RaceScene = Folder + "/20_Race.unity";
        public const string ShipPreviewScene = Folder + "/30_ShipPreview.unity";
        public const string UiPreviewScene = Folder + "/31_UiPreview.unity";
        public const string CutscenePreviewScene = Folder + "/32_CutscenePreview.unity";
        public const string SpritePreviewScene = Folder + "/33_SpritePreview.unity";
        public const string AssemblyPreviewScene = Folder + "/34_AssemblyPreview.unity";
        public const string TrackPreviewScene = Folder + "/35_TrackPreview.unity";
        public const string ContentSetupScene = Folder + "/90_ContentSetup.unity";

        /// <summary>The track the preview scene shows (the one the format documents are measured on).</summary>
        public const string TrackPreviewTrack = "norway";

        /// <summary>The race scene's track: Arizona, the game's id 6 (the data's CAN).</summary>
        public const string RaceTrackContent = "can";

        /// <summary>Where the race scene looks for a captured race (relative to the project folder).</summary>
        public const string RaceTracePath = "build32/practice-arizona-drive.simrec";

        /// <summary>The baked TMP fonts the race HUD draws with (docs/race-screen.md section 5).</summary>
        public const string TimeFontAsset = "Assets/Generated/Fonts/time.fnt.asset";
        public const string SpeedFontAsset = "Assets/Generated/Fonts/spd.fnt.asset";
        public const string SmallestFontAsset = "Assets/Generated/Fonts/smallest.fnt.asset";
        public const string SmallFontAsset = "Assets/Generated/Fonts/small.fnt.asset";

        /// <summary>Where the bake writes a sprite: "&lt;id&gt;.asset" under this folder (docs/asset-pipeline.md).</summary>
        public const string SpriteFolder = "Assets/Generated/Sprites/";

        [MenuItem("Slipstream/Rebuild scenes")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Folder);

            Build(BootScene, "Boot", withBootstrap: true);
            Build(FrontEndScene, "FrontEnd", withBootstrap: true);
            BuildMenus();
            BuildRace();
            BuildShipPreview();
            BuildUiPreview();
            BuildCutscenePreview();
            BuildSpritePreview();
            BuildAssemblyPreview();
            BuildTrackPreview();
            Build(ContentSetupScene, "ContentSetup", withBootstrap: true);

            EditorBuildSettings.scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootScene, true),
                new EditorBuildSettingsScene(FrontEndScene, true),
                new EditorBuildSettingsScene(MenusScene, true),
                new EditorBuildSettingsScene(RaceScene, true),
                new EditorBuildSettingsScene(ShipPreviewScene, true),
                new EditorBuildSettingsScene(UiPreviewScene, true),
                new EditorBuildSettingsScene(CutscenePreviewScene, true),
                new EditorBuildSettingsScene(SpritePreviewScene, true),
                new EditorBuildSettingsScene(AssemblyPreviewScene, true),
                new EditorBuildSettingsScene(TrackPreviewScene, true),
                new EditorBuildSettingsScene(ContentSetupScene, true),
            }.ToArray();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Slipstream: 10 scenes rebuilt under " + Folder);
        }

        /// <summary>
        /// The cutscene preview: the intro on a Canvas, played by `GdvVideoPlayer` (docs/video.md section 4).
        /// The scene stores the clip choice, not the clip - pressing Play decodes INTRO.GDV out of the user's
        /// own copy with its own palette and its own sound, so no original byte is imported into the project.
        /// </summary>
        [MenuItem("Slipstream/Rebuild cutscene preview scene")]
        public static void BuildCutscenePreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            camera.tag = "MainCamera";
            CutscenePreview.EnsureListener(cam);

            var canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320f, 180f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var screen = new GameObject("Cutscene", typeof(RectTransform), typeof(CanvasRenderer),
                                        typeof(RawImage), typeof(AspectRatioFitter), typeof(AudioSource),
                                        typeof(GdvVideoPlayer));
            screen.transform.SetParent(canvasObject.transform, false);
            var rect = (RectTransform)screen.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var fitter = screen.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 16f / 9f;

            var image = screen.GetComponent<RawImage>();
            image.color = Color.white;
            image.raycastTarget = false;

            var source = screen.GetComponent<AudioSource>();
            source.playOnAwake = false;

            var player = screen.GetComponent<GdvVideoPlayer>();
            player.SetImage(image);
            player.SetClip(GdvClip.Intro);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, CutscenePreviewScene);

            var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!buildScenes.Exists(s => s.path == CutscenePreviewScene))
            {
                int afterUi = buildScenes.FindIndex(s => s.path == UiPreviewScene);
                buildScenes.Insert(afterUi < 0 ? buildScenes.Count : afterUi + 1,
                                   new EditorBuildSettingsScene(CutscenePreviewScene, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Slipstream: cutscene preview written to " + CutscenePreviewScene + " (" + player.FileName + ")");
        }

        /// <summary>
        /// The assembly preview (docs/assemblies.md): a whole ship from its .ART tree - hull, pods, rotors,
        /// shield, driver, the four fragment banks and the mount anchors - so the parts can be walked in
        /// the hierarchy.  The scene holds the prefab instance (or a bare hydrator when nothing is baked),
        /// its ids, and nothing from the original bytes.
        /// </summary>
        [MenuItem("Slipstream/Rebuild assembly preview scene")]
        public static void BuildAssemblyPreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.09f);
            cam.fieldOfView = 45f;
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(160f, 90f, 230f);
            camera.transform.LookAt(new Vector3(0f, 0f, 0f));

            var light = new GameObject("Key light");
            var directional = light.AddComponent<Light>();
            directional.type = LightType.Directional;
            directional.intensity = 1f;
            light.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

            var assembly = BuildAssemblyObject();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, AssemblyPreviewScene);

            var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!buildScenes.Exists(s => s.path == AssemblyPreviewScene))
            {
                int afterSprite = buildScenes.FindIndex(s => s.path == SpritePreviewScene);
                buildScenes.Insert(afterSprite < 0 ? buildScenes.Count : afterSprite + 1,
                                   new EditorBuildSettingsScene(AssemblyPreviewScene, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Slipstream: assembly preview written to " + AssemblyPreviewScene + " (" +
                      assembly.GetComponentsInChildren<MeshFilter>(true).Length + " parts)");
        }

        /// <summary>
        /// The track preview (docs/unity-plan.md Step 2, "a real ship and a real track"; the geometry is
        /// docs/formats/trc-geometry.md): the course as one mesh, its .MAT materials and its own .PAL LUT.
        /// The scene carries ids only; the bytes come from the user's files.  The camera frames the mesh
        /// that was actually baked, so the same code frames any of the ten tracks.
        /// </summary>
        [MenuItem("Slipstream/Rebuild track preview scene")]
        public static void BuildTrackPreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.05f, 0.07f);
            cam.nearClipPlane = 0.3f;
            camera.tag = "MainCamera";

            var light = new GameObject("Key light");
            var directional = light.AddComponent<Light>();
            directional.type = LightType.Directional;
            directional.intensity = 1f;
            light.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

            var track = BuildTrackObject(TrackPreviewTrack);

            // frame what was built - the baked mesh's bounds, or a track-sized box when nothing is baked
            var bounds = new Bounds(Vector3.zero, new Vector3(600f, 200f, 600f));
            var filter = track.GetComponentInChildren<MeshFilter>(true);
            if (filter != null && filter.sharedMesh != null) bounds = filter.sharedMesh.bounds;
            float radius = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            cam.farClipPlane = Mathf.Max(4000f, radius * 4f);
            camera.transform.position = bounds.center + new Vector3(0.5f, 0.6f, -0.75f).normalized * radius * 0.9f;
            camera.transform.LookAt(bounds.center);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, TrackPreviewScene);

            var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!buildScenes.Exists(s => s.path == TrackPreviewScene))
            {
                int afterAssembly = buildScenes.FindIndex(s => s.path == AssemblyPreviewScene);
                buildScenes.Insert(afterAssembly < 0 ? buildScenes.Count : afterAssembly + 1,
                                   new EditorBuildSettingsScene(TrackPreviewScene, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Slipstream: track preview written to " + TrackPreviewScene + " (" + track.name +
                      (filter != null && filter.sharedMesh != null
                           ? ", " + filter.sharedMesh.vertexCount + " vertices"
                           : " - no baked mesh, run Slipstream > Bake original content") + ")");
        }

        /// <summary>
        /// The track object of the preview scene.  When the baked prefab exists it is instantiated, so the
        /// scene holds the real Mesh and Materials; otherwise a bare hydrator object is created and the
        /// runtime path builds the mesh when the scene opens.
        /// </summary>
        public static GameObject BuildTrackObject(string track)
        {
            string prefabPath = ContentPaths.BakedPath("Tracks", track + ".trd.prefab");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.name = "Track " + track.ToUpperInvariant();
                return instance;
            }

            var host = new GameObject("Track " + track.ToUpperInvariant());
            Debug.LogWarning("SceneBuilder: the baked track prefab " + prefabPath +
                             " is missing or still importing, so the scene falls back to TrackMeshHydrator");
            var hydrator = host.AddComponent<TrackMeshHydrator>();
            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            hydrator.Configure(track + ".trd", track + ".mat", track + ".pal", settings);
            return host;
        }

        /// <summary>The assembled RACER0, from the baked prefab when it exists, from the archive otherwise.</summary>
        public static GameObject BuildAssemblyObject()
        {
            const string prefabPath = "Assets/Generated/Assemblies/racer0.art.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.name = "Racer0Assembly";
                return instance;
            }

            var assembly = new GameObject("Racer0Assembly");
            var hydrator = assembly.AddComponent<ShipAssemblyHydrator>();
            hydrator.Configure("racer0.art", "cars.mat", "norway.pal");
            return assembly;
        }

        /// <summary>
        /// The ship preview: RACER0.SHP through its CARS.MAT materials and NORWAY.PAL LUT (docs/
        /// unity-plan.md, Step 2).  The scene carries ids only; the bytes come from the user's files.
        /// </summary>
        [MenuItem("Slipstream/Rebuild ship preview scene")]
        public static void BuildShipPreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.09f);
            cam.fieldOfView = 45f;
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(95f, 55f, 135f);
            camera.transform.LookAt(new Vector3(0f, 0f, 0f));

            var light = new GameObject("Key light");
            var directional = light.AddComponent<Light>();
            directional.type = LightType.Directional;
            directional.intensity = 1f;
            light.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

            var ship = BuildShipObject();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ShipPreviewScene);
            Debug.Log("Slipstream: ship preview written to " + ShipPreviewScene + " (" + ship.name +
                      (ship.GetComponent<MeshFilter>() != null && ship.GetComponent<MeshFilter>().sharedMesh != null
                           ? " with the baked mesh"
                           : " - no baked mesh, run Slipstream > Bake original content") + ")");
        }

        /// <summary>
        /// The ship object of the preview scene.  When the baked prefab exists it is instantiated, so the
        /// scene holds the real Mesh and Materials and can be authored like any Unity scene
        /// (docs/asset-pipeline.md); otherwise a bare hydrator object is created and the runtime path
        /// builds the mesh when the scene opens.
        /// </summary>
        public static GameObject BuildShipObject()
        {
            const string prefabPath = "Assets/Generated/Prefabs/racer0.shp.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.name = "Racer0";
                return instance;
            }

            var ship = new GameObject("Racer0");
            var hydrator = ship.AddComponent<ShipMeshHydrator>();
            var settings = AssetDatabase.LoadAssetAtPath<ContentSettings>(ContentSetup.SettingsPath);
            hydrator.Configure("racer0.shp", "cars.mat", "norway.pal", settings);
            return ship;
        }

        /// <summary>
        /// The UI preview: a real Canvas with a uGUI Image showing a .SPR screen
        /// (docs/asset-pipeline.md section 9).  The baked Sprite is assigned when it exists, so the
        /// Canvas is authored like any Unity UI; the build strip nulls that reference and SpriteHydrator
        /// rebuilds the Sprite from the user's archive.
        /// </summary>
        [MenuItem("Slipstream/Rebuild UI preview scene")]
        public static void BuildUiPreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.09f);
            cam.orthographic = true;
            camera.tag = "MainCamera";

            var canvasObject = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320f, 200f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var screen = new GameObject("Gremlin logo", typeof(RectTransform), typeof(CanvasRenderer),
                                        typeof(Image), typeof(SpriteHydrator));
            screen.transform.SetParent(canvasObject.transform, false);
            var rect = (RectTransform)screen.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var image = screen.GetComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                ContentPaths.BakedPath("Sprites", "gremlogo.spr.asset"));
            image.color = Color.white;
            image.preserveAspect = false;

            screen.GetComponent<SpriteHydrator>().Configure("gremlogo.spr");

            // the menu text: MENUFONT's glyphs as a TMP bitmap font asset, the string looked up in
            // MAINMENU.ST0 by tag - the two decoders together, authored like any TMP text and stripped
            // like the sprite (in the player the font is rebuilt from the user's .FNT)
            var lines = new[] { "OPT1", "OPT2" };
            var bakedFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(
                ContentPaths.BakedPath("Fonts", "menufont.fnt.asset"));
            for (int i = 0; i < lines.Length; i++)
            {
                var label = new GameObject("Menu " + lines[i], typeof(RectTransform),
                                           typeof(TMPro.TextMeshProUGUI), typeof(TmpFontHydrator));
                label.transform.SetParent(canvasObject.transform, false);
                var labelRect = (RectTransform)label.transform;
                labelRect.anchorMin = new Vector2(0f, 1f);
                labelRect.anchorMax = new Vector2(0f, 1f);
                labelRect.pivot = new Vector2(0f, 1f);
                labelRect.anchoredPosition = new Vector2(16f, -160f - i * 20f);
                labelRect.sizeDelta = new Vector2(200f, 18f);

                var tmp = label.GetComponent<TMPro.TextMeshProUGUI>();
                // the baked asset is a complete TMP font - table, atlas, material - so it goes on the text
                // like any other font and previews in the scene view with no content source open
                tmp.font = bakedFont;
                tmp.fontSize = bakedFont != null ? bakedFont.faceInfo.pointSize : 13f;
                tmp.enableAutoSizing = false;
                tmp.alignment = TMPro.TextAlignmentOptions.TopLeft;
                tmp.overflowMode = TMPro.TextOverflowModes.Overflow;
                tmp.raycastTarget = false;
                // white: the glyph colours are baked into the atlas through the menu's palette, so the
                // tint is only there for a fade - a colour here would shift every shade
                tmp.color = Color.white;

                // the string the layout is authored against: the same tag read at load, written here so the
                // scene previews without waiting for a callback (and so a player with no content source is
                // not blank).  The localised string still wins when the user's table can be read.
                tmp.text = ReadPreviewString("mainmenu.st0", lines[i]);
                tmp.ForceMeshUpdate();

                var hydrator = label.GetComponent<TmpFontHydrator>();
                hydrator.Configure("menufont.fnt", tmp.text);
                hydrator.ConfigureStringTable("mainmenu.st0", lines[i]);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, UiPreviewScene);
            Debug.Log("Slipstream: UI preview written to " + UiPreviewScene +
                      (image.sprite != null ? " with the baked sprite" : " - no baked sprite"));
        }

        /// <summary>
        /// The world sprite preview: a SpriteRenderer with a transparent .SPR over the camera's own
        /// background, so the alpha is visible.  The baked Sprite is the authored reference; the strip
        /// removes it and SpriteHydrator rebuilds it from the user's archive.
        /// </summary>
        [MenuItem("Slipstream/Rebuild sprite preview scene")]
        public static void BuildSpritePreview()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.18f, 0.32f);
            cam.orthographic = true;
            cam.orthographicSize = 1f;
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(0f, 0f, -10f);

            var smoke = new GameObject("Smoke", typeof(SpriteRenderer), typeof(SpriteHydrator));
            // the Sprite's pivot is its top-left; centre the 48x48 bitmap at 100 pixels per unit
            smoke.transform.position = new Vector3(-0.24f, 0.24f, 0f);
            var renderer = smoke.GetComponent<SpriteRenderer>();
            renderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                ContentPaths.BakedPath("Sprites", "smkblk1.spr.asset"));
            smoke.GetComponent<SpriteHydrator>().Configure("smkblk1.spr", "norway.pal");

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, SpritePreviewScene);
            Debug.Log("Slipstream: sprite preview written to " + SpritePreviewScene +
                      (renderer.sprite != null ? " with the baked sprite" : " - no baked sprite"));
        }

        /// <summary>
        /// The English caption for a tag, read from the extracted cache so the scene can be authored and
        /// previewed without a live content source.  Empty when the cache is not there - the build strip
        /// never touches a string, and the .ST lookup at load still wins over this text.
        /// </summary>
        static string ReadPreviewString(string tableId, string key)
        {
            if (!ContentPreview.EnsureStarted(null)) return "";
            if (!ContentId.TryParse(tableId, out var id)) return "";

            var bytes = ContentRuntime.Store.Read(id);
            if (!bytes.Ok) return "";

            var parsed = StringTableFile.Parse(bytes.Value, id.FileName);
            if (!parsed.Ok) return "";
            return parsed.Value.Get(key) ?? "";
        }

        /// <summary>
        /// The race scene: one track, one craft, the cockpit camera and the HUD, in a scene of its
        /// own (docs/unity-plan.md Step 3).  The scene stores ids only - <see cref="RaceTrackContent"/>
        /// through the baked prefab in the Editor and the user's archive in a player - plus the path
        /// of a captured race to replay until the vehicle update is transcribed.
        ///
        /// The sky is the original's (a fill of the track palette in bands parallel to the horizon,
        /// RaceSky); the lights and the camera's placement are still a PROTOTYPE until the view
        /// routines and the track's own light are final (docs/unity-plan.md, the Step 3 prototype
        /// table).
        /// </summary>
        [MenuItem("Slipstream/Rebuild race scene")]
        public static void BuildRace()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraObject = new GameObject("Main Camera");
            var cam = cameraObject.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.02f, 0.03f, 0.06f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 68f;
            cameraObject.tag = "MainCamera";
            var listener = cameraObject.AddComponent<AudioListener>();
            listener.enabled = true;

            // The sky is the original's own fill of the track palette (docs/race-screen.md section 11):
            // its bands are the material's ramp, not a picture, and the palette is content, so RaceSky
            // builds the material when the track's palette is loaded.  The scene sets no skybox of its
            // own - a Tier B sky would be the wrong colour depth behind the low-resolution clouds.
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.42f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.26f, 0.28f, 0.3f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.13f, 0.12f);

            var light = new GameObject("Sun");
            var directional = light.AddComponent<Light>();
            directional.type = LightType.Directional;
            directional.intensity = 1.25f;
            directional.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

            var fill = new GameObject("Fill");
            var fillLight = fill.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.intensity = 0.35f;
            fillLight.color = new Color(0.7f, 0.8f, 1f);
            fill.transform.rotation = Quaternion.Euler(-25f, 150f, 0f);

            var root = new GameObject("Race");
            root.AddComponent<GameBootstrap>();

            var track = BuildTrackObject(RaceTrackContent);
            track.transform.SetParent(root.transform, false);

            var sessionObject = new GameObject("Race Session");
            sessionObject.transform.SetParent(root.transform, false);
            var session = sessionObject.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, RaceTracePath, "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);

            var raceCamera = cameraObject.AddComponent<RaceCamera>();
            raceCamera.Session = session;

            // The rear-view mirror's camera (FUN_00044A25, docs/race-screen.md section 14).  The original
            // copies the current view's eye and rotation, negates the right and forward rows and renders
            // the scene into the box with a focal length of 0x40 (0x44A5B over [0x18104]).  A child at a
            // 180-degree local yaw is that pose; RaceMirror keeps it there and owns the render texture.
            var mirrorObject = new GameObject("Mirror Camera", typeof(Camera));
            mirrorObject.transform.SetParent(cameraObject.transform, false);
            mirrorObject.transform.localPosition = Vector3.zero;
            mirrorObject.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var mirrorCamera = mirrorObject.GetComponent<Camera>();
            mirrorCamera.enabled = false;   // RaceMirror turns it on when the texture and a race exist
            mirrorCamera.clearFlags = cam.clearFlags;
            mirrorCamera.backgroundColor = cam.backgroundColor;
            mirrorCamera.nearClipPlane = cam.nearClipPlane;
            mirrorCamera.farClipPlane = cam.farClipPlane;
            mirrorCamera.fieldOfView = RaceMirror.FieldOfView;
            mirrorCamera.aspect = RaceMirror.Aspect;
            mirrorCamera.allowHDR = false;
            mirrorCamera.allowMSAA = false;

            // The track's sky billboards (docs/race-screen.md section 10).  The catalogues are the
            // original's own static tables in SLIPSTRM.EXE, so they are not a scene asset; the pictures
            // stream from the user's archive like the HUD's.
            var clouds = cameraObject.AddComponent<RaceClouds>();
            clouds.Session = session;
            clouds.ViewCamera = cam;

            var sky = cameraObject.AddComponent<RaceSky>();
            sky.Session = session;

            // The race's pickups (docs/race-screen.md section 12).  Their placement is the original's
            // per-track table and their picture the archive's BONUS*.SPR, so they are not a scene
            // asset either: RacePickups draws the entity records whose draw body is the original's
            // sprite billboard.
            var pickups = root.AddComponent<RacePickups>();
            pickups.Session = session;
            pickups.ViewCamera = cam;

            // The weapons' effects (docs/race-screen.md section 7.5).  A debris fragment is an entity
            // record whose draw body is the original's SHP model draw and a particle is one whose draw
            // body is its camera-space sprite square; which asset each carries is the record's picture
            // handle, resolved through the machine's own resource table.  Nothing here is a scene asset.
            var effects = root.AddComponent<RaceEffects>();
            effects.Session = session;
            effects.ViewCamera = cam;

            // The weapons' projectiles (docs/race-screen.md section 7.4).  A shot is a stripe of world
            // geometry in the view's own plane, red around a yellow core, so the track occludes it like
            // anything else; what is drawn comes from the shot records, so nothing here is a scene
            // asset.
            var projectiles = root.AddComponent<RaceProjectiles>();
            projectiles.Session = session;
            projectiles.View = cam;
            projectiles.PaletteId = ContentRequirements.TrackName(session.TrackId) + ".pal";

            // The race's sound effects (docs/race-screen.md section 15).  Nothing here is a scene
            // asset: the sounds are the machine's own voice table and the entries come from the
            // user's archives at run time.  Every source plays into MainMixer's *Sound* group so the
            // mix's two halves - Sound and Music - can be balanced separately.
            var audioObject = new GameObject("Race Audio");
            audioObject.transform.SetParent(root.transform, false);
            var raceAudio = audioObject.AddComponent<RaceAudio>();
            raceAudio.Session = session;
            raceAudio.SoundGroup = LoadSoundGroup();

            // The opponent comments (docs/race-screen.md section 16).  Nothing here decides when a
            // comment happens: the machine's message ids do, and this component presents the speaker's
            // portrait, their rank and the voice clip the record names.
            var commentsObject = new GameObject("Race Comments");
            commentsObject.transform.SetParent(root.transform, false);
            var comments = commentsObject.AddComponent<RaceComments>();
            comments.Session = session;
            comments.SoundGroup = LoadSoundGroup();

            // The HUD is scene content: a screen-space canvas whose elements are anchored to the
            // screen's top-left, top-right and bottom-centre (RaceHud's design constants), so the
            // layout holds at any aspect ratio and every element can be edited in the Inspector.
            // The canvas holds the original's 200 rows whatever the width is (ScreenMatchMode
            // MatchWidthOrHeight, match = 1), and each text's localScale.x is the original column
            // aspect, so the pixel art keeps the shape it had on the 4:3 screen.
            var canvasObject = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(root.transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RaceHud.ScreenWidth, RaceHud.ScreenHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            BuildHudElements(canvasObject.transform, session, raceCamera, mirrorCamera, comments);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, RaceScene);
            Debug.Log("Slipstream: race scene written to " + RaceScene + " (track " + RaceTrackContent +
                      ", trace " + RaceTracePath + ")");
        }

        /// <summary>The project's mixer (docs/race-screen.md section 15): every sound the game plays is in its Sound group.</summary>
        public const string MixerAssetPath = "Assets/Audio/MainMixer.mixer";

        /// <summary>The group of <see cref="MixerAssetPath"/> the race's sources are routed to.</summary>
        public const string SoundGroupName = "Sound";

        /// <summary>The mixer's Sound group, or null when the asset or the group is missing.</summary>
        static AudioMixerGroup LoadSoundGroup()
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(MixerAssetPath))
                if (asset is AudioMixerGroup group && group.name == SoundGroupName)
                    return group;
            Debug.LogWarning("Slipstream: " + MixerAssetPath + " has no \"" + SoundGroupName +
                             "\" group - the race's sound is not routed to the mixer");
            return null;
        }

        /// <summary>
        /// The race HUD's elements, authored into the scene once so the layout is editable there
        /// (docs/race-screen.md section 6).  Every coordinate is the original's: speed at
        /// (x0+0xA, y0+6) against the screen's top-left, the clock and the lap line 65 / 67 columns in
        /// from the right edge, the rank sprite 9 columns in, and the console sprites centred on the
        /// bottom edge with the damage bars inside them.  The lap line and the console's weapon name
        /// are centred in their clip rectangles (text mode 2), so those rects are as wide as the
        /// rectangle and the alignment does the placing.  The placeholders (a zero clock, 0 km/h,
        /// "LAP 1", the last-place rank, console 0) are what the Editor shows; RaceHud replaces them
        /// with the simulation's values and keeps them until a race exists.
        /// </summary>
        static void BuildHudElements(Transform canvas, RaceSession session, RaceCamera camera, Camera mirrorCamera,
                                      RaceComments comments)
        {
            float k = RaceHud.PixelAspect;
            string trackPalette = ContentRequirements.TrackName(session.TrackId) + ".pal";
            var clockInk = new Color32(255, 255, 0, 255);
            var speedInk = new Color32(0, 255, 0, 255);
            var barInk = new Color32(146, 28, 28, 255);

            // ---- the cockpit, bottom centre: both console halves and the two bars on top of them
            var consoleRect = NewHudRect("Console", canvas, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                                         Vector2.zero,
                                         new Vector2(RaceHud.ConsoleWidth * k,
                                                     RaceHud.ConsoleTopHeight + RaceHud.ConsoleBottomHeight));
            var consoleTop = NewHudImage("Console top", consoleRect, "con0_tn1.spr", trackPalette,
                                         new Vector2(0f, 0f), new Vector2(0f, 0f),
                                         new Vector2(0f, RaceHud.ConsoleBottomHeight),
                                         new Vector2(RaceHud.ConsoleWidth * k, RaceHud.ConsoleTopHeight));
            var consoleBottom = NewHudImage("Console bottom", consoleRect, "con0_bn1.spr", trackPalette,
                                            new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero,
                                            new Vector2(RaceHud.ConsoleWidth * k, RaceHud.ConsoleBottomHeight));
            var barEngine = NewHudBar("Engine damage", consoleRect, barInk, RaceHud.BarLeftOffset * k);
            var barControl = NewHudBar("Control damage", consoleRect, barInk, RaceHud.BarRightOffset * k);
            barEngine.color = barInk;
            barControl.color = barInk;

            // ---- the console's weapon display (FUN_000521E4, docs/race-screen.md section 7):
            // the turbo lamp, the selected weapon's name, its READY line and the charge bar.  The
            // name and the READY line are the user's own image data at run time, so the placeholders
            // are the values the original shows in its first frame (a Blaster at full charge).
            var turboLamp = NewHudImage("Turbo lamp", consoleRect, "turbo_n.spr", trackPalette,
                                        new Vector2(0f, 0f), new Vector2(0f, 0f),
                                        new Vector2(RaceHud.TurboLampLeft, RaceHud.TurboLampBottom),
                                        new Vector2(RaceHud.TurboLampWidth * k, RaceHud.TurboLampHeight));
            var weaponName = NewHudText("Weapon", consoleRect, SmallestFontAsset, "smallest.fnt", "Blaster",
                                        6, Color.white, TextAlignmentOptions.Bottom,
                                        new Vector2(0f, 0f), new Vector2(0f, 0f),
                                        new Vector2(RaceHud.WeaponNameOffset * k, RaceHud.WeaponNameBottom),
                                        new Vector2(RaceHud.WeaponTextWidth, 6f), trackPalette);
            var weaponState = NewHudText("Weapon state", consoleRect, SmallestFontAsset, "smallest.fnt", "READY",
                                         6, Color.white, TextAlignmentOptions.Bottom,
                                         new Vector2(0f, 0f), new Vector2(0f, 0f),
                                         new Vector2(RaceHud.WeaponNameOffset * k, RaceHud.WeaponStateBottom),
                                         new Vector2(RaceHud.WeaponTextWidth, 6f), trackPalette);
            var weaponBar = NewHudWeaponBar("Weapon charge", consoleRect,
                                            RaceHud.WeaponBarOffset * k, RaceHud.WeaponBarBottom,
                                            RaceHud.WeaponBarWidth * k, RaceHud.WeaponBarHeight);
            weaponState.gameObject.SetActive(false);

            // ---- top-left: the speed readout (SPD.FNT, its ':' glyph is "mph" and ';' "km/h")
            var speed = NewHudText("Speed", canvas, SpeedFontAsset, "spd.fnt", "0:", 15, speedInk,
                                   TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                   new Vector2(RaceHud.SpeedLeft * k, -RaceHud.SpeedTop), new Vector2(120f, 16f));

            // ---- top-right: rank sprite, clock, the lap line under it, the best lap under that
            var rank = NewHudImage("Rank", canvas, "pos9.spr", trackPalette,
                                   new Vector2(1f, 1f), new Vector2(1f, 1f),
                                   new Vector2(-RaceHud.RankRight * k, -RaceHud.RankTop),
                                   new Vector2(RaceHud.RankWidth * k, RaceHud.RankHeight));
            var clock = NewHudText("Clock", canvas, TimeFontAsset, "time.fnt", "0:00;00", 7, clockInk,
                                   TextAlignmentOptions.TopLeft, new Vector2(1f, 1f), new Vector2(0f, 1f),
                                   new Vector2(-RaceHud.ClockRight * k, -RaceHud.ClockTop),
                                   new Vector2(100f, 8f));
            var lap = NewHudText("Lap", canvas, TimeFontAsset, "time.fnt", "= 1", 7, clockInk,
                                 TextAlignmentOptions.Top, new Vector2(1f, 1f), new Vector2(0f, 1f),
                                 new Vector2(-RaceHud.LapRight * k, -RaceHud.LapTop),
                                 new Vector2(RaceHud.LapWidth, 8f));
            var bestLap = NewHudText("Best lap", canvas, TimeFontAsset, "time.fnt", "0:00;00", 7, clockInk,
                                     TextAlignmentOptions.TopLeft, new Vector2(1f, 1f), new Vector2(0f, 1f),
                                     new Vector2(-RaceHud.BestLapRight * k, -RaceHud.BestLapTop),
                                     new Vector2(100f, 8f));

            // ---- the opponent comment (race loop 0x58BE2..0x58C6F, docs/race-screen.md section 16):
            // GAMEF<speaker-1>.SPR at (0x104,0x28) - 52x48, opaque - and the speaker's rank (or
            // "FINISHED") centred under it in SMALL.FNT, ink 0xFE.  The original clears [0x52EF4]
            // between comments, so both elements start hidden and RaceHud shows them while the
            // machine's message state names a speaker.
            var commentFace = NewHudImage("Comment face", canvas, "gamef0.spr", trackPalette,
                                          new Vector2(1f, 1f), new Vector2(1f, 1f),
                                          new Vector2(-RaceHud.CommentFaceRight * k, -RaceHud.CommentFaceTop),
                                          new Vector2(RaceHud.CommentWidth * k, RaceHud.CommentHeight));
            var commentCaption = NewHudText("Comment rank", canvas, SmallFontAsset, "small.fnt", "10", 8,
                                            clockInk, TextAlignmentOptions.Top,
                                            new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                                            new Vector2(-RaceHud.CommentCaptionCentre * k,
                                                        -RaceHud.CommentCaptionTop),
                                            new Vector2(RaceHud.CommentCaptionWidth, 8f), trackPalette);
            commentFace.gameObject.SetActive(false);
            commentCaption.gameObject.SetActive(false);

            // ---- top centre: the countdown
            var countdown = NewHudText("Countdown", canvas, TimeFontAsset, "time.fnt", "Prepare to Race 3", 7,
                                       clockInk, TextAlignmentOptions.Top, new Vector2(0.5f, 1f),
                                       new Vector2(0.5f, 1f), new Vector2(0f, -RaceHud.CountdownTop),
                                       new Vector2(200f, 8f));

            // ---- the port's own diagnostic line, just above the console
            var status = NewHudText("Status", canvas, TimeFontAsset, "time.fnt", "", 6,
                                    new Color32(200, 210, 230, 255), TextAlignmentOptions.BottomLeft,
                                    Vector2.zero, Vector2.zero,
                                    new Vector2(RaceHud.ViewX0 * k, RaceHud.ConsoleTopHeight +
                                                RaceHud.ConsoleBottomHeight + 3f), new Vector2(240f, 8f));
            status.gameObject.SetActive(false);

            // ---- top left: the minimap (FUN_0003AF50, docs/race-screen.md section 13).  It is the
            // original's own 320x200 drawing surface - the router renders into a texture whose texel
            // grid is the game's pixel grid - so the element is the design screen anchored at the
            // top-left corner, with the column aspect on its width only.
            var minimapRect = NewHudRect("Minimap", canvas, new Vector2(0f, 1f), new Vector2(0f, 1f),
                                         Vector2.zero,
                                         new Vector2(RaceMinimap.ScreenWidth * k, RaceMinimap.ScreenHeight));
            var minimapImage = minimapRect.gameObject.AddComponent<RawImage>();
            minimapImage.raycastTarget = false;
            minimapImage.texture = null;
            // nothing to show before a race: a RawImage without a texture draws a white quad, so the
            // authored element is transparent and RaceMinimap fades it in with its first frame
            minimapImage.color = new Color(1f, 1f, 1f, 0f);
            var minimap = minimapRect.gameObject.AddComponent<RaceMinimap>();
            minimap.Session = session;
            minimap.Target = minimapImage;

            // ---- the weapon sight (FUN_000522C0 -> FUN_0005C28B / FUN_0005C25B, section 7.3).  The
            // neutral sight is centred on the view's projection centre and the lock sits on the
            // target's own pixel; RaceSight places both every frame, and the authored position - the
            // middle of the 320x200 design screen - is where they land for a full-screen view, so the
            // sprites can be checked and edited in the Editor.
            float centreX = RaceHud.ScreenWidth * 0.5f, centreY = RaceHud.ScreenHeight * 0.5f;
            var sightImage = NewHudImage("Sight", canvas, RaceSight.SightSprite, trackPalette,
                                         new Vector2(0f, 0f), new Vector2(0f, 0f),
                                         new Vector2((centreX - RaceSight.SightLeft) * k,
                                                     RaceHud.ScreenHeight - (centreY - RaceSight.SightAbove) -
                                                     RaceSight.SightHeight),
                                         new Vector2(RaceSight.SightWidth * k, RaceSight.SightHeight));
            var lockImage = NewHudImage("Sight lock", canvas, RaceSight.LockSprites[0], trackPalette,
                                        new Vector2(0f, 0f), new Vector2(0f, 0f),
                                        new Vector2((centreX - RaceSight.LockOffset) * k,
                                                    RaceHud.ScreenHeight - (centreY - RaceSight.LockOffset) -
                                                    RaceSight.LockHeight),
                                        new Vector2(RaceSight.LockWidth * k, RaceSight.LockHeight));

            var hud = canvas.gameObject.AddComponent<RaceHud>();
            hud.Session = session;
            hud.View = camera;
            hud.PaletteId = ContentRequirements.TrackName(session.TrackId) + ".pal";
            hud.Speed = speed;
            hud.Clock = clock;
            hud.Lap = lap;
            hud.BestLap = bestLap;
            hud.Countdown = countdown;
            hud.Status = status;
            hud.Rank = rank;
            hud.ConsoleTop = consoleTop;
            hud.ConsoleBottom = consoleBottom;
            hud.BarEngine = barEngine;
            hud.BarControl = barControl;
            hud.WeaponName = weaponName;
            hud.WeaponState = weaponState;
            hud.WeaponBar = weaponBar;
            hud.TurboLamp = turboLamp;
            hud.CommentFace = commentFace;
            hud.CommentCaption = commentCaption;
            hud.Comments = comments;

            var sightComponent = canvas.gameObject.AddComponent<RaceSight>();
            sightComponent.Session = session;
            sightComponent.View = camera != null ? camera.GetComponent<Camera>() : null;
            sightComponent.Sight = sightImage;
            sightComponent.Target = lockImage;
            sightComponent.PaletteId = trackPalette;

            // ---- the rear-view mirror (FUN_00044A25, section 14).  The race loop draws the box at
            // (0xD2,0x63)-(0x12D,0x93) over the view: a one-pixel outline in ink 0 (0x44A2C), the scene
            // rendered into the inset interior, and "Rear" centred on the interior's top row + 2
            // (0x44AA6..0x44ADE, TIME.FNT ink 0xFF).  Anchored to the screen's bottom-right corner: the
            // box's last column is 18 columns from the right edge and its last row 52 rows from the
            // bottom.  RaceMirror renders the scene into a 90x47 texture and shows it here.
            float mirrorRightMargin = RaceHud.ScreenWidth - (RaceMirror.BoxRight + 1);
            float mirrorBottomMargin = RaceHud.ScreenHeight - (RaceMirror.BoxBottom + 1);
            var mirrorRect = NewHudRect("Rear view", canvas, new Vector2(1f, 0f), new Vector2(1f, 0f),
                                        new Vector2(-mirrorRightMargin * k, mirrorBottomMargin),
                                        new Vector2((RaceMirror.BoxRight - RaceMirror.BoxLeft + 1) * k,
                                                    RaceMirror.BoxBottom - RaceMirror.BoxTop + 1));
            var mirrorFrame = mirrorRect.gameObject.AddComponent<Image>();
            mirrorFrame.color = Color.black;   // 0x44A2C: EBP = 0x8000 draws the outline in ink 0
            mirrorFrame.raycastTarget = false;

            var interior = new GameObject("Rear view picture", typeof(RectTransform));
            interior.transform.SetParent(mirrorRect, false);
            var interiorRect = (RectTransform)interior.transform;
            interiorRect.anchorMin = Vector2.zero;
            interiorRect.anchorMax = Vector2.one;
            interiorRect.pivot = new Vector2(0.5f, 0.5f);
            interiorRect.offsetMin = new Vector2(RaceMirror.Border * k, RaceMirror.Border);
            interiorRect.offsetMax = new Vector2(-RaceMirror.Border * k, -RaceMirror.Border);
            var mirrorImage = interior.AddComponent<RawImage>();
            mirrorImage.raycastTarget = false;
            mirrorImage.texture = null;
            mirrorImage.color = new Color(1f, 1f, 1f, 0f);   // a RawImage with no texture draws white

            var mirrorLabel = NewHudText("Rear view label", mirrorRect, TimeFontAsset, "time.fnt",
                                         RaceMirror.LabelText, 7, Color.white, TextAlignmentOptions.Top,
                                         new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                         new Vector2(0f, -(RaceMirror.LabelRow - RaceMirror.BoxTop)),
                                         new Vector2(RaceMirror.InteriorWidth * k, 8f));

            // the component lives on the canvas, so hiding the box (no race / 0x492DA clear) cannot
            // disable the component that would show it again
            var mirror = canvas.gameObject.AddComponent<RaceMirror>();
            mirror.Session = session;
            mirror.View = camera != null ? camera.GetComponent<Camera>() : null;
            mirror.MirrorCamera = mirrorCamera;
            mirror.Box = mirrorRect;
            mirror.Target = mirrorImage;
            mirror.Label = mirrorLabel;
            mirror.PaletteId = trackPalette;
        }

        static RectTransform NewHudRect(string elementName, Transform parent, Vector2 anchor, Vector2 pivot,
                                        Vector2 position, Vector2 size)
        {
            var go = new GameObject(elementName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        /// <summary>
        /// A TMP element with its placeholder body and the hydrator that rebuilds the font from the
        /// user's `.FNT` in a player.  localScale.x is the original column aspect, so a glyph cell
        /// keeps the narrow shape it had on the 4:3 screen (RaceHud.PixelAspect).
        /// </summary>
        static TextMeshProUGUI NewHudText(string elementName, Transform parent, string fontAssetPath,
                                          string fontId, string body, float fontSize, Color32 colour,
                                          TextAlignmentOptions alignment, Vector2 anchor, Vector2 pivot,
                                          Vector2 position, Vector2 size, string fontPalette = "")
        {
            var rect = NewHudRect(elementName, parent, anchor, pivot, position, size);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(fontAssetPath);
            if (font != null) text.font = font;
            text.fontSize = fontSize;
            text.color = colour;
            text.text = body;
            text.alignment = alignment;
            text.richText = false;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            rect.localScale = new Vector3(RaceHud.PixelAspect, 1f, 1f);
            var hydrator = rect.gameObject.AddComponent<TmpFontHydrator>();
            hydrator.Configure(fontId, body);
            if (!string.IsNullOrEmpty(fontPalette)) hydrator.ConfigurePalette(fontPalette);
            return text;
        }

        /// <summary>
        /// An Image with a baked sprite as its placeholder; the runtime sprite comes by id.  The
        /// hydrator rebuilds it from the user's archive in a player (the bake strip removes the asset).
        /// </summary>
        static Image NewHudImage(string elementName, Transform parent, string spriteId, string paletteId,
                                 Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var rect = NewHudRect(elementName, parent, anchor, pivot, position, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + spriteId + ".asset");
            image.raycastTarget = false;
            image.preserveAspect = false;
            var hydrator = rect.gameObject.AddComponent<SpriteHydrator>();
            hydrator.Configure(spriteId, paletteId);
            return image;
        }

        /// <summary>
        /// One damage bar: a solid rect the width of the fill (FUN_000572F2 fills from x0), so no sprite
        /// is needed and the placeholder in the Editor is the full bar.
        /// </summary>
        static Image NewHudBar(string elementName, Transform parent, Color32 colour, float left)
        {
            var rect = NewHudRect(elementName, parent, new Vector2(0f, 0f), new Vector2(0f, 0f),
                                  new Vector2(left, RaceHud.BarBottom),
                                  new Vector2(RaceHud.BarWidth * RaceHud.PixelAspect, RaceHud.BarThickness));
            var image = rect.gameObject.AddComponent<Image>();
            image.color = colour;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>The weapon charge bar (FUN_0005733B): a 46x3 box the graphic splits into its pieces.</summary>
        static WeaponChargeBar NewHudWeaponBar(string elementName, Transform parent, float left, float bottom,
                                               float width, float height)
        {
            var rect = NewHudRect(elementName, parent, new Vector2(0f, 0f), new Vector2(0f, 0f),
                                  new Vector2(left, bottom), new Vector2(width, height));
            // a Graphic needs its CanvasRenderer; AddComponent does not add it for this subclass
            rect.gameObject.AddComponent<CanvasRenderer>();
            var bar = rect.gameObject.AddComponent<WeaponChargeBar>();
            bar.raycastTarget = false;
            return bar;
        }

        /// <summary>
        /// The front-end menus (docs/unity-plan.md Step 5, docs/formats/mainmenu.md): one uGUI Canvas
        /// per menu, because that is what the original's screens are - the same MAINMENU.SPR background
        /// and the same MAINBT_<n> bitmaps, with only the .ST0 tags changing.  The rows' rectangles
        /// come from the button sprites' own headers at run time (FUN_0005b87f); the values authored
        /// here are the archive's own (19, 28 + 19(n-1), 120x15) so the scene previews before Play.
        /// </summary>
        [MenuItem("Slipstream/Rebuild menu scene")]
        public static void BuildMenus()
        {
            Directory.CreateDirectory(Folder);
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            camera.tag = "MainCamera";

            var root = new GameObject("Menus");
            root.AddComponent<GameBootstrap>();

            // ---- the main menu: OPT1..OPT5, five rows (FUN_0004CDB0: EAX = "OPT1", ECX = 5)
            var start = BuildMenuCanvas("Start Menu", 0, new[] { "OPT1", "OPT2", "OPT3", "OPT4", "OPT5" },
                                        rowCount: 5);
            // ---- the race type: OP11..OP13, three rows (FUN_0004CEAC: EAX = "OP11", ECX = 3)
            var raceType = BuildMenuCanvas("Race Type", 1, new[] { "OP11", "OP12", "OP13" }, rowCount: 3);

            // the two canvases share MAINMENU.SPR, so the race-type screen sits on the same picture;
            // only its three rows exist until the controller dissolves over to it.  Its canvas is off
            // in the authored scene so the Editor shows the menu the game starts on, not both at once.
            raceType.SetLevel(0);
            raceType.SetVisible(false);

            var flow = new GameObject("Menu Flow");
            var controller = flow.AddComponent<MenuController>();

            // ---- the vehicle selection: the showroom and the panel, one canvas (FUN_000458c8)
            var vehicle = BuildVehicleCanvas("Vehicle Select", 2);
            var track = BuildTrackCanvas("Track Select", 3);
            controller.Configure(start, raceType, 0, vehicle, 1, track);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, MenusScene);
            Debug.Log("Slipstream: menu scene written to " + MenusScene);
        }

        /// <summary>
        /// The vehicle selection screen (docs/formats/vehicle-select.md).  Only the showroom's own
        /// background is authored - everything else (the ten crafts, the title, the panel) is composed
        /// at run time from the sprite headers and the string table, because that is what the original
        /// does; the authored picture keeps the scene readable in the Editor.
        /// </summary>
        static VehicleScreen BuildVehicleCanvas(string name, int order)
        {
            var canvasObject = new GameObject(name, typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;

            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(MenuScreen.FrameWidth, MenuScreen.FrameHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var screen = new GameObject("Screen", typeof(RectTransform));
            screen.transform.SetParent(canvasObject.transform, false);
            var screenRect = (RectTransform)screen.transform;
            screenRect.anchorMin = new Vector2(0.5f, 0.5f);
            screenRect.anchorMax = new Vector2(0.5f, 0.5f);
            screenRect.pivot = new Vector2(0.5f, 0.5f);
            screenRect.anchoredPosition = Vector2.zero;
            screenRect.sizeDelta = new Vector2(MenuScreen.ScreenWidth, MenuScreen.ScreenHeight);
            screenRect.localScale = new Vector3(1f, 1f / MenuScreen.PixelAspect, 1f);

            var background = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer),
                                            typeof(Image), typeof(SpriteHydrator));
            background.transform.SetParent(screenRect, false);
            var backgroundRect = (RectTransform)background.transform;
            backgroundRect.anchorMin = new Vector2(0f, 1f);
            backgroundRect.anchorMax = new Vector2(0f, 1f);
            backgroundRect.pivot = new Vector2(0f, 1f);
            backgroundRect.anchoredPosition = Vector2.zero;
            backgroundRect.sizeDelta = new Vector2(VehicleArt.ScreenWidth, VehicleArt.ScreenHeight);
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                SpriteFolder + "ch_team.spr.asset");
            backgroundImage.color = Color.white;
            backgroundImage.raycastTarget = false;
            background.GetComponent<SpriteHydrator>().Configure("ch_team.spr");

            var vehicle = canvasObject.AddComponent<VehicleScreen>();
            vehicle.Configure(screenRect);
            canvas.enabled = false;
            return vehicle;
        }

        /// <summary>
        /// The track list (docs/formats/track-select.md).  Only the starfield is authored - the title,
        /// the ten row bitmaps with their stamped names and the globe are composed at run time from the
        /// archive, which is what FUN_0005ad44 does.
        /// </summary>
        static TrackSelectScreen BuildTrackCanvas(string name, int order)
        {
            var canvasObject = new GameObject(name, typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;

            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(MenuScreen.FrameWidth, MenuScreen.FrameHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var screen = new GameObject("Screen", typeof(RectTransform));
            screen.transform.SetParent(canvasObject.transform, false);
            var screenRect = (RectTransform)screen.transform;
            screenRect.anchorMin = new Vector2(0.5f, 0.5f);
            screenRect.anchorMax = new Vector2(0.5f, 0.5f);
            screenRect.pivot = new Vector2(0.5f, 0.5f);
            screenRect.anchoredPosition = Vector2.zero;
            screenRect.sizeDelta = new Vector2(MenuScreen.ScreenWidth, MenuScreen.ScreenHeight);
            screenRect.localScale = new Vector3(1f, 1f / MenuScreen.PixelAspect, 1f);

            // STARS.SPR: the 320x200 starfield the screen is drawn over (0x5b2a1)
            var background = new GameObject("Starfield", typeof(RectTransform), typeof(CanvasRenderer),
                                            typeof(Image), typeof(SpriteHydrator));
            background.transform.SetParent(screenRect, false);
            var backgroundRect = (RectTransform)background.transform;
            backgroundRect.anchorMin = new Vector2(0f, 1f);
            backgroundRect.anchorMax = new Vector2(0f, 1f);
            backgroundRect.pivot = new Vector2(0f, 1f);
            backgroundRect.anchoredPosition = Vector2.zero;
            backgroundRect.sizeDelta = new Vector2(TrackSelect.ScreenWidth, TrackSelect.ScreenHeight);
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "stars.spr.asset");
            backgroundImage.color = Color.white;
            backgroundImage.raycastTarget = false;
            background.GetComponent<SpriteHydrator>().Configure("stars.spr");

            var track = canvasObject.AddComponent<TrackSelectScreen>();
            track.Configure(screenRect);
            canvas.enabled = false;
            return track;
        }

        static MenuScreen BuildMenuCanvas(string name, int order, string[] tags, int rowCount)
        {
            var canvasObject = new GameObject(name, typeof(Canvas), typeof(CanvasScaler),
                                              typeof(GraphicRaycaster));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            // the frame, not the pixel grid: 320x240 design units is 4:3, which is how a 320x200
            // mode-13h screen was shown on a CRT (one column is 5/6 of a row)
            scaler.referenceResolution = new Vector2(MenuScreen.FrameWidth, MenuScreen.FrameHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            // the original's 320x200 design screen, centred and pillarboxed in a wider window
            var screen = new GameObject("Screen", typeof(RectTransform));
            screen.transform.SetParent(canvasObject.transform, false);
            var screenRect = (RectTransform)screen.transform;
            screenRect.anchorMin = new Vector2(0.5f, 0.5f);
            screenRect.anchorMax = new Vector2(0.5f, 0.5f);
            screenRect.pivot = new Vector2(0.5f, 0.5f);
            screenRect.anchoredPosition = Vector2.zero;
            screenRect.sizeDelta = new Vector2(MenuScreen.ScreenWidth, MenuScreen.ScreenHeight);
            // 320 columns by 200 rows in original pixels; the vertical stretch gives each pixel the
            // CRT's aspect, so the picture is 320x240 design units = 4:3
            screenRect.localScale = new Vector3(1f, 1f / MenuScreen.PixelAspect, 1f);

            // MAINMENU.SPR: the cockpit the original loads before any row (0x4CF70)
            var background = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer),
                                            typeof(Image), typeof(SpriteHydrator));
            background.transform.SetParent(screenRect, false);
            var backgroundRect = (RectTransform)background.transform;
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                SpriteFolder + "mainmenu.spr.asset");
            backgroundImage.color = Color.white;
            backgroundImage.raycastTarget = false;
            background.GetComponent<SpriteHydrator>().Configure("mainmenu.spr");

            var bakedFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                ContentPaths.BakedPath("Fonts", "menufont.fnt.asset"));

            for (int i = 0; i < rowCount; i++)
            {
                var row = new GameObject("Row " + (i + 1), typeof(RectTransform), typeof(CanvasRenderer),
                                         typeof(Image));
                row.transform.SetParent(screenRect, false);
                var rowRect = (RectTransform)row.transform;
                rowRect.anchorMin = new Vector2(0f, 1f);
                rowRect.anchorMax = new Vector2(0f, 1f);
                rowRect.pivot = new Vector2(0f, 1f);
                rowRect.anchoredPosition = new Vector2(19f, -(28f + 19f * i));
                rowRect.sizeDelta = new Vector2(120f, 15f);

                var image = row.GetComponent<Image>();
                image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                    SpriteFolder + "mainbt_" + (i + 1) + ".spr.asset");
                image.color = Color.white;
                image.raycastTarget = false;

                // the authored label, at the box the original stamps it into: y = 2, centred
                var label = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer),
                                           typeof(TextMeshProUGUI), typeof(TmpFontHydrator));
                label.transform.SetParent(rowRect, false);
                var labelRect = (RectTransform)label.transform;
                labelRect.anchorMin = new Vector2(0f, 1f);
                labelRect.anchorMax = new Vector2(1f, 1f);
                labelRect.pivot = new Vector2(0.5f, 1f);
                labelRect.offsetMin = new Vector2(0f, -15f);
                labelRect.offsetMax = new Vector2(0f, -2f);

                var tmp = label.GetComponent<TextMeshProUGUI>();
                tmp.font = bakedFont;
                tmp.fontSize = bakedFont != null ? bakedFont.faceInfo.pointSize : 13f;
                tmp.enableAutoSizing = false;
                tmp.alignment = TextAlignmentOptions.Top;
                tmp.overflowMode = TextOverflowModes.Overflow;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.raycastTarget = false;
                tmp.color = Color.white;
                tmp.text = ReadPreviewString("mainmenu.st0", tags[i]);
                tmp.ForceMeshUpdate();

                var hydrator = label.GetComponent<TmpFontHydrator>();
                hydrator.Configure("menufont.fnt", tmp.text);
                hydrator.ConfigurePalette(FontPaletteTable.ScreenFor("menufont.fnt") ?? "");
                hydrator.ConfigureStringTable("mainmenu.st0", tags[i]);

                var view = row.AddComponent<MenuRow>();
                view.Configure(i + 1, tags[i], tmp);
            }

            var menu = canvasObject.AddComponent<MenuScreen>();
            menu.Configure(screenRect, tags);
            return menu;
        }

        /// <summary>Opens the menu scene - the CLI's entry point, since a string path cannot be passed through an eval.</summary>
        public static void OpenMenusScene()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(MenusScene);
        }

        static void Build(string path, string rootName, bool withBootstrap)
        {            UnityEngine.SceneManagement.Scene scene =                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera");
            var cam = camera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            camera.tag = "MainCamera";

            var root = new GameObject(rootName);
            if (withBootstrap)
            {
                root.AddComponent<GameBootstrap>();
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
        }
    }
}
