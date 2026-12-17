// The cockpit's minimap, transcribed from FUN_0003AF50 (docs/race-screen.md section 13).
//
// The original draws it once per frame from the race loop (0x58B9B): a top-down view from `distance`
// units above the craft, rotated so the craft's heading points up, with the craft always on the
// map's centre pixel (the per-track table at 0x55680).  It draws the track's centreline (the cell
// table each .TRD appends at its slot pool's end), a 3x3 square on the finish cell, and one 5x5
// marker per live craft.
//
// Nothing here is placed by eye: the centre pixels, the distances, the projection, the ink indices
// and the marker shapes are the original's own numbers and code paths.
using System;
using Slipstream.Content;
using Slipstream.Sim;
using UnityEngine;
using UnityEngine.UI;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race minimap")]
    [DisallowMultipleComponent]
    public sealed class RaceMinimap : MonoBehaviour
    {
        // ---- the original's per-track tables ------------------------------------------------------

        /// <summary>0x55680: the map's centre pixel per track id (the low word is x).  0 is unset.</summary>
        static readonly int[] CentreX = { 0, 70, 70, 70, 70, 70, 70, 70, 70, 70 };
        static readonly int[] CentreY = { 0, 50, 56, 56, 58, 60, 56, 56, 56, 56 };

        /// <summary>0x556A8: how far above the craft the map's camera sits, 16.16.  Track 0 is unset.</summary>
        static readonly float[] Distance = { 56f, 352f, 352f, 352f, 352f, 384f, 352f, 352f, 448f, 368f };

        /// <summary>
        /// [0x18108] in a race: [[0x18100]] = 0x10000, [0x18104] = 0x100, so the library's projection
        /// hook (0x1CB72) divides by the depth and scales by 256 (measured).
        /// </summary>
        public const float Zoom = 256f;

        // ---- the ink indices the race loop passes (0x58B8E..0x58B96) ------------------------------

        public const int OutlineInk = 0xFC;     // CL
        public const int FinishInk = 0xFF;      // CH
        public const int OpponentInk = 0xFB;    // DX
        public const int Player1Ink = 0xFE;     // EDI's low half
        public const int Player2Ink = 0xFF;     // EDI's high half

        // ---- the screen the map is drawn in ------------------------------------------------------

        public const int ScreenWidth = 320, ScreenHeight = 200;
        /// <summary>The map is clipped to the viewport FUN_00044812 installs (docs/race-screen.md 4).</summary>
        public const int ClipX0 = 4, ClipY0 = 8, ClipX1 = 315, ClipY1 = 166;

        [SerializeField] RaceSession session;

        [Tooltip("The RawImage the map is rendered into; it covers the 320x200 design screen.")]
        [SerializeField] RawImage target;

        [Tooltip("The race palette the ink indices are read from; empty = the track's own.")]
        [SerializeField] string paletteId = "";

        Color32[] _pixels;
        Color32[] _upload;
        Texture2D _texture;
        TrackSlotGraph _graph;
        int _graphTrack = int.MinValue;

        Color32 _outline = new Color32(0, 255, 0, 255);
        Color32 _finish = new Color32(255, 255, 255, 255);
        Color32 _opponent = new Color32(150, 150, 150, 255);
        Color32 _player1 = new Color32(255, 255, 0, 255);
        bool _colours;
        bool _cleared;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        public RawImage Target
        {
            get => target;
            set => target = value;
        }

        public string PaletteId
        {
            get => paletteId;
            set => paletteId = value;
        }

        /// <summary>The map is on screen this frame (a race exists and the track-map setting is on).</summary>
        public bool IsVisible { get; private set; }

        /// <summary>The centreline table of the track in play, or null before it could be read.</summary>
        public TrackSlotGraph Graph
        {
            get
            {
                EnsureGraph();
                return _graph;
            }
        }

        void LateUpdate()
        {
            if (session == null) session = FindFirstObjectByType<RaceSession>();
            EnsureTexture();
            EnsureColours();

            // 0x58B52: the race loop skips FUN_0003AF50 when [0x492FE] is clear, and the
            // two-player branch (0x58B32) skips the whole map: a split-screen race draws no
            // minimap.  LateUpdate still runs while a paused race is covered by the
            // configuration scene, so the toggle applies live.
            if (!TrackMapEnabled(ConfigurationSettings.EnsureLoaded()) ||
                session == null || session.State == null || session.IsSplitScreen)
            {
                // Before a race there is nothing to show: a RawImage with no texture draws the
                // default white quad, so the map stays transparent until the first frame is drawn.
                Show(false);
                return;
            }
            Render(session.State);
        }

        /// <summary>The General configuration's Track map flag ([0x492FE]; on by default).</summary>
        public static bool TrackMapEnabled(ConfigurationSettings settings) =>
            settings == null || settings.trackMap;

        /// <summary>Hides the element (and its texture) until there is a race to draw.</summary>
        void Show(bool visible)
        {
            IsVisible = visible;
            if (target != null)
            {
                var colour = target.color;
                colour.a = visible ? 1f : 0f;
                target.color = colour;
                target.texture = visible ? _texture : null;
            }
            if (!visible && _pixels != null && !_cleared)
            {
                for (int i = 0; i < _pixels.Length; i++) _pixels[i] = default;
                Upload();
                _cleared = true;
                if (target != null) target.texture = null;
            }
        }

        // ---------------------------------------------------------------- the frame

        void Render(RaceState state)
        {
            EnsureTexture();
            EnsureColours();
            if (_pixels == null) return;
            _cleared = false;
            Show(true);

            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = default;   // the map has no background

            int entity = session.PlayerEntity;
            if (entity < 0) { Upload(); return; }

            EntityRecordTable entities = state.Entities;
            var projection = new MapProjection(session.TrackId,
                entities.X(entity) / 65536f, entities.Y(entity) / 65536f, entities.Z(entity) / 65536f,
                entities.DirectionX(entity) / 16384f, entities.DirectionZ(entity) / 16384f);

            // the track's centreline: a line from every cell to the cells it names (0x3B0AC..0x3B17C)
            EnsureGraph();
            if (_graph != null)
            {
                var cells = _graph.Cells;
                for (int i = 0; i < cells.Count; i++)
                {
                    TrackCell cell = cells[i];
                    int sx0, sy0;
                    if (!projection.TryProject(cell.Origin.X, cell.Origin.Y, cell.Origin.Z, out sx0, out sy0)) continue;
                    Connect(cells, projection, cell, cell.Next, sx0, sy0);
                    Connect(cells, projection, cell, cell.Branch, sx0, sy0);
                }

                // the finish line: the 3x3 square on the cell the last slot's +0x1E names (0x3B182)
                TrackSlot last;
                TrackCell finish;
                int fx, fy;
                if (_graph.TryGet(_graph.Last, out last) && _graph.TryGetCell(last.TrailingOffset, out finish) &&
                    projection.TryProject(finish.Origin.X, finish.Origin.Y, finish.Origin.Z, out fx, out fy))
                    Square(fx, fy, _finish);
            }

            // one marker per other racer, the player last so its colour wins (0x3B1C8..0x3B23C).
            // The original walks the *entity list* (0x33DEC, links at +0xA4) and keeps the records
            // whose +0xA0 has bit 2; that list is not part of the sim contract, so the port takes the
            // same set from the data it has - every driver record's craft, the entity handle at
            // +0x1A.  The list's bit-2 records *are* the drivers' crafts (bonuses fail the bit).
            Sim.DriverRecordTable drivers = state.Drivers;
            int racers = Mathf.Clamp((int)drivers.Count, 1, Sim.DriverRecordTable.MaxRecords);
            for (int r = 0; r < racers; r++)
            {
                if (r == RaceSimulation.PlayerRecord) continue;
                int handle = drivers.EntityHandle(r);
                if (handle <= 0) continue;
                int record = handle / EntityRecordTable.Stride;
                if (record <= 0 || record >= EntityRecordTable.Records) continue;
                if (!entities.Live(record)) continue;
                DrawMarker(entities, projection, record, _opponent);
            }
            // the second player's marker (0xFF) has no source yet: the race screen's two-player flag
            // [0x543F4] is not modelled, so only one player's craft is driven.
            DrawMarker(entities, projection, entity, _player1);

            Upload();
        }

        void Connect(System.Collections.Generic.IReadOnlyList<TrackCell> cells, MapProjection projection,
                     TrackCell from, int to, int sx0, int sy0)
        {
            if (to == 0) return;
            TrackCell other;
            if (!_graph.TryGetCell(to, out other)) return;
            int sx1, sy1;
            if (!projection.TryProject(other.Origin.X, other.Origin.Y, other.Origin.Z, out sx1, out sy1)) return;
            Line(sx0, sy0, sx1, sy1, _outline);
        }

        void DrawMarker(EntityRecordTable entities, MapProjection projection, int record, Color32 ink)
        {
            int sx, sy;
            if (!projection.TryProject(entities.X(record) / 65536f, entities.Y(record) / 65536f,
                                       entities.Z(record) / 65536f, out sx, out sy)) return;
            Marker(sx, sy, ink);
        }

        // ---------------------------------------------------------------- the original's shapes

        void Line(int x0, int y0, int x1, int y1, Color32 ink) => Line(_pixels, x0, y0, x1, y1, ink);
        void Plot(int x, int y, Color32 ink) => Plot(_pixels, x, y, ink);
        void Fill(int x0, int y0, int x1, int y1, Color32 ink) => Fill(_pixels, x0, y0, x1, y1, ink);
        void Square(int x, int y, Color32 ink) => Square(_pixels, x, y, ink);
        void Marker(int x, int y, Color32 ink) => Marker(_pixels, x, y, ink);

        /// <summary>
        /// FUN_0003B2B6's marker: a black ring (the lines at x±2 / y±2) around a 3x3 block of the ink
        /// whose four corners are black again - on screen a plus of five ink pixels.
        /// </summary>
        public static void Marker(Color32[] pixels, int x, int y, Color32 ink, Color32? black = null)
        {
            Color32 dark = black ?? new Color32(0, 0, 0, 255);
            Line(pixels, x - 1, y - 2, x + 1, y - 2, dark);
            Line(pixels, x - 1, y + 2, x + 1, y + 2, dark);
            Line(pixels, x - 2, y - 1, x - 2, y + 1, dark);
            Line(pixels, x + 2, y - 1, x + 2, y + 1, dark);
            Fill(pixels, x - 1, y - 1, x + 1, y + 1, ink);
            Plot(pixels, x - 1, y - 1, dark);
            Plot(pixels, x - 1, y + 1, dark);
            Plot(pixels, x + 1, y - 1, dark);
            Plot(pixels, x + 1, y + 1, dark);
        }

        /// <summary>The finish line: FUN_0002CC14 from (x-1, y-1) to (x+1, y+1) - a 3x3 block.</summary>
        public static void Square(Color32[] pixels, int x, int y, Color32 ink) =>
            Fill(pixels, x - 1, y - 1, x + 1, y + 1, ink);

        /// <summary>FUN_0002CC14: a filled rectangle, clipped to the viewport.</summary>
        public static void Fill(Color32[] pixels, int x0, int y0, int x1, int y1, Color32 ink)
        {
            if (x1 < x0) { int t = x0; x0 = x1; x1 = t; }
            if (y1 < y0) { int t = y0; y0 = y1; y1 = t; }
            if (x1 < ClipX0 || x0 > ClipX1 || y1 < ClipY0 || y0 > ClipY1) return;
            if (x0 < ClipX0) x0 = ClipX0;
            if (y0 < ClipY0) y0 = ClipY0;
            if (x1 > ClipX1) x1 = ClipX1;
            if (y1 > ClipY1) y1 = ClipY1;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    pixels[y * ScreenWidth + x] = ink;
        }

        /// <summary>FUN_0002CD2F: one pixel, clipped to the viewport.</summary>
        public static void Plot(Color32[] pixels, int x, int y, Color32 ink)
        {
            if (x < ClipX0 || x > ClipX1 || y < ClipY0 || y > ClipY1) return;
            pixels[y * ScreenWidth + x] = ink;
        }

        /// <summary>FUN_0002CDBE: the library's 1-pixel line, clipped to the viewport.</summary>
        public static void Line(Color32[] pixels, int x0, int y0, int x1, int y1, Color32 ink)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                Plot(pixels, x0, y0, ink);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        // ---------------------------------------------------------------- the projection

        /// <summary>
        /// FUN_0003B3D1 plus the library's hook 0x1CB72 (docs/race-screen.md 13.3): the world point is
        /// taken relative to the map's centre - the craft, `distance` units below the camera - rotated
        /// into the craft's frame, and divided by its depth.
        /// </summary>
        public readonly struct MapProjection
        {
            readonly int _centreX, _centreY;
            readonly float _centreWorldX, _centreWorldY, _centreWorldZ;
            readonly float _dirX, _dirZ, _length;

            public MapProjection(int trackId, float craftX, float craftY, float craftZ, float dirX, float dirZ)
            {
                int id = trackId < 0 ? 0 : trackId > 9 ? 9 : trackId;
                _centreX = CentreX[id];
                _centreY = CentreY[id];
                _centreWorldX = craftX;
                _centreWorldY = craftY + Distance[id];
                _centreWorldZ = craftZ;
                _dirX = dirX;
                _dirZ = dirZ;
                _length = Mathf.Sqrt(dirX * dirX + dirZ * dirZ);
            }

            /// <summary>The map's centre pixel for this track (0x55680).</summary>
            public int PixelX => _centreX;
            public int PixelY => _centreY;

            /// <summary>False when the point is behind the map's camera (the depth is not positive).</summary>
            public bool TryProject(float x, float y, float z, out int sx, out int sy)
            {
                sx = _centreX;
                sy = _centreY;
                if (_length <= 0f) return false;
                float dx = x - _centreWorldX, dy = y - _centreWorldY, dz = z - _centreWorldZ;
                float depth = -dy;
                if (depth <= 0f) return false;
                // the matrix at 0x3B290 is (cos, sin, -sin, cos) of the craft's heading rotated -90 deg,
                // which is the heading's own (x, z) axes swapped: X = (dirZ*dx - dirX*dz) / |dir|
                float px = (_dirZ * dx - _dirX * dz) / _length;
                float py = (_dirX * dx + _dirZ * dz) / _length;
                sx = _centreX + (int)(px * Zoom / depth);
                sy = _centreY - (int)(py * Zoom / depth);
                return true;
            }
        }

        // ---------------------------------------------------------------- the plumbing

        void EnsureTexture()
        {
            if (_texture != null) return;
            _texture = new Texture2D(ScreenWidth, ScreenHeight, TextureFormat.RGBA32, false)
            {
                name = "Race minimap",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _pixels = new Color32[ScreenWidth * ScreenHeight];
            _upload = new Color32[ScreenWidth * ScreenHeight];
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = default;
            Upload();
            if (target != null) target.texture = _texture;
        }

        /// <summary>
        /// A texture's first row is its *bottom* one, the game's screen counts rows from the top, so
        /// the buffer is flipped on the way in (the drawing code keeps the original's coordinates).
        /// </summary>
        void Upload()
        {
            if (_texture == null) return;
            for (int y = 0; y < ScreenHeight; y++)
                Array.Copy(_pixels, y * ScreenWidth, _upload, (ScreenHeight - 1 - y) * ScreenWidth, ScreenWidth);
            _texture.SetPixels32(_upload);
            _texture.Apply(false);
            if (target != null && target.texture != _texture) target.texture = _texture;
        }

        /// <summary>The four inks the race loop passes, resolved through the track's palette.</summary>
        void EnsureColours()
        {
            if (_colours) return;
            string id = paletteId;
            if (string.IsNullOrEmpty(id)) id = ContentRequirements.TrackName(Session != null ? session.TrackId : 6) + ".pal";
            id = id.ToLowerInvariant();
            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);
            PaletteFile palette = HudContent.Palette(id);
            if (palette == null) return;
            _colours = true;
            _outline = HudContent.Colour(palette, OutlineInk, _outline);
            _finish = HudContent.Colour(palette, FinishInk, _finish);
            _opponent = HudContent.Colour(palette, OpponentInk, _opponent);
            _player1 = HudContent.Colour(palette, Player1Ink, _player1);
        }

        /// <summary>The track's cell table, read once per track from the .TRD the store carries.</summary>
        void EnsureGraph()
        {
            int trackId = session != null ? session.TrackId : 6;
            if (_graph != null && _graphTrack == trackId) return;
            _graphTrack = trackId;
            _graph = null;
            if (!ContentRuntime.Ready) ContentPreview.EnsureStarted(null);
            if (!ContentRuntime.Ready) return;

            ContentId contentId;
            if (!ContentId.TryParse(ContentRequirements.TrackName(trackId) + ".TRD", out contentId)) return;
            byte[] bytes;
            ContentProblem problem;
            if (!ContentRuntime.Store.TryRead(contentId, out bytes, out problem)) return;
            var parsed = TrackSlotGraph.Parse(bytes, contentId.FileName);
            if (!parsed.Ok) return;
            _graph = parsed.Value;
        }
    }
}
