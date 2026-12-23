// The Configuration screen's decoded tables and settings (docs/formats/configuration.md).
using System;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using Slipstream.Sim;
using TMPro;
using UnityEngine;

namespace Slipstream.Tests
{
    public class ConfigurationTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static ContentSettings OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-config-tests-" +
                                                              Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
        }

        static byte[] Read(string id)
        {
            Assert.IsTrue(MenuArt.TryRead(id, out byte[] bytes, out var problem), problem?.ToString());
            return bytes;
        }

        [Test]
        public void TheRootHitTableIsTheMeasuredTableAt0x4754c()
        {
            // count 7, eight-byte entries (x1, y1, x2, y2 inclusive) from 0x4754e
            Assert.AreEqual(7, ConfigurationScreen.RootRects.Length);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.RootRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 43, 157, 61 }, ConfigurationScreen.RootRects[1]);
            CollectionAssert.AreEqual(new[] { 163, 43, 281, 61 }, ConfigurationScreen.RootRects[2]);
            CollectionAssert.AreEqual(new[] { 25, 65, 157, 83 }, ConfigurationScreen.RootRects[3]);
            CollectionAssert.AreEqual(new[] { 113, 171, 207, 189 }, ConfigurationScreen.RootRects[4]);
            CollectionAssert.AreEqual(new[] { 163, 65, 281, 83 }, ConfigurationScreen.RootRects[5]);
            CollectionAssert.AreEqual(new[] { 25, 87, 157, 105 }, ConfigurationScreen.RootRects[6]);

            // the boundaries are inclusive and the order is the table's
            Assert.AreEqual(1, ConfigurationScreen.RootRowAt(100f, 10f));
            Assert.AreEqual(1, ConfigurationScreen.RootRowAt(220f, 28f));
            Assert.AreEqual(2, ConfigurationScreen.RootRowAt(25f, 43f), "General top-left");
            Assert.AreEqual(2, ConfigurationScreen.RootRowAt(157f, 61f), "General bottom-right");
            Assert.AreEqual(0, ConfigurationScreen.RootRowAt(158f, 61f), "one pixel past General");
            Assert.AreEqual(3, ConfigurationScreen.RootRowAt(163f, 43f), "Controls");
            Assert.AreEqual(4, ConfigurationScreen.RootRowAt(25f, 65f), "Detail");
            Assert.AreEqual(5, ConfigurationScreen.RootRowAt(160f, 180f), "Continue");
            Assert.AreEqual(6, ConfigurationScreen.RootRowAt(200f, 74f), "Difficulty");
            Assert.AreEqual(7, ConfigurationScreen.RootRowAt(91f, 96f), "Sound");
            Assert.AreEqual(0, ConfigurationScreen.RootRowAt(160f, 70f), "the gap between the two columns");
        }

        [Test]
        public void TheGeneralHitTableIsTheMeasuredTableAt0x47c44()
        {
            Assert.AreEqual(7, ConfigurationScreen.GeneralRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.GeneralRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 63, 281, 79 }, ConfigurationScreen.GeneralRects[1]);
            CollectionAssert.AreEqual(new[] { 25, 83, 281, 99 }, ConfigurationScreen.GeneralRects[2]);
            CollectionAssert.AreEqual(new[] { 25, 103, 281, 119 }, ConfigurationScreen.GeneralRects[3]);
            CollectionAssert.AreEqual(new[] { 25, 123, 281, 139 }, ConfigurationScreen.GeneralRects[4]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.GeneralRects[5]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.GeneralRects[6]);

            Assert.AreEqual(1, ConfigurationScreen.GeneralRowAt(25f, 43f));
            Assert.AreEqual(1, ConfigurationScreen.GeneralRowAt(281f, 59f));
            Assert.AreEqual(2, ConfigurationScreen.GeneralRowAt(100f, 70f));
            Assert.AreEqual(3, ConfigurationScreen.GeneralRowAt(100f, 90f));
            Assert.AreEqual(4, ConfigurationScreen.GeneralRowAt(100f, 110f));
            Assert.AreEqual(5, ConfigurationScreen.GeneralRowAt(100f, 130f));
            Assert.AreEqual(6, ConfigurationScreen.GeneralRowAt(147f, 178f), "Ok");
            Assert.AreEqual(7, ConfigurationScreen.GeneralRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.GeneralRowAt(100f, 150f), "the gap above Ok");

            // the text rows FUN_00047a67 draws: values at 47/67/87/107/127, labels at 46/66/86/106/126
            Assert.AreEqual(3, ConfigurationScreen.GeneralLabelOffset);
            Assert.AreEqual(4, ConfigurationScreen.GeneralValueOffset);
            Assert.AreEqual(20, ConfigurationScreen.GeneralRowStep);
            Assert.AreEqual(31, ConfigurationScreen.GeneralLabelX);
            Assert.AreEqual(204, ConfigurationScreen.GeneralValueLeft);
            Assert.AreEqual(281, ConfigurationScreen.GeneralValueRight);
            Assert.AreEqual(163, ConfigurationScreen.BlockX);
            Assert.AreEqual(65, ConfigurationScreen.BlockY);
        }

        [Test]
        public void TheOptionListsAreTheOriginalsTables()
        {
            CollectionAssert.AreEqual(new[] { -1, -1, 0, 5, 1, 2 }, ConfigurationScreen.RootUp);
            CollectionAssert.AreEqual(new[] { 2, 4, 5, -1, 3, 3 }, ConfigurationScreen.RootDown);
            CollectionAssert.AreEqual(new[] { -1, 0, -1, -1, 2, -1 }, ConfigurationScreen.RootLeft);
            CollectionAssert.AreEqual(new[] { 1, -1, 4, -1, -1, -1 }, ConfigurationScreen.RootRight);
            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2, 3, 4 }, ConfigurationScreen.GeneralUp);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, -1 }, ConfigurationScreen.GeneralDown);

            // the root's items 0..5 are hit rows 2..7 (General .. Sound); General's are rows 1..6
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 2), "General");
            Assert.AreEqual(4, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 6), "Difficulty");
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Root, 1), "the title is not an item");
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.General, 1), "Rear Monitor");
            Assert.AreEqual(5, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.General, 6), "Ok");
            Assert.AreEqual(4, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Root, 2), "Detail");
            Assert.AreEqual(6, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.General, 5), "Ok");

            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 2, 0, -1), "Detail up = General");
            Assert.AreEqual(5, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 3, 0, -1), "Continue up = Sound");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Root, 3, 0, 1), "Continue has nothing below");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.General, 5, 0, 1), "Ok is last");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.General, 0, -1, 0), "no left/right");

            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2 }, ConfigurationScreen.DetailUp);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, -1 }, ConfigurationScreen.DetailDown);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, ConfigurationScreen.DetailLeft);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, ConfigurationScreen.DetailRight);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 1), "Resolution");
            Assert.AreEqual(1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 2), "Reflections");
            Assert.AreEqual(2, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 3), "Aspect Ratio");
            Assert.AreEqual(3, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 4), "Ok");
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Detail, 5), "the title is not an item");
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 0));
            Assert.AreEqual(2, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 1));
            Assert.AreEqual(3, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 2));
            Assert.AreEqual(4, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Detail, 3));
            Assert.AreEqual(1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 0, 0, 1), "Resolution down = Reflections");
            Assert.AreEqual(2, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 1, 0, 1), "Reflections down = Aspect Ratio");
            Assert.AreEqual(3, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 2, 0, 1), "Aspect Ratio down = Ok");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 3, 0, 1), "Ok is last");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Detail, 0, -1, 0), "no left/right");
        }

        [Test]
        public void TheDetailPanelHasResolutionReflectionsAndAspectRows()
        {
            Assert.AreEqual(5, ConfigurationScreen.DetailRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.DetailRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 63, 281, 79 }, ConfigurationScreen.DetailRects[1]);
            CollectionAssert.AreEqual(new[] { 25, 83, 281, 99 }, ConfigurationScreen.DetailRects[2]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.DetailRects[3]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.DetailRects[4]);

            Assert.AreEqual(1, ConfigurationScreen.DetailRowAt(25f, 43f), "Resolution");
            Assert.AreEqual(1, ConfigurationScreen.DetailRowAt(281f, 59f), "Resolution");
            Assert.AreEqual(2, ConfigurationScreen.DetailRowAt(100f, 70f), "Reflections");
            Assert.AreEqual(2, ConfigurationScreen.DetailRowAt(281f, 79f), "Reflections");
            Assert.AreEqual(3, ConfigurationScreen.DetailRowAt(100f, 90f), "Aspect Ratio");
            Assert.AreEqual(3, ConfigurationScreen.DetailRowAt(281f, 99f), "Aspect Ratio");
            Assert.AreEqual(4, ConfigurationScreen.DetailRowAt(147f, 178f), "Ok");
            Assert.AreEqual(5, ConfigurationScreen.DetailRowAt(160f, 20f), "title");
            Assert.AreEqual(4, ConfigurationScreen.OptionCount(ConfigurationScreen.Panel.Detail));

            Assert.AreEqual("Resolution:", ConfigurationArt.ResolutionLabel);
            Assert.AreEqual("Reflections:", ConfigurationArt.ReflectionsLabel);
            Assert.AreEqual("Aspect Ratio:", ConfigurationArt.AspectLabel);
            Assert.AreEqual("High", ConfigurationArt.ResolutionName(0));
            Assert.AreEqual("Medium", ConfigurationArt.ResolutionName(1));
            Assert.AreEqual("Low", ConfigurationArt.ResolutionName(2));
            Assert.AreEqual("Low", ConfigurationArt.ResolutionName(9), "out-of-range clamps to Low");
            Assert.AreEqual("Wide", ConfigurationArt.AspectName(0));
            Assert.AreEqual("4:3", ConfigurationArt.AspectName(1));
            Assert.AreEqual("4:3", ConfigurationArt.AspectName(7), "out-of-range clamps to 4:3");

            Assert.AreEqual(1, ConfigurationSettings.NextResolution(0), "High -> Medium");
            Assert.AreEqual(2, ConfigurationSettings.NextResolution(1), "Medium -> Low");
            Assert.AreEqual(0, ConfigurationSettings.NextResolution(2), "Low -> High");
            Assert.AreEqual(1, ConfigurationSettings.NextAspectRatio(0), "Wide -> 4:3");
            Assert.AreEqual(0, ConfigurationSettings.NextAspectRatio(1), "4:3 -> Wide");
        }

        [Test]
        public void TheDetailRowsAndValuesAreLocalisedInAllThreeLanguages()
        {
            Assert.AreEqual("Resolution:", ConfigurationArt.ResolutionLabelFor(0));
            Assert.AreEqual("Résolution:", ConfigurationArt.ResolutionLabelFor(1));
            Assert.AreEqual("Auflösung:", ConfigurationArt.ResolutionLabelFor(2));
            Assert.AreEqual("Reflections:", ConfigurationArt.ReflectionsLabelFor(0));
            Assert.AreEqual("Réflexions:", ConfigurationArt.ReflectionsLabelFor(1));
            Assert.AreEqual("Reflexionen:", ConfigurationArt.ReflectionsLabelFor(2));
            Assert.AreEqual("Aspect Ratio:", ConfigurationArt.AspectLabelFor(0));
            Assert.AreEqual("Format d'image:", ConfigurationArt.AspectLabelFor(1));
            Assert.AreEqual("Seitenverhältnis:", ConfigurationArt.AspectLabelFor(2));

            CollectionAssert.AreEqual(new[] { "High", "Medium", "Low" }, ConfigurationArt.ResolutionNamesByLanguage[0]);
            Assert.AreEqual("Haute", ConfigurationArt.ResolutionName(0, 1));
            Assert.AreEqual("Moyenne", ConfigurationArt.ResolutionName(1, 1));
            Assert.AreEqual("Basse", ConfigurationArt.ResolutionName(2, 1));
            Assert.AreEqual("Hoch", ConfigurationArt.ResolutionName(0, 2));
            Assert.AreEqual("Mittel", ConfigurationArt.ResolutionName(1, 2));
            Assert.AreEqual("Niedrig", ConfigurationArt.ResolutionName(2, 2));
            Assert.AreEqual("Basse", ConfigurationArt.ResolutionName(9, 1), "out-of-range clamps");

            Assert.AreEqual("Off", ConfigurationArt.ReflectionName(false, 0));
            Assert.AreEqual("On", ConfigurationArt.ReflectionName(true, 0));
            Assert.AreEqual("Off", ConfigurationArt.ReflectionName(false, 1));
            Assert.AreEqual("On", ConfigurationArt.ReflectionName(true, 1));
            Assert.AreEqual("Aus", ConfigurationArt.ReflectionName(false, 2));
            Assert.AreEqual("Ein", ConfigurationArt.ReflectionName(true, 2));

            CollectionAssert.AreEqual(new[] { "Wide", "4:3" }, ConfigurationArt.AspectNamesByLanguage[0]);
            CollectionAssert.AreEqual(new[] { "Large", "4:3" }, ConfigurationArt.AspectNamesByLanguage[1]);
            CollectionAssert.AreEqual(new[] { "Breit", "4:3" }, ConfigurationArt.AspectNamesByLanguage[2]);
            Assert.AreEqual("Wide", ConfigurationArt.AspectName(0, 0));
            Assert.AreEqual("4:3", ConfigurationArt.AspectName(1, 0));
            Assert.AreEqual("Large", ConfigurationArt.AspectName(0, 1));
            Assert.AreEqual("4:3", ConfigurationArt.AspectName(1, 1));
            Assert.AreEqual("Breit", ConfigurationArt.AspectName(0, 2));
            Assert.AreEqual("4:3", ConfigurationArt.AspectName(1, 2));
        }

        [Test]
        public void TheDifficultyHitTableAndOptionListAreTheMeasuredTables()
        {
            // 0x48234: count 4, then Level, Damage, Ok and the title
            Assert.AreEqual(4, ConfigurationScreen.DifficultyRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.DifficultyRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 63, 281, 79 }, ConfigurationScreen.DifficultyRects[1]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.DifficultyRects[2]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.DifficultyRects[3]);

            Assert.AreEqual(1, ConfigurationScreen.DifficultyRowAt(25f, 43f), "Level top-left");
            Assert.AreEqual(1, ConfigurationScreen.DifficultyRowAt(281f, 59f), "Level bottom-right");
            Assert.AreEqual(2, ConfigurationScreen.DifficultyRowAt(100f, 70f), "Damage");
            Assert.AreEqual(3, ConfigurationScreen.DifficultyRowAt(147f, 178f), "Ok");
            Assert.AreEqual(4, ConfigurationScreen.DifficultyRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.DifficultyRowAt(100f, 150f), "the gap above Ok");

            // 0x48256: three items (Level, Damage, Ok) with the original direction arrays
            CollectionAssert.AreEqual(new[] { -1, 0, 1 }, ConfigurationScreen.DifficultyUp);
            CollectionAssert.AreEqual(new[] { 1, 2, -1 }, ConfigurationScreen.DifficultyDown);
            CollectionAssert.AreEqual(new[] { -1, -1, -1 }, ConfigurationScreen.DifficultyLeft);
            CollectionAssert.AreEqual(new[] { -1, -1, -1 }, ConfigurationScreen.DifficultyRight);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Difficulty, 1), "Level");
            Assert.AreEqual(1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Difficulty, 2), "Damage");
            Assert.AreEqual(2, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Difficulty, 3), "Ok");
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Difficulty, 4), "title");
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Difficulty, 0));
            Assert.AreEqual(3, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Difficulty, 2));
            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Difficulty, 1, 0, -1), "Damage up = Level");
            Assert.AreEqual(2, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Difficulty, 1, 0, 1), "Damage down = Ok");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Difficulty, 0, 0, -1), "Level has nothing above");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Difficulty, 2, 0, 1), "Ok is last");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Difficulty, 0, -1, 0), "no left/right");

            // FUN_000480c7's text geometry: labels at x 31, values centred in 204..281, rows 20 apart
            Assert.AreEqual(31, ConfigurationScreen.DifficultyLabelX);
            Assert.AreEqual(200, ConfigurationScreen.DifficultyLabelRight);
            Assert.AreEqual(3, ConfigurationScreen.DifficultyLabelOffset);
            Assert.AreEqual(204, ConfigurationScreen.DifficultyValueLeft);
            Assert.AreEqual(281, ConfigurationScreen.DifficultyValueRight);
            Assert.AreEqual(4, ConfigurationScreen.DifficultyValueOffset);
            Assert.AreEqual(20, ConfigurationScreen.DifficultyRowStep);
            Assert.AreEqual(4, ConfigurationScreen.DifficultyTitleRow);
        }

        [Test]
        public void TheSoundHitTableAndOptionListAreTheMeasuredTables()
        {
            // 0x47f7c: count 6, four setting rows, Ok and the title
            Assert.AreEqual(6, ConfigurationScreen.SoundRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 59 }, ConfigurationScreen.SoundRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 63, 281, 79 }, ConfigurationScreen.SoundRects[1]);
            CollectionAssert.AreEqual(new[] { 25, 83, 281, 99 }, ConfigurationScreen.SoundRects[2]);
            CollectionAssert.AreEqual(new[] { 25, 103, 281, 119 }, ConfigurationScreen.SoundRects[3]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.SoundRects[4]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.SoundRects[5]);

            Assert.AreEqual(1, ConfigurationScreen.SoundRowAt(25f, 43f), "Sound Effects top-left");
            Assert.AreEqual(1, ConfigurationScreen.SoundRowAt(281f, 59f), "Sound Effects bottom-right");
            Assert.AreEqual(2, ConfigurationScreen.SoundRowAt(100f, 70f), "Engine Sounds");
            Assert.AreEqual(3, ConfigurationScreen.SoundRowAt(100f, 90f), "Speech");
            Assert.AreEqual(4, ConfigurationScreen.SoundRowAt(100f, 110f), "Music");
            Assert.AreEqual(5, ConfigurationScreen.SoundRowAt(147f, 178f), "Ok");
            Assert.AreEqual(6, ConfigurationScreen.SoundRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.SoundRowAt(100f, 150f), "the gap above Ok");

            // 0x47fae: five items (Sound Effects, Engine Sounds, Speech, Music, Ok)
            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2, 3 }, ConfigurationScreen.SoundUp);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, -1 }, ConfigurationScreen.SoundDown);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1, -1 }, ConfigurationScreen.SoundLeft);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1, -1 }, ConfigurationScreen.SoundRight);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Sound, 1));
            Assert.AreEqual(3, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Sound, 4));
            Assert.AreEqual(4, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Sound, 5));
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Sound, 6), "title");
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Sound, 0));
            Assert.AreEqual(5, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Sound, 4));
            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Sound, 1, 0, -1), "Engine Sounds up");
            Assert.AreEqual(2, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Sound, 1, 0, 1), "Engine Sounds down");
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Sound, 0, 0, -1));
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Sound, 4, 0, 1));
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Sound, 0, -1, 0));

            // FUN_00047dae's text geometry is General's: labels x 31, values in 204..281
            Assert.AreEqual(31, ConfigurationScreen.SoundLabelX);
            Assert.AreEqual(200, ConfigurationScreen.SoundLabelRight);
            Assert.AreEqual(3, ConfigurationScreen.SoundLabelOffset);
            Assert.AreEqual(204, ConfigurationScreen.SoundValueLeft);
            Assert.AreEqual(281, ConfigurationScreen.SoundValueRight);
            Assert.AreEqual(4, ConfigurationScreen.SoundValueOffset);
            Assert.AreEqual(20, ConfigurationScreen.SoundRowStep);
            Assert.AreEqual(6, ConfigurationScreen.SoundTitleRow);
        }

        [Test]
        public void TheShippedDefaultsAreTheImagesFiveGlobals()
        {
            var settings = ConfigurationSettings.Defaults();
            Assert.IsFalse(settings.rearMonitor, "[0x492da] = 0 (Off)");
            Assert.IsTrue(settings.weaponsMonitor, "[0x492dc] = 1 (On)");
            Assert.AreEqual(0, settings.language, "[0x492e8] = 0 (English)");
            Assert.IsTrue(settings.trackMap, "[0x492fe] = 1 (On)");
            Assert.AreEqual(1, settings.speedDisplay, "[0x492de] = 1 (km/h)");
            Assert.AreEqual(0, settings.resolution, "the port's Resolution defaults to High");
            Assert.IsTrue(settings.reflections, "the port's Reflections default to On");
            Assert.AreEqual(0, settings.aspectRatio, "the port's Aspect Ratio defaults to Wide");
            Assert.AreEqual(1, settings.difficulty, "[0x492ea] = 1 (Normal)");
            Assert.IsTrue(settings.damage, "[0x492ee] = 1 (On)");
            Assert.IsTrue(settings.soundEffects, "[0x492e0] = 1 (On)");
            Assert.AreEqual(1, settings.engineSounds, "[0x492e2] = 1 (Quiet)");
            Assert.IsTrue(settings.speech, "[0x492e4] = 1 (On)");
            Assert.AreEqual(1, settings.music, "[0x492e6] = 1 (Quiet)");
            Assert.IsTrue(settings.Kilometres);

            // the contact handler is gated by the Difficulty panel's Damage row (FUN_00052035)
            Assert.IsTrue(RaceRules.ContactDamageAllowed(2, false), "AI drivers always take damage");
            Assert.IsFalse(RaceRules.ContactDamageAllowed(0, false), "player 1 is spared when Damage is Off");
            Assert.IsFalse(RaceRules.ContactDamageAllowed(1, false), "player 2 is spared when Damage is Off");
            Assert.IsTrue(RaceRules.ContactDamageAllowed(0, true));

            Assert.AreEqual(1, ConfigurationSettings.NextLanguage(0));
            Assert.AreEqual(2, ConfigurationSettings.NextLanguage(1));
            Assert.AreEqual(0, ConfigurationSettings.NextLanguage(2));
            Assert.AreEqual(1, ConfigurationSettings.NextDifficulty(0), "Easy -> Normal");
            Assert.AreEqual(2, ConfigurationSettings.NextDifficulty(1), "Normal -> Hard");
            Assert.AreEqual(0, ConfigurationSettings.NextDifficulty(2), "Hard -> Easy");
            Assert.AreEqual("Easy", ConfigurationArt.LevelName(0));
            Assert.AreEqual("Normal", ConfigurationArt.LevelName(1));
            Assert.AreEqual("Hard", ConfigurationArt.LevelName(2));
            Assert.AreEqual("Hard", ConfigurationArt.LevelName(9), "out-of-range clamps to Hard");

            Assert.AreEqual(1, ConfigurationSettings.NextSoundLevel(0), "Off -> Quiet");
            Assert.AreEqual(2, ConfigurationSettings.NextSoundLevel(1), "Quiet -> Normal");
            Assert.AreEqual(0, ConfigurationSettings.NextSoundLevel(2), "Normal -> Off");
            Assert.AreEqual("Off", ConfigurationArt.SoundLevelName(0));
            Assert.AreEqual("Quiet", ConfigurationArt.SoundLevelName(1));
            Assert.AreEqual("Normal", ConfigurationArt.SoundLevelName(2));
            Assert.AreEqual("Normal", ConfigurationArt.SoundLevelName(9), "out-of-range clamps to Normal");
            CollectionAssert.AreEqual(new[] { "Off", "Quiet", "Normal" }, ConfigurationArt.SoundLevelNames);

            // the sound paths' scales: Music 0/63/127; engines 0 / 0x3000 / 0x6000 over 0x7fff
            Assert.AreEqual(0f, MusicPlayer.VolumeFor(0));
            Assert.AreEqual(63f / 127f, MusicPlayer.VolumeFor(1));
            Assert.AreEqual(1f, MusicPlayer.VolumeFor(2));
            Assert.AreEqual(0f, RaceAudio.EngineVolumeFor(0));
            Assert.AreEqual(0x3000 / 32767f, RaceAudio.EngineVolumeFor(1));
            Assert.AreEqual(0x6000 / 32767f, RaceAudio.EngineVolumeFor(2));

            // the port draws the track intro's localised caption in every language, Speech on or off
            for (int language = 0; language < Localisation.LanguageCount; language++)
            {
                Assert.IsTrue(TrackIntroScreen.CaptionAllowed(language, true), "caption in language " + language);
                Assert.IsTrue(TrackIntroScreen.CaptionAllowed(language, false), "caption with speech off " + language);
            }
        }

        [Test]
        public void TheTranscribedRaceContactHonoursDamageOffForHumansOnly()
        {
            var state = new RaceState();
            state.Drivers.Count = 2;
            state.Drivers.SetPlayerSlot(0, 0);
            state.Drivers.SetPlayerSlot(1, 2);
            var race = new RaceSimulation(null, state);

            Assert.IsTrue(race.DamageEnabled);
            race.DamageEnabled = false;
            race.ApplyContact(0, GameplayConstants.DamageEnginePerContact,
                              GameplayConstants.DamageControlPerContact);
            Assert.AreEqual(0, state.Drivers.EngineDamage(0), "player 1 is spared when Damage is Off");
            Assert.AreEqual(0, state.Drivers.ControlDamage(0));

            race.ApplyContact(1, GameplayConstants.DamageEnginePerContact,
                              GameplayConstants.DamageControlPerContact);
            Assert.AreEqual(GameplayConstants.DamageEnginePerContact, state.Drivers.EngineDamage(1),
                            "an AI driver still takes damage");
            Assert.AreEqual(GameplayConstants.DamageControlPerContact, state.Drivers.ControlDamage(1));

            race.DamageEnabled = true;
            race.ApplyContact(0, GameplayConstants.DamageEnginePerContact,
                              GameplayConstants.DamageControlPerContact);
            Assert.AreEqual(GameplayConstants.DamageEnginePerContact, state.Drivers.EngineDamage(0));
            Assert.AreEqual(GameplayConstants.DamageControlPerContact, state.Drivers.ControlDamage(0));
        }

        [Test]
        public void TheSettingsAreSavedToThePortableJsonFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "slipstream-config-" +
                                                           Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                // a missing file is the shipped defaults
                var missing = ConfigurationSettings.Load(path);
                Assert.IsFalse(missing.rearMonitor);
                Assert.IsTrue(missing.weaponsMonitor);
                Assert.AreEqual(0, missing.language);
                Assert.IsTrue(missing.trackMap);
                Assert.AreEqual(1, missing.speedDisplay);
                Assert.AreEqual(0, missing.resolution);
                Assert.IsTrue(missing.reflections);
                Assert.AreEqual(0, missing.aspectRatio);
                Assert.AreEqual(1, missing.difficulty);
                Assert.IsTrue(missing.damage);
                Assert.IsTrue(missing.soundEffects);
                Assert.AreEqual(1, missing.engineSounds);
                Assert.IsTrue(missing.speech);
                Assert.AreEqual(1, missing.music);

                var changed = new ConfigurationSettings
                {
                    rearMonitor = true,
                    weaponsMonitor = false,
                    language = 2,
                    trackMap = false,
                    speedDisplay = 0,
                    resolution = 2,
                    reflections = false,
                    aspectRatio = 1,
                    difficulty = 2,
                    damage = false,
                    soundEffects = false,
                    engineSounds = 2,
                    speech = false,
                    music = 2,
                };
                Assert.IsTrue(changed.Save(path));
                Assert.IsTrue(File.Exists(path));
                StringAssert.Contains("\"language\": 2", File.ReadAllText(path));
                StringAssert.Contains("\"resolution\": 2", File.ReadAllText(path));
                StringAssert.Contains("\"reflections\": false", File.ReadAllText(path));
                StringAssert.Contains("\"aspectRatio\": 1", File.ReadAllText(path));
                StringAssert.Contains("\"difficulty\": 2", File.ReadAllText(path));
                StringAssert.Contains("\"damage\": false", File.ReadAllText(path));
                StringAssert.Contains("\"soundEffects\": false", File.ReadAllText(path));
                StringAssert.Contains("\"engineSounds\": 2", File.ReadAllText(path));
                StringAssert.Contains("\"speech\": false", File.ReadAllText(path));
                StringAssert.Contains("\"music\": 2", File.ReadAllText(path));

                var loaded = ConfigurationSettings.Load(path);
                Assert.IsTrue(loaded.rearMonitor);
                Assert.IsFalse(loaded.weaponsMonitor);
                Assert.AreEqual(2, loaded.language);
                Assert.IsFalse(loaded.trackMap);
                Assert.AreEqual(0, loaded.speedDisplay);
                Assert.AreEqual(2, loaded.resolution);
                Assert.IsFalse(loaded.reflections);
                Assert.AreEqual(1, loaded.aspectRatio);
                Assert.AreEqual(2, loaded.difficulty);
                Assert.IsFalse(loaded.damage);
                Assert.IsFalse(loaded.soundEffects);
                Assert.AreEqual(2, loaded.engineSounds);
                Assert.IsFalse(loaded.speech);
                Assert.AreEqual(2, loaded.music);
                Assert.IsFalse(loaded.Kilometres);

                // unreadable JSON must not throw: the defaults come back
                File.WriteAllText(path, "{ not json");
                var broken = ConfigurationSettings.Load(path);
                Assert.IsTrue(broken.weaponsMonitor);
                Assert.AreEqual(1, broken.speedDisplay);

                // a partial file keeps the defaults for the fields it does not name
                File.WriteAllText(path, "{\"language\": 1}");
                var partial = ConfigurationSettings.Load(path);
                Assert.AreEqual(1, partial.language);
                Assert.IsTrue(partial.weaponsMonitor);
                Assert.IsTrue(partial.trackMap);
                Assert.IsTrue(partial.reflections);
                Assert.AreEqual(0, partial.aspectRatio);
                Assert.AreEqual(1, partial.difficulty);
                Assert.IsTrue(partial.damage);
                Assert.IsTrue(partial.soundEffects);
                Assert.AreEqual(1, partial.engineSounds);
                Assert.IsTrue(partial.speech);
                Assert.AreEqual(1, partial.music);

                // an out-of-range language is clamped to English
                File.WriteAllText(path, "{\"language\": 9}");
                Assert.AreEqual(0, ConfigurationSettings.Load(path).language);

                // an out-of-range resolution is clamped to High
                File.WriteAllText(path, "{\"resolution\": 7}");
                Assert.AreEqual(0, ConfigurationSettings.Load(path).resolution);

                // an out-of-range aspect ratio is clamped to Wide
                File.WriteAllText(path, "{\"aspectRatio\": 7}");
                Assert.AreEqual(0, ConfigurationSettings.Load(path).aspectRatio);

                // an out-of-range difficulty is reset to Normal
                File.WriteAllText(path, "{\"difficulty\": 9}");
                Assert.AreEqual(1, ConfigurationSettings.Load(path).difficulty);

                // out-of-range sound levels fall back to the shipped Quiet
                File.WriteAllText(path, "{\"engineSounds\": 9, \"music\": -3}");
                var badLevels = ConfigurationSettings.Load(path);
                Assert.AreEqual(1, badLevels.engineSounds);
                Assert.AreEqual(1, badLevels.music);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void TheDefaultFileSitsInTheProjectOrBuildFolder()
        {
            string folder = Path.GetDirectoryName(Application.dataPath);
            Assert.AreEqual(Path.Combine(folder, ConfigurationSettings.FileName), ConfigurationSettings.DefaultPath);
            StringAssert.EndsWith("slipstream-config.json", ConfigurationSettings.DefaultPath);
        }

        [Test]
        public void RecompLauncherDataHoldsSettingsSavesRecordsAndLogs()
        {
            string previous = Environment.GetEnvironmentVariable(DataPaths.Variable);
            try
            {
                string root = Path.Combine(Path.GetTempPath(), "slipstream-recompdata-settings");
                Environment.SetEnvironmentVariable(DataPaths.Variable, root);
                string data = Path.GetFullPath(root);
                Assert.AreEqual(Path.Combine(data, ConfigurationSettings.FileName), ConfigurationSettings.DefaultPath);
                Assert.AreEqual(Path.Combine(data, SaveGameFile.FileName), SaveGameFile.DefaultPath);
                Assert.AreEqual(Path.Combine(data, FastLapBook.FileName), FastLapBook.DefaultPath);
                Assert.AreEqual(Path.Combine(data, DataPaths.MachineLogFile), DataPaths.MachineLogPath);
                Assert.AreEqual(Path.Combine(data, "cache", DataPaths.PreviewFixtureFile), DataPaths.PreviewFixturePath);

                Environment.SetEnvironmentVariable(DataPaths.Variable, null);
                Assert.IsNull(DataPaths.MachineLogPath);
                Assert.AreEqual(Path.Combine(Path.GetDirectoryName(Application.dataPath), ConfigurationSettings.FileName),
                                ConfigurationSettings.DefaultPath, "without the launcher the portable file is unchanged");
            }
            finally
            {
                Environment.SetEnvironmentVariable(DataPaths.Variable, previous);
            }
        }

        [Test]
        public void TheControlsHitTablesAndOptionListsAreTheMeasuredTables()
        {
            // The two Calibrate Joystick buttons are omitted in this port; Reverse Accelerator
            // moves up into the third row slot, with Ok and the title after it.
            Assert.AreEqual(5, ConfigurationScreen.ControlsRects.Length);
            CollectionAssert.AreEqual(new[] { 25, 43, 281, 61 }, ConfigurationScreen.ControlsRects[0]);
            CollectionAssert.AreEqual(new[] { 25, 65, 281, 83 }, ConfigurationScreen.ControlsRects[1]);
            CollectionAssert.AreEqual(new[] { 25, 87, 281, 105 }, ConfigurationScreen.ControlsRects[2]);
            CollectionAssert.AreEqual(new[] { 100, 169, 195, 187 }, ConfigurationScreen.ControlsRects[3]);
            CollectionAssert.AreEqual(new[] { 100, 10, 220, 28 }, ConfigurationScreen.ControlsRects[4]);

            Assert.AreEqual(1, ConfigurationScreen.ControlsRowAt(25f, 43f), "Player 1 top-left");
            Assert.AreEqual(1, ConfigurationScreen.ControlsRowAt(281f, 61f), "Player 1 bottom-right");
            Assert.AreEqual(2, ConfigurationScreen.ControlsRowAt(100f, 70f), "Player 2");
            Assert.AreEqual(3, ConfigurationScreen.ControlsRowAt(100f, 90f), "Reverse Accelerator");
            Assert.AreEqual(4, ConfigurationScreen.ControlsRowAt(147f, 178f), "Ok");
            Assert.AreEqual(5, ConfigurationScreen.ControlsRowAt(160f, 20f), "title");
            Assert.AreEqual(0, ConfigurationScreen.ControlsRowAt(100f, 110f), "gap where Calibrate 2 was");
            Assert.AreEqual(0, ConfigurationScreen.ControlsRowAt(100f, 150f), "gap above Ok");

            CollectionAssert.AreEqual(new[] { -1, 0, 1, 2 }, ConfigurationScreen.ControlsUp);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, -1 }, ConfigurationScreen.ControlsDown);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, ConfigurationScreen.ControlsLeft);
            CollectionAssert.AreEqual(new[] { -1, -1, -1, -1 }, ConfigurationScreen.ControlsRight);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Controls, 1));
            Assert.AreEqual(2, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Controls, 3));
            Assert.AreEqual(3, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Controls, 4));
            Assert.AreEqual(-1, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.Controls, 5));
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Controls, 0));
            Assert.AreEqual(4, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.Controls, 3));
            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Controls, 1, 0, -1));
            Assert.AreEqual(2, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Controls, 1, 0, 1));
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Controls, 0, 0, -1));
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Controls, 3, 0, 1));
            Assert.AreEqual(-1, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.Controls, 0, -1, 0));
            Assert.AreEqual(31, ConfigurationScreen.ControlsLabelX);
            Assert.AreEqual(200, ConfigurationScreen.ControlsLabelRight);
            Assert.AreEqual(4, ConfigurationScreen.ControlsLabelOffset);
            Assert.AreEqual(204, ConfigurationScreen.ControlsValueLeft);
            Assert.AreEqual(281, ConfigurationScreen.ControlsValueRight);
            Assert.AreEqual(4, ConfigurationScreen.ControlsValueOffset);
            Assert.AreEqual(5, ConfigurationScreen.ControlsTitleRow);

            // 0x490E0: ten rows before the origin subtraction, all in screen coordinates
            Assert.AreEqual(10, ConfigurationScreen.PlayerControlRects.Length);
            CollectionAssert.AreEqual(new[] { 55, 69, 187, 77 }, ConfigurationScreen.PlayerControlRects[0]);
            CollectionAssert.AreEqual(new[] { 193, 69, 256, 77 }, ConfigurationScreen.PlayerControlRects[1]);
            CollectionAssert.AreEqual(new[] { 87, 87, 150, 95 }, ConfigurationScreen.PlayerControlRects[2]);
            CollectionAssert.AreEqual(new[] { 55, 99, 118, 107 }, ConfigurationScreen.PlayerControlRects[3]);
            CollectionAssert.AreEqual(new[] { 122, 99, 185, 107 }, ConfigurationScreen.PlayerControlRects[4]);
            CollectionAssert.AreEqual(new[] { 87, 111, 150, 119 }, ConfigurationScreen.PlayerControlRects[5]);
            CollectionAssert.AreEqual(new[] { 193, 87, 256, 95 }, ConfigurationScreen.PlayerControlRects[6]);
            CollectionAssert.AreEqual(new[] { 193, 99, 256, 107 }, ConfigurationScreen.PlayerControlRects[7]);
            CollectionAssert.AreEqual(new[] { 193, 111, 256, 119 }, ConfigurationScreen.PlayerControlRects[8]);
            CollectionAssert.AreEqual(new[] { 122, 131, 185, 139 }, ConfigurationScreen.PlayerControlRects[9]);
            Assert.AreEqual(1, ConfigurationScreen.PlayerControlsRowAt(55f, 69f), "Movement Control");
            Assert.AreEqual(2, ConfigurationScreen.PlayerControlsRowAt(224f, 73f), "scheme");
            Assert.AreEqual(3, ConfigurationScreen.PlayerControlsRowAt(118f, 91f), "Up");
            Assert.AreEqual(4, ConfigurationScreen.PlayerControlsRowAt(86f, 103f), "Left");
            Assert.AreEqual(5, ConfigurationScreen.PlayerControlsRowAt(153f, 103f), "Right");
            Assert.AreEqual(6, ConfigurationScreen.PlayerControlsRowAt(118f, 115f), "Down");
            Assert.AreEqual(7, ConfigurationScreen.PlayerControlsRowAt(224f, 91f), "Select");
            Assert.AreEqual(8, ConfigurationScreen.PlayerControlsRowAt(224f, 103f), "Fire");
            Assert.AreEqual(9, ConfigurationScreen.PlayerControlsRowAt(224f, 115f), "Accel");
            Assert.AreEqual(10, ConfigurationScreen.PlayerControlsRowAt(153f, 135f), "Ok");
            Assert.AreEqual(0, ConfigurationScreen.PlayerControlsRowAt(40f, 60f), "outside the dialog text");

            CollectionAssert.AreEqual(new[] { -1, -1, 0, 2, 2, 3, 1, 6, 7, 8 }, ConfigurationScreen.PlayerControlUp);
            CollectionAssert.AreEqual(new[] { 2, 6, 3, 5, 5, 9, 7, 8, 9, -1 }, ConfigurationScreen.PlayerControlDown);
            CollectionAssert.AreEqual(new[] { -1, 0, -1, -1, 3, -1, 2, 4, 5, -1 }, ConfigurationScreen.PlayerControlLeft);
            CollectionAssert.AreEqual(new[] { 1, -1, 6, 4, 7, 8, -1, -1, -1, -1 }, ConfigurationScreen.PlayerControlRight);
            Assert.AreEqual(0, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.PlayerControls, 1));
            Assert.AreEqual(9, ConfigurationScreen.ItemForRow(ConfigurationScreen.Panel.PlayerControls, 10));
            Assert.AreEqual(1, ConfigurationScreen.RowForItem(ConfigurationScreen.Panel.PlayerControls, 0));
            Assert.AreEqual(0, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.PlayerControls, 2, 0, -1));
            Assert.AreEqual(3, ConfigurationScreen.NextItem(ConfigurationScreen.Panel.PlayerControls, 2, 0, 1));

            // the two dialog Ok buttons are local (83,75)-(141,90); rendered at origin (39,53)
            CollectionAssert.AreEqual(new[] { 83, 75, 141, 90 }, ConfigurationScreen.CalibrationLocalRects[0]);
            CollectionAssert.AreEqual(new[] { 83, 75, 141, 90 }, ConfigurationScreen.ControlConflictLocalRects[0]);
            CollectionAssert.AreEqual(new[] { 122, 128, 180, 143 }, ConfigurationScreen.CalibrationRects[0]);
            CollectionAssert.AreEqual(new[] { 122, 128, 180, 143 }, ConfigurationScreen.ControlConflictRects[0]);
            Assert.AreEqual(1, ConfigurationScreen.CalibrationRowAt(150f, 135f));
            Assert.AreEqual(1, ConfigurationScreen.ControlConflictRowAt(150f, 135f));
            Assert.AreEqual(39, ConfigurationScreen.DialogOriginX);
            Assert.AreEqual(53, ConfigurationScreen.DialogOriginY);
        }

        [Test]
        public void TheControlRecordsAndStartupFallbackMatchTheOriginals()
        {
            var settings = ConfigurationSettings.Defaults();
            Assert.AreEqual(1, settings.controls1.scheme, "0x492BA starts as Joystick 1");
            Assert.AreEqual(0x4B, settings.controls1.left);
            Assert.AreEqual(0x4D, settings.controls1.right);
            Assert.AreEqual(0x48, settings.controls1.up);
            Assert.AreEqual(0x50, settings.controls1.down);
            Assert.AreEqual(ControlBinding.DefaultPlayer1Accel, settings.controls1.accel,
                            "the port's default gamepad Accelerate button");
            Assert.AreEqual(ControlBinding.CodeJ1RightTrigger, settings.controls1.accel, "J1RT");
            Assert.AreEqual(ControlBinding.DefaultPlayer1Fire, settings.controls1.fire,
                            "the port's default gamepad Shoot button");
            Assert.AreEqual(ControlBinding.CodeJ1B1, settings.controls1.fire, "J1B1 (south)");
            Assert.AreEqual(ControlBinding.DefaultPlayer1Select, settings.controls1.select,
                            "the port's default gamepad Select button");
            Assert.AreEqual(ControlBinding.CodeJ1B2, settings.controls1.select, "J1B2 (east)");
            Assert.AreEqual(0, settings.controls2.scheme);
            Assert.AreEqual(0x18, settings.controls2.left);
            Assert.AreEqual(0x19, settings.controls2.right);
            Assert.AreEqual(0x10, settings.controls2.up);
            Assert.AreEqual(0x1E, settings.controls2.down);
            Assert.AreEqual(0x32, settings.controls2.accel);
            Assert.AreEqual(0x2D, settings.controls2.fire);
            Assert.AreEqual(0x2C, settings.controls2.select);
            Assert.IsFalse(settings.reverseAccelerator, "[0x493E8] = 0");
            Assert.IsFalse(settings.joystick1.calibrated);
            Assert.IsFalse(settings.joystick2.calibrated);

            // FUN_0004989C: no joystick in port 1 turns the Joystick 1 default into arrows +
            // Space/Alt/Ctrl (also for the port's right-trigger +A default)
            var p1 = ControlBinding.Player1Default();
            p1.ApplyDeviceFallback(false, false, true);
            Assert.AreEqual(0, p1.scheme);
            Assert.AreEqual(0x4B, p1.left);
            Assert.AreEqual(0x4D, p1.right);
            Assert.AreEqual(0x48, p1.up);
            Assert.AreEqual(0x50, p1.down);
            Assert.AreEqual(0x39, p1.accel);
            Assert.AreEqual(0x38, p1.fire);
            Assert.AreEqual(0x1D, p1.select);

            var p1WithJoystick = ControlBinding.Player1Default();
            p1WithJoystick.ApplyDeviceFallback(true, false, true);
            Assert.AreEqual(1, p1WithJoystick.scheme);
            Assert.AreEqual(ControlBinding.CodeJ1RightTrigger, p1WithJoystick.accel);

            var p2 = ControlBinding.Player2Default();
            p2.ApplyDeviceFallback(false, false, true);
            Assert.AreEqual(0, p2.scheme, "P2's keyboard record is not changed");
            Assert.AreEqual(0x32, p2.accel);

            var mouse = ControlBinding.Player1KeyboardDefault();
            mouse.scheme = ControlBinding.SchemeMouse;
            mouse.ApplyDeviceFallback(false, false, false);
            Assert.AreEqual(0, mouse.scheme, "a missing mouse falls back to Keyboard");

            // FUN_00049D12 cycles four schemes with a mouse, three without
            Assert.AreEqual(1, ControlBinding.NextScheme(0));
            Assert.AreEqual(2, ControlBinding.NextScheme(1));
            Assert.AreEqual(3, ControlBinding.NextScheme(2));
            Assert.AreEqual(0, ControlBinding.NextScheme(3));
            Assert.AreEqual(0, ControlBinding.NextScheme(2, false));

            // the key-name table at 0x201BF
            Assert.AreEqual("A", ControlCodes.Name(0x1E));
            Assert.AreEqual("Z", ControlCodes.Name(0x2C));
            Assert.AreEqual("0", ControlCodes.Name(0x0B));
            Assert.AreEqual("Ctrl", ControlCodes.Name(0x1D));
            Assert.AreEqual("Alt", ControlCodes.Name(0x38));
            Assert.AreEqual("Spc", ControlCodes.Name(0x39));
            Assert.AreEqual("Tab", ControlCodes.Name(0x0F));
            Assert.AreEqual("Ent", ControlCodes.Name(0x1C));
            Assert.AreEqual("Bsp", ControlCodes.Name(0x0E));
            Assert.AreEqual("\u2191", ControlCodes.Name(0x48));
            Assert.AreEqual("\u2193", ControlCodes.Name(0x50));
            Assert.AreEqual("\u2190", ControlCodes.Name(0x4B));
            Assert.AreEqual("\u2192", ControlCodes.Name(0x4D));
            Assert.AreEqual("LMB", ControlCodes.Name(0x80));
            Assert.AreEqual("RMB", ControlCodes.Name(0x81));
            Assert.AreEqual("J1B1", ControlCodes.Name(0x82));
            Assert.AreEqual("J2B2", ControlCodes.Name(0x85));
            Assert.AreEqual("J1LB", ControlCodes.Name(ControlBinding.CodeJ1LeftShoulder));
            Assert.AreEqual("J1RB", ControlCodes.Name(ControlBinding.CodeJ1RightShoulder));
            Assert.AreEqual("J1LT", ControlCodes.Name(ControlBinding.CodeJ1LeftTrigger));
            Assert.AreEqual("J1RT", ControlCodes.Name(ControlBinding.CodeJ1RightTrigger));
            Assert.AreEqual("J2LB", ControlCodes.Name(ControlBinding.CodeJ2LeftShoulder));
            Assert.AreEqual("J2RB", ControlCodes.Name(ControlBinding.CodeJ2RightShoulder));
            Assert.AreEqual("J2LT", ControlCodes.Name(ControlBinding.CodeJ2LeftTrigger));
            Assert.AreEqual("J2RT", ControlCodes.Name(ControlBinding.CodeJ2RightTrigger));
            Assert.AreEqual("J1B3", ControlCodes.Name(ControlBinding.CodeJ1B3));
            Assert.AreEqual("J1B4", ControlCodes.Name(ControlBinding.CodeJ1B4));
            Assert.AreEqual("J2B3", ControlCodes.Name(ControlBinding.CodeJ2B3));
            Assert.AreEqual("J2B4", ControlCodes.Name(ControlBinding.CodeJ2B4));
            Assert.IsTrue(ControlCodes.TryDecodeJoystickCode(ControlBinding.CodeJ1LeftTrigger,
                                                             out int port, out int control));
            Assert.AreEqual(0, port);
            Assert.AreEqual(4, control);
            Assert.IsTrue(ControlCodes.TryDecodeJoystickCode(ControlBinding.CodeJ2RightTrigger,
                                                             out port, out control));
            Assert.AreEqual(1, port);
            Assert.AreEqual(5, control);
            Assert.IsTrue(ControlCodes.TryDecodeJoystickCode(ControlBinding.CodeJ1B3,
                                                             out port, out control));
            Assert.AreEqual(0, port);
            Assert.AreEqual(6, control);
            Assert.IsTrue(ControlCodes.TryDecodeJoystickCode(ControlBinding.CodeJ2B4,
                                                             out port, out control));
            Assert.AreEqual(1, port);
            Assert.AreEqual(7, control);
            Assert.AreEqual(ControlBinding.CodeJ1RightShoulder,
                            ControlCodes.CodeForJoystickControl(0, 3));
            Assert.AreEqual(ControlBinding.CodeJ2LeftTrigger,
                            ControlCodes.CodeForJoystickControl(1, 4));
            Assert.AreEqual(ControlBinding.CodeJ1B4,
                            ControlCodes.CodeForJoystickControl(0, 7));
            Assert.AreEqual(ControlBinding.CodeJ2B3,
                            ControlCodes.CodeForJoystickControl(1, 6));
            Assert.IsFalse(ControlCodes.IsKnown(0xFF));
            Assert.AreEqual(0x39, ControlCodes.FromKey(UnityEngine.InputSystem.Key.Space));
            Assert.AreEqual(0x48, ControlCodes.FromKey(UnityEngine.InputSystem.Key.UpArrow));
            CollectionAssert.AreEqual(new[] { "Keyboard", "Joystick 1", "Joystick 2", "Mouse" },
                                      ConfigurationArt.ControlSchemeNames);
        }

        [Test]
        public void TheGuestControlRecordsTakeTheSchemesAndTheMachinesDeliveryKeys()
        {
            // The guest machine's record (0x492BA / 0x492CA): each scheme is the original's own
            // (FUN_00059904 reads the gameport for Joystick 1/2, its motion counters for Mouse),
            // while the seven words stay the scan codes the plugin presses (g_player1_keys/g_player2_keys).
            var p1 = ControlBinding.MachineRecord(ControlBinding.Player1Default(), 1);
            Assert.AreEqual(ControlBinding.SchemeJoystick1, p1.scheme);
            Assert.AreEqual(0x4B, p1.left);
            Assert.AreEqual(0x4D, p1.right);
            Assert.AreEqual(0x48, p1.up);
            Assert.AreEqual(0x50, p1.down);
            Assert.AreEqual(0x39, p1.accel, "Space");
            Assert.AreEqual(0x38, p1.fire, "Alt");
            Assert.AreEqual(0x1D, p1.select, "Ctrl");

            var p2 = ControlBinding.Player2Default();
            p2.scheme = ControlBinding.SchemeJoystick2;
            var p2Record = ControlBinding.MachineRecord(p2, 2);
            Assert.AreEqual(ControlBinding.SchemeJoystick2, p2Record.scheme);
            Assert.AreEqual(0x32, p2Record.accel, "M");
            Assert.AreEqual(0x2D, p2Record.fire, "X");
            Assert.AreEqual(0x2C, p2Record.select, "Z");

            var mouse = ControlBinding.Player1KeyboardDefault();
            mouse.scheme = ControlBinding.SchemeMouse;
            var mouseRecord = ControlBinding.MachineRecord(mouse, 1);
            Assert.AreEqual(ControlBinding.SchemeMouse, mouseRecord.scheme,
                            "the guest's own mouse scheme (FUN_00059904 scheme 3) reads its motion counters");
            Assert.AreEqual(0x39, mouseRecord.accel, "its buttons are still the keys the plugin presses");
            Assert.AreEqual(0x38, mouseRecord.fire);
            Assert.AreEqual(0x1D, mouseRecord.select);
            Assert.AreEqual(ControlBinding.SchemeKeyboard, ControlBinding.MachineRecord(null, 1).scheme);

            byte[] bytes = ControlBinding.MachineRecord(ControlBinding.Player1Default(), 1).ToRecordBytes();
            Assert.AreEqual(16, bytes.Length);
            Assert.AreEqual(1, bytes[0], "scheme, little endian");
            Assert.AreEqual(0, bytes[1]);
            Assert.AreEqual(0x4B, bytes[2], "left at +0x02");
            Assert.AreEqual(0x39, bytes[10], "accel at +0x0A");
            Assert.AreEqual(0x1D, bytes[14], "select at +0x0E");
        }

        [Test]
        public void ControlConflictsAndPersistenceFollowTheOriginalRules()
        {
            var keyboard1 = ControlBinding.Player1KeyboardDefault();
            var keyboard2 = ControlBinding.Player2Default();
            Assert.IsFalse(ControlBinding.HasConflict(keyboard1, keyboard2), "the defaults do not share a key");

            keyboard2.fire = keyboard1.fire;
            Assert.IsTrue(ControlBinding.HasConflict(keyboard1, keyboard2), "a shared key is a conflict");

            var joystick1 = ControlBinding.Player1Default();
            var joystick2 = ControlBinding.Player2Default();
            joystick2.scheme = ControlBinding.SchemeJoystick1;
            Assert.IsTrue(ControlBinding.HasConflict(joystick1, joystick2), "the same joystick port conflicts");
            joystick2.scheme = ControlBinding.SchemeJoystick2;
            Assert.IsFalse(ControlBinding.HasConflict(joystick1, joystick2));
            joystick2.accel = joystick1.select;
            Assert.IsTrue(ControlBinding.HasConflict(joystick1, joystick2), "a shared button conflicts");

            string path = Path.Combine(Path.GetTempPath(), "slipstream-controls-" +
                                                           Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            try
            {
                var settings = ConfigurationSettings.Defaults();
                settings.controls1.scheme = 2;
                settings.controls1.left = 0x1E;
                settings.controls1.accel = 0x84;
                settings.controls2.scheme = 3;
                settings.controls2.select = 0x80;
                settings.reverseAccelerator = true;
                settings.joystick1.Set(-0.8f, 0.9f, -0.7f, 0.75f);
                Assert.IsTrue(settings.Save(path));
                string json = File.ReadAllText(path);
                StringAssert.Contains("\"reverseAccelerator\": true", json);
                StringAssert.Contains("\"controls1\"", json);

                var loaded = ConfigurationSettings.Load(path);
                Assert.AreEqual(2, loaded.controls1.scheme);
                Assert.AreEqual(0x1E, loaded.controls1.left);
                Assert.AreEqual(0x84, loaded.controls1.accel);
                Assert.AreEqual(3, loaded.controls2.scheme);
                Assert.AreEqual(0x80, loaded.controls2.select);
                Assert.IsTrue(loaded.reverseAccelerator);
                Assert.IsTrue(loaded.joystick1.calibrated);
                Assert.AreEqual(-0.8f, loaded.joystick1.axis1Min, 0.0001f);
                Assert.AreEqual(0.9f, loaded.joystick1.axis1Max, 0.0001f);
                Assert.AreEqual(-0.7f, loaded.joystick1.axis2Min, 0.0001f);
                Assert.AreEqual(0.75f, loaded.joystick1.axis2Max, 0.0001f);

                // out-of-range schemes/codes are repaired to the keyboard defaults
                File.WriteAllText(path, "{\"controls1\":{\"scheme\":9,\"left\":999,\"fire\":-4}}");
                var repaired = ConfigurationSettings.Load(path);
                Assert.AreEqual(0, repaired.controls1.scheme);
                Assert.AreEqual(0x4B, repaired.controls1.left);
                Assert.AreEqual(0x38, repaired.controls1.fire);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void TheArchiveGivesTheControlsStringTableAndDialogs()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            var art = new ConfigurationArt();
            try
            {
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());

                var controls = art.Table("controls", 0);
                Assert.AreEqual("Controls", controls.Get("TITL"));
                Assert.AreEqual("Player 1 Controls", controls.Get("PLY1"));
                Assert.AreEqual("Player 2 Controls", controls.Get("PLY2"));
                Assert.AreEqual("Calibrate Joystick 1", controls.Get("CAL1"));
                Assert.AreEqual("Calibrate Joystick 2", controls.Get("CAL2"));
                Assert.AreEqual("Reverse Accelerator:", controls.Get("REVA"));
                Assert.AreEqual("Off", controls.Get("OFF0"));
                Assert.AreEqual("On", controls.Get("OFF1"));
                Assert.AreEqual("Ok", controls.Get("BUT1"));
                Assert.AreEqual("Movement Control:", controls.Get("DEFM"));
                Assert.AreEqual("Up: %s", controls.Get("DEF0"));
                Assert.AreEqual("Down: %s", controls.Get("DEF1"));
                Assert.AreEqual("Left: %s", controls.Get("DEF2"));
                Assert.AreEqual("Right: %s", controls.Get("DEF3"));
                Assert.AreEqual("Select: %s", controls.Get("DEF4"));
                Assert.AreEqual("Fire: %s", controls.Get("DEF5"));
                Assert.AreEqual("Accel: %s", controls.Get("DEF6"));
                Assert.AreEqual("Ok", controls.Get("DEFO"));
                Assert.AreEqual("Joystick port not present or joystick not plugged in.", controls.Get("JCT1"));
                Assert.AreEqual("Move the joystick to all extremes then return it to the centre. Click 'Ok' when done.",
                                controls.Get("JCT2"));
                Assert.AreEqual("Controls Conflict", controls.Get("CNFT"));
                Assert.AreEqual("Warning: Player 1 and Player 2 are sharing some controls. Split screen mode will not operate correctly.",
                                controls.Get("CONF"));
                Assert.AreEqual("Ok", controls.Get("JCB1"));

                Assert.AreEqual("Commandes", art.Table("controls", 1).Get("TITL"));
                Assert.AreEqual("Steuerung", art.Table("controls", 2).Get("TITL"));
                Assert.IsNotNull(art.ControlsDialog, "CONTROLS.SPR is loaded for the Player Controls dialog");
                Assert.IsNotNull(art.ControlsBlock, "CONBLOCK.SPR is loaded");
                Assert.IsNotNull(art.JoyCal, "JOYCAL.SPR is loaded for calibration/conflict");
                Assert.IsNotNull(art.JoyCalD, "JOYCALD.SPR is loaded");
                Assert.AreEqual(233, art.ControlsDialog.rect.width);
                Assert.AreEqual(100, art.ControlsDialog.rect.height);
                Assert.AreEqual(133, art.ControlsBlock.rect.width);
                Assert.AreEqual(35, art.ControlsBlock.rect.height);

                // FUN_00048d43 / FUN_00049065 / FUN_000489e8 / FUN_00048aa1 colours and dialog metrics.
                Assert.AreEqual(new Color32(121, 121, 121, 255),
                                art.PaletteColour(ConfigurationArt.PlayerControlsInk));
                Assert.AreEqual(new Color32(101, 0, 0, 255),
                                art.PaletteColour(ConfigurationArt.PlayerControlsHighlight));
                Assert.AreEqual(new Color32(182, 210, 238, 255),
                                art.PaletteColour(ConfigurationArt.DialogButtonLeft));
                Assert.AreEqual(new Color32(190, 214, 242, 255),
                                art.PaletteColour(ConfigurationArt.DialogButtonTop));
                Assert.AreEqual(new Color32(80, 113, 153, 255),
                                art.PaletteColour(ConfigurationArt.DialogButtonRight));
                Assert.AreEqual(new Color32(72, 105, 145, 255),
                                art.PaletteColour(ConfigurationArt.DialogButtonBottom));
                Assert.AreEqual(8, ConfigurationScreen.SmallGlyphHeight);
                Assert.AreEqual(9, ConfigurationScreen.DialogLinePitch);
                Assert.AreEqual(3, ConfigurationScreen.DialogButtonLabelOffset);
                Assert.AreEqual(54, ConfigurationScreen.DialogMessageLeft);
                Assert.AreEqual(88, ConfigurationScreen.DialogMessageTop);
                Assert.AreEqual(256, ConfigurationScreen.DialogMessageRight);
                Assert.AreEqual(54, ConfigurationScreen.PlayerControlsBlockLeft);
                Assert.AreEqual(86, ConfigurationScreen.PlayerControlsBlockTop);

                // FUN_000491ae blits JOYCALD/JOYCAL at (0,0) under the interior clip: the slice is
                // the picture's own (left+1,top+1)-(right-1,bottom-1) pixels.
                var normal = art.DialogButtonBody(false, ConfigurationScreen.CalibrationLocalRects[0],
                                                  "test normal");
                var hover = art.DialogButtonBody(true, ConfigurationScreen.CalibrationLocalRects[0],
                                                 "test hover");
                Assert.IsNotNull(normal);
                Assert.IsNotNull(hover);
                Assert.AreEqual(new Rect(84, 10, 57, 14), normal.rect);
                Assert.AreEqual(new Rect(84, 10, 57, 14), hover.rect);
                Assert.AreNotSame(normal.texture, hover.texture, "normal uses JOYCALD, hover JOYCAL");
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheDialogMessagesWrapAndJustifyLikeFUN29df4AndFUN2a51b()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            try
            {
                // 15..217 local box, SMALL.FNT advances, then FUN_0002a51b's 1/256-pixel
                // extra-width distribution over the spaces of each wrapped line.
                Assert.AreEqual(
                    "Joystick<space=15>port<space=16>not<space=16>present<space=16>or\n" +
                    "joystick not plugged in.",
                    ConfigurationScreen.FormatDialogMessage(
                        "Joystick port not present or joystick not plugged in."));
                Assert.AreEqual(
                    "Move<space=9>the<space=9>joystick<space=10>to<space=9>all<space=9>extremes\n" +
                    "then<space=7>return<space=7>it<space=7>to<space=8>the<space=7>centre.<space=7>Click\n" +
                    "'Ok' when done.",
                    ConfigurationScreen.FormatDialogMessage(
                        "Move the joystick to all extremes then return it to the centre. Click 'Ok' when done."));
                Assert.AreEqual(
                    "Warning:<space=8>Player<space=8>1<space=8>and<space=8>Player<space=8>2<space=8>are\n" +
                    "sharing<space=8>some<space=9>controls.<space=8>Split<space=9>screen\n" +
                    "mode will not operate correctly.",
                    ConfigurationScreen.FormatDialogMessage(
                        "Warning: Player 1 and Player 2 are sharing some controls. Split screen mode will not operate correctly."));
            }
            finally
            {
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheArchiveGivesTheTwoLanguagesStringTables()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            var art = new ConfigurationArt();
            try
            {
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());

                var config = art.Table("config", 0);
                Assert.AreEqual("Configuration", config.Get("TITL"));
                Assert.AreEqual("General", config.Get("BUT1"));
                Assert.AreEqual("Continue", config.Get("BUT4"));
                Assert.AreEqual("Sound", config.Get("BUT6"));

                var configFrench = art.Table("config", 1);
                Assert.AreEqual("Générale", configFrench.Get("BUT1"));
                Assert.AreEqual("Commandes", configFrench.Get("BUT2"));
                Assert.AreEqual("Son", configFrench.Get("BUT6"));

                var configGerman = art.Table("config", 2);
                Assert.AreEqual("Konfiguration", configGerman.Get("TITL"));
                Assert.AreEqual("Verschiedenes", configGerman.Get("BUT1"));
                Assert.AreEqual("Weiter", configGerman.Get("BUT4"));

                var general = art.Table("general", 0);
                Assert.AreEqual("Rear Monitor:", general.Get("CAT1"));
                Assert.AreEqual("Weapons Monitor:", general.Get("CAT2"));
                Assert.AreEqual("Language:", general.Get("CAT3"));
                Assert.AreEqual("Track map:", general.Get("CAT4"));
                Assert.AreEqual("Speed Display:", general.Get("CAT5"));
                Assert.AreEqual("Ok", general.Get("BUT1"));
                Assert.AreEqual("General", general.Get("TITL"));
                Assert.AreEqual("Off", general.Get("OFF0"));
                Assert.AreEqual("On", general.Get("OFF1"));

                var generalFrench = art.Table("general", 1);
                Assert.AreEqual("Moniteur arrière:", generalFrench.Get("CAT1"));
                Assert.AreEqual("Général", generalFrench.Get("TITL"));

                var generalGerman = art.Table("general", 2);
                Assert.AreEqual("Waffenmonitor:", generalGerman.Get("CAT2"));
                Assert.AreEqual("Aus", generalGerman.Get("OFF0"));
                Assert.AreEqual("Ein", generalGerman.Get("OFF1"));

                CollectionAssert.AreEqual(new[] { "English", "Francais", "Deutsch" }, ConfigurationArt.LanguageNames);
                Assert.AreEqual("mph", ConfigurationArt.SpeedLabel(0));
                Assert.AreEqual("km/h", ConfigurationArt.SpeedLabel(1));
                Assert.AreEqual("km/h", ConfigurationArt.SpeedLabel(7), "any non-zero value is km/h");

                var detail = art.Table("detail", 0);
                Assert.AreEqual("Detail", detail.Get("TITL"));
                Assert.AreEqual("Ok", detail.Get("BUT1"));
                Assert.AreEqual("Détail", art.Table("detail", 1).Get("TITL"));
                Assert.AreEqual("Details", art.Table("detail", 2).Get("TITL"));

                var diff = art.Table("diff", 0);
                Assert.AreEqual("Level:", diff.Get("CAT1"));
                Assert.AreEqual("Damage:", diff.Get("CAT2"));
                Assert.AreEqual("Ok", diff.Get("BUT1"));
                Assert.AreEqual("Difficulty", diff.Get("TITL"));
                Assert.AreEqual("Off", diff.Get("OFF0"));
                Assert.AreEqual("On", diff.Get("OFF1"));
                Assert.AreEqual("Easy", diff.Get("LEV0"));
                Assert.AreEqual("Normal", diff.Get("LEV1"));
                Assert.AreEqual("Hard", diff.Get("LEV2"));

                var diffFrench = art.Table("diff", 1);
                Assert.AreEqual("Niveau", diffFrench.Get("CAT1"));
                Assert.AreEqual("Dommage", diffFrench.Get("CAT2"));
                Assert.AreEqual("Difficulté", diffFrench.Get("TITL"));
                Assert.AreEqual("Facile", diffFrench.Get("LEV0"));
                Assert.AreEqual("Difficile", diffFrench.Get("LEV2"));

                var diffGerman = art.Table("diff", 2);
                Assert.AreEqual("Schaden:", diffGerman.Get("CAT2"));
                Assert.AreEqual("Schwierigkeitsgrad", diffGerman.Get("TITL"));
                Assert.AreEqual("Leicht", diffGerman.Get("LEV0"));
                Assert.AreEqual("Schwer", diffGerman.Get("LEV2"));
                Assert.AreEqual("Aus", diffGerman.Get("OFF0"));
                Assert.AreEqual("Ein", diffGerman.Get("OFF1"));

                var sound = art.Table("sound", 0);
                Assert.AreEqual("Sound Effects:", sound.Get("CAT1"));
                Assert.AreEqual("Engine Sounds:", sound.Get("CAT2"));
                Assert.AreEqual("Speech:", sound.Get("CAT3"));
                Assert.AreEqual("Music:", sound.Get("CAT4"));
                Assert.AreEqual("Ok", sound.Get("BUT1"));
                Assert.AreEqual("Sound", sound.Get("TITL"));
                Assert.AreEqual("Off", sound.Get("OFF0"));
                Assert.AreEqual("On", sound.Get("OFF1"));
                Assert.AreEqual("Off", sound.Get("ENG0"));
                Assert.AreEqual("Quiet", sound.Get("ENG1"));
                Assert.AreEqual("Normal", sound.Get("ENG2"));

                var soundFrench = art.Table("sound", 1);
                Assert.AreEqual("Effets sonores:", soundFrench.Get("CAT1"));
                Assert.AreEqual("Bruit des moteurs:", soundFrench.Get("CAT2"));
                Assert.AreEqual("Dialogues:", soundFrench.Get("CAT3"));
                Assert.AreEqual("Musique:", soundFrench.Get("CAT4"));
                Assert.AreEqual("Son", soundFrench.Get("TITL"));
                Assert.AreEqual("Léger", soundFrench.Get("ENG1"));

                var soundGerman = art.Table("sound", 2);
                Assert.AreEqual("Soundeffekte:", soundGerman.Get("CAT1"));
                Assert.AreEqual("Triebwerksgeräusche:", soundGerman.Get("CAT2"));
                Assert.AreEqual("Sprache:", soundGerman.Get("CAT3"));
                Assert.AreEqual("Musik:", soundGerman.Get("CAT4"));
                Assert.AreEqual("Sound", soundGerman.Get("TITL"));
                Assert.AreEqual("Aus", soundGerman.Get("ENG0"));
                Assert.AreEqual("Leise", soundGerman.Get("ENG1"));
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheFontAssetFindsTheDecodedAccentedGlyphs()
        {
            // CNFFONT's glyphs are CP437 byte codes and the string tables are decoded to Unicode,
            // so TMP has to key the glyph under the decoded character: French 'é' is byte 0x82.
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            TMP_FontAsset asset = null;
            try
            {
                var font = FontFile.Parse(Read("cnffont.fnt"), "cnffont.fnt").Value;
                asset = TmpFontBuilder.Build(font, "cnffont test");
                Assert.IsNotNull(asset);
                Assert.IsTrue(asset.characterLookupTable.TryGetValue('é', out TMP_Character accent),
                              "U+00E9 resolves to the glyph at code 0x82");
                Assert.AreEqual(TmpFontBuilder.AtlasRect(font, 0x82), accent.glyph.glyphRect);
                Assert.IsTrue(asset.characterLookupTable.TryGetValue('ö', out TMP_Character umlaut),
                              "U+00F6 resolves to the glyph at code 0x94 (Auflösung)");
                Assert.AreEqual(TmpFontBuilder.AtlasRect(font, 0x94), umlaut.glyph.glyphRect);
                Assert.IsTrue(asset.characterLookupTable.TryGetValue('O', out _), "ASCII still resolves");
            }
            finally
            {
                if (asset != null)
                {
                    UnityEngine.Object.DestroyImmediate(asset.material);
                    UnityEngine.Object.DestroyImmediate(asset);
                }
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }

        [Test]
        public void TheBodySliceIsGaragebAtTheSameScreenCoordinatesAndHoverIsGaragea()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var contentSettings = OpenContent();
            var art = new ConfigurationArt();
            try
            {
                Assert.IsTrue(art.TryBuild(out var problem), problem?.ToString());

                // the palette is GARAGEA's: the border indices and CNFFONT's ink 0xB1
                // (the eight-bit values are MenuArt.PaletteToRgb's own truncation of v*255/63)
                Assert.AreEqual("cnffont.fnt", ConfigurationArt.FontId);
                Assert.AreEqual("garagea.spr", FontPaletteTable.ScreenFor(ConfigurationArt.FontId));
                Assert.AreEqual(new Color32(194, 194, 194, 255), art.PaletteColour(ConfigurationArt.EdgeTop));
                Assert.AreEqual(new Color32(222, 222, 222, 255), art.PaletteColour(ConfigurationArt.EdgeLeft));
                Assert.AreEqual(new Color32(48, 48, 48, 255), art.PaletteColour(ConfigurationArt.EdgeDark));
                Assert.AreEqual(new Color32(242, 242, 255, 255), art.PaletteColour(0xB1), "CNFFONT's white face");
                Assert.AreEqual(new Color32(20, 40, 52, 255), art.PaletteColour(0x72), "CNFFONT's drop shadow");

                // General row 1: (25,43)-(157,61) -> the inside is 131x17, texture rectangle bottom-up
                var rect = ConfigurationScreen.RootRects[1];
                var normal = art.BodySprite(false, rect, "normal");
                var hover = art.BodySprite(true, rect, "hover");
                Assert.IsNotNull(normal);
                Assert.IsNotNull(hover);
                Assert.AreEqual(new Rect(26f, 139f, 131f, 17f), normal.rect);
                Assert.AreEqual(normal.rect, hover.rect);
                Assert.AreNotSame(normal.texture, hover.texture, "hover draws GARAGEA, not GARAGEB");

                // one interior pixel is GARAGEB's own index resolved through GARAGEA's palette.
                // The texture rectangles are bottom-up, so the fifth interior row from the bottom
                // is texture y = rect.y + 5 = screen row 55.
                var overlay = SpriteFile.Parse(Read("garageb.spr"), "garageb.spr").Value;
                int screenX = rect[0] + 1 + 5;
                int screenY = rect[3] - 1 - 5;
                var pixels = normal.texture.GetPixels32();
                int tx = (int)normal.rect.x + 5;
                int ty = (int)normal.rect.y + 5;
                var actual = pixels[ty * normal.texture.width + tx];
                int index = overlay.Indices[screenY * 320 + screenX];
                Assert.AreEqual(art.PaletteColour(index), actual);
                Assert.AreEqual(new Color32(210, 210, 210, 255), actual, "GARAGEB index 0x28 through GARAGEA");

                // CNFBLOCK is index 0xA5 on transparent 0: the block is mostly clear with light-blue ink
                var block = art.Block;
                Assert.AreEqual(119, block.texture.width);
                Assert.AreEqual(19, block.texture.height);
                int clear = 0, ink = 0;
                var inkColour = art.PaletteColour(ConfigurationArt.BlockInk);
                foreach (var pixel in block.texture.GetPixels32())
                {
                    if (pixel.a == 0) clear++;
                    else if (pixel.r == inkColour.r && pixel.g == inkColour.g && pixel.b == inkColour.b) ink++;
                }
                Assert.Greater(clear, 1000);
                Assert.Greater(ink, 500);
            }
            finally
            {
                art.Release();
                ContentRuntime.Shutdown();
                UnityEngine.Object.DestroyImmediate(contentSettings);
            }
        }
    }
}
