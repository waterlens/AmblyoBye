using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Therapy
{
    // What the therapy tab shows of each eye: the movie, or a sample picture while none is loaded, seen through the same
    // filter as on the big screen.
    internal sealed class EyePreviews
    {
        private const string ShaderPath = "Shaders/DichopticPreview";
        private const string SamplePath = "Scripts/Therapy/SamplePicture";
        private const float SampleAspect = 16f / 9f;
        private const int LeftEyeIndex = 0;
        private const int RightEyeIndex = 1;

        private Material _left;
        private Material _right;
        private Texture _movie;
        private Texture2D _sample;

        public bool IsLive => _movie != null;

        public Texture Texture => IsLive ? _movie : Sample;

        public float Aspect => IsLive ? (float)_movie.width / _movie.height : SampleAspect;

        // Never null, so a view needs no special case.
        private Texture2D Sample
        {
            get
            {
                if (_sample == null)
                {
                    _sample = LoadSample();
                }

                return _sample;
            }
        }

        public void CreateMaterials()
        {
            if (_left != null)
            {
                return;
            }

            var shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogError($"[DichopticController] The shader {ShaderPath} is missing or not supported; there are no previews.");
                return;
            }

            _left = CreateMaterial(shader, "Left Eye Preview", LeftEyeIndex);
            _right = CreateMaterial(shader, "Right Eye Preview", RightEyeIndex);
        }

        public void Destroy()
        {
            Object.Destroy(_left);
            Object.Destroy(_right);
            Object.Destroy(_sample);
        }

        public Material GetMaterial(AmblyopicEye eye)
        {
            return eye == AmblyopicEye.Right ? _right : _left;
        }

        // Returns whether the views have to read texture and aspect again.
        public bool SetMovie(Texture movie)
        {
            if (_movie == movie)
            {
                return false;
            }

            _movie = movie;
            return true;
        }

        public void CopyBlobShape(Material filter)
        {
            FilterShader.CopyBlobStretch(filter, _left);
            FilterShader.CopyBlobStretch(filter, _right);
        }

        public void SetTreatment(in TherapyParameters parameters)
        {
            FilterShader.SetTreatment(_left, parameters);
            FilterShader.SetTreatment(_right, parameters);
        }

        public void SetMask(MaskMotion mask)
        {
            FilterShader.SetMask(_left, mask);
            FilterShader.SetMask(_right, mask);
        }

        private static Material CreateMaterial(Shader shader, string name, int eyeIndex)
        {
            var material = new Material(shader) { name = name };
            FilterShader.SetPreviewEye(material, eyeIndex);
            return material;
        }

        private static Texture2D LoadSample()
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, mipChain: false)
            {
                name = "Preview Sample Picture",
                wrapMode = TextureWrapMode.Clamp,
            };
            var file = Resources.Load<TextAsset>(SamplePath);
            if (file == null || !texture.LoadImage(file.bytes, markNonReadable: true))
            {
                Debug.LogError($"[DichopticController] The sample picture {SamplePath} cannot be read.");
                texture.SetPixels(new[] { Color.gray, Color.gray, Color.gray, Color.gray });
                texture.Apply();
            }

            return texture;
        }
    }
}
