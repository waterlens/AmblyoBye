using System;
using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Therapy
{
    public enum TherapyStage
    {
        Adaptation = 0,
        AntiSuppression = 1,
        Fusion = 2,
    }

    /// <summary>
    /// Owns the dichoptic filter in front of the movie: its parameters, the moving blob mask, the warm-up, the temporary
    /// Clear View and the two previews of what each eye sees.
    /// </summary>
    /// <remarks>
    /// Blobs cover the left eye (eye index 0) where the noise is below 1 - bias, and the right eye where it is above.
    /// A bias above 0.5 therefore shows more to the left eye and dims the right eye to the luminance; a bias below 0.5
    /// does the opposite; exactly 0.5 treats both eyes alike and dims neither.
    /// </remarks>
    public sealed class DichopticController : MonoBehaviour
    {
        public const float DefaultClearViewSeconds = 15f;
        public const float ClearViewFadeSeconds = 0.3f;
        public const float MorphSeconds = 0.9f;

        private const float BalancedBias = 0.5f;
        private const float PresetTolerance = 0.005f;

        private readonly MaskMotion _mask = new MaskMotion();
        private readonly WarmUpRamp _warmUp = new WarmUpRamp();
        private readonly EyePreviews _previews = new EyePreviews();

        private Material _filterMaterial;
        private Renderer _filterRenderer;
        private DichopticMovieSettingsManager _settings;
        private AppSettingsStore _appSettings;
        private TrainedEyeMemory _trainedEye;
        private TherapyParameters _parameters = TherapyParameters.Default;
        private float _filterFade = 1f;
        private bool _isViewingActive;

        public event Action ParametersChanged;
        public event Action MaskMotionChanged;

        /// <summary>Clear View was requested or ended. The countdown alone does not raise it.</summary>
        public event Action ClearViewChanged;

        /// <summary>The warm-up started, ended or was skipped, or its option changed.</summary>
        public event Action WarmUpChanged;

        /// <summary>PreviewTexture, PreviewAspect or IsPreviewLive changed.</summary>
        public event Action PreviewSourceChanged;

        /// <summary>The stored treatment. During a warm-up the filter itself is still milder.</summary>
        public TherapyParameters Parameters => _parameters;

        // The eye the filter really favours. A stored eye that contradicts the bias would mislead the patient.
        public AmblyopicEye AmblyopicEye => EyeFavouredBy(_parameters.EyeBias);

        /// <summary>Share of the left eye in percent; the right eye has the rest.</summary>
        public int LeftSharePercent => Mathf.RoundToInt(_parameters.EyeBias * 100f);

        /// <summary>New blob patterns grow out of the old ones instead of replacing them at once.</summary>
        public bool SmoothMorph
        {
            get => _appSettings.SmoothMorph;
            set => _appSettings.SmoothMorph = value;
        }

        public bool IsMaskMotionFrozen => _mask.IsFrozen;

        /// <summary>True from the request on, while the filter is still fading out.</summary>
        public bool IsClearViewActive { get; private set; }

        public bool IsClearViewTimed { get; private set; }

        /// <summary>0 when Clear View is off or held.</summary>
        public float ClearViewRemainingSec { get; private set; }

        public bool IsWarmUpActive => _warmUp.IsActive;

        /// <summary>Viewing time left; 0 when no warm-up is running.</summary>
        public float WarmUpRemainingSec => _warmUp.RemainingSec;

        /// <summary>1 when no warm-up is running.</summary>
        public float WarmUpProgress01 => _warmUp.Progress01;

        /// <summary>The movie, or the built-in sample picture while none is loaded.</summary>
        public Texture PreviewTexture => _previews.Texture;

        public bool IsPreviewLive => _previews.IsLive;

        /// <summary>Width divided by height of PreviewTexture.</summary>
        public float PreviewAspect => _previews.Aspect;

        public void Initialize(Material filterMaterial, Renderer filterRenderer, DichopticMovieSettingsManager settings,
            AppSettingsStore appSettings)
        {
            StopClearView();
            SetFilterFade(1f);
            if (_appSettings != null)
            {
                _appSettings.Changed -= OnAppSettingsChanged;
            }

            _filterMaterial = filterMaterial;
            _filterRenderer = filterRenderer;
            _settings = settings;
            _appSettings = appSettings;
            _appSettings.Changed += OnAppSettingsChanged;

            if (filterMaterial == null || filterRenderer == null || filterRenderer.sharedMaterial != filterMaterial)
            {
                Debug.LogError("[DichopticController] The filter does not use the therapy material; settings have no effect.");
            }

            float eyeBias = settings.GetEyeBiasValue();
            float blobScale = settings.GetBlobScaleValue();
            float blobGrey = settings.GetBlobGreyColorValue();
            float luminance = settings.GetLuminanceValue();
            float maskInterval = settings.GetBlobTimerValue();
            _parameters = new TherapyParameters(eyeBias, blobScale, blobGrey, luminance, maskInterval);

            // Restoring writes nothing back except the values the constructor had to correct.
            StoreChangedParameters(eyeBias, blobScale, blobGrey, luminance, maskInterval);

            _trainedEye = new TrainedEyeMemory(appSettings, AmblyopicEye);
            _mask.Begin();
            _warmUp.Begin(appSettings.WarmUpMinutes);
            _previews.CreateMaterials();
            _previews.CopyBlobShape(filterMaterial);

            SetFilterFade(1f);
            WriteTreatment();
            WriteMask();
            ParametersChanged?.Invoke();
            if (IsWarmUpActive)
            {
                WarmUpChanged?.Invoke();
            }
        }

        /// <summary>For sliders: does not change which eye the stages train, see SetAmblyopicEye.</summary>
        public void SetEyeBias(float value)
        {
            ApplyParameters(_parameters.WithEyeBias(value));
        }

        public void SetBlobScale(float value)
        {
            ApplyParameters(_parameters.WithBlobScale(value));
        }

        public void SetBlobGrey(float value)
        {
            ApplyParameters(_parameters.WithBlobGrey(value));
        }

        public void SetLuminance(float value)
        {
            ApplyParameters(_parameters.WithLuminance(value));
        }

        public void SetMaskInterval(float seconds)
        {
            ApplyParameters(_parameters.WithMaskIntervalSec(seconds));
        }

        /// <summary>Like the single setters, this is no choice of an eye.</summary>
        public void ApplyParameters(in TherapyParameters parameters)
        {
            // Built again because default(TherapyParameters) skips the clamping and has an interval of 0.
            TherapyParameters target = new TherapyParameters(parameters.EyeBias, parameters.BlobScale, parameters.BlobGrey,
                parameters.Luminance, parameters.MaskIntervalSec);
            TherapyParameters previous = _parameters;
            if (target.Equals(previous))
            {
                return;
            }

            _parameters = target;
            StoreChangedParameters(previous.EyeBias, previous.BlobScale, previous.BlobGrey, previous.Luminance,
                previous.MaskIntervalSec);
            if (target.EyeBias != previous.EyeBias)
            {
                _trainedEye.OnBiasChanged(AmblyopicEye);
            }

            WriteTreatment();
            ParametersChanged?.Invoke();
        }

        public void ApplyBuiltInPreset(BuiltInPresetId id)
        {
            SetEyeBias(TherapyProfileStore.GetBuiltInBias(id));
            _trainedEye.Choose(AmblyopicEye);
        }

        public bool TryGetActivePreset(out BuiltInPresetId id)
        {
            for (id = BuiltInPresetId.Balanced; id <= BuiltInPresetId.TrainRightStrong; id++)
            {
                if (IsNearBias(TherapyProfileStore.GetBuiltInBias(id)))
                {
                    return true;
                }
            }

            id = BuiltInPresetId.Balanced;
            return false;
        }

        /// <summary>The first two stages train one eye, so one must be known.</summary>
        /// <remarks>
        /// Known is the eye that was chosen last or really trained. Right after a slider has crossed the middle this is not
        /// yet the one the filter favours.
        /// </remarks>
        public bool CanApplyStage(TherapyStage stage)
        {
            return stage == TherapyStage.Fusion || _trainedEye.Eye != AmblyopicEye.Balanced;
        }

        /// <summary>The current parameters with the bias of the stage; unchanged when the stage cannot be applied.</summary>
        public TherapyParameters GetStageParameters(TherapyStage stage)
        {
            return CanApplyStage(stage) ? _parameters.WithEyeBias(GetStageBias(stage, _trainedEye.Eye)) : _parameters;
        }

        public void ApplyStage(TherapyStage stage)
        {
            if (CanApplyStage(stage))
            {
                ApplyParameters(GetStageParameters(stage));
                _trainedEye.Choose(AmblyopicEye);
            }
        }

        public bool TryGetActiveStage(out TherapyStage stage)
        {
            for (stage = TherapyStage.Adaptation; stage <= TherapyStage.Fusion; stage++)
            {
                if (CanApplyStage(stage) && IsNearBias(GetStageBias(stage, _trainedEye.Eye)))
                {
                    return true;
                }
            }

            stage = TherapyStage.Adaptation;
            return false;
        }

        /// <summary>
        /// Applying a saved prescription also chooses its eye. Applying the very object that CaptureProfile returned goes back
        /// to that moment instead, including the eye that was trained then.
        /// </summary>
        public void ApplyProfile(TherapyProfile profile)
        {
            if (profile == null)
            {
                Debug.LogError("[DichopticController] There is no profile to apply.");
                return;
            }

            SmoothMorph = profile.SmoothMorph;
            ApplyParameters(profile.Parameters);
            if (!_trainedEye.TryRestore(profile, AmblyopicEye))
            {
                _trainedEye.Choose(AmblyopicEye);
            }
        }

        public TherapyProfile CaptureProfile(string name)
        {
            var profile = new TherapyProfile
            {
                Name = name,
                Parameters = _parameters,
                SmoothMorph = SmoothMorph,
                SavedUnixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            _trainedEye.Capture(profile);
            return profile;
        }

        /// <summary>Balanced, or the mirrored bias of the other eye.</summary>
        public void SetAmblyopicEye(AmblyopicEye eye)
        {
            SetEyeBias(GetBiasFavouring(eye, _parameters.EyeBias));
            _trainedEye.Choose(AmblyopicEye);
        }

        public void ResetToDefaults()
        {
            ApplyParameters(TherapyParameters.Default);
            _trainedEye.Choose(AmblyopicEye);
        }

        public void SetMaskMotionFrozen(bool frozen)
        {
            if (_mask.IsFrozen == frozen)
            {
                return;
            }

            _mask.IsFrozen = frozen;
            MaskMotionChanged?.Invoke();
        }

        /// <summary>Works while frozen and restarts the interval. During a running morph it waits for the end of it.</summary>
        public void ShuffleMaskNow()
        {
            _mask.Shuffle(SmoothMorph);
            WriteMask();
        }

        /// <summary>Shows the movie without the filter to both eyes; the filter returns by itself.</summary>
        public void StartClearView(float seconds = DefaultClearViewSeconds)
        {
            if (seconds > 0f)
            {
                EnterClearView(isTimed: true, seconds);
            }
        }

        /// <summary>Clear View until StopClearView.</summary>
        public void HoldClearView()
        {
            EnterClearView(isTimed: false, 0f);
        }

        public void StopClearView()
        {
            if (!IsClearViewActive)
            {
                return;
            }

            IsClearViewActive = false;
            IsClearViewTimed = false;
            ClearViewRemainingSec = 0f;
            ClearViewChanged?.Invoke();
        }

        public void ToggleTimedClearView()
        {
            if (IsClearViewActive)
            {
                StopClearView();
            }
            else
            {
                StartClearView();
            }
        }

        /// <summary>True while a movie plays. Only this time brings the warm-up forward.</summary>
        public void SetViewingActive(bool active)
        {
            _isViewingActive = active;
        }

        /// <summary>Glides to the stored treatment within two seconds.</summary>
        public void SkipWarmUp()
        {
            if (IsWarmUpActive)
            {
                _warmUp.Skip();
                WarmUpChanged?.Invoke();
            }
        }

        /// <summary>Null means that no movie is loaded: the previews then show the sample picture.</summary>
        public void SetMovieTexture(Texture movie)
        {
            if (_previews.SetMovie(movie))
            {
                PreviewSourceChanged?.Invoke();
            }
        }

        /// <summary>
        /// Draws PreviewTexture the way one eye (Left or Right) sees the movie, always with the full stored treatment.
        /// Null before Initialize and when the shader is missing.
        /// </summary>
        public Material GetPreviewMaterial(AmblyopicEye eye)
        {
            return _previews.GetMaterial(eye);
        }

        private void Update()
        {
            if (_appSettings != null)
            {
                // Unity limits deltaTime, so the time with the headset off does not count as viewing.
                Advance(Time.unscaledDeltaTime, Time.deltaTime);
            }
        }

        // Also runs before OnDestroy. The filter must never stay off without a running countdown.
        private void OnDisable()
        {
            StopClearView();
            SetFilterFade(1f);
        }

        private void OnDestroy()
        {
            if (_appSettings != null)
            {
                _appSettings.Changed -= OnAppSettingsChanged;
            }

            _previews.Destroy();
        }

        private void Advance(float deltaTime, float viewingDeltaTime)
        {
            if (_mask.Advance(deltaTime, _parameters.MaskIntervalSec, SmoothMorph))
            {
                WriteMask();
            }

            AdvanceWarmUp(viewingDeltaTime);
            if (_isViewingActive && !IsClearViewActive && !IsWarmUpActive)
            {
                _trainedEye.AddTraining(AmblyopicEye, viewingDeltaTime);
            }

            AdvanceClearView(deltaTime);
        }

        private void AdvanceWarmUp(float deltaTime)
        {
            bool wasActive = IsWarmUpActive;
            if (_warmUp.Advance(deltaTime, _isViewingActive && !IsClearViewActive))
            {
                FilterShader.SetTreatment(_filterMaterial, _warmUp.Ease(_parameters));
            }

            if (wasActive && !IsWarmUpActive)
            {
                WarmUpChanged?.Invoke();
            }
        }

        private void AdvanceClearView(float deltaTime)
        {
            if (IsClearViewTimed)
            {
                ClearViewRemainingSec -= deltaTime;
                if (ClearViewRemainingSec <= 0f)
                {
                    StopClearView();
                }
            }

            float targetFade = IsClearViewActive ? 0f : 1f;
            if (_filterFade != targetFade)
            {
                SetFilterFade(Mathf.MoveTowards(_filterFade, targetFade, deltaTime / ClearViewFadeSeconds));
            }
        }

        private void EnterClearView(bool isTimed, float seconds)
        {
            // Without Update nothing would end the countdown.
            if (!isActiveAndEnabled)
            {
                return;
            }

            bool isNew = !IsClearViewActive || IsClearViewTimed != isTimed;
            IsClearViewActive = true;
            IsClearViewTimed = isTimed;
            ClearViewRemainingSec = seconds;
            if (isNew)
            {
                ClearViewChanged?.Invoke();
            }
        }

        private void SetFilterFade(float fade)
        {
            _filterFade = fade;
            FilterShader.SetFade(_filterMaterial, fade);
            if (_filterRenderer != null)
            {
                // Only the Renderer: the collider on the same object is the handle for moving the screen.
                _filterRenderer.enabled = fade > 0f;
            }
        }

        private void OnAppSettingsChanged()
        {
            if (!SmoothMorph)
            {
                _mask.FinishMorph();
                WriteMask();
            }

            if (_warmUp.SetMinutes(_appSettings.WarmUpMinutes))
            {
                WarmUpChanged?.Invoke();
            }
        }

        private void WriteTreatment()
        {
            FilterShader.SetTreatment(_filterMaterial, _warmUp.Ease(_parameters));
            _previews.SetTreatment(_parameters);
        }

        private void WriteMask()
        {
            FilterShader.SetMask(_filterMaterial, _mask);
            _previews.SetMask(_mask);
        }

        private void StoreChangedParameters(float eyeBias, float blobScale, float blobGrey, float luminance, float maskInterval)
        {
            if (_parameters.EyeBias != eyeBias)
            {
                _settings.SetEyeBiasValue(_parameters.EyeBias);
            }

            if (_parameters.BlobScale != blobScale)
            {
                _settings.SetBlobScaleValue(_parameters.BlobScale);
            }

            if (_parameters.BlobGrey != blobGrey)
            {
                _settings.SetBlobGreyColorValue(_parameters.BlobGrey);
            }

            if (_parameters.Luminance != luminance)
            {
                _settings.SetLuminanceValue(_parameters.Luminance);
            }

            if (_parameters.MaskIntervalSec != maskInterval)
            {
                _settings.SetBlobTimerValue(_parameters.MaskIntervalSec);
            }
        }

        private bool IsNearBias(float bias)
        {
            return Mathf.Abs(_parameters.EyeBias - bias) < PresetTolerance;
        }

        private static AmblyopicEye EyeFavouredBy(float bias)
        {
            if (bias > BalancedBias)
            {
                return AmblyopicEye.Left;
            }

            return bias < BalancedBias ? AmblyopicEye.Right : AmblyopicEye.Balanced;
        }

        private static float GetStageBias(TherapyStage stage, AmblyopicEye eye)
        {
            switch (stage)
            {
                case TherapyStage.Adaptation:
                    return TherapyProfileStore.GetBuiltInBias(
                        eye == AmblyopicEye.Left ? BuiltInPresetId.TrainLeftMild : BuiltInPresetId.TrainRightMild);
                case TherapyStage.AntiSuppression:
                    return TherapyProfileStore.GetBuiltInBias(
                        eye == AmblyopicEye.Left ? BuiltInPresetId.TrainLeftStrong : BuiltInPresetId.TrainRightStrong);
                default:
                    return BalancedBias;
            }
        }

        private static float GetBiasFavouring(AmblyopicEye eye, float currentBias)
        {
            if (eye == EyeFavouredBy(currentBias))
            {
                return currentBias;
            }

            if (eye == AmblyopicEye.Balanced)
            {
                return BalancedBias;
            }

            return currentBias != BalancedBias ? 1f - currentBias : GetStageBias(TherapyStage.Adaptation, eye);
        }
    }
}
