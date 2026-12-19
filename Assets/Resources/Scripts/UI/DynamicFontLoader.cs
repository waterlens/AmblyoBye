using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Turns a system font into the dynamic TMP font of the whole interface and registers it as TMP fallback, so that legacy
    /// labels show Chinese as well.
    /// </summary>
    /// <remarks>
    /// Sampling: 64 px is two to three times the size at which 18-30 px text reaches the display (about 1.1 device pixels per
    /// design pixel), so strokes keep their shape and only the distance field is minified. Padding 6 leaves the field wider than
    /// the one-pixel anti-aliasing ramp of the smallest text. One 2048 x 2048 page then holds about 700 Chinese glyphs: enough for
    /// the interface and a typical library, so labels stay a single mesh with a single texture.
    /// </remarks>
    public static class DynamicFontLoader
    {
        private const int SamplingSize = 64;
        private const int AtlasPadding = 6;
        private const int AtlasSize = 2048;
        private const int MaxFaces = 16;

        private const string ChineseSample = "中文影视训练库";
        private const string JapaneseSample = "ひらカナ";
        private const string KoreanSample = "한국어";
        private const string Quotes = "‘’“”";
        private const string Basics = " 0123456789:/.,%+-·…()《》ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

        private static readonly uint[] Added = new uint[2048];
        private static readonly uint[] Queued = new uint[2048];
        private static readonly StringBuilder Requested = new StringBuilder(256);
        private static readonly StringBuilder Pending = new StringBuilder(1024);
        private static readonly StringBuilder Batch = new StringBuilder(64);

        private static TMP_FontAsset _primary;
        private static List<TMP_FontAsset> _originalFallbacks;
        private static bool _isLoaded;
        private static bool _ownsPrimary;
        private static bool _didRegister;
        private static bool _didSilence;
        private static int _batchSize = 8;
        private static int _framesToSkip;

        /// <summary>The font of every kit label. Null only when the project has no TMP font at all.</summary>
        public static TMP_FontAsset Primary
        {
            get
            {
                EnsureLoaded();
                return _primary;
            }
        }

        /// <summary>True when a font with Chinese glyphs was found.</summary>
        public static bool HasCjk { get; private set; }

        /// <summary>Where the font came from, for logs.</summary>
        public static string Source { get; private set; } = "not loaded";

        /// <summary>Main-thread time that <see cref="Prewarm"/> may use per frame.</summary>
        public static float PrewarmBudgetMs { get; set; } = 2f;

        /// <summary>
        /// Adds glyphs that are needed in this frame. All requests of a frame become one batch, which costs about a quarter of the
        /// one-by-one path inside TMP. Kit labels call this themselves.
        /// </summary>
        public static void RequestGlyphs(string text)
        {
            if (Collect(text, Added, null, Requested))
            {
                UIRuntime.Wake();
            }
        }

        /// <summary>Adds glyphs in the background, for example for all titles of the library. Cheap when they are known already.</summary>
        public static void Prewarm(string text)
        {
            if (Collect(text, Queued, Added, Pending))
            {
                UIRuntime.Wake();
            }
        }

        internal static void FlushRequested()
        {
            if (Requested.Length == 0)
            {
                return;
            }

            string characters = Requested.ToString();
            Requested.Clear();
            AddCharacters(characters);
        }

        /// <summary>Returns true while characters are waiting.</summary>
        internal static bool TickPrewarm()
        {
            if (Pending.Length == 0)
            {
                return false;
            }

            if (_framesToSkip > 0)
            {
                _framesToSkip--;
                return true;
            }

            Batch.Clear();
            int read = 0;
            while (read < Pending.Length && Batch.Length < _batchSize)
            {
                char c = Pending[read++];
                if (Mark(Added, c))
                {
                    Batch.Append(c);
                }
            }

            Pending.Remove(0, read);
            if (Batch.Length > 0)
            {
                double start = Time.realtimeSinceStartupAsDouble;
                AddCharacters(Batch.ToString());
                float spentMs = (float)((Time.realtimeSinceStartupAsDouble - start) * 1000.0);

                // Every batch uploads the atlas once, so the cost has a fixed part: adapt the size, then spread what is left.
                float ratio = PrewarmBudgetMs / Mathf.Max(spentMs, 0.05f);
                _batchSize = Mathf.Clamp(Mathf.RoundToInt(Batch.Length * Mathf.Clamp(ratio, 0.5f, 2f)), 4, 96);
                _framesToSkip = Mathf.Clamp(Mathf.CeilToInt(spentMs / Mathf.Max(PrewarmBudgetMs, 0.1f)) - 1, 0, 8);
            }

            return Pending.Length > 0;
        }

        internal static void Release()
        {
            if (_didRegister)
            {
                TrySetFallbacks(_originalFallbacks);
                _didRegister = false;
            }

            if (_didSilence)
            {
                SetWarningsDisabled(false);
                _didSilence = false;
            }

#if UNITY_EDITOR
            if (_ownsPrimary && _primary != null)
            {
                UnityEngine.Object.DestroyImmediate(_primary);
            }
#endif
            _primary = null;
        }

        /// <summary>Copies characters that are in neither set to the target and marks them in the first one.</summary>
        private static bool Collect(string text, uint[] own, uint[] other, StringBuilder target)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            int before = target.Length;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                // Surrogates go through TMP itself. Control characters have no glyph.
                if (c < ' ' || char.IsSurrogate(c) || (other != null && IsMarked(other, c)) || !Mark(own, c))
                {
                    continue;
                }

                target.Append(c);
            }

            return target.Length > before;
        }

        private static bool IsMarked(uint[] set, char c)
        {
            return (set[c >> 5] & (1u << (c & 31))) != 0u;
        }

        private static bool Mark(uint[] set, char c)
        {
            uint bit = 1u << (c & 31);
            if ((set[c >> 5] & bit) != 0u)
            {
                return false;
            }

            set[c >> 5] |= bit;
            return true;
        }

        private static void AddCharacters(string characters)
        {
            TMP_FontAsset font = Primary;
            if (font == null || !_ownsPrimary || characters.Length == 0)
            {
                return;
            }

            try
            {
                string missing = AddTo(font, characters);
                List<TMP_FontAsset> fallbacks = font.fallbackFontAssetTable;
                for (int i = 0; fallbacks != null && i < fallbacks.Count && missing.Length > 0; i++)
                {
                    missing = AddTo(fallbacks[i], missing);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DynamicFontLoader] Adding glyphs failed: " + exception.Message);
            }
        }

        private static string AddTo(TMP_FontAsset font, string characters)
        {
            font.TryAddCharacters(characters, out string missing);
            if (string.IsNullOrEmpty(missing))
            {
                return string.Empty;
            }

            // TMP reports every character as missing when nothing new had to be rendered.
            var reallyMissing = new StringBuilder(missing.Length);
            foreach (char c in missing)
            {
                if (!font.characterLookupTable.ContainsKey(c))
                {
                    reallyMissing.Append(c);
                }
            }

            return reallyMissing.ToString();
        }

        private static void EnsureLoaded()
        {
            if (_isLoaded)
            {
                return;
            }

            _isLoaded = true;
            try
            {
                FontEngine.InitializeFontEngine();
                LoadFromFiles();
                if (_primary == null)
                {
                    LoadFromSystemNames();
                }

                if (_primary == null)
                {
                    LoadThroughUnityFont();
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DynamicFontLoader] System fonts are not usable: " + exception.Message);
            }

            HasCjk = _primary != null;
            if (_primary != null)
            {
                RegisterAsFallback();
                RequestGlyphs(Basics);
            }
            else
            {
                _primary = FindStaticFont();
                Source = _primary != null ? "static font " + _primary.name : "none";
                Debug.LogWarning("[DynamicFontLoader] No system font with Chinese glyphs was found, using " + Source);
            }
        }

        private static void LoadFromFiles()
        {
            string missing = JapaneseSample + KoreanSample;
            foreach (string path in GetFontFiles())
            {
                if (!FileExists(path))
                {
                    continue;
                }

                if (_primary == null)
                {
                    int face = PickFace(path, ChineseSample[0]);
                    TMP_FontAsset font = face < 0 ? null : CreateFromFile(path, face);
                    if (font != null && AddTo(font, ChineseSample).Length == 0)
                    {
                        Adopt(font, path + " #" + face);
                        missing = AddTo(font, missing);
                    }
                    else
                    {
                        Discard(font);
                    }
                }
                else
                {
                    // The main font is fine for Chinese but lacks other scripts, for example Hangul.
                    int face = PickFace(path, missing[0]);
                    TMP_FontAsset font = face < 0 ? null : CreateFromFile(path, face);
                    string rest = font == null ? missing : AddTo(font, missing);
                    if (rest.Length < missing.Length)
                    {
                        _primary.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
                        _primary.fallbackFontAssetTable.Add(font);
                        Source += " + " + path + " #" + face;
                        missing = rest;
                    }
                    else
                    {
                        Discard(font);
                    }
                }

                if (_primary != null && missing.Length == 0)
                {
                    return;
                }
            }
        }

        private static void LoadFromSystemNames()
        {
            foreach (string family in GetFontFamilies())
            {
                foreach (string style in new[] { "Regular", "W3", "Normal", "Medium" })
                {
                    if (!FontEngineKnows(family, style))
                    {
                        continue;
                    }

                    TMP_FontAsset font = TMP_FontAsset.CreateFontAsset(family, style, SamplingSize);
                    if (font != null && AddTo(font, ChineseSample).Length == 0)
                    {
                        Adopt(font, "system family " + family);
                        return;
                    }

                    Discard(font);
                }
            }
        }

        private static void LoadThroughUnityFont()
        {
            Font osFont = Font.CreateDynamicFontFromOSFont(GetFontFamilies(), SamplingSize);
            if (osFont == null)
            {
                return;
            }

            TMP_FontAsset font = TMP_FontAsset.CreateFontAsset(osFont, SamplingSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
            if (font != null && AddTo(font, ChineseSample).Length == 0)
            {
                Adopt(font, "OS font " + osFont.name);
                return;
            }

            Discard(font);
        }

        private static TMP_FontAsset CreateFromFile(string path, int face)
        {
            return TMP_FontAsset.CreateFontAsset(path, face, SamplingSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
        }

        private static void Adopt(TMP_FontAsset font, string source)
        {
            font.name = "AmblyoBye UI Font";
            font.hideFlags = HideFlags.HideAndDontSave;

            // Equal metrics for every system font: text sits on the same line on the headset and in the Editor, and the middle of
            // the line box matches the optical middle of capitals, digits and Han characters.
            FaceInfo face = font.faceInfo;
            float em = face.pointSize;
            face.ascentLine = em * 0.975f;
            face.descentLine = em * -0.225f;
            face.lineHeight = em * 1.36f;
            font.faceInfo = face;

            // Bold is synthesised from the distance field. The default extra spacing tears Chinese text apart.
            font.boldSpacing = 1.5f;
            NarrowQuotes(font, em);

            _primary = font;
            _ownsPrimary = true;
            Source = source + " (" + face.familyName + " " + face.styleName + ")";
            Debug.Log("[DynamicFontLoader] Using " + Source);
        }

        /// <summary>
        /// Chinese faces make curly quotes as wide as a Han character, which tears English apart: "Today ’ s". Chinese texts of
        /// the interface use corner brackets instead.
        /// </summary>
        private static void NarrowQuotes(TMP_FontAsset font, float em)
        {
            AddTo(font, Quotes);
            foreach (char c in Quotes)
            {
                if (!font.characterLookupTable.TryGetValue(c, out TMP_Character character) || character.glyph == null)
                {
                    continue;
                }

                GlyphMetrics metrics = character.glyph.metrics;
                if (metrics.horizontalAdvance > em * 0.7f)
                {
                    float side = em * 0.06f;
                    character.glyph.metrics = new GlyphMetrics(metrics.width, metrics.height, side, metrics.horizontalBearingY,
                        metrics.width + side * 2f);
                }
            }
        }

        private static void Discard(TMP_FontAsset font)
        {
            if (font != null)
            {
                UnityEngine.Object.DestroyImmediate(font);
            }
        }

        /// <summary>
        /// Collections hold several regional faces, in an order that differs between systems. Prefers the Simplified Chinese
        /// text face with a regular weight. Returns -1 when no face has the glyph.
        /// </summary>
        private static int PickFace(string path, char required)
        {
            int best = -1;
            int bestScore = int.MinValue;
            for (int i = 0; i < MaxFaces; i++)
            {
                if (FontEngine.LoadFontFace(path, SamplingSize, i) != FontEngineError.Success)
                {
                    break;
                }

                if (!FontEngine.TryGetGlyphIndex(required, out uint glyph) || glyph == 0u)
                {
                    continue;
                }

                FaceInfo face = FontEngine.GetFaceInfo();
                int score = ScoreFace(face.familyName ?? string.Empty, face.styleName ?? string.Empty);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            return best;
        }

        private static int ScoreFace(string family, string style)
        {
            int score = 0;
            if (HasWord(family, "SC") || HasWord(family, "GB") || HasWord(family, "CN") || Contains(family, "Hans") || Contains(family, "YaHei"))
            {
                score += 40;
            }

            if (HasWord(family, "JP") || HasWord(family, "KR") || HasWord(family, "TC") || HasWord(family, "HK"))
            {
                score -= 20;
            }

            if (Contains(family, "Mono"))
            {
                score -= 60;
            }

            if (family.StartsWith(".", StringComparison.Ordinal) || Contains(family, "Interface") || HasWord(family, "UI"))
            {
                score -= 10;
            }

            if (Contains(style, "Regular") || style == "W3" || Contains(style, "Normal"))
            {
                score += 10;
            }
            else if (Contains(style, "Medium"))
            {
                score += 8;
            }
            else if (Contains(style, "Thin") || Contains(style, "Light"))
            {
                score -= 5;
            }

            return score;
        }

        private static bool Contains(string text, string part)
        {
            return text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasWord(string text, string word)
        {
            return Array.IndexOf(text.Split(' ', '-'), word) >= 0;
        }

        private static bool FontEngineKnows(string family, string style)
        {
            // LoadFontFace by name is silent, TMP's own lookup logs every miss.
            return FontEngine.LoadFontFace(family, style, SamplingSize) == FontEngineError.Success;
        }

        private static bool FileExists(string path)
        {
            try
            {
                return File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string[] GetFontFiles()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.Android:
                    return new[]
                    {
                        "/system/fonts/NotoSansCJK-Regular.ttc", "/system/fonts/NotoSansSC-Regular.otf",
                        "/system/fonts/NotoSansHans-Regular.otf", "/system/fonts/DroidSansFallbackFull.ttf",
                        "/system/fonts/DroidSansFallback.ttf"
                    };
                case RuntimePlatform.OSXEditor:
                case RuntimePlatform.OSXPlayer:
                    return new[]
                    {
                        "/System/Library/Fonts/Hiragino Sans GB.ttc", "/System/Library/Fonts/STHeiti Medium.ttc",
                        "/System/Library/Fonts/AppleSDGothicNeo.ttc", "/System/Library/Fonts/Supplemental/Arial Unicode.ttf"
                    };
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.WindowsPlayer:
                    string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                    return new[]
                    {
                        Path.Combine(fonts, "msyh.ttc"), Path.Combine(fonts, "msyh.ttf"), Path.Combine(fonts, "simhei.ttf"),
                        Path.Combine(fonts, "simsun.ttc"), Path.Combine(fonts, "malgun.ttf")
                    };
                default:
                    return new[]
                    {
                        "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc", "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
                        "/usr/share/fonts/google-noto-cjk/NotoSansCJK-Regular.ttc"
                    };
            }
        }

        private static string[] GetFontFamilies()
        {
            return new[]
            {
                "Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC", "PingFang SC", "Hiragino Sans GB", "Heiti SC", "Microsoft YaHei",
                "Droid Sans Fallback", "Arial Unicode MS"
            };
        }

        private static TMP_FontAsset FindStaticFont()
        {
            try
            {
                foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                {
                    if (font.name.StartsWith("Inter", StringComparison.Ordinal))
                    {
                        return font;
                    }
                }

                TMP_FontAsset fallback = TMP_Settings.instance != null ? TMP_Settings.defaultFontAsset : null;
                return fallback != null ? fallback : Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DynamicFontLoader] No static font either: " + exception.Message);
                return null;
            }
        }

        private static void RegisterAsFallback()
        {
            try
            {
                if (TMP_Settings.instance == null)
                {
                    return;
                }

                // A new list: the original belongs to a project asset and is put back on quit.
                _originalFallbacks = TMP_Settings.fallbackFontAssets;
                var fallbacks = new List<TMP_FontAsset>(_originalFallbacks ?? new List<TMP_FontAsset>()) { _primary };
                TMP_Settings.fallbackFontAssets = fallbacks;
                _didRegister = true;

                // A file name with a rare glyph would otherwise log, and allocate, every time its row is bound.
                if (!TMP_Settings.warningsDisabled)
                {
                    _didSilence = SetWarningsDisabled(true);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DynamicFontLoader] TMP fallback was not registered: " + exception.Message);
            }
        }

        private static void TrySetFallbacks(List<TMP_FontAsset> fallbacks)
        {
            try
            {
                if (TMP_Settings.instance != null)
                {
                    TMP_Settings.fallbackFontAssets = fallbacks;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DynamicFontLoader] TMP fallback was not restored: " + exception.Message);
            }
        }

        private static bool SetWarningsDisabled(bool value)
        {
            try
            {
                FieldInfo field = typeof(TMP_Settings).GetField("m_warningsDisabled", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null || TMP_Settings.instance == null)
                {
                    return false;
                }

                field.SetValue(TMP_Settings.instance, value);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Array.Clear(Added, 0, Added.Length);
            Array.Clear(Queued, 0, Queued.Length);
            Requested.Clear();
            Pending.Clear();
            _primary = null;
            _originalFallbacks = null;
            _isLoaded = false;
            _ownsPrimary = false;
            _didRegister = false;
            _didSilence = false;
            _batchSize = 8;
            _framesToSkip = 0;
            HasCjk = false;
            Source = "not loaded";
        }
    }
}
