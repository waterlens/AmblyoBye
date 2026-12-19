using System;
using AmblyoBye.Core;
using Unity.VRTemplate;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

namespace AmblyoBye.Cinema
{
    /// <summary>
    /// Owns where the movie screen, the floating HUD and the Control Center are in space, the picture format and the
    /// brightness of the room. Setters clamp, store the value and raise <see cref="Changed"/> only on a real change.
    /// </summary>
    public sealed class CinemaScreenController : MonoBehaviour
    {
        /// <summary>sRGB: black, dark cinema, soft grey.</summary>
        public static readonly Color[] AmbientColors =
        {
            new Color32(0x00, 0x00, 0x00, 0xFF),
            new Color32(0x0E, 0x11, 0x17, 0xFF),
            new Color32(0x1C, 0x20, 0x29, 0xFF),
        };

        private const float DefaultPictureHeight = 422f;
        private const float InSightDegrees = 45f;
        private const int UiLayer = 5;

        // In rising order: each change includes the ones before it.
        private enum Change
        {
            None = 0,
            Distance = 1,
            Pitch = 2,
            Recenter = 3,
        }

        private readonly CinemaLayout _layout = new CinemaLayout();
        private readonly PlacementSchedule _schedule = new PlacementSchedule();
        private readonly FollowUp _followUp = new FollowUp();
        private readonly HeadTracker _head = new HeadTracker();
        private readonly StowedScreen _stowed = new StowedScreen();

        private Transform _screenRoot;
        private VideoPlayerRenderTexture _picture;
        private AppSettingsStore _settings;
        private DichopticMovieSettingsManager _legacySettings;
        private XRGrabInteractable _grab;
        private XRGeneralGrabTransformer _grabScaling;
        private float _smallestGrabRatio;
        private float _largestGrabRatio;
        private bool _isInitialized;
        private bool _isHeld;
        private Change _requested;
        private Camera _ambientCamera;
        private Color _ambientStart;
        private GlidingFloat _ambientFade;

        public event Action Changed;

        public bool AutoMatchSource => _settings == null || _settings.AutoMatchSource;

        public int RenderResolutionPresetIndex => _legacySettings == null
            ? -1
            : RenderResolutionPresets.FindIndex(_legacySettings.GetRenderTextureWidth(), _legacySettings.GetRenderTextureHeight());

        public bool ShowVideoInfo => _legacySettings != null && _legacySettings.GetShowFrameRate();

        /// <summary>Metres.</summary>
        public float Distance => _settings != null ? _settings.ScreenDistance : CinemaGeometry.ReferenceDistance;

        public float Scale => _settings != null ? _settings.ScreenScale : 1f;

        /// <summary>
        /// Degrees above the horizon. At the start and after recentring, an overhead screen waits in front of a viewer who sits
        /// upright, and goes up as soon as the viewer lies down or looks up there.
        /// </summary>
        public int Pitch => _settings != null ? _settings.ViewingPitch : 0;

        /// <summary>A locked screen neither turns toward the viewer nor can it be grabbed. Deliberate changes still move it.</summary>
        public bool IsLocked => _settings != null && _settings.LockScreenFollow;

        public int AmbientLevel => _settings != null ? _settings.AmbientLevel : 1;

        /// <summary>Top centre of the HUD in metres, +Y up, -Z toward the viewer.</summary>
        public Transform HudAnchor { get; private set; }

        /// <summary>Centre of the Control Center in metres, +Y up, -Z toward the viewer.</summary>
        public Transform PanelAnchor { get; private set; }

        public void Initialize(Transform screenRoot, VideoPlayerRenderTexture picture, AppSettingsStore settings,
            DichopticMovieSettingsManager legacySettings)
        {
            if (screenRoot == null || picture == null || settings == null || legacySettings == null)
            {
                Debug.LogError($"[{nameof(CinemaScreenController)}] Initialize got a null argument; the functions that need it stay off.", this);
            }

            EnsureAnchors();
            ForgetPicture();
            _screenRoot = screenRoot;
            _picture = picture;
            _settings = settings;
            _legacySettings = legacySettings;

            InitializePicture();
            InitializeScreen();
            _isInitialized = true;
        }

        public void SetAutoMatchSource(bool value)
        {
            if (value == AutoMatchSource || _settings == null)
            {
                return;
            }

            _settings.AutoMatchSource = value;
            if (_picture != null)
            {
                _picture.AutoMatchSource = value;
            }

            Changed?.Invoke();
        }

        /// <summary>Index into <see cref="RenderResolutionPresets.All"/>. Anything else is ignored.</summary>
        public void SetRenderResolutionPreset(int index)
        {
            if (index < 0 || index >= RenderResolutionPresets.All.Length || index == RenderResolutionPresetIndex || _legacySettings == null)
            {
                return;
            }

            RenderResolutionPreset preset = RenderResolutionPresets.All[index];
            _legacySettings.SetRenderTextureResolution(preset.Width, preset.Height);
            if (_picture != null)
            {
                _picture.SetResolution(preset.Width, preset.Height);
            }

            Changed?.Invoke();
        }

        public void SetShowVideoInfo(bool value)
        {
            if (value == ShowVideoInfo || _legacySettings == null)
            {
                return;
            }

            _legacySettings.SetShowFrameRate(value);
            Changed?.Invoke();
        }

        public void SetDistance(float metres)
        {
            if (_settings == null)
            {
                return;
            }

            float previous = _settings.ScreenDistance;
            _settings.ScreenDistance = metres;
            Request(Change.Distance, _settings.ScreenDistance != previous, _layout.IsPlacedByHand);
        }

        public void SetPitch(int degrees)
        {
            if (_settings == null)
            {
                return;
            }

            int previous = _settings.ViewingPitch;
            _settings.ViewingPitch = degrees;
            Request(Change.Pitch, _settings.ViewingPitch != previous, _layout.IsPlacedByHand || _layout.Pitch != Pitch);
        }

        public void SetScale(float scale)
        {
            if (_settings == null)
            {
                return;
            }

            float previous = _settings.ScreenScale;
            _settings.ScreenScale = scale;
            if (_layout.Scale != _settings.ScreenScale)
            {
                _layout.SetScale(_settings.ScreenScale);
            }

            if (_settings.ScreenScale != previous)
            {
                Changed?.Invoke();
            }
        }

        public void SetLocked(bool value)
        {
            if (value == IsLocked || _settings == null)
            {
                return;
            }

            _settings.LockScreenFollow = value;
            ApplyLock();
            Changed?.Invoke();
        }

        /// <summary>Index into <see cref="AmbientColors"/>.</summary>
        public void SetAmbientLevel(int level)
        {
            if (_settings == null)
            {
                return;
            }

            int previous = _settings.AmbientLevel;
            _settings.AmbientLevel = level;
            if (_settings.AmbientLevel == previous)
            {
                return;
            }

            if (_ambientCamera != null)
            {
                _ambientStart = _ambientCamera.backgroundColor;
                _ambientFade.Jump(0f);
                _ambientFade.Target = 1f;
            }

            Changed?.Invoke();
        }

        /// <summary>
        /// Brings the screen back to the front of the viewer: in the direction of the last placement, because at the click the
        /// gaze is on the button, or to wherever else the viewer turns. A size made by hand stays.
        /// </summary>
        public void Recenter()
        {
            Request(Change.Recenter, false, true);
        }

        /// <summary>Puts <see cref="PanelAnchor"/> between the viewer and the screen. Call it whenever the Control Center opens.</summary>
        public void PlacePanel()
        {
            if (_screenRoot != null && _head.TryGetPose(out HeadPose head))
            {
                _layout.PlacePanel(head.Position);
                WritePanel();
            }
        }

        /// <summary>
        /// Takes the screen out of sight and out of reach, or brings it back where it was. The movie keeps its place and its
        /// sound; whoever calls this pauses it.
        /// </summary>
        public void SetStowed(bool isStowed)
        {
            if (isStowed)
            {
                _stowed.Stow(_screenRoot);
            }
            else
            {
                _stowed.Restore();
            }
        }

        private void Awake()
        {
            EnsureAnchors();
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
        }

        private void OnDestroy()
        {
            ForgetPicture();
            _head.Forget();
            DestroyAnchor(HudAnchor);
            DestroyAnchor(PanelAnchor);
        }

        private void LateUpdate()
        {
            if (!_isInitialized)
            {
                return;
            }

            float deltaTime = Time.unscaledDeltaTime;
            UpdateAmbient(deltaTime);
            if (_screenRoot == null || !_head.TryGetPose(out HeadPose head))
            {
                return;
            }

            _head.FindHeadset();
            if (_head.TakeOriginMoved())
            {
                _schedule.Restart();
            }

            // While a hand holds the screen, the interaction toolkit alone moves it.
            if (_grab != null && _grab.isSelected)
            {
                _isHeld = true;
                FollowHand(head.Position, deltaTime);
                return;
            }

            if (_isHeld)
            {
                _isHeld = false;
                FinishGrab(head);
            }

            _layout.Watch(head, deltaTime);
            if (!_schedule.IsFinished && _schedule.Update(_head.GetTracking(), head, deltaTime))
            {
                _followUp.Cancel();
                _requested = Change.None;
                BringToFront(head, false);
            }
            else if (_layout.IsPlaced)
            {
                ApplyRequest(head);
                if (_followUp.IsWaiting && _followUp.Update(head, Pitch, _layout.IsFacingElsewhere(head), deltaTime))
                {
                    BringToFront(head, true);
                }
            }

            Write(_layout.Update(head.Position, deltaTime));
        }

        // The interaction toolkit moves a grabbed screen once more right before rendering; without this the HUD would trail it.
        [BeforeRenderOrder(XRInteractionUpdateOrder.k_BeforeRenderOrder + 1)]
        private void OnBeforeRender()
        {
            if (_isHeld && _screenRoot != null && _head.TryGetPose(out HeadPose head))
            {
                FollowHand(head.Position, 0f);
            }
        }

        private void InitializePicture()
        {
            if (_picture == null)
            {
                _layout.SetPictureHeight(DefaultPictureHeight);
                return;
            }

            _picture.AutoMatchSource = AutoMatchSource;
            if (_legacySettings != null)
            {
                _picture.SetResolution(_legacySettings.GetRenderTextureWidth(), _legacySettings.GetRenderTextureHeight());
            }

            _picture.DisplaySizeChanged += OnDisplaySizeChanged;
            OnDisplaySizeChanged();
        }

        private void InitializeScreen()
        {
            if (_screenRoot == null)
            {
                return;
            }

            if (_screenRoot.TryGetComponent(out XRGeneralGrabTransformer grabScaling) && grabScaling != _grabScaling)
            {
                _grabScaling = grabScaling;
                _smallestGrabRatio = grabScaling.minimumScaleRatio;
                _largestGrabRatio = grabScaling.maximumScaleRatio;
            }

            _screenRoot.TryGetComponent(out _grab);
            ApplyLock();

            // The screen itself stays untouched until the head is known. Its scale in particular: the grab transformer takes
            // the scale it finds at its own start as the one its limits refer to.
            _layout.Adopt(_screenRoot.position, _screenRoot.forward, _screenRoot.up, Scale);
            HudAnchor.gameObject.layer = _screenRoot.gameObject.layer;
            PanelAnchor.gameObject.layer = _screenRoot.gameObject.layer;
            WriteHud();
            WritePanel();
            _schedule.Restart();
        }

        private void ForgetPicture()
        {
            if (_picture != null)
            {
                _picture.DisplaySizeChanged -= OnDisplaySizeChanged;
            }
        }

        private void OnDisplaySizeChanged()
        {
            _layout.SetPictureHeight(_picture.DisplayHeight > 0f ? _picture.DisplayHeight : DefaultPictureHeight);
        }

        // Carried out by the next LateUpdate that knows the head and finds the screen out of the viewer's hands. Choosing the value
        // that is already set also counts if the screen is not where this value belongs.
        private void Request(Change change, bool isNewValue, bool isOutOfPlace)
        {
            if ((isNewValue || isOutOfPlace) && change > _requested)
            {
                _requested = change;
            }

            if (isNewValue)
            {
                Changed?.Invoke();
            }
        }

        private void ApplyRequest(in HeadPose head)
        {
            Change change = _requested;
            _requested = Change.None;
            switch (change)
            {
                case Change.Distance:
                    _layout.SetDistance(head.Position, Distance);
                    ApplyGrabLimits();
                    break;
                case Change.Pitch:
                    _layout.SetPitch(head, Distance, Pitch);
                    _followUp.ExpectPosture(head.Position);
                    ApplyGrabLimits();
                    break;
                case Change.Recenter:
                    _schedule.Finish();
                    _followUp.Cancel();
                    BringToFront(head, true);
                    _followUp.ExpectTurn();
                    break;
            }
        }

        // Only somebody who has just chosen it expects the screen overhead. For a viewer who sits upright, for example at the next
        // start, the room would look empty; so the screen waits in front until the viewer looks up.
        private void BringToFront(in HeadPose head, bool isGliding)
        {
            bool isInSight = !CinemaGeometry.IsOverhead(Pitch) || CinemaGeometry.IsLookingThere(head, Pitch, InSightDegrees);
            int pitch = isInSight ? Pitch : 0;
            if (!isInSight)
            {
                _followUp.ExpectLookingUp();
            }

            if (isGliding)
            {
                _layout.Recenter(head, Distance, pitch);
            }
            else
            {
                _layout.Place(head, Distance, pitch);
            }

            ApplyGrabLimits();
        }

        private void ApplyLock()
        {
            _layout.IsLocked = IsLocked;
            if (_grab != null)
            {
                _grab.trackPosition = !IsLocked;
                _grab.trackScale = !IsLocked;
            }
        }

        // The transformer limits the root scale, which also grows with the distance. Left alone, a screen that is large and far
        // away would shrink suddenly at the first attempt to enlarge it.
        private void ApplyGrabLimits()
        {
            if (_grabScaling != null)
            {
                float size = _layout.Distance / CinemaGeometry.ReferenceDistance;
                _grabScaling.minimumScaleRatio = _smallestGrabRatio * size;
                _grabScaling.maximumScaleRatio = _largestGrabRatio * size;
            }
        }

        private void FollowHand(Vector3 viewer, float deltaTime)
        {
            _layout.Hold(viewer, _screenRoot.position, _screenRoot.localScale.y, deltaTime);
            WriteHud();
        }

        private void FinishGrab(in HeadPose head)
        {
            bool isResized = _layout.Release(head.Position);
            if (_layout.IsPlacedByHand)
            {
                _schedule.KeepPlacement();
                _followUp.Cancel();
            }

            if (isResized && _settings != null)
            {
                // The store keeps the nearest size the settings can show; until the next start the screen keeps the real one.
                float previous = _settings.ScreenScale;
                _settings.ScreenScale = _layout.Scale;
                if (_settings.ScreenScale != previous)
                {
                    Changed?.Invoke();
                }
            }
        }

        private void UpdateAmbient(float deltaTime)
        {
            Camera mainCamera = _head.MainCamera;
            if (mainCamera == null)
            {
                return;
            }

            if (mainCamera != _ambientCamera)
            {
                _ambientCamera = mainCamera;
                _ambientFade.Jump(1f);
            }
            else if (_ambientFade.Value < 1f)
            {
                _ambientFade.Step(deltaTime);
            }
            else
            {
                return;
            }

            // Camera.backgroundColor takes sRGB values; URP itself converts them for the linear colour space.
            Color color = AmbientColors[Mathf.Clamp(AmbientLevel, 0, AmbientColors.Length - 1)];
            color.a = mainCamera.backgroundColor.a;
            mainCamera.backgroundColor = Color.Lerp(_ambientStart, color, _ambientFade.Value);
        }

        private void Write(CinemaLayout.Parts parts)
        {
            if ((parts & CinemaLayout.Parts.Screen) != 0)
            {
                if (_layout.IsPlaced)
                {
                    SurfacePose screen = _layout.Screen;
                    _screenRoot.SetPositionAndRotation(screen.Position, Quaternion.LookRotation(screen.Forward, screen.Up));
                    SetScale(_screenRoot, screen.Scale);
                }

                WriteHud();
            }

            if ((parts & CinemaLayout.Parts.Panel) != 0)
            {
                WritePanel();
            }
        }

        private void WriteHud()
        {
            WriteAnchor(HudAnchor, _layout.Hud);
        }

        private void WritePanel()
        {
            WriteAnchor(PanelAnchor, _layout.Panel);
        }

        private static void WriteAnchor(Transform anchor, in SurfacePose pose)
        {
            if (anchor != null)
            {
                anchor.SetPositionAndRotation(pose.Position, Quaternion.LookRotation(pose.Forward, pose.Up));
                SetScale(anchor, pose.Scale);
            }
        }

        private static void SetScale(Transform target, float scale)
        {
            if (target.localScale.y != scale)
            {
                target.localScale = new Vector3(scale, scale, scale);
            }
        }

        // Scene roots on purpose: below the screen the anchors would inherit its scale, and every canvas on them would be a
        // nested one.
        private void EnsureAnchors()
        {
            if (HudAnchor == null)
            {
                HudAnchor = new GameObject("Cinema HUD Anchor") { layer = UiLayer }.transform;
            }

            if (PanelAnchor == null)
            {
                PanelAnchor = new GameObject("Control Center Anchor") { layer = UiLayer }.transform;
            }
        }

        private static void DestroyAnchor(Transform anchor)
        {
            if (anchor != null)
            {
                Destroy(anchor.gameObject);
            }
        }
    }
}
