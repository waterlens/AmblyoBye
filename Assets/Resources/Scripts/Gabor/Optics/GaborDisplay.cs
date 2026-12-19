using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace AmblyoBye.Gabor
{
    /// <summary>
    /// The resolution and the clock of the headset: how fine a grating the arena can show and how long a flash of whole frames
    /// lasts. All numbers are read from the XR display while it renders.
    /// </summary>
    public static class GaborDisplay
    {
        // 8 cycles per degree need 24 pixels per degree. The films do with 20, which is cheaper.
        private const float ArenaPixelsPerDegree = 24.5f;
        // The patches have no edges, and with more than one sample per pixel this resolution costs too much.
        private const int ArenaMsaa = 1;

        private const float LargestRenderScale = 2f;
        private const float FallbackPixelsPerDegree = 25f;
        private const float FallbackRefreshRate = 72f;
        private const float PixelsPerCycle = 3f;
        private const float LowestLimit = 4f;
        private const float HighestLimit = 12f;
        private const int ShortestFlashFrames = 3;

        private const float SameResolution = 0.02f;
        private const int SettledAfterPictures = 2;
        private const int GiveUpAfterFrames = 90;
        private const int FramesBetweenLooks = 30;

        private static readonly List<XRDisplaySubsystem> Displays = new List<XRDisplaySubsystem>();

        private static float _wantedPixelsPerDegree = ArenaPixelsPerDegree;
        private static int _wantedMsaa = ArenaMsaa;

        // What the last look at the display found. 0 = there has been none, as in the Editor.
        private static float _pixelsPerDegree;
        private static float _refreshRate;
        private static RenderTextureDescriptor _eyeTexture;
        private static Vector2Int _eyeSize;
        private static int _nextLook;

        // Outside of the arena: pixels per degree at render scale 1, and the samples that the headset makes of those in the asset.
        private static float _pixelsPerDegreeAtScaleOne;
        private static int _usualMsaa = 1;
        // What the arena really got the last time.
        private static float _arenaPixelsPerDegree;

        private static bool _isInArena;
        private static bool _isSwitching;
        private static float _expectedPixelsPerDegree;
        private static int _expectedMsaa;
        private static int _matchingPictures;
        private static int _switchFrame;

        private static UniversalRenderPipelineAsset _pipeline;
        private static float _savedScale;
        private static int _savedMsaa;
        private static float _savedFoveation;

        public static float RefreshRate => _refreshRate > 0f ? _refreshRate : FallbackRefreshRate;

        /// <summary>Of the eye texture as it is now, in the centre of the gaze.</summary>
        public static float PixelsPerDegree => _pixelsPerDegree > 0f ? _pixelsPerDegree : FallbackPixelsPerDegree;

        /// <summary>
        /// The finest grating with three pixels per cycle, in steps of 0.5: at the resolution that the arena has, or had the last
        /// time, or will ask for.
        /// </summary>
        public static float MaxSafeCpd => GetSafeCpd(GetArenaPixelsPerDegree());

        /// <summary>
        /// False while the headset is still changing the eye texture. After a little more than a second it is true in any case,
        /// as long as pictures are made.
        /// </summary>
        internal static bool IsSettled => !_isSwitching;

        public static int GetFrames(float ms)
        {
            return Mathf.Max(ShortestFlashFrames, Mathf.FloorToInt(ms * 0.001f * RefreshRate + 0.5f));
        }

        public static float GetMs(int frames)
        {
            return frames * 1000f / RefreshRate;
        }

        /// <summary>
        /// Raises the resolution of the eye texture. The headset makes new textures for that, which takes a few frames: call it
        /// while the view is covered and wait for <see cref="IsSettled"/>. Calling it again changes nothing.
        /// </summary>
        public static void EnterArena()
        {
            if (_isInArena)
            {
                return;
            }

            _isInArena = true;

            // In the Editor this is the asset of the project: whatever is written into it can end up on the disk.
            if (!Application.isEditor)
            {
                Switch();
            }
        }

        /// <summary>Puts back what <see cref="EnterArena"/> has found. May be called twice.</summary>
        public static void LeaveArena()
        {
            if (!_isInArena)
            {
                return;
            }

            _isInArena = false;
            if (_pipeline == null)
            {
                return;
            }

            _pipeline.renderScale = _savedScale;
            _pipeline.msaaSampleCount = _savedMsaa;
            _pipeline = null;
            if (_savedFoveation > 0f && TryGetDisplay(out XRDisplaySubsystem display))
            {
                display.foveatedRenderingLevel = _savedFoveation;
            }

            WaitFor(_pixelsPerDegreeAtScaleOne * _savedScale, _usualMsaa);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        // The pipeline writes scale and samples of its asset to the XR display in every frame (UniversalRenderPipeline.Render and
        // InitializeStackedCameraData), so they have to be changed there and nowhere else.
        private static void Switch()
        {
            _pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (_pipeline == null)
            {
                Debug.LogWarning($"[{nameof(GaborDisplay)}] No universal render pipeline; the resolution stays as it is.");
                return;
            }

            _savedScale = _pipeline.renderScale;
            _savedMsaa = _pipeline.msaaSampleCount;
            _savedFoveation = 0f;
            if (TryGetDisplay(out XRDisplaySubsystem display))
            {
                _savedFoveation = display.foveatedRenderingLevel;
                if (_savedFoveation > 0f)
                {
                    display.foveatedRenderingLevel = 0f;
                }
            }

            float scale = GetArenaScale(_savedScale);
            _pipeline.renderScale = scale;
            _pipeline.msaaSampleCount = _wantedMsaa;
            WaitFor(_pixelsPerDegreeAtScaleOne * scale, _wantedMsaa);
        }

        private static void WaitFor(float pixelsPerDegree, int msaa)
        {
            // Nothing known about the display: nothing to compare with either.
            _isSwitching = pixelsPerDegree > 0f;
            _expectedPixelsPerDegree = pixelsPerDegree;
            _expectedMsaa = msaa;
            _matchingPictures = 0;
            _switchFrame = Time.frameCount;
        }

        // Only here the passes of the XR display are those of the current picture.
        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            int frame = Time.frameCount;
            if ((frame < _nextLook && !_isSwitching) || !camera.stereoEnabled || camera.targetTexture != null)
            {
                return;
            }

            if (!TryGetDisplay(out XRDisplaySubsystem display) || !TryLook(display, camera))
            {
                return;
            }

            _nextLook = frame + FramesBetweenLooks;
            if (_isSwitching)
            {
                CheckSwitch(frame);
            }
            else if (_isInArena)
            {
                _arenaPixelsPerDegree = _pixelsPerDegree;
            }
            else
            {
                float scale = display.scaleOfAllRenderTargets;
                _pixelsPerDegreeAtScaleOne = scale > 0f ? _pixelsPerDegree / scale : 0f;
                _usualMsaa = Mathf.Max(1, _eyeTexture.msaaSamples);
            }
        }

        private static bool TryLook(XRDisplaySubsystem display, Camera camera)
        {
            if (display.GetRenderPassCount() == 0)
            {
                return false;
            }

            display.GetRenderPass(0, out XRDisplaySubsystem.XRRenderPass pass);
            if (pass.GetRenderParameterCount() == 0)
            {
                return false;
            }

            pass.GetRenderParameter(camera, 0, out XRDisplaySubsystem.XRRenderParameter view);
            float width = pass.renderTargetScaledWidth * view.viewport.width;
            float height = pass.renderTargetScaledHeight * view.viewport.height;

            // The image plane is flat: an angle near the centre of the gaze covers (size / 2) * m00 pixels per radian, wherever that
            // centre lies in the texture. Dividing the width by the whole field of view would give too much.
            float horizontal = 0.5f * width * Mathf.Abs(view.projection.m00) * Mathf.Deg2Rad;
            float vertical = 0.5f * height * Mathf.Abs(view.projection.m11) * Mathf.Deg2Rad;
            float smaller = Mathf.Min(horizontal, vertical);
            if (!(smaller > 1f) || float.IsInfinity(smaller))
            {
                return false;
            }

            _pixelsPerDegree = smaller;
            _eyeTexture = pass.renderTargetDesc;
            _eyeSize = new Vector2Int(Mathf.RoundToInt(width), Mathf.RoundToInt(height));
            _refreshRate = display.TryGetDisplayRefreshRate(out float rate) && rate > 1f ? rate : 0f;
            return true;
        }

        private static void CheckSwitch(int frame)
        {
            bool isExpected = Mathf.Abs(_pixelsPerDegree / _expectedPixelsPerDegree - 1f) < SameResolution
                && Mathf.Max(1, _eyeTexture.msaaSamples) == _expectedMsaa;
            _matchingPictures = isExpected ? _matchingPictures + 1 : 0;
            bool hasGivenUp = frame - _switchFrame > GiveUpAfterFrames;
            if (_matchingPictures < SettledAfterPictures && !hasGivenUp)
            {
                return;
            }

            _isSwitching = false;
            if (_isInArena)
            {
                // From now on the limit follows what the headset really gives.
                _arenaPixelsPerDegree = _pixelsPerDegree;
            }

            if (hasGivenUp)
            {
                Debug.LogWarning($"[{nameof(GaborDisplay)}] Expected {_expectedPixelsPerDegree:0.0} pixels per degree with {_expectedMsaa} samples, "
                    + $"got {_pixelsPerDegree:0.0} with {_eyeTexture.msaaSamples} ({_eyeSize.x} x {_eyeSize.y}).");
            }
        }

        private static float GetArenaPixelsPerDegree()
        {
            if (_arenaPixelsPerDegree > 0f)
            {
                return _arenaPixelsPerDegree;
            }

            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return _pixelsPerDegreeAtScaleOne > 0f && pipeline != null && !_isInArena
                ? _pixelsPerDegreeAtScaleOne * GetArenaScale(pipeline.renderScale)
                : FallbackPixelsPerDegree;
        }

        // Never below the scale of the films.
        private static float GetArenaScale(float currentScale)
        {
            float scale = _pixelsPerDegreeAtScaleOne > 0f ? _wantedPixelsPerDegree / _pixelsPerDegreeAtScaleOne : currentScale;
            return Mathf.Clamp(scale, currentScale, Mathf.Max(currentScale, LargestRenderScale));
        }

        private static float GetSafeCpd(float pixelsPerDegree)
        {
            return Mathf.Clamp(0.5f * Mathf.Floor(2f * pixelsPerDegree / PixelsPerCycle), LowestLimit, HighestLimit);
        }

        private static bool TryGetDisplay(out XRDisplaySubsystem display)
        {
            display = null;
            SubsystemManager.GetSubsystems(Displays);
            foreach (XRDisplaySubsystem candidate in Displays)
            {
                if (candidate.running)
                {
                    display = candidate;
                    break;
                }
            }

            Displays.Clear();
            return display != null;
        }

#if AMBLYOBYE_VERIFY
        /// <summary>For the test hook: what the headset really gives, in one line.</summary>
        internal static string Describe()
        {
            float foveation = TryGetDisplay(out XRDisplaySubsystem display) ? display.foveatedRenderingLevel : -1f;
            float appliedScale = display != null ? display.scaleOfAllRenderTargets : 0f;
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return $"eye {_eyeSize.x}x{_eyeSize.y} (texture {_eyeTexture.width}x{_eyeTexture.height}x{_eyeTexture.volumeDepth}, "
                + $"{_eyeTexture.graphicsFormat}, msaa {_eyeTexture.msaaSamples}), ppd {PixelsPerDegree:0.00}, limit {MaxSafeCpd:0.0} cpd, "
                + $"scale {appliedScale:0.000} (asset {(pipeline != null ? pipeline.renderScale : 0f):0.000}, msaa {(pipeline != null ? pipeline.msaaSampleCount : 0)}), "
                + $"foveation {foveation:0.00}, refresh {RefreshRate:0.00}, arena {_isInArena}, settled {IsSettled}";
        }

        /// <summary>For the test hook: another resolution for the arena, to find out what the GPU can hold at full frame rate.</summary>
        internal static void SetArenaTarget(float pixelsPerDegree, int msaa)
        {
            bool isInArena = _isInArena;
            LeaveArena();
            _wantedPixelsPerDegree = Mathf.Max(1f, pixelsPerDegree);
            _wantedMsaa = Mathf.Clamp(Mathf.ClosestPowerOfTwo(msaa), 1, 8);
            _arenaPixelsPerDegree = 0f;
            if (isInArena)
            {
                EnterArena();
            }
        }
#endif
    }
}
