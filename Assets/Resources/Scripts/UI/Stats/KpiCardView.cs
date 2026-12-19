using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>One key number, directly on the panel: title, large value and below it a second number or a progress bar.</summary>
    internal sealed class KpiCardView
    {
        public const float Pitch = PageGrid.Width / 4f;

        private const float Width = Pitch - 24f;
        private const float Height = 112f;
        private const float ProgressWidth = 184f;

        private readonly RectTransform _card;
        private readonly TextMeshProUGUI _title;
        private readonly TextMeshProUGUI _value;
        private TextMeshProUGUI _note;
        private UIProgressBar _progress;
        private Image _icon;

        public KpiCardView(Transform parent, string name, float x, float y, LocText title)
        {
            _card = UIBuilder.CreateRect(parent, name, x, y, Width, Height);
            _title = UIBuilder.CreateLabel(_card, "Title", 0f, 0f, Width, 28f, title, UITheme.SecondarySize, UITheme.TextSecondary);
            _value = UIBuilder.CreateLabel(_card, "Value", 0f, 30f, Width, 52f, string.Empty, 40f);
        }

        public bool IsVisible
        {
            set => _card.gameObject.SetActive(value);
        }

        public KpiCardView AddProgress()
        {
            _progress = UIBuilder.CreateProgressBar(_card, "Progress", 0f, 95f, ProgressWidth, 4f);
            return this;
        }

        /// <summary>In front of the title.</summary>
        public KpiCardView AddIcon(UIIcon icon)
        {
            const float room = 28f;
            _icon = UIBuilder.CreateIcon(_card, "Icon", -3f, 2f, 24f, icon);
            UIBuilder.Place(_title.rectTransform, room, 0f, Width - room, 28f);
            return this;
        }

        public void ShowValue(LocText text)
        {
            I18n.Bind(_value, text);
        }

        /// <param name="hasData">Without data the card shows its number only.</param>
        public void ShowNote(bool hasData, LocText text)
        {
            if (_note == null)
            {
                if (!hasData)
                {
                    return;
                }

                _note = UIBuilder.CreateLabel(_card, "Note", 0f, 84f, Width, 26f, text, UITheme.SmallSize, UITheme.TextSecondary);
            }

            _note.enabled = hasData;
            I18n.Bind(_note, text);
        }

        public void ShowProgress(float value01)
        {
            _progress.Value = value01;
        }

        public void ShowIcon(Color color)
        {
            _icon.color = color;
        }
    }
}
