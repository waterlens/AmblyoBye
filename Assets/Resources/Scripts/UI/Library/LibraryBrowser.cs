using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using AmblyoBye.Media;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Where the list stands after new results.</summary>
    internal enum LibraryLanding
    {
        /// <summary>What the user looks at stays exactly where it is.</summary>
        Keep = 0,
        Top = 1,

        /// <summary>The movie to continue with. The top when the list does not contain it.</summary>
        Focus = 2,

        /// <summary>The page opens again: where it was left, but with a whole row at the upper edge.</summary>
        Return = 3,

        /// <summary>The same, unless the list contains the movie to continue with: then that one.</summary>
        ReturnToFocus = 4
    }

    /// <summary>What the cells can ask for.</summary>
    internal sealed class LibraryActions
    {
        public Action<MovieEntry> Open;
        public Action<MovieEntry> Play;
        public Action<MovieEntry> Delete;
        public Action<MovieEntry> ToggleFavorite;
    }

    /// <summary>
    /// The movies as a grid or as a list. Keeps the place over new results, over the switch between both views and when the
    /// window changes its height, and asks for the covers of visible movies only.
    /// </summary>
    internal sealed class LibraryBrowser
    {
        public const float Left = 284f;
        public const float Width = 767f;

        // Covers of so many rows below the window are made in advance, after the visible ones.
        private const int RowsAhead = 2;

        // The scrollbar lane of the kit. The grid starts a little further left and higher, because its cells have a margin for
        // the veil around the cover.
        private const float LaneWidth = 52f;
        private const int GridColumns = 3;
        private const float GridMargin = 8f;
        private const float GridRise = 5f;
        private const float HintDelay = 0.6f;

        private readonly RectTransform _page;
        private readonly LibraryModel _model;
        private readonly LibraryActions _actions;
        private readonly List<MovieCell> _cells = new List<MovieCell>();
        private readonly RectTransform _hint;
        private readonly RectTransform _hintBubble;
        private readonly CanvasGroup _hintGroup;
        private readonly TextMeshProUGUI _hintLabel;
        private VirtualScrollList _grid;
        private VirtualScrollList _list;
        private RowEdges _gridRows;
        private RowEdges _listRows;
        private LibraryViewMode _view;
        private float _top;
        private float _bottom;
        private string _anchorId;
        private float _anchorDistance;
        private bool _hasMoved;

        public LibraryBrowser(RectTransform page, LibraryModel model, MovieTextCache texts, VideoThumbnailService covers, LibraryViewMode view,
            LibraryActions actions)
        {
            _page = page;
            _model = model;
            _actions = actions;
            _view = view;
            Texts = texts;
            Covers = covers;

            // Above the list, and never in the way of the pointer.
            _hint = UIBuilder.CreateNestedCanvas(page, "FileNameBar", Left, 0f, Width, 40f, 2, false);
            _hintGroup = _hint.gameObject.AddComponent<CanvasGroup>();
            _hintGroup.alpha = 0f;
            _hintBubble = UIBuilder.CreateSurface(_hint, "FileNameBubble", 0f, 0f, 100f, 40f, UITheme.Popover, UITheme.RadiusControl)
                .SetGlow(UITheme.Shade(0.5f), 16f).rectTransform;
            _hintLabel = UIBuilder.CreateLabel(_hint, "FileName", 14f, 0f, Width - 28f, 40f, string.Empty, UITheme.SmallSize, UITheme.TextSecondary);
        }

        public MovieTextCache Texts { get; }

        public VideoThumbnailService Covers { get; }

        private bool IsGrid => _view == LibraryViewMode.Grid;

        private VirtualScrollList Active => IsGrid ? _grid : _list;

        private RowEdges Rows => IsGrid ? _gridRows : _listRows;

        // ------------------------------------------------------------------ for the cells

        public MovieEntry GetMovie(int index)
        {
            return index >= 0 && index < _model.Results.Count ? _model.Results[index] : null;
        }

        public MovieState GetState(MovieEntry movie)
        {
            return _model.GetState(movie);
        }

        public void Open(MovieEntry movie)
        {
            _actions.Open(movie);
        }

        public void Play(MovieEntry movie)
        {
            _actions.Play(movie);
        }

        public void Delete(MovieEntry movie)
        {
            _actions.Delete(movie);
        }

        public void ToggleFavorite(MovieEntry movie)
        {
            _actions.ToggleFavorite(movie);
        }

        /// <summary>Filled and bright, or an outline.</summary>
        public void ShowStar(UIButton star, bool isFavorite)
        {
            UIIcon icon = isFavorite ? UIIcon.Star : UIIcon.StarOutline;
            if (star.Icon.sprite == UIAssets.GetIcon(icon))
            {
                return;
            }

            star.SetIcon(icon);
            star.SetIconColor(isFavorite ? UITheme.GlyphHover : (Color?)null);
            star.SetTooltip(isFavorite ? LibraryText.RemoveFavorite : LibraryText.AddFavorite);
            star.SnapState();
        }

        /// <summary>The raw file name, after the pointer has rested on an item for a moment. Null hides it.</summary>
        public void ShowHint(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                // Long enough to reach the next card without a flicker.
                UIAnimator.Alpha(_hintGroup, 0f, UITheme.HoverSeconds, 0.08f);
                return;
            }

            UIBuilder.SetPlainText(_hintLabel, LibraryText.ShortenMiddle(text, (Width - 30f) / UITheme.SmallSize));
            UIBuilder.Place(_hintBubble, 0f, 0f, Mathf.Min(Mathf.Ceil(UIBuilder.MeasureWidth(_hintLabel)) + 28f, Width), 40f);
            UIAnimator.Alpha(_hintGroup, 1f, UITheme.HoverSeconds, _hintGroup.alpha > 0f ? 0f : HintDelay);
        }

        // ------------------------------------------------------------------ place

        public void SetVisible(bool isVisible)
        {
            if (Active != null)
            {
                Active.gameObject.SetActive(isVisible);
            }

            if (!isVisible)
            {
                UIAnimator.Stop(_hintGroup);
                _hintGroup.alpha = 0f;
            }
        }

        public void SetArea(float top, float bottom)
        {
            if (top == _top && bottom == _bottom)
            {
                return;
            }

            int anchor = FindAnchor();
            _top = top;
            _bottom = bottom;
            UIBuilder.Place(_hint, Left, bottom - 40f, Width, 40f);
            if (_grid != null)
            {
                Place(_grid);
            }

            if (_list != null)
            {
                Place(_list);
            }

            if (Active != null)
            {
                Rows.LeaveRoomBelow();
                Rows.Settle(anchor);
            }
        }

        public void SetView(LibraryViewMode view)
        {
            if (view == _view)
            {
                return;
            }

            int anchor = FindAnchor();
            if (Active != null)
            {
                Active.gameObject.SetActive(false);
            }

            _view = view;
            VirtualScrollList list = Prepare();
            list.SetItemCount(_model.Results.Count, false);
            Rows.LeaveRoomBelow();
            if (anchor >= 0)
            {
                Rows.Show(anchor);
            }

            _hasMoved = true;
        }

        /// <summary>Call before the results change, so that <see cref="ShowResults"/> can keep the place.</summary>
        public void RememberPlace()
        {
            int index = FindAnchor();
            _anchorId = index >= 0 ? GetMovie(index)?.Id : null;
            _anchorDistance = _anchorId != null ? Rows.TopOf(index) - Active.ScrollOffset : 0f;
        }

        public void ShowResults(LibraryLanding landing)
        {
            VirtualScrollList list = Prepare();
            bool toFocus = _model.FocusIndex >= 0 && (landing == LibraryLanding.Focus || landing == LibraryLanding.ReturnToFocus);
            bool keeps = !toFocus && landing != LibraryLanding.Focus && landing != LibraryLanding.Top;
            list.SetItemCount(_model.Results.Count, keeps);
            Rows.LeaveRoomBelow();
            if (toFocus)
            {
                Rows.Show(_model.FocusIndex);
            }
            else if (keeps)
            {
                int index = _model.IndexOf(_anchorId);
                if (index >= 0)
                {
                    list.ScrollToOffset(Rows.TopOf(index) - _anchorDistance);
                }

                if (landing != LibraryLanding.Keep)
                {
                    Rows.Settle(index);
                }
            }

            _hasMoved = true;
        }

        // ------------------------------------------------------------------ content

        /// <summary>Everything that can change about the visible movies, without moving or reloading anything.</summary>
        public void RefreshCells()
        {
            foreach (MovieCell cell in _cells)
            {
                if (IsShown(cell))
                {
                    cell.Refresh();
                }
            }
        }

        public void RefreshMovie(string movieId)
        {
            foreach (MovieCell cell in _cells)
            {
                if (IsShown(cell) && cell.Movie.Id == movieId)
                {
                    cell.Refresh();
                }
            }
        }

        /// <summary>
        /// Every frame while the page is open: shows the covers that are there and orders the missing ones, the card on top
        /// first. Orders for movies that were scrolled away are dropped.
        /// </summary>
        public void UpdateCovers(LibraryHeroCard hero)
        {
            if (Covers == null)
            {
                return;
            }

            if (_hasMoved)
            {
                Covers.ClearRequests();
            }

            if (!hero.RefreshCover())
            {
                Covers.Request(hero.Shown.Movie);
            }

            VirtualScrollList list = Active;
            int last = list != null ? list.LastVisibleIndex : -1;
            for (int i = last < 0 ? 0 : list.FirstVisibleIndex; i <= last; i++)
            {
                if (list.GetBoundRow(i) is MovieCell cell && !cell.RefreshCover())
                {
                    Covers.Request(cell.Movie);
                }
            }

            for (int i = last + 1; _hasMoved && i <= last + RowsAhead * (IsGrid ? GridColumns : 1); i++)
            {
                Covers.Request(GetMovie(i));
            }

            _hasMoved = false;
        }

        // ------------------------------------------------------------------ internals

        private static bool IsShown(MovieCell cell)
        {
            return cell.Movie != null && cell.Index >= 0 && cell.gameObject.activeInHierarchy;
        }

        private bool IsFocusVisible()
        {
            VirtualScrollList list = Active;
            return list != null && _model.FocusIndex >= 0 && _model.FocusIndex >= list.FirstVisibleIndex
                && _model.FocusIndex <= list.LastVisibleIndex;
        }

        // The movie to continue with while it is in sight, otherwise the one in the middle. -1 at the top of the list.
        private int FindAnchor()
        {
            VirtualScrollList list = Active;
            if (list == null || list.FirstVisibleIndex < 0)
            {
                return -1;
            }

            if (IsFocusVisible())
            {
                return _model.FocusIndex;
            }

            return list.ScrollOffset < 1f ? -1 : (list.FirstVisibleIndex + list.LastVisibleIndex) / 2;
        }

        private VirtualScrollList Prepare()
        {
            if (IsGrid && _grid == null)
            {
                _grid = VirtualScrollList.CreateGrid(_page, "MovieGrid", GetGridRect(), GridColumns,
                    new Vector2(MovieGridCell.Width, MovieGridCell.Height), Vector2.zero,
                    cell => Register(cell.gameObject.AddComponent<MovieGridCell>()));
                _grid.VisibleRangeChanged += OnVisibleRangeChanged;
                _gridRows = new RowEdges(_grid, GridColumns, MovieGridCell.Height, 0f);
            }
            else if (!IsGrid && _list == null)
            {
                _list = VirtualScrollList.CreateGrid(_page, "MovieList", GetListRect(), 1, new Vector2(MovieListRow.Width, MovieListRow.Height),
                    Vector2.zero, cell => Register(cell.gameObject.AddComponent<MovieListRow>()));
                _list.VisibleRangeChanged += OnVisibleRangeChanged;
                _listRows = new RowEdges(_list, 1, MovieListRow.Height, 0f);
            }

            VirtualScrollList list = Active;
            if (!list.gameObject.activeSelf)
            {
                list.gameObject.SetActive(true);
            }

            return list;
        }

        private MovieCell Register(MovieCell cell)
        {
            _cells.Add(cell);
            return cell.Build(this);
        }

        private void Place(VirtualScrollList list)
        {
            Rect rect = ReferenceEquals(list, _grid) ? GetGridRect() : GetListRect();
            UIBuilder.Place((RectTransform)list.transform, rect.x, rect.y, rect.width, rect.height);
        }

        private Rect GetGridRect()
        {
            return new Rect(Left - GridMargin, _top - GridRise, MovieGridCell.Width * GridColumns + LaneWidth, _bottom - _top + GridRise);
        }

        private Rect GetListRect()
        {
            return new Rect(Left, _top, Width + GridMargin + LaneWidth, _bottom - _top);
        }

        private void OnVisibleRangeChanged()
        {
            _hasMoved = true;
        }
    }
}
