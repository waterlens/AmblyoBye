using System;
using AmblyoBye.Core;
using AmblyoBye.Media;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// What the picture, the HUD and the toasts do with the movie; there is one for each playback controller. Steps of ten
    /// seconds are added up and sent as one seek, because in a 4K file every seek takes seconds.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class CinemaHudCommands : MonoBehaviour
    {
        private const double StepSeconds = 10.0;
        private const float RepeatSeconds = 0.4f;
        private const float SettleSeconds = 0.25f;

        // Sideways deflection that starts a step, and the one that ends it.
        private const float PressAt = 0.6f;
        private const float ReleaseAt = 0.45f;

        // XRI reports the stick in every frame while it is deflected, and not at all once it is released. Both limits count: a
        // frame can take long while the decoder seeks.
        private const float SilenceSeconds = 0.12f;
        private const int SilenceFrames = 3;

        // The player ends a movie instead of showing its last moment.
        private const double EndMarginSec = 0.5;

        // Less is not worth the wait, for example at the very start or the very end.
        private const double SmallestSeekSec = 1.0;

        private AppServices _services;
        private MoviePlaybackController _playback;
        private int _stickPointer;
        private int _stickDirection;
        private float _stickTime;
        private int _stickFrame;
        private float _nextStepTime;
        private float _stepTime;

        /// <summary>Steps were added, sent or dropped.</summary>
        public event Action Changed;

        /// <summary>The movie was sent to this second.</summary>
        public event Action<double> Jumped;

        /// <summary>Steps are being added up; the seek follows.</summary>
        public bool IsSeekPending { get; private set; }

        /// <summary>Sum of the steps that have not been sent.</summary>
        public double PendingSec { get; private set; }

        /// <summary>False while steps are pending that cancel each other or cannot go any further.</summary>
        public bool IsPendingSumUseful => Math.Abs(PendingSec) > SmallestSeekSec;

        /// <summary>The picture of the new place has not arrived. That takes up to some seconds in a 4K file.</summary>
        public bool IsSeeking => _playback.IsSeeking;

        /// <summary>Where the movie is, or will be after the pending steps.</summary>
        public double PositionSec
        {
            get
            {
                double position = Math.Max(0.0, _playback.PositionSec + PendingSec);
                double duration = DurationSec;
                return duration > 0.0 ? Math.Min(position, duration) : position;
            }
        }

        /// <summary>Known from the last time while the file is still being opened. 0 = unknown.</summary>
        public double DurationSec
        {
            get
            {
                double duration = _playback.DurationSec;
                if (duration <= 0.0 && _playback.Current != null && _services.History != null
                    && _services.History.TryGet(_playback.Current.Id, out WatchRecord record))
                {
                    duration = record.DurationSec;
                }

                return duration > 0.0 ? duration : 0.0;
            }
        }

        /// <summary>How far the popover of the bar reaches up from it in pixels, 0 while it is closed. Messages stand above it.</summary>
        public float PopoverTop { get; set; }

        /// <summary>For a click on a message: like every click beside the popover it closes it.</summary>
        public Action ClosePopover { get; set; }

        /// <summary>The movie plays, or will as soon as its file is open.</summary>
        public bool IsRunning => _playback.IsRunning;

        /// <summary>Null without a playback controller.</summary>
        public static CinemaHudCommands Get(AppServices services)
        {
            MoviePlaybackController playback = services?.Playback;
            if (playback == null)
            {
                return null;
            }

            if (!playback.TryGetComponent(out CinemaHudCommands commands))
            {
                commands = playback.gameObject.AddComponent<CinemaHudCommands>();
                commands.Initialize(services);
            }

            return commands;
        }

        /// <summary>A click on the picture. Returns the icon that answers it.</summary>
        public UIIcon PressPicture()
        {
            if (_playback.State == PlaybackState.Idle)
            {
                _services.OpenControlCenter?.Invoke(ControlCenterTab.Library);
                return UIIcon.None;
            }

            if (_playback.IsAutoNextPending)
            {
                // Pausing means here: do not start the next one. Playing the finished episode again would be a surprise.
                _playback.CancelAutoNext();
                return UIIcon.Pause;
            }

            PressPlay();
            return IsRunning ? UIIcon.Play : UIIcon.Pause;
        }

        /// <summary>Pause, continue, start again after the end, or try again after an error.</summary>
        public void PressPlay()
        {
            _playback.TogglePlayPause();
        }

        /// <param name="share">From 0 to 1.</param>
        public void SeekTo(float share)
        {
            _playback.SeekNormalized(share);
            Jumped?.Invoke(_playback.PositionSec);
        }

        /// <summary>
        /// Thumbstick over the picture, the HUD or a toast. Left and right are steps of ten seconds that repeat while the stick is
        /// held; up and down do nothing.
        /// </summary>
        public void Scroll(PointerEventData eventData)
        {
            Vector2 stick = UIPointer.GetStick(eventData);
            float now = Time.unscaledTime;
            if (!IsStickHeld(now))
            {
                _stickDirection = 0;
            }

            // The hand that started keeps the lead. Two sticks in opposite directions would otherwise step in every frame.
            if (_stickDirection != 0 && eventData.pointerId != _stickPointer)
            {
                return;
            }

            float strength = Mathf.Abs(stick.x);
            bool isPushed = _stickDirection != 0 ? strength >= ReleaseAt : strength >= PressAt && strength > Mathf.Abs(stick.y);
            if (!isPushed)
            {
                _stickDirection = 0;
                return;
            }

            int direction = stick.x > 0f ? 1 : -1;
            if (direction != _stickDirection)
            {
                _stickDirection = direction;
                _stickPointer = eventData.pointerId;
                _nextStepTime = now;
            }

            _stickTime = now;
            _stickFrame = Time.frameCount;
            if (now < _nextStepTime)
            {
                return;
            }

            _nextStepTime = now + RepeatSeconds;
            if (Step(direction))
            {
                UIHaptics.Pulse(eventData, 0.14f, 0.02f);
            }
        }

        /// <summary>Adds ten seconds forward (1) or back (-1). Returns false when there is nothing to seek in.</summary>
        public bool Step(int direction)
        {
            if (!CanStep(direction))
            {
                return false;
            }

            if (_playback.IsAutoNextPending)
            {
                _playback.CancelAutoNext();
            }

            double position = _playback.PositionSec;
            double target = position + PendingSec + direction * StepSeconds;
            double duration = DurationSec;
            if (duration > 0.0)
            {
                target = Math.Min(target, duration - EndMarginSec);
            }

            PendingSec = Math.Max(0.0, target) - position;
            IsSeekPending = true;
            _stepTime = Time.unscaledTime;
            enabled = true;
            Changed?.Invoke();
            return true;
        }

        private void Initialize(AppServices services)
        {
            _services = services;
            _playback = services.Playback;
            _playback.StateChanged += OnStateChanged;
            _playback.CurrentChanged += OnMovieChanged;
            enabled = false;
        }

        private void OnDestroy()
        {
            if (_playback != null)
            {
                _playback.StateChanged -= OnStateChanged;
                _playback.CurrentChanged -= OnMovieChanged;
            }
        }

        // Only runs while steps wait to be sent.
        private void Update()
        {
            float now = Time.unscaledTime;
            if (!IsStickHeld(now) && now >= Mathf.Max(_stepTime, _stickTime) + SettleSeconds)
            {
                Send();
            }
        }

        private bool IsStickHeld(float now)
        {
            return _stickDirection != 0 && (now - _stickTime <= SilenceSeconds || Time.frameCount - _stickFrame <= SilenceFrames);
        }

        private void Send()
        {
            double sum = PendingSec;
            bool isUseful = IsPendingSumUseful;
            Clear();
            if (isUseful)
            {
                _playback.SeekRelative(sum);
            }

            Changed?.Invoke();
        }

        private void Clear()
        {
            PendingSec = 0.0;
            IsSeekPending = false;
            enabled = false;
        }

        private bool CanStep(int direction)
        {
            switch (_playback.State)
            {
                case PlaybackState.Preparing:
                case PlaybackState.Playing:
                case PlaybackState.Paused:
                    return true;
                case PlaybackState.Ended:
                    return direction < 0 || PendingSec < 0.0;
                default:
                    return false;
            }
        }

        private void OnStateChanged(PlaybackState state)
        {
            if (state == PlaybackState.Idle || state == PlaybackState.Error)
            {
                DropSteps();
            }
        }

        private void OnMovieChanged(MovieEntry movie)
        {
            DropSteps();
        }

        private void DropSteps()
        {
            if (IsSeekPending)
            {
                Clear();
                Changed?.Invoke();
            }
        }
    }
}
