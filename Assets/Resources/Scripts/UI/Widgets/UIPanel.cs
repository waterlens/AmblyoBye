using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Opens and closes a panel: fade plus a slight growth, then deactivation, so a closed panel costs nothing. Input is blocked
    /// as soon as closing starts.
    /// </summary>
    public sealed class UIPanel : MonoBehaviour, IUILayout
    {
        private const float ClosedScale = 0.96f;

        private readonly List<TrackedDeviceGraphicRaycaster> _raycasters = new List<TrackedDeviceGraphicRaycaster>();
        private CanvasGroup _group;
        private float _openScale = 1f;
        private bool _scales = true;

        public event Action<bool> OpenChanged;

        public bool IsOpen { get; private set; }

        /// <summary>Adds the behaviour to a canvas or rect. Its current local scale counts as the open scale.</summary>
        /// <param name="startsOpen">False hides the object at once.</param>
        /// <param name="scales">False fades only.</param>
        public static UIPanel Attach(RectTransform target, bool startsOpen = false, bool scales = true)
        {
            if (!target.TryGetComponent(out UIPanel panel))
            {
                panel = target.gameObject.AddComponent<UIPanel>();
            }

            if (!target.TryGetComponent(out panel._group))
            {
                panel._group = target.gameObject.AddComponent<CanvasGroup>();
            }

            panel._openScale = target.localScale.x;
            panel._scales = scales;
            panel.IsOpen = startsOpen;
            panel._group.alpha = startsOpen ? 1f : 0f;
            target.gameObject.SetActive(startsOpen);
            return panel;
        }

        public void Open(float seconds = UIAnimator.PanelSeconds)
        {
            if (IsOpen)
            {
                return;
            }

            IsOpen = true;
            if (!gameObject.activeSelf)
            {
                _group.alpha = 0f;
                if (_scales)
                {
                    transform.localScale = Vector3.one * (_openScale * ClosedScale);
                }

                gameObject.SetActive(true);
            }

            SetInput(true);
            UIAnimator.Alpha(_group, 1f, seconds);
            if (_scales)
            {
                UIAnimator.Scale(transform, _openScale, seconds);
            }

            OpenChanged?.Invoke(true);
        }

        public void Close(float seconds = UIAnimator.PanelSeconds)
        {
            if (!IsOpen)
            {
                return;
            }

            IsOpen = false;
            SetInput(false);
            if (isActiveAndEnabled)
            {
                UIAnimator.Alpha(_group, 0f, seconds, 0f, Deactivate);
                if (_scales)
                {
                    UIAnimator.Scale(transform, _openScale * ClosedScale, seconds);
                }
            }
            else
            {
                Deactivate();
            }

            OpenChanged?.Invoke(false);
        }

        public void SetOpen(bool open)
        {
            if (open)
            {
                Open();
            }
            else
            {
                Close();
            }
        }

        void IUILayout.Relayout()
        {
            Deactivate();
        }

        private void Deactivate()
        {
            if (IsOpen)
            {
                return;
            }

            _group.alpha = 0f;
            gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            // Hidden together with its parent while it was closing. Unity refuses to deactivate an object inside of its own
            // activation, so this waits for the end of the frame.
            if (_group != null && !IsOpen)
            {
                UIRuntime.RequestLayout(this);
            }
        }

        private void SetInput(bool isOn)
        {
            _group.blocksRaycasts = isOn;

            // Raycasts stop climbing at a canvas with its own order, so a group above does not block the lists inside.
            GetComponentsInChildren(true, _raycasters);
            for (int i = 0; i < _raycasters.Count; i++)
            {
                _raycasters[i].enabled = isOn;
            }
        }

        private void OnDisable()
        {
            // A parent was hidden in the middle of a transition.
            if (_group == null)
            {
                return;
            }

            UIAnimator.Stop(_group);
            UIAnimator.Stop(transform);
            _group.alpha = IsOpen ? 1f : 0f;
            if (_scales)
            {
                transform.localScale = Vector3.one * _openScale;
            }
        }
    }

    public enum UIPopoverSide
    {
        Above = 0,
        Below = 1
    }

    /// <summary>Floating panel next to a control. Opens above lists and closes on a click anywhere else.</summary>
    public sealed class UIPopover : MonoBehaviour
    {
        private const float Gap = 12f;

        private RectTransform _rect;
        private UIPanel _panel;

        public event Action<bool> OpenChanged;

        /// <summary>Parent for the content, with the size that was given to the factory.</summary>
        public RectTransform Content { get; private set; }

        public bool IsOpen => _panel.IsOpen;

        /// <summary>Opens centred above or below a control of the same canvas.</summary>
        public void Open(RectTransform anchor, UIPopoverSide side = UIPopoverSide.Above)
        {
            if (anchor != null)
            {
                PlaceAt(anchor, side);
            }

            _panel.Open();
        }

        public void Close()
        {
            _panel.Close();
        }

        public void Toggle(RectTransform anchor, UIPopoverSide side = UIPopoverSide.Above)
        {
            if (IsOpen)
            {
                Close();
            }
            else
            {
                Open(anchor, side);
            }
        }

        public void SetSize(float width, float height)
        {
            _rect.sizeDelta = new Vector2(width, height);
        }

        internal static UIPopover Create(Transform canvas, string name, float width, float height)
        {
            RectTransform rect = UIBuilder.CreateNestedCanvas(canvas, name, 0f, 0f, width, height, UITheme.PopoverOrderOffset);
            var popover = rect.gameObject.AddComponent<UIPopover>();
            popover._rect = rect;

            // Much larger than any panel: the next click anywhere near the interface closes the popover.
            NonDrawingGraphic outside = UIBuilder.CreateHitArea(rect, name + "Outside", -2000f, -2000f, 4000f, 4000f);
            outside.gameObject.AddComponent<OutsideClick>().Owner = popover;

            RectTransform frame = UIBuilder.CreateStretched(rect, "Frame");
            var glass = frame.gameObject.AddComponent<UISurface>();
            glass.Radius = UITheme.RadiusCardLarge;
            // Opaque: white text behind it would show as a ghost.
            glass.SetFill(UITheme.Popover).SetBorder(UITheme.Hairline).SetGlow(UITheme.Shade(0.75f), 36f);
            glass.raycastTarget = true;
            frame.gameObject.AddComponent<UIScrollSink>();
            popover.Content = UIBuilder.CreateStretched(frame, "Content");

            popover._panel = UIPanel.Attach(rect);
            popover._panel.OpenChanged += popover.RaiseOpenChanged;
            return popover;
        }

        private void RaiseOpenChanged(bool isOpen)
        {
            OpenChanged?.Invoke(isOpen);
        }

        private void PlaceAt(RectTransform anchor, UIPopoverSide side)
        {
            var parent = (RectTransform)_rect.parent;
            Rect area = anchor.rect;
            Vector3 top = parent.InverseTransformPoint(anchor.TransformPoint(new Vector3(area.center.x, area.yMax)));
            Vector3 bottom = parent.InverseTransformPoint(anchor.TransformPoint(new Vector3(area.center.x, area.yMin)));
            Rect bounds = parent.rect;
            Vector2 size = _rect.sizeDelta;

            // Stay within the panel horizontally; vertically it may stand out, nothing clips there.
            float center = Mathf.Clamp(top.x, bounds.xMin + size.x * 0.5f, Mathf.Max(bounds.xMax - size.x * 0.5f, bounds.xMin + size.x * 0.5f));
            float x = center - size.x * 0.5f - bounds.xMin;
            float y = side == UIPopoverSide.Above ? bounds.yMax - top.y - Gap - size.y : bounds.yMax - bottom.y + Gap;
            UIBuilder.Place(_rect, x, y, size.x, size.y);
        }

        [AddComponentMenu("")]
        private sealed class OutsideClick : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IScrollHandler
        {
            public UIPopover Owner;

            // Without this, XRI gives the press to the first parent that wants it and then drops the click.
            public void OnPointerDown(PointerEventData eventData)
            {
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                Owner.Close();
            }

            public void OnScroll(PointerEventData eventData)
            {
            }
        }
    }

    /// <summary>One line of a <see cref="UIMenu"/>.</summary>
    public struct UIMenuItem
    {
        public LocText Text;

        /// <summary>Used instead of Text when set, for names that are not translated.</summary>
        public string PlainText;
        public UIIcon Icon;
        public bool IsDisabled;

        public UIMenuItem(LocText text, UIIcon icon = UIIcon.None)
        {
            Text = text;
            PlainText = null;
            Icon = icon;
            IsDisabled = false;
        }

        public UIMenuItem(string plainText, UIIcon icon = UIIcon.None)
        {
            Text = default;
            PlainText = plainText;
            Icon = icon;
            IsDisabled = false;
        }
    }

    /// <summary>Popover with a list of options.</summary>
    public sealed class UIMenu : MonoBehaviour
    {
        private const float RowHeight = 52f;
        private const float Pad = 8f;

        private readonly List<UIButton> _rows = new List<UIButton>();
        private readonly List<Image> _checks = new List<Image>();
        private Action<int> _onChosen;
        private float _width;
        private int _count;
        private int _selected = -1;

        public UIPopover Popover { get; private set; }

        public bool IsOpen => Popover.IsOpen;

        /// <summary>Marks the active option. -1 for a menu of commands.</summary>
        public int SelectedIndex
        {
            get => _selected;
            set
            {
                _selected = value;
                for (int i = 0; i < _rows.Count; i++)
                {
                    _rows[i].IsSelected = i == value;
                    _checks[i].enabled = i == value;
                }
            }
        }

        /// <summary>Replaces the options. Rows are reused.</summary>
        public void SetItems(IReadOnlyList<UIMenuItem> items)
        {
            _count = items.Count;
            for (int i = 0; i < _count; i++)
            {
                if (i == _rows.Count)
                {
                    AddRow(i);
                }

                UIMenuItem item = items[i];
                UIButton row = _rows[i];
                row.gameObject.SetActive(true);
                row.Interactable = !item.IsDisabled;
                row.SetIcon(item.Icon);
                if (item.PlainText != null)
                {
                    row.SetText(item.PlainText);
                }
                else
                {
                    row.SetText(item.Text);
                }
            }

            for (int i = _count; i < _rows.Count; i++)
            {
                _rows[i].gameObject.SetActive(false);
            }

            Popover.SetSize(_width, Pad * 2f + RowHeight * Mathf.Max(_count, 1));
            SelectedIndex = _selected;
        }

        public void Open(RectTransform anchor, UIPopoverSide side = UIPopoverSide.Above)
        {
            Popover.Open(anchor, side);
        }

        public void Toggle(RectTransform anchor, UIPopoverSide side = UIPopoverSide.Above)
        {
            Popover.Toggle(anchor, side);
        }

        public void Close()
        {
            Popover.Close();
        }

        internal static UIMenu Create(Transform canvas, string name, float width, Action<int> onChosen)
        {
            UIPopover popover = UIPopover.Create(canvas, name, width, Pad * 2f + RowHeight);
            var menu = popover.gameObject.AddComponent<UIMenu>();
            menu.Popover = popover;
            menu._onChosen = onChosen;
            menu._width = width;
            return menu;
        }

        private void AddRow(int index)
        {
            RectTransform rect = UIBuilder.CreateRect(Popover.Content, Popover.name + index, Pad, Pad + index * RowHeight, _width - Pad * 2f,
                RowHeight - 2f);
            UIButton row = UIButton.Create(rect, UIButtonStyle.Ghost, 24f, true, true).AlignLeft();
            row.Clicked += () => Choose(index);
            _rows.Add(row);
            _checks.Add(UIBuilder.CreateIcon(row.Content, "Check", _width - Pad * 2f - 36f, (RowHeight - 24f) * 0.5f, 22f, UIIcon.Check, UITheme.GlyphHover));
            _checks[index].enabled = false;
        }

        private void Choose(int index)
        {
            Popover.Close();
            _onChosen?.Invoke(index);
        }
    }

    /// <summary>Name bubble above an icon button. One bubble per canvas is shared by all of its buttons.</summary>
    [AddComponentMenu("")]
    internal sealed class UITooltip : MonoBehaviour, IUITickable, IUILayout
    {
        private const float Delay = 0.35f;
        private const float BubbleHeight = 40f;

        private UIInteractable _source;
        private LocText _text;
        private Bubble _bubble;
        private float _wait;
        private bool _isShown;

        public static void Attach(UIInteractable source, LocText text)
        {
            if (!source.TryGetComponent(out UITooltip tooltip))
            {
                tooltip = source.gameObject.AddComponent<UITooltip>();
                tooltip._source = source;
                source.HoverChanged += tooltip.OnHoverChanged;
            }

            tooltip._text = text;
        }

        bool IUITickable.Tick(float deltaTime)
        {
            if (!_source.IsHovered)
            {
                return false;
            }

            _wait -= deltaTime;
            if (_wait > 0f)
            {
                return true;
            }

            Show();
            return false;
        }

        void IUILayout.Relayout()
        {
            if (_isShown)
            {
                PlaceBubble();
            }
        }

        private void OnHoverChanged(bool isHovered)
        {
            if (isHovered)
            {
                _wait = Delay;
                UIAnimator.Add(this);
            }
            else
            {
                UIAnimator.Remove(this);
                Hide();
            }
        }

        private void Show()
        {
            if (string.IsNullOrEmpty(_text.Value))
            {
                return;
            }

            Transform root = FindPanelRoot();
            if (root == null)
            {
                return;
            }

            _bubble = Bubble.Get(root);
            _isShown = true;
            I18n.Bind(_bubble.Label, _text);
            _bubble.Owner = this;
            I18n.LanguageChanged += RequestLayout;
            RequestLayout();
            _bubble.Panel.Open(UITheme.HoverSeconds);
        }

        private void Hide()
        {
            if (_isShown)
            {
                _isShown = false;
                I18n.LanguageChanged -= RequestLayout;
                if (_bubble != null && _bubble.Owner == this)
                {
                    _bubble.Panel.Close(UITheme.HoverSeconds);
                }
            }
        }

        private void RequestLayout()
        {
            UIRuntime.RequestLayout(this);
        }

        private void PlaceBubble()
        {
            var parent = (RectTransform)_bubble.Rect.parent;
            var anchor = (RectTransform)transform;
            Rect area = anchor.rect;
            Vector3 top = parent.InverseTransformPoint(anchor.TransformPoint(new Vector3(area.center.x, area.yMax)));
            Rect bounds = parent.rect;
            float width = Mathf.Ceil(_bubble.Label.GetPreferredValues().x) + 30f;
            float x = Mathf.Clamp(top.x - bounds.xMin - width * 0.5f, 8f, Mathf.Max(bounds.width - width - 8f, 8f));
            UIBuilder.Place(_bubble.Rect, x, bounds.yMax - top.y - 8f - BubbleHeight, width, BubbleHeight);
        }

        /// <summary>The outermost kit canvas. Bubbles live there, so no list can clip them.</summary>
        private Transform FindPanelRoot()
        {
            Transform best = null;
            for (Transform t = transform; t != null; t = t.parent)
            {
                if (t.TryGetComponent(out UICanvasOrder _))
                {
                    best = t;
                }
            }

            return best;
        }

        private void OnDisable()
        {
            UIAnimator.Remove(this);
            Hide();
        }

        [AddComponentMenu("")]
        private sealed class Bubble : MonoBehaviour
        {
            public RectTransform Rect;
            public TMPro.TextMeshProUGUI Label;
            public UIPanel Panel;
            public UITooltip Owner;

            public static Bubble Get(Transform root)
            {
                for (int i = root.childCount - 1; i >= 0; i--)
                {
                    if (root.GetChild(i).TryGetComponent(out Bubble existing))
                    {
                        return existing;
                    }
                }

                RectTransform rect = UIBuilder.CreateNestedCanvas(root, "Tooltip", 0f, 0f, 100f, BubbleHeight, UITheme.TooltipOrderOffset, false);
                var bubble = rect.gameObject.AddComponent<Bubble>();
                RectTransform frame = UIBuilder.CreateStretched(rect, "Frame");
                var surface = frame.gameObject.AddComponent<UISurface>();
                surface.raycastTarget = false;
                surface.Radius = UITheme.RadiusControl;
                surface.SetFill(UITheme.Rgb(0x222936)).SetBorder(UITheme.Hairline).SetGlow(UITheme.Shade(0.65f), 18f);
                bubble.Rect = rect;
                bubble.Label = UIBuilder.CreateLabel(frame, "Label", 0f, 0f, 100f, BubbleHeight, string.Empty, UITheme.SmallSize, UITheme.TextPrimary,
                    TMPro.TextAlignmentOptions.Center);
                bubble.Label.overflowMode = TMPro.TextOverflowModes.Overflow;
                RectTransform label = bubble.Label.rectTransform;
                label.anchorMin = Vector2.zero;
                label.anchorMax = Vector2.one;
                label.offsetMin = label.offsetMax = Vector2.zero;
                bubble.Panel = UIPanel.Attach(rect, false, false);
                return bubble;
            }
        }
    }
}
