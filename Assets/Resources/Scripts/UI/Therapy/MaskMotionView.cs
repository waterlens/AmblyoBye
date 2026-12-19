using System;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>How the blobs move: drifting or jumping, another set now, or standing still.</summary>
    internal sealed class MaskMotionView
    {
        private const float ChoiceWidth = 216f;
        private const float ReshuffleWidth = 152f;
        private const float FreezeWidth = 132f;

        private readonly UISelector _morph;
        private readonly UIButton _freeze;

        /// <param name="centerY">Middle of the line.</param>
        public MaskMotionView(Transform parent, float centerY, Action<bool> onMorphChosen, Action onShuffle, Action onFreeze)
        {
            // The first word stands on the column, its pill reaches a little beyond.
            _morph = UIBuilder.CreateSegmented(parent, "MorphSelector", PageGrid.Left - 14f, centerY - WordButton.Height * 0.5f, ChoiceWidth,
                WordButton.Height, new[] { new LocText("云影柔变", "Drift"), new LocText("瞬时跳变", "Jump") }, -1, index => onMorphChosen(index == 0));
            float x = PageGrid.Left + PageGrid.HalfWidth + PageGrid.Hang - FreezeWidth;
            WordButton.Create(parent, "ReshuffleButton", x - ReshuffleWidth, centerY, ReshuffleWidth, new LocText("换一组", "Reshuffle"), onShuffle, UIIcon.Shuffle);
            _freeze = WordButton.Create(parent, "FreezeButton", x, centerY, FreezeWidth, new LocText("定格", "Freeze"), onFreeze, UIIcon.Pin);
        }

        public void Show(bool isSmooth, bool isFrozen, bool animated)
        {
            _morph.SetSelected(isSmooth ? 0 : 1, animated);
            if (_freeze.IsSelected != isFrozen)
            {
                _freeze.IsSelected = isFrozen;
                _freeze.Label.fontStyle = isFrozen ? FontStyles.Bold : FontStyles.Normal;
                _freeze.SetText(isFrozen ? new LocText("已定格", "Frozen") : new LocText("定格", "Freeze"));
            }
        }
    }
}
