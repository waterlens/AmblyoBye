using System;
using System.Globalization;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Right part of the panel's header: mini player, training time of today, clock and close button. It has its own canvas, because
    /// it changes every second.
    /// </summary>
    internal sealed class ControlCenterUIHeader : MonoBehaviour
    {
        private const float RefreshSeconds = 0.25f;

        // Today's time ends here, however long its words are. The clock and the close button follow.
        private const float TodayRight = 1032f;
        private const int NotShown = -1;

        private static readonly LocText PlayTip = new LocText("播放", "Play");
        private static readonly LocText PauseTip = new LocText("暂停", "Pause");

        private AppServices _services;
        private CinemaHudCommands _commands;
        private RectTransform _player;
        private UIButton _playButton;
        private TextMeshProUGUI _title;
        private UIProgressBar _progress;
        private TextMeshProUGUI _time;
        private UIButton _today;
        private TextMeshProUGUI _clock;

        private bool _isOutdated;
        private float _nextRefresh;
        private int _shownMinutes = NotShown;
        private int _shownGoal = NotShown;
        private int _shownClock = NotShown;

        public static void Create(RectTransform panel, AppServices services)
        {
            RectTransform root = UIBuilder.CreateNestedCanvas(panel, "HeaderCanvas", UITheme.RailWidth, 0f, UITheme.TabSize.x, UITheme.HeaderHeight);
            root.gameObject.AddComponent<ControlCenterUIHeader>().Build(root, services);
        }

        private void Build(RectTransform root, AppServices services)
        {
            _services = services;
            _player = UIBuilder.CreateRect(root, "MiniPlayer", 0f, 0f, 760f, UITheme.HeaderHeight);
            _playButton = UIBuilder.CreateGlyphButton(_player, "MiniPlayerPlayButton", 20f, 8f, 56f, 56f, UIIcon.Play, 26f, PlayTip, OnPlayClicked);
            _title = UIBuilder.CreateLabel(_player, "MiniPlayerTitle", 86f, 11f, 440f, 30f, string.Empty, UITheme.SecondarySize);
            _progress = UIBuilder.CreateProgressBar(_player, "MiniPlayerProgress", 86f, 48.5f, 260f, 3f);
            _time = UIBuilder.CreateLabel(_player, "MiniPlayerTime", 360f, 37f, 200f, 26f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
            _player.gameObject.SetActive(false);

            _today = UIBuilder.CreateButton(root, "TodayButton", TodayRight - 218f, 11f, 218f, 50f, default,
                () => _services.OpenControlCenter(ControlCenterTab.Stats), UIButtonStyle.Ghost, UIIcon.Clock, 20f);
            _today.Label.fontSizeMax = UITheme.SecondarySize;

            _clock = UIBuilder.CreateLabel(root, "Clock", 1026f, 20f, 80f, 32f, string.Empty, UITheme.SecondarySize, UITheme.Glyph,
                TextAlignmentOptions.Right);
            UIBuilder.CreateGlyphButton(root, "ControlCenterCloseButton", 1120f, 8f, 56f, 56f, UIIcon.Close, 22f, new LocText("关闭", "Close"),
                () => _services.CloseControlCenter());

            // The same commands as the HUD, so that both always show the same thing.
            _commands = CinemaHudCommands.Get(services);
            if (_commands != null)
            {
                _commands.Changed += MarkOutdated;
                services.Playback.CurrentChanged += OnMovieChanged;
                services.Playback.StateChanged += OnStateChanged;
            }

            I18n.LanguageChanged += MarkOutdated;
        }

        private void OnEnable()
        {
            // Hours or days may have passed since the panel was open.
            MarkOutdated();
        }

        private void OnDestroy()
        {
            I18n.LanguageChanged -= MarkOutdated;
            if (_commands != null)
            {
                _commands.Changed -= MarkOutdated;
            }

            if (_services != null && _services.Playback != null)
            {
                _services.Playback.CurrentChanged -= OnMovieChanged;
                _services.Playback.StateChanged -= OnStateChanged;
            }
        }

        private void Update()
        {
            if (_isOutdated)
            {
                _isOutdated = false;
                _shownMinutes = NotShown;
                ShowMovie();
            }
            else if (Time.unscaledTime < _nextRefresh)
            {
                return;
            }

            _nextRefresh = Time.unscaledTime + RefreshSeconds;
            ShowPosition();
            ShowToday();
            ShowClock();
        }

        private void OnMovieChanged(MovieEntry movie)
        {
            MarkOutdated();
        }

        private void OnStateChanged(PlaybackState state)
        {
            MarkOutdated();
        }

        private void MarkOutdated()
        {
            _isOutdated = true;
        }

        // Only visible while a movie is loaded.
        private void OnPlayClicked()
        {
            _commands.PressPlay();
        }

        private void ShowMovie()
        {
            MovieEntry movie = _commands != null ? _services.Playback.Current : null;
            _player.gameObject.SetActive(movie != null);
            if (movie == null)
            {
                return;
            }

            bool isRunning = _commands.IsRunning;
            _playButton.SetIcon(isRunning ? UIIcon.Pause : UIIcon.Play);
            _playButton.SetTooltip(isRunning ? PauseTip : PlayTip);
            UIBuilder.SetPlainText(_title, GetCaption(movie));
            if (_services.Playback.State == PlaybackState.Error)
            {
                I18n.Bind(_time, new LocText("播放失败", "Playback failed"));
            }
        }

        private void ShowPosition()
        {
            if (_commands == null || _services.Playback.Current == null)
            {
                return;
            }

            double position = _commands.PositionSec;
            double duration = _commands.DurationSec;
            _progress.Value = duration > 0.0 ? (float)(position / duration) : 0f;
            if (_services.Playback.State != PlaybackState.Error)
            {
                UIFormat.SetClockPair(_time, position, duration);
            }
        }

        private void ShowToday()
        {
            if (_services.Usage == null || _services.Settings == null)
            {
                return;
            }

            int minutes = _services.Usage.GetTodaySeconds() / 60;
            int goal = _services.Settings.DailyGoalMinutes;
            if (minutes == _shownMinutes && goal == _shownGoal)
            {
                return;
            }

            _shownMinutes = minutes;
            _shownGoal = goal;
            _today.SetIcon(minutes >= goal ? UIIcon.CheckCircle : UIIcon.Clock);
            _today.SetText(I18n.T("今日 " + minutes + " / " + goal + " 分钟", "Today " + minutes + " / " + goal + " min"));
            float width = Mathf.Ceil(UIBuilder.MeasureWidth(_today.Label)) + 56f;
            UIBuilder.Place((RectTransform)_today.transform, TodayRight - width, 11f, width, 50f);
        }

        private void ShowClock()
        {
            DateTime now = DateTime.Now;
            int minuteOfDay = now.Hour * 60 + now.Minute;
            if (minuteOfDay != _shownClock)
            {
                _shownClock = minuteOfDay;
                UIBuilder.SetPlainText(_clock, now.ToString("HH:mm", CultureInfo.InvariantCulture));
            }
        }

        // Series, season and episode. A file name that says nothing about an episode is shown by its title.
        private static string GetCaption(MovieEntry movie)
        {
            ParsedTitle parsed = movie.Parsed;
            if (string.IsNullOrEmpty(parsed.EpisodeText))
            {
                return string.IsNullOrEmpty(parsed.DisplayTitle) ? movie.Title : parsed.DisplayTitle;
            }

            string season = parsed.Season > 0 ? I18n.T(" 第 " + parsed.Season + " 季", " Season " + parsed.Season) : string.Empty;
            string episode = char.IsDigit(parsed.EpisodeText[0])
                ? I18n.T(" 第 " + parsed.EpisodeText + " 集", " EP " + parsed.EpisodeText)
                : " " + parsed.EpisodeText;
            return parsed.SeriesTitle + season + episode;
        }
    }
}
