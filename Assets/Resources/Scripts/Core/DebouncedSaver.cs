using System;

namespace AmblyoBye.Core
{
    // Saves one file some time after it was marked dirty. serialize() runs on the main thread, the disk I/O on a
    // worker; only FlushNow() writes synchronously. Needs PersistenceHub.Tick() once per frame. Main thread only.
    public sealed class DebouncedSaver
    {
        private readonly Func<string> _serialize;
        private readonly float _quietSeconds;
        private readonly float _maxDelaySeconds;
        private readonly SaveChannel _channel;

        // serialize may return null when the state cannot be saved yet: nothing is written and it is asked again later.
        public DebouncedSaver(string fullPath, Func<string> serialize, float quietSeconds, float maxDelaySeconds = 0f)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                throw new ArgumentException("A full path is required.", nameof(fullPath));
            }

            _serialize = serialize ?? throw new ArgumentNullException(nameof(serialize));
            _quietSeconds = quietSeconds;
            _maxDelaySeconds = maxDelaySeconds;
            _channel = PersistenceHub.GetChannel(fullPath);
        }

        // True until the newest state is safely on disk, so also while a background write is running.
        public bool IsDirty => _channel.IsOwnedBy(this) && _channel.IsDirty;

        public void MarkDirty()
        {
            _channel.MarkDirty(this);
        }

        public void FlushNow()
        {
            _channel.FlushNow();
        }

        internal string Serialize()
        {
            return _serialize();
        }

        internal bool IsDue(float sinceFirstChange, float sinceLastChange)
        {
            return sinceLastChange >= _quietSeconds
                || (_maxDelaySeconds > 0f && sinceFirstChange >= _maxDelaySeconds);
        }
    }
}
