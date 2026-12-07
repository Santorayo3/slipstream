// The build half of docs/asset-pipeline.md section 5.
//
// A scene references the baked assets from Assets/Generated/ so the Editor can author it like any Unity
// scene.  During a build, ContentBuildStripper nulls exactly those references inside each packed scene -
// in memory, on the scene that is being serialised - so the player holds the content ids and nothing
// derived from the original data.  The authored scene on disk is never touched, which is why a failed
// build cannot leave the project stripped.
using System;
using Slipstream.Content;
using Slipstream.Game;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Slipstream.Editor
{
    public static class GeneratedAssets
    {
        /// <summary>
        /// True when the object is a generated asset that must not reach the player.  A TextMeshPro font
        /// asset is the one exception, and only in its *metrics* form: it carries the glyph rects and
        /// advances (so a shipped atlas still lines up) but must hold no atlas texture and no texture in
        /// its material - the pixels are what the pipeline keeps out of the build.  See
        /// docs/asset-pipeline.md section 5.
        /// </summary>
        public static bool IsGenerated(UnityEngine.Object value)
        {
            if (value == null) return false;
            string path = AssetDatabase.GetAssetPath(value);
            if (!ContentPaths.IsBakedAssetPath(path)) return false;
            return !IsMetricsOnlyFont(value);
        }

        /// <summary>
        /// A TMP font asset that carries no pixels: no atlas texture, and a material with no main texture.
        /// This is the form the bake writes for the build; everything else under the baked root goes.
        /// </summary>
        public static bool IsMetricsOnlyFont(UnityEngine.Object value)
        {
            var font = value as TMPro.TMP_FontAsset;
            if (font == null) return false;

            if (font.atlasTextures != null)
                foreach (var texture in font.atlasTextures)
                    if (texture != null) return false;

            var material = font.material;
            if (material != null && material.mainTexture != null) return false;
            return true;
        }

        /// <summary>
        /// Nulls every serialised reference to a baked asset in <paramref name="scene"/>.  The rule is the
        /// folder prefix, not a list of component types, so it covers meshes and materials today and
        /// sprites and audio the day their bakes exist - plus the one named exception: a TextMeshPro font
        /// asset with no pixels in it (metrics only) stays, because that is what a shipped atlas is
        /// rebuilt against (<see cref="GeneratedAssets.IsMetricsOnlyFont"/>).
        /// </summary>
        public static int StripScene(Scene scene)
        {
            int stripped = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Component component in root.GetComponentsInChildren<Component>(true))
                {
                    if (component == null) continue;
                    var serialized = new SerializedObject(component);
                    var property = serialized.GetIterator();
                    bool changed = false;
                    while (property.NextVisible(true))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        if (!IsGenerated(property.objectReferenceValue)) continue;
                        property.objectReferenceValue = null;
                        changed = true;
                        stripped++;
                    }
                    if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            return stripped;
        }

        /// <summary>How many content ids the scene names - the state that must survive the strip.</summary>
        public static int CountContentIds(Scene scene)
        {
            int count = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ContentHydrator hydrator in root.GetComponentsInChildren<ContentHydrator>(true))
                    if (hydrator != null && !string.IsNullOrEmpty(hydrator.AssetId)) count++;
            }
            return count;
        }
    }

    /// <summary>Runs for every scene the build packs (see <see cref="GeneratedAssets.StripScene"/>).</summary>
    public sealed class ContentBuildStripper : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // this callback also fires when a scene is processed outside a build - entering Play Mode is
            // the one that matters: stripping there empties the Editor's preview (the sprite goes white,
            // the ships lose their mesh) while the hydrators skip their rebuild because the baked asset
            // looked present when they woke up.  Only a build is strip time.
            if (!BuildPipeline.isBuildingPlayer) return;

            int stripped = GeneratedAssets.StripScene(scene);
            if (stripped == 0) return;
            Debug.Log("Slipstream build strip: " + scene.name + " - " + stripped +
                      " baked reference(s) replaced by content ids");
        }
    }
}
