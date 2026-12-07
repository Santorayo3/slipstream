using System.Collections.Generic;
using System.IO;
using Slipstream.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        public const string ContentSetupScene = Folder + "/90_ContentSetup.unity";

        [MenuItem("Slipstream/Rebuild scenes")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Folder);

            Build(BootScene, "Boot", withBootstrap: true);
            Build(FrontEndScene, "FrontEnd", withBootstrap: true);
            Build(RaceScene, "Race", withBootstrap: true);
            BuildShipPreview();
            Build(ContentSetupScene, "ContentSetup", withBootstrap: true);

            EditorBuildSettings.scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootScene, true),
                new EditorBuildSettingsScene(FrontEndScene, true),
                new EditorBuildSettingsScene(RaceScene, true),
                new EditorBuildSettingsScene(ShipPreviewScene, true),
                new EditorBuildSettingsScene(ContentSetupScene, true),
            }.ToArray();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Slipstream: 5 scenes rebuilt under " + Folder);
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

        static void Build(string path, string rootName, bool withBootstrap)
        {
            UnityEngine.SceneManagement.Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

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
