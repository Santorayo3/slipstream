// The results screen and the Best Drivers screen, driven on their own rigs: the content loads
// from the user's archive (the shipped RACERES/BESTBACK pictures, the fonts and the string
// tables), the table is filled from driver records and the two buttons raise their actions.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.PlayMode.Tests
{
    public class ResultsPlayModeTests
    {
        static DriverRecordTable Drivers()
        {
            var table = new DriverRecordTable { Count = 3 };
            // an AI winner, the player second, an AI third
            table.SetVehicleType(0, 1);
            table.SetRank(0, 1);
            table.SetTotalMs(0, 48500);
            table.SetFinished(0, true);
            table.Raw[table.OffsetOf(0) + 2] = 2;

            table.SetVehicleType(1, 7);
            table.SetRank(1, 2);
            table.SetTotalMs(1, 52400);
            table.SetBestLapMs(1, 12000);
            table.SetFinished(1, true);

            table.SetVehicleType(2, 4);
            table.SetRank(2, 3);
            table.SetTotalMs(2, 60125);
            table.SetFinished(2, true);
            table.Raw[table.OffsetOf(2) + 2] = 2;
            return table;
        }

        static RectTransform Child(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static RaceResults.Frame Frame(Transform parent, int[] rect, bool clickable)
        {
            var go = Child(parent, "frame");
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(rect[0], -rect[1]);
            rt.sizeDelta = new Vector2(rect[2] - rect[0] + 1f, rect[3] - rect[1] + 1f);

            var body = Child(go, "Body").gameObject.AddComponent<Image>();
            var label = Child(go, "Label").gameObject.AddComponent<TextMeshProUGUI>();
            var frame = new RaceResults.Frame
            {
                body = body,
                label = label,
                edgeTop = Child(go, "Edge Top").gameObject.AddComponent<Image>(),
                edgeLeft = Child(go, "Edge Left").gameObject.AddComponent<Image>(),
                edgeBottom = Child(go, "Edge Bottom").gameObject.AddComponent<Image>(),
                edgeRight = Child(go, "Edge Right").gameObject.AddComponent<Image>(),
            };
            if (clickable) frame.button = go.gameObject.AddComponent<Button>();
            return frame;
        }

        static BestDriversScreen.Frame DriverFrame(Transform parent, int[] rect, bool clickable)
        {
            var go = Child(parent, "frame");
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(rect[0], -rect[1]);
            rt.sizeDelta = new Vector2(rect[2] - rect[0] + 1f, rect[3] - rect[1] + 1f);

            var frame = new BestDriversScreen.Frame
            {
                body = Child(go, "Body").gameObject.AddComponent<Image>(),
                label = Child(go, "Label").gameObject.AddComponent<TextMeshProUGUI>(),
                edgeTop = Child(go, "Edge Top").gameObject.AddComponent<Image>(),
                edgeLeft = Child(go, "Edge Left").gameObject.AddComponent<Image>(),
                edgeBottom = Child(go, "Edge Bottom").gameObject.AddComponent<Image>(),
                edgeRight = Child(go, "Edge Right").gameObject.AddComponent<Image>(),
            };
            if (clickable) frame.button = go.gameObject.AddComponent<Button>();
            return frame;
        }

        [UnityTest]
        public IEnumerator TheResultsScreenFillsTheTableAndTheButtonsConfirm()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
                Assert.Ignore("no content source is available");

            var root = new GameObject("results test", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var screen = Child(root.transform, "Screen");
            screen.anchorMin = screen.anchorMax = new Vector2(0.5f, 0.5f);
            screen.pivot = new Vector2(0.5f, 0.5f);
            screen.sizeDelta = new Vector2(320f, 200f);

            var backdrop = Child(screen, "Background").gameObject.AddComponent<Image>();
            var title = Frame(screen, RaceResultsModel.TitleRect, false);
            var buttons = new[]
            {
                Frame(screen, RaceResultsModel.ButtonRects[0], true),
                Frame(screen, RaceResultsModel.ButtonRects[1], true),
            };
            var rows = new RaceResults.Row[10];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = Child(screen, "Row " + (i + 1));
                rows[i] = new RaceResults.Row
                {
                    root = row.gameObject,
                    rank = Child(row, "Rank").gameObject.AddComponent<TextMeshProUGUI>(),
                    name = Child(row, "Name").gameObject.AddComponent<TextMeshProUGUI>(),
                    time = Child(row, "Time").gameObject.AddComponent<TextMeshProUGUI>(),
                };
            }

            var results = root.AddComponent<RaceResults>();
            results.Configure(screen, backdrop, title, buttons, rows);
            results.PollInput = false;
            root.SetActive(true);
            if (!results.Ready) Assert.IsTrue(results.SetUp(), results.Problem);
            Assert.IsFalse(results.IsOpen);
            Assert.IsFalse(root.GetComponent<Canvas>().enabled, "the screen starts hidden");

            string action = null;
            results.ReplayRequested += () => action = "replay";
            results.ContinueRequested += () => action = "continue";

            results.Show(6, Drivers(), announce: false);

            Assert.IsTrue(results.IsOpen);
            Assert.IsTrue(root.GetComponent<Canvas>().enabled);
            Assert.IsNotNull(backdrop.sprite, "RACERES.SPR is on the backdrop");
            Assert.AreEqual("Race Results - Arizona", title.label.text, "TIT5 of RACERES.ST0");
            Assert.AreEqual("Replay", buttons[0].label.text);
            Assert.AreEqual("Continue", buttons[1].label.text);

            Assert.AreEqual(3, results.Rows.Count);
            Assert.AreEqual("1.", rows[0].rank.text);
            Assert.AreEqual("Charles Edward-Royce", rows[0].name.text);
            Assert.AreEqual("00'48\"50", rows[0].time.text);
            Assert.AreEqual("2.", rows[1].rank.text);
            Assert.AreEqual("Cobra", rows[1].name.text);
            Assert.AreEqual("00'52\"40", rows[1].time.text);
            Assert.AreEqual("3.", rows[2].rank.text);
            Assert.AreEqual("Victoria Venice", rows[2].name.text);
            Assert.AreEqual("01'00\"12", rows[2].time.text);
            Assert.IsFalse(rows[3].root.activeSelf, "a row with no place is not shown");

            Assert.IsNotNull(rows[0].name.font);
            Assert.IsNotNull(rows[1].name.font);
            Assert.AreNotSame(rows[0].name.font, rows[1].name.font,
                              "an AI row is drawn in RESULTSB, a human row in RESULTSA");
            Assert.AreSame(rows[0].name.font, rows[2].name.font);

            // the hover swaps the button interior (RACERESD -> RACERES) and the hit test is inclusive
            var dim0 = buttons[0].body.sprite;
            var dim1 = buttons[1].body.sprite;
            Assert.IsNotNull(dim0);
            Assert.IsNotNull(dim1);
            results.Point(40f, 175f);
            Assert.AreEqual(1, results.HoveredButton);
            Assert.AreNotSame(dim0, buttons[0].body.sprite, "the hovered interior is the bright picture");
            Assert.AreSame(dim1, buttons[1].body.sprite, "the other button stays dim");

            results.ConfirmHovered();
            Assert.AreEqual("replay", action);

            results.Point(277f, 191f);
            Assert.AreEqual(2, results.HoveredButton);
            results.ConfirmHovered();
            Assert.AreEqual("continue", action);

            results.Point(160f, 120f);
            Assert.AreEqual(0, results.HoveredButton, "the middle of the screen hits neither button");
            action = null;
            results.ConfirmHovered();
            Assert.IsNull(action, "a confirm with nothing hovered leaves the screen up");

            results.Close();
            Assert.IsFalse(results.IsOpen);
            Assert.IsFalse(root.GetComponent<Canvas>().enabled);

            Object.Destroy(root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator TheBestDriversScreenShowsTheBookAndTypesAName()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
                Assert.Ignore("no content source is available");

            string path = Path.Combine(Path.GetTempPath(), "slipstream-records-playmode-" +
                                                      System.Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            FastLapBook.PathOverride = path;
            FastLapBook.Use(new FastLapBook());

            var root = new GameObject("best drivers test", typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var screen = Child(root.transform, "Screen");
            screen.anchorMin = screen.anchorMax = new Vector2(0.5f, 0.5f);
            screen.pivot = new Vector2(0.5f, 0.5f);
            screen.sizeDelta = new Vector2(320f, 200f);

            var backdrop = Child(screen, "Background").gameObject.AddComponent<Image>();
            var title = DriverFrame(screen, BestDriversScreen.Rects[0], false);
            var buttons = new BestDriversScreen.Frame[3];
            for (int i = 0; i < 3; i++) buttons[i] = DriverFrame(screen, BestDriversScreen.Rects[i + 1], true);

            var entries = new BestDriversScreen.Entry[3];
            for (int i = 0; i < 3; i++)
            {
                var row = Child(screen, "Entry " + (i + 1));
                entries[i] = new BestDriversScreen.Entry
                {
                    root = row.gameObject,
                    icon = Child(row, "Icon").gameObject.AddComponent<Image>(),
                    backdrop = Child(row, "Backdrop").gameObject.AddComponent<Image>(),
                    name = Child(row, "Name").gameObject.AddComponent<TextMeshProUGUI>(),
                    time = Child(row, "Time").gameObject.AddComponent<TextMeshProUGUI>(),
                    caret = Child(row, "Caret").gameObject.AddComponent<Image>(),
                };
            }

            var screenComponent = root.AddComponent<BestDriversScreen>();
            screenComponent.Configure(screen, backdrop, title, buttons, entries);
            screenComponent.PollInput = false;
            root.SetActive(true);
            if (!screenComponent.Ready) Assert.IsTrue(screenComponent.SetUp(), screenComponent.Problem);

            string closed = null;
            screenComponent.CloseRequested += () => closed = "closed";

            screenComponent.Show(0);
            Assert.IsTrue(screenComponent.IsOpen);
            Assert.IsNotNull(backdrop.sprite, "BESTBACK.SPR is on the backdrop");
            Assert.AreEqual("Fastest Laps - Chicago", title.label.text, "BU01 of BESTDRV.ST0");
            Assert.AreEqual("<", buttons[0].label.text);
            Assert.AreEqual(">", buttons[1].label.text);
            Assert.AreEqual("Ok", buttons[2].label.text);

            Assert.AreEqual("Slipstream 5000", entries[0].name.text);
            Assert.AreEqual("00'50\"00", entries[0].time.text);
            Assert.IsNotNull(entries[0].icon.sprite, "BESTF0.SPR from the entry's vehicle index");
            Assert.IsNotNull(entries[0].backdrop.sprite, "BEST3DBK.SPR");
            Assert.IsFalse(entries[0].caret.gameObject.activeSelf, "no caret when browsing");

            screenComponent.Point(100f, 185f);        // "<"
            Assert.AreEqual(2, screenComponent.Hovered);
            screenComponent.ConfirmHovered();
            Assert.AreEqual(9, screenComponent.TrackIndex, "the previous track wraps round to the last");
            Assert.AreEqual("Fastest Laps - New York", title.label.text);
            Assert.AreEqual("00'40\"00", entries[0].time.text);

            screenComponent.Point(215f, 185f);        // ">"
            screenComponent.ConfirmHovered();
            Assert.AreEqual(0, screenComponent.TrackIndex);

            screenComponent.Point(150f, 185f);        // "Ok"
            Assert.AreEqual(4, screenComponent.Hovered);
            screenComponent.ConfirmHovered();
            Assert.AreEqual("closed", closed);

            // the name entry: the same screen, the caret and the typed characters
            var book = FastLapBook.EnsureLoaded();
            book.Track(6).entries[0] = new FastLapEntry(6, "", 44000) { isNew = true };
            var entry = book.Track(6).entries[0];
            screenComponent.ShowNameEntry(5, entry);
            Assert.IsTrue(screenComponent.Naming);
            Assert.IsTrue(screenComponent.CaretOn);
            Assert.IsFalse(buttons[2].button.gameObject.activeSelf, "the name entry draws the title only");
            Assert.IsTrue(entries[0].caret.gameObject.activeSelf, "the caret blinks in the new entry");

            screenComponent.Insert('S');
            screenComponent.Insert('a');
            screenComponent.Insert('n');
            Assert.AreEqual("San", entry.name);
            Assert.AreEqual(3, screenComponent.Cursor);

            screenComponent.MoveCursor(-1);
            Assert.AreEqual(2, screenComponent.Cursor);
            screenComponent.Insert('x');
            Assert.AreEqual("Saxn", entry.name);
            screenComponent.Backspace();
            Assert.AreEqual("San", entry.name);
            Assert.AreEqual(2, screenComponent.Cursor);

            closed = null;
            screenComponent.Confirm(4);               // "Ok" ends the name entry as well
            Assert.AreEqual("closed", closed);
            Assert.IsFalse(screenComponent.Naming);
            Assert.IsFalse(entry.isNew, "the caret flag is cleared");
            Assert.AreEqual("San", entry.name);

            Object.Destroy(root);
            FastLapBook.PathOverride = null;
            FastLapBook.Use(null);
            if (File.Exists(path)) File.Delete(path);
            yield return null;
        }
    }
}
