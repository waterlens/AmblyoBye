using AmblyoBye.Core;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One movie in the grid or in the list. The widgets are built once by the two subclasses; this class fills them. A cell is
    /// used for many movies, so everything it shows is set again on every change.
    /// </summary>
    internal abstract class MovieCell : VirtualRow
    {
        // A click this soon after the cell got another movie was aimed at the one before.
        private const float TrustAfterSeconds = 0.25f;

        private float _changedAt = float.NegativeInfinity;

        public MovieEntry Movie { get; private set; }

        protected LibraryBrowser Browser { get; private set; }

        protected LibraryTile Tile { get; set; }

        protected MovieCover Cover { get; set; }

        protected TextMeshProUGUI Title { get; set; }

        protected TextMeshProUGUI Meta { get; set; }

        protected UIProgressBar Strip { get; set; }

        protected UIButton Star { get; set; }

        protected SelectMark Mark { get; set; }

        public MovieCell Build(LibraryBrowser browser)
        {
            Browser = browser;
            BuildWidgets();
            Tile.Clicked += () =>
            {
                if (IsTrusted())
                {
                    Browser.Open(Movie);
                }
            };
            Tile.HoverChanged += isHovered => Browser.ShowHint(isHovered && Movie != null ? Movie.FileName : null);
            Star.Clicked += () =>
            {
                if (IsTrusted())
                {
                    Browser.ToggleFavorite(Movie);
                }
            };
            return this;
        }

        public sealed override void Bind(int index)
        {
            MovieEntry movie = Browser.GetMovie(index);
            if (movie == null)
            {
                return;
            }

            MovieTexts texts = Browser.Texts.Get(movie);
            if (!ReferenceEquals(movie, Movie))
            {
                Movie = movie;
                _changedAt = Time.unscaledTime;
                Cover.Show(movie, texts.CoverSeed);
            }

            UIBuilder.SetPlainText(Title, texts.Title);
            ShowTexts(texts);
            ShowState(texts);
            Tile.SnapState();
        }

        /// <summary>Shows new numbers and marks of the same movie. Touches only what is different.</summary>
        public void Refresh()
        {
            if (Movie != null)
            {
                ShowState(Browser.Texts.Get(Movie));
            }
        }

        /// <summary>Call in every frame while the cell is visible. False means that the cover has to be requested.</summary>
        public bool RefreshCover()
        {
            return Movie == null || Cover.Refresh(true);
        }

        protected abstract void BuildWidgets();

        /// <summary>Parts that depend on the file only.</summary>
        protected virtual void ShowTexts(MovieTexts texts)
        {
        }

        protected virtual void ShowState(MovieTexts texts, in MovieState state)
        {
        }

        protected bool IsTrusted()
        {
            return Movie != null && Time.unscaledTime - _changedAt > TrustAfterSeconds;
        }

        protected static void SetActive(Component component, bool isActive)
        {
            if (component.gameObject.activeSelf != isActive)
            {
                component.gameObject.SetActive(isActive);
            }
        }

        private void ShowState(MovieTexts texts)
        {
            MovieState state = Browser.GetState(Movie);
            Tile.IsSelected = state.IsSelecting && state.IsSelected;
            SetActive(Star, !state.IsSelecting);
            SetActive(Mark, state.IsSelecting);
            Mark.SetOn(state.IsSelected);
            Browser.ShowStar(Star, state.IsFavorite);
            bool isStarted = state.Status == WatchStatus.InProgress && state.Progress > 0f;
            SetActive(Strip, isStarted);
            Strip.Value = state.Progress;

            // The only blue among the movies: the one to go on with, or the one that plays.
            bool isMain = state.IsFocus || state.IsLoaded;
            Title.color = isMain ? UITheme.Accent : UITheme.TextPrimary;
            Meta.color = isMain ? UITheme.Accent : UITheme.TextSecondary;
            ShowState(texts, state);
        }
    }

    /// <summary>Round check box of the select mode: a faint ring, or a white disc with a check mark.</summary>
    internal sealed class SelectMark : MonoBehaviour
    {
        private const float Size = 30f;

        private UISurface _disc;
        private Image _check;
        private bool _isOn;

        public static SelectMark Create(Transform parent, string name, float centerX, float centerY)
        {
            RectTransform rect = UIBuilder.CreateRect(parent, name, centerX - Size * 0.5f, centerY - Size * 0.5f, Size, Size);
            var mark = rect.gameObject.AddComponent<SelectMark>();
            mark._disc = UIBuilder.CreateSurface(rect, name + "Disc", 0f, 0f, Size, Size, Color.clear, Size * 0.5f);
            mark._check = UIBuilder.CreateIcon(rect, name + "Check", 5f, 5f, Size - 10f, UIIcon.Check, UITheme.CanvasGlass);
            mark.Paint();
            return mark;
        }

        public void SetOn(bool isOn)
        {
            if (_isOn != isOn)
            {
                _isOn = isOn;
                Paint();
            }
        }

        private void Paint()
        {
            _disc.SetFill(_isOn ? UITheme.GlyphHover : UITheme.Shade(0.30f)).SetBorder(_isOn ? UITheme.GlyphHover : UITheme.TrackFill);
            _check.enabled = _isOn;
        }
    }
}
