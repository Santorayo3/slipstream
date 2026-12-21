// The launch flow after ContentBoot extracts the archive: INTRO.GDV -> static GREMLOGO.SPR
// (FUN_000565FE) -> Software Refinery screen (FUN_00056766) -> next scene.  The test drives the
// stages synchronously so it does not depend on input devices or on loading 11_Menus.
using System.Collections;
using System.IO;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Slipstream.PlayMode.Tests
{
    public class StartupSequencePlayModeTests
    {
        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-startup-play-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        [UnityTest]
        public IEnumerator StartupGoesFromTheIntroToTheGremlinLogoAndRefineryScreen()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            if (GameBootstrap.Instance == null)
                new GameObject("Startup test bootstrap").AddComponent<GameBootstrap>();
            bool previousDefer = GameBootstrap.DeferSceneLoad;
            GameBootstrap.DeferSceneLoad = true;

            var go = new GameObject("Startup test");
            var sequence = go.AddComponent<StartupSequence>();
            sequence.enabled = false;   // drive the stages directly instead of waiting for devices
            try
            {
                sequence.Begin();
                Assert.AreEqual(StartupSequence.Stage.Intro, sequence.CurrentStage);
                Assert.IsNotNull(sequence.IntroPlayer);
                Assert.IsNotNull(sequence.IntroPlayer.File, sequence.IntroPlayer.LastError);
                Assert.AreEqual("intro.gdv", sequence.IntroPlayer.FileName.ToLowerInvariant());
                Assert.IsNotNull(sequence.IntroPlayer.Texture);

                // Every startup stage lives in the same centred 4:3 320x200 frame: on a 16:9
                // window the CanvasScaler's Expand leaves black bars on both sides.
                var screen = sequence.Screen;
                Assert.AreEqual(new Vector2(0.5f, 0.5f), screen.anchorMin);
                Assert.AreEqual(new Vector2(0.5f, 0.5f), screen.anchorMax);
                Assert.AreEqual(new Vector2(0.5f, 0.5f), screen.pivot);
                Assert.AreEqual(Vector2.zero, screen.anchoredPosition);
                Assert.AreEqual(new Vector2(320f, 200f), screen.sizeDelta);
                Assert.AreEqual(1.2f, screen.localScale.y, 1e-4f);
                var picture = sequence.IntroPicture;
                Assert.IsNotNull(picture);
                Assert.AreSame(screen, picture.parent.parent, "the video sits inside the fixed 4:3 frame");
                Assert.AreEqual(new Vector2(320f, 180f), picture.sizeDelta);
                Assert.AreEqual(new Vector2(0f, -10f), picture.anchoredPosition);
                Assert.IsNull(picture.GetComponent<AspectRatioFitter>(), "no 16:9 zoom fitter");

                sequence.TickIntro(0f, true);
                Assert.AreEqual(StartupSequence.Stage.GremlinLogo, sequence.CurrentStage);
                Assert.IsNotNull(sequence.GremlinSprite, "GREMLOGO.SPR must decode from the archive");
                Assert.AreEqual(320, sequence.GremlinSprite.texture.width);
                Assert.AreEqual(200, sequence.GremlinSprite.texture.height);

                sequence.TickGremlinLogo(0f, false, true, '\0');
                Assert.IsTrue(sequence.VersionLineVisible, "V shows the hidden version line");

                foreach (char key in "PATPHELAN")
                    sequence.TickGremlinLogo(0f, false, false, key);
                Assert.IsTrue(sequence.AlternateCredits, "PAT PHELAN toggles [0x5400C]");

                sequence.TickGremlinLogo(0f, false, false, '\0');
                sequence.TickGremlinLogo(0f, true, false, '\0');
                Assert.AreEqual(StartupSequence.Stage.Refinery, sequence.CurrentStage);
                Assert.IsNotNull(sequence.RefineryBackdrop, "SOFTLOGO.SPR must decode from the archive");
                Assert.IsNotNull(sequence.Credits);
                Assert.IsNotNull(sequence.Globe, "the refinery globe component must exist");
                Assert.IsTrue(sequence.Globe.Ready, sequence.Globe.Problem);
                Assert.IsNotNull(sequence.Globe.Texture);
                Assert.AreEqual("Copyright (C) 1995, Gremlin Interactive Ltd", sequence.CreditLine(0));
                Assert.AreEqual("Copyright (C) 1995, The Software Refinery Ltd", sequence.CreditLine(1));
                Assert.AreEqual(0, sequence.Credits.Index);

                // 2000 ms at the screen's 1000 ms per manually driven tick
                var initialOrientation = sequence.Globe.Orientation;
                sequence.TickRefinery(1f, false);
                Assert.AreNotEqual(initialOrientation, sequence.Globe.Orientation,
                                  "the 70 Hz frame clock turns the globe");
                Assert.AreNotEqual(0, sequence.Globe.TextureAngle, "the picture rows scroll");
                sequence.TickRefinery(1f, false);
                Assert.AreEqual(0, sequence.Credits.Index);
                sequence.TickRefinery(1f, false);
                Assert.AreEqual(1, sequence.Credits.Index);
                Assert.AreEqual("Game Design", sequence.CreditLine(0));
                Assert.AreEqual("Patrick Phelan", sequence.CreditLine(1));

                sequence.TickRefinery(0f, true);
                Assert.AreEqual(StartupSequence.Stage.Completed, sequence.CurrentStage);
                Assert.IsTrue(GameBootstrap.Instance.FrontEndAudio.StudioLogoPlayed,
                              "REFINERY.SMP is the refinery screen's own cue");
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = previousDefer;
            }
            if (go != null) Object.Destroy(go);
            yield return null;
        }

        /// <summary>
        /// INTRO.GDV is optional: the player supplies SLIPCD.RES and SLIPSTRM.EXE only, so with no
        /// cutscene in the folder the startup flow goes straight to the static GREMLOGO.SPR stage
        /// (FUN_000565FE) and the rest of the launch is unchanged (docs/video.md).
        /// </summary>
        [UnityTest]
        public IEnumerator StartupSkipsTheIntroWhenThereIsNoIntroGdv()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            ConfigurationSettings.Use(ConfigurationSettings.Defaults());
            OpenContent();

            if (GameBootstrap.Instance == null)
                new GameObject("Startup test bootstrap").AddComponent<GameBootstrap>();
            bool previousDefer = GameBootstrap.DeferSceneLoad;
            GameBootstrap.DeferSceneLoad = true;

            string empty = Path.Combine(Path.GetTempPath(),
                                        "slipstream-nointro-" + System.Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(empty);
            var go = new GameObject("Startup test without the intro");
            var sequence = go.AddComponent<StartupSequence>();
            sequence.enabled = false;   // drive the stages directly instead of waiting for devices
            sequence.IntroDirectory = empty;
            try
            {
                Assert.IsFalse(GdvVideoPlayer.ClipExists(GdvClip.Intro, null, empty));
                Assert.IsTrue(GdvVideoPlayer.ClipExists(GdvClip.Intro), "the repository copy does carry it");

                sequence.Begin();
                Assert.AreEqual(StartupSequence.Stage.GremlinLogo, sequence.CurrentStage,
                                "a missing INTRO.GDV goes straight to the static Gremlin logo");
                Assert.IsNull(sequence.IntroPlayer, "no intro stage was built");
                Assert.IsNull(sequence.IntroPicture);
                Assert.IsNotNull(sequence.GremlinSprite, "GREMLOGO.SPR still decodes from the archive");

                sequence.TickGremlinLogo(0f, true, false, '\0');
                Assert.AreEqual(StartupSequence.Stage.Refinery, sequence.CurrentStage,
                                "Enter leaves the logo for the refinery screen as usual");
            }
            finally
            {
                GameBootstrap.DeferSceneLoad = previousDefer;
                if (Directory.Exists(empty)) Directory.Delete(empty, true);
            }
            if (go != null) Object.Destroy(go);
            yield return null;
        }
    }
}
