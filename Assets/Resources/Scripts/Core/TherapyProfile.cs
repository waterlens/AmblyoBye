namespace AmblyoBye.Core
{
    // A named prescription. Treat as immutable: stores and views share the instances.
    public sealed class TherapyProfile
    {
        public string Name;
        public TherapyParameters Parameters;
        public bool SmoothMorph;
        public long SavedUnixSec;
    }
}
