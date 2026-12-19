using AmblyoBye.Core;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Cover, title and one grey line. Cell 261 x 220, the cover starts 8 px inside so that the veil has room around it.</summary>
    internal sealed class MovieGridCell : MovieCell
    {
        public const float Width = 261f;
        public const float Height = 220f;

        private const float CoverX = 5f;
        private const float CoverWidth = 245f;
        private const float CoverHeight = 138f;
        private const float BadgeHeight = 26f;

        // Distance of everything on the cover from its edge.
        private const float Inset = 8f;

        private UIBadge _badge;
        private UISurface _scrim;
        private UIBadge _watched;
        private CanvasGroup _starGroup;
        private bool _isFavorite;

        protected override void BuildWidgets()
        {
            Tile = LibraryTile.Create(transform, name + "Open", 3f, 3f, Width - 6f, 209f, UITheme.RadiusCardLarge);
            Transform tile = Tile.transform;
            Cover = new MovieCover(tile, name + "Cover", CoverX, CoverX, CoverWidth, CoverHeight, UITheme.RadiusCard, Browser.Covers);

            // Keeps the progress line readable on bright covers.
            Color dark = UITheme.Shade(0.55f);
            _scrim = UIBuilder.CreateSurface(tile, name + "Scrim", CoverX, CoverX + CoverHeight * 0.5f, CoverWidth, CoverHeight * 0.5f, dark);
            _scrim.SetGradient(UITheme.WithAlpha(dark, 0f), dark);
            Strip = UIBuilder.CreateProgressBar(tile, name + "Strip", CoverX + Inset, CoverX + CoverHeight - 11f, CoverWidth - Inset * 2f, 3f, 0f,
                UITheme.TrackFill);
            Strip.Track.SetFill(UITheme.Veil(Color.white, 0.33f));

            _badge = CreateBadge(name + "Badge", 0f);
            _watched = CreateBadge(name + "Watched", 1f);
            _watched.SetText(LibraryText.Watched);

            RectTransform star = UIBuilder.CreateRect(tile, name + "StarCorner", 198f, 5f, 52f, 52f);
            _starGroup = star.gameObject.AddComponent<CanvasGroup>();
            UIBuilder.CreateSurface(star, name + "StarBack", 10f, 8f, 34f, 34f, UITheme.Shade(0.55f), 17f);
            Star = UIBuilder.CreateGlyphButton(star, name + "Star", 1f, -1f, 52f, 52f, UIIcon.StarOutline, 20f, LibraryText.AddFavorite, null, false);
            Tile.HoverChanged += _ => ShowStarCorner(true);
            Mark = SelectMark.Create(tile, name + "Mark", CoverX + CoverWidth - Inset - 15f, CoverX + Inset + 15f);

            Title = UIBuilder.CreateLabel(tile, name + "Title", 9f, 150f, 237f, 30f, string.Empty, UITheme.SecondarySize);
            Meta = UIBuilder.CreateLabel(tile, name + "Meta", 9f, 177f, 237f, 28f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
        }

        protected override void ShowTexts(MovieTexts texts)
        {
            SetActive(_badge, texts.Badge.Length > 0);
            _badge.SetText(texts.Badge);

            // Ends at the same place in both languages.
            float width = I18n.IsChinese ? 80f : 108f;
            var rect = (RectTransform)_watched.transform;
            if (rect.sizeDelta.x != width)
            {
                UIBuilder.Place(rect, CoverX + CoverWidth - Inset - width, CoverX + CoverHeight - Inset - BadgeHeight, width, BadgeHeight);
                _watched.Refresh();
            }
        }

        protected override void ShowState(MovieTexts texts, in MovieState state)
        {
            SetActive(_scrim, Strip.gameObject.activeSelf);
            SetActive(_watched, state.Status == WatchStatus.Completed && !state.IsLoaded);
            UIBuilder.SetPlainText(Meta, texts.GetMeta(state, false));
            _isFavorite = state.IsFavorite;
            SetActive(_starGroup, !state.IsSelecting);
            ShowStarCorner(false);
        }

        // Nine outlines on nine covers would be noise: the star comes with the pointer, and stays on favourites.
        private void ShowStarCorner(bool isAnimated)
        {
            float alpha = _isFavorite || Tile.IsHovered ? 1f : 0f;
            if (isAnimated)
            {
                UIAnimator.Alpha(_starGroup, alpha, UITheme.HoverSeconds);
            }
            else if (_starGroup.alpha != alpha)
            {
                UIAnimator.Stop(_starGroup);
                _starGroup.alpha = alpha;
            }
        }

        /// <param name="width">0 fits the text.</param>
        private UIBadge CreateBadge(string badgeName, float width)
        {
            UIBadge badge = UIBuilder.CreateBadge(Tile.transform, badgeName, CoverX + Inset, CoverX + Inset, width, BadgeHeight, default,
                UITheme.Shade(0.62f), UITheme.TextPrimary);
            badge.Surface.Radius = 8f;
            return badge;
        }
    }
}
