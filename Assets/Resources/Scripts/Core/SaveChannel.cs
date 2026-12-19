using System;
using System.Threading.Tasks;
using UnityEngine;

namespace AmblyoBye.Core
{
    // Write state of one file, main thread only. Savers of the same path share it, so an owner that was replaced
    // (a reset creates a new settings manager) can never overwrite the state of its successor.
    internal sealed class SaveChannel
    {
        private const float FirstRetrySeconds = 5f;
        private const float MaxRetrySeconds = 60f;

        private readonly string _fullPath;

        private DebouncedSaver _owner;
        private Task<bool> _backgroundWrite;
        private long _backgroundVersion;

        private long _version;
        private long _capturedVersion;
        private long _savedVersion;

        private float _sinceFirstChange;
        private float _sinceLastChange;
        private float _retryIn;
        private int _failures;

        public SaveChannel(string fullPath)
        {
            _fullPath = fullPath;
        }

        public bool IsDirty
        {
            get
            {
                CollectBackgroundResult();
                return _savedVersion < _version;
            }
        }

        public bool IsOwnedBy(DebouncedSaver saver)
        {
            return _owner == saver;
        }

        public void MarkDirty(DebouncedSaver saver)
        {
            if (_version == _capturedVersion)
            {
                _sinceFirstChange = 0f;
            }

            _owner = saver;
            _version++;
            _sinceLastChange = 0f;
        }

        public void Tick(float deltaTime)
        {
            if (!IsDirty)
            {
                return;
            }

            _sinceFirstChange += deltaTime;
            _sinceLastChange += deltaTime;
            _retryIn -= deltaTime;

            if (_backgroundWrite == null && _retryIn <= 0f && _owner.IsDue(_sinceFirstChange, _sinceLastChange))
            {
                StartBackgroundWrite();
            }
        }

        public void FlushNow()
        {
            if (!IsDirty || !TryCapture(out string content))
            {
                return;
            }

            // Taking the newest order number is what makes a background write that is still running harmless: when
            // it finally reaches its rename, AtomicFile sees newer content on disk and drops it.
            bool saved = AtomicFile.TryWrite(_fullPath, content, AtomicFile.NextOrder());
            Complete(_capturedVersion, saved);
        }

        private void StartBackgroundWrite()
        {
            if (!TryCapture(out string content))
            {
                return;
            }

            string fullPath = _fullPath;
            long order = AtomicFile.NextOrder();
            _backgroundVersion = _capturedVersion;
            _backgroundWrite = Task.Run(() => AtomicFile.TryWrite(fullPath, content, order));
        }

        private bool TryCapture(out string content)
        {
            _capturedVersion = _version;

            try
            {
                content = _owner.Serialize();
            }
            catch (Exception exception)
            {
                content = null;
                if (_failures == 0)
                {
                    Debug.LogException(exception);
                }
            }

            if (content == null)
            {
                ScheduleRetry();
            }

            return content != null;
        }

        private void CollectBackgroundResult()
        {
            if (_backgroundWrite == null || !_backgroundWrite.IsCompleted)
            {
                return;
            }

            bool saved = _backgroundWrite.Status == TaskStatus.RanToCompletion && _backgroundWrite.Result;
            _backgroundWrite = null;
            Complete(_backgroundVersion, saved);
        }

        private void Complete(long version, bool saved)
        {
            if (saved)
            {
                _savedVersion = Math.Max(_savedVersion, version);
                _retryIn = 0f;
                _failures = 0;
            }
            else if (version > _savedVersion)
            {
                ScheduleRetry();
            }
        }

        // The state stays dirty; the growing pause keeps a full disk from being hammered.
        private void ScheduleRetry()
        {
            _retryIn = Mathf.Min(FirstRetrySeconds * (1 << Mathf.Min(_failures, 4)), MaxRetrySeconds);
            _failures++;
        }
    }
}
