using System.Collections;
using NUnit.Framework;
using Slipstream.Game;
using TMPro;
using UnityEngine;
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
    }
}
