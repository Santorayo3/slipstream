// The track preview's measurable rules (docs/formats/track-preview.md): the PREV script table
// at 0x580d4, the caption box (0x44511: SHADE.FNT, centred x 8..311, block band y 170..197),
// the four INGAME music entries (0x5801a) and the track palette resolution of the shaded font.
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;
using TrackPreview = Slipstream.Game.TrackPreview;

namespace Slipstream.Tests
{
    public class TrackPreviewTests
    {
        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-track-preview-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        [Test]
        public void ThePreviewTableNamesTheTenTrackScriptsAndFourMusicEntries()
        {
            string[] expected =
            {
                null, "chicago.ann", "hawaii.ann", "tokyo.ann", "norway.ann", "cave.ann",
                "colorado.ann", "amazon.ann", "london.ann", "egypt.ann", "newyork.ann",
            };
            for (int track = 0; track < expected.Length; track++)
                Assert.AreEqual(expected[track], TrackPreview.ScriptId(track), "track id " + track);

            CollectionAssert.AreEqual(new[] { "ingame2.hmp", "ingame3.hmp", "ingame4.hmp", "ingame6.hmp" },
                                      TrackPreview.Music, "the table at 0x5801a (FUN_000242c0 returns 0..3)");
            Assert.AreEqual("shade.fnt", TrackPreview.CaptionFontId, "[0x54384]");
            Assert.AreEqual(8, TrackPreview.CaptionLeft, "mode 2 clip left");
            Assert.AreEqual(0x137, TrackPreview.CaptionRight, "mode 2 clip right");
            Assert.AreEqual(0xaa, TrackPreview.CaptionBandTop, "0x29ea8 top");
            Assert.AreEqual(0xc5, TrackPreview.CaptionBandBottom, "0x29ea8 bottom");
            Assert.AreEqual(SpritePaletteTable.TrackPalette, FontPaletteTable.ScreenFor("shade.fnt"));
        }

        /// <summary>
        /// FUN_0004429D's console frame (0x44458..0x4450F): FUN_0004426A sets [0x4322F] = 2, so a
        /// caption change paints the border for two frames - rows 0..7 across the full width and
        /// columns 0..3 / 0x13C..0x13F between rows 8 and 0xC0.  The bottom bar (0xC1..0xC7) is the
        /// no-HUD flag's, and 0x57F4B tests the scan codes 1, 0x1C and 0x80.
        /// </summary>
        [Test]
        public void TheConsoleFrameIsTwoFramesOfTheOriginalsBorder()
        {
            Assert.AreEqual(2, TrackPreview.ConsoleFrames, "0x4426A: [0x4322F] = 2");
            Assert.AreEqual(7, TrackPreview.ConsoleTopRow, "0x4448B: EDX = 7");
            Assert.AreEqual(3, TrackPreview.ConsoleSideLeft, "0x444B7: ECX = 3");
            Assert.AreEqual(0x13C, TrackPreview.ConsoleSideRight, "0x444C6: EAX = 0x13C to 0x13F");
            Assert.AreEqual(8, TrackPreview.ConsoleSideTop);
            Assert.AreEqual(0xC0, TrackPreview.ConsoleSideBottom, "0x444BC: EDX = 0xC0");
            Assert.AreEqual(0xC1, TrackPreview.ConsoleBottomTop, "0x444A3: the no-HUD flag's bar");
            Assert.AreEqual(0xC7, TrackPreview.ConsoleBottomBottom);

            Assert.AreEqual(0x01, TrackPreviewScreen.ExitEscape);
            Assert.AreEqual(0x1C, TrackPreviewScreen.ExitEnter);
            Assert.AreEqual(0x80, TrackPreviewScreen.ExitMouse);
        }

        [Test]
        public void ThePreviewFrameAndTargetFollowTheAspectRatioSetting()
        {
            Vector2 canvas = new Vector2(240f * 16f / 9f, 240f);
            Vector2 scale = new Vector2(1f, 1.2f);
            Vector2 wide = TrackPreviewScreen.FrameSize(canvas, scale, ConfigurationSettings.AspectWide);
            Assert.AreEqual(canvas.x, wide.x, 0.001f, "Wide fills the canvas width (Hor+)");
            Assert.AreEqual(200f, wide.y, 0.001f, "Wide keeps the original 200 rows high");
            Vector2 fourThree = TrackPreviewScreen.FrameSize(canvas, scale, ConfigurationSettings.AspectFourThree);
            Assert.AreEqual(320f, fourThree.x, 0.001f);
            Assert.AreEqual(200f, fourThree.y, 0.001f);
            Assert.AreEqual(53.333f, TrackPreviewScreen.CaptionOffset(wide.x), 0.01f,
                            "the 320-column caption box stays centred in the wide frame");

            Assert.AreEqual(new Vector2Int(1422, 800),
                            TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectWide, 1920, 1080));
            Assert.AreEqual(new Vector2Int(1067, 800),
                            TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectFourThree, 1920, 1080));
            Assert.AreEqual(new Vector2Int(1067, 800),
                            TrackPreviewView.RenderTargetSize(ConfigurationSettings.AspectWide, 1024, 768),
                            "a 4:3 display's wide target is 4:3");
        }

        [Test]
        public void EveryPreviewScriptTilesAndEveryCaptionFitsTheFiveLineBuffer()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            var font = ScreenText.FontOf(TrackPreview.CaptionFontId);
            Assert.IsNotNull(font, "shade.fnt");
            Assert.AreEqual(6, font.Width);
            Assert.AreEqual(9, font.Height);

            int checkedTags = 0;
            int maxLines = 0;
            string worst = "";
            for (int track = 1; track <= 10; track++)
            {
                string id = TrackPreview.ScriptId(track);
                Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), id + ": " + problem);
                var parsed = AnnotationFile.Parse(bytes, id);
                Assert.IsTrue(parsed.Ok, id + ": " + parsed.Problem);
                AnnotationFile script = parsed.Value;
                Assert.AreEqual(script.Steps[0].Offset, AnnotationFile.HeaderBytes);
                Assert.IsTrue(script.Steps[script.Steps.Count - 1].IsEnd, id + " ends on kind 3");
                int covered = AnnotationFile.HeaderBytes;
                foreach (var step in script.Steps) covered += step.Bytes;
                Assert.AreEqual(bytes.Length, covered, id + " tiles the entry exactly");

                for (int language = 0; language < Localisation.LanguageCount; language++)
                {
                    Assert.IsTrue(Localisation.TryReadTable(script.Screen, language, out var table, out problem),
                                  id + ": " + problem);
                    foreach (var step in script.Steps)
                    {
                        if (step.Kind != 2 && step.Kind != 5) continue;
                        Assert.IsTrue(table.TryGet(step.Tag, out string text),
                                      id + "." + language + " has no tag " + step.Tag);
                        checkedTags++;
                        // several shipped entries are empty strings: the screen clears the caption
                        if (string.IsNullOrEmpty(text)) continue;
                        string[] lines = TrackPreview.WrapCaption(font, text);
                        if (lines.Length > maxLines)
                        {
                            maxLines = lines.Length;
                            worst = id + "." + language + " " + step.Tag;
                        }
                        Assert.GreaterOrEqual(lines.Length, 1);
                    }
                }
            }

            Assert.Greater(checkedTags, 130, "all ten preview scripts' captions were checked");
            Assert.AreEqual(5, maxLines, "the widest text is " + worst);
            Assert.AreEqual(TrackPreview.CaptionMaxLines, maxLines,
                            "the authored scene carries one TMP label per possible line");
        }

        [Test]
        public void TheColoradoOpeningCaptionIsCentredInTheEightPixelBoxAndFiveLinesStartAtTheBandTop()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            var font = ScreenText.FontOf(TrackPreview.CaptionFontId);
            Assert.IsTrue(Localisation.TryReadTable("COLPREV", 0, out var table, out var problem),
                          problem?.ToString());
            Assert.IsTrue(table.TryGet("EZ03", out string text));
            string[] lines = TrackPreview.WrapCaption(font, text);
            Assert.Greater(lines.Length, 0);

            int pitch = font.Height + 1;
            Assert.AreEqual(10, pitch);
            int top = TrackPreview.CaptionTop(font, lines.Length);
            Assert.AreEqual(TrackPreview.CaptionBandTop + (28 - lines.Length * pitch) / 2, top,
                            "FUN_00029ea8 centres the block in the 28-row band");
            int left = TrackPreview.CaptionLineLeft(font, lines[0]);
            Assert.AreEqual(TrackPreview.CaptionLeft + (304 - font.Measure(lines[0])) / 2, left,
                            "FUN_0002a439's justify-2 branch");

            // five lines need 50 rows: the band is 28, so the original's borrow starts at the top
            Assert.AreEqual(TrackPreview.CaptionBandTop, TrackPreview.CaptionTop(font, 5));
        }

        [Test]
        public void ThePreviewFixturePatcherWritesTheTrackIntoTheSavedEax()
        {
            var bytes = new byte[MachineHost.PreviewFixtureEaxOffset + 4];
            bytes[0] = (byte)'S';
            bytes[1] = (byte)'L';
            bytes[2] = (byte)'I';
            bytes[3] = (byte)'P';
            bytes[12] = 0x79;
            bytes[13] = 0x7a;
            bytes[14] = 0x05;
            bytes[15] = 0x00;

            Assert.IsTrue(MachineHost.PatchPreviewFixture(bytes, 8, out string error), error);
            Assert.IsNull(error);
            Assert.AreEqual(8, bytes[MachineHost.PreviewFixtureEaxOffset]);
            Assert.AreEqual(0, bytes[MachineHost.PreviewFixtureEaxOffset + 1]);
            Assert.AreEqual(0, bytes[MachineHost.PreviewFixtureEaxOffset + 2]);
            Assert.AreEqual(0, bytes[MachineHost.PreviewFixtureEaxOffset + 3]);

            bytes[12] = 0x00;
            Assert.IsFalse(MachineHost.PatchPreviewFixture(bytes, 8, out error),
                           "a fixture recorded at another entry is refused");
            Assert.IsNotNull(error);
        }
    }
}
