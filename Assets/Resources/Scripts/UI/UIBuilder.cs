using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Creates every element of the interface. Coordinates are design pixels (x, y, width, height), measured from the TOP-LEFT
    /// corner of the parent with y pointing DOWN. New objects take the layer of their parent.
    /// </summary>
    public static class UIBuilder
    {
        private const AdditionalCanvasShaderChannels CanvasChannels = AdditionalCanvasShaderChannels.TexCoord1
            | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

        // ---------------------------------------------------------------- Rects

        public static RectTransform CreateRect(Transform parent, string name, float x, float y, float width, float height)
        {
            RectTransform rect = NewRect(parent, name);
            Place(rect, x, y, width, height);
            return rect;
        }

        /// <summary>Fills the parent, minus the given margins.</summary>
        public static RectTransform CreateStretched(Transform parent, string name, float left = 0f, float top = 0f, float right = 0f,
            float bottom = 0f)
        {
            RectTransform rect = NewRect(parent, name);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
            return rect;
        }

        /// <summary>Moves and resizes a rect in the coordinate system described above. Works for any pivot.</summary>
        public static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            Vector2 pivot = rect.pivot;
            rect.anchoredPosition = new Vector2(x + width * pivot.x, -y - height * (1f - pivot.y));
        }

        // ---------------------------------------------------------------- Canvases

        /// <summary>
        /// World-space canvas below an anchor that is measured in metres. Text and shapes are laid out in design pixels.
        /// </summary>
        /// <param name="pivot">The point of the canvas that sits on the anchor, for example (0.5, 1) for the top centre.</param>
        public static RectTransform CreateWorldCanvas(Transform anchor, string name, Vector2 sizePx, float metresPerPx, int sortingOrder,
            Vector2 pivot, bool interactive = true)
        {
            RectTransform rect = NewRect(anchor, name);
            Canvas canvas = AddCanvas(rect, interactive);
            canvas.renderMode = RenderMode.WorldSpace;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = pivot;
            rect.sizeDelta = sizePx;
            rect.localScale = Vector3.one * metresPerPx;
            rect.localPosition = Vector3.zero;
            rect.localRotation = Quaternion.identity;
            rect.gameObject.AddComponent<UICanvasOrder>().SetAbsolute(sortingOrder);
            UIRuntime.RequestCamera(canvas);
            return rect;
        }

        /// <summary>
        /// Canvas inside another one. Separates content that changes often from content that does not, or lifts it above its
        /// neighbours. The order is relative to the surrounding canvas and survives hiding and moving.
        /// </summary>
        public static RectTransform CreateNestedCanvas(Transform parent, string name, float x, float y, float width, float height,
            int orderOffset = 1, bool interactive = true)
        {
            RectTransform rect = CreateRect(parent, name, x, y, width, height);
            AddCanvas(rect, interactive);
            rect.gameObject.AddComponent<UICanvasOrder>().SetRelative(orderOffset);
            return rect;
        }

        // ---------------------------------------------------------------- Surfaces

        public static UISurface CreateSurface(Transform parent, string name, float x, float y, float width, float height, Color fill,
            float radius = UITheme.RadiusCard)
        {
            var surface = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<UISurface>();
            surface.raycastTarget = false;
            surface.Radius = radius;
            surface.SetFill(fill);
            return surface;
        }

        /// <summary>
        /// Background of a floating panel: opaque glass, a hairline and a soft shadow two centimetres behind it. It catches
        /// the pointer, so clicks between controls never reach the movie, and sticks over the panel never move the player.
        /// </summary>
        public static UISurface CreateGlass(Transform parent, string name, float x, float y, float width, float height,
            float radius = UITheme.RadiusCanvas, bool halo = true)
        {
            if (halo)
            {
                CreateHalo(parent, name + "Halo", x, y, width, height, radius);
            }

            UISurface glass = CreateSurface(parent, name, x, y, width, height, UITheme.CanvasGlass, radius);
            glass.SetBorder(UITheme.Hairline);
            glass.raycastTarget = true;
            glass.gameObject.AddComponent<UIScrollSink>();
            return glass;
        }

        /// <summary>Soft shadow for anything that floats. Give it the rect of the panel and create it before the panel.</summary>
        public static UISurface CreateHalo(Transform parent, string name, float x, float y, float width, float height,
            float radius = UITheme.RadiusCanvas, float spread = 70f, float strength = 0.80f)
        {
            UISurface halo = CreateSurface(parent, name, x, y + 10f, width, height, Color.clear, radius);
            halo.SetGlow(UITheme.Shade(strength), spread);
            float metresPerPx = Mathf.Max(Mathf.Abs(parent.lossyScale.z), 0.0001f);
            Vector3 position = halo.rectTransform.localPosition;
            position.z = UITheme.HaloDepthMetres / metresPerPx;
            halo.rectTransform.localPosition = position;
            return halo;
        }

        public static UISurface CreateCard(Transform parent, string name, float x, float y, float width, float height,
            float radius = UITheme.RadiusCard)
        {
            return CreateSurface(parent, name, x, y, width, height, UITheme.Card, radius);
        }

        /// <summary>Invisible since the quiet look: space does the grouping. Set a fill only where something must be covered.</summary>
        public static UISurface CreateInset(Transform parent, string name, float x, float y, float width, float height,
            float radius = UITheme.RadiusCard)
        {
            return CreateSurface(parent, name, x, y, width, height, Color.clear, radius);
        }

        /// <summary>Thin line. Vertical when the height is larger than the width.</summary>
        public static UISurface CreateDivider(Transform parent, string name, float x, float y, float width, float height = 1f)
        {
            return CreateSurface(parent, name, x, y, width, height, UITheme.Hairline, 0f);
        }

        public static UIDashes CreateDashedFrame(Transform parent, string name, float x, float y, float width, float height, Color color,
            float radius = UITheme.RadiusCard)
        {
            return CreateDashes(parent, name, x, y, width, height, color, radius, true);
        }

        public static UIDashes CreateDashedLine(Transform parent, string name, float x, float y, float width, Color color, float thickness = 2f)
        {
            UIDashes dashes = CreateDashes(parent, name, x, y - thickness * 0.5f, width, thickness, color, 0f, false);
            dashes.Thickness = thickness;
            return dashes;
        }

        // ---------------------------------------------------------------- Text, icons, pictures

        /// <summary>Localized single-line label. The text is centred vertically in its rect and gets an ellipsis when it is too long.</summary>
        public static TextMeshProUGUI CreateLabel(Transform parent, string name, float x, float y, float width, float height, LocText text,
            float size = UITheme.BodySize, Color? color = null, TextAlignmentOptions alignment = TextAlignmentOptions.Left, bool bold = false)
        {
            TextMeshProUGUI label = NewLabel(parent, name, x, y, width, height, size, color, alignment, bold);
            I18n.Bind(label, text);
            return label;
        }

        /// <summary>Label for text that is not translated. Tags are not interpreted, so file names are safe.</summary>
        public static TextMeshProUGUI CreateLabel(Transform parent, string name, float x, float y, float width, float height, string text,
            float size = UITheme.BodySize, Color? color = null, TextAlignmentOptions alignment = TextAlignmentOptions.Left, bool bold = false)
        {
            TextMeshProUGUI label = NewLabel(parent, name, x, y, width, height, size, color, alignment, bold);
            SetPlainText(label, text);
            return label;
        }

        /// <summary>Wraps over several lines and starts at the top of its rect.</summary>
        public static TextMeshProUGUI MakeParagraph(TextMeshProUGUI label)
        {
            label.textWrappingMode = TextWrappingModes.Normal;
            label.alignment = TextAlignmentOptions.TopLeft;
            return label;
        }

        /// <summary>Shows a dynamic text. Ends the localization of the label. Equal text costs nothing.</summary>
        public static void SetPlainText(TMP_Text label, string text)
        {
            if (label == null)
            {
                return;
            }

            I18n.Unbind(label);
            UIFormat.Forget(label);
            text ??= string.Empty;
            DynamicFontLoader.RequestGlyphs(text);
            if (label.richText)
            {
                label.richText = false;
            }

            label.text = text;
        }

        /// <summary>Width of the current text in design pixels.</summary>
        public static float MeasureWidth(TMP_Text label)
        {
            DynamicFontLoader.FlushRequested();
            return label == null ? 0f : label.GetPreferredValues().x;
        }

        public static Image CreateIcon(Transform parent, string name, float x, float y, float size, UIIcon icon, Color? color = null)
        {
            var image = CreateRect(parent, name, x, y, size, size).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = color ?? UITheme.TextPrimary;
            SetIcon(image, icon);
            return image;
        }

        public static void SetIcon(Image image, UIIcon icon)
        {
            if (image != null)
            {
                Sprite sprite = UIAssets.GetIcon(icon);
                image.sprite = sprite;
                image.enabled = sprite != null;
            }
        }

        /// <summary>The product mark. The width is one and a half times the height.</summary>
        public static Image CreateLogo(Transform parent, string name, float x, float y, float height)
        {
            var image = CreateRect(parent, name, x, y, height * UIAssets.LogoWidth / UIAssets.LogoHeight, height).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.sprite = UIAssets.Logo;
            image.enabled = image.sprite != null;
            return image;
        }

        /// <summary>Texture with rounded corners, cropped to the shape of the rect.</summary>
        public static UIRoundedImage CreateImage(Transform parent, string name, float x, float y, float width, float height, Texture texture,
            float radius = UITheme.RadiusCard)
        {
            var image = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<UIRoundedImage>();
            image.raycastTarget = false;
            image.Radius = radius;
            image.Texture = texture;
            return image;
        }

        /// <summary>Plain RawImage, for textures that bring their own material.</summary>
        public static RawImage CreateRawImage(Transform parent, string name, float x, float y, float width, float height, Texture texture = null,
            Material material = null)
        {
            var image = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = texture;
            if (material != null)
            {
                image.material = material;
            }

            return image;
        }

        // ---------------------------------------------------------------- Buttons

        public static UIButton CreateButton(Transform parent, string name, float x, float y, float width, float height, LocText text,
            Action onClick, UIButtonStyle style = UIButtonStyle.Secondary, UIIcon icon = UIIcon.None, float iconSize = 26f)
        {
            UIButton button = UIButton.Create(CreateRect(parent, name, x, y, width, height), style, iconSize, true, true);
            button.SetIcon(icon);
            button.SetText(text);
            button.Clicked += onClick;
            return button;
        }

        /// <summary>The tooltip is the spoken name of the icon; every icon button should have one.</summary>
        public static UIButton CreateIconButton(Transform parent, string name, float x, float y, float width, float height, UIIcon icon,
            LocText tooltip, Action onClick, UIButtonStyle style = UIButtonStyle.Secondary, float iconSize = 26f)
        {
            UIButton button = UIButton.Create(CreateRect(parent, name, x, y, width, height), style, iconSize, false, true);
            button.SetIcon(icon);
            button.SetTooltip(tooltip);
            button.Clicked += onClick;
            return button;
        }

        /// <summary>Bare glyph in a larger click area: x, y, width and height are what reacts, at least 50 px.</summary>
        /// <param name="veil">Soft disc behind the glyph on hover. False for the player bar, where only the glyph lights up; with
        /// IsSelected it then turns blue, for an active mode.</param>
        public static UIButton CreateGlyphButton(Transform parent, string name, float x, float y, float width, float height, UIIcon icon,
            float glyphSize, LocText tooltip, Action onClick, bool veil = true)
        {
            UIButton button = UIButton.Create(CreateRect(parent, name, x, y, width, height), UIButtonStyle.Ghost, glyphSize, false, true, veil);
            button.SetIcon(icon);
            button.SetTooltip(tooltip);
            button.Clicked += onClick;
            return button;
        }

        /// <summary>Clickable surface without own content, for list rows and cards. Put labels and pictures into its Content.</summary>
        public static UIButton CreateSurfaceButton(Transform parent, string name, float x, float y, float width, float height, Action onClick,
            UIButtonStyle style = UIButtonStyle.Card)
        {
            UIButton button = UIButton.Create(CreateRect(parent, name, x, y, width, height), style, 0f, false, false);
            button.Clicked += onClick;
            return button;
        }

        // ---------------------------------------------------------------- Choices

        /// <summary>One of several options as plain words, the active one on a faint sliding pill. Pass -1 to select none.</summary>
        /// <param name="widths">Optional width of every segment; the default is equal widths.</param>
        public static UISelector CreateSegmented(Transform parent, string name, float x, float y, float width, float height, LocText[] options,
            int selected, Action<int> onChanged, UIIcon[] icons = null, float[] widths = null, float textSize = UITheme.SecondarySize)
        {
            return UISelector.CreateSegmented(CreateRect(parent, name, x, y, width, height), options, icons, widths, selected, onChanged, textSize);
        }

        /// <summary>Vertical navigation: icon, text and a sliding blue mark at the active page. Height is count x pitch.</summary>
        public static UISelector CreateNavRail(Transform parent, string name, float x, float y, float width, float itemHeight, float pitch,
            LocText[] labels, UIIcon[] icons, int selected, Action<int> onChanged)
        {
            return UISelector.CreateRail(CreateRect(parent, name, x, y, width, pitch * labels.Length), itemHeight, pitch, labels, icons, selected,
                onChanged);
        }

        /// <summary>Narrow vertical choice without a track, for example the initial-letter index.</summary>
        public static UISelector CreateIndexStrip(Transform parent, string name, float x, float y, float width, float height, LocText[] options,
            int selected, Action<int> onChanged)
        {
            return UISelector.CreateStrip(CreateRect(parent, name, x, y, width, height), options, selected, onChanged);
        }

        /// <summary>46 x 26 switch with a 76 x 50 px hit area.</summary>
        public static UISwitch CreateSwitch(Transform parent, string name, float x, float y, bool value, Action<bool> onChanged)
        {
            return UISwitch.Create(CreateRect(parent, name, x, y, UISwitch.Width, UISwitch.Height), value, onChanged);
        }

        /// <summary>Title, optional hint and switch. The whole row can be clicked.</summary>
        public static UISwitch CreateSwitchRow(Transform parent, string name, float x, float y, float width, float height, LocText title,
            LocText hint, bool value, Action<bool> onChanged)
        {
            return UISwitch.CreateRow(CreateRect(parent, name, x, y, width, height), title, hint, value, onChanged);
        }

        // ---------------------------------------------------------------- Values

        /// <summary>Bare slider. The rect is the hit area; make it at least 48 high.</summary>
        public static UISlider CreateSlider(Transform parent, string name, float x, float y, float width, float height, UISliderSpec spec)
        {
            return UISlider.Create(CreateRect(parent, name, x, y, width, height), spec);
        }

        /// <summary>Label, minus, track, plus and read-out in one row.</summary>
        /// <param name="labelWidth">Space for the text at the left. 0 leaves it out.</param>
        /// <param name="valueWidth">Space for the number at the right. 0 leaves it out.</param>
        public static UIStepperSlider CreateStepperSlider(Transform parent, string name, float x, float y, float width, float height, LocText label,
            UISliderSpec spec, float labelWidth = 176f, float valueWidth = 72f)
        {
            return UIStepperSlider.Create(CreateRect(parent, name, x, y, width, height), label, spec, labelWidth, valueWidth);
        }

        public static UIProgressBar CreateProgressBar(Transform parent, string name, float x, float y, float width, float height, float value = 0f,
            Color? color = null)
        {
            return UIProgressBar.Create(CreateRect(parent, name, x, y, width, height), value, color ?? UITheme.TrackFill);
        }

        /// <summary>Circular progress, for countdowns. The rect is square.</summary>
        public static UIRing CreateRing(Transform parent, string name, float x, float y, float size, float thickness, float value, Color? color = null)
        {
            var ring = CreateRect(parent, name, x, y, size, size).gameObject.AddComponent<UIRing>();
            ring.raycastTarget = false;
            ring.Thickness = thickness;
            ring.Value = value;
            ring.color = color ?? UITheme.TrackFill;
            return ring;
        }

        /// <summary>Two eyes in one thin line: left share, needle, right share and a centre notch. The rect is the room around it. Display only.</summary>
        public static UIBalanceBar CreateBalanceBar(Transform parent, string name, float x, float y, float width, float height, float leftShare)
        {
            return UIBalanceBar.Create(CreateRect(parent, name, x, y, width, height), leftShare);
        }

        /// <summary>Small pill with optional icon. Width 0 fits the text.</summary>
        public static UIBadge CreateBadge(Transform parent, string name, float x, float y, float width, float height, LocText text,
            Color? fill = null, Color? textColor = null, UIIcon icon = UIIcon.None, bool bold = false)
        {
            UIBadge badge = UIBadge.Create(CreateRect(parent, name, x, y, width, height), fill, textColor, icon, bold);
            badge.SetText(text);
            return badge;
        }

        // ---------------------------------------------------------------- Input, popovers, lists

        public static UITextField CreateTextField(Transform parent, string name, float x, float y, float width, float height, LocText placeholder,
            Action<string> onChanged = null, Action<string> onSubmit = null, UIIcon icon = UIIcon.None, int maxLength = 0)
        {
            return UITextField.Create(CreateRect(parent, name, x, y, width, height), placeholder, onChanged, onSubmit, icon, maxLength);
        }

        /// <summary>Floating panel that opens next to a control and closes on a click outside.</summary>
        /// <param name="canvas">A canvas root, or any rect in it. The popover is positioned by the control it opens at.</param>
        public static UIPopover CreatePopover(Transform canvas, string name, float width, float height)
        {
            return UIPopover.Create(canvas, name, width, height);
        }

        /// <summary>Popover with one line per option and a check mark at the active one.</summary>
        public static UIMenu CreateMenu(Transform canvas, string name, float width, Action<int> onChosen)
        {
            return UIMenu.Create(canvas, name, width, onChosen);
        }

        /// <summary>Scrolls content of any kind. For long lists of equal rows use VirtualScrollList.</summary>
        public static UIScrollView CreateScrollView(Transform parent, string name, float x, float y, float width, float height,
            float contentHeight)
        {
            return UIScrollView.Create(CreateRect(parent, name, x, y, width, height), contentHeight);
        }

        /// <summary>Invisible area that takes the pointer without drawing anything.</summary>
        public static NonDrawingGraphic CreateHitArea(Transform parent, string name, float x, float y, float width, float height)
        {
            return CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<NonDrawingGraphic>();
        }

        /// <summary>Invisible area with hover events. Hovering a child counts as well.</summary>
        public static UIHoverSensor CreateHoverArea(Transform parent, string name, float x, float y, float width, float height)
        {
            return CreateHitArea(parent, name, x, y, width, height).gameObject.AddComponent<UIHoverSensor>();
        }

        // ---------------------------------------------------------------- Internals

        internal static RectTransform NewRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            if (parent != null)
            {
                go.layer = parent.gameObject.layer;
            }

            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        internal static Canvas AddCanvas(RectTransform rect, bool interactive)
        {
            var canvas = rect.gameObject.AddComponent<Canvas>();

            // TextMeshPro reads its distance-field scale from these channels.
            canvas.additionalShaderChannels = CanvasChannels;

            // Otherwise the canvas converts colours to linear space with 8 bits, which merges the dark surface tones.
            canvas.vertexColorAlwaysGammaSpace = true;
            if (interactive)
            {
                rect.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>().ignoreReversedGraphics = true;
            }

            return canvas;
        }

        private static UIDashes CreateDashes(Transform parent, string name, float x, float y, float width, float height, Color color, float radius,
            bool isFrame)
        {
            var dashes = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<UIDashes>();
            dashes.raycastTarget = false;
            dashes.color = color;
            dashes.Radius = radius;
            dashes.IsFrame = isFrame;
            return dashes;
        }

        private static TextMeshProUGUI NewLabel(Transform parent, string name, float x, float y, float width, float height, float size,
            Color? color, TextAlignmentOptions alignment, bool bold)
        {
            // TMP drops a line that is higher than its rect. Growing around the middle keeps the text where it was asked for.
            float needed = size * 1.4f;
            if (height < needed)
            {
                y -= (needed - height) * 0.5f;
                height = needed;
            }

            var label = CreateRect(parent, name, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset font = DynamicFontLoader.Primary;
            if (font != null)
            {
                label.font = font;
            }

            label.raycastTarget = false;
            label.fontSize = size;
            label.color = color ?? UITheme.TextPrimary;
            label.alignment = alignment;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.parseCtrlCharacters = false;

            // Labels would otherwise compare their world scale in every frame.
            label.isTextObjectScaleStatic = true;
            return label;
        }
    }

    /// <summary>
    /// Keeps the sorting order of a kit canvas. Unity drops overrideSorting when it is set on an inactive object, and an absolute
    /// order would be wrong as soon as the surrounding canvas gets another one.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class UICanvasOrder : MonoBehaviour
    {
        private static readonly List<Canvas> Found = new List<Canvas>(8);

        private Canvas _canvas;
        private int _order;
        private bool _isRelative;

        public void SetAbsolute(int order)
        {
            _order = order;
            _isRelative = false;
            Apply();
        }

        public void SetRelative(int offset)
        {
            _order = offset;
            _isRelative = true;
            Apply();
        }

        private void OnEnable()
        {
            Apply();
        }

        // Parents are enabled first, but an ancestor may correct its own order only now.
        private void Start()
        {
            Apply();
        }

        private void OnTransformParentChanged()
        {
            Apply();
        }

        private void Apply()
        {
            if (_canvas == null && !TryGetComponent(out _canvas))
            {
                return;
            }

            int order = _isRelative ? GetSurroundingOrder() + _order : _order;
            if (!_canvas.isRootCanvas)
            {
                _canvas.overrideSorting = true;
            }

            _canvas.sortingOrder = order;
        }

        private int GetSurroundingOrder()
        {
            Found.Clear();
            if (transform.parent != null)
            {
                transform.parent.GetComponentsInParent(true, Found);
            }

            // The nearest canvas with its own order decides.
            int order = 0;
            for (int i = 0; i < Found.Count; i++)
            {
                if (Found[i].overrideSorting || i == Found.Count - 1)
                {
                    order = Found[i].sortingOrder;
                    break;
                }
            }

            Found.Clear();
            return order;
        }
    }
}
