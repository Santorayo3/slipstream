// The race HUD: every value comes from the simulation state, never from a parallel calculation
// (docs/unity-plan.md Step 3's exit criterion).
//
// PROTOTYPE (docs/unity-plan.md Step 3 table): the *values* are the state's, but the layout - which
// elements exist, the fonts, the positions - is not read from the original yet.  The original draws the
// race screen from its own .SPR/.FNT assets at coordinates its code computes (speed, lap clock, lap,
// rank, the damage bars, the minimap, the rear-view mirror, the cockpit dashboard); the routine that
// draws them is the next thing to read, and this file is then rewritten around it.
//
// Fields shown today: speed (the entity's own speed word), lap and lap time (driver record +0x20/+0x0E),
// the total time (+0x12), the rank (+0x24), the two damage fields (+0x2A/+0x2E) and the countdown
// ([0x54408]).  While the state is a captured trace the HUD says so - it is measured state, not a
// simulation.
using Slipstream.Sim;
using TMPro;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race HUD")]
    [DisallowMultipleComponent]
    public sealed class RaceHud : MonoBehaviour
    {
        static readonly Color SpeedColor = new Color(0.35f, 1f, 0.35f);
        static readonly Color ClockColor = new Color(1f, 0.95f, 0.35f);
        static readonly Color RankColor = new Color(1f, 0.25f, 0.2f);
        static readonly Color DamageColor = new Color(0.85f, 0.85f, 0.85f);

        [SerializeField] RaceSession session;
        [SerializeField] TextMeshProUGUI speedLabel;
        [SerializeField] TextMeshProUGUI clockLabel;
        [SerializeField] TextMeshProUGUI lapLabel;
        [SerializeField] TextMeshProUGUI rankLabel;
        [SerializeField] TextMeshProUGUI engineLabel;
        [SerializeField] TextMeshProUGUI controlLabel;
        [SerializeField] TextMeshProUGUI statusLabel;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        void Awake()
        {
            if (speedLabel == null)
                speedLabel = CreateLabel("Speed", new Vector2(8f, -6f), 20f, TextAlignmentOptions.TopLeft, SpeedColor);
            if (clockLabel == null)
                clockLabel = CreateLabel("Clock", new Vector2(-8f, -6f), 14f, TextAlignmentOptions.TopRight, ClockColor);
            if (lapLabel == null)
                lapLabel = CreateLabel("Lap", new Vector2(-8f, -24f), 14f, TextAlignmentOptions.TopRight, ClockColor);
            if (rankLabel == null)
                rankLabel = CreateLabel("Rank", new Vector2(-8f, -42f), 24f, TextAlignmentOptions.TopRight, RankColor);
            if (engineLabel == null)
                engineLabel = CreateLabel("Engine damage", new Vector2(8f, 20f), 10f, TextAlignmentOptions.BottomLeft,
                                          DamageColor);
            if (controlLabel == null)
                controlLabel = CreateLabel("Control damage", new Vector2(-8f, 20f), 10f,
                                           TextAlignmentOptions.BottomRight, DamageColor);
            if (statusLabel == null)
                statusLabel = CreateLabel("Status", new Vector2(8f, 6f), 8f, TextAlignmentOptions.BottomLeft,
                                          new Color(0.75f, 0.85f, 1f));
        }

        void Update()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null || session.State == null)
            {
                if (statusLabel != null) statusLabel.text = "no race state";
                return;
            }

            RaceState state = session.State;
            var drivers = state.Drivers;
            int player = RaceSimulation.PlayerRecord;

            // the original shows whole km/h; the speed word is 16.16
            speedLabel.text = Mathf.RoundToInt(session.PlayerSpeed / 65536f * 100f) + "km/h";
            clockLabel.text = Clock(drivers.LapMs(player));
            lapLabel.text = "LAP " + drivers.Lap(player);
            rankLabel.text = Ordinal(drivers.Rank(player));
            engineLabel.text = "ENGINE DAMAGE\n" + Bar(drivers.EngineDamage(player));
            controlLabel.text = "CONTROL DAMAGE\n" + Bar(drivers.ControlDamage(player));

            string status = "P" + state.Phase.ToString("x2") + "  TRACK " + state.Track + "  SLOT 0x" +
                            drivers.Slot(player).ToString("x3") + "  TOTAL " + Clock(drivers.TotalMs(player)) +
                            (state.Countdown != 0 ? "  START " + state.Countdown : "");
            if (session.IsTrace) status += "  (measured trace)";
            if (!string.IsNullOrEmpty(session.Status)) status += "  " + session.Status;
            statusLabel.text = status;
        }

        /// <summary>"0'17&quot;57": minutes, seconds and hundredths, the original's own format.</summary>
        static string Clock(uint ms) =>
            (ms / 60000u) + "'" + ((ms / 1000u) % 60u).ToString("00") + "\"" + ((ms % 1000u) / 10u).ToString("00");

        static string Ordinal(int rank)
        {
            switch (rank % 100)
            {
                case 11:
                case 12:
                case 13:
                    return rank + "TH";
            }
            switch (rank % 10)
            {
                case 1: return rank + "ST";
                case 2: return rank + "ND";
                case 3: return rank + "RD";
                default: return rank + "TH";
            }
        }

        /// <summary>A ten-cell damage bar, 0..100 of the 16.16 damage field.</summary>
        static string Bar(int damage)
        {
            int cells = Mathf.Clamp(Mathf.RoundToInt(damage / 65536f / 10f), 0, 10);
            var text = new System.Text.StringBuilder(10);
            for (int i = 0; i < 10; i++) text.Append(i < cells ? '#' : '-');
            return text.ToString();
        }

        TextMeshProUGUI CreateLabel(string labelName, Vector2 position, float size, TextAlignmentOptions alignment,
                                    Color color)
        {
            var go = new GameObject(labelName, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            bool right = alignment == TextAlignmentOptions.TopRight || alignment == TextAlignmentOptions.BottomRight;
            bool bottom = alignment == TextAlignmentOptions.BottomLeft || alignment == TextAlignmentOptions.BottomRight;
            rect.anchorMin = new Vector2(right ? 1f : 0f, bottom ? 0f : 1f);
            rect.anchorMax = rect.anchorMin;
            rect.pivot = new Vector2(right ? 1f : 0f, bottom ? 0f : 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(240f, 60f);

            var text = go.GetComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.text = "";
            return text;
        }
    }
}
