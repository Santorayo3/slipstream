// Which two original frames a render moment lies between (docs/unity-plan.md, D2).
//
// The machine does not produce an original frame per 70 Hz step: a race frame draws for five to
// eight retraces, so its own clock advances 71-114 ms per frame and a 60 fps renderer sees a new
// state only every sixth refresh.  Presenting the newest frame and holding it is a 12 Hz
// staircase, and interpolating on the *runner's* 70 Hz steps does not help: on five of those six
// steps the machine produced nothing, so the two steps hold the same frame and the lerp is a
// no-op.
//
// So the picture is placed on the guest's own clock, one original frame behind the newest one,
// and interpolates between the two frames that bracket that moment - the rule
// reference/tubular-recomp/docs/enhancements.md states for its camera ("the camera is
// interpolated on the guest clock ... the game produced it evenly, while the pacing that keeps
// the guest on the wall clock corrects in milliseconds").
//
// This type is only the bracket arithmetic; the frames themselves live in the caller, so the
// search can be tested without a machine (Slipstream.Tests, FrameTimelineTests).
using System;

namespace Slipstream.Game
{
    public static class FrameTimeline
    {
        /// <summary>How many original frames are kept: one second of a 12 Hz race, three of a load.</summary>
        public const int Capacity = 12;

        /// <summary>
        /// The index of the older of the two frames that bracket <paramref name="now"/> minus
        /// <paramref name="delay"/>, and how far the moment sits between them (0..1).  The newer
        /// frame is the index after it.  False when there are fewer than two frames.
        /// </summary>
        public static bool Bracket(double[] times, int count, double now, double delay,
                                   out int older, out float alpha)
        {
            if (times == null) throw new ArgumentNullException(nameof(times));
            older = 0;
            alpha = 0f;
            if (count < 2 || count > times.Length) return false;

            double at = now - delay;
            if (at <= times[0]) return true;                 // slower than the oldest frame: hold it

            int newest = count - 1;
            if (at >= times[newest])
            {
                // Faster than the newest frame: hold it rather than guess past it.  (This is what
                // a hitch that outruns the machine looks like; guessing is what makes a view
                // overshoot and snap back.)
                older = newest - 1;
                alpha = 1f;
                return true;
            }

            for (int i = newest - 1; i >= 0; i--)
            {
                if (at < times[i]) continue;
                older = i;
                double span = times[i + 1] - times[i];
                alpha = span > 0 ? (float)Math.Min(1.0, (at - times[i]) / span) : 1f;
                return true;
            }
            return true;
        }

        /// <summary>
        /// The interval the last two frames were apart - what one original frame lasts on the
        /// guest's clock right now, i.e. the smallest presentation delay that keeps a frame on
        /// both sides of the render moment.  Zero until two frames have arrived.
        /// </summary>
        public static double Span(double[] times, int count)
        {
            if (times == null) throw new ArgumentNullException(nameof(times));
            if (count < 2) return 0;
            return Math.Max(0, times[count - 1] - times[count - 2]);
        }
    }
}
