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
        /// The pictures are named by the **craft**, and a zone is craft + 1: the loader at 0x4BAEE puts
        /// `record[0] + 0x2F` into the '?' of `GARAGE?A.SPR`/`GARAGE?B.SPR` (0x4BB16..0x4BB21), and the
        /// record's first word is the zone the showroom answered with - the same `0x2F + zone` the
        /// showroom itself uses for `CAR<n>` (0x45996).  So zone 1 shows `GARAGE0A`, and the Shaman at
        /// zone 5 shows `GARAGE4A`.
        /// </summary>
        public static string BackdropIdFor(int zone) => "garage" + CraftOf(zone) + "a.spr";

        /// <inheritdoc cref="BackdropIdFor"/>
        public static string OverlayIdFor(int zone) => "garage" + CraftOf(zone) + "b.spr";

        /// <summary>The craft a zone names (0..9), clamped like the loader's digit.</summary>
        public static int CraftOf(int zone) => zone < 1 ? 0 : zone > 10 ? 9 : zone - 1;

        /// <summary>The plain pair, used only when a craft's own pair is missing.</summary>
        public const string BackdropId = "garagea.spr";

        /// <inheritdoc cref="BackdropId"/>
        public const string OverlayId = "garageb.spr";

        /// <summary>
        /// The four buttons' labels: the front end's MENUFONT, the same font the start menu's rows use
        /// (`FontPaletteTable` resolves its ink indices through MAINMENU.SPR).  The button routine keeps
        /// the current font (`0x5611c` hands it the handle it was called with), and the front end's own
        /// frames show the buttons in that face.
        /// </summary>
        public const string LabelFontId = "menufont.fnt";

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
        /// <summary>The stem of the screen's own string table (GARAGE.ST&lt;language&gt;).</summary>
        public const string TableStem = "garage";

        /// <summary>The English table; the current language's table is <see cref="Localisation.TableId"/>.</summary>
        public const string StringsId = TableStem + ".st0";

        /// <summary>
        /// CNFBLOCK.SPR: the 119x19 half-tone block the loader reads, a checkerboard whose first and last
        /// rows are empty.  It is the Configuration screen's Difficulty blocker (docs/formats/configuration.md);
        /// the garage only loads it as a probe, so nothing here uses it.
        /// </summary>
        public const string HoverPatternId = "cnfblock.spr";

        public const string PanelId = "garbox1.spr";
        public const string WeaponGridId = "garbox2.spr";
        public const string TurboGridId = "garbox3.spr";
        public const string SystemGridId = "garbox4.spr";

        /// <summary>
        /// The fitted-system mark: "GARGOT.SPR" at 0x4BA5B, loaded into the sprite handle at
        /// 0x4BA86 on the garage loader (0x4BC38).  A 40x34 index picture with no palette of its
        /// own (1376 = 16 + 40*34 bytes, header +8 = 0 so index 0 is the transparent one), so it
        /// resolves through the garage's backdrop palette like the grids do.
        /// </summary>
        public const string FittedMarkId = "gargot.spr";

        /// <summary>
        /// 0x4C444: the three points the systems screen's fitted marks are placed from, one per
        /// system (the same order as <see cref="SystemCells"/>).  0x4C2C3/0x4C2C6 take 0x18 off x
        /// and 0x12 off y before the blit: screen (30,120), (98,120), (166,120).
        /// </summary>
        public static readonly int[] FittedMarkX = { 0x36, 0x7A, 0xBE };
        public const int FittedMarkY = 0x8A;
        public const int FittedMarkOffsetX = 0x18;
        public const int FittedMarkOffsetY = 0x12;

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
        /// entries, <c>left, top, right, bottom</c>, in screen coordinates.  The weapons' table is
        /// indexed by <b>weapon id</b> from 0x4BA86 - entry 0 is the real (degenerate 1-pixel) entry for
        /// the Blaster, which is never in a grid - and the grid's twelfth tile (CANCEL) is the entry
        /// after the eleven weapons, at 0x4BAE6.  Turbos: 0x4C920 (five + cancel).  Systems: 0x4C400
        /// (three) plus the exit cell at 0x4C418.
        /// </summary>
        public static readonly int[][] WeaponCells =
        {
            new[] { 0, 0, 0, 12 },
            new[] { 24, 99, 84, 122 }, new[] { 92, 99, 152, 122 },
            new[] { 160, 99, 220, 122 }, new[] { 228, 99, 288, 122 },
            new[] { 24, 129, 84, 152 }, new[] { 92, 129, 152, 152 },
            new[] { 160, 129, 220, 152 }, new[] { 228, 129, 288, 152 },
            new[] { 24, 159, 84, 182 }, new[] { 92, 159, 152, 182 },
            new[] { 160, 159, 220, 182 },
            new[] { 228, 159, 288, 182 },
        };

        /// <summary>The weapons grid's cancel tile: the table entry after the eleven weapons.</summary>
        public const int WeaponCancelCell = 12;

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

        /// <summary>
        /// The two pod boxes and the panel's three text ranges, all panel-local - the rectangles
        /// FUN_0004C9B2 hands its blitter and its text context (0x4CB0D: (18,25)-(77,49) and 0x4CBE6:
        /// (86,25)-(146,49); 0x4CA10: x 15..148 for the cash, the systems and the turbo).
        /// </summary>
        public const int PodBoxLeft = 18;

        public const int PodBoxTop = 25;

        public const int PodBoxRight = 77;

        public const int PodBoxBottom = 49;

        public const int RightPodBoxLeft = 86;

        public const int RightPodBoxRight = 146;

        public const int PanelTextLeft = 15;

        public const int PanelTextRight = 148;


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
        /// <summary>The language <see cref="_strings"/> was read in.</summary>
        public int Language { get; private set; }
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
        Color32[] _fittedMark;
        int _fittedMarkWidth;
        int _fittedMarkHeight;
        byte[] _rgb;

        public bool Built { get; private set; }

        /// <summary>The craft the pictures were built for, or -1 before the first build.</summary>
        public int Vehicle { get; private set; }

        public int PanelWidth => _panelWidth;
        public int PanelHeight => _panelHeight;

        /// <summary>Loads the screen for one craft zone (1..10) in the current language.</summary>
        public bool TryBuild(int vehicle, out ContentProblem problem) =>
            TryBuild(vehicle, Localisation.Language, out problem);

        /// <summary>Loads the screen for one craft zone (1..10) and one language table.</summary>
        public bool TryBuild(int vehicle, int language, out ContentProblem problem)
        {
            Built = false;
            Vehicle = vehicle;
            Language = Localisation.Clamp(language);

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

            if (!Localisation.TryReadTable(TableStem, Language, out var strings, out problem)) return false;
            _strings = strings;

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

            if (!TryPicture(FittedMarkId, out var fittedMark, out problem)) return false;
            _fittedMark = ToColours(fittedMark);
            _fittedMarkWidth = fittedMark.Width;
            _fittedMarkHeight = fittedMark.Height;

            Built = true;
            problem = null;
            return true;
        }

        /// <summary>Re-reads the screen's string table after the configuration language changed.</summary>
        public bool ReloadStrings(int language, out ContentProblem problem)
        {
            problem = null;
            if (!Built)
            {
                problem = new ContentProblem(ContentError.NotFound, "the garage art is not built");
                return false;
            }

            if (!Localisation.TryReadTable(TableStem, language, out var strings, out problem)) return false;
            _strings = strings;
            Language = Localisation.Clamp(language);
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
        /// A cell's rectangle in the picture's own space: its table entry minus the picture's origin.
        /// <paramref name="index"/> is a <b>table index</b> - for the weapons that is the weapon id
        /// (the panel blits by id), so a grid tile goes through <see cref="TileCell"/>.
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
        /// A grid tile's cell: the weapons grid lists the eleven weapons for sale (tiles 0..10 = weapon
        /// ids 1..11) and CANCEL (tile 11 = the table entry at 0x4BAE6); the other grids' tiles are
        /// their table order.
        /// </summary>
        public void TileCell(GarageGrid kind, int tile, out int x, out int y, out int width, out int height) =>
            GridCell(kind, kind == GarageGrid.Weapons ? WeaponCellOfTile(tile) : tile,
                     out x, out y, out width, out height);

        /// <summary>The weapons table entry a grid tile draws.</summary>
        public static int WeaponCellOfTile(int tile) =>
            tile < Garage.Weapons.Length - 1 ? tile + 1 : WeaponCancelCell;

        /// <summary>
        /// The loadout panel's picture with each fitted pod's weapon drawn in its box: the weapon's own
        /// *cell* from the weapons grid picture, copied 1:1 with the cell's top-left at the box's
        /// top-left and clipped to it (0x4CB42: the cell rect minus the grid's origin, mirrored about
        /// the box origin).  The lines themselves are TMP labels on the panel - see
        /// <see cref="VehicleLoadoutScreen"/> and <see cref="ScreenText"/> - because the original stamps
        /// them into the window with its own font, and this port draws its text with TextMeshPro.
        /// </summary>
        public Sprite ComposePanel(int leftWeapon, int rightWeapon)
        {
            if (_panel == null) return null;

            var colour = (Color32[])_panel.Clone();
            int width = _panelWidth;
            int height = _panelHeight;

            // the picture goes in first (0x4CB39); the name is drawn over it afterwards (0x4CB82)
            DrawPod(colour, width, height, leftWeapon, PodBoxLeft);
            DrawPod(colour, width, height, rightWeapon, RightPodBoxLeft);

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage panel"), PanelId));
        }

        /// <summary>The second pod line's row (0x4CBC3 passes EDX = 0x28).</summary>
        public const int AmmoRow = 0x28;

        /// <summary>
        /// The rounds line: the panel builds "name[<digit>]" and splits it at the bracket, drawing the
        /// name on the first line and the bracket on the second (0x4CB91..0x4CBC8).  A negative count
        /// (the Blaster) is never bracketed, so the second line stays empty.  That second line is the
        /// one mode-3 draw in the panel (0x4CBAA sets EAX = 3 where every other line sets 2), which is
        /// why it is right-aligned in the box.
        /// </summary>
        public static string AmmoLabel(int ammo) => ammo < 0 ? null : "[" + ammo + "]";

        /// <summary>A pod's line: the weapon's name, or the string at 0x4CD05 when the slot is empty.</summary>
        public static string PodLabel(int weapon) => weapon >= 0 ? Garage.WeaponName(weapon) ?? "Empty" : "Empty";

        /// <summary>
        /// Copies the weapon's cell out of the weapons grid picture into a pod's box, the way the panel
        /// does it: the cell's rectangle (its own table entry, minus the picture's origin) is drawn at
        /// the box's origin and clipped to the box.
        /// </summary>
        void DrawPod(Color32[] colour, int width, int height, int weapon, int boxLeft)
        {
            if (weapon < 0) return;
            if (!_grids.TryGetValue(GarageGrid.Weapons, out Color32[] grid)) return;

            int gridWidth = _gridWidths[GarageGrid.Weapons];
            int gridHeight = _gridHeights[GarageGrid.Weapons];
            if (gridWidth <= 0 || gridHeight <= 0 || grid.Length < gridWidth * gridHeight) return;

            GridCell(GarageGrid.Weapons, weapon, out int cellX, out int cellY, out _, out _);

            int boxWidth = PodBoxRight - PodBoxLeft + 1;
            int boxHeight = PodBoxBottom - PodBoxTop + 1;

            for (int y = 0; y < boxHeight; y++)
            {
                int sourceY = cellY + y;
                if (sourceY < 0 || sourceY >= gridHeight) continue;
                int sourceRow = (gridHeight - 1 - sourceY) * gridWidth;
                int targetRow = (height - 1 - (PodBoxTop + y)) * width;
                for (int x = 0; x < boxWidth; x++)
                {
                    int sourceX = cellX + x;
                    if (sourceX < 0 || sourceX >= gridWidth) continue;
                    colour[targetRow + boxLeft + x] = grid[sourceRow + sourceX];
                }
            }
        }

        /// <summary>
        /// A grid's picture, ready for the screen's labels: the names are TMP labels centred in each
        /// cell (row = the cell's top edge plus the loop's own offset - 1 for weapons, 2 for the others)
        /// and the hovered tile's price is a label ten rows lower, coloured with the palette's green
        /// 0xFC when the cash covers it and its red 0xFD when it does not, the two indices the code puts
        /// in AX before the price draw.
        ///
        /// On the systems grid the fitted marks go on last (0x4C2A7..0x4C2DB): the mask at 0x4C466
        /// is shifted one bit per system and every set bit blits the picture at 0x4BA86 (GARGOT.SPR)
        /// 0x18 left and 0x12 up from the system's point in the table at 0x4C444, over the cells.
        /// The blit skips the sprite's transparent index (FUN_00032748's header +8 test, 0 here).
        /// </summary>
        public Sprite ComposeGrid(GarageGrid kind, int systemsMask = 0)
        {
            if (!_grids.TryGetValue(kind, out Color32[] source)) return null;

            var colour = (Color32[])source.Clone();
            int width = _gridWidths[kind];
            int height = _gridHeights[kind];

            if (kind == GarageGrid.Systems && _fittedMark != null)
            {
                for (int i = 0; i < FittedMarkX.Length; i++)
                {
                    if ((systemsMask & (1 << i)) == 0) continue;
                    Blit(colour, width, height,
                         FittedMarkX[i] - FittedMarkOffsetX - SystemGridX,
                         FittedMarkY - FittedMarkOffsetY - SystemGridY,
                         _fittedMark, _fittedMarkWidth, _fittedMarkHeight);
                }
            }

            return Own(SpriteTexture.ToSprite(ToTexture(colour, width, height, "garage grid"), PanelId));
        }

        /// <summary>
        /// FUN_00032748's clipped blit into a colour buffer: the picture's transparent pixels (alpha 0
        /// here) are skipped, the rest copied over the target; rows are top-down like the grid cells.
        /// </summary>
        static void Blit(Color32[] target, int width, int height, int atX, int atY,
                         Color32[] source, int sourceWidth, int sourceHeight)
        {
            for (int y = 0; y < sourceHeight; y++)
            {
                int ty = atY + y;
                if (ty < 0 || ty >= height) continue;
                int sourceRow = (sourceHeight - 1 - y) * sourceWidth;
                int targetRow = (height - 1 - ty) * width;
                for (int x = 0; x < sourceWidth; x++)
                {
                    int tx = atX + x;
                    if (tx < 0 || tx >= width) continue;
                    Color32 pixel = source[sourceRow + x];
                    if (pixel.a == 0) continue;
                    target[targetRow + tx] = pixel;
                }
            }
        }

        /// <summary>The price as the template holds it: a dollar sign and the number.</summary>
        public static string PriceText(int price) => "$" + price;

        /// <summary>A palette index as an ink colour - the original's own green (0xFC) and red (0xFD).</summary>
        public Color32 PaletteColour(int index)
        {
            int at = index * 3;
            return new Color32(_rgb[at], _rgb[at + 1], _rgb[at + 2], 255);
        }

        /// <summary>
        /// The four button frames, one per row (index 0 is the top row).  A button is four one-pixel
        /// lines and nothing else (FUN_0005609F, 0x560A1..0x560D8):
        /// <code>
        ///   top    (left,top)   -(right,top)    colour 0x25
        ///   left   (left,top)   -(left,bottom)  colour 0x2B
        ///   bottom (left,bottom)-(right,bottom) colour 0x0A
        ///   right  (right,top)  -(right,bottom) colour 0x0A
        /// </code>
        /// then the interior is filled by re-blitting the screen's own picture there - the caller hands
        /// the routine GARAGE?B for an ordinary row and GARAGE?A for the hovered one (0x4BD66..0x4BD70),
        /// which is why a button is transparent and why the hovered one loses the second layer (the port
        /// draws a `Hover patch` of GARAGE?A over it).  The label is a TMP line centred in the frame at
        /// row = top + 5 (0x56117).
        /// </summary>
        public Sprite ComposeRowFrames(int rows)
        {
            int width = LabelBandWidth;
            int height = LabelBandHeight;
            var colour = new Color32[width * height];

            var topEdge = PaletteColour(RowEdgeTop);
            var leftEdge = PaletteColour(RowEdgeLeft);
            var darkEdge = PaletteColour(RowEdgeBottomRight);

            for (int i = 0; i < rows && i < RowCount; i++)
            {
                int top = RowStep * i;
                HLine(colour, width, height, top, topEdge);
                HLine(colour, width, height, top + RowHeight - 1, darkEdge);
                VLine(colour, width, height, top, 0, leftEdge);
                VLine(colour, width, height, top, width - 1, darkEdge);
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
            _strings = null;
            Built = false;
        }
    }
}
