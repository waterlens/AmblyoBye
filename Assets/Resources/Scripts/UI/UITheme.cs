using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Colours, type scale and metrics of the VR interface. Every length is in design pixels.</summary>
    public static class UITheme
    {
        // Surfaces, from back to front. The glass is opaque: the treatment dims the movie for one eye, so whatever shines through a
        // panel looks different to each eye. In linear light even 1 % of a white picture arrives as grey 25 of 255.
        public static readonly Color CanvasGlass = Rgb(0x0B0F17);

        /// <summary>Only for the player bar, which floats in the dark room and never in front of the movie.</summary>
        public static readonly Color BarGlass = Rgb(0x141A26, 0.87f);

        /// <summary>Barely lighter than the glass (3 % white), for the few big blocks of a page. Opaque, so dialogs use it as well.</summary>
        public static readonly Color Card = Rgb(0x12161E);

        /// <summary>Base of popovers, menus and name bubbles.</summary>
        public static readonly Color Popover = Rgb(0x161B25);

        /// <summary>
        /// White as it looks over midnight. Pure white pulls the blue out of a surface when the app blends in linear space: 10 % turned
        /// the glass into a neutral grey. This tint gives the colours of the design, at a strength of 1.1 times the white of the design.
        /// </summary>
        public static readonly Color VeilTint = Rgb(0xD0DCF2);

        // Everything else is light laid over these surfaces. Nothing has an outline or a box of its own.
        public static readonly Color Hairline = Veil(VeilTint, 0.065f);
        public static readonly Color HoverVeil = Veil(VeilTint, 0.08f);
        public static readonly Color ActiveVeil = Veil(VeilTint, 0.11f);
        public static readonly Color PressVeil = Veil(VeilTint, 0.045f);

        // Glyphs, tracks and needles.
        public static readonly Color Glyph = Rgb(0xA6B0C0);
        public static readonly Color GlyphHover = Rgb(0xF8FAFC);
        public static readonly Color Track = Rgb(0x2A3241);
        public static readonly Color TrackFill = Rgb(0xD8DEE9);
        public static readonly Color Needle = Rgb(0xF8FAFC);

        // Opaque parts of controls.
        public static readonly Color SwitchOff = Rgb(0x1F242D);
        public static readonly Color Control = Rgb(0x171B23);
        public static readonly Color ControlDisabled = Rgb(0x12161E);

        // Blue is rare: the one primary button, the mark of the active page, switches that are on, the next episode, an active mode.
        public static readonly Color Accent = Rgb(0x38BDF8);
        public static readonly Color AccentFrom = Rgb(0x2563EB);
        public static readonly Color AccentDeep = Rgb(0x0EA5E9);
        public static readonly Color Success = Rgb(0x22C55E);
        public static readonly Color Warning = Rgb(0xF59E0B);
        public static readonly Color Danger = Rgb(0xEF4444);
        public static readonly Color DangerDeep = Rgb(0xDC2626);

        /// <summary>Red for words and glyphs on the dark surfaces.</summary>
        public static readonly Color DangerText = Rgb(0xF87171);

        // The identity of the two eyes. Never for anything else, and always next to the word for left or right.
        public static readonly Color EyeLeft = Rgb(0xFF9E8A);
        public static readonly Color EyeRight = Rgb(0x5CC8FF);

        // Text.
        public static readonly Color TextPrimary = Rgb(0xF1F5F9);
        public static readonly Color TextSecondary = Rgb(0x9FB0C3);
        public static readonly Color TextDisabled = Rgb(0x64748B);

        /// <summary>Placeholders and other words that stand back but must stay readable.</summary>
        public static readonly Color TextHint = Rgb(0x8A98AB);
        public static readonly Color TextOnAccent = Rgb(0x04121F);

        // Type scale.
        public const float NumberSize = 44f;
        public const float TitleSize = 30f;
        public const float HeadingSize = 26f;
        public const float BodySize = 22f;
        public const float SecondarySize = 20f;
        public const float SmallSize = 18f;

        // Spacing and radii.
        public const float HitMin = 50f;
        public const float Gap = 8f;
        public const float Pad = 16f;
        public const float PadLarge = 24f;
        public const float RadiusCanvas = 24f;
        public const float RadiusCard = 12f;
        public const float RadiusCardLarge = 16f;
        public const float RadiusControl = 10f;
        public const float RadiusSmall = 6f;
        public const float BorderWidth = 1f;
        public const float BorderWidthStrong = 2.5f;

        // Canvas geometry. The anchors of CinemaScreenController are measured in metres.
        public const float HudMetresPerPx = 0.0015625f;
        public const float PanelMetresPerPx = 0.0012f;
        public const float HaloDepthMetres = 0.02f;
        public const int HudOrder = 10;
        public const int ControlCenterOrder = 20;
        public const int ModalOrder = 40;
        public const int PopoverOrderOffset = 5;
        public const int TooltipOrderOffset = 8;
        public static readonly Vector2 HudSize = new Vector2(720f, 124f);
        public static readonly Vector2 ControlCenterSize = new Vector2(1360f, 840f);
        public static readonly Vector2 TabSize = new Vector2(1184f, 768f);
        public const float HeaderHeight = 72f;
        public const float RailWidth = 176f;
        public const float DialogWidth = 680f;

        // Motion, in seconds.
        public const float HoverSeconds = UIAnimator.HoverSeconds;
        public const float PanelSeconds = UIAnimator.PanelSeconds;
        public const float HoverScale = 1.02f;
        public const float PressScale = 0.98f;

        /// <summary>Group alpha of a disabled control. In linear space this looks like the 45 percent of the design.</summary>
        public const float DisabledAlpha = 0.22f;

        public static Color Rgb(int hex, float alpha = 1f)
        {
            return new Color(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, alpha);
        }

        /// <summary>Exact blend factor. For an opacity that was chosen by eye use <see cref="Veil"/> or <see cref="Shade"/>.</summary>
        public static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        /// <summary>
        /// Light colour laid over the dark surfaces of the interface. The app blends in linear space, where a white veil of 10
        /// percent looks three times as strong as in a design tool; this returns the colour that looks like the design.
        /// </summary>
        public static Color Veil(Color color, float opacity)
        {
            const float ground = 0.07f;
            float light = color.r * 0.21f + color.g * 0.72f + color.b * 0.07f;
            if (light <= ground + 0.02f)
            {
                return WithAlpha(color, opacity);
            }

            float from = ToLinear(ground);
            float alpha = (ToLinear(ground + (light - ground) * Mathf.Clamp01(opacity)) - from) / (ToLinear(light) - from);

            // Meshes store alpha in steps of 1/255, and the whole hover veil is four of them. The next full step with an equally darker
            // colour gives the same light without the rounding.
            float stored = Mathf.Max(1f, Mathf.Ceil(alpha * 255f - 0.01f)) / 255f;
            float k = alpha / stored;
            return new Color(ToGamma(ToLinear(color.r) * k), ToGamma(ToLinear(color.g) * k), ToGamma(ToLinear(color.b) * k), stored);
        }

        /// <summary>Black laid over anything, with the opacity as it looks in a design tool. See <see cref="Veil"/>.</summary>
        public static Color Shade(float opacity)
        {
            return new Color(0f, 0f, 0f, 1f - Mathf.Pow(1f - Mathf.Clamp01(opacity), 2.2f));
        }

        private static float ToLinear(float value)
        {
            return value <= 0.04045f ? value / 12.92f : Mathf.Pow((value + 0.055f) / 1.055f, 2.4f);
        }

        private static float ToGamma(float value)
        {
            return value <= 0.0031308f ? value * 12.92f : 1.055f * Mathf.Pow(value, 1f / 2.4f) - 0.055f;
        }

        public static Color ToneColor(ToastKind kind)
        {
            switch (kind)
            {
                case ToastKind.Success:
                    return Success;
                case ToastKind.Warning:
                    return Warning;
                case ToastKind.Error:
                    return Danger;
                default:
                    return Accent;
            }
        }

        public static UIIcon ToneIcon(ToastKind kind)
        {
            switch (kind)
            {
                case ToastKind.Success:
                    return UIIcon.CheckCircle;
                case ToastKind.Warning:
                    return UIIcon.Warning;
                case ToastKind.Error:
                    return UIIcon.Error;
                default:
                    return UIIcon.Info;
            }
        }
    }

    /// <summary>
    /// Number formatting for labels that change while something plays or is dragged. The Set* methods write through a shared
    /// char buffer and allocate nothing in a player. Digits get a fixed advance, so read-outs never jitter.
    /// </summary>
    public static class UIFormat
    {
        private const string MonoOpen = "<mspace=0.62em>";
        private const string MonoClose = "</mspace>";

        // Two clocks of three groups each, all wrapped in tags, leave more than 100 characters for a prefix and a unit.
        private static readonly char[] Buffer = new char[384];

        // What a label shows at the moment, so that setting the same number again does not rebuild its canvas.
        private static readonly Dictionary<int, ulong> Shown = new Dictionary<int, ulong>(64);

        /// <summary>"MM:SS", or "H:MM:SS" from one hour on.</summary>
        public static void SetClock(TMP_Text label, double seconds)
        {
            int length = AppendClock(0, seconds, seconds >= 3600.0);
            Apply(label, length);
        }

        /// <summary>"MM:SS / MM:SS"; both sides show hours when the duration needs them.</summary>
        public static void SetClockPair(TMP_Text label, double positionSec, double durationSec)
        {
            bool hours = durationSec >= 3600.0 || positionSec >= 3600.0;
            int length = AppendClock(0, positionSec, hours);
            length = AppendText(length, " / ");
            length = AppendClock(length, durationSec, hours);
            Apply(label, length);
        }

        /// <summary>Rounded whole percent, for example "65%".</summary>
        public static void SetPercent(TMP_Text label, float value01)
        {
            SetNumber(label, value01 * 100f, 0, "%");
        }

        /// <summary>Fixed decimals with an optional unit and prefix, for example "8.8 s" or "Selected 12".</summary>
        public static void SetNumber(TMP_Text label, float value, int decimals = 0, string unit = null, string prefix = null)
        {
            int length = AppendText(0, prefix);
            length = AppendNumber(length, value, decimals);
            length = AppendText(length, unit);
            Apply(label, length);
        }

        /// <summary>Allocating variant of <see cref="SetClock"/> for text that is composed once.</summary>
        public static string Clock(double seconds)
        {
            return new string(Buffer, 0, AppendClock(0, seconds, seconds >= 3600.0));
        }

        /// <summary>Wraps digits in the fixed-advance tag. Needs a label with rich text enabled.</summary>
        public static string Tabular(string digits)
        {
            return MonoOpen + digits + MonoClose;
        }

        /// <summary>Every other way of writing a label has to call this, or an equal number would be skipped later.</summary>
        internal static void Forget(TMP_Text label)
        {
            if (Shown.Count > 0)
            {
                Shown.Remove(label.GetInstanceID());
            }
        }

        private static void Apply(TMP_Text label, int length)
        {
            if (label == null)
            {
                return;
            }

            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < length; i++)
            {
                hash = unchecked((hash ^ Buffer[i]) * 1099511628211UL);
            }

            int id = label.GetInstanceID();
            if (Shown.TryGetValue(id, out ulong shown) && shown == hash)
            {
                return;
            }

            I18n.Unbind(label);
            Shown[id] = hash;
            if (!label.richText)
            {
                label.richText = true;
            }

            label.SetCharArray(Buffer, 0, length);
        }

        private static int AppendClock(int at, double seconds, bool withHours)
        {
            // Also catches NaN: an unprepared player reports no duration.
            long total = seconds > 0.0 && seconds < 360000000.0 ? (long)seconds : 0L;
            if (withHours)
            {
                at = AppendDigits(at, total / 3600L, 1);
                at = AppendText(at, ":");
                at = AppendDigits(at, total / 60L % 60L, 2);
            }
            else
            {
                at = AppendDigits(at, total / 60L, 2);
            }

            at = AppendText(at, ":");
            return AppendDigits(at, total % 60L, 2);
        }

        private static int AppendNumber(int at, float value, int decimals)
        {
            decimals = Mathf.Clamp(decimals, 0, 4);
            long scale = 1L;
            for (int i = 0; i < decimals; i++)
            {
                scale *= 10L;
            }

            double magnitude = float.IsNaN(value) || float.IsInfinity(value) ? 0.0 : Math.Abs((double)value);
            long scaled = (long)Math.Round(magnitude * scale, MidpointRounding.AwayFromZero);
            if (value < 0f && scaled != 0L)
            {
                at = AppendText(at, "-");
            }

            at = AppendDigits(at, scaled / scale, 1);
            if (decimals == 0)
            {
                return at;
            }

            at = AppendText(at, ".");
            return AppendDigits(at, scaled % scale, decimals);
        }

        private static int AppendDigits(int at, long value, int minDigits)
        {
            at = AppendText(at, MonoOpen);
            int digits = 1;
            for (long rest = value / 10L; rest > 0L; rest /= 10L)
            {
                digits++;
            }

            digits = Math.Max(digits, minDigits);
            for (int i = digits - 1; i >= 0; i--)
            {
                Buffer[at + i] = (char)('0' + (int)(value % 10L));
                value /= 10L;
            }

            return AppendText(at + digits, MonoClose);
        }

        private static int AppendText(int at, string text)
        {
            if (text == null)
            {
                return at;
            }

            // Leaves room for the widest number behind a long prefix.
            int length = Mathf.Clamp(text.Length, 0, Mathf.Max(0, Buffer.Length - 64 - at));
            text.CopyTo(0, Buffer, at, length);
            return at + length;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Shown.Clear();
        }
    }
}
