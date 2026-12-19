using System;
using System.IO;
using AmblyoBye.Media;
using AmblyoBye.Therapy;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Short messages, the countdown to the next episode, the daily goal and the rest reminder. They stand above the HUD, over
    /// the lower edge of the picture, or inside the lower edge of the Control Center while that is open.
    /// </summary>
    /// <remarks>
    /// Two capsules take turns, so a new message never changes the one that is fading. Every capsule gives up the pointer before
    /// it is switched off: when a target vanishes under a ray, XRI reports the new target first and then the loss of the old one,
    /// and the thumbstick would stay on locomotion.
    /// In the Gabor arena they rest. The goal, the rest reminder and the last problem are shown after it.
    /// </remarks>
    public sealed class ToastView : MonoBehaviour
    {
        private const float CanvasWidth = 1200f;
        private const float CanvasHeight = 230f;
        private const float Bottom = 40f;
        private const float StackGap = 12f;

        // Above everything of the HUD and of the Control Center but below dialogs. The popover of the HUD is in front of the picture
        // with an area that closes it, and a message that leaves soon must not need two clicks.
        private const int HudModeOrder = UITheme.HudOrder + UITheme.PopoverOrderOffset + 1;
        private const int PanelModeOrder = UITheme.ControlCenterOrder + 10;

        // From the centre of the panel. The capsule then ends 24 px above the lower edge.
        private const float PanelModeBottomPx = -436f;
        private const float DepthMetres = -0.02f;

        private const float ActionSeconds = 6f;
        private const float GoalSeconds = 4f;
        private const float RestSeconds = 15f;

        private AppServices _services;
        private MoviePlaybackController _playback;
        private CinemaHudCommands _commands;
        private Transform _hudAnchor;
        private Transform _panelAnchor;
        private RectTransform _canvas;
        private UICanvasOrder _order;
        private ToastCapsule _current;
        private ToastCapsule _other;
        private ToastCountdown _countdown;
        private ToastMessage _resumed;
        private ToastMessage _goal;

        // Shown one after another, in this order, as soon as nothing else is there.
        private ToastMessage _waitingGoal;
        private ToastMessage _waitingRest;
        private ToastMessage _waitingProblem;
        private bool _isResting;
        private bool _isPanelOpen;

        public static ToastView Create(Transform hudAnchor, Transform panelAnchor, AppServices services)
        {
            var root = new GameObject("Toasts");
            Transform anchor = hudAnchor != null ? hudAnchor : panelAnchor;
            root.transform.SetParent(anchor, false);
            if (anchor != null)
            {
                root.layer = anchor.gameObject.layer;
            }

            var view = root.AddComponent<ToastView>();
            view._hudAnchor = hudAnchor;
            view._panelAnchor = panelAnchor;
            view.Build(services ?? new AppServices());
            return view;
        }

        /// <summary>Moves the capsule between the picture and the lower edge of the Control Center.</summary>
        public void SetPanelOpen(bool isOpen)
        {
            _isPanelOpen = isOpen;
            Transform anchor = isOpen ? _panelAnchor : _hudAnchor;
            if (anchor == null)
            {
                return;
            }

            // The order first: canvases inside read it when the parent changes.
            _order.SetAbsolute(isOpen ? PanelModeOrder : HudModeOrder);
            transform.SetParent(anchor, false);
            float scale = isOpen ? UITheme.PanelMetresPerPx : UITheme.HudMetresPerPx;
            _canvas.localScale = Vector3.one * scale;
            _canvas.localRotation = isOpen ? Quaternion.identity : CinemaHudView.Upright;
            _canvas.localPosition = new Vector3(0f, isOpen ? PanelModeBottomPx * scale : 0f, DepthMetres);
        }

        /// <summary>While they rest nothing is shown. What is still worth knowing later comes up when the rest ends.</summary>
        public void SetResting(bool isResting)
        {
            _isResting = isResting;
            if (isResting)
            {
                // Its button belongs to a moment that will be over.
                _current.Dismiss();
            }

            enabled = true;
        }

        /// <summary>The viewer has rested in the meantime.</summary>
        public void DropRestReminder()
        {
            _waitingRest = null;
        }

        private void Build(AppServices services)
        {
            _services = services;
            _playback = services.Playback;
            _commands = CinemaHudCommands.Get(services);
            _canvas = UIBuilder.CreateWorldCanvas(transform, "ToastCanvas", new Vector2(CanvasWidth, CanvasHeight), UITheme.HudMetresPerPx,
                HudModeOrder, new Vector2(0.5f, 0f));
            _order = _canvas.GetComponent<UICanvasOrder>();
            _current = ToastCapsule.Create(_canvas, "ToastA", OnScroll, OnUsed);
            _other = ToastCapsule.Create(_canvas, "ToastB", OnScroll, OnUsed);
            _countdown = ToastCountdown.Create(_canvas, _playback, OnScroll, OnUsed);
            SetPanelOpen(false);

            services.ShowToast = ShowText;
            services.ShowActionToast = ShowAction;
            if (_playback != null)
            {
                _playback.Noticed += OnNoticed;
                _playback.AutoNextChanged += OnAutoNextChanged;
            }

            if (services.Session != null)
            {
                services.Session.GoalReached += OnGoalReached;
                services.Session.RestReminder += OnRestReminder;
            }

            I18n.LanguageChanged += OnLanguageChanged;
            enabled = false;
        }

        private void OnDestroy()
        {
            I18n.LanguageChanged -= OnLanguageChanged;
            if (_playback != null)
            {
                _playback.Noticed -= OnNoticed;
                _playback.AutoNextChanged -= OnAutoNextChanged;
            }

            if (_services != null && _services.Session != null)
            {
                _services.Session.GoalReached -= OnGoalReached;
                _services.Session.RestReminder -= OnRestReminder;
            }
        }

        // Runs only while something is shown.
        private void Update()
        {
            // The headset may have slept since the last frame.
            float deltaTime = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (_isResting)
            {
                enabled = false;
                return;
            }

            bool isCounting = _countdown.Refresh(GetBottom());
            MakeRoom();
            bool isShowing = _current.Tick(deltaTime);
            if (!isShowing && TryTakeWaiting(out ToastMessage next))
            {
                Show(next);
                isShowing = true;
            }

            enabled = isCounting || isShowing;
        }

        private bool TryTakeWaiting(out ToastMessage message)
        {
            return TryTake(ref _waitingGoal, out message) || TryTake(ref _waitingRest, out message) || TryTake(ref _waitingProblem, out message);
        }

        private static bool TryTake(ref ToastMessage place, out ToastMessage message)
        {
            message = place;
            place = null;
            return message != null && (message.IsValid == null || message.IsValid());
        }

        // Nothing covers the open popover of the HUD, and it covers nothing.
        private float GetBottom()
        {
            return _commands != null ? Mathf.Max(Bottom, _commands.PopoverTop + StackGap) : Bottom;
        }

        private void MakeRoom()
        {
            _current.Raise(_countdown.IsShown ? _countdown.Top + StackGap : GetBottom());
        }

        private void Show(ToastMessage message)
        {
            if (_isResting)
            {
                // Everything else only says what has just happened.
                if (message.Kind == ToastKind.Warning || message.Kind == ToastKind.Error)
                {
                    _waitingProblem = message;
                }

                return;
            }

            if (message.Seconds <= 0f)
            {
                message.Seconds = message.Action != null ? ActionSeconds : GetReadingSeconds(message.Title);
            }

            _current.Dismiss();
            (_current, _other) = (_other, _current);
            _countdown.Refresh(GetBottom());
            _current.Show(message, GetBottom());
            MakeRoom();
            enabled = true;
        }

        private static float GetReadingSeconds(string text)
        {
            // About eight Chinese characters or three English words per second, after a moment to notice the capsule.
            float length = I18n.IsChinese ? text.Length : text.Length * 0.4f;
            return Mathf.Clamp(1.4f + length * 0.12f, 2.6f, 6f);
        }

        private void ShowText(string text, ToastKind kind)
        {
            if (this != null && !string.IsNullOrEmpty(text))
            {
                Show(new ToastMessage { Kind = kind, Title = text });
            }
        }

        private void ShowAction(string text, LocText label, Action action)
        {
            if (this != null && !string.IsNullOrEmpty(text))
            {
                Show(new ToastMessage { Kind = ToastKind.Info, Title = text, ActionLabel = label, Action = action });
            }
        }

        private void OnScroll(PointerEventData eventData)
        {
            if (!_isPanelOpen && _commands != null)
            {
                _commands.Scroll(eventData);
            }
        }

        // A message is beside the popover of the HUD.
        private void OnUsed()
        {
            _commands?.ClosePopover?.Invoke();
        }

        private void OnAutoNextChanged()
        {
            // While they rest it may only leave.
            if (!_isResting || !_playback.IsAutoNextPending)
            {
                _countdown.Refresh(GetBottom());
            }

            enabled = true;
        }

        private void OnLanguageChanged()
        {
            _countdown.WriteMovie();
        }

        private void OnNoticed(PlaybackNotice notice)
        {
            switch (notice.Kind)
            {
                case PlaybackNoticeKind.Resumed:
                    ShowResumed(notice.Movie, notice.PositionSec);
                    break;
                case PlaybackNoticeKind.Failed:
                    ShowFailure(notice);
                    break;
                case PlaybackNoticeKind.AudioUnavailable:
                    ShowSilence(notice);
                    break;
                case PlaybackNoticeKind.Finished when notice.Detail != null:
                    Show(new ToastMessage
                    {
                        Kind = ToastKind.Warning,
                        Title = I18n.T("这个文件不完整，画面到 ", "This file is incomplete. It ends at ") + CinemaHudText.GetClock(notice.PositionSec)
                            + I18n.T(" 为止", string.Empty),
                        Seconds = ActionSeconds
                    });
                    break;
            }
        }

        private void ShowResumed(MovieEntry movie, double positionSec)
        {
            _resumed = new ToastMessage
            {
                Kind = ToastKind.Info,
                Icon = UIIcon.Clock,
                Title = I18n.T("从 ", "Resumed at ") + CinemaHudText.GetClock(positionSec) + I18n.T(" 继续", string.Empty),
                ActionLabel = new LocText("从头播放", "Start over"),
                Action = () => _playback.PlayMovie(movie, false),
                IsValid = () => _playback.Current == movie && (_playback.State == PlaybackState.Playing || _playback.State == PlaybackState.Paused)
            };
            Show(_resumed);
        }

        // Usually follows the message about the position in the same frame and must not take its button away.
        private void ShowSilence(PlaybackNotice notice)
        {
            Debug.LogWarning("[ToastView] No sound: " + notice.Detail);
            string text = I18n.T("这个视频的声音无法解码，画面照常播放", "The sound of this video cannot be decoded. The picture plays as usual.");
            if (_resumed != null && _current.Message == _resumed)
            {
                _resumed.Detail = text;
                _resumed.Kind = ToastKind.Warning;
                _resumed.Seconds = ActionSeconds;
                Show(_resumed);
                return;
            }

            Show(new ToastMessage { Kind = ToastKind.Warning, Icon = UIIcon.Mute, Title = text, Seconds = ActionSeconds });
        }

        private void ShowFailure(PlaybackNotice notice)
        {
            MovieEntry movie = notice.Movie;
            Debug.LogWarning("[ToastView] Cannot play: " + notice.Detail);
            var message = new ToastMessage
            {
                Kind = ToastKind.Error,
                ActionLabel = new LocText("重试", "Try again"),
                Action = () => _playback.Play(),
                Seconds = ActionSeconds + 2f,
                IsValid = () => _playback.State == PlaybackState.Error && _playback.Current == movie
            };
            if (movie != null && !File.Exists(movie.FullPath))
            {
                message.Title = I18n.T("找不到这个文件", "The file is gone");
                message.Detail = I18n.T("它可能被移动或删除了，请换一个视频", "It may have been moved or deleted. Pick another video.");
            }
            else if (notice.PositionSec > 1.0)
            {
                message.Title = I18n.T("播放中断了", "Playback stopped");
                message.Detail = I18n.T("可以从 ", "Try again from ") + CinemaHudText.GetClock(notice.PositionSec) + I18n.T(" 重试", string.Empty);
            }
            else
            {
                message.Title = I18n.T("打不开这个视频", "This video cannot be opened");
                message.Detail = I18n.T("头显可能不支持它的格式，请重试或换一个视频", "The headset may not support its format. Try again or pick another.");
            }

            Show(message);
        }

        private void OnGoalReached(int minutes)
        {
            _goal = new ToastMessage
            {
                Kind = ToastKind.Success,
                Title = I18n.T("今天的 " + minutes + " 分钟完成了", "Today's " + minutes + " minutes are done"),
                Seconds = GoalSeconds,
                HasGlow = true
            };
            if (_isResting)
            {
                _waitingGoal = _goal;
                return;
            }

            Show(_goal);
        }

        private void OnRestReminder(int minutes)
        {
            var message = new ToastMessage
            {
                Kind = ToastKind.Info,
                Icon = UIIcon.Eye,
                Title = I18n.T("已经连续看了 " + minutes + " 分钟", minutes + " minutes in a row"),
                Detail = I18n.T("看看远处，让眼睛歇一歇", "Look into the distance and rest your eyes"),
                ActionLabel = new LocText("知道了", "Got it"),
                Action = () => { },
                Seconds = RestSeconds
            };

            // Both can fall on the same moment. The good news comes first.
            if (_isResting || (_goal != null && _current.Message == _goal))
            {
                _waitingRest = message;
                return;
            }

            Show(message);
        }
    }
}
