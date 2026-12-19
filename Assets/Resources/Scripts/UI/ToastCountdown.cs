using System;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Announces the next episode and counts down to it. It has no clock: whether it is there, what it says and how much is left
    /// always comes from the playback controller.
    /// </summary>
    internal sealed class ToastCountdown : MonoBehaviour, IPointerDownHandler, IScrollHandler
    {
        private const float Width = 640f;
        private const float Height = 76f;
        private const float ButtonHeight = 50f;
        private const float InSeconds = 0.18f;
        private const float OutSeconds = 0.3f;
        private const float SwitchOffDelay = 0.1f;

        private MoviePlaybackController _playback;
        private Action<PointerEventData> _onScroll;
        private CanvasGroup _group;
        private UIRing _ring;
        private TextMeshProUGUI _number;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _detail;
        private MovieEntry _movie;
        private float _bottom;

        /// <summary>The next episode is announced.</summary>
        public bool IsShown { get; private set; }

        /// <summary>Upper edge in pixels above the lower edge of the canvas.</summary>
        public float Top => _bottom + Height;

        /// <param name="onUsed">One of the buttons was pressed.</param>
        public static ToastCountdown Create(RectTransform canvas, MoviePlaybackController playback, Action<PointerEventData> onScroll, Action onUsed)
        {
            RectTransform rect = UIBuilder.CreateRect(canvas, "AutoNext", 0f, 0f, Width, Height);
            var countdown = rect.gameObject.AddComponent<ToastCountdown>();
            countdown._playback = playback;
            countdown._onScroll = onScroll;
            countdown.Build(rect, onUsed);
            return countdown;
        }

        /// <summary>Follows the controller. Returns true while a movie is announced.</summary>
        /// <param name="bottom">Lower edge in pixels above the lower edge of the canvas. Once it is shown it only moves up.</param>
        public bool Refresh(float bottom)
        {
            bool isPending = _playback != null && _playback.IsAutoNextPending;
            if (isPending != IsShown)
            {
                IsShown = isPending;
                if (isPending)
                {
                    Place(bottom);
                    gameObject.SetActive(true);
                    _group.blocksRaycasts = true;
                    UIAnimator.Alpha(_group, 1f, InSeconds);
                }
                else
                {
                    // A ray must not find a target that is about to disappear.
                    _movie = null;
                    _group.blocksRaycasts = false;
                    UIAnimator.Alpha(_group, 0f, OutSeconds, 0f, SwitchOff);
                }
            }

            if (!isPending)
            {
                return false;
            }

            if (bottom > _bottom)
            {
                Place(bottom);
            }

            if (_movie != _playback.AutoNextMovie)
            {
                _movie = _playback.AutoNextMovie;
                WriteMovie();
            }

            // The ring is the only thing that moves in every frame, on a canvas of its own and while no movie plays.
            float rest = _playback.AutoNextRemainingSec;
            _ring.Value = rest / MoviePlaybackController.AutoNextDelaySeconds;
            UIFormat.SetNumber(_number, Mathf.Ceil(rest));
            return true;
        }

        /// <summary>After another language was chosen.</summary>
        public void WriteMovie()
        {
            if (_movie == null)
            {
                return;
            }

            string episode = CinemaHudText.GetEpisode(_movie);
            UIBuilder.SetPlainText(_title, episode.Length > 0
                ? I18n.T("即将播放 ", "Up next: ") + episode
                : I18n.T("即将播放", "Up next"));
            UIBuilder.SetPlainText(_detail, CinemaHudText.GetTitle(_movie));
        }

        // Keeps a press beside the buttons from reaching anything else.
        public void OnPointerDown(PointerEventData eventData)
        {
        }

        public void OnScroll(PointerEventData eventData)
        {
            _onScroll(eventData);
        }

        private void Place(float bottom)
        {
            _bottom = bottom;
            Vector2 canvas = ((RectTransform)transform.parent).rect.size;
            UIBuilder.Place((RectTransform)transform, (canvas.x - Width) * 0.5f, canvas.y - bottom - Height, Width, Height);
        }

        private void Build(RectTransform rect, Action onUsed)
        {
            _group = rect.gameObject.AddComponent<CanvasGroup>();
            UIBuilder.CreateHalo(rect, "Halo", 0f, 0f, Width, Height, 38f, 30f, 0.60f);
            UISurface glass = UIBuilder.CreateSurface(rect, "Glass", 0f, 0f, Width, Height, UITheme.Popover, 38f);
            glass.SetBorder(UITheme.Hairline);
            glass.raycastTarget = true;

            RectTransform clock = UIBuilder.CreateNestedCanvas(rect, "AutoNextClockCanvas", 14f, 10f, 56f, 56f, 1, false);
            _ring = UIBuilder.CreateRing(clock, "Ring", 6f, 6f, 44f, 3f, 1f);
            _number = UIBuilder.CreateLabel(clock, "Number", 0f, 0f, 56f, 56f, string.Empty, UITheme.SecondarySize, UITheme.TextPrimary,
                TextAlignmentOptions.Center);

            _title = UIBuilder.CreateLabel(rect, "Title", 84f, 12f, 258f, 30f, string.Empty, UITheme.SecondarySize, UITheme.TextPrimary,
                TextAlignmentOptions.Left, true);
            _detail = UIBuilder.CreateLabel(rect, "Detail", 84f, 40f, 258f, 27f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
            UIButton cancel = UIBuilder.CreateButton(rect, "AutoNextCancelButton", 354f, 13f, 104f, ButtonHeight, new LocText("取消", "Cancel"),
                () => _playback.CancelAutoNext());
            cancel.Surface.SetMargin(0f, 3f);
            cancel.Surface.Radius = (ButtonHeight - 6f) * 0.5f;
            cancel.Clicked += onUsed;
            UIButton play = UIBuilder.CreateButton(rect, "AutoNextPlayButton", 466f, 13f, 160f, ButtonHeight, new LocText("立即播放", "Play now"),
                () => _playback.PlayAutoNextNow(), UIButtonStyle.Primary, UIIcon.Play, 20f);
            play.Surface.Radius = ButtonHeight * 0.5f;
            play.Clicked += onUsed;
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            rect.gameObject.SetActive(false);
        }

        private void SwitchOff()
        {
            UIAnimator.Alpha(_group, 0f, 0f, SwitchOffDelay, Deactivate);
        }

        private void Deactivate()
        {
            if (!IsShown)
            {
                gameObject.SetActive(false);
            }
        }
    }
}
