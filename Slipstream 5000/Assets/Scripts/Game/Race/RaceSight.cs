// The weapon sight, transcribed from the view layer's own code (docs/race-screen.md section 7.3).
//
// The cockpit view (FUN_00044AF6) calls FUN_000522C0 once per frame (0x44B22) - and it is the
// routine's only caller: the other view routines (chase, TV, external, rear, finished position)
// never draw the sight, so the sight belongs to the cockpit view.  The attract race never enters
// it: its opening view 0 switches to TV while [0x54410] is set (0x44C2D) and FUN_00043EA3 cycles
// TV / external every 15 s (0x43FDE..0x4400A).
//   * it reads the vehicle block's weapon type (entity +0x74): 0 = the fixed blaster, 1 and 2 = the
//     two slots, and 3 (Turbo) returns before anything is drawn, so a turbo carries no sight;
//   * it reads the target handle `word[vehicle + 0x1C]` (entity +0x7C) and calls FUN_0005C234,
//     which returns when the weapon record's +0x2C is zero (Smoker and Mini Mines carry no sight),
//     and otherwise draws
//       - FUN_0005C28B: NSIGHT.SPR (29x23) with its top-left at the projection centre minus
//         (0xE, 0xB) (0x5C294/0x5C297), i.e. centred on the point the view looks down, and
//       - FUN_0005C25B when the target is not 0: TSIGHT0/TSIGHT1.SPR (13x13) with its top-left at
//         the target's projected pixel minus (6,6) (0x5C272/0x5C275), skipped when FUN_0001A6BF
//         reports the point off screen (its carry).  The sprite alternates between the two every
//         race-loop frame ([0x5BFC1] ^= 1 at 0x58B1C, read at 0x5C278).
//
// The target handle is **the original's own verdict**, not a second estimate: the vehicle update
// fn_00050dd5 runs the aim scan FUN_000140BF every frame (a narrow cone about the craft's forward
// axis - the weapon record's +0x2C is the cone's half-angle, 0x145 = 1.79 degrees, doubled when
// word[vehicle + 0x46] has bit 1) and writes the nearest craft it would hit to word[vehicle + 0x1C]
// (0x510C7), or 0 when nothing is in the sight (0x5108C).  That word is part of the simulation state
// the machine hands over (entity +0x7C), so this component reads it instead of repeating the scan -
// the scan belongs to the gameplay code, the sprite belongs here.
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race sight")]
    [DisallowMultipleComponent]
    public sealed class RaceSight : MonoBehaviour
    {
        // ---- the sprites and their blit offsets --------------------------------------------------

        /// <summary>NSIGHT.SPR's header: 29x23, transparent index 0.</summary>
        public const int SightWidth = 29, SightHeight = 23;

        /// <summary>TSIGHT0.SPR / TSIGHT1.SPR: 13x13, transparent index 0.</summary>
        public const int LockWidth = 13, LockHeight = 13;

        /// <summary>0x5C294/0x5C297: the neutral sight's top-left is the centre minus (0xE, 0xB).</summary>
        public const int SightLeft = 0xE, SightAbove = 0xB;

        /// <summary>0x5C272/0x5C275: the lock's top-left is the target's pixel minus (6, 6).</summary>
        public const int LockOffset = 6;

        /// <summary>The two sprites [0x43211] and [0x43213], indexed by the blink flag [0x5BFC1].</summary>
        public static readonly string[] LockSprites = { "tsight0.spr", "tsight1.spr" };

        public const string SightSprite = "nsight.spr";

        /// <summary>0x522C0: a weapon of type 3 is the turbo, and the routine returns before drawing.</summary>
        public const int TurboWeaponType = 3;

        [SerializeField] RaceSession session;

        [Tooltip("The camera whose view the sight is drawn in; its view centre is the sight's centre.")]
        [SerializeField] Camera view;

        [Tooltip("Which player's sight this is: 1, or 2 for the split screen's lower view.")]
        [SerializeField] int player = 1;

        [Tooltip("The neutral sight (NSIGHT.SPR, 29x23).")]
        [SerializeField] Image sight;

        [Tooltip("The lock (TSIGHT0/TSIGHT1.SPR, 13x13), shown on the target's own pixel.")]
        [SerializeField] Image target;

        [Tooltip("The race palette the sight sprites resolve through; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        int _blink;
        int _lockSprite = -1;
        float _blinkClock;
        RaceCamera _viewCamera;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public Camera View
        {
            get => view;
            set => view = value;
        }

        /// <summary>1 = player 1's sight, 2 = player 2's (the split screen's second HUD).</summary>
        public int Player
        {
            get => player;
            set => player = value;
        }

        public Image Sight
        {
            get => sight;
            set => sight = value;
        }

        public Image Target
        {
            get => target;
            set => target = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        /// <summary>The blink flag [0x5BFC1]: 0 shows TSIGHT0, 1 shows TSIGHT1.</summary>
        public int Blink => _blink;

        /// <summary>
        /// 0x44B22: FUN_000522C0 has one caller, the cockpit view routine FUN_00044AF1 (the view
        /// table's row 3), so only the cockpit view draws the neutral sight and the target lock.
        /// The chase, TV, external, rear and finished-position routines never call it, which is why
        /// the attract race shows neither (docs/race-screen.md section 7.3).
        /// </summary>
        public static bool ShowsSight(RaceViewMode viewMode) => viewMode == RaceViewMode.Cockpit;

        // ---------------------------------------------------------------- the frame

        /// <summary>
        /// The view in effect, from the camera's own <see cref="RaceCamera"/> (the machine's view
        /// word 0x42DAE/0x42DB0).  With no RaceCamera on the view the sight keeps drawing: without a
        /// view there is nothing to gate on, and the scene's serialized mode is the cockpit.
        /// </summary>
        RaceViewMode CurrentView()
        {
            RaceCamera raceCamera = ViewCamera();
            return raceCamera != null ? raceCamera.Mode : RaceViewMode.Cockpit;
        }

        RaceCamera ViewCamera()
        {
            if (view == null) return null;
            if (_viewCamera == null || _viewCamera.gameObject != view.gameObject)
                _viewCamera = view.GetComponent<RaceCamera>();
            return _viewCamera;
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (view == null) view = Camera.main;
            if (session == null || session.State == null) return;

            RaceState state = session.State;

            // [0x5BFC1] ^= 1 once per race-loop frame (0x58B1C): the loop flips the flag whether or
            // not the sight is drawn, so it runs before the view gate.  FrameDelta is that frame's
            // length.
            _blinkClock += Time.unscaledDeltaTime * 1000f;
            float interval = Mathf.Max(1f, state.FrameDelta);
            if (_blinkClock >= interval)
            {
                _blinkClock -= interval;
                _blink ^= 1;
            }

            // 0x44B22: FUN_000522C0 is called from the cockpit view routine alone, so the sight is
            // drawn in the cockpit view and in no other - not over the chase, TV, external, rear or
            // finished-position cameras, and not during the attract race (which cycles TV and the
            // external camera and never selects the cockpit).
            if (!ShowsSight(CurrentView()))
            {
                Show(sight, false);
                Show(target, false);
                return;
            }

            int owner = session.PlayerEntityOf(player);
            if (owner < 0)
            {
                Show(sight, false);
                Show(target, false);
                return;
            }

            // 0x522C0: the type picks the weapon id, a turbo leaves before anything is drawn, and
            // FUN_0005C234 returns when the record's +0x2C is zero (Smoker, Mini Mines: no sight)
            int weapon = WeaponId(state, owner);
            bool armed = weapon >= 0 && HasSight(weapon);
            Show(sight, armed);
            // FUN_0005C28B: the neutral sight is blitted at the projection centre minus (0xE, 0xB).
            // FUN_00018BAD hands that routine [0x1814C]/[0x18150] - the centre of the view the race
            // screen projects into - which in the port is the centre of the camera's full or split
            // viewport inside the HUD's 4:3 frame.
            if (armed && view != null)
                Place(sight, SpriteRect(SightWidth, SightHeight, ToPixels(ViewBaseRect().center), SightLeft, SightAbove));

            // FUN_000522C0 hands FUN_0005C234 word[vehicle + 0x1C]; the lock follows that entity.
            // The word is the machine's own aim-scan verdict (entity +0x7C), so nothing is scanned
            // here - only mapped back to the entity record the camera can project.
            int hit = armed ? state.Entities.TargetHandle(owner) : 0;
            int record = hit > 0 ? hit / EntityRecordTable.Stride : -1;
            Vector2 point;
            if (record <= 0 || record >= EntityRecordTable.Records || !state.Entities.Live(record) ||
                !TryProject(RaceSession.WorldOf(state, record), out point))
            {
                Show(target, false);
                return;
            }

            Show(target, true);
            EnsureLockSprite();
            Place(target, SpriteRect(LockWidth, LockHeight, point, LockOffset, LockOffset));
        }

        /// <summary>
        /// The sprite's anchored position: the original blits the bitmap's top-left corner at
        /// (pixel.x - left, pixel.y - above) in screen pixels (y down), and the canvas is the same
        /// 320x200 screen with the column aspect on x and its origin at the bottom-left (RaceHud).
        /// </summary>
        public static Vector2 SpriteRect(int width, int height, Vector2 pixel, int left, int above)
        {
            float x = pixel.x - left;
            float top = pixel.y - above;
            return new Vector2(x * RaceHud.PixelAspect, RaceHud.ScreenHeight - top - height);
        }

        /// <summary>The 320x200 pixel a viewport point falls on (the canvas is 200 rows tall).</summary>
        Vector2 ToPixels(Vector2 viewport)
        {
            RectTransform area = CanvasRect();
            Vector2 size = area != null ? area.rect.size
                                        : new Vector2(RaceHud.ScreenWidth, RaceHud.ScreenHeight);
            return new Vector2(viewport.x * size.x / RaceHud.PixelAspect,
                               RaceHud.ScreenHeight - viewport.y * size.y);
        }

        RectTransform CanvasRect()
        {
            if (sight != null)
            {
                var frame = sight.GetComponentInParent<RaceAspectFrame>();
                if (frame != null) return (RectTransform)frame.transform;
            }
            Canvas canvas = sight != null ? sight.GetComponentInParent<Canvas>() : null;
            if (canvas == null && target != null) canvas = target.GetComponentInParent<Canvas>();
            if (canvas == null) return null;
            canvas = canvas.rootCanvas;
            return (RectTransform)canvas.transform;
        }

        /// <summary>
        /// The camera's full or split viewport inside the race frame, before any 4:3 inset.  The
        /// HUD frame is the whole 4:3 view, so projection points map through this rect.
        /// </summary>
        Rect ViewBaseRect()
        {
            RaceCamera raceCamera = ViewCamera();
            if (raceCamera == null) return new Rect(0f, 0f, 1f, 1f);
            bool split = session != null && session.IsSplitScreen;
            return RaceCamera.ViewportRect(split, raceCamera.Player);
        }

        void Place(Image element, Vector2 anchored)
        {
            if (element == null) return;
            ((RectTransform)element.transform).anchoredPosition = anchored;
        }

        void Show(Image element, bool visible)
        {
            if (element != null && element.enabled != visible) element.enabled = visible;
        }

        void EnsureLockSprite()
        {
            if (target == null) return;
            if (_lockSprite == _blink && target.sprite != null) return;
            Sprite sprite = HudContent.Sprite(LockSprites[_blink], paletteId);
            if (sprite == null) return;
            _lockSprite = _blink;
            target.sprite = sprite;
        }

        bool FourThreeFrame()
        {
            if (sight == null) return false;
            RaceAspectFrame frame = sight.GetComponentInParent<RaceAspectFrame>();
            return frame != null && frame.FourThree;
        }

        /// <summary>
        /// FUN_0001A6BF: the target's pixel in the view, with its carry when the point is off screen.
        /// The pixel is the camera's own projection (the port draws the view with its own camera, so
        /// the lock sits on the craft as it is drawn), expressed in the 320x200 screen the HUD uses.
        /// In the 4:3 frame the camera's viewport maps to the original's 312-column viewport
        /// (columns 4..315); its outer four columns are the black margins the bars cover.
        /// </summary>
        bool TryProject(Vector3 world, out Vector2 pixel)
        {
            pixel = default;
            if (view == null) return false;
            Vector3 point = view.WorldToViewportPoint(world);
            if (point.z <= 0f || point.x < 0f || point.x > 1f || point.y < 0f || point.y > 1f) return false;
            // the camera's viewport point is relative to its own full/split rect; the HUD frame
            // spans the whole 4:3 view the projection maps into
            Rect rect = ViewBaseRect();
            float x = rect.x + point.x * rect.width;
            float y = rect.y + point.y * rect.height;
            if (FourThreeFrame())
            {
                const float columns = RaceResolutionRenderer.ViewportRightColumn -
                                      RaceResolutionRenderer.ViewportLeftColumn + 1f;
                x = (RaceResolutionRenderer.ViewportLeftColumn + x * columns) /
                    RaceResolutionRenderer.ScreenColumns;
            }
            pixel = ToPixels(new Vector2(x, y));
            return true;
        }


        // ---------------------------------------------------------------- the weapon the sight belongs to

        /// <summary>
        /// 0x522C0's id selection: type 0 is the fixed blaster (record 0), types 1 and 2 are the
        /// driver record's two slots (+0x32/+0x36), and type 3 is the turbo, which has no id - the
        /// routine returns before the sight is drawn.  -1 means "draw nothing".
        /// </summary>
        public static int WeaponId(RaceState state, int entity)
        {
            if (state == null || entity < 0) return -1;
            int record = DriverRecordOfEntity(state, entity);
            switch (state.Entities.WeaponType(entity))
            {
                case 1: return state.Drivers.WeaponId(record, 1);
                case 2: return state.Drivers.WeaponId(record, 2);
                case 3: return -1;
                default: return 0;
            }
        }

        /// <summary>
        /// The driver record of the craft at <paramref name="entity"/>: the one whose +0x1A handle
        /// names that entity (the split screen's second player has its own record), the player's
        /// record when none does.
        /// </summary>
        public static int DriverRecordOfEntity(RaceState state, int entity)
        {
            int records = Mathf.Min((int)state.Drivers.Count, DriverRecordTable.MaxRecords);
            for (int r = 0; r < records; r++)
                if (RaceSimulation.EntityIndexOf(state.Drivers.EntityHandle(r)) == entity) return r;
            return RaceSimulation.PlayerRecord;
        }

        /// <summary>
        /// FUN_0005C234's first test: the weapon record's +0x2C is zero for the two weapons that have
        /// no sight at all (Smoker and Mini Mines carry 0, the other ten 0x145 = 1.79 degrees - the
        /// cone FUN_000140BF tests the candidate against).  Read from the user's image, where the
        /// original reads it; with no machine the scene's sprite stays as the placeholder.
        /// </summary>
        bool HasSight(int weapon)
        {
            if (!RaceWeapons.HasName(weapon)) return false;
            OriginalMachine machine = session != null ? session.Machine : null;
            if (machine == null) return true;
            byte[] record = machine.Read(RaceWeapons.SightAngleAddress(weapon), 4);
            if (record == null || record.Length < 4) return true;
            int angle = record[0] | record[1] << 8 | record[2] << 16 | record[3] << 24;
            return RaceWeapons.HasSight(angle);
        }
    }
}
