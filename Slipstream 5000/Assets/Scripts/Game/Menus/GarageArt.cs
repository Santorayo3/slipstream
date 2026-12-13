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

        /// <summary>
        /// The prices' font: the grid loops select the handle at 0x4BA72 before the price draw, and that
        /// handle is loaded from the record at 0x4BA13 = RESULTS.FNT (12x11) - about twice the item names,
        /// which is what the reference frame shows.
        /// </summary>
        public const string PriceFontId = "results.fnt";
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

        /// <summary>Where the original puts each panel on the 320x200 frame, from the code's own blits.</summary>
        public const int PanelX = 137;

        public const int PanelY = 83;

        /// <summary>`MOV ECX,0xc; MOV EDX,0x52` before the weapons grid (0x4C4BE).</summary>
        public const int WeaponGridX = 12;

        public const int WeaponGridY = 0x52;

        /// <summary>`MOV ECX,0xd; MOV EDX,0x53` before the turbo grid (0x4C74C).</summary>
        public const int TurboGridX = 13;

        public const int TurboGridY = 0x53;

        /// <summary>`MOV ECX,0xc; MOV EDX,0x65` before the systems grid (0x4C1F3).</summary>
        public const int SystemGridX = 12;

        public const int SystemGridY = 0x65;

        /// <summary>
        /// The cells are data, not arithmetic: each grid's drawing loop walks a table of eight-byte
        /// entries, <c>left, top, right, bottom</c>, in screen coordinates.  Weapons 0x4BA8E (twelve:
        /// eleven weapons and cancel), turbos 0x4C920 (six), systems 0x4C400 three plus the exit cell at
        /// 0x4C418.
        /// </summary>
        public static readonly int[][] WeaponCells =
        {
            new[] { 24, 99, 84, 122 }, new[] { 92, 99, 152, 122 },
            new[] { 160, 99, 220, 122 }, new[] { 228, 99, 288, 122 },
            new[] { 24, 129, 84, 152 }, new[] { 92, 129, 152, 152 },
            new[] { 160, 129, 220, 152 }, new[] { 228, 129, 288, 152 },
            new[] { 24, 159, 84, 182 }, new[] { 92, 159, 152, 182 },
            new[] { 160, 159, 220, 182 }, new[] { 228, 159, 288, 182 },
        };

        public static readonly int[][] TurboCells =
        {
            new[] { 23, 101, 105, 138 }, new[] { 113, 101, 195, 138 }, new[] { 203, 101, 285, 138 },
            new[] { 23, 144, 105, 181 }, new[] { 113, 144, 195, 181 }, new[] { 203, 144, 285, 181 },
        };

        public static readonly int[][] SystemCells =
        {
            new[] { 24, 112, 84, 165 }, new[] { 92, 112, 152, 165 },
            new[] { 160, 112, 220, 165 }, new[] { 228, 112, 288, 165 },
        };

        /// <summary>The pen row inside a cell: the loops add 1 for weapons and 2 for turbos and systems.</summary>
        public static int NameOffset(GarageGrid kind) => kind == GarageGrid.Weapons ? 1 : 2;

        /// <summary>The price is drawn ten rows under the cell's top edge (0x4C5B4 and 0x4C86C).</summary>
        public const int PriceOffset = 10;

        /// <summary>The two pod boxes in the panel's picture, measured on GARBOX1 (dark cells at x 16..79 and 85..148).</summary>
        public const int LeftPodLeft = 16;

        public const int LeftPodRight = 79;

        public const int RightPodLeft = 85;

        public const int RightPodRight = 148;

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

        /// <summary>The price font: RESULTS.FNT, the handle at 0x4BA72 the price draws select (12x11).</summary>
        public FontFile PriceFont;
        public FontFile PanelFont;

        StringTableFile _strings;
        byte[] _hover;
        int _hoverWidth;
        int _hoverHeight;

        /// <summary>
        /// The window the button's interior is refilled from: the caller hands FUN_0005609F GARAGE?A for
        /// the hovered row and GARAGE?B for the others (0x4BD66..0x4BD70), and the routine blits it at
        /// (0,0) clipped to the button's inside - so the hovered row shows the picture without the
        /// overlay layer.  The screen keeps one RawImage over the hangar for exactly that.
        /// </summary>
        public Texture BackdropTexture => Backdrop != null ? Backdrop.texture : null;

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
            if (!TryFont(PriceFontId, out PriceFont, out problem)) return false;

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

        /// <summary>The grid's cell count: 4x3 weapons, 3x2 turbos, 4x1 systems.</summary>
        public static void GridShape(GarageGrid kind, out int columns, out int rows)
        {
            switch (kind)
            {
                case GarageGrid.Turbos:
                    columns = 3;
                    rows = 2;
                    break;
                case GarageGrid.Systems:
                    columns = 4;
                    rows = 1;
                    break;
                default:
                    columns = 4;
                    rows = 3;
                    break;
            }
        }

        /// <summary>The kind's own cell table (screen coordinates).</summary>
        public static int[][] Cells(GarageGrid kind) =>
            kind == GarageGrid.Turbos ? TurboCells
            : kind == GarageGrid.Systems ? SystemCells
            : WeaponCells;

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

        /// <summary>
        /// A cell's rectangle in panel-local coordinates: the table entry minus the picture's own origin,
        /// which is how the original's words (absolute) become the composed picture's own pixels.
        /// </summary>
        public void GridCell(GarageGrid kind, int index, out int x, out int y, out int width, out int height)
        {
            var cells = Cells(kind);
            if (index < 0 || index >= cells.Length)
            {
                x = y = width = height = 0;
                return;
            }

            PanelOrigin(kind, out int originX, out int originY);
            var cell = cells[index];
            x = cell[0] - originX;
            y = cell[1] - originY;
            width = cell[2] - cell[0] + 1;
            height = cell[3] - cell[1] + 1;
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
            Stamp(colour, width, height, leftPod, PodRow, LeftPodLeft, LeftPodRight);
            Stamp(colour, width, height, rightPod, PodRow, RightPodLeft, RightPodRight);
            Stamp(colour, width, height, charger, SystemRow, 4, width - 5);
            Stamp(colour, width, height, targetter, SystemRow + SystemRowStep, 4, width - 5);
            Stamp(colour, width, height, loader, SystemRow + 2 * SystemRowStep, 4, width - 5);
            Stamp(colour, width, height, turbo, TurboRow, 4, width - 5);

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage panel"), PanelId));
        }

        /// <summary>
        /// A grid with every tile's name stamped and, when a tile is hovered, its price over that tile.
        /// The names are centred in the cell's own box and the pen row is the cell's top edge plus the
        /// loop's own offset (1 for weapons, 2 for the others); the price sits ten rows lower, in the
        /// palette's green 0xFC when the cash covers it and its red 0xFD when it does not - the two
        /// indices the code puts in AX before the price draw.
        /// </summary>
        public Sprite ComposeGrid(GarageGrid kind, string[] labels, int hovered, int price, int cash)
        {
            if (!_grids.TryGetValue(kind, out Color32[] source)) return null;

            var colour = (Color32[])source.Clone();
            int width = _gridWidths[kind];
            int height = _gridHeights[kind];
            int nameOffset = NameOffset(kind);

            for (int i = 0; i < labels.Length; i++)
            {
                if (labels[i] == null) continue;
                GridCell(kind, i, out int x, out int y, out int cellWidth, out int cellHeight);
                BitmapText.StampPalette(colour, width, height, PanelFont, _rgb, labels[i],
                                        y + nameOffset, x, x + cellWidth - 1);
            }

            if (hovered >= 0 && hovered < labels.Length && price > 0)
            {
                GridCell(kind, hovered, out int x, out int y, out int cellWidth, out int cellHeight);
                Color32 ink = Garage.CanAfford(cash, price) ? PaletteColour(0xFC) : PaletteColour(0xFD);
                BitmapText.StampSolid(colour, width, height, PriceFont, ink, PriceText(price),
                                      y + PriceOffset, x, x + cellWidth - 1);
            }

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage grid"), PanelId));
        }

        /// <summary>The price as the template holds it: a dollar sign and the number.</summary>
        static string PriceText(int price) => "$" + price;

        Color32 PaletteColour(int index)
        {
            int at = index * 3;
            return new Color32(_rgb[at], _rgb[at + 1], _rgb[at + 2], 255);
        }

        /// <summary>
        /// The row labels, one per row of <paramref name="labels"/> (index 0 is the top row), stamped
        /// with CNFFONT into the palette GARAGEA carries.  A null label leaves its row empty - the pod
        /// chooser replaces the four buttons with a header and three rows.
        ///
        /// A button is four one-pixel lines and nothing else (FUN_0005609F, 0x560A1..0x560D8):
        /// <code>
        ///   top    (left,top)   -(right,top)    colour 0x25
        ///   left   (left,top)   -(left,bottom)  colour 0x2B
        ///   bottom (left,bottom)-(right,bottom) colour 0x0A
        ///   right  (right,top)  -(right,bottom) colour 0x0A
        /// </code>
        /// then the interior is filled by re-blitting the screen's own picture there - the caller hands
        /// the routine GARAGE?B for an ordinary row and GARAGE?A for the hovered one (0x4BD66..0x4BD70),
        /// which is why a button is transparent and why the hovered one loses the second layer.  Finally
        /// the label is drawn centred between left and right at row = top + 5 (0x56117).
        /// </summary>
        public Sprite ComposeRows(string[] labels, int hovered)
        {
            int width = LabelBandWidth;
            int height = LabelBandHeight;
            var colour = new Color32[width * height];

            var topEdge = PaletteColour(RowEdgeTop);
            var leftEdge = PaletteColour(RowEdgeLeft);
            var darkEdge = PaletteColour(RowEdgeBottomRight);

            for (int i = 0; i < labels.Length && i < RowCount; i++)
            {
                if (string.IsNullOrEmpty(labels[i])) continue;

                int top = RowStep * i;
                HLine(colour, width, height, top, topEdge);
                HLine(colour, width, height, top + RowHeight - 1, darkEdge);
                VLine(colour, width, height, top, 0, leftEdge);
                VLine(colour, width, height, top, width - 1, darkEdge);

                BitmapText.StampPalette(colour, width, height, LabelFont, _rgb, labels[i],
                                        top + LabelOffset, 0, width - 1);
            }

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage rows"),
                                              StringsId + ".rows"));
        }

        /// <summary>The palette indices the button's four lines use, as FUN_0005609F loads them into BP.</summary>
        public const int RowEdgeTop = 0x25;

        public const int RowEdgeLeft = 0x2B;

        public const int RowEdgeBottomRight = 0x0A;

        /// <summary>The label's pen row inside a button: the routine adds 5 to the top edge (0x56117).</summary>
        public const int LabelOffset = 5;

        static void HLine(Color32[] colour, int width, int height, int y, Color32 ink)
        {
            if (y < 0 || y >= height) return;
            int at = (height - 1 - y) * width;
            for (int x = 0; x < width; x++) colour[at + x] = ink;
        }

        static void VLine(Color32[] colour, int width, int height, int top, int x, Color32 ink)
        {
            for (int y = 0; y < RowHeight; y++)
            {
                int row = top + y;
                if (row < 0 || row >= height) continue;
                colour[(height - 1 - row) * width + x] = ink;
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
