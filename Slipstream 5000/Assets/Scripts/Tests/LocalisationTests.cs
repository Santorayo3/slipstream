// The three-language mechanism (docs/formats/st.md, docs/formats/configuration.md): the language word
// selects `<screen>.st<n>`, and every implemented screen reads its labels from that table.
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Editor;
using Slipstream.Game;
using UnityEngine;

namespace Slipstream.Tests
{
    public class LocalisationTests
    {
        static string Archive()
        {
            string path = Path.Combine(BuildAudit.RepositoryRoot(), "res", "game", "SLIPCD.RES");
            return File.Exists(path) ? path : null;
        }

        static ContentSettings OpenContent()
        {
            if (Archive() == null) Assert.Ignore("res/game/SLIPCD.RES is not present");
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-localisation-tests-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
            return settings;
        }

        [SetUp]
        public void UseDefaultLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        [TearDown]
        public void ClearLanguage()
        {
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
        }

        static void SetLanguage(int language)
        {
            ConfigurationSettings.Use(new ConfigurationSettings { language = language });
        }

        [Test]
        public void TheLanguageWordSelectsTheTableOfTheSameStem()
        {
            Assert.AreEqual(0, Localisation.Language);
            Assert.AreEqual("mainmenu.st0", Localisation.TableId("mainmenu"));
            Assert.AreEqual("mainmenu.st1", Localisation.TableId("mainmenu", 1));
            Assert.AreEqual("garage.st2", Localisation.TableId("garage", 2));
            Assert.AreEqual("viewcar.st2", Localisation.TableId("viewcar", 99), "a bad language clamps to German");

            Assert.IsTrue(Localisation.TrySplitTableId("ch_team.st1", out string stem));
            Assert.AreEqual("ch_team", stem);
            Assert.IsFalse(Localisation.TrySplitTableId("ch_team.st3", out _), "only three languages exist");
            Assert.IsFalse(Localisation.TrySplitTableId("ch_team.spr", out _));

            SetLanguage(1);
            Assert.AreEqual(1, Localisation.Language);
            Assert.AreEqual("mainmenu.st1", Localisation.ResolveTableId("mainmenu.st0"));
            Assert.AreEqual("mainmenu.st1", Localisation.ResolveTableId("mainmenu.st2"));
            Assert.AreEqual("stars.spr", Localisation.ResolveTableId("stars.spr"), "non-tables are untouched");
        }

        [Test]
        public void EveryImplementedScreenReadsTheChosenLanguage()
        {
            var content = OpenContent();
            try
            {
                Assert.IsTrue(MenuArt.TryReadLabel("OPT1", 0, out string menu0, out _));
                Assert.IsTrue(MenuArt.TryReadLabel("OPT1", 1, out string menu1, out _));
                Assert.IsTrue(MenuArt.TryReadLabel("OPT1", 2, out string menu2, out _));
                Assert.AreEqual("One Player", menu0);
                Assert.AreEqual("Un Joueur", menu1);
                Assert.AreEqual("Ein Spieler", menu2);

                var garage = new GarageArt();
                Assert.IsTrue(garage.TryBuild(1, 0, out var problem), problem?.ToString());
                Assert.AreEqual("Weapons", garage.Label("BUT1"));
                Assert.AreEqual("Cancel", garage.Label("CANC"));
                Assert.IsTrue(garage.ReloadStrings(1, out problem), problem?.ToString());
                Assert.AreEqual(1, garage.Language);
                Assert.AreEqual("Armes", garage.Label("BUT1"));
                Assert.AreEqual("Annuler", garage.Label("CANC"));
                Assert.IsTrue(garage.ReloadStrings(2, out problem), problem?.ToString());
                Assert.AreEqual("Waffen", garage.Label("BUT1"));
                Assert.AreEqual("Abbrechen", garage.Label("CANC"));

                var track = new TrackSelectArt();
                Assert.IsTrue(track.TryBuild(0, out problem), problem?.ToString());
                Assert.AreEqual("Choose Track", track.TitleText);
                Assert.IsTrue(track.ReloadTitle(1, out problem), problem?.ToString());
                Assert.AreEqual("Choisir le circuit", track.TitleText);
                Assert.IsTrue(track.ReloadTitle(2, out problem), problem?.ToString());
                Assert.AreEqual("Strecke wählen", track.TitleText);

                var vehicle = new VehicleArt();
                Assert.IsTrue(vehicle.TryBuild(0, out problem), problem?.ToString());
                Assert.AreEqual("SELECT YOUR VEHICLE", vehicle.TextOf(VehicleArt.TitleTag, out _));
                Assert.AreEqual("View", vehicle.TextOf("OPT3", out _));
                Assert.IsTrue(vehicle.ReloadStrings(1, out problem), problem?.ToString());
                Assert.AreEqual("SELECTIONNER UN VEHICULE", vehicle.TextOf(VehicleArt.TitleTag, out _));
                Assert.AreEqual("Vue", vehicle.TextOf("OPT3", out _));
                Assert.IsTrue(vehicle.ReloadStrings(2, out problem), problem?.ToString());
                Assert.AreEqual("Sehen", vehicle.TextOf("OPT3", out _));

                Assert.IsTrue(vehicle.TryBuildView(7, 0, out var viewEnglish, out problem), problem?.ToString());
                Assert.IsTrue(vehicle.TryBuildView(7, 1, out var viewFrench, out problem), problem?.ToString());
                Assert.IsTrue(vehicle.TryBuildView(7, 2, out var viewGerman, out problem), problem?.ToString());
                Assert.LessOrEqual(viewEnglish.Lines.Length, VehicleView.MaxLines);
                Assert.LessOrEqual(viewFrench.Lines.Length, VehicleView.MaxLines);
                Assert.LessOrEqual(viewGerman.Lines.Length, VehicleView.MaxLines);
                Assert.AreNotEqual(viewEnglish.Lines[0], viewFrench.Lines[0], "viewcar.st1 is French");
                Assert.AreNotEqual(viewEnglish.Lines[0], viewGerman.Lines[0], "viewcar.st2 is German");

                vehicle.Release();
                track.Release();
                garage.Release();
            }
            finally
            {
                ContentRuntime.Shutdown();
                Object.DestroyImmediate(content);
            }
        }

        [Test]
        public void EveryViewDescriptionFitsTheFiveSceneLines()
        {
            var content = OpenContent();
            try
            {
                var vehicle = new VehicleArt();
                Assert.IsTrue(vehicle.TryBuild(0, out var problem), problem?.ToString());
                int max = 0;
                for (int language = 0; language < Localisation.LanguageCount; language++)
                    for (int zone = 1; zone <= VehicleArt.CraftCount; zone++)
                    {
                        Assert.IsTrue(vehicle.TryBuildView(zone, language, out var view, out problem),
                                      problem?.ToString());
                        Assert.Greater(view.Lines.Length, 0, "zone " + zone + " language " + language);
                        Assert.LessOrEqual(view.Lines.Length, VehicleView.MaxLines,
                                           "zone " + zone + " language " + language + " exceeds the scene's lines");
                        max = Mathf.Max(max, view.Lines.Length);
                    }

                Assert.AreEqual(VehicleView.MaxLines, max, "the scene has to hold the longest description");
                vehicle.Release();
            }
            finally
            {
                ContentRuntime.Shutdown();
                Object.DestroyImmediate(content);
            }
        }
    }
}
