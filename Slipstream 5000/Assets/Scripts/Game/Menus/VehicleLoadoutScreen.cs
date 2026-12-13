// The garage - the loadout screen after Choose Track (docs/formats/garage.md).
//
// The original's flow: FUN_000472FB (the hangar menu) draws GARAGEA/GARAGEB, the four rows
// (Weapons / Turbo / Systems / Start Race at y 83/111/139/167, x 13..113) and, through
// FUN_0004BF26 / FUN_0004C9B2, the loadout panel at (137,83) with the cash, the two pods, the three
// systems and the fitted turbo.  The category screens are the three grid panels (GARBOX2/3/4): the
// Weapons row opens a pod first (Left Pod / Right Pod), then the weapon grid; Turbo opens its grid
// directly; Systems' items are not decoded yet, so that row is inert and says so.
//
// The panel's lines are the original's own strings (docs/formats/garage.md section 3), the item
// tables are Garage's, and a hovered tile's price is stamped over it in green when the cash covers it
// and red when it does not.
using System;
using Slipstream.Content;
using UnityEngine;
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

        [Tooltip("The 320x200 rect the screen lives in.")]
        [SerializeField] RectTransform screen;

        GarageArt _art;
        Stage _stage = Stage.Menu;
        RawImage _backdrop;
        RawImage _overlay;
        RawImage _panel;
        RawImage _grid;
        RawImage _labels;

        int _cash = StartCash;
        int _pod;
        int[] _weapons = { -1, -1 };
        int _turbo;
        int _hoveredRow;
        int _hoveredTile = -1;
        float _repeat;

        /// <summary>Raised when Start Race is taken, with the loadout the player has chosen.</summary>
        public event Action<int, int, int> StartRaceRequested;   // weapon left, weapon right, turbo

        public Stage Phase => _stage;
        public int Cash => _cash;
        public int Pod => _pod;
        public int WeaponIn(int pod) => _weapons[Mathf.Clamp(pod, 0, 1)];
        public int Turbo => _turbo;
        public int HoveredRow => _hoveredRow;
        public int HoveredTile => _hoveredTile;
        public bool Visible { get; private set; }
        public bool Ready { get; private set; }
        public string Problem { get; private set; }

        public void Configure(RectTransform screenRect) => screen = screenRect;

        /// <summary>Builds the screen from the user's archive.</summary>
        public bool SetUp()
        {
            Ready = false;
            Problem = null;
            if (screen == null) screen = transform as RectTransform;
            if (screen == null)
            {
                Problem = "the loadout screen has no 320x200 rect";
                return false;
            }

            _art = new GarageArt();
            if (!_art.TryBuild(out ContentProblem problem))
            {
                Problem = problem.ToString();
                return false;
            }

            BuildChildren();
            Ready = true;
            Reset();
            return true;
        }

        void BuildChildren()
        {
            _backdrop = NewRaw("Hangar", _art.Backdrop, 0, 0, 320, 200);
            _overlay = NewRaw("Hangar overlay", _art.Overlay, 0, 0, 320, 200);
            _grid = NewRaw("Grid", null, GarageArt.WeaponGridX, GarageArt.WeaponGridY, 289, 112);
            _panel = NewRaw("Loadout panel", null, GarageArt.PanelX, GarageArt.PanelY,
                            _art.PanelWidth, _art.PanelHeight);
            _labels = NewRaw("Row labels", null, GarageArt.RowX, GarageArt.RowTop,
                             GarageArt.LabelBandWidth, GarageArt.LabelBandHeight);
        }

        void OnDestroy()
        {
            _art?.Release();
        }

        /// <summary>Back to a fresh garage: menu, nothing hovered, the starting loadout.</summary>
        public void Reset()
        {
            _stage = Stage.Menu;
            _cash = StartCash;
            _pod = 0;
            _weapons[0] = -1;
            _weapons[1] = -1;
            _turbo = 0;
            _hoveredRow = 0;
            _hoveredTile = -1;
            _repeat = 0f;
            Refresh();
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            if (screen != null) screen.gameObject.SetActive(visible);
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
        /// One frame.  <paramref name="confirm"/> is the pointer's button: the row or tile under the
        /// pointer is taken, and the click has to be released before the next one counts.
        /// </summary>
        public void Tick(float deltaTime, bool confirm, bool cancel)
        {
            if (_repeat > 0f) _repeat -= deltaTime;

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
                        _stage = Stage.Systems;      // its items are not decoded yet: nothing to buy
                        _hoveredTile = -1;
                        _repeat = RepeatSeconds;
                        break;
                    case StartRow:
                        _repeat = RepeatSeconds;
                        StartRaceRequested?.Invoke(_weapons[0], _weapons[1], _turbo);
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
            else if (_stage == Stage.Systems) _stage = Stage.Menu;

            Refresh();
        }

        void OpenGrid(GarageGrid kind, Stage stage)
        {
            _stage = stage;
            _hoveredTile = -1;
            _repeat = RepeatSeconds;
            GarageArt.PanelOrigin(kind, out int x, out int y);
            var rect = (RectTransform)_grid.transform;
            rect.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>The weapon tile under the pointer, or -1 (the last tile is Cancel).</summary>
        int TileAt(float x, float y)
        {
            if (_stage != Stage.Weapons && _stage != Stage.Turbos) return -1;

            var kind = _stage == Stage.Weapons ? GarageGrid.Weapons : GarageGrid.Turbos;
            GarageArt.PanelOrigin(kind, out int originX, out int originY);
            int count = kind == GarageGrid.Weapons ? Garage.Weapons.Length - 1 : Garage.Turbos.Length + 1;

            for (int i = 0; i < count; i++)
            {
                _art.GridCell(kind, i, out int cx, out int cy, out int cw, out int ch);
                float left = originX + cx;
                float top = originY + cy;
                if (x >= left && x <= left + cw && y >= top && y <= top + ch) return i;
            }

            return -1;
        }

        void BuyWeapon()
        {
            // the grid lists the eleven weapons for sale (Blaster is the pod's own) plus Cancel
            int tile = _hoveredTile;
            if (tile < 0 || tile >= Garage.Weapons.Length - 1) { _stage = Stage.Menu; return; }

            var weapon = Garage.Weapons[tile + 1];
            int price = weapon.PriceForSlot(_pod);
            if (!Garage.CanAfford(_cash, price)) return;

            _cash -= price;
            _weapons[_pod] = tile + 1;
            _stage = Stage.Menu;
        }

        void BuyTurbo()
        {
            int tile = _hoveredTile;
            if (tile < 0 || tile >= Garage.Turbos.Length) { _stage = Stage.Menu; return; }

            int price = Garage.Turbos[tile].Price;
            if (!Garage.CanAfford(_cash, price)) return;

            _cash -= price;
            _turbo = tile;
            _stage = Stage.Menu;
        }

        /// <summary>The price the hovered weapon tile would charge in the open pod.</summary>
        public int HoveredPrice()
        {
            if (_stage == Stage.Weapons && _hoveredTile >= 0 && _hoveredTile < Garage.Weapons.Length - 1)
                return Garage.Weapons[_hoveredTile + 1].PriceForSlot(_pod);
            if (_stage == Stage.Turbos && _hoveredTile >= 0 && _hoveredTile < Garage.Turbos.Length)
                return Garage.Turbos[_hoveredTile].Price;
            return 0;
        }

        /// <summary>Rebuilds every layer the state changed.</summary>
        public void Refresh()
        {
            if (_art == null || !_art.Built) return;

            string left = _weapons[0] >= 0 ? Garage.WeaponName(_weapons[0]) : "Empty";
            string right = _weapons[1] >= 0 ? Garage.WeaponName(_weapons[1]) : "Empty";
            string fitted = "Not Fitted";

            _panel.texture = _art.ComposePanel("Cash: $" + _cash, left, right, "Charger: " + fitted,
                                               "Targetter: " + fitted, "Loader: " + fitted,
                                               "Turbo: " + Garage.Turbos[_turbo].Name).texture;
            _panel.gameObject.SetActive(_stage == Stage.Menu || _stage == Stage.Pods);

            bool grid = _stage == Stage.Weapons || _stage == Stage.Turbos;
            _grid.gameObject.SetActive(grid);
            if (grid)
            {
                var kind = _stage == Stage.Weapons ? GarageGrid.Weapons : GarageGrid.Turbos;
                var sprites = TileLabels(kind);
                int price = HoveredPrice();
                var composed = _art.ComposeGrid(kind, sprites, _hoveredTile, price, _cash);
                _grid.texture = composed.texture;
                var rect = (RectTransform)_grid.transform;
                rect.sizeDelta = new Vector2(composed.rect.width, composed.rect.height);
            }

            bool rows = _stage == Stage.Menu || _stage == Stage.Pods;
            _labels.gameObject.SetActive(rows);
            if (rows)
            {
                var labels = _stage == Stage.Menu
                    ? new[] { Label("BUT1", RowLabel(1)), Label("BUT2", RowLabel(2)),
                              Label("BUT3", RowLabel(3)), Label("BUT4", RowLabel(StartRow)) }
                    : new[] { Label("WEP0", "Load..."), Label("WEP1", "Left Pod"),
                              Label("WEP2", "Right Pod"), Label("REP3", "Ok") };
                _labels.texture = _art.ComposeRows(labels, _hoveredRow).texture;
            }
        }

        string Label(string tag, string fallback)
        {
            string text = _art.Label(tag);
            return string.IsNullOrEmpty(text) ? fallback : text;
        }

        /// <summary>The labels the grid draws: the weapons for sale, then Cancel; the turbos, then Cancel.</summary>
        public static string[] TileLabelsForTest(GarageGrid kind) => TileLabels(kind);

        static string[] TileLabels(GarageGrid kind)
        {
            if (kind == GarageGrid.Turbos)
            {
                var labels = new string[Garage.Turbos.Length + 1];
                for (int i = 0; i < Garage.Turbos.Length; i++) labels[i] = Garage.Turbos[i].Name.ToUpperInvariant();
                labels[Garage.Turbos.Length] = "Cancel";
                return labels;
            }

            var weapons = new string[Garage.Weapons.Length];
            for (int i = 1; i < Garage.Weapons.Length; i++) weapons[i - 1] = Garage.Weapons[i].Name.ToUpperInvariant();
            weapons[Garage.Weapons.Length - 1] = "Cancel";
            return weapons;
        }

        /// <summary>The label the menu row shows: the four rows of the reference frame.</summary>
        public static string RowLabel(int row) =>
            row == 1 ? "Weapons" : row == 2 ? "Turbo" : row == 3 ? "Systems" : row == StartRow ? "Start Race" : null;

        RawImage NewRaw(string name, Sprite sprite, int x, int y, int width, int height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(screen, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);

            var image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = sprite != null ? sprite.texture : null;
            return image;
        }
    }
}
