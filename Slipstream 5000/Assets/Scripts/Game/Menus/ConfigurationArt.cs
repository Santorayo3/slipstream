// The Configuration screen's pictures, palette and string tables, loaded the way FUN_0004723c's
// loader and the two panels' draw bodies use them (docs/formats/configuration.md):
//
//   GARAGEA.SPR   0x471f0  the full-screen backdrop - and the screen's palette, which it carries
//   GARAGEB.SPR   0x471fc  the picture the button interiors are refilled from
//   CNFBLOCK.SPR  0x47208  the 119x19 half-tone over the Difficulty button when [0x47230] is 0
//   CNFFONT.FNT   0x47215  the screen's font (validated by FontPaletteTable's garagea.spr entry)
//   CONFIG.ST<n>           the root screen's labels (TITL, BUT1..BUT6)
//   GENERAL.ST<n>          the General panel's labels and Off/On strings
//   DETAIL.ST<n>           the Detail panel's title and Ok (BUT1, TITL); its three setting rows
//                          (Resolution, Reflections, Aspect Ratio) are the port's own, with
//                          their three-language strings in ResolutionLabels/ReflectionLabels/
//                          AspectLabels and the value tables below
//   DIFF.ST<n>             the Difficulty panel's labels and values (CAT1, CAT2, BUT1, TITL,
//                          OFF0/OFF1, LEV0..LEV2)
//   SOUND.ST<n>            the Sound panel's labels and values (CAT1..CAT4, BUT1, TITL,
//                          OFF0/OFF1, ENG0..ENG2)
//   CONTROLS.ST<n>         the Controls panel and its Player Controls/calibration/conflict
//                          dialogs (PLY1/PLY2, CAL1/CAL2, REVA, DEFM/DEF0..DEF6/DEFO,
//                          JCT1/JCT2, JCB1, CNFT/CONF, TITL/BUT1, OFF0/OFF1)
//   CONTROLS.SPR           233x100 Player Controls dialog
//   CONBLOCK.SPR           133x35 mask drawn over the four direction bindings for non-keyboard schemes
//   JOYCAL.SPR/JOYCALD.SPR 233x100 calibration and conflict dialogs
//
// Each main button is FUN_0005609f's four one-pixel border lines around the interior slice of GARAGEB
// (or GARAGEA while hovered): the sprite is blitted at (0,0) clipped to the button's inside, so a
// button's pixels are the full picture's pixels at the same screen coordinates.  The two dialog
// buttons are FUN_000491ae instead: blue metallic border lines around the same local slice of
// JOYCALD (normal) or JOYCAL (hovered).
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
        public const string SmallFontId = "small.fnt";

        /// <summary>The palette indices FUN_0005609f loads into BP for the four border lines.</summary>
        public const int EdgeTop = 0x25;
        public const int EdgeLeft = 0x2B;
        public const int EdgeDark = 0x0A;

        /// <summary>The palette indices FUN_000491ae loads for the dialog button's four lines.</summary>
        public const int DialogButtonLeft = 0xA4;
        public const int DialogButtonTop = 0xA5;
        public const int DialogButtonRight = 0x8C;
        public const int DialogButtonBottom = 0x8B;

        /// <summary>The solid ink indices the two dialogs use (FUN_00048d43 / FUN_000489e8 / FUN_00048aa1).</summary>
        public const int PlayerControlsInk = 0x18;
        public const int PlayerControlsHighlight = 0x37;
        public const int DialogMessageInk = 0xFF;

        /// <summary>CONBLOCK's ink as the image holds it (the sprite's pixels are index 0xA5).</summary>
        public const int BlockInk = 0xA5;

        /// <summary>The three names the language row prints (image pointers at 0x49d88).</summary>
        public static readonly string[] LanguageNames = { "English", "Francais", "Deutsch" };

        // the two strings the speed row prints, loaded as immediates at 0x47c0b / 0x47c0f
        public const string SpeedMiles = "mph";
        public const string SpeedKilometres = "km/h";

        /// <summary>DIFF.ST0's LEV0..LEV2 fallbacks; the table itself localises them.</summary>
        public static readonly string[] LevelNames = { "Easy", "Normal", "Hard" };

        /// <summary>SOUND.ST0's ENG0..ENG2 fallbacks for the Engine Sounds and Music rows.</summary>
        public static readonly string[] SoundLevelNames = { "Off", "Quiet", "Normal" };

        /// <summary>The four scheme literals at 0x49CDD: Keyboard, Joystick 1, Joystick 2, Mouse.</summary>
        public static readonly string[] ControlSchemeNames = { "Keyboard", "Joystick 1", "Joystick 2", "Mouse" };

        public static readonly string[] SchemeNames = ControlSchemeNames;

        public const string ControlsTableStem = "controls";
        public const int DialogOriginX = 39;
        public const int DialogOriginY = 53;

        // The Detail panel's three port rows (the original DETAIL.ST tables only carry the six graphics
        // rows' tags, CAT1..CAT6).  English is the table's fallback; French and German follow the
        // original tables' own style (French keeps Off/On, German uses Aus/Ein).
        public const string ResolutionLabel = "Resolution:";
        public const string ReflectionsLabel = "Reflections:";
        public const string AspectLabel = "Aspect Ratio:";
        public static readonly string[] ResolutionLabels = { "Resolution:", "Résolution:", "Auflösung:" };
        public static readonly string[] ReflectionLabels = { "Reflections:", "Réflexions:", "Reflexionen:" };
        public static readonly string[] AspectLabels = { "Aspect Ratio:", "Format d'image:", "Seitenverhältnis:" };
        public static readonly string[] ResolutionNames = { "High", "Medium", "Low" };
        public static readonly string[][] ResolutionNamesByLanguage =
        {
            new[] { "High", "Medium", "Low" },
            new[] { "Haute", "Moyenne", "Basse" },
            new[] { "Hoch", "Mittel", "Niedrig" },
        };
        public static readonly string[] ReflectionNames = { "Off", "On" };
        public static readonly string[][] ReflectionNamesByLanguage =
        {
            new[] { "Off", "On" },
            new[] { "Off", "On" },
            new[] { "Aus", "Ein" },
        };
        public static readonly string[] AspectNames = { "Wide", "4:3" };
        public static readonly string[][] AspectNamesByLanguage =
        {
            new[] { "Wide", "4:3" },
            new[] { "Large", "4:3" },
            new[] { "Breit", "4:3" },
        };

        public const int PictureWidth = 320;
        public const int PictureHeight = 200;

        readonly List<Object> _owned = new List<Object>();
        readonly Dictionary<string, StringTableFile> _tables = new Dictionary<string, StringTableFile>();

        Texture2D _backdropTexture;
        Texture2D _overlayTexture;
        Texture2D _blockTexture;
        Texture2D _joyCalTexture;
        Texture2D _joyCalDTexture;
        byte[] _rgb;

        public Sprite Backdrop { get; private set; }
        public Sprite Block { get; private set; }
        public Sprite ControlsDialog { get; private set; }
        public Sprite ControlsBlock { get; private set; }
        public Sprite JoyCal { get; private set; }
        public Sprite JoyCalD { get; private set; }
        public PaletteFile Palette { get; private set; }
        public bool Built { get; private set; }

        /// <summary>The control scheme name as the original's literals print it (not localised).</summary>
        public static string ControlSchemeName(int scheme) =>
            ControlSchemeNames[Mathf.Clamp(scheme, 0, ControlSchemeNames.Length - 1)];

        /// <summary>The display name of a key/button code from 0x201BF, or empty for an unknown code.</summary>
        public static string ControlCodeName(int code) => ControlCodes.Name(code) ?? "";

        public static string SchemeName(int scheme) => ControlSchemeName(scheme);

        public static string KeyName(int code) => ControlCodes.Name(code) ?? "";


        /// <summary>The loaded language name for a value 0..2 (the original prints the table's own names).</summary>
        public static string LanguageName(int language) =>
            LanguageNames[Mathf.Clamp(language, 0, LanguageNames.Length - 1)];

        /// <summary>The speed display's two strings: 0 is mph, anything else km/h (0x47b9e..0x47bb8).</summary>
        public static string SpeedLabel(int value) => value == 0 ? SpeedMiles : SpeedKilometres;

        /// <summary>The difficulty level's fallback name: 0 Easy, 1 Normal, 2 Hard.</summary>
        public static string LevelName(int difficulty) =>
            LevelNames[Mathf.Clamp(difficulty, 0, LevelNames.Length - 1)];

        /// <summary>The sound level's fallback name: 0 Off, 1 Quiet, 2 Normal (ENG0..ENG2).</summary>
        public static string SoundLevelName(int level) =>
            SoundLevelNames[Mathf.Clamp(level, 0, SoundLevelNames.Length - 1)];

        /// <summary>The Resolution value's English string: 0 High, 1 Medium, 2 Low.</summary>
        public static string ResolutionName(int resolution) =>
            ResolutionNames[Mathf.Clamp(resolution, 0, ResolutionNames.Length - 1)];

        /// <summary>The Resolution value in one of the three languages (0 English, 1 French, 2 German).</summary>
        public static string ResolutionName(int resolution, int language) =>
            ResolutionNamesByLanguage[Mathf.Clamp(language, 0, ResolutionNamesByLanguage.Length - 1)]
                                     [Mathf.Clamp(resolution, 0, ResolutionNames.Length - 1)];

        /// <summary>The Resolution label in one of the three languages.</summary>
        public static string ResolutionLabelFor(int language) =>
            ResolutionLabels[Mathf.Clamp(language, 0, ResolutionLabels.Length - 1)];

        /// <summary>The Reflections label in one of the three languages.</summary>
        public static string ReflectionsLabelFor(int language) =>
            ReflectionLabels[Mathf.Clamp(language, 0, ReflectionLabels.Length - 1)];

        /// <summary>The Reflections value (Off/On) in one of the three languages.</summary>
        public static string ReflectionName(bool on, int language) =>
            ReflectionNamesByLanguage[Mathf.Clamp(language, 0, ReflectionNamesByLanguage.Length - 1)]
                                     [on ? 1 : 0];

        /// <summary>The Aspect Ratio value's English string: 0 Wide, 1 4:3.</summary>
        public static string AspectName(int aspectRatio) =>
            AspectNames[Mathf.Clamp(aspectRatio, 0, AspectNames.Length - 1)];

        /// <summary>The Aspect Ratio value in one of the three languages.</summary>
        public static string AspectName(int aspectRatio, int language) =>
            AspectNamesByLanguage[Mathf.Clamp(language, 0, AspectNamesByLanguage.Length - 1)]
                                 [Mathf.Clamp(aspectRatio, 0, AspectNames.Length - 1)];

        /// <summary>The Aspect Ratio label in one of the three languages.</summary>
        public static string AspectLabelFor(int language) =>
            AspectLabels[Mathf.Clamp(language, 0, AspectLabels.Length - 1)];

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

            ControlsDialog = OptionalSprite("controls.spr");
            ControlsBlock = OptionalSprite("conblock.spr");
            JoyCal = OptionalTextureSprite("joycal.spr", out _joyCalTexture);
            JoyCalD = OptionalTextureSprite("joycald.spr", out _joyCalDTexture);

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
        /// The slice of JOYCAL (hovered) or JOYCALD (normal) the dialog button's interior shows.
        /// FUN_000491ae blits the full 233x100 picture at (0,0) under an interior clip, so the
        /// button displays the picture's own pixels at the dialog-local rectangle (left+1, top+1)-
        /// (right-1, bottom-1).
        /// </summary>
        public Sprite DialogButtonBody(bool hovered, int[] localRect, string name)
        {
            Texture2D texture = hovered ? _joyCalTexture : _joyCalDTexture;
            if (texture == null || localRect == null || localRect.Length < 4) return null;

            int left = localRect[0], top = localRect[1], right = localRect[2], bottom = localRect[3];
            int width = right - left - 1;
            int height = bottom - top - 1;
            if (width <= 0 || height <= 0) return null;

            var pixels = new Rect(left + 1, texture.height - bottom, width, height);
            var sprite = Sprite.Create(texture, pixels, new Vector2(0f, 1f), 100f, 0,
                                       SpriteMeshType.FullRect);
            sprite.name = name;
            Own(sprite);
            return sprite;
        }

        /// <summary>
        /// One of the screen's string tables for the current language: <paramref name="stem"/> is
        /// "config" for CONFIG.ST&lt;n&gt;, "general" for GENERAL.ST&lt;n&gt;, "detail" for
        /// DETAIL.ST&lt;n&gt;, "diff" for DIFF.ST&lt;n&gt; or "sound" for SOUND.ST&lt;n&gt;.  Null
        /// (with the warning logged by the reader) when the archive has no such entry.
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

        Sprite OptionalSprite(string id)
        {
            return OptionalTextureSprite(id, out _);
        }

        Sprite OptionalTextureSprite(string id, out Texture2D texture)
        {
            texture = null;
            if (!TryPicture(id, out SpriteFile picture, out _)) return null;
            texture = Own(SpriteTexture.Build(picture, picture.Palette ?? Palette, id));
            return texture == null ? null : Own(SpriteTexture.ToSprite(texture, id));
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
            _joyCalTexture = null;
            _joyCalDTexture = null;
            Backdrop = null;
            Block = null;
            ControlsDialog = null;
            ControlsBlock = null;
            JoyCal = null;
            JoyCalD = null;
            Palette = null;
            Built = false;
        }
    }
}
