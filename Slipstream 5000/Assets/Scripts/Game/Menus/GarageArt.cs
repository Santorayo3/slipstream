// The garage's 2D layers, loaded the way FUN_0004723c loads them (0x47247..0x472b6):
//
//   CNFFONT.FNT   0x47215   the menu labels' font
//   GARAGEA.SPR   0x471f0   the hangar - and the screen's palette, which it carries itself
//   GARAGEB.SPR   0x471fc   the overlay in front of it
//   CNFBLOCK.SPR  0x47208   the label block
//
// and the panels the sub-screens draw: GARBOX1 (the loadout panel, 162x107), GARBOX2 (the weapon
// grid, 289x112), GARBOX3 (the turbo grid, 287x109), GARBOX4 (the systems grid, 289x76).  Those four
// are *pictures with their cells and item art already in them* - the boxes, the 4x3 and 3x2 cells and
// the weapons'/turbos' pictures all come from the bitmap, and the game only stamps the names, the
// prices and the selection mark on top (measured: GARBOX2 matched a captured frame at 3.5 % differing
// pixels at (12,82), GARBOX3 at (13,83), GARBOX1 at (137,83)).
//
// The panel's text rows are the original's own constants, in panel-local coordinates and matched on
// the frame: Cash y 0x0E, the two pod labels y 0x1C, the three systems y 0x3B/0x42/0x49, Turbo y 0x58
// (FUN_0004C9B2's FUN_00029DF4 calls; the measured text sits at screen y 97/111/142/149/156/171 with
// the panel at 83).
using System.Collections.Generic;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    /// <summary>Which panel a grid is drawn in.</summary>
    public enum GarageGrid
    {
        Weapons,
        Turbos,
        Systems,
    }

    /// <summary>The garage's pictures and fonts, and the composers that stamp text into copies of them.</summary>
    public sealed class GarageArt
    {
        /// <summary>
        /// The hangar the screen opens with, per craft: `GARAGE&lt;n&gt;A.SPR` / `GARAGE&lt;n&gt;B.SPR`, where n is
        /// the accepted vehicle (0..9).  Only the craft in the picture changes between them - measured:
        /// each pair differs from the plain `GARAGEA`/`GARAGEB` by about 4000 of 64000 pixels, which is
        /// the suspended craft and its shadow, and vehicle 0's own pair shows a different craft hanging
        /// from the crane.
        /// </summary>
        public static string BackdropIdFor(int vehicle) => "garage" + vehicle + "a.spr";

        /// <inheritdoc cref="BackdropIdFor"/>
        public static string OverlayIdFor(int vehicle) => "garage" + vehicle + "b.spr";

        /// <summary>The pair with no craft number, used only when a vehicle's own pair is missing.</summary>
        public const string BackdropId = "garagea.spr";

        /// <inheritdoc cref="BackdropId"/>
        public const string OverlayId = "garageb.spr";

        public const string LabelFontId = "cnffont.fnt";

        /// <summary>
        /// The panel's and the grids' font: 6x6 cells whose text lands exactly where the original's
        /// does (measured in its own frame: `Cash: $750` spans x 199..236 at y 97..101 and
        /// `Turbo: Delphine Injection` x 171..264, both 3.8 pixels per character - which is this font,
        /// not MENUFONT.FNT, whose 11-pixel pitch would be nearly twice as wide).
        /// </summary>
        public const string PanelFontId = "garweap.fnt";
        /// <summary>The screen's own string table - the archive entry the loader at 0x4723c reads with the other
        /// four: REP3 "Ok", BUT1..BUT4 the menu rows, WEP0 "Load...", WEP1/WEP2 the pods, CANC "Cancel".
        /// The English table is garage.st0; .st1 and .st2 are the French and German ones.
        /// </summary>
        public const string StringsId = "garage.st0";

        /// <summary>
        /// CNFBLOCK.SPR: the 119x19 half-tone block the loader reads, a checkerboard whose first and last
        /// rows are empty (measured: 58/59 of 119 pixels on every row between them).  What the screen
        /// blits it for is still unread, so nothing uses it yet.
        /// </summary>
        public const string HoverPatternId = "cnfblock.spr";

        public const string PanelId = "garbox1.spr";
        public const string WeaponGridId = "garbox2.spr";
        public const string TurboGridId = "garbox3.spr";
        public const string SystemGridId = "garbox4.spr";

        /// <summary>Where the original puts each panel on the 320x200 frame (measured on its own frames).</summary>
        public const int PanelX = 137;        public const int PanelY = 83;
        public const int WeaponGridX = 12;
        public const int WeaponGridY = 82;
        public const int TurboGridX = 13;
        public const int TurboGridY = 83;
        public const int SystemGridX = 12;
        public const int SystemGridY = 82;

        /// <summary>
        /// The four rows the labels are stamped into: x 13..113, y 83/111/139/167, 23 tall (measured on
        /// the original's frames; the boxes themselves are already in GARAGEB, so only the text and the
        /// hover fill are composed here).
        /// </summary>
        public const int RowX = 13;
        public const int RowTop = 83;
        public const int RowStep = 28;
        public const int RowWidth = 101;
        public const int RowHeight = 23;
        public const int RowCount = 4;

        /// <summary>The band the composed labels cover.</summary>
        public const int LabelBandWidth = RowWidth;
        public const int LabelBandHeight = RowStep * (RowCount - 1) + RowHeight;

        /// <summary>The panel's row constants (panel-local, the text's top row).</summary>
        public const int CashRow = 0x0E;        public const int PodRow = 0x1C;
        public const int SystemRow = 0x3B;
        public const int SystemRowStep = 7;
        public const int TurboRow = 0x58;

        public Sprite Backdrop;
        public Sprite Overlay;
        public PaletteFile Palette;
        public FontFile LabelFont;
        public FontFile PanelFont;

        StringTableFile _strings;
        byte[] _hover;
        int _hoverWidth;
        int _hoverHeight;

        /// <summary>The half-tone block, once loaded.  Nothing draws it yet - see HoverPatternId.</summary>
        public bool HasHoverBlock => _hover != null;

        /// <summary>One of the screen's strings by its tag, or null when the table has no such tag.</summary>
        public string Label(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string text;
            return _strings != null && _strings.TryGet(tag, out text) ? text : null;
        }

        readonly List<Object> _owned = new List<Object>();
        readonly Dictionary<GarageGrid, Color32[]> _grids = new Dictionary<GarageGrid, Color32[]>();
        readonly Dictionary<GarageGrid, int> _gridWidths = new Dictionary<GarageGrid, int>();
        readonly Dictionary<GarageGrid, int> _gridHeights = new Dictionary<GarageGrid, int>();
        Color32[] _panel;
        int _panelWidth;
        int _panelHeight;
        byte[] _rgb;

        public bool Built { get; private set; }

        /// <summary>The craft the pictures were built for, or -1 before the first build.</summary>
        public int Vehicle { get; private set; } = -1;

        public int PanelWidth => _panelWidth;
        public int PanelHeight => _panelHeight;

        /// <summary>Loads the screen for one craft: 0..9, the value the showroom accepted.</summary>
        public bool TryBuild(int vehicle, out ContentProblem problem)
        {
            Built = false;
            Vehicle = vehicle;

            string backdropId = BackdropIdFor(vehicle);
            string overlayId = OverlayIdFor(vehicle);
            if (!MenuArt.TryRead(backdropId, out byte[] backdropBytes, out problem))
            {
                backdropId = BackdropId;
                if (!MenuArt.TryRead(backdropId, out backdropBytes, out problem)) return false;
            }

            var backdrop = SpriteFile.Parse(backdropBytes, backdropId);
            if (!backdrop.Ok)
            {
                problem = backdrop.Problem;
                return false;
            }

            Palette = backdrop.Value.Palette;
            if (Palette == null)
            {
                problem = new ContentProblem(ContentError.MissingEntry,
                    backdropId + " carries no embedded palette", backdropId);
                return false;
            }

            _rgb = MenuArt.PaletteToRgb(Palette);

            if (!TryFont(LabelFontId, out LabelFont, out problem)) return false;
            if (!TryFont(PanelFontId, out PanelFont, out problem)) return false;

            if (!MenuArt.TryRead(StringsId, out byte[] stringBytes, out problem)) return false;
            var strings = StringTableFile.Parse(stringBytes, StringsId);
            if (!strings.Ok)
            {
                problem = strings.Problem;
                return false;
            }

            _strings = strings.Value;

            if (!TryPicture(HoverPatternId, out var hover, out problem)) return false;
            _hover = hover.Indices;
            _hoverWidth = hover.Width;
            _hoverHeight = hover.Height;

            Backdrop = Own(SpriteTexture.ToSprite(ToTexture(backdrop.Value, null, 0), backdropId));
            if (Backdrop == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the hangar has no size", backdropId);
                return false;
            }

            if (!TryPicture(overlayId, out SpriteFile overlayPicture, out problem))
            {
                overlayId = OverlayId;
                if (!TryPicture(overlayId, out overlayPicture, out problem)) return false;
            }
            Overlay = Own(SpriteTexture.ToSprite(ToTexture(overlayPicture, null, 0), overlayId));
            if (Overlay == null)
            {
                problem = new ContentProblem(ContentError.BadHeader, "the overlay has no size", overlayId);
                return false;
            }

            if (!TryPicture(PanelId, out var panel, out problem)) return false;

            _panel = panel.Indices != null ? ToColours(panel) : null;
            _panelWidth = panel.Width;
            _panelHeight = panel.Height;

            foreach (var kind in new[] { GarageGrid.Weapons, GarageGrid.Turbos, GarageGrid.Systems })
            {
                string id = kind == GarageGrid.Weapons ? WeaponGridId
                          : kind == GarageGrid.Turbos ? TurboGridId : SystemGridId;
                if (!TryPicture(id, out var picture, out problem)) return false;
                _grids[kind] = ToColours(picture);
                _gridWidths[kind] = picture.Width;
                _gridHeights[kind] = picture.Height;
            }

            Built = true;
            problem = null;
            return true;
        }

        /// <summary>The grid's cell count as the original lays it out: 4x3 weapons, 3x2 turbos, 4x1 systems.</summary>
        public static void GridShape(GarageGrid kind, out int columns, out int rows)
        {
            switch (kind)
            {
                case GarageGrid.Turbos:
                    columns = 3;
                    rows = 2;
                    break;
                case GarageGrid.Systems:
                    // GARBOX4 is one row of four cells: the three upgrades and the cancel cell (measured
                    // on the picture itself - 289x76 with four boxes side by side).
                    columns = 4;
                    rows = 1;
                    break;
                default:
                    columns = 4;
                    rows = 3;
                    break;
            }
        }

        /// <summary>The panel's own position on the frame.</summary>
        public static void PanelOrigin(GarageGrid kind, out int x, out int y)
        {
            switch (kind)
            {
                case GarageGrid.Weapons:
                    x = WeaponGridX;
                    y = WeaponGridY;
                    break;
                case GarageGrid.Turbos:
                    x = TurboGridX;
                    y = TurboGridY;
                    break;
                default:
                    x = SystemGridX;
                    y = SystemGridY;
                    break;
            }
        }

        /// <summary>A cell's rectangle in panel-local coordinates: the panel's inner area split evenly.</summary>
        public void GridCell(GarageGrid kind, int index, out int x, out int y, out int width, out int height)
        {
            GridShape(kind, out int columns, out int rows);
            int panelWidth = _gridWidths.TryGetValue(kind, out int w) ? w : 289;
            int panelHeight = _gridHeights.TryGetValue(kind, out int h) ? h : 112;

            const int inset = 5;
            int innerWidth = panelWidth - 2 * inset;
            int innerHeight = panelHeight - 2 * inset;
            int column = index % columns;
            int row = index / columns;

            width = innerWidth / columns;
            height = innerHeight / rows;
            x = inset + column * width;
            y = inset + row * height;
        }

        /// <summary>
        /// The loadout panel with its seven lines stamped in: the cash, the two pods, the three systems
        /// and the turbo.  A line is centred in the box it belongs to, as FUN_0005b9a4 does.
        /// </summary>
        public Sprite ComposePanel(string cash, string leftPod, string rightPod,
                                   string charger, string targetter, string loader, string turbo)
        {
            if (_panel == null) return null;

            var colour = (Color32[])_panel.Clone();
            int width = _panelWidth;
            int height = _panelHeight;

            Stamp(colour, width, height, cash, CashRow, 4, width - 5);
            Stamp(colour, width, height, leftPod, PodRow, 8, width / 2 - 6);
            Stamp(colour, width, height, rightPod, PodRow, width / 2 + 4, width - 8);
            Stamp(colour, width, height, charger, SystemRow, 4, width - 5);
            Stamp(colour, width, height, targetter, SystemRow + SystemRowStep, 4, width - 5);
            Stamp(colour, width, height, loader, SystemRow + 2 * SystemRowStep, 4, width - 5);
            Stamp(colour, width, height, turbo, TurboRow, 4, width - 5);

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage panel"), PanelId));
        }

        /// <summary>
        /// A grid with every tile's name stamped and, when a tile is hovered, its price over that tile -
        /// green when the cash covers it, red when it does not (measured: `$550` green against
        /// `CASH: $750`, `$480` red once the run's cash had been spent).
        /// </summary>
        public Sprite ComposeGrid(GarageGrid kind, string[] labels, int hovered, int price, int cash)
        {
            if (!_grids.TryGetValue(kind, out Color32[] source)) return null;

            var colour = (Color32[])source.Clone();
            int width = _gridWidths[kind];
            int height = _gridHeights[kind];

            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i] == null) continue;
                GridCell(kind, i, out int x, out int y, out int cellWidth, out int cellHeight);
                BitmapText.StampPaletteAt(colour, width, height, PanelFont, _rgb, labels[i], y + 2, x + 2);
            }

            if (hovered >= 0 && hovered < labels.Length && price > 0)
            {
                GridCell(kind, hovered, out int x, out int y, out int cellWidth, out int cellHeight);
                Color32 ink = Garage.CanAfford(cash, price)
                    ? new Color32(0, 255, 0, 255)
                    : new Color32(255, 0, 0, 255);
                BitmapText.StampSolid(colour, width, height, PanelFont, ink, "$" + price,
                                      y + cellHeight - 12, x + 1, x + cellWidth - 2);
            }

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage grid"), PanelId));
        }

        /// <summary>
        /// The row labels, one per row of <paramref name="labels"/> (index 0 is the top row), stamped
        /// with CNFFONT into the palette GARAGEA carries.  A null label leaves its row empty - the pod
        /// chooser replaces the four buttons with a header and three rows.
        ///
        /// Each row is a filled box with a one-pixel outline, and the hovered row is filled bright with
        /// its label relaid in the dark - the appearance of the original's frames.  The fills, the
        /// outline and its colours are the port's own: the routine that draws the chrome (the four
        /// FUN_0002cdbe calls inside FUN_0005609f) is not decoded yet, so only the rows, the rectangles
        /// and the labels are read out of the original.
        /// </summary>
        public Sprite ComposeRows(string[] labels, int hovered)
        {
            int width = LabelBandWidth;
            int height = LabelBandHeight;
            var colour = new Color32[width * height];

            var restFill = new Color32(34, 44, 62, 255);
            var restEdge = new Color32(150, 162, 184, 255);
            var pickFill = new Color32(214, 224, 240, 255);
            var pickEdge = new Color32(24, 28, 38, 255);
            int penOffset = Mathf.Max(2, (RowHeight - LabelFont.Height) / 2);

            for (int i = 0; i < labels.Length && i < RowCount; i++)
            {
                if (string.IsNullOrEmpty(labels[i])) continue;

                int top = RowStep * i;
                bool hot = hovered == i + 1;

                Fill(colour, width, height, top, RowHeight, hot ? pickFill : restFill);
                Outline(colour, width, height, top, RowHeight, hot ? pickEdge : restEdge);

                if (hot)
                    BitmapText.StampSolid(colour, width, height, LabelFont, new Color32(8, 8, 16, 255),
                                          labels[i], top + penOffset, 0, width - 1);
                else
                    BitmapText.StampPalette(colour, width, height, LabelFont, _rgb, labels[i],
                                            top + penOffset, 0, width - 1);
            }

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage rows"),
                                              StringsId + ".rows"));
        }

        static void Fill(Color32[] colour, int width, int height, int top, int rowHeight, Color32 ink)
        {
            for (int y = 0; y < rowHeight; y++)
            {
                int row = top + y;
                if (row < 0 || row >= height) continue;
                int at = (height - 1 - row) * width;
                for (int x = 0; x < width; x++) colour[at + x] = ink;
            }
        }

        static void Outline(Color32[] colour, int width, int height, int top, int rowHeight, Color32 ink)
        {
            for (int x = 0; x < width; x++)
            {
                if (top >= 0 && top < height) colour[(height - 1 - top) * width + x] = ink;
                int bottom = top + rowHeight - 1;
                if (bottom >= 0 && bottom < height) colour[(height - 1 - bottom) * width + x] = ink;
            }

            for (int y = 0; y < rowHeight; y++)
            {
                int row = top + y;
                if (row < 0 || row >= height) continue;
                int at = (height - 1 - row) * width;
                colour[at] = ink;
                colour[at + width - 1] = ink;
            }
        }

        void Stamp(Color32[] colour, int width, int height, string text, int top, int left, int right)
        {
            if (string.IsNullOrEmpty(text)) return;
            BitmapText.StampPalette(colour, width, height, PanelFont, _rgb, text, top, left, right);
        }

        bool TryPicture(string id, out SpriteFile picture, out ContentProblem problem)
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

        static bool TryFont(string id, out FontFile font, out ContentProblem problem)
        {
            font = null;
            if (!MenuArt.TryRead(id, out byte[] bytes, out problem)) return false;
            var parsed = FontFile.Parse(bytes, id);
            if (!parsed.Ok)
            {
                problem = parsed.Problem;
                return false;
            }

            font = parsed.Value;
            return true;
        }

        Color32[] ToColours(SpriteFile sprite)
        {
            int width = sprite.Width;
            int height = sprite.Height;
            var colour = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int sourceRow = y * width;
                int targetRow = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    byte index = sprite.Indices[sourceRow + x];
                    int at = index * 3;
                    bool clear = sprite.TransparentIndex >= 0 && index == sprite.TransparentIndex;
                    colour[targetRow + x] = new Color32(_rgb[at], _rgb[at + 1], _rgb[at + 2],
                                                        clear ? (byte)0 : (byte)255);
                }
            }

            return colour;
        }

        Texture2D ToTexture(SpriteFile sprite, string unused, int pad) =>
            ToTexture(ToColours(sprite), sprite.Width, sprite.Height, sprite.Width + "x" + sprite.Height);

        Texture2D ToTexture(Color32[] colour, int width, int height, string name)
        {
            if (width <= 0 || height <= 0) return null;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.SetPixels32(colour);
            texture.Apply(false, false);
            return texture;
        }

        T Own<T>(T value) where T : Object
        {
            if (value != null) _owned.Add(value);
            return value;
        }

        /// <summary>Every texture this builder made, for the screen's teardown.</summary>
        public void Release()
        {
            foreach (var owned in _owned)
                if (owned != null)
                {
                    if (Application.isPlaying) Object.Destroy(owned);
                    else Object.DestroyImmediate(owned);
                }
            _owned.Clear();
            Built = false;
        }
    }
}
