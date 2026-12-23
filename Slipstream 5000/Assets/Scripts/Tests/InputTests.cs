// The control map (docs/unity-plan.md section 6): the defaults are the original's own keys, every
// action the router reads exists in the asset, and a rebind survives the round trip through the
// asset's binding overrides.
using System.IO;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Slipstream.Tests
{
    public class InputTests
    {
        const string Path = "Resources/InputSystem_Actions.inputactions";

        static InputActionAsset Load()
        {
            string path = System.IO.Path.Combine(Application.dataPath, Path);
            Assert.IsTrue(File.Exists(path), "the input asset is at " + path);
            return InputActionAsset.FromJson(File.ReadAllText(path));
        }

        static InputActionMap Race(InputActionAsset asset)
        {
            InputActionMap map = asset.FindActionMap(InputRouter.MapName, false);
            Assert.IsNotNull(map, "the asset carries the \"" + InputRouter.MapName + "\" map");
            return map;
        }

        static string PositivePart(InputAction action) => PartPath(action, "positive");
        static string NegativePart(InputAction action) => PartPath(action, "negative");

        static string PartPath(InputAction action, string part)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var binding = action.bindings[i];
                // effectivePath, not path: it is the authored control until an override replaces it
                if (binding.isPartOfComposite && binding.name == part) return binding.effectivePath;
            }
            return null;
        }

        static string PathOf(InputAction action, string path)
        {
            for (int i = 0; i < action.bindings.Count; i++)
                if (action.bindings[i].path == path) return action.bindings[i].effectivePath;
            return null;
        }

        [Test]
        public void TheDefaultsAreTheOriginalsKeys()
        {
            // the original's button bits: 0 = throttle (Space), 1 = fire (Alt), 2 = select (Ctrl), and
            // the arrow keys drive the sticky stick at 0x54420/0x54422 (docs/unity-plan.md section 6)
            InputActionMap race = Race(Load());
            Assert.AreEqual("<Keyboard>/space", PathOf(race.FindAction(InputRouter.ActionThrottle), "<Keyboard>/space"));
            Assert.AreEqual("<Keyboard>/leftAlt", PathOf(race.FindAction(InputRouter.ActionFire), "<Keyboard>/leftAlt"));
            Assert.AreEqual("<Keyboard>/leftCtrl",
                            PathOf(race.FindAction(InputRouter.ActionSelectWeapon), "<Keyboard>/leftCtrl"));
            Assert.AreEqual("<Keyboard>/rightArrow",
                            PositivePart(race.FindAction(InputRouter.ActionYaw)));
            Assert.AreEqual("<Keyboard>/leftArrow",
                            NegativePart(race.FindAction(InputRouter.ActionYaw)));
            Assert.AreEqual("<Keyboard>/upArrow",
                            PositivePart(race.FindAction(InputRouter.ActionPitch)));
            Assert.AreEqual("<Keyboard>/downArrow",
                            NegativePart(race.FindAction(InputRouter.ActionPitch)));
        }

        [Test]
        public void EveryActionTheRouterReadsExists()
        {
            InputActionMap race = Race(Load());
            Assert.AreEqual(InputRouter.ActionNames.Length, race.actions.Count,
                            "the map carries exactly the actions the router reads");
            foreach (string name in InputRouter.ActionNames)
                Assert.IsNotNull(race.FindAction(name, false), "the asset carries \"" + name + "\"");
        }

        [Test]
        public void TheKeyboardAxisRamperMatchesFun00059a05()
        {
            // FUN_00059A05: one step of [0x12D70] << 2 per call toward ±0x4000, back to 0
            // when released, clamped at both ends; the negative block runs before the positive.
            uint scale = SimulationClock.DeltaScaleOf(28);   // measured [0x12D70] = 458
            int step = InputAxisRamp.Step(scale);
            Assert.AreEqual(4 * 458, step);
            Assert.AreEqual(0x4000, InputAxisRamp.Step(SimulationClock.DeltaScaleOf(1000)),
                            "the step is capped at the axis full scale");

            int axis = 0;
            InputAxisRamp.Apply(ref axis, step, true, false);
            Assert.AreEqual(-step, axis);
            axis = 1;
            InputAxisRamp.Apply(ref axis, step, true, false);
            Assert.AreEqual(-step, axis, "a positive axis crosses to zero before subtracting the step");
            axis = -0x4000 + 10;
            InputAxisRamp.Apply(ref axis, step, true, false);
            Assert.AreEqual(-0x4000, axis, "the negative extreme clamps");

            axis = 0x4000 - 10;
            InputAxisRamp.Apply(ref axis, step, false, true);
            Assert.AreEqual(0x4000, axis, "the positive extreme clamps");
            axis = -1;
            InputAxisRamp.Apply(ref axis, step, false, true);
            Assert.AreEqual(step, axis, "a negative axis crosses to zero before adding the step");

            axis = -step / 2;
            InputAxisRamp.Apply(ref axis, step, false, false);
            Assert.AreEqual(0, axis, "released: decays toward zero and stops there");
            axis = 0x4000 - 10;
            InputAxisRamp.Apply(ref axis, step, false, false);
            Assert.AreEqual(0x4000 - 10 - step, axis);

            axis = 0;
            InputAxisRamp.Apply(ref axis, step, true, true);
            Assert.AreEqual(step, axis, "both bits: the positive block runs last");
        }

        [Test]
        public void TheMouseAxisMatchesFun00059904Scheme3()
        {
            // FUN_00059904 at 0x5999C..0x599E3: the motion counters (FUN_000200B0's XCHG of
            // [0x1FBC8]/[0x1FBCA]) move axis 1 by dx << 5 and axis 2 by dy << 6, clamped to
            // ±0x4000 as signed 16-bit values; there is no ramp and no return to centre.
            Assert.AreEqual(5, OriginalMouseAxis.YawShift);
            Assert.AreEqual(6, OriginalMouseAxis.PitchShift);
            Assert.AreEqual(32, OriginalMouseAxis.Yaw(0, 1));
            Assert.AreEqual(64, OriginalMouseAxis.Pitch(0, 1));
            Assert.AreEqual(-320, OriginalMouseAxis.Yaw(0, -10));
            Assert.AreEqual(0x4000, OriginalMouseAxis.Yaw(0, 600), "the top clamps");
            Assert.AreEqual(-0x4000, OriginalMouseAxis.Yaw(0, -600), "the bottom clamps");
            Assert.AreEqual(0x4000, OriginalMouseAxis.Pitch(0, 300));
            Assert.AreEqual(-0x4000, OriginalMouseAxis.Pitch(0, -300));
            Assert.AreEqual(320, OriginalMouseAxis.Yaw(320, 0), "a zero count holds the deflection");

            // the original adds into 16-bit registers before the clamp, so the sum wraps first
            Assert.AreEqual(0, OriginalMouseAxis.Yaw(0, 2048), "dx 2048 << 5 wraps the low word to 0");
            Assert.AreEqual(-1536, OriginalMouseAxis.Pitch(0, 1000), "dy 1000 << 6 is 0xFA00 = -1536");
        }

        [Test]
        public void TheMouseSchemePortPreferenceIsInvertedY()
        {
            // Tier B preference for the port's mouse scheme, not the original's own behaviour:
            // the original leaves Y un-inverted (positive dy down); the axis scale is unchanged.
            Assert.IsTrue(InputRouter.InvertMouseY);
        }

        [Test]
        public void TheMouseAndViewActionsAreBound()
        {
            InputActionMap race = Race(Load());
            Assert.AreEqual("<Mouse>/position", PathOf(race.FindAction(InputRouter.ActionPoint), "<Mouse>/position"));
            Assert.AreEqual("<Mouse>/leftButton", PathOf(race.FindAction(InputRouter.ActionClick), "<Mouse>/leftButton"));
            Assert.AreEqual("<Mouse>/delta", PathOf(race.FindAction(InputRouter.ActionMouseDelta), "<Mouse>/delta"));
        }

        [Test]
        public void TheViewKeysAreTheFunctionKeysOfTheTable()
        {
            // 0x42CAB: player 1's column (+0x04) is the scan codes 0x3B..0x3F = F1..F5 and player 2's
            // (+0x06) 0x40..0x44 = F6..F10, one key per row 3..7 - the machine's own selector
            // (FUN_00043EA3) reads them out of its key table, so the presses are delivered as taps
            InputActionMap race = Race(Load());
            RaceViewMode[] rows =
            {
                RaceViewMode.Cockpit, RaceViewMode.Chase, RaceViewMode.Rear,
                RaceViewMode.Television, RaceViewMode.External,
            };
            string[] keys = { "f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9", "f10" };
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.AreEqual(0x3B + i, RaceViews.Player1Scan(rows[i]), "player 1's scan code for " + rows[i]);
                Assert.AreEqual(0x40 + i, RaceViews.Player2Scan(rows[i]), "player 2's scan code for " + rows[i]);
                Assert.AreEqual("<Keyboard>/" + keys[i],
                                PathOf(race.FindAction(RaceViews.ActionFor(1, rows[i])), "<Keyboard>/" + keys[i]));
                Assert.AreEqual("<Keyboard>/" + keys[i + 5],
                                PathOf(race.FindAction(RaceViews.ActionFor(2, rows[i])), "<Keyboard>/" + keys[i + 5]));
            }
            // the F2 row (4 and 8) carries the same key, which is how the table toggles 4 <-> 8
            Assert.AreEqual(RaceViews.Player1Scan(RaceViewMode.Chase), RaceViews.Player1Scan(RaceViewMode.Dropped));
            Assert.AreEqual(RaceViews.Player2Scan(RaceViewMode.Chase), RaceViews.Player2Scan(RaceViewMode.Dropped));
            Assert.AreEqual("Chase Camera", RaceViews.Name(RaceViewMode.Chase));
            Assert.AreEqual("Camera Dropped", RaceViews.Name(RaceViewMode.Dropped));
            Assert.AreEqual("", RaceViews.Name(RaceViewMode.FinishedPosition));
        }

        [Test]
        public void TheFreeCameraMovementKeysAreTheExternalCamerasKeys()
        {
            // FUN_00044FB4 at 0x45061..0x45155 tests the guest's key table with FUN_00020514 (bit 1,
            // the held bit): 0x4E numpad +, 0x4A numpad -, 0x2A left Shift, 0x52 Insert, 0x53 Delete,
            // 0x49 Page Up, 0x51 Page Down.  InputRouter.Held carries them to OriginalMachine.HoldKey
            // (slip_hold_key), so the make/break goes through the machine's keyboard path.
            InputActionMap race = Race(Load());
            (int Scan, string Action, string Path)[] keys =
            {
                (0x4E, InputRouter.ActionFreeZoomIn, "<Keyboard>/numpadPlus"),
                (0x4A, InputRouter.ActionFreeZoomOut, "<Keyboard>/numpadMinus"),
                (0x52, InputRouter.ActionFreeRotateLeft, "<Keyboard>/insert"),
                (0x53, InputRouter.ActionFreeRotateRight, "<Keyboard>/delete"),
                (0x49, InputRouter.ActionFreePitchUp, "<Keyboard>/pageUp"),
                (0x51, InputRouter.ActionFreePitchDown, "<Keyboard>/pageDown"),
                (0x2A, InputRouter.ActionFreeFast, "<Keyboard>/leftShift"),
            };
            Assert.AreEqual(keys.Length, RaceViews.FreeCameraKeys.Length,
                            "the seven keys FUN_00044FB4 reads");
            foreach (var key in keys)
            {
                Assert.AreEqual(key.Path, PathOf(race.FindAction(key.Action), key.Path),
                                key.Action + " is bound to " + key.Path);
                bool paired = false;
                foreach (RaceViews.FreeCameraKey pair in RaceViews.FreeCameraKeys)
                {
                    if (pair.Action != key.Action) continue;
                    Assert.AreEqual(key.Scan, pair.Scan, key.Action + "'s scan code");
                    paired = true;
                }
                Assert.IsTrue(paired, key.Action + " is delivered to the machine");
            }
        }

        [Test]
        public void PlayerTwosKeysAreTheSecondBindingRecord()
        {
            // 0x492CA: mode 0, 0x18 O left, 0x19 P right, 0x10 Q up, 0x1E A down, 0x32 M throttle,
            // 0x2D X fire, 0x2C Z select - the keys FUN_00059869 reads into [0x5442C..0x54430]
            InputActionMap race = Race(Load());
            Assert.AreEqual("<Keyboard>/m", PathOf(race.FindAction(InputRouter.ActionP2Throttle), "<Keyboard>/m"));
            Assert.AreEqual("<Keyboard>/x", PathOf(race.FindAction(InputRouter.ActionP2Fire), "<Keyboard>/x"));
            Assert.AreEqual("<Keyboard>/z",
                            PathOf(race.FindAction(InputRouter.ActionP2SelectWeapon), "<Keyboard>/z"));
            Assert.AreEqual("<Keyboard>/p", PositivePart(race.FindAction(InputRouter.ActionP2Yaw)));
            Assert.AreEqual("<Keyboard>/o", NegativePart(race.FindAction(InputRouter.ActionP2Yaw)));
            Assert.AreEqual("<Keyboard>/q", PositivePart(race.FindAction(InputRouter.ActionP2Pitch)));
            Assert.AreEqual("<Keyboard>/a", NegativePart(race.FindAction(InputRouter.ActionP2Pitch)));
        }

        [Test]
        public void TheAssetKeepsTheUiMapForMenus()
        {
            InputActionAsset asset = Load();
            Assert.IsNotNull(asset.FindActionMap("UI", false), "the template's UI map stays for menus");
        }

        [Test]
        public void ARebindSurvivesTheOverrideRoundTrip()
        {
            // what a settings screen does: rebind, save the asset's json, restore it later.  The
            // override is the binding's own overridePath - the authored path stays as the default a
            // "reset controls" returns to.
            InputActionAsset asset = Load();
            InputAction yaw = Race(asset).FindAction(InputRouter.ActionYaw);
            Assert.AreEqual("<Keyboard>/rightArrow", PositivePart(yaw));
            Assert.IsTrue(string.IsNullOrEmpty(yaw.bindings[1].overridePath), "no override to start with");

            yaw.ApplyBindingOverride(1, "<Keyboard>/l");
            Assert.AreEqual("<Keyboard>/l", yaw.bindings[1].overridePath);

            string json = asset.SaveBindingOverridesAsJson();
            StringAssert.Contains("<Keyboard>/l", json);

            asset.RemoveAllBindingOverrides();
            Assert.IsTrue(string.IsNullOrEmpty(yaw.bindings[1].overridePath),
                          "removing the override restores the default");
            Assert.AreEqual("<Keyboard>/rightArrow", PositivePart(yaw));

            asset.LoadBindingOverridesFromJson(json);
            Assert.AreEqual("<Keyboard>/l", yaw.bindings[1].overridePath, "the saved choice comes back");
        }
    }
}
