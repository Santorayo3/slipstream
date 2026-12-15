// The race screen's sky (docs/race-screen.md section 11): the track's palette ramp, as a skybox.
//
// The original's sky is a fill of the track palette in bands parallel to the horizon (SkyRamp), not a
// picture, so the port cannot ship it as an asset: the palette is content, read from the store at run
// time exactly like the HUD's and the clouds' pictures.  This component builds the 256x1 LUT and the
// skybox material once the track is loaded, hands the material to RenderSettings, and puts the scene's
// own skybox back when it goes away.
//
// All ten tracks are transcribed, each with its own draw callback's shade and its own .MAT record:
// the same 16-level tan^2 ramp at 0x600/0xC00/0x1200/0x1800, NEWYORK's R == G flat record, and Tokyo's
// callback, which paints one palette index in the viewport instead of a ramp (a single-level ramp here).
//
// The clouds key their background out (TrackSky.CanBackgroundIndex = 0x90) because the original's
// pictures are opaque rectangles painted in the sky's last band; with this sky behind them the key
// and the band are the same colour wherever the pictures sit (their elevations are all above the
// ramp's 8.76 degrees), which is what the original shows.
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    [AddComponentMenu("Slipstream/Race sky")]
    [DefaultExecutionOrder(95)] // after RaceSession has loaded the track, before RaceClouds reads it
    public sealed class RaceSky : MonoBehaviour
    {
        [SerializeField] RaceSession session;

        [Tooltip("The .PAL the ramp's indices are read through; empty takes the track's own.")]
        [SerializeField] string paletteId = "";

        Material _material;
        Texture2D _palette;
        Material _previous;
        bool _failed;

        public RaceSession Session
        {
            get => session;
            set => session = value;
        }

        /// <summary>The material the sky is drawn with, or null until the track's palette is loaded.</summary>
        public Material SkyMaterial => _material;

        /// <summary>The ramp the material was built from, or null.</summary>
        public SkyRamp Ramp { get; private set; }

        void Update()
        {
            if (_material != null || _failed) return;
            if (!ContentRuntime.Ready || ContentRuntime.Store == null) return;

            if (session == null) session = FindFirstObjectByType<RaceSession>();
            if (session == null) return;

            Ramp = SkyRamp.ForTrack(ContentRequirements.TrackName(session.TrackId));
            if (Ramp == null) { _failed = true; return; }   // not read yet: the scene's own sky stays

            PaletteFile palette = HudContent.Palette(string.IsNullOrEmpty(paletteId) ? Ramp.PaletteId : paletteId);
            if (palette == null)
            {
                Debug.LogWarning("RaceSky: the content has no palette " + Ramp.PaletteId, this);
                _failed = true;
                return;
            }

            Shader shader = Shader.Find("Slipstream/PaletteSky");
            if (shader == null)
            {
                Debug.LogError("RaceSky: the Slipstream/PaletteSky shader is missing", this);
                _failed = true;
                return;
            }

            _palette = ShpMeshBuilder.PaletteTexture(palette, "Race sky " + Ramp.PaletteId);
            _material = new Material(shader) { name = "Race sky " + Ramp.Track };
            _material.SetTexture("_Palette", _palette);
            _material.SetFloat("_TopIndex", Ramp.TopIndex);
            _material.SetFloat("_BaseIndex", Ramp.BaseIndex);
            _material.SetFloat("_Levels", Ramp.Levels);
            _material.SetFloat("_Compression", Ramp.Compression);
            _material.SetFloat("_GroundIndex", Ramp.GroundIndex);

            _previous = RenderSettings.skybox;
            RenderSettings.skybox = _material;
        }

        void OnDestroy()
        {
            if (RenderSettings.skybox == _material) RenderSettings.skybox = _previous;
            if (_material != null) Destroy(_material);
            if (_palette != null) Destroy(_palette);
        }
    }
}
