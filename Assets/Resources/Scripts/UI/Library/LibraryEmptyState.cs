using System;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    internal enum EmptyKind
    {
        None = 0,
        Loading = 1,

        /// <summary>The library has no movies at all.</summary>
        NoVideos = 2,
        NoHits = 3,
        NoFavorites = 4,
        NothingWatched = 5,

        /// <summary>The status filter hides everything.</summary>
        Filtered = 6
    }

    /// <summary>Says that there is nothing to see, and offers the one step that helps. Glyph, words and button lie on the panel itself.</summary>
    internal sealed class LibraryEmptyState
    {
        private const float Width = 720f;
        private const float ButtonWidth = 260f;

        private readonly RectTransform _root;
        private readonly CanvasGroup _group;
        private readonly UnityEngine.UI.Image _icon;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _path;
        private readonly TextMeshProUGUI _note;
        private readonly UIButton _mainButton;
        private readonly UIButton _button;
        private Action _onStep;

        public LibraryEmptyState(Transform parent)
        {
            _root = UIBuilder.CreateRect(parent, "EmptyState", 0f, 0f, Width, 100f);
            _group = _root.gameObject.AddComponent<CanvasGroup>();
            _icon = UIBuilder.CreateIcon(_root, "EmptyIcon", (Width - 44f) * 0.5f, 0f, 44f, UIIcon.Film, UITheme.TextDisabled);
            _title = UIBuilder.CreateLabel(_root, "EmptyTitle", 0f, 60f, Width, 40f, string.Empty, UITheme.HeadingSize, UITheme.TextPrimary,
                TextAlignmentOptions.Center);
            _path = CreateParagraph("EmptyPath", UITheme.SecondarySize, UITheme.TextPrimary);
            _note = CreateParagraph("EmptyNote", UITheme.SmallSize, UITheme.TextSecondary);

            // One of the two is shown: blue only where nothing else on the page is.
            _mainButton = CreateButton("EmptyButton", UIButtonStyle.Primary);
            _button = CreateButton("EmptyStepButton", UIButtonStyle.Secondary);
            _root.gameObject.SetActive(false);
        }

        public void Hide()
        {
            UIAnimator.Stop(_group);
            _root.gameObject.SetActive(false);
        }

        /// <param name="path">Where the videos belong, or null.</param>
        /// <param name="note">Small print below the path, or null.</param>
        /// <param name="step">Label of the button.</param>
        /// <param name="onStep">Null leaves the button out.</param>
        public void Show(UIIcon icon, string title, string path, string note, LocText step, Action onStep, bool canStep, bool isMain, Rect area)
        {
            _onStep = onStep;
            UIBuilder.SetIcon(_icon, icon);
            UIBuilder.SetPlainText(_title, title);
            float y = ShowParagraph(_path, path, 112f, 10f);
            y = ShowParagraph(_note, note, y, 10f);
            ShowButton(_mainButton, onStep != null && isMain, step, canStep, y + 14f);
            ShowButton(_button, onStep != null && !isMain, step, canStep, y);
            float height = onStep == null ? y : isMain ? y + 70f : y + 56f;
            UIBuilder.Place(_root, area.x + (area.width - Width) * 0.5f, area.y + Mathf.Max(0f, (area.height - height) * 0.42f), Width, height);
            UIAnimator.Stop(_group);
            _group.alpha = 1f;
            _root.gameObject.SetActive(true);
        }

        /// <summary>Appears only after a moment, because reading the cached catalogue usually takes less time than that.</summary>
        public void FadeInLate()
        {
            _group.alpha = 0f;
            UIAnimator.Alpha(_group, 1f, UITheme.PanelSeconds, 0.5f);
        }

        private UIButton CreateButton(string name, UIButtonStyle style)
        {
            return UIBuilder.CreateButton(_root, name, (Width - ButtonWidth) * 0.5f, 0f, ButtonWidth, 56f, default,
                () => _onStep?.Invoke(), style);
        }

        private static void ShowButton(UIButton button, bool isShown, LocText text, bool canPress, float y)
        {
            button.gameObject.SetActive(isShown);
            if (isShown)
            {
                button.SetText(text);
                button.Interactable = canPress;
                UIBuilder.Place((RectTransform)button.transform, (Width - ButtonWidth) * 0.5f, y, ButtonWidth, 56f);
            }
        }

        private TextMeshProUGUI CreateParagraph(string name, float size, Color color)
        {
            TextMeshProUGUI label = UIBuilder.MakeParagraph(UIBuilder.CreateLabel(_root, name, 0f, 0f, Width, 60f, string.Empty, size, color));
            label.alignment = TextAlignmentOptions.Top;
            return label;
        }

        private static float ShowParagraph(TextMeshProUGUI label, string text, float y, float gap)
        {
            bool isUsed = !string.IsNullOrEmpty(text);
            label.gameObject.SetActive(isUsed);
            if (!isUsed)
            {
                return y;
            }

            UIBuilder.SetPlainText(label, text);
            DynamicFontLoader.FlushRequested();
            float height = Mathf.Ceil(label.GetPreferredValues(Width, 0f).y);
            UIBuilder.Place(label.rectTransform, 0f, y, Width, height);
            return y + height + gap;
        }
    }
}
