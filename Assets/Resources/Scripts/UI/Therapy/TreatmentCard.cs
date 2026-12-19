using System;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Applies a treatment: name and ratio as text on the panel, and for a saved prescription its other values. Three of them stand
    /// side by side in the left half of the page.
    /// </summary>
    internal sealed class TreatmentCard
    {
        public const float Pitch = 190f;
        public const float Width = 180f;
        public const float TextWidth = Width - PageGrid.Hang * 2f;

        /// <summary>Distances of the lines from the top of the card, the same for every card.</summary>
        public const float FirstLine = 8f;
        public const float SecondLine = 36f;
        public const float ThirdLine = 62f;
        public const float LineHeight = 28f;

        private readonly TextMeshProUGUI _ratio;
        private TextMeshProUGUI _summary;
        private int? _shownLeft;

        /// <param name="x">Left edge of the texts.</param>
        public TreatmentCard(Transform parent, string name, float x, float y, float height, float titleWidth, Action onClick)
        {
            Button = UIBuilder.CreateSurfaceButton(parent, name, x - PageGrid.Hang, y, Width, height, onClick);
            Title = UIBuilder.CreateLabel(Button.Content, "Title", PageGrid.Hang, FirstLine, titleWidth, LineHeight, string.Empty, UITheme.SecondarySize);
            Title.enableAutoSizing = true;
            Title.fontSizeMin = UITheme.SmallSize;
            Title.fontSizeMax = UITheme.SecondarySize;
            _ratio = UIBuilder.CreateLabel(Button.Content, "Ratio", PageGrid.Hang, SecondLine, TextWidth, LineHeight, string.Empty,
                UITheme.SecondarySize, UITheme.TextSecondary);
        }

        public UIButton Button { get; }

        public TextMeshProUGUI Title { get; }

        /// <summary>This treatment is the current one.</summary>
        public bool IsActive
        {
            set
            {
                Button.IsSelected = value;
                Title.fontStyle = value ? FontStyles.Bold : FontStyles.Normal;
            }
        }

        public void ShowRatio(float bias)
        {
            int left = TherapyText.GetLeftPercent(bias);
            _ratio.enabled = true;
            if (left != _shownLeft)
            {
                _shownLeft = left;
                UIBuilder.SetPlainText(_ratio, TherapyText.GetRatio(bias));
            }
        }

        /// <summary>Only the name is left.</summary>
        public void HideRatio()
        {
            _ratio.enabled = false;
        }

        public void ShowSummary(LocText text)
        {
            if (_summary == null)
            {
                _summary = UIBuilder.CreateLabel(Button.Content, "Summary", PageGrid.Hang, ThirdLine, TextWidth + 8f, LineHeight, text, UITheme.SmallSize,
                    UITheme.TextSecondary);
                return;
            }

            I18n.Bind(_summary, text);
        }
    }
}
