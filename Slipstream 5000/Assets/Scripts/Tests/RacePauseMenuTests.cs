// The in-race pause popup's original tables and dispatch (docs/formats/pause-menu.md).
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class RacePauseMenuTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        [Test]
        public void TheFourRowsAreTheOriginalsHitTable()
        {
            Assert.AreEqual(4, RacePauseMenu.Rects.Length);
            CollectionAssert.AreEqual(new[] { 101, 46, 220, 60 }, RacePauseMenu.Rects[0]);
            CollectionAssert.AreEqual(new[] { 101, 64, 220, 78 }, RacePauseMenu.Rects[1]);
            CollectionAssert.AreEqual(new[] { 101, 83, 220, 96 }, RacePauseMenu.Rects[2]);
            CollectionAssert.AreEqual(new[] { 101, 100, 220, 114 }, RacePauseMenu.Rects[3]);

            Assert.AreEqual(1, RacePauseMenu.RowAt(RacePauseMenu.Rects, 101, 46));
            Assert.AreEqual(1, RacePauseMenu.RowAt(RacePauseMenu.Rects, 220, 60));
            Assert.AreEqual(2, RacePauseMenu.RowAt(RacePauseMenu.Rects, 160, 64));
            Assert.AreEqual(3, RacePauseMenu.RowAt(RacePauseMenu.Rects, 160, 96));
            Assert.AreEqual(4, RacePauseMenu.RowAt(RacePauseMenu.Rects, 160, 100));
            Assert.AreEqual(0, RacePauseMenu.RowAt(RacePauseMenu.Rects, 160, 61), "the gap between rows is empty");
            Assert.AreEqual(0, RacePauseMenu.RowAt(RacePauseMenu.Rects, 100, 46));
        }

        [Test]
        public void TheLabelsArePausedStAndTheOptionListIsTheOriginalDescriptor()
        {
            CollectionAssert.AreEqual(new[] { "OPT1", "OPT2", "OPT3", "OPT4" }, RacePauseMenu.Tags);
            CollectionAssert.AreEqual(new[] { "Continue Race", "Configuration", "Quit Race", "Exit To Dos" },
                                      RacePauseMenu.FallbackLabels);
            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2 }, RacePauseMenu.Up);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, -1 }, RacePauseMenu.Down);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, RacePauseMenu.Left);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, RacePauseMenu.Right);

            Assert.AreEqual(1, RacePauseMenu.NextItem(0, 0, 1));
            Assert.AreEqual(3, RacePauseMenu.NextItem(2, 0, 1));
            Assert.AreEqual(-1, RacePauseMenu.NextItem(3, 0, 1));
            Assert.AreEqual(0, RacePauseMenu.NextItem(1, 0, -1));
            Assert.AreEqual(-1, RacePauseMenu.NextItem(0, -1, 0));
        }

        [Test]
        public void TheEnglishPausedTableCarriesTheFourRowsInOrder()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-pause-tests-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            try
            {
                Assert.IsTrue(Localisation.TryReadTable(RacePauseMenu.TableStem, 0, out var english, out var problem),
                              problem?.ToString());
                for (int i = 0; i < RacePauseMenu.Tags.Length; i++)
                    Assert.AreEqual(RacePauseMenu.FallbackLabels[i], english.Get(RacePauseMenu.Tags[i]));
                Assert.AreEqual("Paused\rby\rRemote", english.Get("OPR1"));

                Assert.IsTrue(Localisation.TryReadTable(RacePauseMenu.TableStem, 1, out var french, out problem),
                              problem?.ToString());
                Assert.AreEqual("Continuer la course", french.Get("OPT1"));
            }
            finally
            {
                ContentRuntime.Shutdown();
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void TheButtonRoutineUsesTheOriginalPaletteIndicesAndPitch()
        {
            Assert.AreEqual(0x1C, RacePauseMenu.BorderLightIndex);
            Assert.AreEqual(0x0C, RacePauseMenu.BorderDarkIndex);
            Assert.AreEqual(0x14, RacePauseMenu.BodyIndex);
            Assert.AreEqual(0xFD, RacePauseMenu.BodyHoverIndex);
            Assert.AreEqual(0xFF, RacePauseMenu.InkIndex);
            Assert.AreEqual(8, RacePauseMenu.GlyphHeight);
            Assert.AreEqual(9, RacePauseMenu.LinePitch);
        }
    }
}
