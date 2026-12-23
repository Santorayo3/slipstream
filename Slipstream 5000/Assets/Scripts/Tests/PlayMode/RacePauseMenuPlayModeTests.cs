using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The pause popup's uGUI rows: the inclusive hit test lights one body (0x14 -> 0xFD) and each
    /// row's Button invokes the original action, with an empty confirm continuing like EAX == 0 at
    /// 0x58FF9.
    /// </summary>
    public class RacePauseMenuPlayModeTests
    {
        [UnityTest]
        public IEnumerator RowsHighlightAndRaiseTheirOriginalActions()
        {
            var root = new GameObject("pause menu test", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var screenGo = new GameObject("Screen", typeof(RectTransform));
            screenGo.transform.SetParent(root.transform, false);
            var screen = (RectTransform)screenGo.transform;
            screen.sizeDelta = new Vector2(320f, 200f);

            var rows = new RacePauseMenu.Row[RacePauseMenu.Rects.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                int[] rect = RacePauseMenu.Rects[i];
                var rowGo = new GameObject("Row " + (i + 1), typeof(RectTransform));
                rowGo.transform.SetParent(screen, false);
                var rowRect = (RectTransform)rowGo.transform;
                rowRect.anchorMin = rowRect.anchorMax = new Vector2(0f, 1f);
                rowRect.pivot = new Vector2(0f, 1f);
                rowRect.anchoredPosition = new Vector2(rect[0], -rect[1]);
                rowRect.sizeDelta = new Vector2(rect[2] - rect[0] + 1f, rect[3] - rect[1] + 1f);

                var button = rowGo.AddComponent<Button>();
                var bodyGo = new GameObject("Body", typeof(RectTransform));
                bodyGo.transform.SetParent(rowRect, false);
                var body = bodyGo.AddComponent<Image>();
                var labelGo = new GameObject("Label", typeof(RectTransform));
                labelGo.transform.SetParent(rowRect, false);
                var label = labelGo.AddComponent<TextMeshProUGUI>();

                rows[i] = new RacePauseMenu.Row { button = button, body = body, label = label };
            }

            var menu = root.AddComponent<RacePauseMenu>();
            menu.Configure(screen, rows);
            menu.PollInput = false;
            root.SetActive(true);
            if (!menu.Ready) Assert.IsTrue(menu.SetUp(), menu.Problem);
            Assert.IsFalse(menu.IsOpen, "the popup starts hidden");
            Assert.IsFalse(root.GetComponent<Canvas>().enabled, "Awake hides the popup canvas");

            string action = null;
            menu.ContinueRequested += () => action = "continue";
            menu.ConfigurationRequested += () => action = "configuration";
            menu.QuitRaceRequested += () => action = "quit";
            menu.ExitToDesktopRequested += () => action = "exit";

            menu.Open();
            Assert.IsTrue(menu.IsOpen);
            Assert.IsTrue(root.GetComponent<Canvas>().enabled);
            Assert.AreEqual("Continue Race", menu.LabelText(0));
            Assert.AreEqual("Configuration", menu.LabelText(1));
            Assert.AreEqual("Quit Race", menu.LabelText(2));
            Assert.AreEqual("Exit To Dos", menu.LabelText(3));
            var firstLabel = (RectTransform)rows[0].label.transform;
            Assert.AreEqual(new Vector2(0f, -3f), firstLabel.anchoredPosition,
                            "the label box is row-local, centred vertically in the 15-row button");
            Assert.AreEqual(new Vector2(120f, 8f), firstLabel.sizeDelta);
            var thirdLabel = (RectTransform)rows[2].label.transform;
            Assert.AreEqual(new Vector2(0f, -2f), thirdLabel.anchoredPosition,
                            "the 14-row row centres the same 9-row pitch at row-local y 2");

            menu.Point(160f, 46f);
            Assert.AreEqual(1, menu.HoveredRow);
            Assert.Greater(rows[0].body.color.r, 0.9f, "hovered row uses palette 0xFD (red)");
            Assert.Less(rows[0].body.color.g, 0.1f);

            menu.Point(160f, 120f);
            Assert.AreEqual(0, menu.HoveredRow);
            Assert.Less(rows[0].body.color.r, 0.5f, "unhovered row returns to palette 0x14 (grey)");

            menu.Point(160f, 64f);
            menu.ConfirmHovered();
            Assert.AreEqual("configuration", action);

            menu.Point(160f, 83f);
            menu.ConfirmHovered();
            Assert.AreEqual("quit", action);

            menu.Point(160f, 100f);
            menu.ConfirmHovered();
            Assert.AreEqual("exit", action);

            menu.Point(10f, 10f);
            action = null;
            menu.ConfirmHovered();
            Assert.AreEqual("continue", action, "an empty confirm falls through to Continue at 0x58FF9");

            menu.Close();
            Assert.IsFalse(menu.IsOpen);
            Assert.IsFalse(root.GetComponent<Canvas>().enabled);

            Object.Destroy(root);
            yield return null;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what, float seconds = 4f)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("timed out waiting for " + what);
        }

        readonly System.Collections.Generic.List<InputDevice> _disabled = new System.Collections.Generic.List<InputDevice>();
        Gamepad _gamepad;
        GameObject _root;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_gamepad != null && _gamepad.added) InputSystem.RemoveDevice(_gamepad);
            _gamepad = null;
            foreach (var device in _disabled)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabled.Clear();
            if (_root != null) Object.Destroy(_root);
            _root = null;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheRunningRaceLocksThePointerAndThePausePopupReleasesIt()
        {
            // The running race hides and locks the OS pointer; the pause popup is mouse-driven,
            // so opening it (Escape / OpenPauseMenu) shows and unlocks the pointer, and resuming
            // locks it again; destroying the race scene restores the pointer.
            var go = new GameObject("race cursor test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", false);
            session.ConfigureSource(RaceBootMode.Practice, false);
            go.SetActive(true);
            yield return null;                                   // the session's Update applies the state

            Assert.IsNotNull(session.State, "the trace gave the session a race state");
            Assert.AreEqual(CursorLockMode.Locked, Cursor.lockState, "a running race locks the pointer");
            Assert.IsFalse(Cursor.visible, "a running race hides the pointer");

            session.OpenPauseMenu();
            Assert.IsTrue(session.Paused);
            Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "the pause popup shows an unlocked pointer");
            Assert.IsTrue(Cursor.visible);

            session.ClosePauseMenu();
            Assert.IsFalse(session.Paused);
            Assert.AreEqual(CursorLockMode.Locked, Cursor.lockState, "resuming locks the pointer again");
            Assert.IsFalse(Cursor.visible);

            _root = go;
            Object.Destroy(go);
            yield return null;
            Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "leaving the race restores the pointer");
            Assert.IsTrue(Cursor.visible);
            _root = null;
        }

        [UnityTest]
        public IEnumerator TheGamepadNavigatesTheRowsAndSelectsTheHighlightedOne()
        {
            var root = _root = new GameObject("pause menu gamepad test", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var screenGo = new GameObject("Screen", typeof(RectTransform));
            screenGo.transform.SetParent(root.transform, false);
            var screen = (RectTransform)screenGo.transform;
            screen.sizeDelta = new Vector2(320f, 200f);

            var rows = new RacePauseMenu.Row[RacePauseMenu.Rects.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                int[] rect = RacePauseMenu.Rects[i];
                var rowGo = new GameObject("Row " + (i + 1), typeof(RectTransform));
                rowGo.transform.SetParent(screen, false);
                var rowRect = (RectTransform)rowGo.transform;
                rowRect.anchorMin = rowRect.anchorMax = new Vector2(0f, 1f);
                rowRect.pivot = new Vector2(0f, 1f);
                rowRect.anchoredPosition = new Vector2(rect[0], -rect[1]);
                rowRect.sizeDelta = new Vector2(rect[2] - rect[0] + 1f, rect[3] - rect[1] + 1f);

                var button = rowGo.AddComponent<Button>();
                var bodyGo = new GameObject("Body", typeof(RectTransform));
                bodyGo.transform.SetParent(rowRect, false);
                var body = bodyGo.AddComponent<Image>();
                var labelGo = new GameObject("Label", typeof(RectTransform));
                labelGo.transform.SetParent(rowRect, false);
                var label = labelGo.AddComponent<TextMeshProUGUI>();
                rows[i] = new RacePauseMenu.Row { button = button, body = body, label = label };
            }

            var menu = root.AddComponent<RacePauseMenu>();
            menu.Configure(screen, rows);
            menu.PollInput = true;
            root.SetActive(true);
            if (!menu.Ready) Assert.IsTrue(menu.SetUp(), menu.Problem);

            string action = null;
            menu.ContinueRequested += () => action = "continue";
            menu.ConfigurationRequested += () => action = "configuration";
            menu.QuitRaceRequested += () => action = "quit";
            menu.ExitToDesktopRequested += () => action = "exit";

            foreach (var device in InputSystem.devices)
                if ((device is Mouse || device is Gamepad) && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            _gamepad = InputSystem.AddDevice<Gamepad>();
            yield return null;

            menu.Open();
            yield return null;

            // With the gamepad connected the popup pre-selects Continue Race (row 1).
            yield return WaitUntil(() => menu.HoveredRow == 1, "the gamepad to pre-select Continue Race");

            var row = rows[0].button.transform;
            var rowLabel = rows[0].label.transform;
            Assert.IsTrue(menu.Highlight.Visible, "the box marks the pre-selected row");
            Assert.AreSame(row, menu.Highlight.Image.transform.parent,
                           "the box is a child of the row, over its body");
            Assert.Less(menu.Highlight.Image.transform.GetSiblingIndex(), rowLabel.GetSiblingIndex(),
                        "the box draws below the row's label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)menu.Highlight.Image.color);
            Assert.AreEqual(new Vector2(120f, 15f), menu.Highlight.Image.rectTransform.sizeDelta);

            // Down moves to Configuration (row 2) and Up comes back to Continue Race.
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => menu.HoveredRow == 2, "down to row 2");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return WaitUntil(() => menu.HoveredRow == 1, "up to row 1");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;

            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.West));
            yield return WaitUntil(() => action == "continue", "the face button to select Continue Race");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;

            // East is the Escape key's job in the pause: it leaves the popup (Continue Race).
            action = null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => action == "continue", "East to leave the pause menu");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
        }
    }
}
