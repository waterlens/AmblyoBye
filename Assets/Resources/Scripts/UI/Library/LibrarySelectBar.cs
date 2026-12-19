using System;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>Takes the place of the toolbar while several movies are being selected: plain words in one line.</summary>
    internal sealed class LibrarySelectBar
    {
        private const float ButtonsLeft = 142f;

        // Space around a word where there is plenty, and beside it for its glyph.
        private const float MaxPad = 38f;
        private const float GlyphSpace = 32f;

        private static readonly LocText SelectAll = new LocText("全选当前列表", "Select all");
        private static readonly LocText SelectNone = new LocText("取消全选", "Select none");

        private readonly RectTransform _root;
        private readonly TextMeshProUGUI _count;
        private readonly UIButton _all;
        private readonly UIButton _watched;
        private readonly UIButton _unwatched;
        private readonly UIButton _delete;
        private readonly UIButton _done;

        public LibrarySelectBar(Transform parent, Action onAll, Action onWatched, Action onUnwatched, Action onDelete, Action onDone)
        {
            _root = UIBuilder.CreateRect(parent, "SelectBar", LibraryToolbar.Left, 0f, LibraryToolbar.Width, LibraryToolbar.Height);
            _count = UIBuilder.CreateLabel(_root, "SelectedCount", 4f, 0f, ButtonsLeft - 8f, LibraryToolbar.Height, string.Empty,
                UITheme.SecondarySize, UITheme.TextPrimary, TextAlignmentOptions.Left, true);
            _count.enableAutoSizing = true;
            _count.fontSizeMin = UITheme.SmallSize;
            _count.fontSizeMax = UITheme.SecondarySize;
            _all = CreateButton("SelectAllButton", SelectAll, onAll);
            _watched = CreateButton("MarkWatchedButton", new LocText("标为已看", "Mark watched"), onWatched);
            _unwatched = CreateButton("MarkUnwatchedButton", new LocText("标为未看", "Mark unwatched"), onUnwatched);
            _delete = CreateButton("DeleteSelectedButton", LibraryText.Delete, onDelete, UIButtonStyle.Danger, UIIcon.Trash);
            _done = CreateButton("SelectDoneButton", new LocText("完成", "Done"), onDone);
            PlaceButtons();
            _root.gameObject.SetActive(false);
        }

        /// <summary>Call again when the language changed: the places follow the length of the words.</summary>
        public void PlaceButtons()
        {
            // The first one has to have room for both of its texts.
            _all.SetText(SelectNone);
            float none = UIBuilder.MeasureWidth(_all.Label);
            _all.SetText(SelectAll);
            UIButton[] buttons = { _all, _watched, _unwatched, _delete, _done };
            var widths = new float[buttons.Length];
            float words = 0f;
            for (int i = 0; i < buttons.Length; i++)
            {
                widths[i] = Mathf.Ceil(UIBuilder.MeasureWidth(buttons[i].Label)) + (buttons[i].Icon.enabled ? GlyphSpace : 0f);
                widths[i] = i == 0 ? Mathf.Max(widths[i], Mathf.Ceil(none)) : widths[i];
                words += widths[i];
            }

            float pad = Mathf.Min(MaxPad, Mathf.Floor((LibraryToolbar.Width - ButtonsLeft - words) / buttons.Length));
            float x = ButtonsLeft;
            for (int i = 0; i < buttons.Length; i++)
            {
                float width = widths[i] + pad;
                float left = i == buttons.Length - 1 ? LibraryToolbar.Width - width : x;
                UIBuilder.Place((RectTransform)buttons[i].transform, left, 0f, width, LibraryToolbar.Height);
                x += width;
            }
        }

        public void SetVisible(bool isVisible)
        {
            _root.gameObject.SetActive(isVisible);
        }

        public void SetArea(float top)
        {
            UIBuilder.Place(_root, LibraryToolbar.Left, top, LibraryToolbar.Width, LibraryToolbar.Height);
        }

        public void Show(int selected, int total)
        {
            string count = LibraryText.Count(selected);
            UIBuilder.SetPlainText(_count, selected == 0 ? I18n.T("选择视频", "Select videos")
                : I18n.IsChinese ? "已选 " + count + " 个" : count + " selected");
            _all.SetText(selected > 0 && selected == total ? SelectNone : SelectAll);
            _all.Interactable = total > 0;
            _watched.Interactable = selected > 0;
            _unwatched.Interactable = selected > 0;
            _delete.Interactable = selected > 0;
        }

        private UIButton CreateButton(string name, LocText text, Action onClick, UIButtonStyle style = UIButtonStyle.Secondary,
            UIIcon icon = UIIcon.None)
        {
            UIButton button = UIBuilder.CreateButton(_root, name, 0f, 0f, 100f, LibraryToolbar.Height, text, onClick, style, icon, 22f);

            // As large as the words of the toolbar, whose place they take.
            button.Label.fontSizeMax = UITheme.SecondarySize;
            return button;
        }
    }
}
