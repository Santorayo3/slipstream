// The track introduction's 2D pictures, built the way FUN_000573b7 loads them.
//
//   STARS.SPR    the 320x200 starfield (0x57568) and the screen's 248-entry palette (0x575a4)
//   CH_TRACK.SPR the 176x15 title bar (0x57486); its track name is a TMP line (TrackIntroScreen)
//   FACE.SPR     the reporter's 132x100 head at (182,25) (0x57440, 0x41c0a) - FFACE.SPR when the
//                script header's +0x08 word is nonzero (the F set: five tracks and their IN1 files)
//   MOUTH_/EYES_/LIDS_/BROWS_<A..>.SPR  the expression layers, 15/20/4/6 frames each (0x41c59's
//                loader patches '?' with A, B, ...); the F-prefixed families go with FFACE
//
// Every picture resolves through STARS.SPR's palette: the screen uploads that one block (0x32c9f)
// before the globe is drawn and the overlays are blitted without a palette of their own.  FACE
// and FFACE carry a copy of the same 248 entries in their file; the port uses the STARS block.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One expression layer's frames, 0 = 'A'.</summary>
    public sealed class FaceLayerArt
    {
        public Sprite[] Frames;
        public int X;
        public int Y;

        public bool IsValid => Frames != null && Frames.Length > 0 && Frames[0] != null;
    }

    /// <summary>Everything the track introduction draws over its globe.</summary>
    public sealed class TrackIntroArt
    {
        public Sprite Backdrop;
        public Sprite Title;
        public Sprite Face;

        /// <summary>In the script's record order: 0 mouth, 1 eyes, 2 lids, 3 brows.</summary>
        public FaceLayerArt[] Layers;

        /// <summary>The DAC the whole screen resolves through: STARS.SPR's 248-entry block.</summary>
        public PaletteFile Palette;

        readonly List<Object> _owned = new List<Object>();

        public bool Built { get; private set; }
        public bool FSet { get; private set; }

        public bool TryBuild(bool fSet, out ContentProblem problem)
        {
            Built = false;
            FSet = fSet;
            Layers = null;

            if (!TryRead(TrackIntro.BackdropId, out byte[] backdropBytes, out problem)) return false;
            var backdrop = SpriteFile.Parse(backdropBytes, TrackIntro.BackdropId);
            if (!backdrop.Ok)
            {
                problem = backdrop.Problem;
                return false;
            }

            Palette = backdrop.Value.Palette;
            if (Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    TrackIntro.BackdropId + " carries no embedded palette", TrackIntro.BackdropId);
                return false;
            }

            Backdrop = OwnSprite(backdrop.Value, TrackIntro.BackdropId, "track intro starfield");
            if (Backdrop == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the starfield has no size",
                                             TrackIntro.BackdropId);
                return false;
            }

            if (!TryRead(TrackIntro.TitleId, out byte[] titleBytes, out problem)) return false;
            var title = SpriteFile.Parse(titleBytes, TrackIntro.TitleId);
            if (!title.Ok)
            {
                problem = title.Problem;
                return false;
            }
            Title = OwnSprite(title.Value, TrackIntro.TitleId, "track intro title");
            if (Title == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the title bar has no size",
                                             TrackIntro.TitleId);
                return false;
            }

            string faceId = TrackIntro.FaceId(fSet);
            if (!TryRead(faceId, out byte[] faceBytes, out problem)) return false;
            var face = SpriteFile.Parse(faceBytes, faceId);
            if (!face.Ok)
            {
                problem = face.Problem;
                return false;
            }
            Face = OwnSprite(face.Value, faceId, "track intro face");
            if (Face == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the face has no size", faceId);
                return false;
            }

            Layers = new FaceLayerArt[TrackIntro.LayerCount];
            for (int layer = 0; layer < TrackIntro.LayerCount; layer++)
            {
                var def = TrackIntro.Layer(layer, fSet);
                var frames = new Sprite[def.Frames];
                for (int frame = 0; frame < def.Frames; frame++)
                {
                    string id = def.SpriteId(frame);
                    if (!TryRead(id, out byte[] bytes, out problem)) return false;
                    var parsed = SpriteFile.Parse(bytes, id);
                    if (!parsed.Ok)
                    {
                        problem = parsed.Problem;
                        return false;
                    }

                    frames[frame] = OwnSprite(parsed.Value, id, id);
                    if (frames[frame] == null)
                    {
                        problem = new ContentProblem(ContentError.BadHeader,
                            "expression frame " + id + " has no size", id);
                        return false;
                    }
                }

                Layers[layer] = new FaceLayerArt
                {
                    Frames = frames,
                    X = TrackIntro.FaceX + def.X,
                    Y = TrackIntro.FaceY + def.Y,
                };
            }

            Built = true;
            problem = null;
            return true;
        }

        /// <summary>The palette colour an ink index resolves to (eight-bit RGB, as MenuArt does).</summary>
        public Color InkColor(int index)
        {
            byte[] rgb = MenuArt.PaletteToRgb(Palette);
            if (rgb == null || index < 0 || index * 3 + 2 >= rgb.Length) return Color.white;
            return new Color32(rgb[index * 3], rgb[index * 3 + 1], rgb[index * 3 + 2], 255);
        }

        public void Release()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                var owned = _owned[i];
                if (owned == null) continue;
                if (owned is Sprite sprite && sprite.texture != null) Discard(sprite.texture);
                Discard(owned);
            }
            _owned.Clear();

            Backdrop = null;
            Title = null;
            Face = null;
            Layers = null;
            Palette = null;
            Built = false;
        }

        Sprite OwnSprite(SpriteFile file, string id, string name)
        {
            var texture = SpriteTexture.Build(file, Palette, name);
            if (texture == null) return null;
            _owned.Add(texture);
            var sprite = SpriteTexture.ToSprite(texture, id);
            if (sprite != null) _owned.Add(sprite);
            return sprite;
        }

        static bool TryRead(string id, out byte[] bytes, out ContentProblem problem) =>
            MenuArt.TryRead(id, out bytes, out problem);

        static void Discard(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
