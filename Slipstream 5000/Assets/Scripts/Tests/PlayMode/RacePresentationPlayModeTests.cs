using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Slipstream.Content;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Slipstream.PlayMode.Tests
{
    /// <summary>
    /// The race picture in a real play loop (docs/unity-plan.md D2, FrameTimeline).  Two things a
    /// render frame must see that the edit-mode tests cannot show:
    ///
    ///  * a race frame lasts 71-114 ms on the machine's clock, so most 60 fps draws have *no* new
    ///    original frame - and the picture must still move on those draws (the presentation clock);
    ///  * the view carries the craft's **bank**: the camera takes the entity's attitude matrix
    ///    (docs/formats/records.md, +0x48), whose up row is what the vehicle update rolls.
    ///
    /// Needs the user's copy (res/game) and the machine; where the machine cannot start the test
    /// says so instead of failing, because that is a missing install, not a defect.
    /// </summary>
    public class RacePresentationPlayModeTests
    {
        [UnityTest]
        public IEnumerator APictureWithoutANewOriginalFrameStillMoves()
        {
            var go = new GameObject("race presentation test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            // The simulation is stepped by hand: the edit-mode test loop runs with a few-millisecond
            // render delta, so leaving it to Update would make "one draw" mean "one sixth of a frame".
            float until = Time.realtimeSinceStartup + 60f;
            while (session.Source != RaceSource.Original && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            // the program's own autopilot flies the player's craft, so the picture has something to do
            Assert.IsNotNull(session.Machine, "the adopted race has a machine");
            session.Machine.Poke(session.Machine.Polls, MachineHost.AiPlayerAddress, 2, 1);
            for (int i = 0; i < 900; i++) runner.StepOnce();

            int entity = session.PlayerEntity;
            Assert.GreaterOrEqual(entity, 0, "the player's craft has an entity");

            int draws = 0, gaps = 0, gapsMoved = 0;
            float maxBank = 0f;
            Vector3 previousNewest = RaceSession.WorldOf(session.State, entity);
            Vector3 previousShown = session.PresentedWorld;
            for (int i = 0; i < 200; i++)
            {
                runner.StepOnce();
                yield return null;                          // a render frame: LateUpdate places the pose
                Vector3 newest = RaceSession.WorldOf(session.State, entity);
                Vector3 shown = session.PresentedWorld;
                draws++;
                if ((newest - previousNewest).sqrMagnitude < 1e-12f)
                {
                    gaps++;                                 // this draw saw no new original frame
                    if ((shown - previousShown).sqrMagnitude > 1e-10f) gapsMoved++;
                }
                maxBank = Mathf.Max(maxBank, Vector3.Angle(session.PresentedRotation * Vector3.up, Vector3.up));
                previousNewest = newest;
                previousShown = shown;
            }

            Debug.Log("presentation: " + draws + " draws, " + gaps + " without a new original frame, " +
                      gapsMoved + " of those moved; biggest bank " + maxBank.ToString("0.0") + " deg");
            if (gaps < 20)
            {
                Object.Destroy(go);
                Assert.Ignore("the machine kept up with the renderer (" + gaps + " gaps), nothing to say");
            }
            Assert.Greater(gapsMoved, gaps * 0.8f,
                           "a draw without a new original frame still moves the picture");
            Assert.Greater(maxBank, 5f,
                           "the view carries the craft's bank (the attitude matrix's up row), not the world's");

            Object.Destroy(go);
        }

        /// <summary>
        /// The pickups are entity records the *machine* builds from CAN's own 14-record table, and
        /// their billboards are the original's camera-facing squares (docs/race-screen.md section 12).
        /// The edit-mode test pins the record fields and the sizing; this one proves the wiring - the
        /// pool read, the six pictures from the archive and the fourteen billboards - on a running race.
        /// </summary>
        [UnityTest]
        public IEnumerator TheTrackTableBecomesFourteenBillboards()
        {
            var go = new GameObject("pickup presentation test");
            go.SetActive(false);
            var session = go.AddComponent<RaceSession>();
            session.Configure(RaceSession.DefaultTrackId, "", "racer0.art", "cars.mat", true);
            session.ConfigureSource(RaceBootMode.SingleRace, true);
            var cameraObject = new GameObject("pickup test camera");
            var camera = cameraObject.AddComponent<Camera>();
            var pickups = go.AddComponent<RacePickups>();
            pickups.Session = session;
            pickups.ViewCamera = camera;
            go.SetActive(true);

            var runner = session.Runner;
            Assert.IsNotNull(runner, "the session found a runner");

            // The pickups are built by the race body's setup, which runs after the adoption of the
            // fixture; 180 s is a boot plus the setup's own fades, not a frame rate assumption.
            float until = Time.realtimeSinceStartup + 180f;
            while (pickups.VisibleCount < 14 && Time.realtimeSinceStartup < until)
            {
                runner.StepOnce();
                yield return null;
            }
            if (session.Source != RaceSource.Original)
            {
                Object.Destroy(go);
                Object.Destroy(cameraObject);
                Assert.Ignore("no original machine here: " + session.Status);
            }

            Debug.Log("pickups: " + pickups.VisibleCount + " billboards, " + pickups.PictureLoadedCount +
                      " picture(s), " + pickups.RecordCount + " pool record(s)");
            Assert.AreEqual(6, pickups.PictureLoadedCount, "the six BONUS*.SPR pictures loaded");
            Assert.AreEqual(14, pickups.VisibleCount, "CAN's table has fourteen records");

            int billboards = 0;
            for (int record = 0; record < pickups.RecordCount; record++)
            {
                SpriteRenderer billboard = pickups.Billboard(record);
                if (billboard == null || !billboard.enabled) continue;
                billboards++;

                int type = pickups.TypeOf(record);
                Assert.AreEqual("BONUS" + type + ".SPR", billboard.sprite.name, "record " + record);
                Assert.AreEqual(pickups.PositionOf(record), billboard.transform.position,
                                "record " + record + " is drawn at its own position");
                // the world side is 2 * (+0x34) / 65536, whatever the picture's pixel size
                Vector3 scale = billboard.transform.localScale;
                Assert.AreEqual(RacePickups.SideOf(pickups.HalfSizeOf(record)),
                                scale.x * billboard.sprite.rect.width / RacePickups.PixelsPerUnit, 1e-4f,
                                "record " + record + " is 2r wide");
                Assert.AreEqual(scale.x * billboard.sprite.rect.width,
                                scale.y * billboard.sprite.rect.height, 1e-3f,
                                "record " + record + " fills the square in both axes");
            }
            Assert.AreEqual(14, billboards, "every visible record was checked");

            Object.Destroy(cameraObject);
            Object.Destroy(go);
        }

        static string Archive()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "res", "game", "SLIPCD.RES"));
            return File.Exists(path) ? path : null;
        }

        static void OpenContent()
        {
            if (ContentRuntime.Ready) return;
            var settings = ScriptableObject.CreateInstance<ContentSettings>();
            settings.SetPaths(Archive(), Path.Combine(Path.GetTempPath(), "slipstream-race-overlays-" +
                                                              System.Guid.NewGuid().ToString("N").Substring(0, 8)));
            var opened = ContentRuntime.Initialize(settings);
            Assert.IsTrue(opened.Ok, opened.Problem?.ToString());
        }

        static void SetSessionState(RaceSession session, RaceState state)
        {
            PropertyInfo property = typeof(RaceSession).GetProperty("State",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(property);
            property.GetSetMethod(true).Invoke(session, new object[] { state });
        }

        static void AddPlayerShot(RaceState state, int record, int weaponId, uint body)
        {
            const int player = 1;
            state.Entities.SetLive(record, true);
            state.Entities.SetHandler(record, body);
            state.Entities.SetShotWeaponId(record, weaponId);
            state.Entities.SetShotOwner(record, EntityRecordTable.HandleOf(player));
            state.Entities.SetX(record, 3 * 65536);
            state.Entities.SetY(record, -2 * 65536);
            state.Entities.SetZ(record, 5 * 65536);
            state.Entities.SetAttitude(record, 0, 0);
            state.Entities.SetAttitude(record, 1, 0);
            state.Entities.SetAttitude(record, 2, -0x4000);
            state.Entities.SetAttitude(record, 3, 0);
            state.Entities.SetAttitude(record, 4, 0x4000);
            state.Entities.SetAttitude(record, 5, 0);
            state.Entities.SetAttitude(record, 6, 0x4000);
            state.Entities.SetAttitude(record, 7, 0);
            state.Entities.SetAttitude(record, 8, 0);
        }

        /// <summary>
        /// The General panel's Rear Monitor, Weapons Monitor and Track map options drive the race
        /// presentation live (docs/formats/configuration.md): Track map gates the minimap, the
        /// weapons monitor takes the shared box while a player monitored shot is active, and the
        /// rear mirror is the fallback when the box is free.
        /// </summary>
        [UnityTest]
        public IEnumerator TheGeneralSettingsControlTheRaceOverlays()
        {
            if (Archive() == null) Assert.Ignore("no res/game copy here");
            OpenContent();

            ConfigurationSettings previous = ConfigurationSettings.Current;
            var settings = ConfigurationSettings.Defaults();
            ConfigurationSettings.Use(settings);

            var state = new RaceState();
            state.Drivers.Count = 1;
            state.Drivers.SetEntityHandle(RaceSimulation.PlayerRecord, EntityRecordTable.HandleOf(1));
            state.Entities.SetLive(1, true);
            state.Entities.SetX(1, 68 * 65536);
            state.Entities.SetY(1, 16 * 65536);
            state.Entities.SetZ(1, 62 * 65536);

            var sessionObject = new GameObject("overlay session");
            sessionObject.SetActive(false);
            var session = sessionObject.AddComponent<RaceSession>();
            SetSessionState(session, state);

            var viewObject = new GameObject("overlay view");
            var view = viewObject.AddComponent<Camera>();
            view.enabled = false;
            view.transform.SetPositionAndRotation(new Vector3(10f, 20f, 30f), Quaternion.Euler(5f, 40f, 0f));

            var mirrorObject = new GameObject("overlay mirror camera");
            var mirrorCamera = mirrorObject.AddComponent<Camera>();

            var host = new GameObject("overlay monitor");
            var box = new GameObject("measure box", typeof(RectTransform));
            box.transform.SetParent(host.transform);
            var pictureObject = new GameObject("measure picture", typeof(RectTransform));
            pictureObject.transform.SetParent(box.transform);
            var picture = pictureObject.AddComponent<RawImage>();
            var monitor = host.AddComponent<RaceMirror>();
            monitor.Session = session;
            monitor.View = view;
            monitor.MirrorCamera = mirrorCamera;
            monitor.Box = (RectTransform)box.transform;
            monitor.Target = picture;
            monitor.PaletteId = "CAN.pal";

            var mapObject = new GameObject("overlay minimap");
            var mapPictureObject = new GameObject("measure map picture");
            mapPictureObject.transform.SetParent(mapObject.transform);
            var mapPicture = mapPictureObject.AddComponent<RawImage>();
            var minimap = mapObject.AddComponent<RaceMinimap>();
            minimap.Session = session;
            minimap.Target = mapPicture;
            minimap.PaletteId = "CAN.pal";

            // defaults: Rear Monitor Off, Weapons Monitor On (no shot yet), Track map On
            yield return null;
            Assert.AreEqual(RaceMirror.MonitorKind.None, monitor.Showing);
            Assert.IsFalse(monitor.IsVisible, "Rear Monitor starts Off in the image defaults");
            Assert.IsFalse(box.activeSelf, "the hidden box is not left on screen");
            Assert.AreEqual(0f, picture.color.a);
            Assert.IsNull(picture.texture, "a hidden RawImage is not left with the white default quad");
            Assert.IsTrue(minimap.IsVisible);
            Assert.AreEqual(1f, mapPicture.color.a);
            Assert.IsNotNull(mapPicture.texture);

            // Rear Monitor On -> the authored box draws the mirror branch
            settings.rearMonitor = true;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(RaceMirror.MonitorKind.RearView, monitor.Showing);
            Assert.IsTrue(monitor.IsVisible);
            Assert.IsTrue(box.activeSelf);
            Assert.AreEqual(1f, picture.color.a);
            Assert.IsNotNull(picture.texture);
            Assert.AreEqual(RaceMirror.RearViewRotation(view.transform.rotation),
                            mirrorCamera.transform.rotation);

            // Track map Off hides and clears the minimap; turning it back On redraws it
            settings.trackMap = false;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.IsFalse(minimap.IsVisible);
            Assert.AreEqual(0f, mapPicture.color.a);
            Assert.IsNull(mapPicture.texture);
            settings.trackMap = true;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.IsTrue(minimap.IsVisible);
            Assert.AreEqual(1f, mapPicture.color.a);
            Assert.IsNotNull(mapPicture.texture);

            // a player-fired monitored shot takes the shared box from the mirror
            AddPlayerShot(state, 4, 2, RaceMirror.MissileBody);
            yield return null;
            Assert.AreEqual(RaceMirror.MonitorKind.WeaponMonitor, monitor.Showing);
            Assert.IsTrue(monitor.IsVisible, "Weapons Monitor is On by default");
            Assert.AreEqual(EntityRecordTable.HandleOf(4), monitor.WeaponMonitorHandle);
            Vector3 shotPosition;
            Quaternion shotRotation;
            RaceMirror.WeaponMonitorPose(state, 4, out shotPosition, out shotRotation);
            Assert.AreEqual(shotPosition, mirrorCamera.transform.position);
            Assert.Greater(Vector3.Dot(mirrorCamera.transform.rotation * Vector3.forward,
                                       shotRotation * Vector3.forward), 0.999f,
                           "the weapon monitor keeps the shot's own forward, not the mirror's turn");

            // Weapons Monitor Off falls through to the mirror while the shot stays live
            settings.weaponsMonitor = false;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(RaceMirror.MonitorKind.RearView, monitor.Showing);

            // Both options Off hides the box and releases its texture from the RawImage
            settings.rearMonitor = false;
            ConfigurationSettings.NotifyChanged();
            yield return null;
            Assert.AreEqual(RaceMirror.MonitorKind.None, monitor.Showing);
            Assert.IsFalse(monitor.IsVisible);
            Assert.IsFalse(box.activeSelf);
            Assert.AreEqual(0f, picture.color.a);
            Assert.IsNull(picture.texture);

            ConfigurationSettings.Use(previous ?? ConfigurationSettings.Defaults());
            UnityEngine.Object.Destroy(host);
            UnityEngine.Object.Destroy(mapObject);
            UnityEngine.Object.Destroy(viewObject);
            UnityEngine.Object.Destroy(mirrorObject);
            UnityEngine.Object.Destroy(sessionObject);
        }
    }
}
