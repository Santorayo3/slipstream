// The garage - the loadout screen after Choose Track (docs/formats/garage.md).
//
// The original's flow: FUN_000472FB (the hangar menu) draws GARAGEA/GARAGEB, the four rows
// (Weapons / Turbo / Systems / Start Race at y 83/111/139/167, x 13..113) and, through
// FUN_0004BF26 / FUN_0004C9B2, the loadout panel at (137,83) with the cash, the two pods, the three
// systems and the fitted turbo.  The category screens are the three grid panels (GARBOX2/3/4): the
// Weapons row opens a pod first (Left Pod / Right Pod), then the weapon grid; Turbo opens its grid
// directly; Systems is FUN_0004C19F's one row of three upgrades and Exit (docs/formats/garage.md).
//
// The panel's lines are the original's own strings (docs/formats/garage.md section 3), the item
// tables are Garage's, and a hovered tile's price is stamped over it in green when the cash covers it
// and red when it does not.
using System;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Vehicle loadout screen")]
    public sealed class VehicleLoadoutScreen : MonoBehaviour
    {
        /// <summary>Where the pointer is: which of the screen's states is showing.</summary>
        public enum Stage
        {
            Menu,
            Pods,
            Weapons,
            Turbos,
            Systems,
        }

        /// <summary>The four menu rows, in order: y 83/111/139/167, x 13..113 (measured).</summary>
        public const int RowX = GarageArt.RowX;
        public const int RowWidth = GarageArt.RowWidth;
        public const int RowHeight = GarageArt.RowHeight;
        public const int RowStep = GarageArt.RowStep;
        public const int RowTop = GarageArt.RowTop;

        /// <summary>Start Race is row 4.</summary>
        public const int StartRow = 4;

        /// <summary>
        /// The pod chooser is the same four boxes with different text: "Load..." is a header on row 1
        /// (FUN_0005609f with WEP0, drawn but not in the hit table) and the three clickable rows are
        /// Left Pod (2), Right Pod (3) and Ok (4) - which is exactly why FUN_0004BF26 maps its two
        /// purchase paths to rows 1 and 2 of the hit test and everything else to exit.
        /// </summary>
        public const int PodFirstRow = 2;
        public const int PodRows = 3;
        public const int PodOkRow = PodFirstRow + PodRows - 1;

        /// <summary>A fresh profile's cash: driver record +0x04 (docs/formats/records.md).</summary>
        public const int StartCash = 750;

        /// <summary>The click has to be released and pressed again before it counts, as on the picker.</summary>
        public const float RepeatSeconds = 0.25f;

        /// <summary>tooltip_box.png's native size - never scaled (the box art is pixel-exact).</summary>
        public const int TooltipWidth = 162;
        public const int TooltipHeight = 31;

        /// <summary>The gap between the tooltip's bottom edge and the grid's top edge.</summary>
        public const int TooltipGap = 4;

        /// <summary>
        /// The panel's opening animation.  [0x4BECC] starts at 0 with the target [0x4BECE] = 0x4000
        /// (0x4BC3F, 0x4BC48) and rises by `(0x8000 * delta) >> 14` = 2·delta a frame (0x4BCBA-0x4BCF1),
        /// so it is a plain linear ramp in the frame delta.  delta is counted in 1/0x4000 s - the same
        /// unit the Choose Track level ramp was measured in (0x4000 level units in 1.33 s at
        /// `0.75 * delta` per frame) - which makes the panel open in **half a second**.
        /// </summary>
        public const int PopupFull = 0x4000;

        public const float PopupSeconds = 0.5f;

        /// <summary>
        /// The point the panel grows from: FUN_0005BA9C lerps the destination rectangle between
        /// <c>(BX, BP)</c> and the picture's own rect <c>(CX, DX)-(CX+w-1, DX+h-1)</c>, and the garage
        /// loop passes (137,83) as the rect's corner and **(217,118)** as that point (0x4BD97..0x4BDB9).
        /// </summary>
        public const int PopupAnchorX = 217;

        public const int PopupAnchorY = 118;

        float _popup = PopupFull;

        /// <summary>
        /// The three systems the panel lists (the image's name table at 0x4B9C8: Charger, Targetter,
        /// Loader).  GARBOX4 draws one cell for each of them plus a cancel cell; FUN_0004C19F buys
        /// one for the price at 0x4C46A and sets its bit in the record's +0x46 mask, and the
        /// loadout's Selection carries that mask into the race (docs/formats/garage.md 7.5).
        /// </summary>
        public static readonly string[] Systems = { "Charger", "Targetter", "Loader" };

        [Tooltip("The 320x200 rect the screen lives in.")]
        [SerializeField] RectTransform screen;
        [Tooltip("GARAGEA - the hangar.")]
        [SerializeField] RawImage backdrop;
        [Tooltip("GARAGEB - the ship in front of it.")]
        [SerializeField] RawImage overlay;
        [Tooltip("The loadout panel (GARBOX1 at 137,83).")]
        [SerializeField] RawImage panel;
        [Tooltip("One of the three grid panels, at its own origin.")]
        [SerializeField] RawImage grid;
        [Tooltip("The row labels, at (13,83).")]
        [SerializeField] RawImage labels;
        [Tooltip("The window the hovered button's interior is refilled from (GARAGE?A at the row's rect).")]
        [SerializeField] RawImage hoverPatch;

        [Header("Loadout panel lines (children of the panel)")]
        [SerializeField] TMP_Text cashText;
        [SerializeField] TMP_Text leftPodText;
        [SerializeField] TMP_Text leftAmmoText;
        [SerializeField] TMP_Text rightPodText;
        [SerializeField] TMP_Text rightAmmoText;
        [SerializeField] TMP_Text chargerText;
        [SerializeField] TMP_Text targetterText;
        [SerializeField] TMP_Text loaderText;
        [SerializeField] TMP_Text turboText;

        [Header("Grid (children of the grid)")]
        [Tooltip("One label per tile; the weapons grid uses twelve and the other two show only what they have.")]
        [SerializeField] TMP_Text[] tileTexts = new TMP_Text[12];
        [SerializeField] TMP_Text priceText;

        [Header("Tooltip (above the grid)")]
        [Tooltip("tooltip_box.png at its native 162x31 size.")]
        [SerializeField] Image tooltipBox;
        [Tooltip("The hovered item's description, in GARWEAP like the weapon names.")]
        [SerializeField] TMP_Text tooltipText;

        [Header("The four rows (children of the screen)")]
        [SerializeField] TMP_Text[] rowTexts = new TMP_Text[4];

        GarageArt _art;
        Stage _stage = Stage.Menu;
        Canvas _canvas;
        GameObject _root;
        UiHighlightBox _highlight;

        int _cash = StartCash;
        int _pod;
        int[] _weapons = { -1, -1 };
        int[] _ammo = { -1, -1 };
        int _turbo;
        readonly bool[] _fitted = new bool[3];
        int _hoveredRow;
        int _hoveredTile = -1;
        float _repeat;

        /// <summary>Raised when Start Race is taken, with the loadout the player has chosen.</summary>
        public event Action<RaceLoadout> StartRaceRequested;

        public Stage Phase => _stage;
        public int Cash => _cash;
        public int Pod => _pod;
        public int WeaponIn(int pod) => _weapons[Mathf.Clamp(pod, 0, 1)];
        public int Turbo => _turbo;

        /// <summary>
        /// The loadout as the original garage leaves it in the player's driver record: the two
        /// pod ids and rounds, the fitted turbo, the systems mask (bit 0 Charger, bit 1 Targetter,
        /// bit 2 Loader) and the cash left.  An empty pod has no rounds (the record's builder
        /// starts +0x3A/+0x3E at 0).
        /// </summary>
        public RaceLoadout Selection
        {
            get
            {
                int systems = FittedMask;

                return new RaceLoadout(_weapons[0], _weapons[0] >= 0 ? _ammo[0] : 0,
                                       _weapons[1], _weapons[1] >= 0 ? _ammo[1] : 0,
                                       _turbo, systems, _cash);
            }
        }
        public int HoveredRow => _hoveredRow;
        public int HoveredTile => _hoveredTile;

        /// <summary>The amber box behind the hovered row's or tile's label (built on demand).</summary>
        public UiHighlightBox Highlight => _highlight;

        /// <summary>The tooltip box above the selection grid and its label.</summary>
        public Image TooltipBox => tooltipBox;
        public TMP_Text TooltipLabel => tooltipText;

        /// <summary>True while the tooltip is shown for the hovered grid item.</summary>
        public bool TooltipVisible => tooltipBox != null && tooltipBox.gameObject.activeInHierarchy;

        /// <summary>The description currently shown, or null while the tooltip is hidden.</summary>
        public string TooltipDescription => TooltipVisible && tooltipText != null ? tooltipText.text : null;

        /// <summary>The craft zone whose pictures the garage shows (1..10).</summary>
        public int Vehicle { get; private set; } = 1;

        public bool Visible { get; private set; }
        public bool Ready { get; private set; }
        public string Problem { get; private set; }

        /// <summary>The text a row label currently shows, for tests and probes.</summary>
        public string DisplayedRowLabel(int index) =>
            rowTexts != null && index >= 0 && index < rowTexts.Length && rowTexts[index] != null
                ? rowTexts[index].text : null;

        /// <summary>Loads the screen's pictures and fonts from the user's archive.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;

            if (screen == null || backdrop == null || overlay == null || panel == null || grid == null ||
                labels == null || tooltipBox == null || tooltipBox.sprite == null || tooltipText == null)
            {
                Problem = "the loadout screen's layers are not all assigned";
                return false;
            }

            _art = new GarageArt();
            if (!_art.TryBuild(Vehicle, Localisation.Language, out ContentProblem problem))
            {
                Problem = problem.ToString();
                return false;
            }

            _canvas = GetComponentInParent<Canvas>(true);
            _root = _canvas != null ? _canvas.gameObject : gameObject;

            backdrop.texture = _art.Backdrop.texture;
            overlay.texture = _art.Overlay.texture;
            if (hoverPatch != null) hoverPatch.texture = _art.BackdropTexture;

            var tooltipRect = (RectTransform)tooltipBox.transform;
            tooltipRect.anchorMin = new Vector2(0f, 1f);
            tooltipRect.anchorMax = new Vector2(0f, 1f);
            tooltipRect.pivot = new Vector2(0f, 1f);
            tooltipRect.sizeDelta = new Vector2(TooltipWidth, TooltipHeight);
            tooltipBox.raycastTarget = false;
            tooltipBox.preserveAspect = false;
            tooltipBox.gameObject.SetActive(false);

            var textRect = tooltipText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 1f);
            textRect.anchorMax = new Vector2(0f, 1f);
            textRect.pivot = new Vector2(0f, 1f);
            textRect.anchoredPosition = new Vector2(6f, -3f);
            textRect.sizeDelta = new Vector2(TooltipWidth - 12f, TooltipHeight - 7f);
            tooltipText.color = Color.white;
            tooltipText.fontSize = GlyphHeight(GarageArt.PanelFontId, 6);
            tooltipText.alignment = TextAlignmentOptions.Center;
            tooltipText.textWrappingMode = TextWrappingModes.Normal;
            tooltipText.overflowMode = TextOverflowModes.Overflow;
            tooltipText.richText = false;
            tooltipText.raycastTarget = false;
            tooltipText.lineSpacing = 0f;

            Ready = true;
            Reset();
            return true;
        }

        /// <summary>
        /// The craft the garage shows - the zone the showroom accepted.  A different craft means its own
        /// pair of pictures (`GARAGE&lt;n&gt;A`/`B`), so they are reloaded.
        /// </summary>
        /// <summary>
        /// The craft zone the garage shows - the zone the showroom answered with, 1..10.  The picture is
        /// `GARAGE<zone-1>A/B` (the loader's `record[0] + 0x2F`), so a different zone means its own pair
        /// and they are reloaded.
        /// </summary>
        public void SetVehicle(int zone)
        {
            zone = Mathf.Clamp(zone, 1, 10);
            if (Ready && _art != null && _art.Vehicle == zone) return;

            Vehicle = zone;
            _art?.Release();
            _art = null;
            Ready = false;
            SetUp();
        }

        /// <summary>
        /// Seeds the garage from the series' carried profile (docs/formats/results.md section 1.4): the
        /// cash, both pods, the turbo and the three systems the driver record held when the last
        /// Championship race ended.  The original re-enters the garage with the same record every
        /// round (FUN_000557B6 skips the showroom, not the garage), so the purchases persist.
        /// </summary>
        public void SetProfile(RaceLoadout loadout)
        {
            _cash = Mathf.Max(0, loadout.Cash);
            _weapons[0] = loadout.LeftWeapon >= 0 ? loadout.LeftWeapon : -1;
            _weapons[1] = loadout.RightWeapon >= 0 ? loadout.RightWeapon : -1;
            _ammo[0] = _weapons[0] >= 0 ? Mathf.Max(0, loadout.LeftAmmo) : -1;
            _ammo[1] = _weapons[1] >= 0 ? Mathf.Max(0, loadout.RightAmmo) : -1;
            _turbo = Mathf.Clamp(loadout.Turbo, 0, 4);
            for (int i = 0; i < _fitted.Length; i++) _fitted[i] = (loadout.Systems & (1 << i)) != 0;
            _stage = Stage.Menu;
            _pod = 0;
            _hoveredRow = 0;
            _hoveredTile = -1;
            _repeat = 0f;
            _popup = 0f;
            Refresh();
        }

        void OnEnable()
        {
            ConfigurationSettings.Changed += OnConfigurationChanged;
            if (Ready) RefreshLanguage();
        }

        void OnDisable()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
        }

        void OnDestroy()
        {
            ConfigurationSettings.Changed -= OnConfigurationChanged;
            _art?.Release();
        }

        void OnConfigurationChanged()
        {
            RefreshLanguage();
        }

        /// <summary>Re-reads GARAGE.ST&lt;language&gt; and redraws the rows and grids' labels.</summary>
        public bool RefreshLanguage()
        {
            if (_art == null || !Ready) return false;
            int language = Localisation.Language;
            if (language == _art.Language) return true;
            if (!_art.ReloadStrings(language, out ContentProblem problem))
            {
                Debug.LogError("VehicleLoadoutScreen: the language table failed: " + problem, this);
                return false;
            }

            Refresh();
            return true;
        }

        /// <summary>Back to a fresh garage: menu, nothing hovered, the starting loadout.</summary>
        public void Reset()
        {
            _stage = Stage.Menu;
            _cash = StartCash;
            _pod = 0;
            _weapons[0] = -1;
            _weapons[1] = -1;
            _ammo[0] = -1;
            _ammo[1] = -1;
            _turbo = 0;
            _fitted[0] = _fitted[1] = _fitted[2] = false;
            _hoveredRow = 0;
            _hoveredTile = -1;
            _repeat = 0f;
            // the loop sets [0x4BECC] = 0 when the screen is entered, so the panel opens again
            _popup = 0f;
            Refresh();
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            // The authored canvas is disabled in 11_Menus so the full-screen black surround does
            // not cover the other screens while editing; the Canvas component is what shows the
            // screen, like every other menu canvas.
            if (_canvas == null) _canvas = GetComponentInParent<Canvas>(true);
            if (_canvas != null)
            {
                _canvas.enabled = visible;
                return;
            }
            var target = _root != null ? _root : screen != null ? screen.gameObject : gameObject;
            if (target != null) target.SetActive(visible);
        }

        /// <summary>A mouse position on the canvas, converted to the screen's own 320x200 pixels.</summary>
        public bool TryPoint(Vector2 screenPosition, out float x, out float y)
        {
            x = y = 0f;
            if (screen == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(screen, screenPosition, null,
                                                                        out var local))
                return false;

            var rect = screen.rect;
            float fromLeft = local.x + rect.width * screen.pivot.x;
            float fromBottom = local.y + rect.height * screen.pivot.y;
            x = fromLeft;
            y = rect.height - fromBottom;
            return true;
        }

        /// <summary>The pointer, in the screen's own 320x200 pixels.</summary>
        public void Point(float x, float y)
        {
            int row = 0;
            int tile = -1;
            switch (_stage)
            {
                case Stage.Menu:
                    row = RowAt(x, y, 1, StartRow);
                    break;
                case Stage.Pods:
                    row = RowAt(x, y, PodFirstRow, PodRows);
                    break;
                default:
                    tile = TileAt(x, y);
                    break;
            }

            if (row == _hoveredRow && tile == _hoveredTile) return;

            _hoveredRow = row;
            _hoveredTile = tile;
            Refresh();
        }

        /// <summary>Which of <paramref name="count"/> rows starts at <paramref name="firstRow"/> holds the point, or 0.</summary>
        public static int RowAt(float x, float y, int firstRow, int count)
        {
            if (x < RowX || x > RowX + RowWidth) return 0;
            for (int i = 0; i < count; i++)
            {
                int row = firstRow + i;
                int top = RowTop + RowStep * (row - 1);
                if (y >= top && y <= top + RowHeight) return row;
            }

            return 0;
        }

        /// <summary>Which menu row a point is in (1-based), or 0.</summary>
        public static int RowAt(float x, float y, int rows) => RowAt(x, y, 1, rows);

        /// <summary>
        /// Gamepad navigation: the four menu rows, the pod chooser's three rows, or the open grid's
        /// tiles by their cell geometry (right/left a column, down/up a row, both wrapping).
        /// </summary>
        public void Navigate(int dx, int dy)
        {
            if (!Ready) return;
            bool forward = dy > 0 || (dy == 0 && dx > 0);
            bool backward = dy < 0 || (dy == 0 && dx < 0);
            if (!forward && !backward) return;

            if (_stage == Stage.Menu)
            {
                int count = GarageArt.RowCount;
                int row = _hoveredRow;
                int next = row < 1 || row > count
                    ? (backward ? count : 1)
                    : (forward ? (row % count) + 1 : ((row - 2 + count) % count) + 1);
                if (next == _hoveredRow) return;
                _hoveredRow = next;
                _hoveredTile = -1;
                Refresh();
                return;
            }

            if (_stage == Stage.Pods)
            {
                int first = PodFirstRow;
                int count = PodRows;
                int row = _hoveredRow;
                bool inside = row >= first && row < first + count;
                int next = !inside
                    ? (backward ? first + count - 1 : first)
                    : first + (forward ? (row - first + 1) % count
                                       : (row - first - 1 + count) % count);
                if (next == _hoveredRow) return;
                _hoveredRow = next;
                _hoveredTile = -1;
                Refresh();
                return;
            }

            int columns = _stage == Stage.Turbos ? 3 : 4;
            int tiles = TileCount(_stage);
            int tile = _hoveredTile;
            int nextTile;
            if (tile < 0 || tile >= tiles)
            {
                nextTile = backward ? tiles - 1 : 0;
            }
            else
            {
                int rows = (tiles + columns - 1) / columns;
                int row = tile / columns, column = tile % columns;
                if (dx != 0) column = (column + dx + columns) % columns;
                if (dy != 0) row = (row + dy + rows) % rows;
                nextTile = row * columns + column;
            }
            if (nextTile == _hoveredTile || nextTile < 0 || nextTile >= tiles) return;
            _hoveredTile = nextTile;
            Refresh();
        }

        /// <summary>
        /// One frame.  <paramref name="confirm"/> is the pointer's button: the row or tile under the
        /// pointer is taken, and the click has to be released before the next one counts.
        /// </summary>
        public void Tick(float deltaTime, bool confirm, bool cancel)
        {
            if (_repeat > 0f) _repeat -= deltaTime;
            AdvancePopup(deltaTime);

            if (cancel)
            {
                if (_stage != Stage.Menu) _stage = Stage.Menu;
                Refresh();
                return;
            }

            if (!confirm || _repeat > 0f) return;

            if (_stage == Stage.Menu)
            {
                switch (_hoveredRow)
                {
                    case 1:
                        _stage = Stage.Pods;
                        _hoveredRow = 0;
                        _repeat = RepeatSeconds;
                        break;
                    case 2:
                        OpenGrid(GarageGrid.Turbos, Stage.Turbos);
                        break;
                    case 3:
                        // the systems grid (FUN_0004C19F): three upgrades and Exit
                        _stage = Stage.Systems;
                        _hoveredTile = -1;
                        _repeat = RepeatSeconds;
                        break;
                    case StartRow:
                        _repeat = RepeatSeconds;
                        StartRaceRequested?.Invoke(Selection);
                        return;
                }

                Refresh();
                return;
            }

            if (_stage == Stage.Pods)
            {
                if (_hoveredRow >= PodFirstRow && _hoveredRow < PodOkRow)
                {
                    _pod = _hoveredRow - PodFirstRow;
                    OpenGrid(GarageGrid.Weapons, Stage.Weapons);
                }
                else if (_hoveredRow == PodOkRow)
                {
                    _stage = Stage.Menu;
                    _hoveredRow = 0;
                    _repeat = RepeatSeconds;
                }

                Refresh();
                return;
            }

            if (_stage == Stage.Weapons) BuyWeapon();
            else if (_stage == Stage.Turbos) BuyTurbo();
            else if (_stage == Stage.Systems) BuySystem();

            Refresh();
        }

        void OpenGrid(GarageGrid kind, Stage stage)
        {
            _stage = stage;
            _hoveredTile = -1;
            _repeat = RepeatSeconds;
            GarageArt.PanelOrigin(kind, out int x, out int y);
            var rect = (RectTransform)grid.transform;
            rect.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>The weapon tile under the pointer, or -1 (the last tile is Cancel).</summary>
        int TileAt(float x, float y)
        {
            if (_stage != Stage.Weapons && _stage != Stage.Turbos && _stage != Stage.Systems) return -1;

            var kind = _stage == Stage.Weapons ? GarageGrid.Weapons
                     : _stage == Stage.Turbos ? GarageGrid.Turbos
                     : GarageGrid.Systems;
            GarageArt.PanelOrigin(kind, out int originX, out int originY);
            int count = TileCount(_stage);

            for (int i = 0; i < count; i++)
            {
                _art.TileCell(kind, i, out int cx, out int cy, out int cw, out int ch);
                float left = originX + cx;
                float top = originY + cy;
                if (x >= left && x <= left + cw && y >= top && y <= top + ch) return i;
            }

            return -1;
        }

        /// <summary>The number of clickable tiles in a grid, including its Cancel / Exit cell.</summary>
        static int TileCount(Stage stage) =>
            stage == Stage.Weapons ? Garage.Weapons.Length
          : stage == Stage.Turbos ? Garage.Turbos.Length + 1
          : Systems.Length + 1;

        /// <summary>
        /// The price can be paid: the original's 0x4C3B2 / 0x4C603 / 0x4C8C2 tests skip the cash
        /// comparison and deduction while [0x53FC8] (the REFINERY cheat) is set.  The price label
        /// still colours by the cash on hand.
        /// </summary>
        public static bool CanPurchase(int cash, int price) =>
            CheatState.Enabled || Garage.CanAfford(cash, price);

        /// <summary>Cash left after a purchase: unchanged while the [0x53FC8] cheat is on.</summary>
        public static int CashAfterPurchase(int cash, int price) =>
            CheatState.Enabled ? cash : cash - price;

        void BuyWeapon()
        {
            // the grid lists the eleven weapons for sale (Blaster is the pod's own) plus Cancel
            int tile = _hoveredTile;
            if (tile < 0 || tile >= Garage.Weapons.Length - 1) { _stage = Stage.Menu; return; }

            int id = tile + 1;
            int price = Garage.Weapons[id].PriceForSlot(ConfigurationSettings.EnsureLoaded().difficulty);
            if (!CanPurchase(_cash, price)) return;

            _cash = CashAfterPurchase(_cash, price);
            _weapons[_pod] = id;
            _ammo[_pod] = Garage.AmmoFor(id, _fitted[SystemLoader]);
            _stage = Stage.Menu;
        }

        /// <summary>The loader is the third system, and the one whose bit doubles a pod's rounds.</summary>
        const int SystemLoader = 2;

        void BuyTurbo()
        {
            int tile = _hoveredTile;
            if (tile < 0 || tile >= Garage.Turbos.Length) { _stage = Stage.Menu; return; }

            int price = Garage.Turbos[tile].Price;
            if (!CanPurchase(_cash, price)) return;

            _cash = CashAfterPurchase(_cash, price);
            _turbo = tile;
            _stage = Stage.Menu;
        }

        /// <summary>
        /// A system, as the systems body buys one (0x4C390): the exit cell leaves the screen, a cell
        /// already fitted is skipped, and otherwise the price is taken from 0x4C46A when the cash covers
        /// it, the cash is reduced and the fitted bit set.
        /// </summary>
        void BuySystem()
        {
            int tile = _hoveredTile;
            if (tile < 0 || tile >= Systems.Length) { _stage = Stage.Menu; return; }
            if (_fitted[tile]) return;

            int price = Garage.SystemPrices[tile];
            if (!CanPurchase(_cash, price)) return;

            _cash = CashAfterPurchase(_cash, price);
            _fitted[tile] = true;
            _stage = Stage.Menu;
        }

        /// <summary>The price the hovered weapon tile would charge in the open pod.</summary>
        public int HoveredPrice()
        {
            if (_stage == Stage.Weapons && _hoveredTile >= 0 && _hoveredTile < Garage.Weapons.Length - 1)
                // 0x4C5BB and 0x4C610 both call FUN_0005C06D, which resolves the slot through
                // FUN_00049F04: [0x47234] is -1 (0x4CD71), so it answers the configured difficulty
                // [0x492EA] (0 Easy, 1 Normal, 2 Hard) and that price is both shown and charged.
                return Garage.Weapons[_hoveredTile + 1].PriceForSlot(ConfigurationSettings.EnsureLoaded().difficulty);
            if (_stage == Stage.Turbos && _hoveredTile >= 0 && _hoveredTile < Garage.Turbos.Length)
                return Garage.Turbos[_hoveredTile].Price;
            if (_stage == Stage.Systems && _hoveredTile >= 0 && _hoveredTile < Systems.Length)
                return _fitted[_hoveredTile] ? 0 : Garage.SystemPrices[_hoveredTile];
            return 0;
        }

        /// <summary>
        /// Advances the panel's opening and places it: the picture is drawn scaled into the rectangle
        /// FUN_0005BA9C derives, which grows from <see cref="PopupAnchorX"/>,<see cref="PopupAnchorY"/>
        /// to the panel's own box (FUN_00032234 samples it nearest-neighbour).
        /// </summary>
        void AdvancePopup(float deltaTime)
        {
            if (_popup >= PopupFull) return;

            _popup = Mathf.Min(PopupFull, _popup + PopupFull / PopupSeconds * Mathf.Max(0f, deltaTime));
            PlacePopup();
        }

        /// <summary>The presentation the ramp stands at, 0..0x4000.</summary>
        public float Popup => _popup;

        /// <summary>The panel's rectangle at a given point of the opening - the lerp FUN_0005BA9C does.</summary>
        public static void PopupRect(float value, int panelWidth, int panelHeight,
                                     out float x, out float y, out float width, out float height)
        {
            float k = Mathf.Clamp01(value / (float)PopupFull);
            float left = PopupAnchorX + (GarageArt.PanelX - PopupAnchorX) * k;
            float top = PopupAnchorY + (GarageArt.PanelY - PopupAnchorY) * k;
            float right = PopupAnchorX + (GarageArt.PanelX + panelWidth - 1 - PopupAnchorX) * k;
            float bottom = PopupAnchorY + (GarageArt.PanelY + panelHeight - 1 - PopupAnchorY) * k;
            x = left;
            y = top;
            width = right - left + 1f;
            height = bottom - top + 1f;
        }

        void PlacePopup()
        {
            if (panel == null || _art == null || _art.PanelWidth <= 0) return;

            PopupRect(_popup, _art.PanelWidth, _art.PanelHeight, out float x, out float y,
                      out float width, out float height);

            // the picture keeps its own size and the *transform* is scaled, so the window's lines -
            // children of it - are sampled with it, the way FUN_0005BA9C resamples the whole bitmap
            var rect = (RectTransform)panel.transform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(_art.PanelWidth, _art.PanelHeight);
            rect.localScale = new Vector3(width / _art.PanelWidth, height / _art.PanelHeight, 1f);
        }

        /// <summary>The panel's own size (its picture, 162x107).</summary>
        public int PanelWidth => _art != null ? _art.PanelWidth : 0;

        public int PanelHeight => _art != null ? _art.PanelHeight : 0;

        /// <summary>Rebuilds every layer and line the state changed.</summary>
        public void Refresh()
        {
            if (_art == null || !_art.Built) return;

            panel.texture = _art.ComposePanel(_weapons[0], _weapons[1]).texture;
            panel.gameObject.SetActive(_stage == Stage.Menu || _stage == Stage.Pods);
            PlacePopup();

            RefreshPanelLines();
            RefreshGrid();
            RefreshRows();
            RefreshHighlight();
            RefreshTooltip();
        }

        /// <summary>
        /// With a gamepad connected each stage starts on its first option - row 1 of the menu, the
        /// Left Pod row, or tile 0 of the open grid - so the highlight is there without a press.
        /// True when it selected an option.
        /// </summary>
        public bool PreselectForGamepad()
        {
            if (!Ready) return false;
            if (_stage == Stage.Menu)
            {
                if (_hoveredRow >= 1 && _hoveredRow <= GarageArt.RowCount) return false;
                _hoveredRow = 1;
                _hoveredTile = -1;
                Refresh();
                return true;
            }
            if (_stage == Stage.Pods)
            {
                if (_hoveredRow >= PodFirstRow && _hoveredRow < PodFirstRow + PodRows) return false;
                _hoveredRow = PodFirstRow;
                _hoveredTile = -1;
                Refresh();
                return true;
            }
            if (_hoveredTile >= 0) return false;
            int tiles = TileCount(_stage);
            if (tiles <= 0) return false;
            _hoveredTile = 0;
            Refresh();
            return true;
        }

        /// <summary>
        /// The amber box over the hovered menu row (its band, under the row labels) or the hovered
        /// grid tile (its cell, under the tile labels).
        /// </summary>
        void RefreshHighlight()
        {
            if (_highlight == null) _highlight = new UiHighlightBox();
            if (_art == null || !_art.Built)
            {
                _highlight.Hide();
                return;
            }

            if (_stage == Stage.Menu || _stage == Stage.Pods)
            {
                if (labels == null || _hoveredRow < 1 || _hoveredRow > GarageArt.RowCount)
                {
                    _highlight.Hide();
                    return;
                }

                var firstLabel = rowTexts != null && rowTexts.Length > 0 ? rowTexts[0] : null;
                int top = RowStep * (_hoveredRow - 1);
                _highlight.Show((RectTransform)labels.transform, 0, top, RowWidth, RowHeight,
                                firstLabel != null ? firstLabel.transform : null);
                return;
            }

            if (grid == null || _hoveredTile < 0)
            {
                _highlight.Hide();
                return;
            }

            var kind = _stage == Stage.Weapons ? GarageGrid.Weapons
                     : _stage == Stage.Turbos ? GarageGrid.Turbos
                     : GarageGrid.Systems;
            _art.TileCell(kind, _hoveredTile, out int x, out int y, out int width, out int height);
            if (width <= 0 || height <= 0)
            {
                _highlight.Hide();
                return;
            }

            var before = priceText != null ? priceText.transform
                       : tileTexts != null && tileTexts.Length > 0 && tileTexts[0] != null
                           ? tileTexts[0].transform : null;
            _highlight.Show((RectTransform)grid.transform, x, y, width, height, before);
        }

        /// <summary>
        /// The panel's seven lines, placed in the boxes FUN_0004C9B2 hands its text routine: the cash,
        /// the three systems and the turbo centred in x 15..148, each pod's name centred in its own box
        /// and its rounds right-aligned two rows below (mode 3 at 0x4CBAA).
        /// </summary>
        void RefreshPanelLines()
        {
            int glyph = GlyphHeight(GarageArt.PanelFontId, 6);

            PlaceInPanel(cashText, "Cash: $" + _cash, GarageArt.CashRow, GarageArt.PanelTextLeft,
                  GarageArt.PanelTextRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(leftPodText, GarageArt.PodLabel(_weapons[0]), GarageArt.PodRow,
                  GarageArt.PodBoxLeft, GarageArt.PodBoxRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(leftAmmoText, GarageArt.AmmoLabel(_ammo[0]), GarageArt.AmmoRow,
                  GarageArt.PodBoxLeft, GarageArt.PodBoxRight, glyph, ScreenText.AlignRight);
            PlaceInPanel(rightPodText, GarageArt.PodLabel(_weapons[1]), GarageArt.PodRow,
                  GarageArt.RightPodBoxLeft, GarageArt.RightPodBoxRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(rightAmmoText, GarageArt.AmmoLabel(_ammo[1]), GarageArt.AmmoRow,
                  GarageArt.RightPodBoxLeft, GarageArt.RightPodBoxRight, glyph, ScreenText.AlignRight);
            PlaceInPanel(chargerText, "Charger: " + Fitted(0), GarageArt.SystemRow,
                  GarageArt.PanelTextLeft, GarageArt.PanelTextRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(targetterText, "Targetter: " + Fitted(1), GarageArt.SystemRow + GarageArt.SystemRowStep,
                  GarageArt.PanelTextLeft, GarageArt.PanelTextRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(loaderText, "Loader: " + Fitted(SystemLoader),
                  GarageArt.SystemRow + 2 * GarageArt.SystemRowStep,
                  GarageArt.PanelTextLeft, GarageArt.PanelTextRight, glyph, ScreenText.AlignCentre);
            PlaceInPanel(turboText, "Turbo: " + Garage.Turbos[_turbo].Name, GarageArt.TurboRow,
                  GarageArt.PanelTextLeft, GarageArt.PanelTextRight, glyph, ScreenText.AlignCentre);
        }

        /// <summary>
        /// The grid: every tile's name centred in its cell at the row the loop uses, and the hovered
        /// tile's price ten rows lower in the palette's green (0xFC) or red (0xFD).
        /// </summary>
        void RefreshGrid()
        {
            bool showsGrid = _stage == Stage.Weapons || _stage == Stage.Turbos || _stage == Stage.Systems;
            grid.gameObject.SetActive(showsGrid);

            if (!showsGrid)
            {
                foreach (var label in tileTexts) if (label != null) label.gameObject.SetActive(false);
                if (priceText != null) priceText.gameObject.SetActive(false);
                return;
            }

            var kind = _stage == Stage.Weapons ? GarageGrid.Weapons
                     : _stage == Stage.Turbos ? GarageGrid.Turbos
                     : GarageGrid.Systems;
            var sprite = _art.ComposeGrid(kind, FittedMask);
            grid.texture = sprite.texture;
            GarageArt.PanelOrigin(kind, out int originX, out int originY);
            var rect = (RectTransform)grid.transform;
            rect.anchoredPosition = new Vector2(originX, -originY);
            rect.sizeDelta = new Vector2(sprite.rect.width, sprite.rect.height);

            var names = TileLabels(kind);
            int glyph = GlyphHeight(GarageArt.PanelFontId, 6);
            int nameOffset = GarageArt.NameOffset(kind);

            for (int i = 0; i < tileTexts.Length; i++)
            {
                var label = tileTexts[i];
                if (label == null) continue;

                bool used = i < names.Length && !string.IsNullOrEmpty(names[i]);
                label.gameObject.SetActive(used);
                if (!used) continue;

                _art.TileCell(kind, i, out int x, out int y, out int cellWidth, out _);
                Place(label, names[i], y + nameOffset, x, x + cellWidth - 1, glyph, ScreenText.AlignCentre);
            }

            bool showsPrice = priceText != null && _hoveredTile >= 0 && _hoveredTile < names.Length &&
                              HoveredPrice() > 0;
            if (priceText != null) priceText.gameObject.SetActive(showsPrice);
            if (!showsPrice) return;

            _art.TileCell(kind, _hoveredTile, out int px, out int py, out int pw, out _);
            int price = HoveredPrice();
            Place(priceText, GarageArt.PriceText(price), py + GarageArt.PriceOffset, px, px + pw - 1,
                  GlyphHeight(GarageArt.PriceFontId, 11), ScreenText.AlignCentre);
            priceText.color = Garage.CanAfford(_cash, price)
                ? (Color)_art.PaletteColour(0xFC)
                : _art.PaletteColour(0xFD);
        }

        /// <summary>
        /// The tooltip box above the grid: shown for the hovered item with its description, hidden
        /// on Cancel / Exit and outside the grids.  The box keeps tooltip_box.png's native 162x31
        /// pixels and is centred over the grid, just above its top edge.
        /// </summary>
        void RefreshTooltip()
        {
            if (tooltipBox == null || tooltipText == null) return;

            bool showsGrid = _stage == Stage.Weapons || _stage == Stage.Turbos || _stage == Stage.Systems;
            var kind = _stage == Stage.Weapons ? GarageGrid.Weapons
                     : _stage == Stage.Turbos ? GarageGrid.Turbos
                     : GarageGrid.Systems;
            string description = showsGrid ? TooltipFor(kind, _hoveredTile, Localisation.Language) : null;
            if (string.IsNullOrEmpty(description))
            {
                if (tooltipBox.gameObject.activeSelf) tooltipBox.gameObject.SetActive(false);
                return;
            }

            if (tooltipText.text != description) tooltipText.text = description;

            var box = (RectTransform)tooltipBox.transform;
            float gridWidth = ((RectTransform)grid.transform).sizeDelta.x;
            box.anchoredPosition = new Vector2(Mathf.RoundToInt((gridWidth - TooltipWidth) * 0.5f),
                                               TooltipHeight + TooltipGap);
            if (!tooltipBox.gameObject.activeSelf) tooltipBox.gameObject.SetActive(true);
        }

        /// <summary>The description for a grid tile, or null for Cancel / Exit and invalid tiles.</summary>
        public static string TooltipFor(GarageGrid kind, int tile, int language = 0)
        {
            switch (kind)
            {
                case GarageGrid.Weapons:
                    return tile >= 0 && tile < Garage.Weapons.Length - 1
                        ? Garage.WeaponDescription(tile + 1, language)
                        : null;
                case GarageGrid.Turbos:
                    return tile >= 0 && tile < Garage.Turbos.Length
                        ? Garage.TurboDescription(tile, language)
                        : null;
                default:
                    return tile >= 0 && tile < Systems.Length
                        ? Garage.SystemDescription(tile, language)
                        : null;
            }
        }

        /// <summary>The four buttons' frames and their labels (CNFFONT at row top + 5).</summary>
        void RefreshRows()
        {
            bool showsRows = _stage == Stage.Menu || _stage == Stage.Pods;
            labels.gameObject.SetActive(showsRows);

            var rowText = !showsRows ? null
                : _stage == Stage.Menu
                    ? new[] { Label("BUT1", RowLabel(1)), Label("BUT2", RowLabel(2)),
                              Label("BUT3", RowLabel(3)), Label("BUT4", RowLabel(StartRow)) }
                    : new[] { Label("WEP0", "Load..."), Label("WEP1", "Left Pod"),
                              Label("WEP2", "Right Pod"), Label("REP3", "Ok") };

            if (showsRows) labels.texture = _art.ComposeRowFrames(rowText.Length).texture;

            int glyph = GlyphHeight(GarageArt.LabelFontId, 13);
            for (int i = 0; i < rowTexts.Length; i++)
            {
                var label = rowTexts[i];
                if (label == null) continue;

                bool used = showsRows && i < rowText.Length && !string.IsNullOrEmpty(rowText[i]);
                label.gameObject.SetActive(used);
                if (!used) continue;

                Place(label, rowText[i], GarageArt.RowStep * i + GarageArt.LabelOffset,
                      0, GarageArt.LabelBandWidth - 1, glyph, ScreenText.AlignCentre);
            }

            PlaceHoverPatch(showsRows);
        }

        /// <summary>A label's line, in its parent's own pixels.</summary>
        static void Place(TMP_Text label, string text, int row, int left, int right, int glyphHeight, int mode)
        {
            if (label == null) return;
            label.text = text ?? "";
            ScreenText.Place(label, left, row, right, glyphHeight, mode);
        }

        /// <summary>
        /// A line that belongs to the popup window, so it hangs off the window's rect and grows with it:
        /// the original stamps these lines into the panel's own bitmap, which the popup blits with an
        /// interpolated destination rectangle, so box *and* letters scale together.
        /// </summary>
        void PlaceInPanel(TMP_Text label, string text, int row, int left, int right, int glyphHeight, int mode)
        {
            if (label == null) return;
            if (panel != null && label.transform.parent != panel.transform)
                label.transform.SetParent(panel.transform, false);

            Place(label, text, row, left, right, glyphHeight, mode);
        }

        /// <summary>A font's glyph height, or the fallback when the archive is not readable.</summary>
        static int GlyphHeight(string fontId, int fallback)
        {
            var font = ScreenText.FontOf(fontId);
            return font != null && font.Height > 0 ? font.Height : fallback;
        }

        /// <summary>
        /// The hovered button's interior: the original refills it from GARAGE?A inside the row's own
        /// rectangle (0x4BD66..0x4BD70 hand that sprite to the button routine), so the row is the same
        /// picture without the overlay layer that the rest of the screen has.
        /// </summary>
        void PlaceHoverPatch(bool rowsShowing)
        {
            if (hoverPatch == null) return;

            bool hot = rowsShowing && _hoveredRow >= 1 && _hoveredRow <= GarageArt.RowCount;
            hoverPatch.gameObject.SetActive(hot);
            if (!hot) return;

            int top = GarageArt.RowTop + GarageArt.RowStep * (_hoveredRow - 1);
            var rect = (RectTransform)hoverPatch.transform;
            rect.anchoredPosition = new Vector2(GarageArt.RowX, -top);
            rect.sizeDelta = new Vector2(GarageArt.RowWidth, GarageArt.RowHeight);

            const float pictureWidth = 320f;
            const float pictureHeight = 200f;
            hoverPatch.uvRect = new Rect(GarageArt.RowX / pictureWidth,
                                         (pictureHeight - top - GarageArt.RowHeight) / pictureHeight,
                                         GarageArt.RowWidth / pictureWidth,
                                         GarageArt.RowHeight / pictureHeight);
        }

        string Label(string tag, string fallback)
        {
            string text = _art.Label(tag);
            return string.IsNullOrEmpty(text) ? fallback : text;
        }

        /// <summary>The panel's word for a system slot: the "Fitted"/"Not Fitted" the image's strings hold (0x4CD0B, 0x4CD16).</summary>
        string Fitted(int system) => _fitted[system] ? "Fitted" : "Not Fitted";

        /// <summary>
        /// The systems mask the grid's fitted marks are drawn from: the original's [0x4C466], one bit
        /// per system in the same order as the cells (0x4C2A7 shifts it one bit per mark).
        /// </summary>
        public int FittedMask
        {
            get
            {
                int mask = 0;
                for (int i = 0; i < _fitted.Length; i++)
                    if (_fitted[i]) mask |= 1 << i;
                return mask;
            }
        }

        /// <summary>Whether a system slot has been bought (a bit in the record's +0x46 word).</summary>
        public bool IsFitted(int system) => system >= 0 && system < _fitted.Length && _fitted[system];

        /// <summary>The labels the grid draws: the weapons for sale, then Cancel; the turbos, then Cancel.</summary>
        public static string[] TileLabelsForTest(GarageGrid kind) => TileLabels(kind, "Cancel", "Exit");

        /// <summary>The same labels in the current language (GARAGE.ST's CANC / EXIT).</summary>
        public string[] TileLabels(GarageGrid kind) =>
            TileLabels(kind, Label("CANC", "Cancel"), Label("EXIT", "Exit"));

        static string[] TileLabels(GarageGrid kind, string cancel, string exit)
        {
            if (kind == GarageGrid.Systems)
            {
                // the systems grid's fourth cell is the EXIT tag, not CANC
                var systems = new string[Systems.Length + 1];
                for (int i = 0; i < Systems.Length; i++) systems[i] = Systems[i];
                systems[Systems.Length] = exit;
                return systems;
            }

            if (kind == GarageGrid.Turbos)
            {
                var labels = new string[Garage.Turbos.Length + 1];
                for (int i = 0; i < Garage.Turbos.Length; i++) labels[i] = Garage.Turbos[i].Name.ToUpperInvariant();
                labels[Garage.Turbos.Length] = cancel;
                return labels;
            }

            var weapons = new string[Garage.Weapons.Length];
            for (int i = 1; i < Garage.Weapons.Length; i++) weapons[i - 1] = Garage.Weapons[i].Name.ToUpperInvariant();
            weapons[Garage.Weapons.Length - 1] = cancel;
            return weapons;
        }

        /// <summary>The label the menu row shows: the four rows of the reference frame.</summary>
        public static string RowLabel(int row) =>
            row == 1 ? "Weapons" : row == 2 ? "Turbo" : row == 3 ? "Systems" : row == StartRow ? "Start Race" : null;
    }
}
