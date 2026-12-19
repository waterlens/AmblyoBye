using System;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>A quiet word that acts. Its veil has the size and the shape of the options that stand beside it.</summary>
    internal static class WordButton
    {
        /// <summary>Click area of every line with options or words. What is drawn is as high as the pill of a selector.</summary>
        public const float Height = 56f;

        private const float PillHeight = 42f;
        private const float GlyphSize = 22f;

        /// <param name="centerY">Middle of the line.</param>
        public static UIButton Create(Transform parent, string name, float x, float centerY, float width, LocText text, Action onClick,
            UIIcon icon = UIIcon.None)
        {
            UIButton button = UIBuilder.CreateButton(parent, name, x, centerY - Height * 0.5f, width, Height, text, onClick, UIButtonStyle.Ghost, icon,
                GlyphSize);
            button.Label.fontSizeMax = UITheme.SecondarySize;
            button.Surface.Radius = PillHeight * 0.5f;
            button.Surface.SetMargin(0f, (Height - PillHeight) * 0.5f);
            return button;
        }
    }
}
