using System;
using System.Collections.Generic;
using AmblyoBye.Core;
using AmblyoBye.Media;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The media library: the movie to continue with, collections and folders, and all movies as a grid or a list. Events only
    /// note what is out of date; it is brought up to date once per frame, so a burst of changes costs one query.
    /// </summary>
    public sealed class LibraryTabView : TabView
    {
        private const float SearchDelay = 0.25f;

        // Titles whose characters are added to the font in advance, and how many per frame.
        private const int WarmTitles = 2000;
        private const int WarmPerFrame = 40;
        private const float Gap = 16f;
        private const float Bottom = 752f;

        [Flags]
        private enum Stale
        {
            None = 0,
            Results = 1 << 0,
            Folders = 1 << 1,
            Counts = 1 << 2,
            Hero = 1 << 3,
            Focus = 1 << 4,
            Cells = 1 << 5,
            Status = 1 << 6,
            Everything = (1 << 7) - 1
        }

        private readonly MovieTextCache _texts = new MovieTextCache();
        private AppServices _services;
        private LibraryModel _model;
        private LibraryHeroCard _hero;
        private LibrarySidebar _sidebar;
        private LibraryToolbar _toolbar;
        private LibrarySelectBar _selectBar;
        private LibraryIndexStrip _letters;
        private LibraryBrowser _browser;
        private LibraryEmptyState _empty;

        private Stale _stale;
        private string _staleMovie;
        private LibraryLanding _landing;
        private bool _isShown;
        private bool _hasLanded;
        private bool _isChinese;
        private bool _hasHero;
        private bool _isLibraryEmpty;
        private float _top = -1f;
        private float _searchAt = -1f;
        private string _reportedId;
        private WatchStatus _reportedStatus;
        private int _countBeforeRefresh = -1;
        private int _warmed;
        private string _loggedError;

        // Only used when there is no settings store.
        private LibraryViewMode _viewWithoutSettings;

        public override void Build(RectTransform root, AppServices services)
        {
            _services = services;
            _model = new LibraryModel(services);
            _isChinese = I18n.IsChinese;
            _hero = new LibraryHeroCard(root, _texts, services.Covers, PlayHero, PlayHeroNext);
            _browser = new LibraryBrowser(root, _model, _texts, services.Covers, GetView(), new LibraryActions
            {
                Open = OnMovieClicked,
                Play = Play,
                Delete = movie => ConfirmDelete(new List<MovieEntry> { movie }),
                ToggleFavorite = ToggleFavorite
            });
            _sidebar = new LibrarySidebar(root, _model, ChooseScope, RefreshLibrary, _browser.ShowHint);
            _letters = new LibraryIndexStrip(root, ChooseLetter);
            _empty = new LibraryEmptyState(root);
            _selectBar = new LibrarySelectBar(root, ToggleSelectAll, () => MarkSelected(true), () => MarkSelected(false),
                () => ConfirmDelete(_model.GetSelected()), () => SetSelecting(false));

            // Last, so that the sort menu lies above everything else.
            _toolbar = new LibraryToolbar(root, _ => _searchAt = Time.unscaledTime + SearchDelay, ApplySearch, ChooseStatus, ChooseSort,
                ChooseView, () => SetSelecting(true));
            _stale = Stale.Everything;
        }

        public override void OnShown()
        {
            if (_isShown || _model == null)
            {
                return;
            }

            _isShown = true;
            Subscribe(true);
            if (_isChinese != I18n.IsChinese)
            {
                OnLanguageChanged();
            }

            // The history went on while the page was hidden. The list follows only if there is another movie to continue with.
            _landing = _model.UpdateFocus() ? LibraryLanding.ReturnToFocus : LibraryLanding.Return;
            _stale = Stale.Everything;
            BringUpToDate();
            _browser.UpdateCovers(_hero);
        }

        public override void OnHidden()
        {
            if (!_isShown)
            {
                return;
            }

            _isShown = false;
            Subscribe(false);
            if (_searchAt >= 0f)
            {
                ApplySearch();
            }

            SetSelecting(false);
            _toolbar.CloseInput();
            _browser.ShowHint(null);
            _services.Covers?.ClearRequests();
        }

        private void OnDestroy()
        {
            if (_isShown)
            {
                _isShown = false;
                Subscribe(false);
            }
        }

        private void LateUpdate()
        {
            if (!_isShown)
            {
                return;
            }

            if (_searchAt >= 0f && Time.unscaledTime >= _searchAt)
            {
                ApplySearch();
            }

            if (_stale != Stale.None || _staleMovie != null)
            {
                BringUpToDate();
            }

            _browser.UpdateCovers(_hero);
            WarmFont();
        }

        // ------------------------------------------------------------------ events

        private void Subscribe(bool isOn)
        {
            MediaLibraryService library = _services.Library;
            WatchHistoryStore history = _services.History;
            FavoritesStore favorites = _services.Favorites;
            MoviePlaybackController playback = _services.Playback;
            I18n.LanguageChanged -= OnLanguageChanged;
            if (library != null)
            {
                library.Changed -= OnCatalogueChanged;
                library.StateChanged -= OnLibraryStateChanged;
            }

            if (history != null)
            {
                history.Changed -= OnHistoryChanged;
            }

            if (favorites != null)
            {
                favorites.Changed -= OnFavoritesChanged;
            }

            if (!ReferenceEquals(playback, null))
            {
                playback.StateChanged -= OnPlaybackStateChanged;
                playback.CurrentChanged -= OnPlayedMovieChanged;
            }

            if (!isOn)
            {
                return;
            }

            I18n.LanguageChanged += OnLanguageChanged;
            if (library != null)
            {
                library.Changed += OnCatalogueChanged;
                library.StateChanged += OnLibraryStateChanged;
            }

            if (history != null)
            {
                history.Changed += OnHistoryChanged;
            }

            if (favorites != null)
            {
                favorites.Changed += OnFavoritesChanged;
            }

            if (playback != null)
            {
                playback.StateChanged += OnPlaybackStateChanged;
                playback.CurrentChanged += OnPlayedMovieChanged;
            }
        }

        private void OnCatalogueChanged()
        {
            _stale = Stale.Everything;
        }

        private void OnLibraryStateChanged()
        {
            _stale |= Stale.Status;
            if (!_hasLanded)
            {
                _stale = Stale.Everything;
            }
        }

        // While a movie plays this comes every second. It must never run a query or move the list.
        private void OnHistoryChanged(string movieId)
        {
            _stale |= Stale.Hero;
            if (movieId == null)
            {
                _reportedId = null;
                _stale |= Stale.Counts | Stale.Focus | (_model.DependsOnHistory ? Stale.Results : Stale.Cells);
                return;
            }

            MarkStale(movieId);
            WatchStatus status = _services.History.GetStatus(movieId);
            if (movieId != _reportedId || status != _reportedStatus)
            {
                _reportedId = movieId;
                _reportedStatus = status;
                _stale |= Stale.Counts | Stale.Focus;
            }
        }

        private void OnFavoritesChanged(string movieId)
        {
            _stale |= Stale.Counts | (_model.Scope.Place == LibraryPlace.Favorites ? Stale.Results : Stale.None);
            if (movieId == null)
            {
                _stale |= Stale.Cells;
            }
            else
            {
                MarkStale(movieId);
            }
        }

        private void OnPlaybackStateChanged(PlaybackState state)
        {
            _stale |= Stale.Hero | Stale.Cells;
        }

        private void OnPlayedMovieChanged(MovieEntry movie)
        {
            _stale |= Stale.Hero | Stale.Cells;
        }

        private void OnLanguageChanged()
        {
            _isChinese = I18n.IsChinese;
            _texts.Clear();
            _toolbar.CreateStatusFilter();
            _selectBar.PlaceButtons();
            _hero.Show(_hero.Shown, true);
            _stale = Stale.Everything;
        }

        private void MarkStale(string movieId)
        {
            if (_staleMovie != null && _staleMovie != movieId)
            {
                _stale |= Stale.Cells;
            }

            _staleMovie = movieId;
        }

        // ------------------------------------------------------------------ bringing the page up to date

        private void BringUpToDate()
        {
            Stale stale = _stale;
            string movieId = _staleMovie;
            LibraryLanding landing = _landing;
            _stale = Stale.None;
            _staleMovie = null;
            _landing = LibraryLanding.Keep;

            if (!_hasLanded && _model.IsLoaded)
            {
                _hasLanded = true;
                _model.ChooseFirstScope();
                landing = LibraryLanding.Focus;
                stale = Stale.Everything;
            }

            if ((stale & Stale.Folders) != 0)
            {
                _texts.Clear();
                _model.ForgetSuccessor();
                if (_model.LeaveVanishedScope())
                {
                    landing = LibraryLanding.Focus;
                }
            }

            if ((stale & Stale.Hero) != 0)
            {
                _hero.Show(_model.GetHero(), (stale & Stale.Folders) != 0);
            }

            UpdateLayout();
            if ((stale & Stale.Folders) != 0)
            {
                _sidebar.UpdateFolders();
                _sidebar.ShowScope(landing == LibraryLanding.Focus);
            }

            if ((stale & Stale.Counts) != 0)
            {
                _sidebar.UpdateCounts();
            }

            if ((stale & Stale.Results) != 0)
            {
                _browser.RememberPlace();
                _model.RunQuery();
                _warmed = 0;
                if (_model.IsSelecting && _model.Results.Count == 0)
                {
                    // Nothing is left to select, and the filter that could bring something back is in the other bar.
                    _model.SetSelecting(false);
                }

                _browser.ShowResults(landing);
                _letters.Show(_model.AvailableInitials, _model.Initial);
                UpdateBars();
                UpdateEmptyState();
            }
            else if ((stale & Stale.Focus) != 0 && _model.UpdateFocus())
            {
                stale |= Stale.Cells;
            }

            if ((stale & (Stale.Cells | Stale.Results)) == Stale.Cells)
            {
                _browser.RefreshCells();
            }
            else if (movieId != null)
            {
                _browser.RefreshMovie(movieId);
            }

            if ((stale & Stale.Status) != 0)
            {
                UpdateStatus();
            }
        }

        /// <summary>Otherwise scrolling would have to wait for every Chinese character that was not shown before.</summary>
        private void WarmFont()
        {
            int end = Mathf.Min(_warmed + WarmPerFrame, Mathf.Min(_model.Results.Count, WarmTitles));
            for (; _warmed < end; _warmed++)
            {
                DynamicFontLoader.Prewarm(_model.Results[_warmed].Id);
            }
        }

        private void UpdateLayout()
        {
            bool isEmpty = _model.IsLoaded && _model.TotalCount == 0;
            bool hasHero = _hero.IsVisible && !isEmpty;
            float top = hasHero ? LibraryHeroCard.Top + LibraryHeroCard.Height + Gap : Gap;
            if (top == _top && isEmpty == _isLibraryEmpty)
            {
                return;
            }

            _top = top;
            _isLibraryEmpty = isEmpty;
            float content = top + LibraryToolbar.Height + 12f;
            _sidebar.SetArea(top, Bottom);
            _toolbar.SetArea(top);
            _selectBar.SetArea(top);
            _letters.SetArea(content, Bottom);
            _browser.SetArea(content, Bottom);
            _sidebar.SetVisible(!isEmpty);
            _letters.SetVisible(!isEmpty);
            UpdateBars();
        }

        private void UpdateBars()
        {
            _toolbar.SetVisible(!_isLibraryEmpty && !_model.IsSelecting);
            _selectBar.SetVisible(!_isLibraryEmpty && _model.IsSelecting);
            _toolbar.Show(_model, GetView());
            _selectBar.Show(_model.SelectedCount, _model.Results.Count);
        }

        private void UpdateStatus()
        {
            MediaLibraryService library = _services.Library;
            bool isScanning = library != null && library.IsScanning;
            bool isDeleting = library != null && library.IsDeleting;
            string error = library?.LastError;
            string text = isDeleting ? I18n.T("正在删除…", "Deleting…")
                : isScanning ? I18n.T("正在扫描…", "Scanning…")
                : error != null ? I18n.T("扫描不完整", "Scan incomplete")
                : string.Empty;
            _sidebar.ShowStatus(text, error != null && !isDeleting && !isScanning, library != null && !isScanning);
            if (error != null && error != _loggedError)
            {
                Debug.LogWarning("[LibraryTabView] Scan: " + error);
            }

            _loggedError = error;
            if (!isScanning && _countBeforeRefresh >= 0)
            {
                ReportRefresh(error != null);
            }

            if (_isLibraryEmpty || !_model.IsLoaded)
            {
                UpdateEmptyState();
            }
        }

        private void ReportRefresh(bool hasProblem)
        {
            int added = _model.TotalCount - _countBeforeRefresh;
            _countBeforeRefresh = -1;
            string total = LibraryText.Videos(_model.TotalCount);
            if (hasProblem)
            {
                Toast(I18n.T("有的文件夹读不了，列表可能不完整", "Some folders could not be read, the list may be incomplete"), ToastKind.Warning);
            }
            else if (added > 0)
            {
                Toast(I18n.IsChinese ? "找到 " + LibraryText.Count(added) + " 个新视频，共 " + total : "Found " + LibraryText.Videos(added) + " more, "
                    + total + " in all", ToastKind.Success);
            }
            else
            {
                Toast(I18n.IsChinese ? "已刷新，共 " + total : "Refreshed, " + total, ToastKind.Info);
            }
        }

        // ------------------------------------------------------------------ empty states

        private void UpdateEmptyState()
        {
            EmptyKind kind = GetEmptyKind();
            _browser.SetVisible(kind == EmptyKind.None);
            if (kind == EmptyKind.None)
            {
                _empty.Hide();
                return;
            }

            Rect area = _isLibraryEmpty
                ? new Rect(0f, Gap, UITheme.TabSize.x, Bottom - Gap)
                : new Rect(LibraryBrowser.Left, _top + LibraryToolbar.Height + 12f, LibraryBrowser.Width + 52f, Bottom - _top - 64f);
            switch (kind)
            {
                case EmptyKind.Loading:
                    _empty.Show(UIIcon.Library, I18n.T("正在读取媒体库", "Reading your library"), null, null, default, null, false, false, area);
                    _empty.FadeInLate();
                    break;
                case EmptyKind.NoVideos:
                    ShowNoVideos(area);
                    break;
                case EmptyKind.NoHits:
                    ShowNoHits(area);
                    break;
                case EmptyKind.NoFavorites:
                    ShowNothing(UIIcon.StarOutline, I18n.T("还没有收藏", "No favorites yet"), LibraryText.AllVideos, ShowEverything, area);
                    break;
                case EmptyKind.NothingWatched:
                    ShowNothing(UIIcon.Clock, I18n.T("还没有看过视频", "Nothing watched yet"), LibraryText.AllVideos, ShowEverything, area);
                    break;
                default:
                    ShowNothing(UIIcon.Film, DescribeFilter(), new LocText("显示全部", "Show all"), () => ChooseStatus(WatchFilter.All), area);
                    break;
            }
        }

        private void ShowNothing(UIIcon icon, string title, LocText step, Action onStep, Rect area)
        {
            _empty.Show(icon, title, null, null, step, onStep, true, false, area);
        }

        private string DescribeFilter()
        {
            switch (_model.Watch)
            {
                case WatchFilter.InProgress:
                    return I18n.T("没有观看中的视频", "No videos in progress");
                case WatchFilter.Unwatched:
                    return I18n.T("没有未看的视频", "No unwatched videos");
                case WatchFilter.Completed:
                    return I18n.T("没有已看完的视频", "No watched videos");
                default:
                    return I18n.T("没有视频", "No videos");
            }
        }

        private EmptyKind GetEmptyKind()
        {
            if (!_model.IsLoaded)
            {
                return EmptyKind.Loading;
            }

            if (_isLibraryEmpty)
            {
                return EmptyKind.NoVideos;
            }

            if (_model.Results.Count > 0)
            {
                return EmptyKind.None;
            }

            if (_model.Search.Length > 0)
            {
                return EmptyKind.NoHits;
            }

            if (_model.Watch != WatchFilter.All)
            {
                return EmptyKind.Filtered;
            }

            return _model.Scope.Place == LibraryPlace.Favorites ? EmptyKind.NoFavorites
                : _model.Scope.Place == LibraryPlace.Recent ? EmptyKind.NothingWatched
                : EmptyKind.Filtered;
        }

        private void ShowNoVideos(Rect area)
        {
            MediaLibraryService library = _services.Library;
            bool isScanning = library != null && library.IsScanning;
            _empty.Show(UIIcon.Folder, I18n.T("还没有视频", "No videos yet"), library?.MoviesRoot, MediaLibraryService.SupportedExtensionsText,
                isScanning ? new LocText("正在扫描…", "Scanning…") : LibraryText.Refresh, RefreshLibrary, library != null && !isScanning, true, area);
        }

        private void ShowNoHits(Rect area)
        {
            string search = LibraryText.ShortenMiddle(_model.Search, 12f);
            string title = I18n.IsChinese ? "没有找到“" + search + "”" : "Nothing found for “" + search + "”";
            int elsewhere = _model.CountHitsEverywhere();
            if (elsewhere > 0)
            {
                string count = LibraryText.Count(elsewhere);
                ShowNothing(UIIcon.Search, title, new LocText("全部视频里有 " + count + " 个", count + " in all videos"), SearchEverywhere, area);
            }
            else
            {
                ShowNothing(UIIcon.Search, title, new LocText("清除搜索", "Clear search"), ClearSearch, area);
            }
        }

        // ------------------------------------------------------------------ choosing what to see

        private LibraryViewMode GetView()
        {
            return _services.Settings != null ? _services.Settings.LibraryView : _viewWithoutSettings;
        }

        private void ChooseScope(LibraryScope scope)
        {
            _searchAt = -1f;
            _toolbar.CloseInput();
            _toolbar.ClearSearch();
            _model.Search = string.Empty;
            _model.Initial = InitialBucket.All;
            _model.Scope = scope;
            _sidebar.ShowScope(false);
            Query(LibraryLanding.Focus);
        }

        private void ChooseStatus(WatchFilter status)
        {
            _model.Watch = status;
            Query(LibraryLanding.Focus);
        }

        private void ChooseLetter(InitialBucket initial)
        {
            _model.Initial = initial;
            Query(initial == InitialBucket.All ? LibraryLanding.Focus : LibraryLanding.Top);
        }

        private void ChooseSort(MovieSort sort)
        {
            if (sort == MovieSort.NameAsc && _model.Sort == MovieSort.NameAsc)
            {
                sort = MovieSort.NameDesc;
            }

            _model.Sort = sort;
            Query(sort == MovieSort.NameAsc || sort == MovieSort.NameDesc ? LibraryLanding.Focus : LibraryLanding.Top);
        }

        private void ChooseView(LibraryViewMode view)
        {
            _viewWithoutSettings = view;
            if (_services.Settings != null)
            {
                _services.Settings.LibraryView = view;
            }

            _browser.SetView(view);
            UpdateEmptyState();
        }

        private void ApplySearch()
        {
            _searchAt = -1f;
            string text = _toolbar.SearchText.Trim();
            if (text != _model.Search)
            {
                _model.Search = text;
                Query(text.Length > 0 ? LibraryLanding.Top : LibraryLanding.Focus);
            }
        }

        private void ClearSearch()
        {
            _toolbar.ClearSearch();
            ApplySearch();
        }

        private void SearchEverywhere()
        {
            _model.Scope = default;
            _model.Watch = WatchFilter.All;
            _model.Initial = InitialBucket.All;
            _sidebar.ShowScope(false);
            Query(LibraryLanding.Top);
        }

        private void ShowEverything()
        {
            _model.Watch = WatchFilter.All;
            ChooseScope(default);
        }

        private void Query(LibraryLanding landing)
        {
            _landing = landing;
            _stale |= Stale.Results;
        }

        // ------------------------------------------------------------------ playing

        private void OnMovieClicked(MovieEntry movie)
        {
            if (!_model.IsSelecting)
            {
                Play(movie);
                return;
            }

            _model.ToggleSelected(movie.Id);
            MarkStale(movie.Id);
            _selectBar.Show(_model.SelectedCount, _model.Results.Count);
        }

        private void Play(MovieEntry movie)
        {
            if (movie == null || _services.Playback == null)
            {
                return;
            }

            _services.Playback.PlayMovie(movie);
            _services.CloseControlCenter?.Invoke();
        }

        private void PlayHero()
        {
            HeroState hero = _hero.Shown;
            if (hero.Kind == HeroKind.Finished && _services.Playback != null)
            {
                _services.Playback.PlayMovie(hero.Movie, false);
                _services.CloseControlCenter?.Invoke();
            }
            else if (hero.Kind == HeroKind.Playing)
            {
                _services.CloseControlCenter?.Invoke();
            }
            else
            {
                // A paused movie is still open, so this continues it without loading it again.
                Play(hero.Movie);
            }
        }

        private void PlayHeroNext()
        {
            Play(_hero.Shown.Next);
        }

        private void RefreshLibrary()
        {
            if (_services.Library != null && !_services.Library.IsScanning)
            {
                _countBeforeRefresh = _model.TotalCount;
                _services.Library.Refresh();
            }
        }

        private void ToggleFavorite(MovieEntry movie)
        {
            FavoritesStore favorites = _services.Favorites;
            if (favorites == null)
            {
                return;
            }

            string movieId = movie.Id;
            if (favorites.Toggle(movieId))
            {
                Toast(I18n.T("已收藏", "Added to favorites"), ToastKind.Success);
            }
            else if (_model.Scope.Place == LibraryPlace.Favorites && _services.ShowActionToast != null)
            {
                // The card disappears from the list at once, so the way back has to be in the message.
                _services.ShowActionToast(I18n.T("已取消收藏", "Removed from favorites"), LibraryText.Undo, () => favorites.Set(movieId, true));
            }
            else
            {
                Toast(I18n.T("已取消收藏", "Removed from favorites"), ToastKind.Info);
            }
        }

        // ------------------------------------------------------------------ several movies at once

        private void SetSelecting(bool isSelecting)
        {
            if (_model.IsSelecting == isSelecting)
            {
                return;
            }

            _model.SetSelecting(isSelecting);
            UpdateBars();
            _stale |= Stale.Cells;
        }

        private void ToggleSelectAll()
        {
            if (_model.SelectedCount == _model.Results.Count)
            {
                _model.ClearSelection();
            }
            else
            {
                _model.SelectAll();
            }

            _selectBar.Show(_model.SelectedCount, _model.Results.Count);
            _stale |= Stale.Cells;
        }

        private void MarkSelected(bool isWatched)
        {
            List<string> ids = GetIds(_model.GetSelected());
            if (ids.Count == 0 || _services.History == null)
            {
                return;
            }

            int records = 0;
            foreach (string id in ids)
            {
                records += _services.History.TryGet(id, out _) ? 1 : 0;
            }

            // Taking marks away cannot be undone, and the button lies right beside the harmless one.
            if (isWatched || records < 2 || _services.Confirm == null)
            {
                Mark(ids, isWatched);
                return;
            }

            string count = LibraryText.Count(records);
            _services.Confirm(new ConfirmRequest
            {
                Title = new LocText("标为未看？", "Mark as unwatched?"),
                Message = I18n.IsChinese
                    ? count + " 个视频的观看进度会清除，无法恢复。"
                    : "The progress of " + count + " videos is cleared for good.",
                ConfirmLabel = new LocText("标为未看", "Mark unwatched"),
                OnConfirm = () => Mark(ids, false)
            });
        }

        private void Mark(List<string> ids, bool isWatched)
        {
            _model.ClearSelection();
            _selectBar.Show(0, _model.Results.Count);
            _stale |= Stale.Cells;
            _services.History.SetWatched(ids, isWatched);
            string count = LibraryText.Count(ids.Count);
            Toast(isWatched
                ? I18n.IsChinese ? "已标为已看，共 " + count + " 个" : "Marked " + count + " as watched"
                : I18n.IsChinese ? "已标为未看，共 " + count + " 个" : "Marked " + count + " as unwatched", ToastKind.Success);
        }

        /// <summary>The list is a snapshot: exactly the movies that the dialog names are deleted, whatever is selected later.</summary>
        private void ConfirmDelete(List<MovieEntry> movies)
        {
            if (movies.Count == 0 || _services.Library == null)
            {
                return;
            }

            if (_services.Confirm == null)
            {
                Debug.LogError("[LibraryTabView] Nothing was deleted, because there is no dialog to confirm it.");
                return;
            }

            List<string> ids = GetIds(movies);
            MovieEntry current = _services.Playback != null ? _services.Playback.Current : null;
            _services.Confirm(LibraryDeletion.CreateRequest(movies, current, _texts, () => _services.Library.DeleteMovies(ids, OnDeleted)));
        }

        private void OnDeleted(DeleteResult result)
        {
            if (result.FirstError != null)
            {
                Debug.LogWarning("[LibraryTabView] Delete: " + result.FirstError);
            }

            Toast(LibraryDeletion.Describe(result), result.FailedCount == 0 ? ToastKind.Success
                : result.DeletedCount > 0 ? ToastKind.Warning : ToastKind.Error);
        }

        private static List<string> GetIds(List<MovieEntry> movies)
        {
            var ids = new List<string>(movies.Count);
            foreach (MovieEntry movie in movies)
            {
                ids.Add(movie.Id);
            }

            return ids;
        }

        private void Toast(string text, ToastKind kind)
        {
            _services.ShowToast?.Invoke(text, kind);
        }
    }
}
