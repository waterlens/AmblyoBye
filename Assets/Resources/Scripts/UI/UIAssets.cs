using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Procedural vector icons. Use these instead of symbol characters: the system fonts lack most media glyphs.</summary>
    public enum UIIcon
    {
        None = 0,

        // Transport
        Play,
        Pause,
        PrevTrack,
        NextTrack,
        Rewind10,
        Forward10,
        Speed,
        Volume,
        Mute,
        AudioTrack,
        Repeat,

        // Library
        Star,
        StarOutline,
        Folder,
        Search,
        Sort,
        Refresh,
        Trash,
        Library,
        Film,
        Grid,
        List,
        Clock,
        Calendar,

        // Display and therapy
        Eye,
        EyeOff,
        Sliders,
        Cinema,
        Recenter,
        Lock,
        Unlock,
        Moon,
        Sun,
        Globe,
        Distance,
        Bed,
        Seat,
        Shuffle,
        Cloud,
        Bolt,
        Snowflake,
        Sparkle,
        Balance,
        Save,
        Undo,

        // Progress
        Chart,
        Flame,
        Target,
        Bell,
        Trophy,

        // Generic
        Settings,
        Close,
        Check,
        CheckCircle,
        Plus,
        Minus,
        ChevronLeft,
        ChevronRight,
        ChevronUp,
        ChevronDown,
        More,
        Info,
        Warning,
        Error,
        Edit,
        Dot,
        SelectAll,
        Pin,

        /// <summary>Two triangles to the left or right.</summary>
        Rewind,
        FastForward,

        /// <summary>Three lines.</summary>
        Menu,

        /// <summary>Round patch of upright bars that fade to the edge.</summary>
        Gabor
    }

    /// <summary>
    /// Everything the kit draws with, generated once and kept in a single atlas so a whole canvas batches into few draw calls.
    /// Shapes are stored at two texels per design pixel and icons at 64 x 64; mipmaps keep both calm while the head moves.
    /// </summary>
    public static class UIAssets
    {
        internal const int AtlasWidth = 1024;
        internal const int AtlasHeight = 512;
        internal const int IconTexels = 64;

        private const int MipLevels = 4;
        private const int CellGap = 4;
        private const int TexelsPerPx = 2;

        // Transparent texels outside every edge: the anti-aliasing comes from texture filtering, not from geometry. With less than one
        // texel of the mip level in use, lines of 3 px lose light at the cut and flicker when the head moves.
        private const int EdgePad = 4;

        // Constant texels behind the corner, so that stretched centres never sample a neighbour at lower mip levels.
        private const int EdgeExtension = 6;
        private const int ShadowTexels = 64;

        internal const int LogoWidth = 144;
        internal const int LogoHeight = 96;

        private const int CoverVariants = 12;
        private const int CoverWidth = 160;
        private const int CoverHeight = 90;

        private static readonly float[] Radii = { 40f, 32f, 28f, 25f, 22f, 20f, 18f, 16f, 14f, 12f, 10f, 8f, 7f, 6f, 5f, 4f, 3f, 2.5f, 2f, 1.5f, 1f };

        private static readonly Cell[] FillCells = new Cell[Radii.Length];
        private static readonly Cell[] RingCells = new Cell[Radii.Length];
        private static readonly RectInt[] IconRects = new RectInt[Enum.GetValues(typeof(UIIcon)).Length];
        private static readonly Sprite[] IconSprites = new Sprite[IconRects.Length];

        private static Cell _shadowCell;
        private static Cell _glowCell;
        private static Cell _solidCell;
        private static Cell _lineCell;
        private static readonly Texture2D[] Covers = new Texture2D[CoverVariants];
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static Texture2D _atlas;
        private static AudioClip _click;
        private static Sprite _logo;

        /// <summary>One corner of a shape in UV space: (U0, V0) is the outer corner, (U1, V1) the start of the stretched centre.</summary>
        internal struct Cell
        {
            public float U0;
            public float V0;
            public float U1;
            public float V1;

            /// <summary>Corner radius the cell was drawn for, in design pixels.</summary>
            public float Radius;
        }

        internal const float EdgePadPx = EdgePad / (float)TexelsPerPx;
        internal const float LineReach = 5f;

        /// <summary>Null when it could not be created. Surfaces are then plain rectangles.</summary>
        public static Texture2D Atlas
        {
            get
            {
                if (_atlas == null)
                {
                    _atlas = TryCreate("AmblyoBye UI Atlas", AtlasWidth, AtlasHeight, MipLevels, true, DrawAtlas);
                    if (_atlas != null)
                    {
                        _atlas.anisoLevel = 4;
                    }
                }

                return _atlas;
            }
        }

        /// <summary>
        /// White 64 x 64 sprite, tinted through Image.color. Null for <see cref="UIIcon.None"/> and without an atlas: switch the
        /// Image off then, because Unity draws a white block for an Image without a sprite.
        /// </summary>
        public static Sprite GetIcon(UIIcon icon)
        {
            int index = (int)icon;
            if (index <= 0 || index >= IconRects.Length || Atlas == null)
            {
                return null;
            }

            if (IconSprites[index] == null)
            {
                RectInt r = IconRects[index];
                Sprite sprite = Sprite.Create(_atlas, new Rect(r.x, r.y, r.width, r.height), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect);
                sprite.name = "Icon " + icon;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                IconSprites[index] = sprite;
            }

            return IconSprites[index];
        }

        /// <summary>Two lights, one per eye, white where they overlap. Carries its own colours: leave Image.color white.</summary>
        public static Sprite Logo
        {
            get
            {
                if (_logo == null)
                {
                    Texture2D texture = TryCreate("AmblyoBye Logo", LogoWidth, LogoHeight, MipLevels, false, BuildLogo);
                    if (texture == null)
                    {
                        return null;
                    }

                    _logo = Sprite.Create(texture, new Rect(0f, 0f, LogoWidth, LogoHeight), new Vector2(0.5f, 0.5f), 100f, 0,
                        SpriteMeshType.FullRect);
                    _logo.hideFlags = HideFlags.HideAndDontSave;
                }

                return _logo;
            }
        }

        /// <summary>Short soft tick shared by every control.</summary>
        public static AudioClip ClickClip
        {
            get
            {
                if (_click == null)
                {
                    _click = CreateClick();
                }

                return _click;
            }
        }

        /// <summary>Calm 16:9 gradient for movies without a cover. Equal seeds give equal pictures; draw the episode badge on top.</summary>
        public static Texture2D GetPlaceholderCover(int seed)
        {
            int variant = (int)((uint)(seed * 73856093) % CoverVariants);
            if (Covers[variant] == null)
            {
                Covers[variant] = TryCreate("AmblyoBye Cover " + variant, CoverWidth, CoverHeight, 1, false, () => BuildCover(variant));
            }

            return Covers[variant];
        }

        internal static Cell GetFill(float radius)
        {
            return FillCells[NearestRadius(radius)];
        }

        internal static Cell GetRing(float radius)
        {
            return RingCells[NearestRadius(radius)];
        }

        /// <summary>Falloff for black.</summary>
        internal static Cell GetShadow()
        {
            return _shadowCell;
        }

        /// <summary>Falloff for light colours.</summary>
        internal static Cell GetGlow()
        {
            return _glowCell;
        }

        /// <summary>Whole cross-section of a hairline from V0 to V1, <see cref="LineReach"/> times as high as the line is thick.</summary>
        internal static Cell GetLine()
        {
            return _lineCell;
        }

        internal static Cell GetSolid()
        {
            return _solidCell;
        }

        internal static void Release()
        {
            for (int i = 0; i < IconSprites.Length; i++)
            {
                DestroyNow(IconSprites[i]);
                IconSprites[i] = null;
            }

            for (int i = 0; i < Covers.Length; i++)
            {
                DestroyNow(Covers[i]);
                Covers[i] = null;
            }

            if (_logo != null)
            {
                DestroyNow(_logo.texture);
                DestroyNow(_logo);
            }

            DestroyNow(_atlas);
            DestroyNow(_click);
            _atlas = null;
            _click = null;
            Failed.Clear();
        }

        private static void DestroyNow(UnityEngine.Object asset)
        {
            if (asset != null)
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        private static int NearestRadius(float radius)
        {
            int best = 0;
            for (int i = 1; i < Radii.Length; i++)
            {
                if (Mathf.Abs(Radii[i] - radius) < Mathf.Abs(Radii[best] - radius))
                {
                    best = i;
                }
            }

            return best;
        }

        /// <summary>Null when drawing or uploading fails. That is reported once and not tried again for every element.</summary>
        private static Texture2D TryCreate(string name, int width, int height, int mipLevels, bool isLinear, Func<Color32[]> draw)
        {
            if (Failed.Contains(name))
            {
                return null;
            }

            try
            {
                Color32[] pixels = draw();
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, mipLevels, isLinear)
                {
                    name = name,
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = mipLevels > 1 ? FilterMode.Trilinear : FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                texture.SetPixels32(pixels);
                texture.Apply(mipLevels > 1, true);
                return texture;
            }
            catch (Exception exception)
            {
                Failed.Add(name);
                Debug.LogError("[UIAssets] " + name + " could not be created: " + exception);
                return null;
            }
        }

        private static Color32[] DrawAtlas()
        {
            byte[] coverage = BuildCoverage();
            var pixels = new Color32[coverage.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                // White everywhere, so filtering never pulls dark fringes into the edges.
                pixels[i] = new Color32(255, 255, 255, coverage[i]);
            }

            return pixels;
        }

        /// <summary>Lays out and rasterises the whole atlas. Pure computation, spread over all cores.</summary>
        internal static byte[] BuildCoverage()
        {
            var coverage = new byte[AtlasWidth * AtlasHeight];
            var jobs = new List<Action>(IconRects.Length + Radii.Length * 2 + 4);
            var packer = new ShelfPacker();

            for (int i = 1; i < IconRects.Length; i++)
            {
                RectInt rect = packer.Place(IconTexels, IconTexels);
                IconRects[i] = rect;
                var icon = (UIIcon)i;
                jobs.Add(() => DrawIcon(coverage, rect, icon));
            }

            // Blending in linear space weakens shadows over bright pictures and strengthens light, so both get their own curve. 1.3 lies
            // between what a dark room and what a bright movie would need to look like the design.
            const int soft = ShadowTexels + EdgeExtension;
            _shadowCell = AddCorner(packer, jobs, coverage, soft, EdgeExtension, (x, y) => 1f - Mathf.Pow(1f - Falloff(x, y), 1.3f));
            _glowCell = AddCorner(packer, jobs, coverage, soft, EdgeExtension, (x, y) => Mathf.Pow(Falloff(x, y), 1.6f));
            for (int i = 0; i < Radii.Length; i++)
            {
                FillCells[i] = AddShape(packer, jobs, coverage, Radii[i], 0f);
                RingCells[i] = AddShape(packer, jobs, coverage, Radii[i], UITheme.BorderWidth);
            }

            const int lineTexels = (int)(LineReach * TexelsPerPx);
            _lineCell = AddCorner(packer, jobs, coverage, lineTexels, 0f, (x, y) => Hairline(y - lineTexels * 0.5f));
            _lineCell.U0 = _lineCell.U1 = (_lineCell.U0 + _lineCell.U1) * 0.5f;

            // A plain white patch.
            _solidCell = AddCorner(packer, jobs, coverage, 8, 0f, (x, y) => 1f);
            _solidCell.U0 = _solidCell.U1 = (_solidCell.U0 + _solidCell.U1) * 0.5f;
            _solidCell.V0 = _solidCell.V1 = (_solidCell.V0 + _solidCell.V1) * 0.5f;

            Parallel.For(0, jobs.Count, i => jobs[i]());
            return coverage;
        }

        /// <summary>
        /// Cross-section of a line of one design pixel at <paramref name="d"/> texels from its middle. The bell shape keeps the light of
        /// the line equal wherever it falls between the pixels of the headset; a hard line would flicker with every move of the head.
        /// </summary>
        private static float Hairline(float d)
        {
            return 0.887f * Mathf.Exp(-d * d * 0.617f);
        }

        /// <summary>strokePx 0 fills the shape, anything else draws a hairline inside the edge.</summary>
        private static Cell AddShape(ShelfPacker packer, List<Action> jobs, byte[] coverage, float radiusPx, float strokePx)
        {
            float radius = radiusPx * TexelsPerPx;
            float stroke = strokePx * TexelsPerPx;
            float corner = EdgePad + radius;
            Cell cell = AddCorner(packer, jobs, coverage, (int)corner + EdgeExtension, EdgeExtension, (x, y) =>
            {
                float qx = corner - x;
                float qy = corner - y;
                float ox = Mathf.Max(qx, 0f);
                float oy = Mathf.Max(qy, 0f);
                float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                return stroke > 0f ? Hairline(d + stroke * 0.5f) : Mathf.Clamp01(0.5f - d);
            });
            cell.Radius = radiusPx;
            return cell;
        }

        private static Cell AddCorner(ShelfPacker packer, List<Action> jobs, byte[] coverage, int size, float extension,
            Func<float, float, float> shape)
        {
            RectInt rect = packer.Place(size, size);
            jobs.Add(() =>
            {
                for (int y = 0; y < rect.height; y++)
                {
                    int row = (rect.y + y) * AtlasWidth + rect.x;
                    for (int x = 0; x < rect.width; x++)
                    {
                        coverage[row + x] = ToByte(shape(x + 0.5f, y + 0.5f));
                    }
                }
            });

            return new Cell
            {
                U0 = rect.x / (float)AtlasWidth,
                V0 = rect.y / (float)AtlasHeight,
                U1 = (rect.x + size - extension) / AtlasWidth,
                V1 = (rect.y + size - extension) / AtlasHeight
            };
        }

        /// <summary>A lit horizon with two soft lamps and a vignette, dithered because dark gradients band on the headset.</summary>
        internal static Color32[] BuildCover(int variant)
        {
            float hue = 0.52f + variant / (float)CoverVariants * 0.52f;
            var pixels = new Color32[CoverWidth * CoverHeight];
            uint noise = 2166136261u + (uint)variant * 16777619u;
            float lampX = 0.22f + 0.56f * Fraction(variant * 0.618f);
            for (int y = 0; y < CoverHeight; y++)
            {
                float v = (y + 0.5f) / CoverHeight;
                for (int x = 0; x < CoverWidth; x++)
                {
                    float u = (x + 0.5f) / CoverWidth;
                    float horizon = Mathf.Exp(-Square((v - 0.34f) / 0.22f));
                    float lamp = Mathf.Exp(-(Square((u - lampX) / 0.30f) + Square((v - 0.42f) / 0.34f)));
                    float counter = Mathf.Exp(-(Square((u - 1f + lampX) / 0.24f) + Square((v - 0.72f) / 0.30f)));
                    float vignette = 1f - 0.55f * (Square(u * 2f - 1f) * 0.6f + Square(v * 2f - 1f) * 0.4f);
                    float light = (0.13f + 0.14f * horizon + 0.30f * lamp + 0.12f * counter) * vignette;
                    Color tint = Color.HSVToRGB(Fraction(hue + 0.07f * (v - 0.5f) + 0.05f * counter), 0.62f - 0.22f * lamp, 1f);
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    float dither = ((noise & 0xFF) / 255f - 0.5f) / 255f;
                    pixels[y * CoverWidth + x] = new Color32(ToByte(tint.r * light + dither), ToByte(tint.g * light + dither),
                        ToByte(tint.b * light + dither), 255);
                }
            }

            return pixels;
        }

        internal static Color32[] BuildLogo()
        {
            const float radius = 44f;
            const float shift = radius * 0.55f;
            var pixels = new Color32[LogoWidth * LogoHeight];
            for (int y = 0; y < LogoHeight; y++)
            {
                float dy = y + 0.5f - LogoHeight * 0.5f;
                for (int x = 0; x < LogoWidth; x++)
                {
                    float dx = x + 0.5f - LogoWidth * 0.5f;
                    float left = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(Square(dx + shift) + dy * dy));
                    float right = Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(Square(dx - shift) + dy * dy));
                    Color tint = Color.LerpUnclamped(dx < 0f ? UITheme.EyeLeft : UITheme.EyeRight, Color.white, Mathf.Min(left, right));
                    tint.a = Mathf.Max(left, right);
                    pixels[y * LogoWidth + x] = tint;
                }
            }

            return pixels;
        }

        private static float Square(float value)
        {
            return value * value;
        }

        private static float Fraction(float value)
        {
            return value - Mathf.Floor(value);
        }

        /// <summary>Radial falloff from the inner corner; the smoothstep has no visible start or end.</summary>
        private static float Falloff(float x, float y)
        {
            float dx = Mathf.Max(ShadowTexels - x, 0f);
            float dy = Mathf.Max(ShadowTexels - y, 0f);
            float t = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / (ShadowTexels - 1f));
            return t * t * (3f - 2f * t);
        }

        private static byte ToByte(float value)
        {
            return (byte)(Mathf.Clamp01(value) * 255f + 0.5f);
        }

        private static void DrawIcon(byte[] coverage, RectInt rect, UIIcon icon)
        {
            IconPen pen = IconPen.For(icon);
            const float unitsPerTexel = IconPen.GridSize / IconTexels;
            const float quarter = unitsPerTexel * 0.25f;
            for (int y = 0; y < IconTexels; y++)
            {
                // The icon grid runs top to bottom, texture rows bottom to top.
                int row = (rect.y + IconTexels - 1 - y) * AtlasWidth + rect.x;
                float gy = (y + 0.5f) * unitsPerTexel;
                for (int x = 0; x < IconTexels; x++)
                {
                    float gx = (x + 0.5f) * unitsPerTexel;
                    float d = pen.Distance(gx, gy) / unitsPerTexel;
                    float value;
                    if (d > 0.9f || d < -0.9f)
                    {
                        value = d < 0f ? 1f : 0f;
                    }
                    else
                    {
                        // Supersample only along edges.
                        value = 0.25f * (Sample(pen, gx - quarter, gy - quarter, unitsPerTexel)
                            + Sample(pen, gx + quarter, gy - quarter, unitsPerTexel)
                            + Sample(pen, gx - quarter, gy + quarter, unitsPerTexel)
                            + Sample(pen, gx + quarter, gy + quarter, unitsPerTexel));
                    }

                    coverage[row + x] = ToByte(value);
                }
            }
        }

        private static float Sample(IconPen pen, float x, float y, float unitsPerTexel)
        {
            return Mathf.Clamp01(0.5f - pen.Distance(x, y) / unitsPerTexel * 2f);
        }

        private static AudioClip CreateClick()
        {
            const int rate = 48000;
            const int length = 1680;
            var samples = new float[length];
            uint noise = 2463534242u;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                noise ^= noise << 13;
                noise ^= noise >> 17;
                noise ^= noise << 5;
                float hiss = (noise & 0xFFFF) / 32768f - 1f;
                float attack = Mathf.Clamp01(t / 0.0008f);
                float release = Mathf.Clamp01((length - i) / 240f);
                float body = Mathf.Sin(2f * Mathf.PI * 1250f * t) * Mathf.Exp(-t * 190f) * 0.55f;
                float edge = Mathf.Sin(2f * Mathf.PI * 2900f * t) * Mathf.Exp(-t * 420f) * 0.22f;
                samples[i] = attack * release * (body + edge + hiss * Mathf.Exp(-t * 1300f) * 0.12f);
            }

            AudioClip clip = AudioClip.Create("AmblyoBye UI Click", length, 1, rate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(samples, 0);
            return clip;
        }

        private sealed class ShelfPacker
        {
            private int _x;
            private int _y;
            private int _shelf;

            /// <summary>Cells start on whole texels of the first two mip levels, so their edges stay equally sharp there.</summary>
            private static int Align(int size)
            {
                return (size + 3) & ~3;
            }

            public RectInt Place(int width, int height)
            {
                if (_x + width > AtlasWidth)
                {
                    _x = 0;
                    _y += _shelf + CellGap;
                    _shelf = 0;
                }

                if (_y + height > AtlasHeight)
                {
                    throw new InvalidOperationException("UI atlas is too small");
                }

                var rect = new RectInt(_x, _y, width, height);
                _x += Align(width) + CellGap;
                _shelf = Mathf.Max(_shelf, Align(height));
                return rect;
            }
        }

        /// <summary>
        /// Describes an icon as signed distance primitives on a 24 x 24 grid (y down). Primitives are united in order; after
        /// <see cref="Cut"/> they are subtracted instead, and <see cref="Outline"/> turns everything drawn so far into a stroke.
        /// </summary>
        private sealed class IconPen
        {
            public const float GridSize = 24f;

            private const float Stroke = 1.1f;
            private const float Thin = 0.9f;
            private const float Bold = 1.35f;

            private readonly List<Primitive> _primitives = new List<Primitive>(12);
            private bool _cut;

            private enum Kind
            {
                Line,
                Circle,
                Box,
                Arc,
                Polygon,
                Outline
            }

            private struct Primitive
            {
                public Kind Kind;
                public bool Cut;
                public float A;
                public float B;
                public float C;
                public float D;
                public float E;
                public float F;
                public float G;
                public float H;
                public float[] Points;
            }

            public static IconPen For(UIIcon icon)
            {
                var pen = new IconPen();
                pen.Describe(icon);
                return pen;
            }

            public float Distance(float x, float y)
            {
                float result = 1000f;
                for (int i = 0; i < _primitives.Count; i++)
                {
                    Primitive p = _primitives[i];
                    if (p.Kind == Kind.Outline)
                    {
                        result = Mathf.Abs(result) - p.A;
                        continue;
                    }

                    float d = Evaluate(in p, x, y);
                    result = p.Cut ? Mathf.Max(result, -d) : Mathf.Min(result, d);
                }

                return result;
            }

            private static float Evaluate(in Primitive p, float x, float y)
            {
                switch (p.Kind)
                {
                    case Kind.Line:
                    {
                        float px = x - p.A;
                        float py = y - p.B;
                        float t = Mathf.Clamp01((px * p.C + py * p.D) * p.E);
                        return Length(px - p.C * t, py - p.D * t) - p.F;
                    }

                    case Kind.Circle:
                    {
                        float d = Length(x - p.A, y - p.B) - p.C;
                        return p.D > 0f ? Mathf.Abs(d) - p.D : d;
                    }

                    case Kind.Box:
                    {
                        float qx = Mathf.Abs(x - p.A) - p.C + p.E;
                        float qy = Mathf.Abs(y - p.B) - p.D + p.E;
                        float d = Length(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - p.E;
                        return p.F > 0f ? Mathf.Abs(d) - p.F : d;
                    }

                    case Kind.Arc:
                    {
                        // D, E: direction of the middle of the arc. F, G: cosine and sine of half its sweep. H: half thickness.
                        float px = x - p.A;
                        float py = y - p.B;
                        float along = px * p.D + py * p.E;
                        float across = Mathf.Abs(py * p.D - px * p.E);
                        return p.F * across > p.G * along
                            ? Length(along - p.F * p.C, across - p.G * p.C) - p.H
                            : Mathf.Abs(Length(px, py) - p.C) - p.H;
                    }

                    default:
                        return PolygonDistance(p.Points, x, y) - p.A;
                }
            }

            private static float PolygonDistance(float[] v, float x, float y)
            {
                float best = float.MaxValue;
                bool inside = false;
                for (int i = 0, j = v.Length - 2; i < v.Length; j = i, i += 2)
                {
                    float ex = v[j] - v[i];
                    float ey = v[j + 1] - v[i + 1];
                    float wx = x - v[i];
                    float wy = y - v[i + 1];
                    float t = Mathf.Clamp01((wx * ex + wy * ey) / (ex * ex + ey * ey));
                    float bx = wx - ex * t;
                    float by = wy - ey * t;
                    best = Mathf.Min(best, bx * bx + by * by);
                    if (v[i + 1] > y != v[j + 1] > y && x < ex * (y - v[i + 1]) / ey + v[i])
                    {
                        inside = !inside;
                    }
                }

                return inside ? -Mathf.Sqrt(best) : Mathf.Sqrt(best);
            }

            private static float Length(float x, float y)
            {
                return Mathf.Sqrt(x * x + y * y);
            }

            private void Add(Primitive primitive)
            {
                primitive.Cut = _cut;
                _primitives.Add(primitive);
            }

            private void Line(float ax, float ay, float bx, float by, float half = Stroke)
            {
                float dx = bx - ax;
                float dy = by - ay;
                Add(new Primitive { Kind = Kind.Line, A = ax, B = ay, C = dx, D = dy, E = 1f / (dx * dx + dy * dy), F = half });
            }

            private void Path(float half, params float[] points)
            {
                for (int i = 0; i + 3 < points.Length; i += 2)
                {
                    Line(points[i], points[i + 1], points[i + 2], points[i + 3], half);
                }
            }

            private void Disc(float cx, float cy, float radius)
            {
                Add(new Primitive { Kind = Kind.Circle, A = cx, B = cy, C = radius });
            }

            private void Ring(float cx, float cy, float radius, float half = Stroke)
            {
                Add(new Primitive { Kind = Kind.Circle, A = cx, B = cy, C = radius, D = half });
            }

            private void Box(float cx, float cy, float halfWidth, float halfHeight, float radius)
            {
                Add(new Primitive { Kind = Kind.Box, A = cx, B = cy, C = halfWidth, D = halfHeight, E = radius });
            }

            private void Frame(float cx, float cy, float halfWidth, float halfHeight, float radius, float half = Stroke)
            {
                Add(new Primitive { Kind = Kind.Box, A = cx, B = cy, C = halfWidth, D = halfHeight, E = radius, F = half });
            }

            /// <summary>Angles in degrees, clockwise from the right. The sweep must stay below 360.</summary>
            private void Arc(float cx, float cy, float radius, float from, float to, float half = Stroke)
            {
                float middle = (from + to) * 0.5f * Mathf.Deg2Rad;
                float sweep = (to - from) * 0.5f * Mathf.Deg2Rad;
                Add(new Primitive
                {
                    Kind = Kind.Arc, A = cx, B = cy, C = radius, D = Mathf.Cos(middle), E = Mathf.Sin(middle), F = Mathf.Cos(sweep),
                    G = Mathf.Sin(sweep), H = half
                });
            }

            private void Shape(float rounding, params float[] points)
            {
                Add(new Primitive { Kind = Kind.Polygon, A = rounding, Points = points });
            }

            /// <summary>Closed outline of cubic curves: the start point, then two handles and an end point per curve.</summary>
            private void Curves(params float[] p)
            {
                const int steps = 12;
                var points = new float[(p.Length - 2) / 6 * steps * 2];
                int at = 0;
                for (int i = 0; i + 7 < p.Length; i += 6)
                {
                    for (int k = 0; k < steps; k++)
                    {
                        float t = k / (float)steps;
                        float s = 1f - t;
                        float a = s * s * s;
                        float b = 3f * s * s * t;
                        float c = 3f * s * t * t;
                        float d = t * t * t;
                        points[at++] = a * p[i] + b * p[i + 2] + c * p[i + 4] + d * p[i + 6];
                        points[at++] = a * p[i + 1] + b * p[i + 3] + c * p[i + 5] + d * p[i + 7];
                    }
                }

                Shape(0f, points);
            }

            private void Cut()
            {
                _cut = true;
            }

            private void Draw()
            {
                _cut = false;
            }

            private void Outline(float half)
            {
                _primitives.Add(new Primitive { Kind = Kind.Outline, A = half });
            }

            private void Describe(UIIcon icon)
            {
                switch (icon)
                {
                    case UIIcon.Play:
                        Shape(1.5f, 7.2f, 5.1f, 7.2f, 18.9f, 19.5f, 12f);
                        break;
                    case UIIcon.Pause:
                        Box(7.9f, 12f, 2.3f, 8.3f, 1.2f);
                        Box(16.1f, 12f, 2.3f, 8.3f, 1.2f);
                        break;
                    case UIIcon.Rewind:
                        Arrowhead(11f, 2.6f, 5.8f);
                        Arrowhead(21f, 12.4f, 5.8f);
                        break;
                    case UIIcon.FastForward:
                        Arrowhead(13f, 21.4f, 5.8f);
                        Arrowhead(3f, 11.6f, 5.8f);
                        break;
                    case UIIcon.PrevTrack:
                        Box(2.4f, 12f, 1f, 6.4f, 0.5f);
                        Arrowhead(12.6f, 5f, 5.6f);
                        Arrowhead(21.6f, 13.8f, 5.6f);
                        break;
                    case UIIcon.NextTrack:
                        Box(21.6f, 12f, 1f, 6.4f, 0.5f);
                        Arrowhead(11.4f, 19f, 5.6f);
                        Arrowhead(2.4f, 10.2f, 5.6f);
                        break;
                    case UIIcon.Menu:
                        Line(4f, 6.2f, 20f, 6.2f, 1.15f);
                        Line(4f, 12f, 20f, 12f, 1.15f);
                        Line(4f, 17.8f, 20f, 17.8f, 1.15f);
                        break;
                    case UIIcon.Rewind10:
                        Arc(12f, 12.9f, 8.4f, -76f, 208f);
                        Shape(0.6f, 12.9f, 1.7f, 12.9f, 7.3f, 8.6f, 4.5f);
                        Ten();
                        break;
                    case UIIcon.Forward10:
                        Arc(12f, 12.9f, 8.4f, -28f, 256f);
                        Shape(0.6f, 11.1f, 1.7f, 11.1f, 7.3f, 15.4f, 4.5f);
                        Ten();
                        break;
                    case UIIcon.Speed:
                        Arc(12f, 13.6f, 8.4f, 152f, 388f);
                        Line(12f, 13.6f, 15.9f, 8.9f);
                        Disc(12f, 13.6f, 2f);
                        break;
                    case UIIcon.Volume:
                        Speaker();
                        Arc(11.4f, 12f, 5f, -44f, 44f);
                        Arc(11.4f, 12f, 8.9f, -44f, 44f);
                        break;
                    case UIIcon.Mute:
                        Speaker();
                        Path(Stroke, 15.4f, 9.2f, 21f, 14.8f);
                        Path(Stroke, 21f, 9.2f, 15.4f, 14.8f);
                        break;
                    case UIIcon.AudioTrack:
                        Disc(7f, 17.4f, 2.7f);
                        Disc(16.6f, 15.4f, 2.7f);
                        Path(Stroke, 8.6f, 17.2f, 8.6f, 6.6f, 18.2f, 4.6f, 18.2f, 15.2f);
                        Line(8.6f, 9.4f, 18.2f, 7.4f, 1f);
                        break;
                    case UIIcon.Repeat:
                        Arc(8.6f, 11f, 4.4f, 180f, 270f);
                        Line(8.6f, 6.6f, 17.2f, 6.6f);
                        Arc(15.4f, 13f, 4.4f, 0f, 90f);
                        Line(15.4f, 17.4f, 6.8f, 17.4f);
                        Shape(0.6f, 16.2f, 3.6f, 16.2f, 9.6f, 20.4f, 6.6f);
                        Shape(0.6f, 7.8f, 14.4f, 7.8f, 20.4f, 3.6f, 17.4f);
                        break;
                    case UIIcon.Star:
                        StarShape();
                        break;
                    case UIIcon.StarOutline:
                        StarShape();
                        Outline(Thin);
                        break;
                    case UIIcon.Folder:
                        Shape(1.3f, 4.1f, 5.9f, 9.1f, 5.9f, 11.5f, 8.4f, 19.9f, 8.4f, 19.9f, 18.1f, 4.1f, 18.1f);
                        break;
                    case UIIcon.Search:
                        Ring(10.4f, 10.4f, 6.2f, 1.2f);
                        Line(15.2f, 15.2f, 19.6f, 19.6f, 1.4f);
                        break;
                    case UIIcon.Sort:
                        Line(4.2f, 6.6f, 19.8f, 6.6f, 1.2f);
                        Line(4.2f, 12f, 14.8f, 12f, 1.2f);
                        Line(4.2f, 17.4f, 9.6f, 17.4f, 1.2f);
                        break;
                    case UIIcon.Refresh:
                        Arc(12f, 12.4f, 7.6f, 8f, 318f);
                        Path(Stroke, 18.8f, 3.4f, 18.8f, 8.2f, 14f, 8.2f);
                        break;
                    case UIIcon.Trash:
                        Box(12f, 5.2f, 7.4f, 1.15f, 0.8f);
                        Box(12f, 3.7f, 3.1f, 1.3f, 0.8f);
                        Shape(1.2f, 7.2f, 9f, 16.8f, 9f, 16.5f, 19.7f, 7.5f, 19.7f);
                        break;
                    case UIIcon.Library:
                        Box(14.2f, 9.8f, 7.8f, 7.8f, 2f);
                        Cut();
                        Shape(0.6f, 12.3f, 6.5f, 12.3f, 13.1f, 17.3f, 9.8f);
                        Draw();
                        Path(1f, 3.1f, 7f, 3.1f, 20.9f, 17f, 20.9f);
                        break;
                    case UIIcon.Film:
                        Box(12f, 12f, 9.6f, 7.6f, 1.9f);
                        Cut();
                        for (int i = -1; i <= 1; i++)
                        {
                            Box(5.3f, 12f + i * 4.4f, 1.05f, 1.2f, 0.4f);
                            Box(18.7f, 12f + i * 4.4f, 1.05f, 1.2f, 0.4f);
                        }

                        break;
                    case UIIcon.Grid:
                        Box(7.2f, 7.2f, 3.6f, 3.6f, 1.2f);
                        Box(16.8f, 7.2f, 3.6f, 3.6f, 1.2f);
                        Box(7.2f, 16.8f, 3.6f, 3.6f, 1.2f);
                        Box(16.8f, 16.8f, 3.6f, 3.6f, 1.2f);
                        break;
                    case UIIcon.List:
                        for (int i = 0; i < 3; i++)
                        {
                            float y = 6f + i * 6f;
                            Disc(4.8f, y, 1.5f);
                            Line(9.4f, y, 20f, y, 1.2f);
                        }

                        break;
                    case UIIcon.Clock:
                        Ring(12f, 12f, 8.4f);
                        Path(Stroke, 12f, 7f, 12f, 12.2f, 15.6f, 14.2f);
                        break;
                    case UIIcon.Calendar:
                        Line(8f, 3.1f, 8f, 6f);
                        Line(16f, 3.1f, 16f, 6f);
                        Box(12f, 12.8f, 8.8f, 8.2f, 2f);
                        Cut();
                        Box(12f, 14.5f, 6.8f, 4.5f, 0.7f);
                        Draw();
                        Box(15.1f, 15.5f, 1.9f, 1.9f, 0.5f);
                        break;
                    case UIIcon.Eye:
                        OpenEye();
                        break;
                    case UIIcon.Gabor:
                        Grating();
                        break;
                    case UIIcon.EyeOff:
                        OpenEye();
                        Cut();
                        Line(5.8f, 2.6f, 22.4f, 19.2f, 1.5f);
                        Draw();
                        Line(4f, 4f, 20f, 20f);
                        break;
                    case UIIcon.Sliders:
                        Line(3.8f, 6f, 20.2f, 6f, 1f);
                        Line(3.8f, 12f, 20.2f, 12f, 1f);
                        Line(3.8f, 18f, 20.2f, 18f, 1f);
                        Disc(8.6f, 6f, 2.5f);
                        Disc(15.6f, 12f, 2.5f);
                        Disc(7.6f, 18f, 2.5f);
                        break;
                    case UIIcon.Cinema:
                        Box(12f, 10f, 9.6f, 6.4f, 1.6f);
                        Line(8.7f, 19.6f, 15.3f, 19.6f);
                        break;
                    case UIIcon.Recenter:
                        Ring(12f, 12f, 7.2f);
                        Disc(12f, 12f, 3.7f);
                        Line(12f, 2.2f, 12f, 4.6f);
                        Line(12f, 19.4f, 12f, 21.8f);
                        Line(2.2f, 12f, 4.6f, 12f);
                        Line(19.4f, 12f, 21.8f, 12f);
                        break;
                    case UIIcon.Lock:
                        Box(12f, 15.2f, 6.8f, 5.6f, 1.8f);
                        Arc(12f, 8f, 4f, 180f, 360f, 1.2f);
                        Line(8f, 8f, 8f, 11f, 1.2f);
                        Line(16f, 8f, 16f, 11f, 1.2f);
                        Keyhole();
                        break;
                    case UIIcon.Unlock:
                        Box(12f, 15.2f, 6.8f, 5.6f, 1.8f);
                        Arc(12f, 6.8f, 4f, 180f, 345f, 1.2f);
                        Line(8f, 6.8f, 8f, 11f, 1.2f);
                        Keyhole();
                        break;
                    case UIIcon.Moon:
                        Disc(11.4f, 12.6f, 8.6f);
                        Cut();
                        Disc(15.8f, 8.8f, 7.2f);
                        break;
                    case UIIcon.Sun:
                        Disc(12f, 12f, 4.3f);
                        for (int i = 0; i < 8; i++)
                        {
                            float cos = Mathf.Cos(i * Mathf.PI * 0.25f);
                            float sin = Mathf.Sin(i * Mathf.PI * 0.25f);
                            Line(12f + cos * 7.2f, 12f + sin * 7.2f, 12f + cos * 9.4f, 12f + sin * 9.4f);
                        }

                        break;
                    case UIIcon.Globe:
                        Ring(12f, 12f, 8.8f);
                        Arc(4.6f, 12f, 11.5f, -50f, 50f, Thin);
                        Arc(19.4f, 12f, 11.5f, 130f, 230f, Thin);
                        Line(3.4f, 12f, 20.6f, 12f, Thin);
                        break;
                    case UIIcon.Distance:
                        Line(3.4f, 5f, 3.4f, 19f);
                        Line(20.6f, 5f, 20.6f, 19f);
                        Line(7f, 12f, 17f, 12f);
                        Path(Stroke, 9.8f, 8.8f, 6.6f, 12f, 9.8f, 15.2f);
                        Path(Stroke, 14.2f, 8.8f, 17.4f, 12f, 14.2f, 15.2f);
                        break;
                    case UIIcon.Bed:
                        Line(3.4f, 5.6f, 3.4f, 18.6f, 1.2f);
                        Line(3.4f, 15.4f, 20.6f, 15.4f, 1.2f);
                        Line(20.6f, 12f, 20.6f, 18.6f, 1.2f);
                        Disc(7.4f, 10.6f, 2.1f);
                        Shape(1.2f, 12.4f, 9.8f, 17.6f, 9.8f, 19.4f, 11.6f, 19.4f, 12.8f, 12.4f, 12.8f);
                        break;
                    case UIIcon.Seat:
                        Path(1.6f, 7.4f, 4.4f, 8.6f, 13.6f, 16.6f, 13.6f);
                        Line(5.2f, 10.2f, 5.6f, 16f, 1.1f);
                        Path(1.1f, 8.4f, 17.2f, 18.6f, 17.2f, 18.6f, 10.4f);
                        Line(9.4f, 17.2f, 9.4f, 20.4f, 1.1f);
                        Line(17f, 17.2f, 17f, 20.4f, 1.1f);
                        break;
                    case UIIcon.Shuffle:
                        Path(Stroke, 3.4f, 7f, 7.2f, 7f, 15.4f, 17f, 19.6f, 17f);
                        Path(Stroke, 3.4f, 17f, 7.2f, 17f, 9.6f, 14.1f);
                        Path(Stroke, 13f, 9.9f, 15.4f, 7f, 19.6f, 7f);
                        Path(Stroke, 17.4f, 4.2f, 20.2f, 7f, 17.4f, 9.8f);
                        Path(Stroke, 17.4f, 14.2f, 20.2f, 17f, 17.4f, 19.8f);
                        break;
                    case UIIcon.Cloud:
                        Disc(6.9f, 14.2f, 5f);
                        Disc(11.8f, 10.8f, 6.3f);
                        Disc(17.5f, 14.5f, 4.7f);
                        Box(12.2f, 16.2f, 5.4f, 3f, 0f);
                        break;
                    case UIIcon.Bolt:
                        Shape(0.7f, 13.4f, 3.2f, 5.8f, 13.4f, 11.2f, 13.4f, 10.2f, 20.8f, 18.2f, 10.2f, 12.6f, 10.2f);
                        break;
                    case UIIcon.Snowflake:
                        for (int i = 0; i < 6; i++)
                        {
                            float cos = Mathf.Cos(i * Mathf.PI / 3f + Mathf.PI * 0.5f);
                            float sin = Mathf.Sin(i * Mathf.PI / 3f + Mathf.PI * 0.5f);
                            Line(12f, 12f, 12f + cos * 9f, 12f + sin * 9f, 0.95f);
                            float bx = 12f + cos * 5f;
                            float by = 12f + sin * 5f;
                            Line(bx, by, bx + (cos - sin) * 2.1f, by + (sin + cos) * 2.1f, 0.85f);
                            Line(bx, by, bx + (cos + sin) * 2.1f, by + (sin - cos) * 2.1f, 0.85f);
                        }

                        break;
                    case UIIcon.Sparkle:
                        Spark(10f, 13.2f, 8.2f);
                        Spark(18.6f, 5.4f, 3.8f);
                        break;
                    case UIIcon.Balance:
                        Line(12f, 4.2f, 12f, 19.8f);
                        Line(7.6f, 19.8f, 16.4f, 19.8f);
                        Line(5.4f, 6.8f, 18.6f, 6.8f);
                        ScalePan(5.4f);
                        ScalePan(18.6f);
                        break;
                    case UIIcon.Save:
                        Shape(1.6f, 4.9f, 4.9f, 15.6f, 4.9f, 19.1f, 8.4f, 19.1f, 19.1f, 4.9f, 19.1f);
                        Cut();
                        Box(10.4f, 7.3f, 4.3f, 1.8f, 0.5f);
                        Disc(12f, 15.1f, 3f);
                        break;
                    case UIIcon.Undo:
                        Path(Stroke, 8.6f, 4.4f, 4.4f, 8.6f, 8.6f, 12.8f);
                        Line(4.6f, 8.6f, 14.2f, 8.6f);
                        Arc(14.2f, 14f, 5.4f, 270f, 450f);
                        Line(14.2f, 19.4f, 8.4f, 19.4f);
                        break;
                    case UIIcon.Chart:
                        Box(5.8f, 14.6f, 1.8f, 4.8f, 0.7f);
                        Box(12f, 12f, 1.8f, 7.4f, 0.7f);
                        Box(18.2f, 16.2f, 1.8f, 3.2f, 0.7f);
                        break;
                    case UIIcon.Flame:
                        Curves(13.6f, 1.8f, 14.2f, 6f, 19.8f, 8.8f, 19.8f, 14.4f, 19.8f, 18.8f, 16.3f, 22f, 12f, 22f, 7.7f, 22f, 4.2f, 18.8f,
                            4.2f, 14.4f, 4.2f, 11f, 5.9f, 8.6f, 7.3f, 6.4f, 7.6f, 8.6f, 8.7f, 9.9f, 10.2f, 9.9f, 12.8f, 9.9f, 14f, 6.6f,
                            13.6f, 1.8f);
                        break;
                    case UIIcon.Target:
                        Ring(12f, 12f, 8.8f);
                        Ring(12f, 12f, 4.8f);
                        Disc(12f, 12f, 1.8f);
                        break;
                    case UIIcon.Bell:
                        Line(12f, 3f, 12f, 5f, 1.2f);
                        Disc(12f, 10f, 6f);
                        Shape(0.9f, 6.9f, 10f, 17.1f, 10f, 17.6f, 14f, 19.4f, 16.6f, 4.6f, 16.6f, 6.4f, 14f);
                        Disc(12f, 20.3f, 1.8f);
                        break;
                    case UIIcon.Trophy:
                        Shape(0.8f, 7.4f, 4.4f, 16.6f, 4.4f, 16.4f, 10f, 14.6f, 13f, 12f, 14f, 9.4f, 13f, 7.6f, 10f);
                        Arc(17f, 7.6f, 3f, -80f, 90f, Thin);
                        Arc(7f, 7.6f, 3f, 90f, 260f, Thin);
                        Line(12f, 14f, 12f, 18.6f, 1.2f);
                        Line(8f, 19.6f, 16f, 19.6f, 1.2f);
                        break;
                    case UIIcon.Settings:
                        Ring(12f, 12f, 5.6f, 1.6f);
                        for (int i = 0; i < 8; i++)
                        {
                            float cos = Mathf.Cos(i * Mathf.PI * 0.25f);
                            float sin = Mathf.Sin(i * Mathf.PI * 0.25f);
                            Line(12f + cos * 6.6f, 12f + sin * 6.6f, 12f + cos * 8.5f, 12f + sin * 8.5f, 1.45f);
                        }

                        break;
                    case UIIcon.Close:
                        Line(6f, 6f, 18f, 18f, Bold);
                        Line(18f, 6f, 6f, 18f, Bold);
                        break;
                    case UIIcon.Check:
                        Path(1.5f, 4.8f, 12.8f, 9.6f, 17.6f, 19.2f, 6.8f);
                        break;
                    case UIIcon.CheckCircle:
                        Disc(12f, 12f, 9.6f);
                        Cut();
                        Path(1.3f, 7.4f, 12.4f, 10.6f, 15.6f, 16.6f, 8.8f);
                        break;
                    case UIIcon.Plus:
                        Line(12f, 5f, 12f, 19f, Bold);
                        Line(5f, 12f, 19f, 12f, Bold);
                        break;
                    case UIIcon.Minus:
                        Line(5f, 12f, 19f, 12f, Bold);
                        break;
                    case UIIcon.ChevronLeft:
                        Path(Bold, 14.8f, 5.4f, 8.2f, 12f, 14.8f, 18.6f);
                        break;
                    case UIIcon.ChevronRight:
                        Path(Bold, 9.2f, 5.4f, 15.8f, 12f, 9.2f, 18.6f);
                        break;
                    case UIIcon.ChevronUp:
                        Path(Bold, 5.4f, 14.8f, 12f, 8.2f, 18.6f, 14.8f);
                        break;
                    case UIIcon.ChevronDown:
                        Path(Bold, 5.4f, 9.2f, 12f, 15.8f, 18.6f, 9.2f);
                        break;
                    case UIIcon.More:
                        Disc(5.2f, 12f, 2f);
                        Disc(12f, 12f, 2f);
                        Disc(18.8f, 12f, 2f);
                        break;
                    case UIIcon.Info:
                        Disc(12f, 12f, 9.6f);
                        Cut();
                        Disc(12f, 7.6f, 1.5f);
                        Line(12f, 11.6f, 12f, 16.6f, 1.3f);
                        break;
                    case UIIcon.Warning:
                        Shape(1.8f, 12f, 4.6f, 20f, 18.8f, 4f, 18.8f);
                        Cut();
                        Line(12f, 9.4f, 12f, 13.2f, 1.2f);
                        Disc(12f, 17f, 1.4f);
                        break;
                    case UIIcon.Error:
                        Disc(12f, 12f, 9.6f);
                        Cut();
                        Line(8.8f, 8.8f, 15.2f, 15.2f, 1.3f);
                        Line(15.2f, 8.8f, 8.8f, 15.2f, 1.3f);
                        break;
                    case UIIcon.Edit:
                        Line(9.4f, 14.6f, 17.4f, 6.6f, 2.6f);
                        Shape(0.5f, 6.9f, 13.5f, 10.5f, 17.1f, 4.6f, 19.4f);
                        break;
                    case UIIcon.Dot:
                        Disc(12f, 12f, 5f);
                        break;
                    case UIIcon.SelectAll:
                        Box(12f, 12f, 4.8f, 4.8f, 0.9f);
                        for (int i = -2; i <= 2; i++)
                        {
                            float along = 12f + i * 4.25f;
                            Box(along, 3.5f, 1.05f, 1.05f, 0.35f);
                            Box(along, 20.5f, 1.05f, 1.05f, 0.35f);
                            Box(3.5f, along, 1.05f, 1.05f, 0.35f);
                            Box(20.5f, along, 1.05f, 1.05f, 0.35f);
                        }

                        break;
                    case UIIcon.Pin:
                        Box(12f, 3.5f, 5.3f, 1.25f, 0.9f);
                        Shape(0.8f, 9.3f, 5f, 14.7f, 5f, 15.3f, 9.8f, 18f, 12.4f, 18f, 13.4f, 6f, 13.4f, 6f, 12.4f, 8.7f, 9.8f);
                        Line(12f, 14f, 12f, 21f, 1f);
                        break;
                }
            }

            /// <summary>Solid triangle from an upright back to a tip on the middle line.</summary>
            private void Arrowhead(float back, float tip, float halfHeight)
            {
                Shape(0.8f, back, 12f - halfHeight, back, 12f + halfHeight, tip, 12f);
            }

            private void OpenEye()
            {
                Curves(12f, 4.8f, 7.2f, 4.8f, 3.1f, 7.7f, 1.3f, 12f, 3.1f, 16.3f, 7.2f, 19.2f, 12f, 19.2f, 16.8f, 19.2f, 20.9f, 16.3f, 22.7f, 12f,
                    20.9f, 7.7f, 16.8f, 4.8f, 12f, 4.8f);
                Cut();
                Disc(12f, 12f, 4.8f);
                Draw();
                Disc(12f, 12f, 2.8f);
            }

            // The bars get shorter and thinner towards the edge, and every bar towards its ends.
            private void Grating()
            {
                for (int i = -2; i <= 2; i++)
                {
                    float x = 12f + i * 4.3f;
                    float strength = Mathf.Exp(-i * i * 0.2f);
                    float length = 9.8f * Mathf.Sqrt(1f - i * i * 0.185f);
                    float half = 1.75f * strength;
                    Shape(0.35f, x, 12f - length, x + half * 0.72f, 12f - length * 0.5f, x + half, 12f, x + half * 0.72f, 12f + length * 0.5f,
                        x, 12f + length, x - half * 0.72f, 12f + length * 0.5f, x - half, 12f, x - half * 0.72f, 12f - length * 0.5f);
                }
            }

            private void Ten()
            {
                Path(Thin, 7.9f, 11.4f, 9.4f, 10.2f, 9.4f, 15.8f);
                Frame(14.1f, 13f, 2f, 2.8f, 2f, Thin);
            }

            private void Speaker()
            {
                Shape(0.9f, 3.8f, 9.8f, 6.8f, 9.8f, 11f, 6f, 11f, 18f, 6.8f, 14.2f, 3.8f, 14.2f);
            }

            private void StarShape()
            {
                var points = new float[20];
                for (int i = 0; i < 10; i++)
                {
                    float angle = (i * 36f - 90f) * Mathf.Deg2Rad;
                    float radius = i % 2 == 0 ? 8.9f : 4.1f;
                    points[i * 2] = 12f + Mathf.Cos(angle) * radius;
                    points[i * 2 + 1] = 12.7f + Mathf.Sin(angle) * radius;
                }

                Shape(0.8f, points);
            }

            private void Spark(float x, float y, float size)
            {
                float waist = size * 0.24f;
                Shape(size * 0.07f, x, y - size, x + waist, y - waist, x + size, y, x + waist, y + waist, x, y + size, x - waist, y + waist,
                    x - size, y, x - waist, y - waist);
            }

            private void Keyhole()
            {
                Cut();
                Disc(12f, 14.4f, 1.5f);
                Line(12f, 14.6f, 12f, 17.2f, 0.8f);
            }

            private void ScalePan(float x)
            {
                Path(Thin, x - 3f, 13.2f, x, 7f, x + 3f, 13.2f);
                Shape(0.7f, x - 3f, 13.6f, x + 3f, 13.6f, x + 1.7f, 15.4f, x - 1.7f, 15.4f);
            }
        }
    }
}
