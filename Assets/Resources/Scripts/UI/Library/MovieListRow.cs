using AmblyoBye.Core;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>One line with the file details, and star, play and bin as bare glyphs. 767 x 72, with a hairline below.</summary>
    internal sealed class MovieListRow : MovieCell
    {
        public const float Width = 767f;
        public const float Height = 72f;

        private const float CoverX = 8f;
        private const float TextLeft = 122f;
        private const float TitleLeft = 222f;
        private const float StarLeft = 599f;

        private TextMeshProUGUI _episode;
        private TextMeshProUGUI _watched;
        private UIButton _play;
        private UIButton _delete;
        private float _left;
        private bool _hasWatched;
        private bool _isStarted;

        protected override void BuildWidgets()
        {
            UIBuilder.CreateDivider(transform, name + "Line", TextLeft, Height - 1f, Width - TextLeft - 8f);
            Tile = LibraryTile.Create(transform, name + "Open", 0f, 0f, Width, Height);
            Tile.Surface.SetMargin(0f, 2f);
            Transform tile = Tile.transform;
            Cover = new MovieCover(tile, name + "Cover", CoverX, 8f, 96f, 54f, 8f, Browser.Covers);
            Strip = UIBuilder.CreateProgressBar(tile, name + "Strip", CoverX, 65f, 96f, 2f, 0f, UITheme.TrackFill);
            Strip.Track.SetFill(UITheme.ActiveVeil);

            _episode = UIBuilder.CreateLabel(tile, name + "Badge", TextLeft, 8f, TitleLeft - TextLeft - 8f, 32f, string.Empty, UITheme.BodySize);
            Title = UIBuilder.CreateLabel(tile, name + "Title", TitleLeft, 8f, 100f, 32f, string.Empty, UITheme.BodySize);
            Meta = UIBuilder.CreateLabel(tile, name + "Meta", TitleLeft, 37f, 100f, 26f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
            _watched = UIBuilder.CreateLabel(tile, name + "Watched", StarLeft - 100f, 0f, 94f, Height, LibraryText.Watched, UITheme.SmallSize,
                UITheme.TextSecondary, TextAlignmentOptions.Right);

            Star = UIBuilder.CreateGlyphButton(tile, name + "Star", StarLeft, 10f, 52f, 52f, UIIcon.StarOutline, 22f, LibraryText.AddFavorite, null);
            _play = UIBuilder.CreateGlyphButton(tile, name + "Play", StarLeft + 54f, 10f, 52f, 52f, UIIcon.Play, 22f, LibraryText.Play, () =>
            {
                if (IsTrusted())
                {
                    Browser.Play(Movie);
                }
            });
            _delete = UIBuilder.CreateGlyphButton(tile, name + "Delete", StarLeft + 108f, 10f, 52f, 52f, UIIcon.Trash, 22f, LibraryText.Delete, () =>
            {
                if (IsTrusted())
                {
                    Browser.Delete(Movie);
                }
            });
            Mark = SelectMark.Create(tile, name + "Mark", StarLeft + 134f, Height * 0.5f);
        }

        protected override void ShowTexts(MovieTexts texts)
        {
            // Titles stand in one column; only an episode number of four digits needs more room.
            UIBuilder.SetPlainText(_episode, texts.Badge);
            float episode = LibraryText.EstimateEm(texts.Badge) * UITheme.BodySize;
            _left = texts.Badge.Length == 0 ? TextLeft : Mathf.Max(TitleLeft, Mathf.Ceil(TextLeft + episode + 12f));
            UIBuilder.Place(_episode.rectTransform, TextLeft, 8f, Mathf.Max(_left - TextLeft - 4f, 1f), 32f);
            PlaceTexts();
        }

        protected override void ShowState(MovieTexts texts, in MovieState state)
        {
            SetActive(_play, !state.IsSelecting);
            SetActive(_delete, !state.IsSelecting);
            UIBuilder.SetPlainText(Meta, texts.GetMeta(state, true));
            _episode.color = Title.color;
            bool isStarted = state.Status == WatchStatus.InProgress;
            if (_isStarted != isStarted)
            {
                _isStarted = isStarted;
                _play.SetTooltip(isStarted ? LibraryText.Resume : LibraryText.Play);
            }

            bool hasWatched = state.Status == WatchStatus.Completed;
            if (_hasWatched != hasWatched || _watched.enabled != hasWatched)
            {
                _hasWatched = hasWatched;
                _watched.enabled = hasWatched;
                PlaceTexts();
            }
        }

        private void PlaceTexts()
        {
            float width = StarLeft - 12f - (!_hasWatched ? 0f : I18n.IsChinese ? 66f : 98f) - _left;
            UIBuilder.Place(Title.rectTransform, _left, 8f, width, 32f);
            UIBuilder.Place(Meta.rectTransform, _left, 37f, width, 26f);
        }
    }
}
