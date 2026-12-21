// The vehicle selection screen's pictures, composed the way FUN_000458c8 composes them.
//
// The screen is a showroom, not a grid of buttons: CH_TEAM.SPR is the whole 320x200 background, and
// the ten crafts are small sprites drawn *over* their own place in it.  Every number below is a
// literal from the code (docs/formats/vehicle-select.md keeps the addresses):
//
//   CH_TEAM.SPR       background, own palette                           0x459b4
//   CH_TEAMZ.ZON      the hover map, one zone per screen row section    0x4596b
//   CAR<n>_FR1..4.SPR the four animation frames of craft n+1            0x45926 (name at 0x46A4E)
//   CH_TEAM.ST0       TITL / PLY1 / PLY2 / OPT1..OPT3                   0x46FE4 (with TEAMFONT.FNT)
//   TEAMFONT.FNT      the title and every label on the screen           0x4700e
//   DRIVER<n>.SPR     the panel's portrait, at (27,10)                  0x45d61
//   DRIVER<n>A/B/C.SPR  Accept / Cancel / View, lit                     0x45dad (name at 0x46A67)
//
// The craft's rectangle, its default position included, is read out of every FR1 header by FUN_0005b87f
// (0x45949), which is why the frames are drawn with the blitter's "use the sprite's own position" code
// (CX = 0x7FFF at 0x45b30) and why frame 0 means "erase back to the background" - the background
// picture already shows the craft.
//
// The three labels are stamped twice, exactly as the original does: into the lit button pictures at
// (0, 1) in ink 0xFF (0x45df8) and into the portrait inside the button slots at y + 1 (0x45e40).  The
// title is the string table's TITL, centred across the full width in ink 0x90 at y = 10 (0x47095-0x470d0).
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>One craft of the showroom: its rectangle and its four animation frames.</summary>
    public struct VehicleCraftArt
    {
        /// <summary>The zone the hover map returns for this craft, 1..10.</summary>
        public int Zone;

        /// <summary>The FR1 header's rectangle, which every frame of this craft shares.</summary>
        public int X, Y, Width, Height;

        /// <summary>FR1..FR4.  Index 0 is the state the background picture already shows.</summary>
        public Sprite[] Frames;

        public bool IsValid => Frames != null && Frames.Length == 4 && Width > 0 && Height > 0;
    }

    /// <summary>The panel a selected craft opens: the portrait and the three button pictures.</summary>
    public sealed class VehiclePanelArt
    {
        public int Zone;
        public Sprite Portrait;
        public int X, Y, Width, Height;

        /// <summary>OPT1..OPT3 - Accept / Cancel / View - the labels of the panel's three slots.</summary>
        public string[] Labels;

        /// <summary>Their ink: index 0xFF through the portrait's DAC (the variant blit's AX = 0xFF).</summary>
        public Color32 LabelInk;

        /// <summary>The three lit pictures, in the hit list's order: Accept, Cancel, View.</summary>
        public Sprite[] Buttons;

        /// <summary>
        /// The panel as the original composes it: index 0 has no button lit, 1..3 have that button's
        /// picture blitted in at its own place.  0x46032 draws the picture over the finished panel, so
        /// one picture per guess is exactly the frame the screen shows.
        /// </summary>
        public Sprite[] Panels;

        /// <summary>
        /// The lit pictures' own places - FUN_00032748 is called with CX = 0x7FFF (0x4605a), the
        /// blitter's "use the sprite's own header" case: 50x10 at (235,148), (235,160), (235,172).
        /// They are not the slot rectangles: those are panel-relative and 10 high, the pictures are
        /// screen-placed and 1 pixel taller.
        /// </summary>
        public int[] ButtonX;
        public int[] ButtonY;
    }

    public sealed class VehicleArt
    {
        public const int ScreenWidth = 320;
        public const int ScreenHeight = 200;
        public const int CraftCount = 10;
        public const int ButtonCount = 3;

        /// <summary>CH_TEAM.SPR's own palette names the screen's colours (0x45a1a).</summary>
        public const string BackgroundId = "ch_team.spr";
        public const string ZoneMapId = "ch_teamz.zon";
        public const string TableStem = "ch_team";
        public const string StringTableId = TableStem + ".st0";

        /// <summary>
        /// The title's font: FUN_0004706e selects TEAMFONT.FNT before drawing TITL (0x47089), and its
        /// characters are all upper case because that font covers only 32..90.
        /// </summary>
        public const string TitleFontId = "teamfont.fnt";

        /// <summary>
        /// The labels' font: FUN_0005b9a4 stamps with whatever font is current and never selects one, so
        /// the panel's Accept / Cancel / View use SMALL.FNT - the font FUN_0004706e leaves selected at
        /// 0x470db (the handle at [0x54382], loaded once at start-up, 0x55751).  It has lower case;
        /// TEAMFONT does not, and the strings in CH_TEAM.ST0 are "Accept", "Cancel", "View".
        /// </summary>
        public const string LabelFontId = "small.fnt";

        public const string TitleTag = "TITL";
        public const string PlayerOneTag = "PLY1";
        public const string PlayerTwoTag = "PLY2";

        /// <summary>OPT1 / OPT2 / OPT3 = Accept / Cancel / View, in that order (0x4699e).</summary>
        public static readonly string[] ButtonTags = { "OPT1", "OPT2", "OPT3" };

        /// <summary>The title's pen row and ink (0x470b6: EDX = 0x0A, 0x470ab: AX = 0x90).</summary>
        public const int TitleY = 10;
        public const byte TitleInk = 0x90;

        /// <summary>The button labels' ink (0x45df8: AX = 0xFF).</summary>
        public const byte LabelInk = 0xFF;

        /// <summary>The panel's own origin: DRIVER&lt;n&gt;.SPR's header, and the hit test's offset.</summary>
        public const int PanelX = 27;
        public const int PanelY = 10;

        /// <summary>
        /// The three button rectangles, panel-relative, as the hit list at 0x4699c holds them
        /// (records 0..2; record 3 is the selected craft's own area, filled in at 0x45ef4 from
        /// <see cref="PanelCraftRects"/> and answered "Accept").
        /// </summary>
        public static readonly RectInt[] PanelSlots =
        {
            new RectInt(208, 138, 50, 10),
            new RectInt(208, 150, 50, 10),
            new RectInt(208, 162, 50, 10),
        };

        /// <summary>
        /// The ten 8-byte craft rectangles at 0x469BE, screen coordinates, both edges inclusive
        /// (FUN_0005b84e rejects a point below x1 or above x2, and the same for y).  0x45ef4 copies
        /// the selected craft's pair into the hit list's last record moved by -(0x1b, 0x0a) - the
        /// panel's own origin, which 0x4603c also subtracts from the pointer.  The record names the
        /// craft's silhouette: the handler answers it Accept, no lit button picture is drawn for it
        /// (0x4604d skips the blit) and the mouse button there plays the craft's own sample
        /// (0x460b3) instead.
        /// </summary>
        public static readonly RectInt[] PanelCraftRects =
        {
            new RectInt(96, 34, 45, 51),
            new RectInt(173, 41, 46, 44),
            new RectInt(89, 25, 43, 48),
            new RectInt(85, 45, 48, 41),
            new RectInt(112, 49, 35, 37),
            new RectInt(106, 28, 47, 54),
            new RectInt(98, 29, 50, 52),
            new RectInt(109, 29, 35, 33),
            new RectInt(136, 42, 40, 35),
            new RectInt(141, 34, 48, 43),
        };

        /// <summary>The archive id of craft <paramref name="zone"/>'s frame: CAR&lt;zone-1&gt;_FR&lt;f&gt;.SPR.</summary>
        public static string FrameId(int zone, int frame) => "car" + (zone - 1) + "_fr" + frame + ".spr";

        /// <summary>DRIVER&lt;zone-1&gt;.SPR - the portrait.</summary>
        public static string PortraitId(int zone) => "driver" + (zone - 1) + ".spr";

        /// <summary>DRIVER&lt;zone-1&gt;A/B/C.SPR - the lit Accept / Cancel / View pictures.</summary>
        public static string ButtonId(int zone, int index) =>
            "driver" + (zone - 1) + (char)('a' + index) + ".spr";

        /// <summary>
        /// CAR&lt;zone-1&gt;P1.SPR - the craft the showroom was entered with ([0x457F4], 0x45991).
        /// Player 2's screen is entered with player 1's vehicle (0x55B11), so it draws that craft's
        /// marker and refuses to hover it.
        /// </summary>
        public static string ReservedId(int zone) => "car" + (zone - 1) + "p1.spr";

        /// <summary>
        /// The reserved craft's place: the ten-entry pair table at 0x47128, indexed by [0x457F4] - 1
        /// (0x470E7..0x47108).  The table is measurable in the image (first pair 109,116).
        /// </summary>
        public static readonly int[] ReservedX = { 109, 13, 206, 250, 200, 93, 2, 167, 123, 74 };
        public static readonly int[] ReservedY = { 116, 107, 115, 76, 45, 77, 66, 73, 43, 50 };

        public static void ReservedPosition(int zone, out int x, out int y)
        {
            int index = Mathf.Clamp(zone - 1, 0, CraftCount - 1);
            x = ReservedX[index];
            y = ReservedY[index];
        }

        /// <summary>
        /// CAR&lt;zone-1&gt;P1.SPR composed through the showroom's own palette, the sprite 0x45991
        /// loads when [0x457F4] is not zero.
        /// </summary>
        public bool TryBuildReserved(int zone, out Sprite sprite, out ContentProblem problem)
        {
            sprite = null;
            if (!Built || Palette == null)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle art is not built");
                return false;
            }

            string id = ReservedId(zone);
            if (!Read(id, out byte[] bytes, out problem)) return false;
            var parsed = SpriteFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            sprite = Own(SpriteTexture.ToSprite(SpriteTexture.Build(parsed.Value, Palette, id), id));
            problem = null;
            return true;
        }

        readonly List<Object> _owned = new List<Object>();

        public Sprite Background { get; private set; }
        public PaletteFile Palette { get; private set; }
        public ZoneMap Zones { get; private set; }
        public VehicleCraftArt[] Crafts { get; private set; }

        /// <summary>TEAMFONT.FNT, the title's font.</summary>
        public FontFile TitleFont { get; private set; }

        /// <summary>SMALL.FNT, the labels' font.</summary>
        public FontFile LabelFont { get; private set; }

        public StringTableFile Strings { get; private set; }

        /// <summary>The language <see cref="Strings"/> was read in.</summary>
        public int Language { get; private set; }

        /// <summary>Every craft loaded and the map decoded.</summary>
        public bool Built { get; private set; }

        public bool TryBuild(out ContentProblem problem) => TryBuild(Localisation.Language, out problem);

        public bool TryBuild(int language, out ContentProblem problem)
        {
            Built = false;
            Language = Localisation.Clamp(language);

            if (!Read(BackgroundId, out byte[] backgroundBytes, out problem)) return false;
            var background = SpriteFile.Parse(backgroundBytes, BackgroundId);
            if (!background.Ok)
            {
                problem = background.Problem;
                return false;
            }

            if (!Read(ZoneMapId, out byte[] zoneBytes, out problem)) return false;
            var zones = ZoneMap.Parse(zoneBytes, ZoneMapId);
            if (!zones.Ok)
            {
                problem = zones.Problem;
                return false;
            }

            if (!Localisation.TryReadTable(TableStem, Language, out var strings, out problem)) return false;

            if (!Read(TitleFontId, out byte[] fontBytes, out problem)) return false;
            var font = FontFile.Parse(fontBytes, TitleFontId);
            if (!font.Ok)
            {
                problem = font.Problem;
                return false;
            }

            if (!Read(LabelFontId, out byte[] labelBytes, out problem)) return false;
            var labelFont = FontFile.Parse(labelBytes, LabelFontId);
            if (!labelFont.Ok)
            {
                problem = labelFont.Problem;
                return false;
            }

            Palette = background.Value.Palette;
            if (Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the showroom picture carries no palette of its own", BackgroundId);
                return false;
            }

            Background = Own(SpriteTexture.ToSprite(
                SpriteTexture.Build(background.Value, Palette, BackgroundId), BackgroundId));
            Zones = zones.Value;
            Strings = strings;
            TitleFont = font.Value;
            LabelFont = labelFont.Value;

            Crafts = new VehicleCraftArt[CraftCount];
            for (int zone = 1; zone <= CraftCount; zone++)
            {
                if (!TryBuildCraft(zone, out Crafts[zone - 1], out problem)) return false;
            }

            Built = true;
            problem = null;
            return true;
        }

        /// <summary>Re-reads CH_TEAM.ST&lt;language&gt; after the configuration language changed.</summary>
        public bool ReloadStrings(int language, out ContentProblem problem)
        {
            problem = null;
            if (!Built)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle art is not built");
                return false;
            }

            if (!Localisation.TryReadTable(TableStem, language, out var strings, out problem)) return false;
            Strings = strings;
            Language = Localisation.Clamp(language);
            return true;
        }

        bool TryBuildCraft(int zone, out VehicleCraftArt craft, out ContentProblem problem)
        {
            craft = default;

            var frames = new Sprite[4];
            for (int frame = 1; frame <= 4; frame++)
            {
                string id = FrameId(zone, frame);
                if (!Read(id, out byte[] bytes, out problem)) return false;

                var parsed = SpriteFile.Parse(bytes, id);
                if (!parsed.Ok)
                {
                    problem = parsed.Problem;
                    return false;
                }

                frames[frame - 1] = Own(SpriteTexture.ToSprite(
                    SpriteTexture.Build(parsed.Value, Palette, id), id));
            }

            // every frame of a craft shares the rectangle its FR1 header carries
            var first = ReadSprite(FrameId(zone, 1));
            craft = new VehicleCraftArt
            {
                Zone = zone,
                X = first.DefaultX,
                Y = first.DefaultY,
                Width = first.Width,
                Height = first.Height,
                Frames = frames,
            };
            problem = null;
            return true;
        }

        /// <summary>The title's ink: index <see cref="TitleInk"/> through the showroom's palette (0x470ab).</summary>
        public Color32 TitleColour()
        {
            byte[] rgb = MenuArt.PaletteToRgb(Palette);
            int at = TitleInk * 3;
            return new Color32(rgb[at], rgb[at + 1], rgb[at + 2], 255);
        }

        /// <summary>
        /// The panel's label ink: index <see cref="LabelInk"/>, the DAC's tail white, over the grey ramp
        /// and the portrait's own block (0x45df8's AX = 0xFF).
        /// </summary>
        public static Color32 LabelColour(PaletteFile portrait)
        {
            byte[] rgb = MenuArt.PaletteOverRamp(portrait);
            int at = LabelInk * 3;
            return new Color32(rgb[at], rgb[at + 1], rgb[at + 2], 255);
        }

        /// <summary>
        /// The title's text: the string table's TITL (or PLY1 / PLY2 when the showroom is alternating, see
        /// VehicleScreen), drawn across the whole 320-pixel width at y = 10 in ink 0x90 with TEAMFONT.
        /// The line itself is a TMP label the screen owns (<see cref="ScreenText"/>).
        /// </summary>
        public string TextOf(string tag, out ContentProblem problem)
        {
            if (!Built)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle art is not built");
                return null;
            }

            string text = Strings.Get(tag);
            if (string.IsNullOrEmpty(text))
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the string table has no tag \"" + tag + "\"", StringTableId);
                return null;
            }

            problem = null;
            return text;
        }

        /// <summary>
        /// The panel for <paramref name="zone"/>: DRIVER&lt;n&gt;.SPR, its three slot labels
        /// (<see cref="VehiclePanelArt.Labels"/>, drawn by the screen), and the three lit button
        /// pictures - composed into one frame per lit button.
        /// </summary>
        public bool TryBuildPanel(int zone, out VehiclePanelArt panel, out ContentProblem problem)
        {
            panel = null;
            if (!Built)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle art is not built");
                return false;
            }
            if (zone < 1 || zone > CraftCount)
            {
                problem = new ContentProblem(ContentError.ValueOutOfRange,
                    "zone " + zone + " is outside the " + CraftCount + " crafts", ZoneMapId);
                return false;
            }

            string portraitId = PortraitId(zone);
            if (!Read(portraitId, out byte[] portraitBytes, out problem)) return false;

            var portrait = SpriteFile.Parse(portraitBytes, portraitId);
            if (!portrait.Ok)
            {
                problem = portrait.Problem;
                return false;
            }

            // the panel's DAC is the portrait's own block over the 64-step grey ramp (measured in guest
            // RAM at 0x2B2B4 with the panel up: 0..63 = 0,0,0 .. 63,63,63, 64..248 = DRIVER<n>.SPR's
            // block, 249..255 = the system tail) - so the portrait, the button frames and the ink all
            // resolve through that one image
            byte[] screenRgb = MenuArt.PaletteOverRamp(portrait.Value.Palette);
            byte[] portraitRgb = screenRgb;

            var result = new VehiclePanelArt
            {
                Zone = zone,
                X = portrait.Value.DefaultX,
                Y = portrait.Value.DefaultY,
                Width = portrait.Value.Width,
                Height = portrait.Value.Height,
                Labels = new string[ButtonCount],
                LabelInk = LabelColour(portrait.Value.Palette),
                Buttons = new Sprite[ButtonCount],
                ButtonX = new int[ButtonCount],
                ButtonY = new int[ButtonCount],
                Panels = new Sprite[ButtonCount + 1],
            };

            var pixels = ToPixels(portrait.Value, portraitRgb);
            for (int i = 0; i < ButtonCount; i++) result.Labels[i] = Strings.Get(ButtonTags[i]) ?? string.Empty;

            result.Portrait = Own(SpriteTexture.ToSprite(
                BuildTexture(pixels, result.Width, result.Height, portraitId), portraitId));

            for (int i = 0; i < ButtonCount; i++)
            {
                string id = ButtonId(zone, i);
                if (!Read(id, out byte[] bytes, out problem)) return false;

                var button = SpriteFile.Parse(bytes, id);
                if (!button.Ok)
                {
                    problem = button.Problem;
                    return false;
                }

                byte[] rgb = screenRgb;

                var buttonPixels = ToPixels(button.Value, rgb);
                result.Buttons[i] = Own(SpriteTexture.ToSprite(
                    BuildTexture(buttonPixels, button.Value.Width, button.Value.Height, id), id));

                // 0x4605a blits it with CX = 0x7FFF: the picture's own header decides where it lands
                result.ButtonX[i] = button.Value.DefaultX;
                result.ButtonY[i] = button.Value.DefaultY;
            }

            // the frame the screen shows: the portrait with the picture under the pointer blitted over
            // it in the panel's own coordinates (0x46052 draws it after the panel, every frame)
            result.Panels[0] = result.Portrait;
            for (int i = 0; i < ButtonCount; i++)
            {
                var composed = (Color32[])pixels.Clone();
                Blit(composed, result.Width, result.Height,
                     result.Buttons[i].texture.GetPixels32(), result.Buttons[i].texture.width,
                     result.Buttons[i].texture.height,
                     result.ButtonX[i] - PanelX, result.ButtonY[i] - PanelY);

                result.Panels[i + 1] = Own(SpriteTexture.ToSprite(
                    BuildTexture(composed, result.Width, result.Height, portraitId + " + " + ButtonTags[i]),
                    ButtonTags[i]));
            }

            panel = result;
            problem = null;
            return true;
        }

        /// <summary>
        /// The View panel for <paramref name="zone"/> (FUN_00046a94): <c>viewcar&lt;n&gt;.spr</c> - the
        /// panel's picture, the driver's name already printed in it - and the description stamped under
        /// it in VIEWDESC.FNT, laid out by the front end's own three rules (see <see cref="VehicleView"/>).
        /// </summary>
        public bool TryBuildView(int zone, out VehicleViewArt view, out ContentProblem problem) =>
            TryBuildView(zone, Localisation.Language, out view, out problem);

        public bool TryBuildView(int zone, int language, out VehicleViewArt view, out ContentProblem problem)
        {
            view = null;
            if (!Built)
            {
                problem = new ContentProblem(ContentError.NotFound, "the vehicle art is not built");
                return false;
            }
            if (zone < 1 || zone > CraftCount)
            {
                problem = new ContentProblem(ContentError.ValueOutOfRange,
                    "zone " + zone + " is outside the " + CraftCount + " crafts", ZoneMapId);
                return false;
            }

            string pictureId = VehicleView.PictureId(zone);
            if (!Read(pictureId, out byte[] pictureBytes, out problem)) return false;

            var picture = SpriteFile.Parse(pictureBytes, pictureId);
            if (!picture.Ok)
            {
                problem = picture.Problem;
                return false;
            }
            if (picture.Value.Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the view picture carries no palette of its own", pictureId);
                return false;
            }

            // the DAC with the view up (measured at 0x2b2b4): entries 0..63 are the grey ramp, 64..248
            // this picture's own 185 entries, 249..255 the system tail.  The description's ink indices are
            // 3..43, i.e. the ramp - which is the same image the ship's material ramps resolve through.
            byte[] screenRgb = MenuArt.PaletteOverRamp(picture.Value.Palette);

            if (!Read(VehicleView.FontId, out byte[] fontBytes, out problem)) return false;
            var font = FontFile.Parse(fontBytes, VehicleView.FontId);
            if (!font.Ok)
            {
                problem = font.Problem;
                return false;
            }

            if (!Localisation.TryReadTable(VehicleView.TableStem, language, out var strings, out problem))
                return false;

            string tag = VehicleView.DescriptionTag(zone);
            string description = strings.Get(tag);
            if (string.IsNullOrEmpty(description))
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    "the view screen's table has no tag \"" + tag + "\"",
                    Localisation.TableId(VehicleView.TableStem, language));
                return false;
            }

            string[] lines = VehicleView.Layout(font.Value, description, out int[] lefts, out int[] tops);

            view = new VehicleViewArt
            {
                Zone = zone,
                Picture = Own(SpriteTexture.ToSprite(
                    BuildTexture(ToPixels(picture.Value, screenRgb), picture.Value.Width, picture.Value.Height,
                                 pictureId), pictureId)),
                X = picture.Value.DefaultX,
                Y = picture.Value.DefaultY,
                Width = picture.Value.Width,
                Height = picture.Value.Height,
                Lines = lines,
                LineX = lefts,
                LineY = tops,
                LineHeight = Mathf.Max(font.Value.Height, 1),
                Model = VehicleView.Model(zone),
            };

            // the model's material ramps resolve through the same DAC
            ViewPalette = picture.Value.Palette;
            problem = null;
            return true;
        }

        /// <summary>
        /// The palette the last <see cref="TryBuildView"/> measured, for the 3D model's materials
        /// (<see cref="ShipAssemblyHydrator.PaletteOverride"/>).
        /// </summary>
        public PaletteFile ViewPalette { get; private set; }

        /// <summary>Every texture and sprite this object made, so a screen can release them.</summary>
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

            Background = null;
            Zones = null;
            Crafts = null;
            Strings = null;
            Built = false;
        }

        /// <summary>Edit-mode tests build the same art, where Destroy is not allowed.</summary>
        static void Discard(Object value)
        {
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }

        SpriteFile ReadSprite(string id)
        {
            Read(id, out byte[] bytes, out _);
            return SpriteFile.Parse(bytes, id).Value;
        }

        T Own<T>(T value) where T : Object
        {
            if (value != null) _owned.Add(value);
            return value;
        }

        static Color32[] ToPixels(SpriteFile sprite, byte[] rgb)
        {
            var pixels = new Color32[sprite.Width * sprite.Height];
            for (int y = 0; y < sprite.Height; y++)
            {
                int sourceRow = y * sprite.Width;
                int targetRow = (sprite.Height - 1 - y) * sprite.Width;
                for (int x = 0; x < sprite.Width; x++)
                {
                    int index = sprite.Indices[sourceRow + x];
                    int at = index * 3;
                    bool clear = sprite.TransparentIndex >= 0 && index == sprite.TransparentIndex;
                    pixels[targetRow + x] = new Color32(rgb[at], rgb[at + 1], rgb[at + 2],
                                                        clear ? (byte)0 : (byte)255);
                }
            }
            return pixels;
        }

        /// <summary>
        /// Copies one picture into another at a top-down pixel offset, treating colour 0 alpha as
        /// transparent - the blitter's own rule (FUN_000328e8 skips the transparent index).  Both
        /// buffers are in texture space (bottom-up rows), the offset is in the file's space.
        /// </summary>
        static void Blit(Color32[] destination, int width, int height,
                         Color32[] source, int sourceWidth, int sourceHeight, int dx, int dy)
        {
            for (int sy = 0; sy < sourceHeight; sy++)
            {
                int y = dy + sy;
                if (y < 0 || y >= height) continue;

                int sourceRow = (sourceHeight - 1 - sy) * sourceWidth;
                int targetRow = (height - 1 - y) * width;

                for (int sx = 0; sx < sourceWidth; sx++)
                {
                    int x = dx + sx;
                    if (x < 0 || x >= width) continue;

                    var pixel = source[sourceRow + sx];
                    if (pixel.a == 0) continue;
                    destination[targetRow + x] = pixel;
                }
            }
        }

        static Texture2D BuildTexture(Color32[] pixels, int width, int height, string name)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        static bool Read(string id, out byte[] bytes, out ContentProblem problem) =>
            MenuArt.TryRead(id, out bytes, out problem);
    }
}
