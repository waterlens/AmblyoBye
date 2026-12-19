using AmblyoBye.Media;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The player bar below the picture. It stays while nothing plays; during a movie it shows up when the ray moves or a button
    /// is used, and leaves after four seconds. Hidden it is inactive except for an invisible sensor.
    /// </summary>
    public sealed class CinemaHudView : MonoBehaviour
    {
        /// <summary>Surfaces on which pointer movement is measured.</summary>
        internal const int HudArea = 0;
        internal const int PictureArea = 1;

        private const float Radius = 20f;
        private const float StaySeconds = 4f;
        private const float FadeInSeconds = 0.18f;

        // Longer than the popover needs to close, so that it is gone before its parent is switched off.
        private const float FadeOutSeconds = 0.3f;

        // The time is brought up to date four times per second.
        private const float RefreshSeconds = 0.25f;

        // The headset may have slept since the last frame.
        private const float MaxFrameSeconds = 0.1f;

        // A worn thumbstick never rests at exactly zero.
        private const float StickInUse = 0.45f;

        private readonly CinemaHudActivity _activity = new CinemaHudActivity();
        private AppServices _services;
        private MoviePlaybackController _playback;
        private CinemaHudCommands _commands;
        private RectTransform _canvas;
        private Image _sensor;
        private GameObject _content;
        private CanvasGroup _group;
        private CinemaHudScrubBar _bar;
        private CinemaHudControls _controls;
        private bool _isShown;
        private float _shownUntil;
        private float _nextRefresh;

        /// <summary>Turns a child of the tilted HUD so that it stands parallel to the picture.</summary>
        internal static Quaternion Upright { get; } = Quaternion.Euler(-16f, 0f, 0f);

        internal bool IsPanelOpen { get; private set; }

        public static CinemaHudView Create(Transform hudAnchor, AppServices services)
        {
            var root = new GameObject("CinemaHud");
            root.transform.SetParent(hudAnchor, false);
            if (hudAnchor != null)
            {
                root.layer = hudAnchor.gameObject.layer;
            }

            var view = root.AddComponent<CinemaHudView>();
            view.Build(services ?? new AppServices());
            return view;
        }

        /// <summary>The HUD steps aside while the Control Center or the Gabor arena is open.</summary>
        public void SetPanelOpen(bool isOpen)
        {
            if (IsPanelOpen == isOpen)
            {
                return;
            }

            IsPanelOpen = isOpen;
            _sensor.raycastTarget = !isOpen;
            if (isOpen)
            {
                SetShown(false);
            }
            else
            {
                Wake();
            }
        }

        /// <summary>Shows the HUD for the next four seconds.</summary>
        internal void Wake()
        {
            _shownUntil = Time.unscaledTime + StaySeconds;
            enabled = true;
        }

        /// <summary>Wakes the HUD when the ray moves, but not when it rests or trembles.</summary>
        internal void TrackPointer(PointerEventData eventData, RectTransform area, int areaId)
        {
            if (IsPanelOpen || !UIPointer.TryGetLocalPoint(area, eventData, out Vector2 point))
            {
                return;
            }

            // The same distance on both surfaces.
            float scale = area.lossyScale.x / Mathf.Max(_canvas.lossyScale.x, 1e-6f);
            if (_activity.IsDeliberate(eventData.pointerId, areaId, point * scale, Time.unscaledTime))
            {
                Wake();
            }
        }

        internal void Scroll(PointerEventData eventData)
        {
            if (IsPanelOpen)
            {
                return;
            }

            Vector2 stick = UIPointer.GetStick(eventData);
            if (Mathf.Abs(stick.x) >= StickInUse || Mathf.Abs(stick.y) >= StickInUse)
            {
                Wake();
            }

            if (_commands != null)
            {
                _commands.Scroll(eventData);
            }
        }

        private void Build(AppServices services)
        {
            _services = services;
            _playback = services.Playback;
            _commands = CinemaHudCommands.Get(services);
            _canvas = UIBuilder.CreateWorldCanvas(transform, "CinemaHudCanvas", UITheme.HudSize, UITheme.HudMetresPerPx, UITheme.HudOrder,
                new Vector2(0.5f, 1f));
            _sensor = _canvas.gameObject.AddComponent<Image>();
            _sensor.color = Color.clear;
            _sensor.canvasRenderer.cullTransparentMesh = true;
            CinemaHudSensor.Attach(_canvas, this);

            RectTransform content = UIBuilder.CreateStretched(_canvas, "HudContent");
            _content = content.gameObject;
            _group = _content.AddComponent<CanvasGroup>();

            // No target for the ray: the sensor behind it handles the pointer and the thumbstick.
            UIBuilder.CreateSurface(content, "Glass", 0f, 0f, UITheme.HudSize.x, UITheme.HudSize.y, UITheme.BarGlass, Radius);
            _bar = CinemaHudScrubBar.Create(content);
            _bar.HoldChanged += OnTrackUsed;
            _bar.Released += Seek;
            _controls = new CinemaHudControls(content, services, _commands, Wake);

            // Last, because components only settle on active objects.
            _group.alpha = 0f;
            SetInput(false);
            _content.SetActive(false);
            Subscribe();
        }

        private void Subscribe()
        {
            if (_commands != null)
            {
                _playback.StateChanged += OnStateChanged;
                _playback.CurrentChanged += OnMovieChanged;
                _playback.MediaInfoChanged += Refresh;
                _commands.Changed += Refresh;
            }

            if (_services.Therapy != null)
            {
                _services.Therapy.ClearViewChanged += Refresh;
            }

            // Volume and mute are settings.
            if (_services.Settings != null)
            {
                _services.Settings.Changed += Refresh;
            }

            I18n.LanguageChanged += Refresh;
        }

        private void OnDestroy()
        {
            I18n.LanguageChanged -= Refresh;
            if (_playback != null)
            {
                _playback.StateChanged -= OnStateChanged;
                _playback.CurrentChanged -= OnMovieChanged;
                _playback.MediaInfoChanged -= Refresh;
            }

            if (_commands != null)
            {
                _commands.Changed -= Refresh;
                _commands.ClosePopover = null;
                _commands.PopoverTop = 0f;
            }

            if (_services == null)
            {
                return;
            }

            if (_services.Therapy != null)
            {
                _services.Therapy.ClearViewChanged -= Refresh;
            }

            if (_services.Settings != null)
            {
                _services.Settings.Changed -= Refresh;
            }
        }

        // Switched off while the HUD is hidden.
        private void Update()
        {
            if (_bar.IsHeld)
            {
                _bar.CheckHold();
            }

            float now = Time.unscaledTime;
            SetShown(WantsToBeShown(now));
            if (!_isShown)
            {
                return;
            }

            if (_group.blocksRaycasts)
            {
                _controls.Tick(Mathf.Min(Time.unscaledDeltaTime, MaxFrameSeconds));
            }

            if (now >= _nextRefresh)
            {
                RefreshTime();
            }
        }

        private bool WantsToBeShown(float now)
        {
            if (IsPanelOpen)
            {
                return false;
            }

            bool isPlaying = _commands != null && _playback.State == PlaybackState.Playing;
            return !isPlaying || now < _shownUntil || _bar.IsHeld || _controls.IsInUse;
        }

        private void SetShown(bool isShown)
        {
            if (isShown == _isShown)
            {
                enabled = isShown;
                return;
            }

            _isShown = isShown;
            enabled = isShown;
            if (isShown)
            {
                _content.SetActive(true);
                Refresh();

                // The buttons react only once they can be seen.
                UIAnimator.Alpha(_group, 1f, FadeInSeconds, 0f, OnFadedIn);
                return;
            }

            // First the input, then the fade: a ray must not find a target that is about to disappear.
            SetInput(false);
            _bar.Cancel();
            _controls.ClosePopover();
            UIAnimator.Alpha(_group, 0f, FadeOutSeconds, 0f, OnFadedOut);
        }

        private void OnFadedIn()
        {
            if (_isShown)
            {
                _controls.IgnoreRestingRay();
                SetInput(true);
            }
        }

        private void OnFadedOut()
        {
            if (!_isShown)
            {
                _content.SetActive(false);
            }
        }

        // The group does not reach the raycasters of canvases with their own order.
        private void SetInput(bool isOn)
        {
            _group.blocksRaycasts = isOn;
            _bar.Raycaster.enabled = isOn;
        }

        private void Refresh()
        {
            if (_isShown)
            {
                _controls.Refresh();
                RefreshTime();
            }
        }

        private void RefreshTime()
        {
            _nextRefresh = Time.unscaledTime + RefreshSeconds;
            PlaybackState state = _commands != null && _playback.Current != null ? _playback.State : PlaybackState.Idle;
            bool isOpen = state == PlaybackState.Playing || state == PlaybackState.Paused || state == PlaybackState.Ended;

            // After an error it still counts where the movie stopped, because the next attempt starts there.
            if (isOpen || (state == PlaybackState.Error && _commands.DurationSec > 0.0))
            {
                _bar.Show(_commands.PositionSec, _commands.DurationSec, isOpen && _playback.DurationSec > 0.0);
            }
            else
            {
                _bar.ShowNothing();
            }
        }

        private void OnTrackUsed()
        {
            Wake();
            _controls.ClosePopover();
        }

        private void Seek(float share)
        {
            _commands.SeekTo(share);
            RefreshTime();
        }

        private void OnStateChanged(PlaybackState state)
        {
            if (state == PlaybackState.Playing)
            {
                _shownUntil = Time.unscaledTime + StaySeconds;
            }

            enabled = !IsPanelOpen;
            Refresh();
        }

        private void OnMovieChanged(MovieEntry movie)
        {
            Refresh();
        }
    }
}
