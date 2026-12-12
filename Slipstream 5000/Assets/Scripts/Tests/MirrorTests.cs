// The rear-view mirror's rules (docs/race-screen.md section 14), transcribed from FUN_00044A25 and
// the race loop that calls it.  Every number below is an address the routine or its caller uses.
using NUnit.Framework;
using Slipstream.Game;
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

            // native policy: the texture is resized in place, still on the projection's 90:47 grid
            mirror.OriginalResolution = false;
            mirror.EnsureTexture();
            Vector2Int size = RaceMirror.RenderSize(Screen.height, false);
            Assert.AreEqual(size.x, mirror.Texture.width);
            Assert.AreEqual(size.y, mirror.Texture.height);

            Object.DestroyImmediate(go);
        }
    }
}
