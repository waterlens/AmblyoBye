using AmblyoBye.Gabor;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>The stimulus of the laboratory as the arena will draw it, only never fainter than the eye can follow.</summary>
    internal sealed class GaborPreviewView
    {
        public const float Size = 280f;

        private const string ShaderPath = "Shaders/GaborPreview";
        private const float LowestContrast = 0.25f;
        private const float FlankerContrast = 0.45f;
        private const float TurnSeconds = 1.2f;

        // The window covers this many degrees, so that a finer grating also looks finer. Only wide patterns need more.
        private const float DegreesAcross = 6f;

        // How far a patch is visible, in standard deviations. One of them is one wavelength.
        private const float PatchReach = 2.5f;

        private static readonly int[] Orientations = { 0, 45, 90, 135 };
        private static readonly int CpdId = Shader.PropertyToID("_Cpd");
        private static readonly int OrientationId = Shader.PropertyToID("_OrientationDeg");
        private static readonly int FlankerLambdaId = Shader.PropertyToID("_FlankerLambda");
        private static readonly int TargetContrastId = Shader.PropertyToID("_TargetContrast");
        private static readonly int FlankerContrastId = Shader.PropertyToID("_FlankerContrast");
        private static readonly int DegreesAcrossId = Shader.PropertyToID("_DegreesAcross");
        private static readonly int RadiusId = Shader.PropertyToID("_Radius");

        private readonly Material _material;
        private bool _isRandom;
        private int _turn = -1;

        public GaborPreviewView(Transform parent, float x, float y)
        {
            var shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogError($"[GaborPreviewView] The shader {ShaderPath} is missing or not supported; there is no preview.");
                return;
            }

            _material = new Material(shader) { name = "Gabor Preview" };
            _material.SetFloat(RadiusId, UITheme.RadiusCard);
            RawImage picture = UIBuilder.CreateRawImage(parent, "GaborPreview", x, y, Size, Size, Texture2D.whiteTexture, _material);
            picture.raycastTarget = false;
        }

        /// <param name="cpd">What the arena will show, which may be less than the stored value.</param>
        public void Show(in GaborLabSettings lab, float cpd)
        {
            if (_material == null)
            {
                return;
            }

            float wavelength = 1f / cpd;
            float reach = (lab.FlankerLambda + PatchReach) * wavelength;
            _material.SetFloat(CpdId, cpd);
            _material.SetFloat(FlankerLambdaId, lab.FlankerLambda);
            _material.SetFloat(TargetContrastId, Mathf.Max(lab.StartContrast, LowestContrast));
            _material.SetFloat(FlankerContrastId, lab.FlankerLambda > 0f ? FlankerContrast : 0f);
            _material.SetFloat(DegreesAcrossId, Mathf.Max(DegreesAcross, reach * 2f));
            _isRandom = lab.Orientation == GaborLabSettings.RandomOrientation;
            _turn = -1;
            if (_isRandom)
            {
                Tick();
            }
            else
            {
                _material.SetFloat(OrientationId, lab.Orientation);
            }
        }

        /// <summary>Random orientation: one after another. Writes into the material only, never into the canvas.</summary>
        public void Tick()
        {
            if (!_isRandom)
            {
                return;
            }

            int turn = (int)(Time.unscaledTime / TurnSeconds) % Orientations.Length;
            if (turn != _turn)
            {
                _turn = turn;
                _material.SetFloat(OrientationId, Orientations[turn]);
            }
        }

        public void Destroy()
        {
            if (_material != null)
            {
                Object.Destroy(_material);
            }
        }
    }
}
