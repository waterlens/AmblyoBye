using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AmblyoBye.Cinema;
using AmblyoBye.Core;
using AmblyoBye.Gabor;
using AmblyoBye.Media;
using AmblyoBye.Therapy;
using AmblyoBye.UI;
using TMPro;
using Unity.VRTemplate;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;
using UnityEngine.XR.OpenXR;

/// <summary>
/// Puts the app together: retires the old interface of the scene, creates the engine modules and the new interface, and drives
/// everything that runs once per frame.
/// </summary>
/// <remarks>
/// Runs before every other object of the scene. The old interface therefore never wakes up, and the stored treatment is on the
/// filter before anything is drawn. Modules and views are created, called and closed one by one: a fault in one of them is
/// logged and never reaches the others, the movie or the filter.
/// </remarks>
[DefaultExecutionOrder(-1000)]
public class DichopticMovieSceneManager : MonoBehaviour
{
    // Usages instead of names: these match every controller with the XRController layout, e.g. Quest, Pico, Vive, Index, WMR.
    private const string LeftStickClick = "<XRController>{LeftHand}/{Primary2DAxisClick}";
    private const string RightStickClick = "<XRController>{RightHand}/{Primary2DAxisClick}";
    private const string LeftUpperButton = "<XRController>{LeftHand}/{SecondaryButton}";
    private const string RightUpperButton = "<XRController>{RightHand}/{SecondaryButton}";

    private const float LibraryWaitSeconds = 1f;

    // The sensor flickers when the headset is pushed up for a moment.
    private const float PresenceDelaySeconds = 0.8f;
    private const float LongestFrameSeconds = 0.1f;
    private const float OutOfSightDegrees = 60f;

    // Quest keeps the app alive for days. After a break of this length somebody starts to watch, not continues.
    private static readonly TimeSpan NewSessionAfter = TimeSpan.FromMinutes(10.0);

    // As long as the pause after which the rest reminder counts from zero again.
    private static readonly TimeSpan RestedAfter = TimeSpan.FromMinutes(1.0);

    public static DichopticMovieSceneManager Instance;

    [SerializeField]
    public GameObject moviePlayerObject;

    [SerializeField]
    public VideoPlayer videoPlayer;

    [SerializeField]
    public Material dichopticFilterMaterial;

    [SerializeField]
    public TMP_Dropdown movieListDropdown;

    [SerializeField]
    public GameObject eyeBiasSlider;

    [SerializeField]
    public GameObject blobScaleSlider;

    [SerializeField]
    public GameObject blobGrayColorSlider;

    [SerializeField]
    public GameObject blobTimerSlider;

    [SerializeField]
    public GameObject settingsUI;

    [SerializeField]
    public TextMeshProUGUI versionTextBox;

    [SerializeField]
    public ConfirmationDialog confirmationDialog;

    [SerializeField]
    public TextMeshProUGUI totalPlayedTimeTextBox;

    private readonly List<string> _deletingIds = new List<string>();
    private FrameStep[] _frameSteps = Array.Empty<FrameStep>();
    private InputAction _panelButton;
    private InputAction _clearViewButton;
    private Material _filterInstance;
    private Renderer _filterRenderer;
    private VideoPlayerRenderTexture _picture;
    private DichopticMovieSettingsManager _legacySettings;

    private CinemaHudView _hud;
    private ToastView _toasts;
    private ControlCenterUI _controlCenter;
    private ModalDialogView _dialog;

    private bool _canSensePresence = true;
    private float _presenceSeconds;
    private bool _isAway;
    private bool _continuesOnReturn;
    private DateTime _awaySinceUtc;

    private GaborEye? _suggestedEye;
    private bool _isArenaOpen;
    private bool _isArenaTraining;
    private bool _beginsSessionAfterArena;

    private struct FrameStep
    {
        public string Name;
        public Action Run;
        public bool IsReported;
    }

    public AppServices Services { get; } = new AppServices();

    private bool IsArenaOpen => Services.Gabor != null && Services.Gabor.IsOpen;

    // ---------------------------------------------------------------------------------------------- start

    private void Awake()
    {
        Instance = this;
        _panelButton = CreateButton("Control Center", LeftStickClick, RightStickClick, OnPanelButton);
        _clearViewButton = CreateButton("Clear View", LeftUpperButton, RightUpperButton, OnClearViewButton);

        Attempt("Old interface", HideOldInterface);
        Attempt("Filter material", PrepareFilter);
        Attempt("Stored treatment", RestoreTreatment);
        CreateStores();
        CreateModules();
        Attempt("Connections", ConnectModules);

        _frameSteps = new[]
        {
            new FrameStep { Name = "Saving", Run = () => PersistenceHub.Tick(Time.unscaledDeltaTime) },
            new FrameStep { Name = "Gabor arena", Run = UpdateArena },
            new FrameStep { Name = "Movie library", Run = UpdateLibrary },
            new FrameStep { Name = "Covers", Run = UpdateCovers },
            new FrameStep { Name = "Viewing time", Run = UpdateViewingTime },
            new FrameStep { Name = "Headset", Run = UpdatePresence },
        };
    }

    private void OnEnable()
    {
        _panelButton?.Enable();
        _clearViewButton?.Enable();
    }

    private void OnDisable()
    {
        _panelButton?.Disable();
        _clearViewButton?.Disable();
    }

    // One step per frame, so the picture keeps following the head while the interface is built.
    private IEnumerator Start()
    {
        var durations = new StringBuilder();
        foreach ((string name, Action run) in GetStartSteps())
        {
            yield return null;
            double before = Time.realtimeSinceStartupAsDouble;
            Attempt(name, run);
            durations.Append(", ").Append(name).Append(' ')
                .Append(Mathf.RoundToInt((float)(Time.realtimeSinceStartupAsDouble - before) * 1000f)).Append(" ms");
        }

        // The movies of the last session arrive within a few frames. Waiting for them beats opening on an empty page.
        float waited = 0f;
        while (waited < LibraryWaitSeconds && Services.Library != null && !Services.Library.HasLoaded)
        {
            waited += Mathf.Min(Time.unscaledDeltaTime, LongestFrameSeconds);
            yield return null;
        }

        Attempt("Control Center", () => Services.OpenControlCenter(ControlCenterTab.Library));
        TellPanelState();
        Debug.Log("[AmblyoBye] Ready after " + Time.realtimeSinceStartup.ToString("0.0") + " s" + durations);

        yield return BundledMovieInstaller.InstallMissingMovies(path => Services.Library?.NotifyFileAdded(path));
    }

    private (string Name, Action Run)[] GetStartSteps()
    {
        return new (string, Action)[]
        {
            ("Movie library", () => Services.Library?.Initialize()),
            ("Fonts", () => _ = DynamicFontLoader.Primary),
            ("Shapes", () => _ = UIAssets.Atlas),
            ("HUD", CreateHud),
            ("Toasts", CreateToasts),
            ("Picture surface", CreatePictureSurface),
            ("Gabor arena", CreateArena),
            ("Control Center", CreateControlCenter),
            ("Dialog", CreateDialog),
            ("Library page", PrepareLibraryPage),
        };
    }

    // The objects stay in the scene, because the prefabs refer to them. What is needed of the old player: the video player with
    // its sound and texture, the quad, the filter with its collider (the handle for moving the screen) and the root canvas.
    private void HideOldInterface()
    {
        Transform root = moviePlayerObject.transform;
        Transform player = videoPlayer.transform;
        Transform content = player;
        while (content.parent != root)
        {
            content = content.parent;
        }

        foreach (Transform child in root)
        {
            if (child != content)
            {
                child.gameObject.SetActive(false);
            }
        }

        foreach (Transform child in content)
        {
            if (child != player && !child.TryGetComponent(out Renderer _))
            {
                child.gameObject.SetActive(false);
            }
        }

        // The background of the screen, and everything on the player that reacts to the pointer or plays by itself.
        Disable<Image>(moviePlayerObject);
        Disable<Image>(videoPlayer.gameObject);
        Disable<Button>(videoPlayer.gameObject);
        Disable<EventTrigger>(videoPlayer.gameObject);
        Disable<VideoTimeScrubControl>(videoPlayer.gameObject);
    }

    // A copy for this run. Writing to the asset itself would change the project in the Editor.
    private void PrepareFilter()
    {
        foreach (Renderer candidate in moviePlayerObject.GetComponentsInChildren<Renderer>(true))
        {
            if (candidate.sharedMaterial == dichopticFilterMaterial)
            {
                _filterRenderer = candidate;
                break;
            }
        }

        _filterInstance = new Material(dichopticFilterMaterial) { name = dichopticFilterMaterial.name + " (running)" };
        dichopticFilterMaterial = _filterInstance;
        if (_filterRenderer != null)
        {
            _filterRenderer.sharedMaterial = _filterInstance;
        }
    }

    // Goes straight to the filter, so that the treatment does not depend on any other module.
    private void RestoreTreatment()
    {
        TherapyParameters defaults = TherapyParameters.Default;
        _legacySettings = new DichopticMovieSettingsManager(defaults.EyeBias, defaults.BlobScale, defaults.BlobGrey,
            defaults.MaskIntervalSec, luminanceValue: defaults.Luminance);
        _legacySettings.TryRestore();
        FilterShader.SetTreatment(_filterInstance, new TherapyParameters(_legacySettings.GetEyeBiasValue(), _legacySettings.GetBlobScaleValue(),
            _legacySettings.GetBlobGreyColorValue(), _legacySettings.GetLuminanceValue(), _legacySettings.GetBlobTimerValue()));
    }

    private void CreateStores()
    {
        // Until the views exist, and for good if one of them cannot be built. Nothing is ever confirmed without a dialog.
        Services.ShowToast = (message, kind) => { };
        Services.ShowActionToast = (message, label, action) => { };
        Services.Confirm = request => { };
        Services.Prompt = request => { };
        Services.OpenControlCenter = tab => PlayWithoutChoice();
        Services.CloseControlCenter = () => { };

        Attempt("Settings", () => Services.Settings = AppSettingsStore.Shared);
        Attempt("Watch history", () => Services.History = WatchHistoryStore.Shared);
        Attempt("Favorites", () => Services.Favorites = FavoritesStore.Shared);
        Attempt("Prescriptions", () => Services.Profiles = TherapyProfileStore.Shared);
        Attempt("Statistics", () => Services.Usage = DailyUsageTracker.Shared);
        Attempt("Gabor results", () => Services.GaborStore = GaborTrainingStore.Shared);
    }

    private void CreateModules()
    {
        Attempt("Viewing session", () => Services.Session = new TherapySessionMonitor(Services.Usage, Services.Settings));
        Attempt("Movie library", () => Services.Library = new MediaLibraryService(StorageHandler.MoviesRoot,
            Path.Combine(StorageHandler.SettingsRoot, "MovieCatalogCache.json"), Services.History, Services.Favorites));
        Attempt("Covers", () => Services.Covers = new VideoThumbnailService(Path.Combine(StorageHandler.SettingsRoot, "Thumbnails")));

        Attempt("Therapy", () =>
        {
            var therapy = gameObject.AddComponent<DichopticController>();
            therapy.Initialize(dichopticFilterMaterial, _filterRenderer, _legacySettings, Services.Settings);
            Services.Therapy = therapy;
        });

        Attempt("Cinema", () =>
        {
            _picture = videoPlayer.GetComponent<VideoPlayerRenderTexture>();

            // Known before it is set up, because without its anchors there would be no interface at all.
            Services.Cinema = gameObject.AddComponent<CinemaScreenController>();
            Services.Cinema.Initialize(moviePlayerObject.transform, _picture, Services.Settings, _legacySettings);
        });

        Attempt("Playback", () =>
        {
            var playback = gameObject.AddComponent<MoviePlaybackController>();
            playback.Initialize(videoPlayer, Services.Library, Services.History, Services.Settings);
            Services.Playback = playback;
        });

        if (Services.GaborStore != null)
        {
            Attempt("Gabor programme", () => Services.GaborProgram = new GaborProgram(Services.GaborStore, () => GaborDisplay.MaxSafeCpd));
        }
    }

    // Before any view exists, so that a faulty view cannot come between the modules.
    private void ConnectModules()
    {
        if (Services.Library != null)
        {
            Services.Library.Deleting += OnMovieDeleting;
            Services.Library.Changed += RemoveCoversOfDeletedMovies;
            Services.Library.StateChanged += RemoveCoversOfDeletedMovies;
        }

        if (Services.Playback != null)
        {
            Services.Playback.StateChanged += OnPlaybackStateChanged;
            Services.Playback.CurrentChanged += OnCurrentMovieChanged;
        }

        if (_picture != null)
        {
            _picture.MovieTextureChanged += ShowMovieInPreviews;
        }

        if (Services.Therapy != null)
        {
            Services.Therapy.ParametersChanged += SuggestEye;
        }

        SuggestEye();
    }

    private void CreateHud()
    {
        Transform anchor = Services.Cinema.HudAnchor;
        _hud = CreateView(anchor, () => CinemaHudView.Create(anchor, Services));

        // The Control Center opens in a moment; the HUD would only flash up.
        _hud.SetPanelOpen(true);
    }

    private void CreateToasts()
    {
        Transform anchor = Services.Cinema.HudAnchor;
        _toasts = CreateView(anchor, () => ToastView.Create(anchor, Services.Cinema.PanelAnchor, Services));
        _toasts.SetPanelOpen(true);
    }

    private void CreatePictureSurface()
    {
        var picture = (RectTransform)videoPlayer.transform;
        CreateView(picture, () => ScreenPointerSurface.Create(picture, Services, _hud));
    }

    // On an object of its own: what is left of an arena that failed halfway goes with it.
    private void CreateArena()
    {
        var host = new GameObject("Gabor Arena");
        try
        {
            GaborArenaController arena = GaborArenaController.Create(host, Services);
            arena.OpenChanged += OnArenaOpenChanged;
            Services.Gabor = arena;
        }
        catch
        {
            host.SetActive(false);
            Destroy(host);
            throw;
        }
    }

    private void CreateControlCenter()
    {
        Transform anchor = Services.Cinema.PanelAnchor;
        _controlCenter = CreateView(anchor, () => ControlCenterUI.Create(anchor, Services));
        _controlCenter.OpenChanged += OnPanelOpenChanged;
    }

    private void CreateDialog()
    {
        Transform anchor = Services.Cinema.PanelAnchor;
        _dialog = CreateView(anchor, () => ModalDialogView.Create(anchor, Services, _controlCenter));
    }

    private void PrepareLibraryPage()
    {
        if (_controlCenter != null)
        {
            _controlCenter.Prepare(ControlCenterTab.Library);
        }
    }

    // What is left of a view that failed halfway would block clicks and fail again in every frame.
    private static T CreateView<T>(Transform parent, Func<T> create)
    {
        int existing = parent.childCount;
        try
        {
            return create();
        }
        catch
        {
            for (int i = parent.childCount - 1; i >= existing; i--)
            {
                GameObject remains = parent.GetChild(i).gameObject;
                remains.SetActive(false);
                Destroy(remains);
            }

            throw;
        }
    }

    // Stands in for the Control Center if that cannot be built: the movie to continue with, else the first one. The HUD leads
    // to the next ones.
    private void PlayWithoutChoice()
    {
        if (Services.Library == null || Services.Playback == null)
        {
            return;
        }

        if (Services.Library.TryGetContinueWatching(out ContinueWatchingInfo info))
        {
            Services.Playback.PlayMovie(info.Movie);
            return;
        }

        var movies = new List<MovieEntry>();
        Services.Library.Query(default(MovieQuery), movies);
        if (movies.Count > 0)
        {
            Services.Playback.PlayMovie(movies[0]);
        }
    }

    private void OnDestroy()
    {
        _panelButton?.Dispose();
        _clearViewButton?.Dispose();
        if (_picture != null)
        {
            _picture.MovieTextureChanged -= ShowMovieInPreviews;
        }

        if (Services.Therapy != null)
        {
            Services.Therapy.ParametersChanged -= SuggestEye;
        }

        if (Services.Gabor != null)
        {
            Services.Gabor.OpenChanged -= OnArenaOpenChanged;
        }

        Attempt("Movie library", () => Services.Library?.Dispose());
        Attempt("Covers", () => Services.Covers?.Dispose());
        Destroy(_filterInstance);
        if (Instance == this)
        {
            Instance = null;
        }
    }

    // ---------------------------------------------------------------------------------------------- every frame

    private void Update()
    {
        for (int i = 0; i < _frameSteps.Length; i++)
        {
            ref FrameStep step = ref _frameSteps[i];
            try
            {
                step.Run();
            }
            catch (Exception exception)
            {
                // Only the first time: the same fault in every frame would bury everything else in the log.
                if (!step.IsReported)
                {
                    step.IsReported = true;
                    LogFailure(step.Name, exception);
                }
            }
        }
    }

    // The arena says when it opens and closes. It is also asked in every frame: whatever happens in there, nothing out here may
    // stay switched off after it.
    private void UpdateArena()
    {
        _isArenaTraining = false;
        FollowArena();
        if (_isArenaOpen)
        {
            KeepMoviePaused();
            _isArenaTraining = Services.Gabor.IsTraining;
        }
    }

    // New files and covers wait for the next rest: taking them over can cost a frame, and a flash lasts only a few.
    private void UpdateLibrary()
    {
        if (!_isArenaTraining)
        {
            Services.Library?.Update();
        }
    }

    private void UpdateCovers()
    {
        if (Services.Covers != null && _isArenaOpen)
        {
            Services.Covers.IsMoviePlaying = true;
        }
        else if (Services.Covers != null)
        {
            Services.Covers.IsMoviePlaying = Services.Playback != null && Services.Playback.IsPlaying;
            Services.Covers.Update();
        }
    }

    private void UpdateViewingTime()
    {
        bool isTreated = Services.Playback != null && Services.Playback.IsPlaying
            && (Services.Therapy == null || !Services.Therapy.IsClearViewActive);
        if (Services.Therapy != null)
        {
            Services.Therapy.SetViewingActive(isTreated);
        }

        // The day's goal counts both kinds of training. Everything above is about the movie alone.
        Services.Session?.Tick(Time.deltaTime, isTreated || _isArenaTraining);
    }

    // ---------------------------------------------------------------------------------------------- connections

    private void OnPlaybackStateChanged(PlaybackState state)
    {
        ShowMovieInPreviews();
    }

    private void OnCurrentMovieChanged(MovieEntry movie)
    {
        ShowMovieInPreviews();
    }

    private void ShowMovieInPreviews()
    {
        if (Services.Therapy == null || _picture == null)
        {
            return;
        }

        bool hasMovie = Services.Playback != null && Services.Playback.Current != null && Services.Playback.State != PlaybackState.Error;
        Services.Therapy.SetMovieTexture(hasMovie ? _picture.MovieTexture : null);
    }

    private void OnMovieDeleting(MovieEntry movie)
    {
        _deletingIds.Add(movie.Id);
    }

    // A file that could not be deleted is still in the library and keeps its cover.
    private void RemoveCoversOfDeletedMovies()
    {
        if (_deletingIds.Count == 0)
        {
            return;
        }

        List<string> deletedIds = _deletingIds.FindAll(id => !Services.Library.TryGet(id, out _));
        if (Services.Library.IsDeleting)
        {
            _deletingIds.RemoveAll(deletedIds.Contains);
        }
        else
        {
            _deletingIds.Clear();
        }

        if (deletedIds.Count > 0)
        {
            Services.Covers?.Remove(deletedIds);
        }
    }

    private void OnPanelOpenChanged(bool isOpen)
    {
        // Neither an abandoned question nor one that belongs to the movie stays in front of the new situation.
        if (_dialog != null)
        {
            Attempt("Dialog", _dialog.Cancel);
        }

        TellPanelState();
    }

    private void TellPanelState()
    {
        bool isOpen = _controlCenter != null && _controlCenter.IsOpen;
        if (_hud != null)
        {
            // Also rests in the arena, and with it the clicks and the thumbstick over the picture.
            Attempt("HUD", () => _hud.SetPanelOpen(isOpen || IsArenaOpen));
        }

        if (_toasts != null)
        {
            Attempt("Toasts", () => _toasts.SetPanelOpen(isOpen));
        }
    }

    // ---------------------------------------------------------------------------------------------- Gabor arena

    // The eye for a first Gabor training, until the viewer picks one. A balanced treatment says nothing new about it.
    private void SuggestEye()
    {
        float bias = Services.Therapy != null ? Services.Therapy.Parameters.EyeBias : _legacySettings.GetEyeBiasValue();
        GaborEye? eye = GetTrainedEye(bias);
        if (Services.GaborStore != null && eye.HasValue && eye != _suggestedEye)
        {
            _suggestedEye = eye;
            Attempt("Gabor results", () => Services.GaborStore.SuggestEye(eye.Value));
        }
    }

    private GaborEye? GetTrainedEye(float bias)
    {
        const float Balanced = 0.5f;
        if (bias != Balanced)
        {
            return bias < Balanced ? GaborEye.Right : GaborEye.Left;
        }

        switch (Services.Settings?.LastTrainedEye)
        {
            case AmblyopicEye.Left:
                return GaborEye.Left;
            case AmblyopicEye.Right:
                return GaborEye.Right;
            default:
                return null;
        }
    }

    private void OnArenaOpenChanged(bool isOpen)
    {
        Attempt("Gabor arena", FollowArena);
    }

    private void FollowArena()
    {
        bool isOpen = IsArenaOpen;
        if (isOpen == _isArenaOpen)
        {
            return;
        }

        _isArenaOpen = isOpen;
        if (isOpen)
        {
            EnterArena();
        }
        else
        {
            LeaveArena();
        }
    }

    private void EnterArena()
    {
        if (_toasts != null)
        {
            Attempt("Toasts", () => _toasts.SetResting(true));
        }

        Attempt("Playback", KeepMoviePaused);
        if (_controlCenter != null)
        {
            Attempt("Control Center", _controlCenter.Close);
        }

        TellPanelState();
    }

    // The movie stays paused: the viewer decides what comes next.
    private void LeaveArena()
    {
        if (_beginsSessionAfterArena)
        {
            _beginsSessionAfterArena = false;
            BeginSession();
        }
        else
        {
            // The viewer may have turned the arena to another side of the room.
            Attempt("Screen position", BringScreenIntoView);
        }

        if (_controlCenter != null)
        {
            Attempt("Control Center", () => _controlCenter.Open(ControlCenterTab.Gabor));
        }

        TellPanelState();

        // Last, so that they come up in front of the panel.
        if (_toasts != null)
        {
            Attempt("Toasts", () => _toasts.SetResting(false));
        }
    }

    // Also takes back the wish to play a file that is still being opened, and the countdown to the next episode.
    private void KeepMoviePaused()
    {
        MoviePlaybackController playback = Services.Playback;
        if (playback != null && (playback.IsRunning || playback.IsAutoNextPending))
        {
            playback.Pause();
        }
    }

    // ---------------------------------------------------------------------------------------------- controller buttons

    private static InputAction CreateButton(string name, string leftBinding, string rightBinding, Action onPressed)
    {
        var action = new InputAction(name, InputActionType.Button);
        action.AddBinding(leftBinding);
        action.AddBinding(rightBinding);
        action.performed += _ =>
        {
            if (!IsTyping())
            {
                Attempt(name, onPressed);
            }
        };
        return action;
    }

    private static bool IsTyping()
    {
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return selected != null && selected.TryGetComponent(out TMP_InputField field) && field.isFocused;
    }

    // The arena has a meaning of its own for both buttons.
    private void OnPanelButton()
    {
        if (_controlCenter != null && !IsArenaOpen)
        {
            _controlCenter.Toggle();
        }
    }

    private void OnClearViewButton()
    {
        if (IsArenaOpen)
        {
            return;
        }

        if (_dialog != null && _dialog.IsOpen)
        {
            _dialog.Cancel();
        }
        else if (Services.Therapy != null)
        {
            Services.Therapy.ToggleTimedClearView();
        }
    }

    // ---------------------------------------------------------------------------------------------- life cycle

    private void OnApplicationPause(bool isPaused)
    {
        if (isPaused)
        {
            Attempt("Break", OnViewerLeft);
            SaveNow();
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            SaveNow();
        }
    }

    private void OnApplicationQuit()
    {
        SaveNow();
    }

    private void SaveNow()
    {
        Attempt("Watch position", () =>
        {
            if (Services.Playback != null)
            {
                Services.Playback.ReportPositionNow();
            }
        });
        Attempt("Saving", PersistenceHub.FlushAll);
    }

    // The app keeps running for some seconds after the headset was taken off, and nobody should miss them.
    private void UpdatePresence()
    {
        bool isPresent = IsUserPresent();
        if (isPresent != _isAway)
        {
            _presenceSeconds = 0f;
            return;
        }

        _presenceSeconds += Mathf.Min(Time.unscaledDeltaTime, LongestFrameSeconds);
        if (_presenceSeconds < PresenceDelaySeconds)
        {
            return;
        }

        _presenceSeconds = 0f;
        if (isPresent)
        {
            OnViewerReturned();
        }
        else
        {
            OnViewerLeft();
            SaveNow();
        }
    }

    // Headsets without the sensor always report true. Then only a pause of the app counts as a break.
    private bool IsUserPresent()
    {
        if (!_canSensePresence)
        {
            return true;
        }

        try
        {
            return OpenXRUtility.IsUserPresent;
        }
        catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
        {
            _canSensePresence = false;
            return true;
        }
    }

    private void OnViewerLeft()
    {
        if (_isAway)
        {
            return;
        }

        _isAway = true;
        _awaySinceUtc = DateTime.UtcNow;
        if (IsArenaOpen)
        {
            Attempt("Gabor arena", Services.Gabor.Pause);
        }

        MoviePlaybackController playback = Services.Playback;
        if (playback == null)
        {
            return;
        }

        // Asked before the pause, which also takes back the wish to play a movie that is still being opened.
        _continuesOnReturn = playback.IsRunning;

        // In every case: no movie plays for nobody. This also ends the countdown to the next one.
        playback.Pause();
    }

    private void OnViewerReturned()
    {
        _isAway = false;
        bool continues = _continuesOnReturn;
        _continuesOnReturn = false;
        TimeSpan away = DateTime.UtcNow - _awaySinceUtc;
        if (away >= RestedAfter && _toasts != null)
        {
            Attempt("Toasts", _toasts.DropRestReminder);
        }

        if (IsArenaOpen)
        {
            ReturnToArena(away);
        }
        else if (away >= NewSessionAfter)
        {
            BeginSession();
        }
        else if (continues && Services.Playback.State != PlaybackState.Error)
        {
            Services.Playback.Play();
        }
    }

    // The arena waits with its pause bar. What belongs to the movie follows when the viewer leaves it.
    private void ReturnToArena(TimeSpan away)
    {
        if (away < NewSessionAfter)
        {
            return;
        }

        _beginsSessionAfterArena = true;

        // A Gabor session goes on only on the day it was begun.
        if (_awaySinceUtc.ToLocalTime().Date != DateTime.Now.Date)
        {
            Attempt("Gabor arena", Services.Gabor.SaveAndExit);
        }
    }

    // Somebody sits down to watch again, maybe on another day and in another place: the movie waits where it can be seen, the
    // filter is on, and the gentle start runs like after a start of the app.
    private void BeginSession()
    {
        Attempt("Screen position", BringScreenIntoView);
        if (Services.Therapy != null)
        {
            Services.Therapy.StopClearView();
        }

        // Switching the option off and on is the way to run the warm-up again. The stored value stays the same.
        AppSettingsStore settings = Services.Settings;
        if (settings != null && settings.WarmUpMinutes > 0)
        {
            int minutes = settings.WarmUpMinutes;
            settings.WarmUpMinutes = 0;
            settings.WarmUpMinutes = minutes;
        }

        if (_controlCenter != null)
        {
            _controlCenter.Refresh();
        }
    }

    // A screen that can be seen stays where the viewer has put it.
    private void BringScreenIntoView()
    {
        Camera head = Camera.main;
        if (Services.Cinema == null || head == null)
        {
            return;
        }

        Vector3 toScreen = moviePlayerObject.transform.position - head.transform.position;
        if (Vector3.Angle(head.transform.forward, toScreen) > OutOfSightDegrees)
        {
            Services.Cinema.Recenter();
        }
    }

    // ---------------------------------------------------------------------------------------------- handlers of the old interface

    // The prefabs still call these by name. Nothing on the screen leads to them any more.

    public void ResetSettingsButtonHandler()
    {
        Services.Confirm(new ConfirmRequest
        {
            Title = new LocText("恢复默认参数？", "Restore the default values?"),
            Message = I18n.T("五项训练参数会回到默认值。", "All five training parameters return to their default values."),
            ConfirmLabel = new LocText("恢复默认", "Restore"),
            OnConfirm = () => Services.Therapy.ResetToDefaults(),
        });
    }

    public void DeleteSelectedMovieButtonHandler()
    {
        if (!TryGetMovieOfOldList(out MovieEntry movie))
        {
            return;
        }

        Services.Confirm(new ConfirmRequest
        {
            Title = new LocText("删除这个视频？", "Delete this video?"),
            Message = movie.FileName + "\n" + I18n.T("文件会从头显中永久删除。", "The file will be deleted from the headset for good."),
            ConfirmLabel = new LocText("删除", "Delete"),
            IsDanger = true,
            OnConfirm = () => Services.Library.DeleteMovies(new[] { movie.Id }),
        });
    }

    public void ChangeEyeBiasValue()
    {
        if (TryReadOldSlider(eyeBiasSlider, out float value))
        {
            Services.Therapy.SetEyeBias(value);
        }
    }

    public void ChangeBlobScale()
    {
        if (TryReadOldSlider(blobScaleSlider, out float value))
        {
            Services.Therapy.SetBlobScale(value);
        }
    }

    public void ChangeBlobGreyValue()
    {
        if (TryReadOldSlider(blobGrayColorSlider, out float value))
        {
            Services.Therapy.SetBlobGrey(value);
        }
    }

    public void ChangeBlobTimerValue()
    {
        if (TryReadOldSlider(blobTimerSlider, out float value))
        {
            Services.Therapy.SetMaskInterval(value);
        }
    }

    public void ChangeRenderResolution(int presetIndex)
    {
        if (Services.Cinema != null)
        {
            Services.Cinema.SetRenderResolutionPreset(presetIndex);
        }
    }

    public void ChangeShowFrameRate(bool showFrameRate)
    {
        if (Services.Cinema != null)
        {
            Services.Cinema.SetShowVideoInfo(showFrameRate);
        }
    }

    public void LoadMovieButtonHandle()
    {
        if (Services.Playback != null && TryGetMovieOfOldList(out MovieEntry movie))
        {
            Services.Playback.PlayMovie(movie);
            Services.CloseControlCenter();
        }
    }

    private bool TryReadOldSlider(GameObject holder, out float value)
    {
        value = 0f;
        if (Services.Therapy == null || holder == null || !holder.TryGetComponent(out Slider slider))
        {
            return false;
        }

        value = slider.value;
        return true;
    }

    private bool TryGetMovieOfOldList(out MovieEntry movie)
    {
        movie = null;
        string fileName = movieListDropdown != null && movieListDropdown.captionText != null ? movieListDropdown.captionText.text : null;
        if (string.IsNullOrEmpty(fileName) || Services.Library == null)
        {
            return false;
        }

        var movies = new List<MovieEntry>();
        Services.Library.Query(default(MovieQuery), movies);
        movie = movies.Find(entry => entry.FileName == fileName);
        return movie != null;
    }

    // ---------------------------------------------------------------------------------------------- helpers

    private static void Disable<T>(GameObject target) where T : Behaviour
    {
        if (target.TryGetComponent(out T component))
        {
            component.enabled = false;
        }
    }

    private static void Attempt(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            LogFailure(name, exception);
        }
    }

    private static void LogFailure(string name, Exception exception)
    {
        Debug.LogError("[AmblyoBye] " + name + " failed: " + exception);
    }
}
