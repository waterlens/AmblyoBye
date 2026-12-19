using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Collections, then the folders as a tree: a series with all its episodes, and its seasons below it.</summary>
    internal sealed class LibrarySidebar
    {
        public const float RowHeight = 50f;
        public const float Pad = 12f;

        // Where the words of the collections and the seasons begin.
        public const float TextLeft = 42f;

        private const float Left = 20f;
        private const float WideRow = 232f;
        private const float NarrowRow = 204f;
        private const float LaneWidth = 52f;
        private const float DividerTop = 158f;
        private const float FoldersTop = 167f;
        private const float FooterHeight = 58f;

        private readonly RectTransform _root;
        private readonly RectTransform _divider;
        private readonly RectTransform _footerDivider;
        private readonly LibraryTile[] _places = new LibraryTile[3];
        private readonly TextMeshProUGUI[] _placeCounts = new TextMeshProUGUI[3];
        private readonly VirtualScrollList _list;
        private readonly RowEdges _rows;
        private readonly RectTransform _footer;
        private readonly TextMeshProUGUI _status;
        private readonly UIButton _refresh;
        private readonly LibraryModel _model;
        private readonly Action<LibraryScope> _onChosen;
        private readonly List<LibraryFolderItem> _folders = new List<LibraryFolderItem>();
        private float _listHeight;

        public LibrarySidebar(Transform parent, LibraryModel model, Action<LibraryScope> onChosen, Action onRefresh, Action<string> onHover)
        {
            _model = model;
            _onChosen = onChosen;
            _root = UIBuilder.CreateRect(parent, "Sidebar", Left, 0f, WideRow, 100f);
            AddPlace(0, "PlaceRecent", UIIcon.Clock, LibraryText.Recent, LibraryPlace.Recent);
            AddPlace(1, "PlaceFavorites", UIIcon.Star, LibraryText.Favorites, LibraryPlace.Favorites);
            AddPlace(2, "PlaceAll", UIIcon.Library, LibraryText.AllVideos, LibraryPlace.All);
            _divider = UIBuilder.CreateDivider(_root, "SidebarDivider", Pad, DividerTop, WideRow - Pad * 2f).rectTransform;

            _listHeight = RowHeight;
            _list = VirtualScrollList.CreateGrid(_root, "Folders", new Rect(0f, FoldersTop, NarrowRow + LaneWidth, _listHeight), 1,
                new Vector2(NarrowRow, RowHeight), Vector2.zero, cell => cell.gameObject.AddComponent<LibraryFolderRow>().Build(this, onHover));
            _rows = new RowEdges(_list, 1, RowHeight, 0f);

            _footer = UIBuilder.CreateRect(_root, "SidebarFooter", 0f, 0f, WideRow, FooterHeight);
            _footerDivider = UIBuilder.CreateDivider(_footer, "FooterDivider", Pad, 0f, WideRow - Pad * 2f).rectTransform;

            // The glyph stands in one column with those of the collections.
            _refresh = UIBuilder.CreateGlyphButton(_footer, "RefreshButton", Pad + 10f - 25f, 8f, 50f, 50f, UIIcon.Refresh, 22f, LibraryText.Refresh,
                onRefresh);
            _status = UIBuilder.CreateLabel(_footer, "LibraryStatus", TextLeft + 8f, 8f, WideRow - TextLeft - 8f, 50f, string.Empty,
                UITheme.SmallSize, UITheme.TextSecondary);
        }

        /// <summary>Rows are narrower beside a scrollbar.</summary>
        public float RowWidth => _folders.Count * RowHeight <= _listHeight ? WideRow : NarrowRow;

        public LibraryFolderItem GetFolder(int index)
        {
            return index >= 0 && index < _folders.Count ? _folders[index] : null;
        }

        /// <summary>True for a folder with rows of its own below it.</summary>
        public bool HasChildren(int index)
        {
            return index + 1 < _folders.Count && _folders[index + 1].Parent == index;
        }

        public bool IsChosen(LibraryFolderItem folder)
        {
            return _model.Scope.Equals(new LibraryScope(folder.Path));
        }

        public void Choose(LibraryFolderItem folder)
        {
            _onChosen(new LibraryScope(folder.Path));
        }

        public void SetVisible(bool isVisible)
        {
            _root.gameObject.SetActive(isVisible);
        }

        public void SetArea(float top, float bottom)
        {
            float height = bottom - top;
            _listHeight = height - FooterHeight - FoldersTop;
            UIBuilder.Place(_root, Left, top, WideRow, height);
            UIBuilder.Place((RectTransform)_list.transform, 0f, FoldersTop, NarrowRow + LaneWidth, _listHeight);
            UIBuilder.Place(_footer, 0f, height - FooterHeight, WideRow, FooterHeight);
            PlacePlaces();
            _rows.LeaveRoomBelow();
            _list.RefreshVisible();
        }

        /// <summary>Reads the folders again, for a new catalogue or another language.</summary>
        public void UpdateFolders()
        {
            _model.CollectFolders(_folders);
            _model.UpdateWatched(_folders);
            PlacePlaces();
            _list.SetItemCount(_folders.Count, true);
            _rows.LeaveRoomBelow();
        }

        public void UpdateCounts()
        {
            ShowCount(0, _model.RecentCount);
            ShowCount(1, _model.FavoriteCount);
            ShowCount(2, _model.TotalCount);
            if (_model.UpdateWatched(_folders))
            {
                _list.RefreshVisible();
            }
        }

        /// <param name="reveal">Scrolls to the chosen folder.</param>
        public void ShowScope(bool reveal)
        {
            LibraryPlace place = _model.Scope.Place;
            _places[0].IsSelected = place == LibraryPlace.Recent;
            _places[1].IsSelected = place == LibraryPlace.Favorites;
            _places[2].IsSelected = place == LibraryPlace.All;
            _list.RefreshVisible();
            for (int i = 0; reveal && i < _folders.Count; i++)
            {
                if (IsChosen(_folders[i]))
                {
                    // A season should not be seen without its series.
                    _rows.Show(i, _folders[i].Parent);
                }
            }
        }

        /// <param name="text">Empty while there is nothing to tell.</param>
        public void ShowStatus(string text, bool isProblem, bool canRefresh)
        {
            UIBuilder.SetPlainText(_status, text);
            _status.color = isProblem ? UITheme.Warning : UITheme.TextSecondary;
            _refresh.Interactable = canRefresh;
        }

        private void ShowCount(int index, int count)
        {
            UIBuilder.SetPlainText(_placeCounts[index], LibraryText.Count(count));
        }

        private void AddPlace(int index, string name, UIIcon icon, LocText text, LibraryPlace place)
        {
            LibraryTile tile = LibraryTile.Create(_root, name, 0f, index * RowHeight, WideRow, RowHeight);
            tile.Surface.SetMargin(0f, 2f);
            tile.Light(
                UIBuilder.CreateIcon(tile.transform, name + "Icon", Pad, (RowHeight - 20f) * 0.5f, 20f, icon),
                UIBuilder.CreateLabel(tile.transform, name + "Label", TextLeft, 0f, 110f, RowHeight, text, UITheme.SecondarySize));
            _placeCounts[index] = UIBuilder.CreateLabel(tile.transform, name + "Count", 0f, 0f, 80f, RowHeight, string.Empty, UITheme.SmallSize,
                UITheme.TextSecondary, TextAlignmentOptions.Right);
            tile.Clicked += () => _onChosen(new LibraryScope(place));
            _places[index] = tile;
        }

        // As wide as the folders, so that all counts stand in one column.
        private void PlacePlaces()
        {
            float width = RowWidth;
            for (int i = 0; i < _places.Length; i++)
            {
                UIBuilder.Place(_places[i].Rect, 0f, i * RowHeight, width, RowHeight);
                UIBuilder.Place(_placeCounts[i].rectTransform, width - Pad - 80f, 0f, 80f, RowHeight);
            }

            UIBuilder.Place(_divider, Pad, DividerTop, width - Pad * 2f, 1f);
            UIBuilder.Place(_footerDivider, Pad, 0f, width - Pad * 2f, 1f);
        }
    }

    /// <summary>One folder: its name, how many movies it has, and a line once something in it is watched.</summary>
    internal sealed class LibraryFolderRow : VirtualRow
    {
        private const float LevelStep = 18f;
        private const int MaxLevel = 3;

        private LibrarySidebar _sidebar;
        private LibraryTile _tile;
        private TextMeshProUGUI _label;
        private TextMeshProUGUI _count;
        private UIProgressBar _bar;
        private RectTransform _barRect;
        private LibraryFolderItem _folder;

        public LibraryFolderRow Build(LibrarySidebar sidebar, Action<string> onHover)
        {
            const float height = LibrarySidebar.RowHeight;
            _sidebar = sidebar;
            _tile = LibraryTile.Create(transform, name + "Open", 0f, 0f, 100f, height);
            _tile.Surface.SetMargin(0f, 2f);
            _label = UIBuilder.CreateLabel(_tile.transform, name + "Label", 0f, 0f, 100f, height, string.Empty, UITheme.SecondarySize);
            _count = UIBuilder.CreateLabel(_tile.transform, name + "Count", 0f, 0f, 80f, height, string.Empty, UITheme.SmallSize,
                UITheme.TextSecondary, TextAlignmentOptions.Right);
            _bar = UIBuilder.CreateProgressBar(_tile.transform, name + "Bar", 0f, 41f, 100f, 2f, 0f, UITheme.Glyph);
            _bar.Track.SetFill(UITheme.ActiveVeil);
            _barRect = (RectTransform)_bar.transform;
            _tile.Light(_label);
            _tile.Clicked += () => _sidebar.Choose(_folder);
            _tile.HoverChanged += isHovered => onHover(isHovered && _folder != null ? Describe(_folder) : null);
            return this;
        }

        public override void Bind(int index)
        {
            _folder = _sidebar.GetFolder(index);
            if (_folder == null)
            {
                return;
            }

            int level = Mathf.Min(_folder.Level, MaxLevel);
            float left = level == 0 ? LibrarySidebar.Pad : LibrarySidebar.TextLeft + (level - 1) * LevelStep;
            float right = _sidebar.RowWidth - LibrarySidebar.Pad;
            float room = right - left - 10f - LibraryText.EstimateEm(_folder.CountText) * UITheme.SmallSize;
            UIBuilder.Place(_tile.Rect, 0f, 0f, _sidebar.RowWidth, LibrarySidebar.RowHeight);
            UIBuilder.Place(_label.rectTransform, left, 0f, room, LibrarySidebar.RowHeight);
            UIBuilder.Place(_count.rectTransform, right - 80f, 0f, 80f, LibrarySidebar.RowHeight);

            // Folders of one kind often differ at the end only: "Part 1", "Part 2".
            UIBuilder.SetPlainText(_label, LibraryText.ShortenMiddle(_folder.Label, room / UITheme.SecondarySize * 0.97f));
            UIBuilder.SetPlainText(_count, _folder.CountText);
            FontStyles style = _sidebar.HasChildren(index) ? FontStyles.Bold : FontStyles.Normal;
            if (_label.fontStyle != style)
            {
                _label.fontStyle = style;
            }

            bool isStarted = _folder.Watched > 0;
            if (_bar.gameObject.activeSelf != isStarted)
            {
                _bar.gameObject.SetActive(isStarted);
            }

            if (isStarted)
            {
                UIBuilder.Place(_barRect, left, 41f, right - left, 2f);
                _bar.Value = _folder.Watched / (float)_folder.Total;
            }

            _tile.IsSelected = _sidebar.IsChosen(_folder);
            _tile.SnapState();
        }

        /// <summary>The real path, and the figures behind the line.</summary>
        private static string Describe(LibraryFolderItem folder)
        {
            string watched = folder.Watched == 0 ? string.Empty
                : LibraryText.Watched.Value + " " + LibraryText.Count(folder.Watched) + "/" + LibraryText.Count(folder.Total);
            return LibraryText.JoinDescription(folder.Path, watched);
        }
    }
}
