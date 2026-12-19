using System;
using AmblyoBye.Core;
using AmblyoBye.Media;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Search, status filter, sorting, grid or list, and the way into the select mode.</summary>
    internal sealed class LibraryToolbar
    {
        public const float Left = 284f;
        public const float Width = 880f;
        public const float Height = 52f;

        private static readonly MovieSort[] Sorts = { MovieSort.NameAsc, MovieSort.Recent, MovieSort.ModifiedDesc, MovieSort.SizeDesc };

        private static readonly LocText[] Views = { new LocText("网格", "Grid"), new LocText("列表", "List") };

        private static readonly LocText[] States = { LibraryText.All, LibraryText.Watching, LibraryText.Unwatched, LibraryText.Watched };

        private readonly RectTransform _root;
        private readonly UITextField _search;
        private readonly UIButton _sort;
        private readonly UIMenu _sortMenu;
        private readonly UISelector _view;
        private readonly UIButton _select;
        private readonly Action<WatchFilter> _onStatus;
        private UISelector _status;
        private MovieSort _shownSort = (MovieSort)(-1);

        /// <param name="page">Root of the page. The sort menu opens there, where nothing clips it.</param>
        public LibraryToolbar(RectTransform page, Action<string> onSearch, Action onSubmit, Action<WatchFilter> onStatus, Action<MovieSort> onSort,
            Action<LibraryViewMode> onView, Action onSelect)
        {
            _onStatus = onStatus;
            _root = UIBuilder.CreateRect(page, "Toolbar", Left, 0f, Width, Height);
            _search = UIBuilder.CreateTextField(_root, "Search", 0f, 0f, 232f, Height, new LocText("片名或首字母", "Title or initials"), onSearch,
                _ => onSubmit(), UIIcon.Search, 80);
            _search.FocusChanged += isFocused =>
            {
                if (!isFocused)
                {
                    onSubmit();
                }
            };

            CreateStatusFilter();
            _sort = UIBuilder.CreateGlyphButton(_root, "SortButton", 652f, 0f, 52f, Height, UIIcon.Sort, 24f, new LocText("排序", "Sort"),
                ToggleSortMenu);
            _view = UIBuilder.CreateSegmented(_root, "ViewMode", 712f, 0f, 108f, Height, null, 0, index => onView((LibraryViewMode)index),
                new[] { UIIcon.Grid, UIIcon.List });
            UIInteractable[] views = _view.GetComponentsInChildren<UIInteractable>(true);
            for (int i = 0; i < views.Length; i++)
            {
                UITooltip.Attach(views[i], Views[i]);
            }

            _select = UIBuilder.CreateGlyphButton(_root, "SelectButton", 828f, 0f, 52f, Height, UIIcon.SelectAll, 24f,
                new LocText("选择多个", "Select several"), onSelect);
            _sortMenu = UIBuilder.CreateMenu(page, "SortMenu", 290f, index => onSort(Sorts[index]));
        }

        public string SearchText => _search.Text;

        public void SetVisible(bool isVisible)
        {
            if (!isVisible)
            {
                CloseInput();
            }

            _root.gameObject.SetActive(isVisible);
        }

        public void SetArea(float top)
        {
            UIBuilder.Place(_root, Left, top, Width, Height);
        }

        /// <summary>The words differ too much in length between the languages, and the kit lays a selector out once.</summary>
        public void CreateStatusFilter()
        {
            int selected = 0;
            if (_status != null)
            {
                selected = _status.SelectedIndex;
                UnityEngine.Object.Destroy(_status.gameObject);
            }

            float[] widths = I18n.IsChinese ? new[] { 92f, 110f, 92f, 110f } : new[] { 56f, 112f, 130f, 106f };
            _status = UIBuilder.CreateSegmented(_root, "StatusFilter", 240f, 0f, 404f, Height, States, selected,
                index => _onStatus((WatchFilter)index), null, widths);
        }

        /// <summary>Takes over what the model says, without raising events.</summary>
        public void Show(LibraryModel model, LibraryViewMode view)
        {
            if (!_search.IsFocused && _search.Text.Trim() != model.Search)
            {
                _search.SetTextWithoutNotify(model.Search);
            }

            _status.SetSelected((int)model.Watch);
            _view.SetSelected((int)view);

            // The recently watched movies always come newest first.
            _sort.Interactable = model.Scope.Place != LibraryPlace.Recent;
            _select.Interactable = model.Results.Count > 0;
            ShowSort(model.Sort);
        }

        public void ClearSearch()
        {
            _search.SetTextWithoutNotify(string.Empty);
        }

        /// <summary>Closes the menu and the keyboard.</summary>
        public void CloseInput()
        {
            _sortMenu.Close();
            if (_search.IsFocused)
            {
                _search.Unfocus();
            }
        }

        private void ShowSort(MovieSort sort)
        {
            if (sort == _shownSort)
            {
                return;
            }

            // Choosing the name again turns the order around, so the line says which way it goes.
            _shownSort = sort;
            LocText name = sort == MovieSort.NameDesc ? new LocText("名称，Z 到 A", "Name, Z to A")
                : sort == MovieSort.NameAsc ? new LocText("名称，A 到 Z", "Name, A to Z")
                : new LocText("名称", "Name");
            _sortMenu.SetItems(new[]
            {
                new UIMenuItem(name),
                new UIMenuItem(new LocText("最近观看", "Recently watched")),
                new UIMenuItem(new LocText("修改时间", "Date modified")),
                new UIMenuItem(new LocText("大小", "File size"))
            });
            _sortMenu.SelectedIndex = sort == MovieSort.NameDesc ? 0 : Array.IndexOf(Sorts, sort);
        }

        private void ToggleSortMenu()
        {
            _sortMenu.Toggle((RectTransform)_sort.transform, UIPopoverSide.Below);
        }
    }
}
