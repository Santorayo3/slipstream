using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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

        [MenuItem("Slipstream/Rebuild scenes")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Folder);

            Build(BootScene, "Boot", withBootstrap: true);
            Build(FrontEndScene, "FrontEnd", withBootstrap: true);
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

            var canvasObject = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler));
            canvasObject.transform.SetParent(root.transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RaceHud.ScreenWidth, RaceHud.ScreenHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var hud = canvasObject.AddComponent<RaceHud>();
            hud.Session = session;
            hud.View = raceCamera;
            hud.PaletteId = ContentRequirements.TrackName(session.TrackId) + ".pal";
            hud.TimeFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(TimeFontAsset);
            hud.SpeedFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(SpeedFontAsset);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, RaceScene);
            Debug.Log("Slipstream: race scene written to " + RaceScene + " (track " + RaceTrackContent +
                      ", trace " + RaceTracePath + ")");
        }

        static void Build(string path, string rootName, bool withBootstrap)
        {
            UnityEngine.SceneManagement.Scene scene =
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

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
