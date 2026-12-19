using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The share of each eye: two large numbers in the colours of the eyes, and below them the same as a track.</summary>
    internal sealed class EyeBalanceView
    {
        private const float TrackWidth = 176f;
        private const float TrackHeight = 20f;
        private const float NumberSize = 48f;
        private const float NumberWidth = 100f;
        private const float NumberHeight = 64f;

        // Half the room between the two numbers, for the colon.
        private const float ColonRoom = 20f;

        private readonly TextMeshProUGUI _left;
        private readonly TextMeshProUGUI _right;
        private readonly UIBalanceBar _bar;

        /// <param name="centerY">Middle of numbers and track together.</param>
        public EyeBalanceView(Transform parent, float centerX, float centerY, float leftShare)
        {
            float numberY = centerY - 52f;
            _left = UIBuilder.CreateLabel(parent, "LeftShare", centerX - ColonRoom - NumberWidth, numberY, NumberWidth, NumberHeight, string.Empty,
                NumberSize, UITheme.EyeLeft, TextAlignmentOptions.Right);
            UIBuilder.CreateLabel(parent, "ShareColon", centerX - ColonRoom, numberY, ColonRoom * 2f, NumberHeight, ":", 40f, UITheme.TextDisabled,
                TextAlignmentOptions.Center);
            _right = UIBuilder.CreateLabel(parent, "RightShare", centerX + ColonRoom, numberY, NumberWidth, NumberHeight, string.Empty,
                NumberSize, UITheme.EyeRight, TextAlignmentOptions.Left);
            _bar = UIBuilder.CreateBalanceBar(parent, "EyeBalanceBar", centerX - TrackWidth * 0.5f, centerY + 20f, TrackWidth, TrackHeight, leftShare);
        }

        public void ShowShare(float bias, bool animated)
        {
            int left = TherapyText.GetLeftPercent(bias);
            UIFormat.SetNumber(_left, left);
            UIFormat.SetNumber(_right, 100 - left);
            _bar.SetLeftShare(bias, animated);
        }
    }
}
