using System;
using AmblyoBye.Media;
using UnityEngine;
using UnityEngine.Video;

namespace Unity.VRTemplate
{
    /// <summary>
    /// Creates the RenderTexture a movie is drawn into and shapes the screen after it.
    /// </summary>
    [RequireComponent(typeof(VideoPlayer))]
    public class VideoPlayerRenderTexture : MonoBehaviour
    {
        const string k_ShaderName = "Unlit/Texture";
        const int k_MaxSourceSide = 2560;

        [SerializeField]
        [Tooltip("The target Renderer which will display the video.")]
        Renderer m_Renderer;

        [SerializeField]
        Transform m_DichopticFilter;

        [SerializeField]
        RectTransform m_PlayerBackground;

        [SerializeField]
        [Tooltip("The width of the RenderTexture which will be created.")]
        int m_RenderTextureWidth = 1920;

        [SerializeField]
        [Tooltip("The height of the RenderTexture which will be created.")]
        int m_RenderTextureHeight = 1080;

        [SerializeField]
        [Tooltip("The bit depth of the depth channel for the RenderTexture which will be created.")]
        int m_RenderTextureDepth;

        VideoPlayer m_VideoPlayer;
        RenderTexture m_RenderTexture;
        Material m_Material;
        bool m_AutoMatchSource;

        // Texture size that fits the current movie; zero while it is unknown.
        Vector2Int m_SourceSize;
        Vector2 m_RaisedDisplaySize;

        /// <summary>
        /// The texture takes the size of each movie, and the screen its shape. Off: the size given to SetResolution is used, and
        /// movies of another shape get black bars.
        /// </summary>
        public bool AutoMatchSource
        {
            get => m_AutoMatchSource;
            set
            {
                if (m_AutoMatchSource != value)
                {
                    m_AutoMatchSource = value;
                    UpdatePicture(false);
                }
            }
        }

        /// <summary>The texture the current movie is drawn into; null until the first movie is prepared.</summary>
        public Texture MovieTexture => m_RenderTexture;

        /// <summary>Width divided by height of the screen, including black bars.</summary>
        public float PictureAspect
        {
            get
            {
                Vector2Int size = TextureSize;
                return (float)size.x / size.y;
            }
        }

        /// <summary>Width of the screen in units of the root canvas. Valid before Awake as well.</summary>
        public float DisplayWidth => DisplayHeight * PictureAspect;

        /// <summary>Height of the screen in units of the root canvas.</summary>
        public float DisplayHeight => m_Renderer != null ? m_Renderer.transform.localScale.y : 0f;

        bool IsMatched => m_AutoMatchSource && m_SourceSize.x > 0;

        Vector2Int TextureSize => IsMatched ? m_SourceSize : new Vector2Int(m_RenderTextureWidth, m_RenderTextureHeight);

        /// <summary>Raised after MovieTexture was replaced.</summary>
        public event Action MovieTextureChanged;

        /// <summary>Raised after the screen took another size. Read the current size once when subscribing.</summary>
        public event Action DisplaySizeChanged;

        void Awake()
        {
            m_VideoPlayer = GetComponent<VideoPlayer>();
            m_VideoPlayer.prepareCompleted += OnPrepareCompleted;

            if (m_Renderer == null)
            {
                Debug.LogError("[VideoPlayerRenderTexture] No renderer is assigned, movies stay invisible", this);
            }
            else
            {
                m_Material = CreateMaterial();
                m_Renderer.sharedMaterial = m_Material;

                // Without a texture the shader would draw a white screen until the first movie is open.
                m_Material.mainTexture = Texture2D.blackTexture;
            }

            m_RaisedDisplaySize = new Vector2(DisplayWidth, DisplayHeight);
            UpdatePicture(false);
        }

        /// <summary>
        /// The manual size, also remembered while AutoMatchSource is on. May be called before Awake.
        /// </summary>
        public void SetResolution(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                Debug.LogError($"[VideoPlayerRenderTexture] Invalid resolution: {width}x{height}", this);
                return;
            }

            m_RenderTextureWidth = width;
            m_RenderTextureHeight = height;
            UpdatePicture(false);
        }

        /// <summary>
        /// Adopts the size of the prepared movie and provides the texture for its first picture. Costs nothing if the movie has
        /// the same size as the previous one.
        /// </summary>
        public void OnMoviePrepared()
        {
            if (m_VideoPlayer != null)
            {
                UpdateSourceSize();
                UpdatePicture(true);
            }
        }

        /// <summary>Removes the last picture of a movie from the screen.</summary>
        public void ClearToBlack()
        {
            if (m_RenderTexture == null)
            {
                return;
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = m_RenderTexture;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = previous;
        }

        /// <summary>Size of the prepared movie in square pixels; zero while it is unknown.</summary>
        public static Vector2Int GetSourceSize(VideoPlayer player)
        {
            int width = (int)player.width;
            int height = (int)player.height;
            if (width <= 0 || height <= 0)
            {
                return Vector2Int.zero;
            }

            float pixelAspect = player.pixelAspectRatioDenominator > 0
                ? (float)player.pixelAspectRatioNumerator / player.pixelAspectRatioDenominator
                : 1f;
            return new Vector2Int(pixelAspect > 0f ? Mathf.Max(1, Mathf.RoundToInt(width * pixelAspect)) : width, height);
        }

        Material CreateMaterial()
        {
            Shader shader = Shader.Find(k_ShaderName);
            if (shader != null)
            {
                return new Material(shader);
            }

            Debug.LogError("[VideoPlayerRenderTexture] The shader is missing in this build: " + k_ShaderName, this);
            return m_Renderer.material;
        }

        void OnPrepareCompleted(VideoPlayer source)
        {
            OnMoviePrepared();
        }

        void UpdateSourceSize()
        {
            Vector2Int size = m_VideoPlayer.isPrepared ? GetSourceSize(m_VideoPlayer) : Vector2Int.zero;
            int longestSide = Mathf.Max(size.x, size.y);
            if (longestSide > k_MaxSourceSide)
            {
                float scale = (float)k_MaxSourceSide / longestSide;
                size.x = Mathf.Max(1, Mathf.RoundToInt(size.x * scale));
                size.y = Mathf.Max(1, Mathf.RoundToInt(size.y * scale));
            }

            m_SourceSize = size;
        }

        // Brings aspect mode, screen shape and texture in line with the wanted size. Before the first movie there is no texture.
        void UpdatePicture(bool needsTexture)
        {
            if (m_VideoPlayer == null)
            {
                return;
            }

            // A matched texture has the shape of the movie except for rounding, which would show up as a thin black edge.
            m_VideoPlayer.aspectRatio = IsMatched ? VideoAspectRatio.Stretch : VideoAspectRatio.FitInside;
            ApplyDisplaySize();

            Vector2Int size = TextureSize;
            if (m_RenderTexture == null ? needsTexture : m_RenderTexture.width != size.x || m_RenderTexture.height != size.y)
            {
                CreateRenderTexture();
            }

            var displaySize = new Vector2(DisplayWidth, DisplayHeight);
            if (displaySize != m_RaisedDisplaySize)
            {
                m_RaisedDisplaySize = displaySize;
                SafeEvent.Raise(DisplaySizeChanged);
            }
        }

        void ApplyDisplaySize()
        {
            float displayWidth = DisplayWidth;
            if (m_Renderer != null)
            {
                Vector3 scale = m_Renderer.transform.localScale;
                scale.x = displayWidth;
                m_Renderer.transform.localScale = scale;
            }

            if (m_DichopticFilter != null)
            {
                Vector3 scale = m_DichopticFilter.localScale;
                scale.z = displayWidth;
                m_DichopticFilter.localScale = scale;
            }

            if (transform is RectTransform videoPlayer)
            {
                videoPlayer.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, displayWidth);
                if (m_PlayerBackground != null && videoPlayer.parent is RectTransform content)
                {
                    m_PlayerBackground.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                        displayWidth - content.sizeDelta.x);
                }
            }
        }

        void CreateRenderTexture()
        {
            Vector2Int size = TextureSize;
            RenderTexture previous = m_RenderTexture;
            m_RenderTexture = new RenderTexture(size.x, size.y, m_RenderTextureDepth)
            {
                name = $"Video RenderTexture {size.x}x{size.y}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            m_RenderTexture.Create();
            ClearToBlack();
            m_VideoPlayer.targetTexture = m_RenderTexture;
            if (m_Material != null)
            {
                m_Material.mainTexture = m_RenderTexture;
            }

            // The old texture goes last, so that no listener holds a destroyed one in between.
            SafeEvent.Raise(MovieTextureChanged);
            DestroyTexture(previous);
        }

        static void DestroyTexture(RenderTexture texture)
        {
            if (texture != null)
            {
                texture.Release();
                Destroy(texture);
            }
        }

        void OnDestroy()
        {
            if (m_VideoPlayer != null)
            {
                m_VideoPlayer.prepareCompleted -= OnPrepareCompleted;
                if (m_VideoPlayer.targetTexture == m_RenderTexture)
                {
                    m_VideoPlayer.targetTexture = null;
                }
            }

            DestroyTexture(m_RenderTexture);
            m_RenderTexture = null;
            if (m_Material != null)
            {
                Destroy(m_Material);
                m_Material = null;
            }
        }
    }
}
