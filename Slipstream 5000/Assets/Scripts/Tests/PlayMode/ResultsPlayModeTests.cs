// The results screen and the Best Drivers screen, driven on their own rigs: the content loads
// from the user's archive (the shipped RACERES/BESTBACK pictures, the fonts and the string
// tables), the table is filled from driver records and the two buttons raise their actions.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using DriverRecordTable = Slipstream.Sim.DriverRecordTable;

namespace Slipstream.PlayMode.Tests
{
    public class ResultsPlayModeTests
    {
        Gamepad _gamepad;
        readonly List<InputDevice> _disabled = new List<InputDevice>();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_gamepad != null && _gamepad.added) InputSystem.RemoveDevice(_gamepad);
            _gamepad = null;
            foreach (var device in _disabled)
                if (device != null && device.added) InputSystem.EnableDevice(device);
            _disabled.Clear();
            yield return null;
        }

        static IEnumerator WaitUntil(System.Func<bool> condition, string what)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!condition())
            {
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("timed out waiting for " + what);
                yield return null;
            }
        }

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
                              "an AI row is drawn in RESULTSA, a human row in RESULTSB");
            Assert.AreSame(rows[0].name.font, rows[2].name.font);
            Assert.AreSame(rows[0].name.font, title.label.font,
                           "the title is drawn in the globally selected RESULTSA");
            Assert.AreSame(title.label.font, buttons[0].label.font);
            Assert.AreSame(title.label.font, buttons[1].label.font);
            Assert.AreNotSame(TMP_Settings.defaultFontAsset, title.label.font,
                              "the labels are not left in TMP's default font");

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

            // The gamepad walks Replay and Continue (wrapping), with the amber box over the hovered
            // button's frame and under its label.
            results.Navigate(1, 0);
            Assert.AreEqual(1, results.HoveredButton, "right from nothing picks Replay");
            Assert.IsTrue(results.Highlight.Visible);
            Assert.AreSame(buttons[0].button.transform, results.Highlight.Image.transform.parent);
            Assert.Less(results.Highlight.Image.transform.GetSiblingIndex(),
                        buttons[0].label.transform.GetSiblingIndex(),
                        "the box draws above the button body and below its label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)results.Highlight.Image.color);
            var replayRect = RaceResultsModel.ButtonRects[0];
            Assert.AreEqual(new Vector2(replayRect[2] - replayRect[0] + 1, replayRect[3] - replayRect[1] + 1),
                            results.Highlight.Image.rectTransform.sizeDelta);
            results.Navigate(1, 0);
            Assert.AreEqual(2, results.HoveredButton);
            results.Navigate(1, 0);
            Assert.AreEqual(1, results.HoveredButton, "right wraps round to Replay");
            results.Navigate(-1, 0);
            Assert.AreEqual(2, results.HoveredButton, "left wraps back to Continue");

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
            Assert.IsFalse(screenComponent.IdleTimeoutEnabled,
                           "the main menu's Show(0) passes EAX = 0 (0x55943)");

            // [0x422E4] & 1: only bit 0 arms the 4 000 ms wait
            closed = null;
            screenComponent.Show(0, 2);
            Assert.IsFalse(screenComponent.IdleTimeoutEnabled, "bit 0 is clear in 2");
            Assert.AreEqual(BestDriversScreen.IdleTimeoutMs, screenComponent.IdleTimerMs);
            Assert.IsFalse(screenComponent.AdvanceIdleTimeout(5f));
            Assert.AreEqual(BestDriversScreen.IdleTimeoutMs, screenComponent.IdleTimerMs,
                            "a disabled timer does not count down");

            screenComponent.Show(0, 1);
            Assert.IsTrue(screenComponent.IdleTimeoutEnabled);
            Assert.IsFalse(screenComponent.AdvanceIdleTimeout(2f), "the clock's frame delta is capped at 1000 ms");
            Assert.AreEqual(3000, screenComponent.IdleTimerMs);
            Assert.IsFalse(screenComponent.AdvanceIdleTimeout(1f));
            Assert.IsFalse(screenComponent.AdvanceIdleTimeout(1f));
            Assert.AreEqual(1000, screenComponent.IdleTimerMs);
            Assert.IsFalse(screenComponent.AdvanceIdleTimeout(1f), "zero is not negative (JS at 0x420D8)");
            Assert.AreEqual(0, screenComponent.IdleTimerMs);
            Assert.IsTrue(screenComponent.AdvanceIdleTimeout(0.001f), "the next millisecond expires the wait");
            Assert.AreEqual(-1, screenComponent.IdleTimerMs);
            Assert.AreEqual("closed", closed, "expiry takes the same exit as Ok/Escape (0x422D4)");
            closed = null;
            screenComponent.Show(0);                    // the rest of the test drives the normal browse screen

            // the portrait resolves through BESTBACK.SPR's own trailing palette (HudContent.Palette
            // reads a .SPR's block): a missing palette left it on the default track palette
            var backdropRead = ContentRuntime.Store.Read(ContentId.Parse(BestDriversScreen.BackdropId));
            var backdropPicture = SpriteFile.Parse(backdropRead.Value, "BESTBACK.SPR").Value;
            var iconRead = ContentRuntime.Store.Read(ContentId.Parse("bestf0.spr"));
            var iconPicture = SpriteFile.Parse(iconRead.Value, "BESTF0.SPR").Value;
            Assert.IsNotNull(backdropPicture.Palette, "BESTBACK.SPR carries the screen palette");
            var expectedIcon = SpriteTexture.Build(iconPicture, backdropPicture.Palette, "expected bestf0");
            var actualIcon = entries[0].icon.sprite.texture;
            var expectedPixels = expectedIcon.GetPixels32();
            var actualPixels = actualIcon.GetPixels32();
            Assert.AreEqual(expectedPixels.Length, actualPixels.Length);
            int paletteDiffering = 0;
            for (int i = 0; i < expectedPixels.Length; i++)
                if (expectedPixels[i].r != actualPixels[i].r || expectedPixels[i].g != actualPixels[i].g ||
                    expectedPixels[i].b != actualPixels[i].b || expectedPixels[i].a != actualPixels[i].a)
                    paletteDiffering++;
            Assert.AreEqual(0, paletteDiffering, "BESTF0.SPR must resolve through BESTBACK.SPR's palette");
            Object.Destroy(expectedIcon);

            // FUN_000427BE fills each row buffer with BESTDARK at the row's position first
            var rowBackdrop = entries[0].root.GetComponent<Image>();
            Assert.IsNotNull(rowBackdrop, "the row root carries the dark backdrop");
            Assert.IsNotNull(rowBackdrop.sprite, "the row's BESTDARK backdrop");

            // ... and stamps the craft's 3D window over BEST3DBK: (207, 1), 48 x 44, RACER0.SHP
            var craft = entries[0].root.transform.Find("Craft");
            Assert.IsNotNull(craft, "the row carries the craft window");
            var craftRect = (RectTransform)craft;
            Assert.AreEqual(207f, craftRect.anchoredPosition.x, 0.01f);
            Assert.AreEqual(-1f, craftRect.anchoredPosition.y, 0.01f);
            Assert.AreEqual(48f, craftRect.sizeDelta.x, 0.01f);
            Assert.AreEqual(44f, craftRect.sizeDelta.y, 0.01f);
            var craftImage = craft.GetComponent<RawImage>();
            Assert.IsNotNull(craftImage, "the window shows a render texture");
            Assert.IsNotNull(craftImage.texture, "the craft window's texture");
            Assert.AreEqual("Slipstream/Menu Dissolve", craftImage.material.shader.name,
                            "the window dissolves with the rest of the row");
            Assert.AreEqual(256f, craftImage.material.GetVector("_PatternSize").x,
                            "the window's threshold is the row's 256x46 sequence");
            Assert.AreEqual(entries[0].icon.material.GetFloat("_Level"), craftImage.material.GetFloat("_Level"),
                            "the window and the icon carry the same row level");
            Assert.AreNotSame(entries[0].icon.material, craftImage.material,
                              "each graphic has its own instance (the row rect is per row, the level per row)");

            BestDriversModelView craftView = null;
            foreach (var view in Object.FindObjectsByType<BestDriversModelView>(FindObjectsSortMode.None))
                if (view.Vehicle == 0 && view.Texture == craftImage.texture) craftView = view;
            Assert.IsNotNull(craftView, "RACER0.SHP is the first entry's vehicle");
            Assert.AreEqual(Mathf.Max(1, QualitySettings.antiAliasing), craftView.Texture.antiAliasing,
                            "the craft window's texture takes the Quality setting's MSAA");
            Assert.IsTrue(craftView.Visible, "the craft is being drawn");
            Assert.AreEqual(Quaternion.identity, craftView.Camera.transform.rotation,
                            "the window's camera looks straight down the view axis");

            // the craft is in the texture: the camera is rendered by hand and the pixels read back
            var previousTarget = RenderTexture.active;
            craftView.Camera.Render();
            RenderTexture.active = craftView.Texture;
            var craftPixels = new Texture2D(craftView.Texture.width, craftView.Texture.height,
                                            TextureFormat.RGBA32, false);
            craftPixels.ReadPixels(new Rect(0, 0, craftView.Texture.width, craftView.Texture.height), 0, 0);
            craftPixels.Apply();
            RenderTexture.active = previousTarget;

            int craftDrawn = 0, sumX = 0, sumY = 0;
            var pixels32 = craftPixels.GetPixels32();
            for (int y = 0; y < craftPixels.height; y++)
                for (int x = 0; x < craftPixels.width; x++)
                    if (pixels32[y * craftPixels.width + x].a > 0)
                    {
                        craftDrawn++;
                        sumX += x;
                        sumY += y;
                    }
            Object.Destroy(craftPixels);

            Assert.Greater(craftDrawn, 500, "the craft reached the window's render texture");
            Assert.Less(craftDrawn, pixels32.Length / 2, "the craft does not fill the window solid");
            float centreColumn = sumX / (float)craftDrawn / BestDriversModelView.RenderScale;
            float centreRow = BestDriversModelView.WindowHeight -
                              sumY / (float)craftDrawn / BestDriversModelView.RenderScale;
            Assert.That(centreColumn, Is.InRange(13f, 35f), "the craft sits around the window's centre column");
            Assert.That(centreRow, Is.InRange(12f, 32f), "the craft sits around the window's centre row");

            // the staggered dissolve: 0, -0x8000, -0x10000 at the start (0x4256A)
            Assert.AreEqual(0, screenComponent.RowLevel(1));
            Assert.AreEqual(-0x8000, screenComponent.RowLevel(2));
            Assert.AreEqual(-0x10000, screenComponent.RowLevel(3));

            // 0x4292A: 14 ms adds 588 to every level; a negative level draws nothing
            screenComponent.AdvanceDissolve(0.014f);
            Assert.AreEqual(588, screenComponent.RowLevel(1));
            Assert.AreEqual(-0x8000 + 588, screenComponent.RowLevel(2));
            Assert.AreEqual(-0x10000 + 588, screenComponent.RowLevel(3));
            Assert.AreEqual(588f, entries[0].icon.material.GetFloat("_Level"), "the row picture's level");
            Assert.AreEqual(588f, entries[0].name.fontSharedMaterial.GetFloat("_Level"), "the row text's level");
            Assert.AreEqual(0f, entries[1].icon.material.GetFloat("_Level"), "row 2 is still below zero");
            Assert.AreEqual(0f, entries[2].icon.material.GetFloat("_Level"), "row 3 is still below zero");

            for (int i = 0; i < 300; i++) screenComponent.AdvanceDissolve(0.014f);
            Assert.AreEqual(BestDriversScreen.DissolveOpaque, screenComponent.RowLevel(1));
            Assert.AreEqual(BestDriversScreen.DissolveOpaque, screenComponent.RowLevel(2));
            Assert.AreEqual(BestDriversScreen.DissolveOpaque, screenComponent.RowLevel(3));
            Assert.AreEqual((float)BestDriversScreen.DissolveOpaque,
                            entries[0].icon.material.GetFloat("_Level"), "a clamped row is drawn whole");

            // The gamepad walks the boxes in their on-screen order: "<" (2), "Ok" (4), ">" (3),
            // wrapping; the amber box sits over the hovered frame under its label.
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(2, screenComponent.Hovered, "right from nothing picks \"<\"");
            Assert.IsTrue(screenComponent.Highlight.Visible);
            Assert.AreSame(buttons[0].button.transform, screenComponent.Highlight.Image.transform.parent);
            Assert.Less(screenComponent.Highlight.Image.transform.GetSiblingIndex(),
                        buttons[0].label.transform.GetSiblingIndex(),
                        "the box draws above the button body and below its label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)screenComponent.Highlight.Image.color);
            var prevRect = BestDriversScreen.Rects[1];
            Assert.AreEqual(new Vector2(prevRect[2] - prevRect[0] + 1, prevRect[3] - prevRect[1] + 1),
                            screenComponent.Highlight.Image.rectTransform.sizeDelta);
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(4, screenComponent.Hovered, "right moves to Ok, the middle box");
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(3, screenComponent.Hovered, "right moves to \">\", the right box");
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(2, screenComponent.Hovered, "right wraps round to \"<\"");
            screenComponent.Navigate(-1, 0);
            Assert.AreEqual(3, screenComponent.Hovered, "left wraps back to \">\"");
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(2, screenComponent.Hovered);

            screenComponent.Point(100f, 185f);        // "<"
            Assert.AreEqual(2, screenComponent.Hovered);
            screenComponent.ConfirmHovered();
            Assert.AreEqual(9, screenComponent.TrackIndex, "the previous track wraps round to the last");
            Assert.AreEqual("Fastest Laps - New York", title.label.text);
            Assert.AreEqual("00'40\"00", entries[0].time.text);
            Assert.AreEqual(0, screenComponent.RowLevel(1), "a step restarts the staggered dissolve (0x4212C)");
            Assert.AreEqual(-0x8000, screenComponent.RowLevel(2));
            Assert.AreEqual(-0x10000, screenComponent.RowLevel(3));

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
            Assert.IsFalse(screenComponent.IdleTimeoutEnabled, "FUN_00042389 has no [0x422E4] timer");
            Assert.IsTrue(screenComponent.CaretOn);
            Assert.IsFalse(buttons[2].button.gameObject.activeSelf, "the name entry draws the title only");
            Assert.IsTrue(entries[0].caret.gameObject.activeSelf, "the caret blinks in the new entry");
            screenComponent.Navigate(1, 0);
            Assert.AreEqual(0, screenComponent.Hovered, "the browse navigation stays out of the name entry");
            Assert.IsFalse(screenComponent.Highlight.Visible, "and shows no box in the name entry");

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

            // the gamepad name entry: left/right move the caret, up/down step the character at it
            // through empty and A..Z, with the first slot capitalised and the others lower case
            book.Track(6).entries[0] = new FastLapEntry(6, "", 44000) { isNew = true };
            entry = book.Track(6).entries[0];
            screenComponent.ShowNameEntry(5, entry);
            Assert.IsTrue(screenComponent.Naming);
            Assert.AreEqual(0, screenComponent.Cursor);
            Assert.AreEqual("", entry.name);

            screenComponent.NameEntryNavigate(0, 1);  // empty -> A
            Assert.AreEqual("A", entry.name);
            Assert.AreEqual(0, screenComponent.Cursor);
            screenComponent.NameEntryNavigate(1, 0);  // caret after it
            Assert.AreEqual(1, screenComponent.Cursor);
            screenComponent.NameEntryNavigate(0, 1);  // lower case after the first slot
            Assert.AreEqual("Aa", entry.name);
            screenComponent.NameEntryNavigate(0, 1);
            Assert.AreEqual("Ab", entry.name);
            screenComponent.NameEntryNavigate(0, -1);
            Assert.AreEqual("Aa", entry.name);
            screenComponent.NameEntryNavigate(0, -1);  // empty removes it
            Assert.AreEqual("A", entry.name);
            Assert.AreEqual(1, screenComponent.Cursor);

            screenComponent.NameEntryNavigate(-1, 0);
            Assert.AreEqual(0, screenComponent.Cursor);
            screenComponent.NameEntryNavigate(0, 1);
            Assert.AreEqual("B", entry.name, "the first slot is upper case again");
            screenComponent.NameEntryNavigate(0, -1);
            Assert.AreEqual("A", entry.name);
            screenComponent.NameEntryNavigate(0, -1);
            Assert.AreEqual("", entry.name, "empty removes the first character too");
            Assert.AreEqual(0, screenComponent.Cursor);
            screenComponent.NameEntryNavigate(0, -1);
            Assert.AreEqual("Z", entry.name, "empty wraps backwards to the capital Z");

            // the 31-character limit still holds and the first slot keeps its capital
            var capped = new FastLapEntry(6, "", 44000) { isNew = true };
            book.Track(6).entries[0] = capped;
            screenComponent.ShowNameEntry(5, capped);
            for (int i = 0; i < FastLapBook.MaxNameLength + 2; i++)
            {
                screenComponent.NameEntryNavigate(0, 1);
                screenComponent.NameEntryNavigate(1, 0);
            }
            Assert.AreEqual(FastLapBook.MaxNameLength, capped.name.Length);
            Assert.AreEqual('A', capped.name[0]);
            Assert.AreEqual('a', capped.name[1]);
            Assert.AreEqual('a', capped.name[FastLapBook.MaxNameLength - 1]);

            // the authored loop reads the pad: d-pad edits, South ends like Enter, East exits like Escape
            foreach (var device in InputSystem.devices)
                if (device is Gamepad && device.enabled)
                {
                    InputSystem.DisableDevice(device);
                    _disabled.Add(device);
                }
            _gamepad = InputSystem.AddDevice<Gamepad>();
            screenComponent.PollInput = true;

            var padEntry = new FastLapEntry(6, "", 44000) { isNew = true };
            book.Track(6).entries[0] = padEntry;
            screenComponent.ShowNameEntry(5, padEntry);
            yield return null;
            yield return null;

            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => padEntry.name == "A", "d-pad down to insert the first capital letter");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;

            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadRight));
            yield return WaitUntil(() => screenComponent.Cursor == 1, "d-pad right to move the caret");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;

            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => padEntry.name == "Aa", "d-pad down to add a lower-case letter");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;

            closed = null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.South));
            yield return WaitUntil(() => closed == "closed", "South to end the name entry like Enter");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screenComponent.Naming);
            Assert.IsFalse(padEntry.isNew, "the caret flag is cleared");
            Assert.AreEqual("Aa", padEntry.name);

            closed = null;
            var cancelEntry = new FastLapEntry(6, "", 44000) { isNew = true };
            book.Track(6).entries[0] = cancelEntry;
            screenComponent.ShowNameEntry(5, cancelEntry);
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return WaitUntil(() => cancelEntry.name == "A", "the pad to type before East");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.East));
            yield return WaitUntil(() => closed == "closed", "East to leave the name entry like Escape");
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.IsFalse(screenComponent.Naming);
            Assert.AreEqual("A", cancelEntry.name, "Escape keeps the typed name as the original does");
            screenComponent.PollInput = false;

            Object.Destroy(root);
            FastLapBook.PathOverride = null;
            FastLapBook.Use(null);
            if (File.Exists(path)) File.Delete(path);
            yield return null;
        }
    }
}
