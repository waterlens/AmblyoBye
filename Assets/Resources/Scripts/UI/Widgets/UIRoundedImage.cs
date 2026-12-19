using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Texture with rounded, anti-aliased corners. All instances share one material, because size and radius travel in the mesh.
    /// Without the shader the picture is drawn with square corners.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class UIRoundedImage : MaskableGraphic
    {
        private const string ShaderPath = "Shaders/UIRoundedImage";

        private static Material _sharedMaterial;
        private static bool _didLoad;

        private Texture _texture;
        private float _radius = UITheme.RadiusCard;
        private Rect _uvRect = new Rect(0f, 0f, 1f, 1f);
        private bool _cover = true;

        public override Texture mainTexture => _texture != null ? _texture : Texture2D.whiteTexture;

        public override Material defaultMaterial
        {
            get
            {
                Material rounded = GetSharedMaterial();
                return rounded != null ? rounded : base.defaultMaterial;
            }
        }

        /// <summary>Null shows a dark surface: a white block in a dark room would hurt.</summary>
        public Texture Texture
        {
            get => _texture;
            set
            {
                if (ReferenceEquals(_texture, value) && _texture != null)
                {
                    return;
                }

                _texture = value;
                SetVerticesDirty();
                SetMaterialDirty();
            }
        }

        public float Radius
        {
            get => _radius;
            set
            {
                _radius = value;
                SetVerticesDirty();
            }
        }

        public Rect UvRect
        {
            get => _uvRect;
            set
            {
                _uvRect = value;
                SetVerticesDirty();
            }
        }

        /// <summary>True crops the texture to the shape of the rect, false stretches it.</summary>
        public bool Cover
        {
            get => _cover;
            set
            {
                _cover = value;
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            Rect uv = GetVisibleUv(rect);
            var half = new Vector2(rect.width * 0.5f, rect.height * 0.5f);
            var shape = new Vector4(half.x, half.y, Mathf.Clamp(_radius, 0f, Mathf.Min(half.x, half.y)), 0f);
            Color tint = _texture != null ? color : color * UITheme.Control;
            for (int i = 0; i < 4; i++)
            {
                float x = i == 0 || i == 1 ? 0f : 1f;
                float y = i == 1 || i == 2 ? 1f : 0f;
                UIVertex vertex = UIVertex.simpleVert;
                vertex.position = new Vector3(rect.xMin + rect.width * x, rect.yMin + rect.height * y);
                vertex.color = tint;

                // zw: distance from the centre in pixels, the input of the rounded box function.
                vertex.uv0 = new Vector4(uv.x + uv.width * x, uv.y + uv.height * y, half.x * (x * 2f - 1f), half.y * (y * 2f - 1f));
                vertex.uv1 = shape;
                vh.AddVert(vertex);
            }

            vh.AddTriangle(0, 1, 2);
            vh.AddTriangle(2, 3, 0);
        }

        private Rect GetVisibleUv(Rect rect)
        {
            if (!_cover || _texture == null || _texture.width <= 0 || _texture.height <= 0)
            {
                return _uvRect;
            }

            float source = _texture.width * _uvRect.width / (_texture.height * _uvRect.height);
            float target = rect.width / rect.height;
            Rect uv = _uvRect;
            if (source > target)
            {
                float width = uv.width * target / source;
                uv.x += (uv.width - width) * 0.5f;
                uv.width = width;
            }
            else
            {
                float height = uv.height * source / target;
                uv.y += (uv.height - height) * 0.5f;
                uv.height = height;
            }

            return uv;
        }

        private static Material GetSharedMaterial()
        {
            if (_sharedMaterial != null || _didLoad)
            {
                return _sharedMaterial;
            }

            _didLoad = true;
            var shader = Resources.Load<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("[UIRoundedImage] Shader " + ShaderPath + " is missing or not supported, pictures keep square corners.");
                return null;
            }

            _sharedMaterial = new Material(shader) { name = "AmblyoBye UI Rounded Image", hideFlags = HideFlags.HideAndDontSave };
            return _sharedMaterial;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _sharedMaterial = null;
            _didLoad = false;
        }
    }
}
