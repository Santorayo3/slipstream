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
        public const string ContentSetupScene = Folder + "/90_ContentSetup.unity";

        [MenuItem("Slipstream/Rebuild scenes")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Folder);

            Build(BootScene, "Boot", withBootstrap: true);
            Build(FrontEndScene, "FrontEnd", withBootstrap: true);
            Build(RaceScene, "Race", withBootstrap: true);
            Build(ContentSetupScene, "ContentSetup", withBootstrap: true);

            EditorBuildSettings.scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootScene, true),
                new EditorBuildSettingsScene(FrontEndScene, true),
                new EditorBuildSettingsScene(RaceScene, true),
                new EditorBuildSettingsScene(ContentSetupScene, true),
            }.ToArray();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Slipstream: 4 scenes rebuilt under " + Folder);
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
