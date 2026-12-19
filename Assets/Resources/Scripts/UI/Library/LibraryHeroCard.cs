using System;
using AmblyoBye.Core;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>On top of the page: the movie to continue with, where it was left, and one click to go on.</summary>
    internal sealed class LibraryHeroCard
    {
        public const float Top = 16f;
        public const float Height = 132f;

        private const float Left = 20f;
        private const float Width = 1144f;
        private const float CoverWidth = 300f;
        private const float FadeWidth = 190f;
        private const float TextLeft = 276f;
        private const float TextRight = 772f;
        private const float ButtonTop = 38f;
        private const float ButtonRight = Width;
        private const float PlayWidth = 200f;
        private const float NextWidth = 132f;

        private readonly RectTransform _root;
        private readonly RectTransform _content;
        private readonly MovieCover _cover;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _line;
        private readonly UIProgressBar _bar;
        private readonly UIButton _play;
        private readonly UIButton _next;
        private readonly MovieTextCache _texts;
        private HeroState _shown;
        private string _shownLine;

        public LibraryHeroCard(Transform parent, MovieTextCache texts, VideoThumbnailService covers, Action onPlay, Action onNext)
        {
            _texts = texts;

            // While a movie plays the progress moves every second. An own canvas keeps that away from the rest of the page.
            _root = UIBuilder.CreateNestedCanvas(parent, "HeroCanvas", Left, Top, Width, Height);
            _content = UIBuilder.CreateStretched(_root, "HeroContent");
            _cover = new MovieCover(_content, "HeroCover", 0f, 0f, CoverWidth, Height, UITheme.RadiusCardLarge, covers);
            CreateFade();

            _title = UIBuilder.CreateLabel(_content, "HeroTitle", TextLeft, 22f, TextRight - TextLeft, 38f, string.Empty, UITheme.HeadingSize,
                UITheme.TextPrimary, TextAlignmentOptions.Left, true);
            _line = UIBuilder.CreateLabel(_content, "HeroLine", TextLeft, 60f, TextRight - TextLeft, 30f, string.Empty, UITheme.SecondarySize,
                UITheme.TextSecondary);
            _bar = UIBuilder.CreateProgressBar(_content, "HeroProgress", TextLeft, 104f, 440f, 3f, 0f, UITheme.TrackFill);
            _play = UIBuilder.CreateButton(_content, "HeroPlayButton", ButtonRight - PlayWidth, ButtonTop, PlayWidth, 56f, LibraryText.Resume,
                onPlay, UIButtonStyle.Primary, UIIcon.Play);
            _next = UIBuilder.CreateButton(_content, "HeroNextButton", ButtonRight - NextWidth, ButtonTop, NextWidth, 56f, LibraryText.Next,
                onNext, UIButtonStyle.Secondary, UIIcon.NextTrack);
            _root.gameObject.SetActive(false);
        }

        public HeroState Shown => _shown;

        public bool IsVisible => _shown.Kind != HeroKind.None;

        /// <param name="force">Writes the texts again, for example in another language.</param>
        public void Show(in HeroState hero, bool force)
        {
            bool isOther = force || hero.Kind != _shown.Kind || !ReferenceEquals(hero.Movie, _shown.Movie)
                || !ReferenceEquals(hero.Next, _shown.Next);
            bool isOtherMovie = !ReferenceEquals(hero.Movie, _shown.Movie);
            _shown = hero;
            _root.gameObject.SetActive(IsVisible);
            _content.gameObject.SetActive(hero.Movie != null);
            if (hero.Movie == null)
            {
                return;
            }

            MovieTexts texts = _texts.Get(hero.Movie);
            if (isOtherMovie)
            {
                _cover.Show(hero.Movie, texts.CoverSeed);
            }

            if (isOther)
            {
                UIBuilder.SetPlainText(_title, texts.GetHeadline((TextRight - TextLeft) / UITheme.HeadingSize * 0.95f));
                ShowButtons(hero);
            }

            bool hasProgress = hero.DurationSec > 0.0 && hero.Status == WatchStatus.InProgress;
            _bar.gameObject.SetActive(hasProgress);
            _bar.Value = hasProgress ? (float)(hero.PositionSec / hero.DurationSec) : 0f;
            ShowLine(hero, texts);
        }

        /// <summary>Call in every frame while the card is visible. False means that the cover has to be requested.</summary>
        public bool RefreshCover()
        {
            return _shown.Movie == null || _cover.Refresh(true);
        }

        // The picture melts into the panel. Several steps, because a single ramp looks far too bright in its middle when it is
        // blended in linear space.
        private void CreateFade()
        {
            const int steps = 4;
            const float step = FadeWidth / steps;
            for (int i = 0; i < steps; i++)
            {
                Color from = UITheme.WithAlpha(UITheme.CanvasGlass, UITheme.Shade(i / (float)steps).a);
                Color to = UITheme.WithAlpha(UITheme.CanvasGlass, UITheme.Shade((i + 1) / (float)steps).a);
                UIBuilder.CreateSurface(_content, "HeroFade" + i, CoverWidth - FadeWidth + i * step, 0f, i == steps - 1 ? step + 1f : step, Height,
                    from, 0f).SetGradient(from, to, true);
            }
        }

        private void ShowButtons(in HeroState hero)
        {
            _play.SetText(GetPlayText(hero));
            _next.gameObject.SetActive(hero.Next != null);
            float right = hero.Next != null ? ButtonRight - NextWidth - 12f : ButtonRight;
            UIBuilder.Place((RectTransform)_play.transform, right - PlayWidth, ButtonTop, PlayWidth, 56f);
        }

        private void ShowLine(in HeroState hero, MovieTexts texts)
        {
            string state = Describe(hero);
            if (texts.HasEpisodeName)
            {
                string full = LibraryText.JoinDescription(texts.SeriesAndSeason, state);
                state = LibraryText.EstimateEm(full) * UITheme.SecondarySize < TextRight - TextLeft ? full : state;
            }

            if (state != _shownLine)
            {
                _shownLine = state;
                UIBuilder.SetPlainText(_line, state);
            }
        }

        private static LocText GetPlayText(in HeroState hero)
        {
            switch (hero.Kind)
            {
                case HeroKind.Playing:
                    return LibraryText.BackToMovie;
                case HeroKind.Finished:
                    return LibraryText.WatchAgain;
                case HeroKind.UpNext:
                    string episode = hero.Movie.Parsed.EpisodeText;
                    return string.IsNullOrEmpty(episode) || !char.IsDigit(episode[0])
                        ? LibraryText.PlayNext
                        : new LocText("播放第 " + episode + " 集", "Play EP " + episode);
                case HeroKind.Resume when hero.Status == WatchStatus.Unwatched:
                    return LibraryText.Play;
                default:
                    return LibraryText.Resume;
            }
        }

        private static string Describe(in HeroState hero)
        {
            string left = LibraryText.MinutesLeftText(LibraryText.MinutesLeft(hero.DurationSec - hero.PositionSec));
            switch (hero.Kind)
            {
                case HeroKind.Playing:
                    return LibraryText.Join(I18n.T("正在播放", "Playing"), left);
                case HeroKind.Paused:
                    return LibraryText.Join(I18n.T("已暂停，看到 ", "Paused at ") + LibraryText.Clock(hero.PositionSec), left);
                case HeroKind.Finished:
                    return I18n.T("已看完", "Watched");
                case HeroKind.UpNext when hero.Status == WatchStatus.Unwatched:
                    return I18n.T("接着看这一集", "Up next");
                case HeroKind.UpNext when hero.Status == WatchStatus.Completed:
                    return I18n.T("接着看这一集，以前看过", "Up next, watched before");
                case HeroKind.Resume when hero.Status == WatchStatus.Unwatched:
                    return I18n.T("还没开始看", "Not started yet");
                default:
                    return LibraryText.Join(I18n.T("已看 ", "Watched ") + LibraryText.Clock(hero.PositionSec), left);
            }
        }
    }
}
