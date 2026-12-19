using System;
using System.Threading.Tasks;
using AmblyoBye.Core;
using Unity.VRTemplate;
using UnityEngine;
using UnityEngine.Video;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Owns the VideoPlayer: opens movies, resumes them from the watch history, seeks, continues with the next episode, and
    /// reports progress and errors.
    /// </summary>
    /// <remarks>
    /// VideoPlayer callbacks do not tell which file they belong to and may arrive in the middle of a native call. They only set
    /// flags here; every decision is made in Update() or in a public method, based on the state of the current movie.
    /// </remarks>
    public sealed class MoviePlaybackController : MonoBehaviour
    {
        /// <summary>Time between the end of a movie and the automatic start of the next one.</summary>
        public const float AutoNextDelaySeconds = 5f;

        public static readonly float[] SpeedOptions = { 0.75f, 1f, 1.25f, 1.5f, 2f };

        private const float PrepareTimeoutSec = 20f;
        private const float MismatchGraceSec = 0.4f;
        private const float OpenRetrySec = 0.5f;
        private const float ErrorGraceSec = 2f;
        private const float FreezeSec = 5f;
        private const double ProgressStepSec = 1.0;
        private const int StableSteps = 60;
        private const int MaxRecoveries = 2;

        // Seeking to the very end would finish the movie instead of showing its last moment.
        private const double EndMarginSec = 0.5;

        // So far the viewer has to play on, or to seek, until a mark made by hand gives way to new positions.
        private const double MarkStretchSec = 60.0;

        // After a pause of the app one frame can last minutes; timeouts and countdowns must not count them.
        private const float MaxFrameSec = 0.1f;

        private VideoPlayer _player;
        private VideoPlayerRenderTexture _picture;
        private VideoSeeker _seeker;
        private MediaLibraryService _library;
        private WatchHistoryStore _history;
        private AppSettingsStore _settings;
        private VideoAudioOutputMode _audioOutput;
        private AudioSource _audioSource;

        // Increases whenever another file is opened or closed; tells whether a listener did that in the meantime.
        private int _session;
        private bool _playWhenReady;
        private bool _announceResume;
        private bool _isWithoutSound;
        private string _openError;
        private int _failedOpens;
        private double _position;
        private double _duration;

        private bool _isPrepareDue;
        private float _prepareElapsed;
        private float _mismatchElapsed;
        private bool _wasDisabled;

        // Time without progress, or since an error.
        private float _stalledElapsed;
        private double _progressMark;
        private int _stableSteps;
        private int _recoveries;
        private string _problem;
        private string _harmlessError;

        // Set by VideoPlayer callbacks.
        private bool _endReached;
        private string _error;

        private MovieEntry _previous;
        private MovieEntry _next;
        private float _autoNextRemaining;
        private float _speed = 1f;
        private int _audioTrack;
        private bool _isSoundChecked;
        private Task<bool> _soundCheck;
        private bool _isMediaInfoChanged;

        // What the watch history says about the current movie. Tells when somebody else has changed it.
        private bool _hasRecord;
        private WatchRecord _record;

        // Where the viewer was when they marked the current movie as watched or unwatched, or where they went after its end.
        // NaN = nothing to protect.
        private double _markedAt = double.NaN;
        private bool _hasEnded;

        public MovieEntry Current { get; private set; }

        public PlaybackState State { get; private set; }

        public bool IsPlaying => State == PlaybackState.Playing;

        /// <summary>The movie plays, or will as soon as its file is open.</summary>
        public bool IsRunning => State == PlaybackState.Playing || (State == PlaybackState.Preparing && _playWhenReady);

        public bool IsSeeking => _seeker != null && _seeker.IsActive;

        /// <summary>Where the viewer is, or where they will be once a resume or seek has finished. Updated once per frame.</summary>
        public double PositionSec => _position;

        /// <summary>0 until the movie is prepared for the first time. Stays known while the same file is opened again.</summary>
        public double DurationSec => _duration;

        public float Normalized => _duration > 0.0 ? Mathf.Clamp01((float)(_position / _duration)) : 0f;

        /// <summary>0 to 1, persistent. Does not change <see cref="IsMuted"/>.</summary>
        public float Volume
        {
            get => _settings != null ? _settings.MasterVolume : 1f;
            set
            {
                if (_settings != null)
                {
                    _settings.MasterVolume = value;
                }
            }
        }

        public bool IsMuted
        {
            get => _settings != null && _settings.IsMuted;
            set
            {
                if (_settings != null)
                {
                    _settings.IsMuted = value;
                }
            }
        }

        public bool HasPrevious => _previous != null;

        public bool HasNext => _next != null;

        /// <summary>Snaps to SpeedOptions and applies to every movie until the app is closed.</summary>
        public float PlaybackSpeed
        {
            get => _speed;
            set
            {
                float nearest = _speed;
                foreach (float option in SpeedOptions)
                {
                    if (Mathf.Abs(option - value) < Mathf.Abs(nearest - value))
                    {
                        nearest = option;
                    }
                }

                if (nearest != _speed)
                {
                    _speed = nearest;
                    _isMediaInfoChanged = true;
                    ApplySpeed();
                }
            }
        }

        /// <summary>Size in square pixels, 0 until the movie is prepared.</summary>
        public int VideoWidth { get; private set; }

        public int VideoHeight { get; private set; }

        public float VideoFrameRate { get; private set; }

        /// <summary>0 until the movie is prepared, or when it has no sound that can be played.</summary>
        public int AudioTrackCount { get; private set; }

        public int AudioTrackIndex => _audioTrack;

        public bool IsAutoNextPending => AutoNextMovie != null;

        /// <summary>The movie that starts when the countdown ends, or null.</summary>
        public MovieEntry AutoNextMovie { get; private set; }

        public float AutoNextRemainingSec => IsAutoNextPending ? Mathf.Max(0f, _autoNextRemaining) : 0f;

        /// <summary>
        /// Also raised, with the same state, when <see cref="IsRunning"/> changes while the file is still being opened.
        /// </summary>
        public event Action<PlaybackState> StateChanged;

        public event Action<MovieEntry> CurrentChanged;
        public event Action<PlaybackNotice> Noticed;

        /// <summary>Video size, frame rate, sound tracks, speed, or previous and next movie. Raised at most once per frame.</summary>
        public event Action MediaInfoChanged;

        /// <summary>The countdown to the next movie has started, was cancelled, or has ended.</summary>
        public event Action AutoNextChanged;

        public void Initialize(VideoPlayer player, MediaLibraryService library, WatchHistoryStore history, AppSettingsStore settings)
        {
            Unsubscribe();
            _player = player;
            _picture = player.GetComponent<VideoPlayerRenderTexture>();
            _seeker = new VideoSeeker(player);
            _library = library;
            _history = history;
            _settings = settings;
            _audioSource = player.GetComponent<AudioSource>();
            _audioOutput = player.audioOutputMode == VideoAudioOutputMode.AudioSource && _audioSource != null
                ? VideoAudioOutputMode.AudioSource
                : VideoAudioOutputMode.Direct;

            player.isLooping = false;
            player.loopPointReached += OnLoopPointReached;
            player.seekCompleted += OnSeekCompleted;
            player.errorReceived += OnErrorReceived;
            if (_picture != null)
            {
                _picture.MovieTextureChanged += OnMovieTextureChanged;
            }

            if (_library != null)
            {
                _library.Deleting += OnMovieDeleting;
                _library.Changed += OnLibraryChanged;
            }

            if (_history != null)
            {
                _history.Changed += OnHistoryChanged;
            }

            if (_settings != null)
            {
                _settings.Changed += OnSettingsChanged;
            }
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void Unsubscribe()
        {
            if (_player != null)
            {
                _player.loopPointReached -= OnLoopPointReached;
                _player.seekCompleted -= OnSeekCompleted;
                _player.errorReceived -= OnErrorReceived;
            }

            if (_picture != null)
            {
                _picture.MovieTextureChanged -= OnMovieTextureChanged;
            }

            if (_library != null)
            {
                _library.Deleting -= OnMovieDeleting;
                _library.Changed -= OnLibraryChanged;
            }

            if (_history != null)
            {
                _history.Changed -= OnHistoryChanged;
            }

            if (_settings != null)
            {
                _settings.Changed -= OnSettingsChanged;
            }
        }

        // ------------------------------------------------------------------ commands

        /// <summary>
        /// Plays a movie, from where it was left if <paramref name="resume"/> is set. A movie that is already open continues
        /// (or restarts) without being opened again.
        /// </summary>
        public void PlayMovie(MovieEntry entry, bool resume = true)
        {
            if (entry == null || _player == null)
            {
                return;
            }

            CancelAutoNext();
            if (IsOpen && IsSameFile(Current, entry))
            {
                _markedAt = double.NaN;
                if (!resume)
                {
                    SeekTo(0.0);
                }

                Play();
                return;
            }

            ReportPositionNow();
            double start = resume && _history != null ? _history.GetResumePositionSec(entry.Id) : 0.0;

            // The chosen sound track is kept for the next episodes of a series.
            if (Current == null || Current.RelativeFolder != entry.RelativeFolder)
            {
                _audioTrack = 0;
            }

            ForgetProblems();
            Open(entry, start, true, start > 0.0);
        }

        /// <summary>Plays the movie before this one in the folder, from where it was left.</summary>
        public void PlayPrevious()
        {
            PlayMovie(_previous);
        }

        /// <summary>Plays the movie after this one in the folder, from where it was left.</summary>
        public void PlayNext()
        {
            PlayMovie(_next);
        }

        public void TogglePlayPause()
        {
            if (IsRunning)
            {
                Pause();
            }
            else
            {
                Play();
            }
        }

        /// <summary>Continues after a pause, starts again after the end, and retries after an error.</summary>
        public void Play()
        {
            CancelAutoNext();
            switch (State)
            {
                case PlaybackState.Preparing:
                    SetPlayWhenReady(true);
                    break;
                case PlaybackState.Paused when _player.isPrepared:
                    _player.Play();
                    SetState(PlaybackState.Playing);
                    break;
                case PlaybackState.Paused:
                    // The file was closed meanwhile. The player itself would open it again and start from the beginning.
                    Open(Current, _position, true, false);
                    break;
                case PlaybackState.Ended when _player.isPrepared && _player.canSetTime:
                    SeekTo(0.0);
                    break;
                case PlaybackState.Ended:
                case PlaybackState.Error:
                    ForgetProblems();
                    Open(Current, State == PlaybackState.Error ? _position : 0.0, true, false);
                    break;
            }
        }

        public void Pause()
        {
            CancelAutoNext();
            if (State == PlaybackState.Preparing)
            {
                SetPlayWhenReady(false);
            }
            else if (State == PlaybackState.Playing)
            {
                _player.Pause();
                SetState(PlaybackState.Paused);
                ReportPositionNow();
            }
        }

        /// <summary>Stores the position, closes the file and returns to Idle.</summary>
        public void Stop()
        {
            CancelAutoNext();
            if (Current == null || _player == null)
            {
                return;
            }

            ReportPositionNow();
            int session = ++_session;
            ClosePlayer();
            _player.url = string.Empty;
            ResetMovieState(0.0);
            SetCurrent(null);
            SetState(PlaybackState.Idle);
            if (session == _session)
            {
                SafeEvent.Raise(CurrentChanged, null);
            }
        }

        public void SeekRelative(double deltaSec)
        {
            if (State != PlaybackState.Ended || deltaSec < 0.0)
            {
                SeekTo(_position + deltaSec);
            }
        }

        public void SeekNormalized(float t)
        {
            if (_duration > 0.0)
            {
                SeekTo(Mathf.Clamp01(t) * _duration);
            }
        }

        /// <summary>Plays another sound track of the current movie. The file has to be opened again for that.</summary>
        public void SelectAudioTrack(int index)
        {
            if (!IsOpen || index == _audioTrack || index < 0 || index >= AudioTrackCount)
            {
                return;
            }

            CancelAutoNext();
            ReportPositionNow();
            _audioTrack = index;
            _isMediaInfoChanged = true;
            ForgetProblems();
            Open(Current, State == PlaybackState.Ended ? 0.0 : _position, IsRunning, false);
        }

        /// <summary>For example "音轨 2 · 日语 · 立体声", in the language of the app.</summary>
        public string GetAudioTrackLabel(int index)
        {
            if (index < 0 || index >= AudioTrackCount)
            {
                return string.Empty;
            }

            // While the file is opened again the player knows nothing about its tracks.
            bool isKnown = _player.isPrepared;
            return AudioTrackLabel.Get(index, isKnown ? _player.GetAudioLanguageCode((ushort)index) : null,
                isKnown ? _player.GetAudioChannelCount((ushort)index) : 0,
                _settings != null ? _settings.Language : UiLanguage.Chinese);
        }

        public void PlayAutoNextNow()
        {
            PlayMovie(AutoNextMovie);
        }

        public void CancelAutoNext()
        {
            if (IsAutoNextPending)
            {
                AutoNextMovie = null;
                SafeEvent.Raise(AutoNextChanged);
            }
        }

        /// <summary>
        /// Pushes the current position to the watch history. Call before flushing it. Nothing is stored while a seek is running,
        /// when the position has not changed, or close to the place where the viewer has marked the movie by hand.
        /// </summary>
        public void ReportPositionNow()
        {
            bool hasPosition = _duration > 0.0 && (State == PlaybackState.Playing || State == PlaybackState.Paused) &&
                               !_seeker.IsActive;
            if (_history != null && hasPosition && !(_hasRecord && _record.LastPositionSec == _position) && !IsMarkedHere())
            {
                _history.ReportPosition(Current.Id, _position, _duration);
                ReadRecord();
            }
        }

        private bool IsMarkedHere()
        {
            if (Math.Abs(_position - _markedAt) < MarkStretchSec)
            {
                return true;
            }

            _markedAt = double.NaN;
            return false;
        }

        private void ReadRecord()
        {
            _hasRecord = _history != null && _history.TryGet(Current?.Id, out _record);
        }

        // ------------------------------------------------------------------ opening and closing

        private bool IsOpen => State == PlaybackState.Preparing || State == PlaybackState.Playing ||
                               State == PlaybackState.Paused || State == PlaybackState.Ended;

        private static bool IsSameFile(MovieEntry a, MovieEntry b)
        {
            return a.Id == b.Id && a.FileSizeBytes == b.FileSizeBytes && a.LastWriteUtcTicks == b.LastWriteUtcTicks;
        }

        private void Open(MovieEntry entry, double startSec, bool playWhenReady, bool announceResume)
        {
            int session = ++_session;
            ClosePlayer();
            ResetMovieState(startSec);
            _playWhenReady = playWhenReady;
            _announceResume = announceResume;

            bool isOtherMovie = Current != entry;
            if (isOtherMovie)
            {
                SetCurrent(entry);
            }

            SetState(PlaybackState.Preparing);
            if (isOtherMovie && session == _session)
            {
                SafeEvent.Raise(CurrentChanged, entry);
            }

            if (session != _session)
            {
                return;
            }

            _player.source = VideoSource.Url;
            _player.audioOutputMode = _isWithoutSound ? VideoAudioOutputMode.None : _audioOutput;
            int trackCount = _isWithoutSound ? 0 : _audioTrack + 1;
            _player.controlledAudioTrackCount = (ushort)trackCount;
            for (int track = 0; track < trackCount; track++)
            {
                _player.EnableAudioTrack((ushort)track, track == _audioTrack);
                if (_audioOutput == VideoAudioOutputMode.AudioSource)
                {
                    _player.SetTargetAudioSource((ushort)track, track == _audioTrack ? _audioSource : null);
                }
            }

            _player.url = entry.FullPath;
            _isPrepareDue = true;
        }

        private void ClosePlayer()
        {
            _player.Stop();

            // Otherwise the last picture of the previous movie stays on the screen.
            if (_picture != null)
            {
                _picture.ClearToBlack();
            }
        }

        private void ResetMovieState(double position)
        {
            _seeker.Cancel();
            _position = position;
            _isPrepareDue = false;
            _prepareElapsed = 0f;
            _mismatchElapsed = 0f;
            _wasDisabled = false;
            _stalledElapsed = 0f;
            _progressMark = position;
            _endReached = false;
            _error = null;
            _isSoundChecked = false;
            _soundCheck = null;
        }

        private void ForgetProblems()
        {
            _recoveries = 0;
            _stableSteps = 0;
            _problem = null;
            _harmlessError = null;
            _isWithoutSound = false;
            _openError = null;
            _failedOpens = 0;
        }

        private void SetCurrent(MovieEntry entry)
        {
            Current = entry;
            _duration = 0.0;
            VideoWidth = 0;
            VideoHeight = 0;
            VideoFrameRate = 0f;
            AudioTrackCount = 0;
            _isMediaInfoChanged = true;
            _markedAt = double.NaN;
            _hasEnded = false;
            ReadRecord();
            UpdateNeighbors();
        }

        private void UpdateNeighbors()
        {
            MovieEntry previous = null;
            MovieEntry next = null;
            if (_library != null && Current != null)
            {
                _library.TryGetNeighbor(Current.Id, -1, out previous);
                _library.TryGetNeighbor(Current.Id, 1, out next);
            }

            _isMediaInfoChanged |= previous != _previous || next != _next;
            _previous = previous;
            _next = next;
        }

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            if (_player == null)
            {
                return;
            }

            float elapsed = Mathf.Min(Time.unscaledDeltaTime, MaxFrameSec);
            switch (State)
            {
                case PlaybackState.Preparing:
                    UpdatePreparing(elapsed);
                    break;
                case PlaybackState.Playing:
                case PlaybackState.Paused:
                    UpdateOpen(elapsed);
                    break;
                case PlaybackState.Ended when IsAutoNextPending:
                    _autoNextRemaining -= elapsed;
                    if (_autoNextRemaining <= 0f)
                    {
                        PlayAutoNextNow();
                    }

                    break;
            }

            UpdateSoundCheck();
            if (_isMediaInfoChanged)
            {
                _isMediaInfoChanged = false;
                SafeEvent.Raise(MediaInfoChanged);
            }
        }

        private void UpdatePreparing(float elapsed)
        {
            if (!_player.isActiveAndEnabled)
            {
                // A disabled player ignores Prepare() and drops what it had begun.
                _isPrepareDue = true;
                return;
            }

            if (_isPrepareDue)
            {
                _isPrepareDue = false;
                _error = null;
                _player.Prepare();
            }

            _prepareElapsed += elapsed;
            if (_player.isPrepared && (_position <= 0.0 || _player.canSetTime))
            {
                OnPrepared();
            }
            else if (_prepareElapsed > PrepareTimeoutSec)
            {
                Fail(_openError ?? "The file did not open within " + (int)PrepareTimeoutSec + " seconds");
            }
            else if (_error != null)
            {
                // Waiting costs little, and what made opening fail may be over soon: a decoder that is busy with covers.
                _stalledElapsed += elapsed;
                if (_stalledElapsed > OpenRetrySec)
                {
                    OnOpenFailed(_error);
                }
            }
        }

        // The second attempt is the same again. In the third one the sound is left out, as it may be all that cannot be decoded.
        private void OnOpenFailed(string error)
        {
            _openError ??= error;
            _failedOpens++;
            if (_failedOpens > 2)
            {
                Fail(_openError);
                return;
            }

            _isWithoutSound |= _failedOpens == 2;
            Open(Current, _position, _playWhenReady, _announceResume);
        }

        private void OnPrepared()
        {
            if (_audioTrack > 0 && !_isWithoutSound && _audioTrack >= _player.audioTrackCount)
            {
                // This episode has fewer sound tracks than the one the track was chosen for.
                _audioTrack = 0;
                _isMediaInfoChanged = true;
                Open(Current, _position, _playWhenReady, _announceResume);
                return;
            }

            int session = _session;
            string openError = _isWithoutSound ? _openError : null;
            _openError = null;
            _failedOpens = 0;
            ReadMediaInfo();

            // The texture gets the size of this movie before its first picture. The component also listens to the player
            // itself, but only this call is certain to come before Play().
            if (_picture != null)
            {
                _picture.OnMoviePrepared();
                if (session != _session)
                {
                    return;
                }
            }

            // Neither survives opening a file on every platform.
            ApplyAudio();
            ApplySpeed();

            if (_position > 0.0 && (_duration <= 0.0 || _position <= _duration - EndMarginSec))
            {
                // Followed by Play() at once, the player shows no picture before it has reached this position.
                _seeker.Start(_position, true);
            }
            else
            {
                _position = 0.0;
                _announceResume = false;
            }

            if (_playWhenReady)
            {
                _player.Play();
                SetState(PlaybackState.Playing);
            }
            else
            {
                // Without Pause() the first picture is not shown.
                _player.Pause();
                SetState(PlaybackState.Paused);
            }

            if (_announceResume && session == _session)
            {
                _announceResume = false;
                Notice(PlaybackNoticeKind.Resumed, _position, null);
            }

            if (openError != null && session == _session)
            {
                Notice(PlaybackNoticeKind.AudioUnavailable, _position, openError);
            }
        }

        private void UpdateOpen(float elapsed)
        {
            if (!_player.isPrepared)
            {
                UpdateClosed(elapsed);
                return;
            }

            if (_endReached)
            {
                _endReached = false;
                if (State == PlaybackState.Playing)
                {
                    Finish();
                    return;
                }
            }

            if (VideoWidth == 0 || _duration <= 0.0)
            {
                ReadMediaInfo();
            }

            int session = _session;
            bool wasSeeking = _seeker.IsActive;
            _seeker.Update(elapsed);
            if (_seeker.HasGivenUp)
            {
                Recover("The player did not reach the wanted position");
                return;
            }

            _position = _seeker.IsActive ? _seeker.Target : Math.Max(0.0, _player.time);
            if (wasSeeking && !_seeker.IsActive && State == PlaybackState.Paused)
            {
                ReportPositionNow();
            }

            // Listeners of a report or a state change may have opened another movie.
            if (session == _session)
            {
                FollowPlayer(elapsed);
            }

            if (session == _session && State == PlaybackState.Playing)
            {
                WatchProgress(elapsed);
            }
        }

        // The player loses its file without any event when it is disabled, and maybe when the system takes its decoder away.
        private void UpdateClosed(float elapsed)
        {
            if (!_player.isActiveAndEnabled)
            {
                _wasDisabled = true;
            }
            else if (_wasDisabled)
            {
                Open(Current, _position, State == PlaybackState.Playing, false);
            }
            else
            {
                _mismatchElapsed += elapsed;
                if (_mismatchElapsed > MismatchGraceSec)
                {
                    Recover("The video player closed the file unexpectedly");
                }
            }
        }

        // The VideoPlayer can be paused and resumed behind our back: by the system, or by the legacy scrub control. It may also
        // follow our own calls with a delay, therefore only a lasting difference counts.
        private void FollowPlayer(float elapsed)
        {
            bool shouldPlay = State == PlaybackState.Playing;
            if (_player.isPlaying == shouldPlay || _seeker.IsActive)
            {
                _mismatchElapsed = 0f;
                return;
            }

            _mismatchElapsed += elapsed;
            if (_mismatchElapsed <= MismatchGraceSec)
            {
                return;
            }

            _mismatchElapsed = 0f;
            if (!shouldPlay)
            {
                SetState(PlaybackState.Playing);
            }
            else if (IsAtEnd)
            {
                Finish();
            }
            else if (_player.isPaused)
            {
                SetState(PlaybackState.Paused);
                ReportPositionNow();
            }
            else
            {
                _player.Play();
            }
        }

        // Reports the position for every second of the movie and notices when the picture stands still.
        private void WatchProgress(float elapsed)
        {
            if (_seeker.IsActive)
            {
                _progressMark = _seeker.Target;
                _stalledElapsed = 0f;
                return;
            }

            _stalledElapsed += elapsed;
            if (Math.Abs(_position - _progressMark) >= ProgressStepSec)
            {
                _progressMark = _position;
                _stalledElapsed = 0f;
                _recoveries = ++_stableSteps >= StableSteps ? 0 : _recoveries;
                string error = _error;
                _error = null;
                CheckSound();
                int session = _session;
                ReportPositionNow();
                if (error != null && session == _session)
                {
                    OnHarmlessError(error);
                }
            }
            else if (_error != null && _stalledElapsed > ErrorGraceSec)
            {
                // Android may take the decoder away for another task. A file that is really damaged fails after the last attempt.
                Recover(_error);
            }
            else if (_stalledElapsed > FreezeSec)
            {
                _stalledElapsed = 0f;
                if (IsAtEnd)
                {
                    Finish();
                }
                else
                {
                    // The decoder may be gone without the player noticing, for example after a sleep.
                    Recover("The picture stands still");
                }
            }
        }

        // Once per movie, after it has played for a moment: is it meant to be silent?
        private void CheckSound()
        {
            if (_isSoundChecked || _isWithoutSound)
            {
                return;
            }

            _isSoundChecked = true;
            ReadMediaInfo();
            if (AudioTrackCount == 0)
            {
                _soundCheck = SoundTrackCheck.HasSoundTrack(Current.FullPath);
            }
        }

        // Apart from the other updates, because a listener may react to the notice by opening another movie.
        private void UpdateSoundCheck()
        {
            if (_soundCheck == null || !_soundCheck.IsCompleted)
            {
                return;
            }

            bool isUndecodable = _soundCheck.Status == TaskStatus.RanToCompletion && _soundCheck.Result;
            _soundCheck = null;
            if (isUndecodable)
            {
                Notice(PlaybackNoticeKind.AudioUnavailable, _position, "The sound track cannot be decoded");
            }
        }

        private void OnHarmlessError(string error)
        {
            if (error == _harmlessError)
            {
                return;
            }

            _harmlessError = error;
            Debug.LogWarning("[MoviePlaybackController] The video player reported an error but continues: " + error);
            if (error.IndexOf("audio", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Notice(PlaybackNoticeKind.AudioUnavailable, _position, error);
            }
        }

        // Opens the file again at the same position. When that did not help the last time, the viewer has to know: a still
        // picture must not pass for playback, which counts as treatment.
        private void Recover(string reason)
        {
            if (_recoveries >= MaxRecoveries || (_recoveries > 0 && _stableSteps == 0))
            {
                Fail(_problem ?? reason);
                return;
            }

            _problem = reason;
            _recoveries++;
            _stableSteps = 0;
            Debug.LogWarning("[MoviePlaybackController] " + reason + ", opening it again: " + Current.Id);
            Open(Current, _position, State == PlaybackState.Playing, false);
        }

        private bool IsAtEnd => _duration > 0.0 && _position >= _duration - 1.0;

        private void Finish()
        {
            int session = _session;

            // A truncated file ends long before its stated duration and must not count as watched.
            double reached = _seeker.IsActive && _seeker.Target < _duration - 1.0 ? _player.time : _position;
            bool isComplete = _duration <= 0.0 || reached >= _duration * WatchHistoryStore.CompletedFraction;
            string detail = null;
            if (isComplete)
            {
                reached = Math.Max(reached, _duration);
                _position = reached;
                _hasEnded = true;
                if (!IsMarkedHere())
                {
                    _history?.MarkCompleted(Current.Id, _duration);
                    ReadRecord();
                }
            }
            else
            {
                detail = "The file ended after " + (int)reached + " of " + (int)_duration + " seconds";
                _position = reached;
                ReportPositionNow();
            }

            if (session != _session)
            {
                // A listener of the watch history has opened another movie or stopped.
                return;
            }

            _seeker.Cancel();
            _error = null;

            // Set before the events: listeners of StateChanged can already tell whether something follows.
            if (isComplete && _next != null && _settings != null && _settings.AutoPlayNext)
            {
                AutoNextMovie = _next;
                _autoNextRemaining = AutoNextDelaySeconds;
            }

            SetState(PlaybackState.Ended);
            if (session == _session && State == PlaybackState.Ended)
            {
                Notice(PlaybackNoticeKind.Finished, reached, detail);
            }

            if (session == _session && IsAutoNextPending)
            {
                SafeEvent.Raise(AutoNextChanged);
            }
        }

        private void Fail(string error)
        {
            Debug.LogWarning("[MoviePlaybackController] Cannot play " + Current.Id + ": " + error);
            int session = _session;
            ReportPositionNow();
            if (session != _session)
            {
                return;
            }

            double position = _position;
            session = ++_session;
            ClosePlayer();
            ResetMovieState(position);
            SetState(PlaybackState.Error);
            if (session == _session)
            {
                Notice(PlaybackNoticeKind.Failed, position, error);
            }
        }

        private void Notice(PlaybackNoticeKind kind, double position, string detail)
        {
            SafeEvent.Raise(Noticed, new PlaybackNotice(kind, Current, position, detail));
        }

        private void SetState(PlaybackState state)
        {
            if (State != state)
            {
                State = state;
                _mismatchElapsed = 0f;
                _stalledElapsed = 0f;
                SafeEvent.Raise(StateChanged, state);
            }
        }

        private void SetPlayWhenReady(bool value)
        {
            if (_playWhenReady != value)
            {
                _playWhenReady = value;
                SafeEvent.Raise(StateChanged, State);
            }
        }

        private void ReadMediaInfo()
        {
            if (_duration <= 0.0)
            {
                double length = _player.length;
                _duration = length > 0.0 && !double.IsInfinity(length) ? length : 0.0;
            }

            Vector2Int size = VideoPlayerRenderTexture.GetSourceSize(_player);
            float frameRate = _player.frameRate;
            frameRate = frameRate > 0f && !float.IsInfinity(frameRate) ? frameRate : 0f;
            int trackCount = _isWithoutSound ? 0 : _player.audioTrackCount;
            if (size.x != VideoWidth || size.y != VideoHeight || frameRate != VideoFrameRate || trackCount != AudioTrackCount)
            {
                VideoWidth = size.x;
                VideoHeight = size.y;
                VideoFrameRate = frameRate;
                AudioTrackCount = trackCount;
                _isMediaInfoChanged = true;
            }
        }

        // ------------------------------------------------------------------ seeking, sound, speed

        private void SeekTo(double target)
        {
            if (!IsOpen || double.IsNaN(target))
            {
                return;
            }

            CancelAutoNext();
            if (_duration > 0.0)
            {
                target = Math.Min(target, _duration - EndMarginSec);
            }

            target = Math.Max(0.0, target);
            if (_hasEnded && _record.Completed)
            {
                // Looking at a scene again does not undo "watched". That takes playing on from there for a while.
                _markedAt = target;
            }

            if (State == PlaybackState.Ended && (target > 0.0 || !_player.isPrepared))
            {
                // Play() starts a finished movie at the beginning, wherever it was sent before. After opening it again it does not.
                ForgetProblems();
                Open(Current, target, true, false);
            }
            else if (State == PlaybackState.Preparing || !_player.isPrepared)
            {
                // Takes effect as soon as the file is open.
                _position = target;
                _announceResume = false;
            }
            else if (_player.canSetTime)
            {
                _position = target;
                _seeker.Start(target);
                if (State == PlaybackState.Ended)
                {
                    _player.Play();
                    SetState(PlaybackState.Playing);
                }
            }
        }

        private void ApplyAudio()
        {
            if (_player == null || !_player.isPrepared || _isWithoutSound)
            {
                return;
            }

            float volume = Volume;
            bool isMuted = IsMuted;
            if (_audioOutput == VideoAudioOutputMode.AudioSource)
            {
                _audioSource.volume = volume;
                _audioSource.mute = isMuted;
                return;
            }

            int trackCount = _player.controlledAudioTrackCount;
            for (int track = 0; track < trackCount; track++)
            {
                _player.SetDirectAudioVolume((ushort)track, volume);
                _player.SetDirectAudioMute((ushort)track, isMuted);
            }
        }

        private void ApplySpeed()
        {
            if (_player != null && _player.isPrepared && _player.canSetPlaybackSpeed)
            {
                _player.playbackSpeed = _speed;
            }
        }

        // ------------------------------------------------------------------ events of other components

        private void OnLoopPointReached(VideoPlayer source)
        {
            _endReached = State == PlaybackState.Playing;
        }

        private void OnSeekCompleted(VideoPlayer source)
        {
            _seeker.OnSeekCompleted();
        }

        private void OnErrorReceived(VideoPlayer source, string message)
        {
            // The first error counts. A decoder may repeat its complaint in every frame.
            if (Current != null && IsOpen && _error == null)
            {
                _error = string.IsNullOrEmpty(message) ? "Unknown video player error" : message;
                _progressMark = _position;
                _stalledElapsed = 0f;
            }
        }

        // The new texture is black, and a paused player draws nothing by itself.
        private void OnMovieTextureChanged()
        {
            if (State == PlaybackState.Paused && _player.canSetTime)
            {
                _seeker.Start(_position);
            }
        }

        private void OnMovieDeleting(MovieEntry entry)
        {
            if (Current != null && Current.Id == entry.Id)
            {
                Stop();
            }
            else if (IsAutoNextPending && AutoNextMovie.Id == entry.Id)
            {
                CancelAutoNext();
            }
        }

        private void OnLibraryChanged()
        {
            UpdateNeighbors();
            if (IsAutoNextPending && AutoNextMovie != _next)
            {
                if (_next == null)
                {
                    CancelAutoNext();
                }
                else
                {
                    AutoNextMovie = _next;
                    SafeEvent.Raise(AutoNextChanged);
                }
            }
        }

        // Only marks made by hand come without an id.
        private void OnHistoryChanged(string movieId)
        {
            if (movieId != null || Current == null)
            {
                return;
            }

            bool hadRecord = _hasRecord;
            WatchRecord old = _record;
            ReadRecord();
            if (_hasRecord != hadRecord || _record.Completed != old.Completed || _record.LastPositionSec != old.LastPositionSec)
            {
                _markedAt = _position;
            }
        }

        private void OnSettingsChanged()
        {
            ApplyAudio();
            if (!_settings.AutoPlayNext)
            {
                CancelAutoNext();
            }
        }
    }
}
