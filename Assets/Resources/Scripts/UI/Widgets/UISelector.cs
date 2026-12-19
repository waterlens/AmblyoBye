using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>One choice out of several as plain words with a faint sliding pill: segmented control, navigation rail or index strip.</summary>
    public sealed class UISelector : MonoBehaviour, IUITickable
    {
        private Item[] _items;
        private UISurface _pill;
        private CanvasGroup _pillGroup;
        private Action<int> _onChanged;
        private Rect _from;
        private Rect _to;
        private float _progress = 1f;
        private int _selected = -1;

        /// <summary>Raised when the user picks another option, not by <see cref="SetSelected"/>.</summary>
        public event Action<int> Changed;

        public int Count => _items.Length;

        /// <summary>-1 when nothing is selected.</summary>
        public int SelectedIndex => _selected;

        /// <summary>Moves the pill without raising an event.</summary>
        public void SetSelected(int index, bool animated = true)
        {
            index = index >= 0 && index < _items.Length ? index : -1;
            if (index == _selected)
            {
                return;
            }

            bool wasHidden = _selected < 0;
            _selected = index;
            for (int i = 0; i < _items.Length; i++)
            {
                _items[i].IsSelected = i == index;
            }

            if (index < 0)
            {
                UIAnimator.Alpha(_pillGroup, 0f, animated ? UITheme.HoverSeconds : 0f);
                return;
            }

            UIAnimator.Alpha(_pillGroup, 1f, animated ? UITheme.HoverSeconds : 0f);
            _to = _items[index].PillRect;
            if (!animated || wasHidden || !isActiveAndEnabled)
            {
                _progress = 1f;
                ApplyPill(_to);
                return;
            }

            _from = CurrentPillRect();
            _progress = 0f;
            UIAnimator.Add(this);
        }

        public void SetInteractable(int index, bool value)
        {
            if (index >= 0 && index < _items.Length)
            {
                _items[index].Interactable = value;
            }
        }

        public void SetInteractable(bool value)
        {
            for (int i = 0; i < _items.Length; i++)
            {
                _items[i].Interactable = value;
            }
        }

        public void SetText(int index, LocText text)
        {
            if (index >= 0 && index < _items.Length && _items[index].Label != null)
            {
                I18n.Bind(_items[index].Label, text);
            }
        }

        bool IUITickable.Tick(float deltaTime)
        {
            _progress = Mathf.Min(1f, _progress + deltaTime / UITheme.PanelSeconds);
            float t = UIAnimator.EaseOut(_progress);
            ApplyPill(new Rect(Vector2.LerpUnclamped(_from.position, _to.position, t), Vector2.LerpUnclamped(_from.size, _to.size, t)));
            return _progress < 1f;
        }

        internal static UISelector CreateSegmented(RectTransform rect, LocText[] options, UIIcon[] icons, float[] widths, int selected,
            Action<int> onChanged, float textSize)
        {
            Vector2 size = rect.rect.size;
            int count = options != null ? options.Length : icons.Length;
            var cells = new Rect[count];
            float x = 0f;
            for (int i = 0; i < count; i++)
            {
                float width = widths != null && i < widths.Length ? widths[i] : size.x / count;
                cells[i] = new Rect(x, 0f, width, size.y);
                x += width;
            }

            // No taller than the word needs: in a high row the pill stays a pill.
            float inset = Mathf.Max((size.y - 42f) * 0.5f, 2f);
            UISelector selector = Build(rect, cells, new Vector2(3f, inset), (size.y - inset * 2f) * 0.5f, (cell, item) =>
            {
                int index = item.Index;
                UIIcon icon = icons != null && index < icons.Length ? icons[index] : UIIcon.None;
                LocText text = options != null ? options[index] : default;
                bool hasText = !string.IsNullOrEmpty(text.Zh) || !string.IsNullOrEmpty(text.En);
                if (icon != UIIcon.None)
                {
                    float left = hasText ? 14f : (cell.width - 24f) * 0.5f;
                    item.Icon = UIBuilder.CreateIcon(item.transform, "Icon", left, (cell.height - 24f) * 0.5f, 24f, icon, UITheme.TextSecondary);
                }

                if (hasText)
                {
                    float left = icon != UIIcon.None ? 44f : 6f;
                    item.Label = UIBuilder.CreateLabel(item.transform, "Label", left, 0f, cell.width - left - 6f, cell.height, text, textSize,
                        UITheme.TextSecondary, icon != UIIcon.None ? TextAlignmentOptions.Left : TextAlignmentOptions.Center);
                    FitText(item.Label, textSize);
                }
            }, selected, onChanged);

            float extra = Mathf.Max(0f, (UITheme.HitMin - size.y) * 0.5f);
            foreach (Item item in selector._items)
            {
                item.GetComponent<Graphic>().raycastPadding = new Vector4(0f, -extra, 0f, -extra);
            }

            return selector;
        }

        internal static UISelector CreateRail(RectTransform rect, float itemHeight, float pitch, LocText[] labels, UIIcon[] icons, int selected,
            Action<int> onChanged)
        {
            float width = rect.rect.width;
            var cells = new Rect[labels.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = new Rect(0f, i * pitch, width, itemHeight);
            }

            UISelector rail = Build(rect, cells, Vector2.zero, UITheme.RadiusCard, (cell, item) =>
            {
                item.Icon = UIBuilder.CreateIcon(item.transform, "Icon", 19f, (cell.height - 26f) * 0.5f, 26f, icons[item.Index],
                    UITheme.TextSecondary);
                item.Label = UIBuilder.CreateLabel(item.transform, "Label", 58f, 0f, cell.width - 64f, cell.height, labels[item.Index],
                    UITheme.BodySize, UITheme.TextSecondary);
                FitText(item.Label, UITheme.BodySize);
            }, selected, onChanged);

            // Only the mark slides. The active page is recognised by it and by its bright, bold word.
            rail._pill.SetFill(Color.clear);
            UIBuilder.CreateSurface(rail._pill.transform, "Accent", 0f, (itemHeight - 22f) * 0.5f, 3f, 22f, UITheme.Accent, 1.5f);
            return rail;
        }

        internal static UISelector CreateStrip(RectTransform rect, LocText[] options, int selected, Action<int> onChanged)
        {
            Vector2 size = rect.rect.size;
            var cells = new Rect[options.Length];
            float pitch = size.y / options.Length;
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = new Rect(0f, i * pitch, size.x, pitch);
            }

            UISelector strip = Build(rect, cells, new Vector2(2f, 2f), UITheme.RadiusControl, (cell, item) =>
            {
                item.Label = UIBuilder.CreateLabel(item.transform, "Label", 2f, 0f, cell.width - 4f, cell.height, options[item.Index],
                    UITheme.SmallSize, UITheme.TextSecondary, TextAlignmentOptions.Center);
            }, selected, onChanged);
            strip._pill.SetFill(Color.clear);
            return strip;
        }

        private static UISelector Build(RectTransform rect, Rect[] cells, Vector2 inset, float pillRadius, Action<Rect, Item> fill, int selected,
            Action<int> onChanged)
        {
            var selector = rect.gameObject.AddComponent<UISelector>();
            selector._onChanged = onChanged;
            selector._items = new Item[cells.Length];

            // Hover marks lie below the pill, labels above it.
            var marks = new UISurface[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                Rect c = cells[i];
                marks[i] = UIBuilder.CreateSurface(rect, "Hover" + i, c.x + inset.x, c.y + inset.y, c.width - inset.x * 2f, c.height - inset.y * 2f,
                    Color.clear, pillRadius);
            }

            selector._pill = UIBuilder.CreateSurface(rect, "Pill", 0f, 0f, 10f, 10f, UITheme.ActiveVeil, pillRadius);
            selector._pillGroup = selector._pill.gameObject.AddComponent<CanvasGroup>();
            selector._pillGroup.alpha = 0f;

            for (int i = 0; i < cells.Length; i++)
            {
                Rect c = cells[i];
                NonDrawingGraphic area = UIBuilder.CreateHitArea(rect, rect.name + i, c.x, c.y, c.width, c.height);
                var item = area.gameObject.AddComponent<Item>();
                item.Index = i;
                item.Owner = selector;
                item.Mark = marks[i];
                item.PillRect = new Rect(c.x + inset.x, c.y + inset.y, c.width - inset.x * 2f, c.height - inset.y * 2f);
                fill(c, item);
                selector._items[i] = item;
                item.SnapState();
            }

            selector.SetSelected(selected, false);
            return selector;
        }

        private static void FitText(TMP_Text label, float size)
        {
            label.enableAutoSizing = true;
            label.fontSizeMin = UITheme.SmallSize;
            label.fontSizeMax = size;
        }

        private Rect CurrentPillRect()
        {
            RectTransform pill = _pill.rectTransform;
            Vector2 size = pill.sizeDelta;
            Vector2 center = pill.anchoredPosition;
            return new Rect(center.x - size.x * 0.5f, -center.y - size.y * 0.5f, size.x, size.y);
        }

        private void ApplyPill(Rect r)
        {
            UIBuilder.Place(_pill.rectTransform, r.x, r.y, r.width, r.height);
        }

        private void OnDisable()
        {
            UIAnimator.Remove(this);
            if (_selected >= 0 && _progress < 1f)
            {
                _progress = 1f;
                ApplyPill(_to);
            }
        }

        private void Choose(int index)
        {
            if (index == _selected)
            {
                return;
            }

            SetSelected(index);
            _onChanged?.Invoke(index);
            Changed?.Invoke(index);
        }

        [AddComponentMenu("")]
        private sealed class Item : UIInteractable
        {
            public int Index;
            public UISelector Owner;
            public Rect PillRect;
            public UISurface Mark;
            public TextMeshProUGUI Label;
            public Image Icon;

            protected override void OnClicked(PointerEventData eventData)
            {
                Feedback(eventData);
                Owner.Choose(Index);
            }

            protected override void ApplyState(float hover, float press, float selection, float enabledness)
            {
                if (Mark == null)
                {
                    return;
                }

                Color veil = UITheme.HoverVeil;
                veil.a = Mathf.LerpUnclamped(veil.a, UITheme.PressVeil.a, press) * hover * (1f - selection * 0.5f);
                Mark.SetFill(veil);
                Color text = Color.LerpUnclamped(UITheme.Glyph, UITheme.GlyphHover, Mathf.Max(hover, selection));
                text.a = Mathf.LerpUnclamped(UITheme.DisabledAlpha, 1f, enabledness);
                if (Label != null)
                {
                    Label.color = text;
                    FontStyles style = IsSelected ? FontStyles.Bold : FontStyles.Normal;
                    if (Label.fontStyle != style)
                    {
                        Label.fontStyle = style;
                    }
                }

                if (Icon != null)
                {
                    Icon.color = text;
                    Icon.transform.localScale = Vector3.one * (1f + 0.08f * hover - 0.12f * press);
                }
            }
        }
    }
}
