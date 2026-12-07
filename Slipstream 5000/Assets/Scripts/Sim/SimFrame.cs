namespace Slipstream.Sim
{
    /// <summary>
    /// One simulation step as the presentation layer sees it: the clock reading and the three
    /// time values the gameplay used.  The visual layer interpolates between the last two of
    /// these; it never feeds anything back.
    /// </summary>
    public readonly struct SimFrame
    {
        public SimFrame(long retraces, uint milliseconds, uint delta, uint deltaScale, uint inverseDelta)
        {
            Retraces = retraces;
            Milliseconds = milliseconds;
            Delta = delta;
            DeltaScale = deltaScale;
            InverseDelta = inverseDelta;
        }

        public long Retraces { get; }
        public uint Milliseconds { get; }
        public uint Delta { get; }
        public uint DeltaScale { get; }
        public uint InverseDelta { get; }

        public override string ToString() =>
            "frame " + Retraces + " t=" + Milliseconds + "ms d=" + Delta + " s=" + DeltaScale + " inv=" + InverseDelta;
    }
}
