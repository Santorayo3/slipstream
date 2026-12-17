// The Configuration screen's pictures, palette and string tables, loaded the way FUN_0004723c's
// loader and the two panels' draw bodies use them (docs/formats/configuration.md):
//
//   GARAGEA.SPR   0x471f0  the full-screen backdrop - and the screen's palette, which it carries
//   GARAGEB.SPR   0x471fc  the picture the button interiors are refilled from
//   CNFBLOCK.SPR  0x47208  the 119x19 half-tone over the Difficulty button when [0x47230] is 0
//   CNFFONT.FNT   0x47215  the screen's font (validated by FontPaletteTable's garagea.spr entry)
//   CONFIG.ST<n>           the root screen's labels (TITL, BUT1..BUT6)
//   GENERAL.ST<n>          the General panel's labels and Off/On strings
//   DETAIL.ST<n>           the Detail panel's title and Ok (BUT1, TITL); its one row is the port's
//                          Resolution option, whose label and value strings are code constants
//
// Each button is FUN_0005609f's four one-pixel border lines around the interior slice of GARAGEB
// (or GARAGEA while hovered): the sprite is blitted at (0,0) clipped to the button's inside, so a
// button's pixels are the full picture's pixels at the same screen coordinates.
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>The Configuration panels' pictures, palette, and per-language string tables.</summary>
    public sealed class ConfigurationArt
    {
        public const string BackdropId = "garagea.spr";
        public const string OverlayId = "garageb.spr";
        public const string BlockId = "cnfblock.spr";
        public const string FontId = "cnffont.fnt";

        /// <summary>The palette indices FUN_0005609f loads into BP for the four border lines.</summary>
        public const int EdgeTop = 0x25;
        public const int EdgeLeft = 0x2B;
        public const int EdgeDark = 0x0A;

        /// <summary>CNFBLOCK's ink as the image holds it (the sprite's pixels are index 0xA5).</summary>
        public const int BlockInk = 0xA5;

        /// <summary>The three names the language row prints (image pointers at 0x49d88).</summary>
        public static readonly string[] LanguageNames = { "English", "Francais", "Deutsch" };

        // the two strings the speed row prints, loaded as immediates at 0x47c0b / 0x47c0f
        public const string SpeedMiles = "mph";
        public const string SpeedKilometres = "km/h";

        // the Detail panel's own Resolution row (not in the original's DETAIL.ST tables)
        public const string ResolutionLabel = "Resolution:";
        public static readonly string[] ResolutionNames = { "High", "Medium", "Low" };

        public const int PictureWidth = 320;
        public const int PictureHeight = 200;

        readonly List<Object> _owned = new List<Object>();
        readonly Dictionary<string, StringTableFile> _tables = new Dictionary<string, StringTableFile>();

        Texture2D _backdropTexture;
        Texture2D _overlayTexture;
        Texture2D _blockTexture;
        byte[] _rgb;

        public Sprite Backdrop { get; private set; }
        public Sprite Block { get; private set; }
        public PaletteFile Palette { get; private set; }
        public bool Built { get; private set; }

        /// <summary>The loaded language name for a value 0..2 (the original prints the table's own names).</summary>
        public static string LanguageName(int language) =>
            LanguageNames[Mathf.Clamp(language, 0, LanguageNames.Length - 1)];

        /// <summary>The speed display's two strings: 0 is mph, anything else km/h (0x47b9e..0x47bb8).</summary>
        public static string SpeedLabel(int value) => value == 0 ? SpeedMiles : SpeedKilometres;

        /// <summary>The Resolution value's string: 0 High, 1 Medium, 2 Low.</summary>
        public static string ResolutionName(int resolution) =>
            ResolutionNames[Mathf.Clamp(resolution, 0, ResolutionNames.Length - 1)];

        public bool TryBuild(out ContentProblem problem)
        {
            Built = false;

            if (!TryPicture(BackdropId, out SpriteFile backdrop, out problem)) return false;
            Palette = backdrop.Palette;
            if (Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    BackdropId + " carries no embedded palette", BackdropId);
                return false;
            }

            _rgb = MenuArt.PaletteToRgb(Palette);

            _backdropTexture = Own(SpriteTexture.Build(backdrop, Palette, BackdropId));
            Backdrop = Own(SpriteTexture.ToSprite(_backdropTexture, BackdropId));

            if (!TryPicture(OverlayId, out SpriteFile overlay, out problem)) return false;
            _overlayTexture = Own(SpriteTexture.Build(overlay, overlay.Palette ?? Palette, OverlayId));

            if (!TryPicture(BlockId, out SpriteFile block, out problem)) return false;
            _blockTexture = Own(SpriteTexture.Build(block, Palette, BlockId));
            Block = Own(SpriteTexture.ToSprite(_blockTexture, BlockId));

            Built = _backdropTexture != null && _overlayTexture != null && Block != null;
            if (!Built)
            {
                problem = new ContentProblem(ContentError.BadHeader, "a configuration picture has no size");
                return false;
            }

            problem = null;
            return true;
        }

        /// <summary>A palette index as the eight-bit colour the sprite converter writes, for the borders.</summary>
        public Color32 PaletteColour(int index)
        {
            int at = Mathf.Clamp(index, 0, 255) * 3;
            return new Color32(_rgb[at], _rgb[at + 1], _rgb[at + 2], 255);
        }

        /// <summary>
        /// The slice of GARAGEB (normal) or GARAGEA (hovered) a button's interior shows, in the
        /// texture's bottom-up pixel space: the frame's four one-pixel lines cover the edge, so the
        /// blit is clipped to (left+1, top+1)-(right-1, bottom-1).
        /// </summary>
        public Sprite BodySprite(bool hovered, int[] rect, string name)
        {
            Texture2D texture = hovered ? _backdropTexture : _overlayTexture;
            if (texture == null || rect == null || rect.Length < 4) return null;

            int x1 = rect[0], y1 = rect[1], x2 = rect[2], y2 = rect[3];
            int width = x2 - x1 - 1;
            int height = y2 - y1 - 1;
            if (width <= 0 || height <= 0) return null;

            var pixels = new Rect(x1 + 1, PictureHeight - y2, width, height);
            var sprite = Sprite.Create(texture, pixels, new Vector2(0f, 1f), 100f, 0,
                                       SpriteMeshType.FullRect);
            sprite.name = name;
            Own(sprite);
            return sprite;
        }

        /// <summary>
        /// One of the screen's string tables for the current language: <paramref name="stem"/> is
        /// "config" for CONFIG.ST&lt;n&gt;, "general" for GENERAL.ST&lt;n&gt; or "detail" for
        /// DETAIL.ST&lt;n&gt;.  Null (with the warning logged by the reader) when the archive has no
        /// such entry.
        /// </summary>
        public StringTableFile Table(string stem, int language)
        {
            int index = Mathf.Clamp(language, 0, 2);
            string id = stem + ".st" + index;
            if (_tables.TryGetValue(id, out var cached)) return cached;

            StringTableFile table = null;
            if (MenuArt.TryRead(id, out byte[] bytes, out ContentProblem problem))
            {
                var parsed = StringTableFile.Parse(bytes, id);
                if (!parsed.Ok)
                {
                    Debug.LogWarning("ConfigurationArt: " + id + ": " + parsed.Problem);
                }
                else
                {
                    table = parsed.Value;
                }
            }
            else
            {
                Debug.LogWarning("ConfigurationArt: " + id + ": " + problem);
            }

            _tables[id] = table;
            return table;
        }

        static bool TryPicture(string id, out SpriteFile picture, out ContentProblem problem)
        {
            picture = null;
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem)) return false;
            var parsed = SpriteFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            picture = parsed.Value;
            return true;
        }

        T Own<T>(T value) where T : Object
        {
            if (value != null) _owned.Add(value);
            return value;
        }

        public void Release()
        {
            foreach (var owned in _owned)
                if (owned != null)
                {
                    if (Application.isPlaying) Object.Destroy(owned);
                    else Object.DestroyImmediate(owned);
                }

            _owned.Clear();
            _tables.Clear();
            _backdropTexture = null;
            _overlayTexture = null;
            _blockTexture = null;
            Backdrop = null;
            Block = null;
            Palette = null;
            Built = false;
        }
    }
}
