using System;
using AmblyoBye.Cinema;
using AmblyoBye.Core;
using AmblyoBye.Gabor;
using AmblyoBye.Media;
using AmblyoBye.Therapy;
using UnityEngine;

namespace AmblyoBye.UI
{
    public enum ToastKind
    {
        Info = 0,
        Success = 1,
        Warning = 2,
        Error = 3
    }

    public enum ControlCenterTab
    {
        Library = 0,
        Therapy = 1,
        Gabor = 2,
        Cinema = 3,
        Stats = 4
    }

    public sealed class ConfirmRequest
    {
        public LocText Title;
        public string Message;
        public LocText ConfirmLabel;
        public bool IsDanger;
        public Action OnConfirm;
        public Action OnCancel;
    }

    /// <summary>Asks for one line of text, for example the name of a prescription.</summary>
    public sealed class PromptRequest
    {
        public LocText Title;
        public string InitialText;
        public int MaxLength;
        public Action<string> OnSubmit;
    }

    /// <summary>Plain bag of shared services, filled by DichopticMovieSceneManager.</summary>
    public sealed class AppServices
    {
        public MediaLibraryService Library;
        public MoviePlaybackController Playback;
        public DichopticController Therapy;
        public TherapySessionMonitor Session;
        public AppSettingsStore Settings;
        public WatchHistoryStore History;
        public FavoritesStore Favorites;
        public TherapyProfileStore Profiles;
        public DailyUsageTracker Usage;
        public VideoThumbnailService Covers;
        public CinemaScreenController Cinema;

        /// <summary>Results and choices of the Gabor training. Null after a fault, like everything here.</summary>
        public GaborTrainingStore GaborStore;

        /// <summary>What comes next in the Gabor training.</summary>
        public GaborProgram GaborProgram;

        /// <summary>The arena in which the Gabor blocks run.</summary>
        public GaborArenaController Gabor;

        /// <summary>Provided by the HUD.</summary>
        public Action<string, ToastKind> ShowToast;

        /// <summary>Message, button label, callback. Provided by the HUD.</summary>
        public Action<string, LocText, Action> ShowActionToast;

        /// <summary>Provided by the modal dialog.</summary>
        public Action<ConfirmRequest> Confirm;

        /// <summary>Provided by the modal dialog.</summary>
        public Action<PromptRequest> Prompt;

        /// <summary>null opens the last tab.</summary>
        public Action<ControlCenterTab?> OpenControlCenter;

        public Action CloseControlCenter;
    }

    /// <summary>One page of the Control Center. The root rect is UITheme.TabSize with a top-left origin.</summary>
    public abstract class TabView : MonoBehaviour
    {
        public abstract void Build(RectTransform root, AppServices services);

        public virtual void OnShown()
        {
        }

        public virtual void OnHidden()
        {
        }
    }
}
