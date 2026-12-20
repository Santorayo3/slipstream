using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Slipstream.Editor
{
    /// <summary>
    /// Project-window context menu for a baked .spr.asset: exports its linked Texture2D as a PNG,
    /// preserving the sheet's transparency.  The baked texture is readable, so EncodeToPNG is exact;
    /// the Graphics.Blit fallback covers an unreadable texture without changing the source asset.
    /// </summary>
    public static class SpritePngExport
    {
        const string SpriteAssetSuffix = ".spr.asset";

        [MenuItem("Assets/Export as PNG", true)]
        public static bool ValidateExportSelected() => !string.IsNullOrEmpty(SelectedSpriteAssetPath());

        [MenuItem("Assets/Export as PNG", false, 30)]
        public static void ExportSelected()
        {
            string assetPath = SelectedSpriteAssetPath();
            if (string.IsNullOrEmpty(assetPath)) return;

            string defaultName = Path.GetFileName(assetPath);
            defaultName = defaultName.Substring(0, defaultName.Length - SpriteAssetSuffix.Length);
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string defaultDirectory = Path.Combine(projectRoot, Path.GetDirectoryName(assetPath) ?? "");
            string pngPath = EditorUtility.SaveFilePanel("Export as PNG", defaultDirectory, defaultName, "png");
            if (string.IsNullOrEmpty(pngPath)) return;
            if (!pngPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) pngPath += ".png";

            string error;
            if (!ExportSprite(assetPath, pngPath, out error))
            {
                Debug.LogError("Export as PNG: " + error);
                return;
            }

            Debug.Log("Export as PNG: wrote " + pngPath);
            if (IsInsideProject(pngPath)) AssetDatabase.Refresh();
        }

        /// <summary>True for an existing baked sprite asset (.spr.asset whose main object is a Sprite).</summary>
        public static bool IsSpriteAsset(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                   assetPath.EndsWith(SpriteAssetSuffix, StringComparison.OrdinalIgnoreCase) &&
                   AssetDatabase.LoadAssetAtPath<Sprite>(assetPath) != null;
        }

        /// <summary>Writes the sprite's texture to <paramref name="pngPath"/> as RGBA PNG.</summary>
        public static bool ExportSprite(string assetPath, string pngPath, out string error)
        {
            error = null;
            if (!IsSpriteAsset(assetPath))
            {
                error = "'" + assetPath + "' is not a .spr.asset Sprite";
                return false;
            }
            if (string.IsNullOrEmpty(pngPath))
            {
                error = "no output path was given";
                return false;
            }

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            Texture2D texture = sprite != null ? sprite.texture : null;
            if (texture == null)
            {
                error = "'" + assetPath + "' has no texture";
                return false;
            }

            Texture2D temporary = null;
            try
            {
                Texture2D readable = texture;
                if (!texture.isReadable)
                {
                    temporary = CopyReadable(texture);
                    readable = temporary;
                }
                byte[] png = readable.EncodeToPNG();
                if (png == null || png.Length == 0)
                {
                    error = "could not encode '" + assetPath + "' as PNG";
                    return false;
                }
                string directory = Path.GetDirectoryName(pngPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllBytes(pngPath, png);
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
            finally
            {
                if (temporary != null) Object.DestroyImmediate(temporary);
            }
        }

        static string SelectedSpriteAssetPath()
        {
            Object[] selected = Selection.objects;
            if (selected == null || selected.Length != 1) return null;
            string path = AssetDatabase.GetAssetPath(selected[0]);
            return IsSpriteAsset(path) ? path : null;
        }

        static Texture2D CopyReadable(Texture2D source)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0,
                                                              RenderTextureFormat.ARGB32,
                                                              RenderTextureReadWrite.sRGB);
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                copy.Apply(false, false);
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        static bool IsInsideProject(string path)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(projectRoot + Path.DirectorySeparatorChar,
                                       StringComparison.OrdinalIgnoreCase);
        }
    }
}
