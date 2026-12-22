// The rear-view mirror's rules (docs/race-screen.md section 14), transcribed from FUN_00044A25 and
// the race loop that calls it.  Every number below is an address the routine or its caller uses.
using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;
using UnityEngine;

namespace Slipstream.Tests
{
    public class MirrorTests
    {
        [Test]
        public void TheBoxIsTheRectangleTheRaceLoopPasses()
        {
            // 0x58BA0..0x58BAF: EAX = 0xD2, EBX = 0x63, ECX = 0x12D, EDX = 0x93 before the call at
            // 0x58BD8; the routine reads them as left, top, right, bottom.
            Assert.AreEqual(0xD2, RaceMirror.BoxLeft);
            Assert.AreEqual(0x63, RaceMirror.BoxTop);
            Assert.AreEqual(0x12D, RaceMirror.BoxRight);
            Assert.AreEqual(0x93, RaceMirror.BoxBottom);

            // 0x44A36..0x44A39: INC EAX, INC EBX, DEC ECX, DEC EDX - the viewport is inset by one pixel
            Assert.AreEqual(RaceMirror.BoxLeft + 1, RaceMirror.InteriorLeft);
            Assert.AreEqual(RaceMirror.BoxTop + 1, RaceMirror.InteriorTop);
            Assert.AreEqual(RaceMirror.BoxRight - 1, RaceMirror.InteriorRight);
            Assert.AreEqual(RaceMirror.BoxBottom - 1, RaceMirror.InteriorBottom);
            Assert.AreEqual(90, RaceMirror.InteriorWidth);
            Assert.AreEqual(47, RaceMirror.InteriorHeight);

            // 0x44A3C..0x44A44: the centre is the two edges' integer average, passed to FUN_00018B71
            Assert.AreEqual(255, RaceMirror.CentreX);
            Assert.AreEqual(123, RaceMirror.CentreY);
        }

        [Test]
        public void TheCameraTurnsHalfWayAboutItsOwnUpAxis()
        {
            // 0x44A6A..0x44A7D negates the matrix's right row (words +0,+2,+4) and forward row
            // (+0xC,+0xE,+0x10) and keeps the up row: a 180-degree turn about the camera's up axis.
            Quaternion view = Quaternion.Euler(12f, 35f, -7f);
            Quaternion rear = RaceMirror.RearViewRotation(view);

            Assert.AreEqual(-1f, Vector3.Dot(rear * Vector3.right, view * Vector3.right), 1e-4f);
            Assert.AreEqual(1f, Vector3.Dot(rear * Vector3.up, view * Vector3.up), 1e-4f);
            Assert.AreEqual(-1f, Vector3.Dot(rear * Vector3.forward, view * Vector3.forward), 1e-4f);
        }

        [Test]
        public void TheMirrorSitsAtTheViewEyesPosition()
        {
            // 0x44A60 FUN_000271B0 returns the view's own position (+0x14..+0x1C) and 0x44A83
            // FUN_000270ED writes it straight back for the render view: the mirror shares the eye.
            var go = new GameObject("mirror pose test");
            go.transform.SetPositionAndRotation(new Vector3(3f, 4f, 5f), Quaternion.Euler(10f, 20f, 30f));

            Vector3 position;
            Quaternion rotation;
            RaceMirror.RearViewPose(go.transform, out position, out rotation);

            Assert.AreEqual(go.transform.position, position);
            Assert.AreEqual(RaceMirror.RearViewRotation(go.transform.rotation), rotation);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void TheProjectionIsTheOriginalsFixedFocal()
        {
            // 0x44A56 pushes FUN_00018CC0's projection, 0x44A5B sets 0x4000 and 0x44AE4 restores it;
            // [0x18104] is 0x100 (0x1E2AD) and FUN_00018C91 computes (0x4000 * 0x100) >> 16 = 0x40.
            Assert.AreEqual(0x4000, RaceMirror.Projection);
            Assert.AreEqual(0x100, RaceMirror.ProjectionScale);
            Assert.AreEqual(0x40, RaceMirror.FocalLength);

            // a 47-row viewport and a 64-pixel focal length: tan(v/2) = 23.5 / 64
            Assert.AreEqual(2f * Mathf.Atan(23.5f / 64f) * Mathf.Rad2Deg, RaceMirror.FieldOfView, 1e-3f);
            Assert.AreEqual(90f / 47f, RaceMirror.Aspect, 1e-6f);

            // the race view's own focal is 0x100 (0x1E2A3): the mirror is four times wider-angle
            Assert.Less(RaceMirror.FieldOfView, 45f);
            Assert.Greater(2f * Mathf.Atan(45f / RaceMirror.FocalLength) * Mathf.Rad2Deg, 60f);
        }

        [Test]
        public void TheLabelIsRearOnTheInteriorTopRowPlusTwo()
        {
            // 0x44AD9: ESI = 0x44AF1, the bytes "Rear"; 0x44ACB: ink 0xFF; 0x44AC6 uses mode 2
            // (FUN_0002A439's centre), and 0x44AD5/0x44AD6 put the cursor at the viewport's top + 2.
            Assert.AreEqual("Rear", RaceMirror.LabelText);
            Assert.AreEqual(0xFF, RaceMirror.LabelInk);
            Assert.AreEqual(2, RaceMirror.LabelAlignment);
            Assert.AreEqual(RaceMirror.InteriorTop + 2, RaceMirror.LabelRow);
            Assert.AreEqual(102, RaceMirror.LabelRow);
        }

        [Test]
        public void TheMirrorRendersAtTheBoxesSizeOnScreen()
        {
            // the port's policy: one texel per screen pixel, so the box's 47 of 200 design rows become
            // 47 * screenHeight / 200 rows (the CanvasScaler matches the height), and the width keeps
            // the 90:47 grid the projection assumes (the original's pixels are 5:6 wide: 90 columns of
            // the 320-wide screen are 75 screen pixels, so 1.2 texels per pixel horizontally)
            Vector2Int hd = RaceMirror.RenderSize(1080, false);
            Assert.AreEqual(254, hd.y);                                   // round(47 * 1080 / 200)
            Assert.AreEqual(Mathf.RoundToInt(hd.y * 90f / 47f), hd.x);     // the projection's own grid

            // the original resolution is the 90x47 viewport itself, at any screen size; a 200-row
            // screen is the same thing without the toggle
            Assert.AreEqual(new Vector2Int(90, 47), RaceMirror.RenderSize(1080, true));
            Assert.AreEqual(new Vector2Int(90, 47), RaceMirror.RenderSize(200, false));
        }

        [Test]
        public void TheRenderTextureFollowsTheResolutionSetting()
        {
            var go = new GameObject("mirror texture test");
            var mirror = go.AddComponent<RaceMirror>();

            mirror.OriginalResolution = true;
            mirror.EnsureTexture();
            Assert.IsNotNull(mirror.Texture);
            Assert.AreEqual(90, mirror.Texture.width);
            Assert.AreEqual(47, mirror.Texture.height);
            Assert.AreEqual(FilterMode.Point, mirror.Texture.filterMode);
            Assert.AreEqual(Mathf.Max(1, QualitySettings.antiAliasing), mirror.Texture.antiAliasing,
                            "the monitor's texture takes the Quality setting's MSAA");

            // native policy: the texture is resized in place, still on the projection's 90:47 grid
            mirror.OriginalResolution = false;
            mirror.EnsureTexture();
            Vector2Int size = RaceMirror.RenderSize(Screen.height, false);
            Assert.AreEqual(size.x, mirror.Texture.width);
            Assert.AreEqual(size.y, mirror.Texture.height);

            Object.DestroyImmediate(go);
        }

        static void AddShot(EntityRecordTable entities, int record, int weaponId, uint body, int ownerEntity)
        {
            entities.SetLive(record, true);
            entities.SetHandler(record, body);
            entities.SetShotWeaponId(record, weaponId);
            entities.SetShotOwner(record, EntityRecordTable.HandleOf(ownerEntity));
        }

        [Test]
        public void TheMonitoredShotsAreTheEightPlayerFiredHelpers()
        {
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5, 6, 7, 8, 10 }, RaceMirror.MonitoredWeapons);
            Assert.AreEqual(RaceMirror.MissileBody, RaceMirror.ShotBodyOf(2));
            Assert.AreEqual(RaceMirror.MissileBody, RaceMirror.ShotBodyOf(3));
            Assert.AreEqual(RaceMirror.MissileBody, RaceMirror.ShotBodyOf(4));
            Assert.AreEqual(RaceMirror.MissileBody, RaceMirror.ShotBodyOf(5));
            Assert.AreEqual(RaceMirror.MissileBody, RaceMirror.ShotBodyOf(10));
            Assert.AreEqual(RaceMirror.EnergyBody, RaceMirror.ShotBodyOf(6));
            Assert.AreEqual(RaceMirror.EnergyBody, RaceMirror.ShotBodyOf(8));
            Assert.AreEqual(RaceMirror.ScramblerBody, RaceMirror.ShotBodyOf(7));
            foreach (int id in new[] { 0, 1, 9, 11 })
            {
                Assert.IsFalse(RaceMirror.MonitorsWeapon(id));
                Assert.AreEqual(0u, RaceMirror.ShotBodyOf(id));
            }

            var state = new RaceState();
            EntityRecordTable entities = state.Entities;
            const int player = 1, record = 7;
            AddShot(entities, record, 2, RaceMirror.MissileBody, player);

            int weapon;
            Assert.IsTrue(RaceMirror.IsMonitoredShot(entities, record, player, out weapon));
            Assert.AreEqual(2, weapon);

            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, 2, out weapon),
                           "an opponent's missile is not the player's weapons monitor");
            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, -1, out weapon));

            entities.SetHandler(record, RaceProjectiles.ShotBody);
            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, player, out weapon),
                           "the Blaster's shot body is outside the monitor");

            entities.SetHandler(record, RaceMirror.MissileBody);
            entities.SetShotWeaponId(record, 1);
            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, player, out weapon),
                           "Disrupter is not monitored");

            entities.SetShotWeaponId(record, 6);
            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, player, out weapon),
                           "Ambler's helper spawns the energy body, not the missile body");
            entities.SetHandler(record, RaceMirror.EnergyBody);
            Assert.IsTrue(RaceMirror.IsMonitoredShot(entities, record, player, out weapon));
            Assert.AreEqual(6, weapon);

            entities.SetLive(record, false);
            Assert.IsFalse(RaceMirror.IsMonitoredShot(entities, record, player, out weapon),
                           "a freed record is no longer a shot");
        }

        [Test]
        public void TheWeaponMonitorFollowsTheNewestPlayerShotAndClearsWithIt()
        {
            var state = new RaceState();
            EntityRecordTable entities = state.Entities;
            const int player = 1;
            ulong seen = 0;
            int handle = -1;

            Assert.AreEqual(-1, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle));
            Assert.AreEqual(-1, handle);

            AddShot(entities, 5, 2, RaceMirror.MissileBody, player);
            Assert.AreEqual(2, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle));
            Assert.AreEqual(EntityRecordTable.HandleOf(5), handle);

            Assert.AreEqual(2, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle),
                            "no new shot keeps the active monitor");

            AddShot(entities, 6, 4, RaceMirror.MissileBody, 2);
            Assert.AreEqual(2, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle),
                            "an opponent's shot does not replace it");
            Assert.AreEqual(EntityRecordTable.HandleOf(5), handle);

            AddShot(entities, 8, 10, RaceMirror.MissileBody, player);
            Assert.AreEqual(10, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle));
            Assert.AreEqual(EntityRecordTable.HandleOf(8), handle);

            AddShot(entities, 9, 0, RaceProjectiles.ShotBody, player);
            Assert.AreEqual(10, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle),
                            "a player's Blaster shot is not monitored");
            Assert.AreEqual(EntityRecordTable.HandleOf(8), handle);

            entities.SetLive(8, false);
            Assert.AreEqual(-1, RaceMirror.AdvanceWeaponMonitor(state, player, ref seen, ref handle),
                            "the monitor clears with its shot; the older Frag does not come back");
            Assert.AreEqual(-1, handle);
        }

        [Test]
        public void TheWeaponMonitorRendersFromTheShotsOwnPoseWithoutTheMirrorTurn()
        {
            var state = new RaceState();
            EntityRecordTable entities = state.Entities;
            const int record = 3;
            entities.SetX(record, 3 * 65536);
            entities.SetY(record, -2 * 65536);
            entities.SetZ(record, 5 * 65536);

            // yaw 90 degrees: right -Z, up +Y, forward +X
            entities.SetAttitude(record, 0, 0);
            entities.SetAttitude(record, 1, 0);
            entities.SetAttitude(record, 2, -0x4000);
            entities.SetAttitude(record, 3, 0);
            entities.SetAttitude(record, 4, 0x4000);
            entities.SetAttitude(record, 5, 0);
            entities.SetAttitude(record, 6, 0x4000);
            entities.SetAttitude(record, 7, 0);
            entities.SetAttitude(record, 8, 0);

            Vector3 position;
            Quaternion rotation;
            RaceMirror.WeaponMonitorPose(state, record, out position, out rotation);

            Assert.AreEqual(new Vector3(3f, -2f, 5f), position);
            Assert.Greater(Vector3.Dot(rotation * Vector3.forward, Vector3.right), 0.999f,
                           "the monitor camera looks along the shot's forward row");
            Quaternion rear = RaceMirror.RearViewRotation(rotation);
            Assert.Less(Vector3.Dot(rear * Vector3.forward, rotation * Vector3.forward), -0.999f,
                        "the rear mirror's turn is not applied to the weapons monitor");
        }

        [Test]
        public void TheGeneralSettingsChooseTheMonitorsAndTrackMap()
        {
            var defaults = ConfigurationSettings.Defaults();
            Assert.IsFalse(defaults.rearMonitor);
            Assert.IsTrue(defaults.weaponsMonitor);
            Assert.IsTrue(defaults.trackMap);

            Assert.AreEqual(RaceMirror.MonitorKind.WeaponMonitor,
                            RaceMirror.ResolveMonitor(true, true, true), "weapons monitor wins when active");
            Assert.AreEqual(RaceMirror.MonitorKind.RearView,
                            RaceMirror.ResolveMonitor(true, true, false), "mirror falls through when no shot");
            Assert.AreEqual(RaceMirror.MonitorKind.RearView,
                            RaceMirror.ResolveMonitor(false, true, true), "weapons monitor Off leaves the mirror");
            Assert.AreEqual(RaceMirror.MonitorKind.None,
                            RaceMirror.ResolveMonitor(true, false, false), "no shot and Rear Monitor Off hides");
            Assert.AreEqual(RaceMirror.MonitorKind.None,
                            RaceMirror.ResolveMonitor(false, false, true), "both options Off hides");

            Assert.IsTrue(RaceMinimap.TrackMapEnabled(defaults));
            defaults.trackMap = false;
            Assert.IsFalse(RaceMinimap.TrackMapEnabled(defaults));
            Assert.IsTrue(RaceMinimap.TrackMapEnabled(null), "no configuration keeps the shipped default On");

            foreach (int id in RaceMirror.MonitoredWeapons)
            {
                Assert.IsTrue(RaceWeapons.HasName(id));
                Assert.AreEqual(RaceWeapons.NameTable + id * RaceWeapons.RecordBytes,
                                RaceWeapons.NameAddress(id));
            }
            Assert.IsNull(RaceMirror.WeaponMonitorName(null, 2));
        }
    }
}
