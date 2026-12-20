// The Championship Positions (FUN_0005623e) and Final Positions (FUN_00056ff0) screens on a rig:
// the two backdrops, the title strings, the ten rows in standing order, the AI/human fonts and
// each mode's buttons and input rules.
using System.Collections;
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
    public class ChampionshipStandingsPlayModeTests
    {
        static DriverRecordTable Drivers()
        {
            var table = new DriverRecordTable { Count = 3 };
            table.SetVehicleType(0, 1);              // AI winner
            table.SetPlayerSlot(0, 2);
            table.SetRank(0, 1);
            table.SetFinished(0, true);

            table.SetVehicleType(1, 7);              // player, second
            table.SetPlayerSlot(1, 0);
            table.SetRank(1, 2);
            table.SetFinished(1, true);

            table.SetVehicleType(2, 4);              // AI third
            table.SetPlayerSlot(2, 2);
            table.SetRank(2, 3);
            table.SetFinished(2, true);
            return table;
        }

        static ChampionshipSeries Series()
        {
            var series = ChampionshipSeries.NewGame(7);
            series.ApplyRaceResult(Drivers());
            return series;
        }

        static RectTransform Child(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static ChampionshipStandingsScreen.Frame Frame(Transform parent, int[] rect, bool clickable)
        {
            var go = Child(parent, "frame");
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(rect[0], -rect[1]);
            rt.sizeDelta = new Vector2(rect[2] - rect[0] + 1f, rect[3] - rect[1] + 1f);

            var body = Child(go, "Body").gameObject.AddComponent<Image>();
            var frame = new ChampionshipStandingsScreen.Frame
            {
                body = body,
                label = Child(go, "Label").gameObject.AddComponent<TextMeshProUGUI>(),
                edgeTop = Child(go, "Edge Top").gameObject.AddComponent<Image>(),
                edgeLeft = Child(go, "Edge Left").gameObject.AddComponent<Image>(),
                edgeBottom = Child(go, "Edge Bottom").gameObject.AddComponent<Image>(),
                edgeRight = Child(go, "Edge Right").gameObject.AddComponent<Image>(),
            };
            if (clickable) frame.button = go.gameObject.AddComponent<Button>();
            return frame;
        }

        static (GameObject root, RectTransform screen, Image backdrop, ChampionshipStandingsScreen.Frame title,
                ChampionshipStandingsScreen.Frame[] buttons, ChampionshipStandingsScreen.Row[] rows,
                ChampionshipStandingsScreen component) Rig(bool isFinal)
        {
            var root = new GameObject(isFinal ? "final positions test" : "positions test",
                                      typeof(RectTransform), typeof(Canvas));
            root.SetActive(false);
            var screen = Child(root.transform, "Screen");
            screen.anchorMin = screen.anchorMax = new Vector2(0.5f, 0.5f);
            screen.pivot = new Vector2(0.5f, 0.5f);
            screen.sizeDelta = new Vector2(320f, 200f);

            var backdrop = Child(screen, "Background").gameObject.AddComponent<Image>();
            var titleRect = isFinal ? ChampionshipStandingsScreen.FinalTitleRect
                                    : ChampionshipStandingsScreen.PositionsTitleRect;
            var title = Frame(screen, titleRect, false);
            var rects = isFinal ? ChampionshipStandingsScreen.FinalButtonRects
                                : ChampionshipStandingsScreen.PositionsButtonRects;
            var buttons = new ChampionshipStandingsScreen.Frame[rects.Length];
            for (int i = 0; i < rects.Length; i++) buttons[i] = Frame(screen, rects[i], true);

            var rows = new ChampionshipStandingsScreen.Row[10];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = Child(screen, "Row " + (i + 1));
                rows[i] = new ChampionshipStandingsScreen.Row
                {
                    root = row.gameObject,
                    rank = Child(row, "Rank").gameObject.AddComponent<TextMeshProUGUI>(),
                    name = Child(row, "Name").gameObject.AddComponent<TextMeshProUGUI>(),
                    points = Child(row, "Points").gameObject.AddComponent<TextMeshProUGUI>(),
                };
            }

            var component = root.AddComponent<ChampionshipStandingsScreen>();
            component.Configure(screen, backdrop, title, buttons, rows, isFinal);
            component.PollInput = false;
            return (root, screen, backdrop, title, buttons, rows, component);
        }

        [UnityTest]
        public IEnumerator ChampionshipPositionsShowsItsTableAndContinues()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
                Assert.Ignore("no content source is available");

            var rig = Rig(false);
            rig.root.SetActive(true);
            if (!rig.component.Ready) Assert.IsTrue(rig.component.SetUp(), rig.component.Problem);
            Assert.IsFalse(rig.component.IsFinal);

            var series = Series();
            string action = null;
            rig.component.SaveRequested += () => action = "save";
            rig.component.ContinueRequested += () => action = "continue";
            rig.component.OkRequested += () => action = "ok";

            rig.component.Show(series);
            Assert.IsTrue(rig.component.IsOpen);
            Assert.IsTrue(rig.root.GetComponent<Canvas>().enabled);
            Assert.IsNotNull(rig.backdrop.sprite, "RACERES.SPR is on the backdrop");
            Assert.AreEqual("Championship Positions", rig.title.label.text, "TITL of CHAMPPOS.ST0");
            Assert.AreEqual("Save Game", rig.buttons[0].label.text, "BUT1 of CHAMPPOS.ST0");
            Assert.AreEqual("Continue", rig.buttons[1].label.text, "BUT2 of CHAMPPOS.ST0");

            Assert.AreEqual(3, rig.component.Rows.Count);
            Assert.AreEqual("1.", rig.rows[0].rank.text);
            Assert.AreEqual("Charles Edward-Royce", rig.rows[0].name.text);
            Assert.AreEqual("10", rig.rows[0].points.text);
            Assert.AreEqual("2.", rig.rows[1].rank.text);
            Assert.AreEqual("Cobra", rig.rows[1].name.text);
            Assert.AreEqual("6", rig.rows[1].points.text);
            Assert.AreEqual("3.", rig.rows[2].rank.text);
            Assert.AreEqual("Victoria Venice", rig.rows[2].name.text);
            Assert.AreEqual("4", rig.rows[2].points.text);
            Assert.IsFalse(rig.rows[3].root.activeSelf, "a row with no standing is not shown");

            Assert.IsNotNull(rig.rows[0].name.font);
            Assert.IsNotNull(rig.rows[1].name.font);
            Assert.AreNotSame(rig.rows[0].name.font, rig.rows[1].name.font,
                              "an AI row is drawn in RESULTSA, a human row in RESULTSB");
            Assert.AreSame(rig.rows[0].name.font, rig.rows[2].name.font);
            Assert.AreSame(rig.rows[0].name.font, rig.title.label.font,
                           "the title is drawn in the globally selected RESULTSA");
            Assert.AreSame(rig.title.label.font, rig.buttons[0].label.font);
            Assert.AreSame(rig.title.label.font, rig.buttons[1].label.font);
            Assert.AreEqual(new Vector2(0f, -ChampionshipStandingsScreen.PositionsLabelTop),
                            rig.title.label.rectTransform.anchoredPosition,
                            "the title text sits four pixels below the frame top");
            Assert.AreEqual(ChampionshipStandingsScreen.PositionsGlyphHeight,
                            rig.title.label.fontSize, "the title uses RESULTSA's 11-pixel cell");
            Assert.AreEqual(new Vector2(0f, -ChampionshipStandingsScreen.PositionsLabelTop),
                            rig.buttons[0].label.rectTransform.anchoredPosition);
            Assert.AreEqual(ChampionshipStandingsScreen.PositionsGlyphHeight,
                            rig.buttons[1].label.fontSize);

            var dim0 = rig.buttons[0].body.sprite;
            var dim1 = rig.buttons[1].body.sprite;
            Assert.IsNotNull(dim0);

            // The gamepad walks Save Game and Continue (wrapping), with the amber box over the
            // hovered button's frame and under its label.
            rig.component.Navigate(1, 0);
            Assert.AreEqual(1, rig.component.HoveredButton, "right from nothing picks Save Game");
            Assert.IsTrue(rig.component.Highlight.Visible);
            Assert.AreSame(rig.buttons[0].button.transform, rig.component.Highlight.Image.transform.parent);
            Assert.Less(rig.component.Highlight.Image.transform.GetSiblingIndex(),
                        rig.buttons[0].label.transform.GetSiblingIndex(),
                        "the box draws above the button body and below its label");
            Assert.AreEqual(GamepadUi.HighlightColour, (Color32)rig.component.Highlight.Image.color);
            var saveRect = ChampionshipStandingsScreen.PositionsButtonRects[0];
            Assert.AreEqual(new Vector2(saveRect[2] - saveRect[0] + 1, saveRect[3] - saveRect[1] + 1),
                            rig.component.Highlight.Image.rectTransform.sizeDelta);
            rig.component.Navigate(1, 0);
            Assert.AreEqual(2, rig.component.HoveredButton);
            rig.component.Navigate(1, 0);
            Assert.AreEqual(1, rig.component.HoveredButton, "right wraps round to Save Game");

            rig.component.Point(40f, 175f);
            Assert.AreEqual(1, rig.component.HoveredButton);
            Assert.AreNotSame(dim0, rig.buttons[0].body.sprite, "the hovered interior is the bright picture");
            rig.component.ConfirmHovered();
            Assert.AreEqual("save", action);

            rig.component.Point(190f, 175f);
            Assert.AreEqual(2, rig.component.HoveredButton);
            Assert.AreNotSame(dim1, rig.buttons[1].body.sprite, "the hovered second button is bright");
            rig.component.ConfirmHovered();
            Assert.AreEqual("continue", action);

            rig.component.Point(160f, 120f);
            Assert.AreEqual(0, rig.component.HoveredButton, "the middle of the screen hits neither button");
            action = null;
            rig.component.ConfirmHovered();
            Assert.IsNull(action, "a confirm with nothing hovered leaves the screen up");

            rig.component.ConfirmButton(1);              // the key-1 path of FUN_0005623e
            Assert.AreEqual("save", action);
            rig.component.Close();
            Assert.IsFalse(rig.component.IsOpen);
            Assert.IsFalse(rig.root.GetComponent<Canvas>().enabled);

            Object.Destroy(rig.root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FinalPositionsShowsTheFinalTableAndOkReturns()
        {
            if (!ContentRuntime.Ready && !ContentPreview.EnsureStarted(null))
                Assert.Ignore("no content source is available");

            var rig = Rig(true);
            rig.root.SetActive(true);
            if (!rig.component.Ready) Assert.IsTrue(rig.component.SetUp(), rig.component.Problem);
            Assert.IsTrue(rig.component.IsFinal);
            Assert.AreEqual(1, rig.buttons.Length, "Final Positions has only Ok");

            string action = null;
            rig.component.OkRequested += () => action = "ok";
            rig.component.SaveRequested += () => action = "save";
            rig.component.ContinueRequested += () => action = "continue";

            rig.component.Show(Series());
            Assert.IsTrue(rig.component.IsOpen);
            Assert.IsNotNull(rig.backdrop.sprite, "FINALPOS.SPR is on the backdrop");
            Assert.AreEqual("Final Positions", rig.title.label.text, "TITL of FINALPOS.ST0");
            Assert.AreEqual("Ok", rig.buttons[0].label.text, "BUT1 of FINALPOS.ST0");
            Assert.AreEqual("Charles Edward-Royce", rig.rows[0].name.text);
            Assert.AreEqual("1.", rig.rows[0].rank.text);
            Assert.AreEqual("10", rig.rows[0].points.text);
            Assert.AreNotSame(rig.rows[0].name.font, rig.rows[1].name.font,
                              "the final screen's AI font is RESULTSC, the human font RESULTSD");
            Assert.AreSame(rig.rows[0].name.font, rig.title.label.font,
                           "the final title is drawn in the globally selected RESULTSC");
            Assert.AreSame(rig.title.label.font, rig.buttons[0].label.font);
            Assert.AreEqual(new Vector2(0f, -ChampionshipStandingsScreen.FinalLabelTop),
                            rig.title.label.rectTransform.anchoredPosition,
                            "the final title sits five pixels below the frame top");
            Assert.AreEqual(ChampionshipStandingsScreen.FinalGlyphHeight,
                            rig.title.label.fontSize, "the final title uses RESULTSC's 12-pixel cell");
            Assert.AreEqual(new Vector2(0f, -ChampionshipStandingsScreen.FinalLabelTop),
                            rig.buttons[0].label.rectTransform.anchoredPosition);
            Assert.AreEqual(ChampionshipStandingsScreen.FinalGlyphHeight,
                            rig.buttons[0].label.fontSize);

            rig.component.Point(109f, 175f);
            Assert.AreEqual(1, rig.component.HoveredButton);
            rig.component.ConfirmHovered();
            Assert.AreEqual("ok", action);

            action = null;
            rig.component.ConfirmButton(1);
            Assert.AreEqual("ok", action);

            rig.component.Close();
            Assert.IsFalse(rig.component.IsOpen);
            Object.Destroy(rig.root);
            yield return null;
        }
    }
}
