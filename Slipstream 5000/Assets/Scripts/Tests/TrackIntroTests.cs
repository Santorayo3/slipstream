// The Championship track introduction's measurable rules (docs/formats/track-intro.md): the
// round-to-track permutation at 0x54e0f, the four expression layers at 0x41a82 / 0x41ac4 and the
// F set, the idle/blink program at 0x57a29, the lip-sync interpreter 0x41da2, and the caption box
// (0x2a631 at x 184..308, band y 127..196, SMALL.FNT, max 9 wrapped lines across every script).
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class TrackIntroTests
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
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-track-intro-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        // ---------------------------------------------------------------- the round and the scripts

        [Test]
        public void TheChampionshipRoundUsesTheChooseTrackPermutationAndTheTrackNumberedScripts()
        {
            int[] expected = { 6, 1, 7, 8, 4, 9, 5, 2, 3, 10 };
            for (int round = 1; round <= 10; round++)
            {
                Assert.AreEqual(expected[round - 1], TrackIntro.TrackOfRound(round), "round " + round);
                Assert.AreEqual(TrackSelect.TrackOf(round), TrackIntro.TrackOfRound(round),
                                "the table at 0x54e0f is the 0x54e10 permutation");
            }

            Assert.AreEqual("Arizona", TrackIntro.TitleOfTrack(6), "the title bar uses the 0x54e25 names");
            Assert.AreEqual("Chicago", TrackIntro.TitleOfTrack(1));
            Assert.AreEqual("New York", TrackIntro.TitleOfTrack(10));

            Assert.AreEqual("chiint.ann", TrackIntro.ScriptId(1, false));
            Assert.AreEqual("chiin1.ann", TrackIntro.ScriptId(1, true));
            Assert.AreEqual("colint.ann", TrackIntro.ScriptId(6, false));
            Assert.AreEqual("nycin1.ann", TrackIntro.ScriptId(10, true));

            Assert.AreEqual("ec01.smp", TrackIntro.VoiceSampleId("EC01", 0));
            Assert.AreEqual("fc01.smp", TrackIntro.VoiceSampleId("EC01", 1));
            Assert.AreEqual("gc01.smp", TrackIntro.VoiceSampleId("EC01", 2));
            Assert.IsTrue(TrackIntro.SpawnsLipSync(0), "the lip-sync stream is spawned in English only (0x577c5)");
            Assert.IsFalse(TrackIntro.SpawnsLipSync(1));
            Assert.IsFalse(TrackIntro.SpawnsLipSync(2));
        }

        // ---------------------------------------------------------------- the face tables

        [Test]
        public void TheExpressionTableIsTheFourRecordsAndTheirOffsetsFromTheFace()
        {
            int[] frames = { 15, 20, 4, 6 };
            for (int layer = 0; layer < TrackIntro.LayerCount; layer++)
                Assert.AreEqual(frames[layer], TrackIntro.Layer(layer, false).Frames, "layer " + layer);

            Assert.AreEqual(new Vector2Int(208, 70), TrackIntro.LayerPosition(0, false), "mouth (26,45)");
            Assert.AreEqual(new Vector2Int(213, 65), TrackIntro.LayerPosition(1, false), "eyes (31,40)");
            Assert.AreEqual(new Vector2Int(213, 65), TrackIntro.LayerPosition(2, false), "lids (31,40)");
            Assert.AreEqual(new Vector2Int(210, 50), TrackIntro.LayerPosition(3, false), "brows (28,25)");

            Assert.AreEqual(new Vector2Int(214, 76), TrackIntro.LayerPosition(0, true), "F mouth (32,51)");
            Assert.AreEqual(new Vector2Int(214, 70), TrackIntro.LayerPosition(1, true), "F eyes (32,45)");
            Assert.AreEqual(new Vector2Int(214, 70), TrackIntro.LayerPosition(2, true), "F lids (32,45)");
            Assert.AreEqual(new Vector2Int(213, 55), TrackIntro.LayerPosition(3, true), "F brows (31,30)");

            Assert.AreEqual("mouth_a.spr", TrackIntro.Layer(0, false).SpriteId(0));
            Assert.AreEqual("mouth_o.spr", TrackIntro.Layer(0, false).SpriteId(14));
            Assert.AreEqual("brows_f.spr", TrackIntro.Layer(3, false).SpriteId(5));
            Assert.AreEqual("fmouth_a.spr", TrackIntro.Layer(0, true).SpriteId(0));
            Assert.AreEqual("face.spr", TrackIntro.FaceId(false));
            Assert.AreEqual("fface.spr", TrackIntro.FaceId(true));
        }

        // ---------------------------------------------------------------- the face interpreter

        [Test]
        public void TheIdleProgramSetsTheOpenPoseAndItsBlinkClosesTheLidsOneFrameAtATime()
        {
            var face = new FaceAnimator();
            face.Reset();
            face.SpawnIdle();
            Assert.AreEqual(1, face.ActiveSlots, "the setup slot spawns the blink slot and stops");

            face.Update(0);
            Assert.AreEqual(13, face.Frame((int)FaceLayer.Mouth), "mouth 13");
            Assert.AreEqual(7, face.Frame((int)FaceLayer.Eyes), "eyes 7");
            Assert.AreEqual(1, face.Frame((int)FaceLayer.Lids), "the blink slot sets lids 1 the same frame");
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Brows), "brows 0");
            Assert.AreEqual(1, face.ActiveSlots, "only the blink slot is left");

            face.Update(50);
            Assert.AreEqual(2, face.Frame((int)FaceLayer.Lids), "4,2,1 after 50 ms");
            face.Update(50);
            Assert.AreEqual(1, face.Frame((int)FaceLayer.Lids), "4,2,-1 closes one frame");
            face.Update(50);
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Lids), "4,2,-1 closes the next frame");
            Assert.AreEqual(13, face.Frame((int)FaceLayer.Mouth), "the blink leaves the other layers alone");
            Assert.AreEqual(1, face.ActiveSlots, "the blink slot waits the random 300..5000 ms, not stops");
        }

        [Test]
        public void TheChicagoLipSyncStreamIsATimelineFromTheArchiveThatEndsOnStop()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            Assert.IsTrue(MenuArt.TryRead("chiint.ann", out byte[] bytes, out var problem), problem?.ToString());
            var script = TrackIntroScript.Parse(bytes, "chiint.ann");
            Assert.IsTrue(script.Ok, script.Problem?.ToString());
            var step = script.Value.Steps.First(s => s.Kind == 4);
            var stream = new byte[step.FaceLength];
            Array.Copy(bytes, step.FaceOffset, stream, 0, step.FaceLength);

            var face = new FaceAnimator();
            face.Reset();
            Assert.IsTrue(face.Spawn(stream, 0));

            // op 8, 0 at elapsed 0 waits; the next millisecond passes it and sets the opening pose
            face.Update(0);
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Mouth));
            face.Update(1);
            Assert.AreEqual(11, face.Frame((int)FaceLayer.Mouth), "op 6 layer 0 = 11 at 0x0004");
            Assert.AreEqual(7, face.Frame((int)FaceLayer.Eyes));
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Lids));
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Brows));

            // op 8 waits while elapsed <= its operand (the compare jumps on at >= elapsed)
            face.Update(119);
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Lids), "elapsed 120 still waits for the 120 mark");
            face.Update(1);
            Assert.AreEqual(1, face.Frame((int)FaceLayer.Lids), "elapsed 121 passes 120 and sets one blink frame");
            face.Update(39);
            Assert.AreEqual(1, face.Frame((int)FaceLayer.Lids), "elapsed 160 still waits for 160");
            face.Update(1);
            Assert.AreEqual(2, face.Frame((int)FaceLayer.Lids), "elapsed 161 opens to 2");
            face.Update(79);
            Assert.AreEqual(2, face.Frame((int)FaceLayer.Lids), "elapsed 240 still waits for 240");
            face.Update(1);
            Assert.AreEqual(7, face.Frame((int)FaceLayer.Mouth), "at 241 the mouth changes to 7");
            Assert.AreEqual(0, face.Frame((int)FaceLayer.Lids), "and the lids close");
            Assert.AreEqual(1, face.Frame((int)FaceLayer.Brows), "and the brows lift to 1");

            // the timeline is linear and its 29.8 s end stops the slot
            int steps = 0;
            while (face.AnyActive && steps < 400)
            {
                face.Update(100);
                steps++;
            }
            Assert.IsFalse(face.AnyActive, "the stream ends on op 5");
            Assert.Greater(steps, 280, "the last elapsed mark is 29800 ms");
        }

        // ---------------------------------------------------------------- the caption box

        [Test]
        public void EveryIntroCaptionInEveryLanguageWrapsInsideTheCaptionBox()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            var font = ScreenText.FontOf(TrackIntro.CaptionFontId);
            Assert.IsNotNull(font, "small.fnt");
            int checkedTags = 0;
            int maxLines = 0;
            string worst = "";

            for (int track = 1; track <= 10; track++)
            {
                foreach (bool report in new[] { false, true })
                {
                    string id = TrackIntro.ScriptId(track, report);
                    Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
                    var script = TrackIntroScript.Parse(bytes, id);
                    Assert.IsTrue(script.Ok, script.Problem?.ToString());

                    for (int language = 0; language < Localisation.LanguageCount; language++)
                    {
                        Assert.IsTrue(Localisation.TryReadTable(script.Value.Screen, language, out var table,
                                                                out problem), id + ": " + problem);
                        foreach (var step in script.Value.Steps)
                        {
                            if (step.Kind != 2 && step.Kind != 5) continue;
                            Assert.IsTrue(table.TryGet(step.Tag, out string text),
                                          id + "." + language + " has no tag " + step.Tag);
                            string[] lines = TrackIntro.WrapCaption(font, text);
                            if (lines.Length > maxLines)
                            {
                                maxLines = lines.Length;
                                worst = id + "." + language + " " + step.Tag;
                            }
                            Assert.GreaterOrEqual(lines.Length, 1);
                            checkedTags++;
                        }
                    }
                }
            }

            Assert.Greater(checkedTags, 100, "all ten tracks' scripts and captions were checked");
            Assert.LessOrEqual(maxLines, TrackIntro.CaptionMaxLines,
                               "wrapped to " + maxLines + " lines at " + worst);
        }

        [Test]
        public void TheChicagoOpeningCaptionIsSevenCentredLinesInTheBand()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();
            var font = ScreenText.FontOf(TrackIntro.CaptionFontId);
            Assert.IsTrue(Localisation.TryReadTable("CHIINT", 0, out var table, out var problem), problem?.ToString());
            Assert.IsTrue(table.TryGet("EC01", out string text));
            string[] lines = TrackIntro.WrapCaption(font, text);

            Assert.AreEqual(7, lines.Length);
            int[] widths = { 114, 80, 114, 93, 111, 82, 71 };
            for (int i = 0; i < lines.Length; i++)
                Assert.AreEqual(widths[i], font.Measure(lines[i]), "line " + (i + 1) + ": " + lines[i]);

            // 7 lines of pitch 9 in the 127..196 band: top 127 + (70 - 63) / 2 = 130
            int top = TrackIntro.CaptionTop(font, lines.Length);
            Assert.AreEqual(130, top);
            Assert.AreEqual(9, font.Height + 1, "the pitch is cell height + 1");

            // both passes centre the line in their 125-pixel box; the second box starts one pixel right
            Assert.AreEqual(189, TrackIntro.CaptionLineLeft(font, lines[0], false));
            Assert.AreEqual(190, TrackIntro.CaptionLineLeft(font, lines[0], true));
            Assert.AreEqual(308, TrackIntro.CaptionRight);
            Assert.AreEqual(309, TrackIntro.CaptionShadowRight);
        }

        // ---------------------------------------------------------------- the art

        [Test]
        public void TheArtBuildsBothFaceSetsAndAllFramesFromTheArchive()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();

            var talk = new TrackIntroArt();
            Assert.IsTrue(talk.TryBuild(false, out var problem), problem?.ToString());
            Assert.AreEqual(new Rect(0, 0, 320, 200), talk.Backdrop.rect);
            Assert.AreEqual(new Rect(0, 0, 176, 15), talk.Title.rect);
            Assert.AreEqual(new Rect(0, 0, 132, 100), talk.Face.rect);
            int[] sizes = { 15, 20, 4, 6 };
            int[] widths = { 50, 39, 39, 46 };
            int[] heights = { 44, 4, 4, 15 };
            for (int layer = 0; layer < TrackIntro.LayerCount; layer++)
            {
                Assert.AreEqual(sizes[layer], talk.Layers[layer].Frames.Length, "layer " + layer + " frames");
                Assert.AreEqual(widths[layer], (int)talk.Layers[layer].Frames[0].rect.width);
                Assert.AreEqual(heights[layer], (int)talk.Layers[layer].Frames[0].rect.height);
            }
            Assert.AreEqual(new Vector2Int(208, 70), new Vector2Int(talk.Layers[0].X, talk.Layers[0].Y));
            Assert.AreNotEqual(talk.InkColor(TrackIntro.CaptionInk),
                               talk.InkColor(TrackIntro.CaptionHighlightInk),
                               "0x84 and 0x8d are different inks in the STARS block");

            var report = new TrackIntroArt();
            Assert.IsTrue(report.TryBuild(true, out problem), problem?.ToString());
            Assert.AreEqual(new Rect(0, 0, 132, 100), report.Face.rect);
            Assert.AreEqual(new Vector2Int(214, 76), new Vector2Int(report.Layers[0].X, report.Layers[0].Y),
                            "the F mouth is at (32,51) from the face");
            for (int layer = 0; layer < TrackIntro.LayerCount; layer++)
                Assert.AreEqual(sizes[layer], report.Layers[layer].Frames.Length, "F layer " + layer + " frames");

            // the overlays carry no palette of their own in use: FACE's copy equals STARS' 248 entries
            Assert.IsTrue(MenuArt.TryRead("face.spr", out byte[] faceBytes, out problem), problem?.ToString());
            Assert.IsTrue(MenuArt.TryRead("stars.spr", out byte[] starsBytes, out problem), problem?.ToString());
            var faceFile = SpriteFile.Parse(faceBytes, "face.spr");
            var starsFile = SpriteFile.Parse(starsBytes, "stars.spr");
            Assert.IsTrue(faceFile.Ok && starsFile.Ok);
            CollectionAssert.AreEqual(starsFile.Value.Palette.Rgb, faceFile.Value.Palette.Rgb,
                                      "FACE.SPR's embedded palette is STARS.SPR's block");

            talk.Release();
            report.Release();
        }
    }
}
