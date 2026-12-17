// The control map (docs/unity-plan.md section 6): the defaults are the original's own keys, every
// action the router reads exists in the asset, and a rebind survives the round trip through the
// asset's binding overrides.
using System.IO;
using NUnit.Framework;
using Slipstream.Game;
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
        public void TheMouseAndViewActionsAreBound()
        {
            InputActionMap race = Race(Load());
            Assert.AreEqual("<Mouse>/position", PathOf(race.FindAction(InputRouter.ActionPoint), "<Mouse>/position"));
            Assert.AreEqual("<Mouse>/leftButton", PathOf(race.FindAction(InputRouter.ActionClick), "<Mouse>/leftButton"));
            Assert.AreEqual("<Mouse>/delta", PathOf(race.FindAction(InputRouter.ActionMouseDelta), "<Mouse>/delta"));
            // the race screen's view keys: ';' picks the cockpit, ','/'.' cycle it (0x43EA3)
            Assert.AreEqual("<Keyboard>/semicolon",
                            PathOf(race.FindAction(InputRouter.ActionCockpitView), "<Keyboard>/semicolon"));
            Assert.AreEqual("<Keyboard>/comma", PathOf(race.FindAction(InputRouter.ActionCycleView), "<Keyboard>/comma"));
            Assert.AreEqual("<Keyboard>/period", PathOf(race.FindAction(InputRouter.ActionCycleView), "<Keyboard>/period"));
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
