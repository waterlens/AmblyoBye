using System;
using AmblyoBye.Gabor;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The first line of a page with several views: the views as words at the left, the eye at the right, and a hairline below.</summary>
    internal static class ModeStrip
    {
        /// <summary>The hairline. The view begins below it.</summary>
        public const float Bottom = 88f;

        private const float Center = 44f;
        private const float ModeWidth = 108f;
        private const float EyeWidth = 112f;

        // The pill of the first word reaches a little beyond the column.
        private const float ModeHang = 14f;

        private static readonly string[] EyeParts = { "Left", "Right", "Both" };

        public static void CreateLine(Transform parent)
        {
            UIBuilder.CreateDivider(parent, "StripLine", PageGrid.Left, Bottom, PageGrid.Width);
        }

        /// <param name="parts">Object names of the options, behind the name of the selector.</param>
        public static UISelector CreateModes(Transform parent, string name, LocText[] modes, string[] parts, Action<int> onChosen)
        {
            UISelector selector = UIBuilder.CreateSegmented(parent, name, PageGrid.Left - ModeHang, Center - WordButton.Height * 0.5f,
                ModeWidth * modes.Length, WordButton.Height, modes, 0, onChosen);
            NameParts(selector, parts);
            return selector;
        }

        public static UISelector CreateEyes(Transform parent, string name, Action<GaborEye> onChosen)
        {
            float width = EyeWidth * EyeParts.Length;
            UISelector selector = UIBuilder.CreateSegmented(parent, name, PageGrid.Right - width, Center - WordButton.Height * 0.5f, width,
                WordButton.Height, new[]
                {
                    GetEyeName(UITheme.EyeLeft, "左眼", "Left"), GetEyeName(UITheme.EyeRight, "右眼", "Right"), new LocText("双眼", "Both")
                }, -1, index => onChosen((GaborEye)index));
            NameParts(selector, EyeParts);
            return selector;
        }

        /// <summary>The kit numbers the options of a selector. The test hook finds them by what they mean.</summary>
        public static void NameParts(UISelector selector, string[] parts)
        {
            // All of them are looked up first: a new name may be the old one of the next option.
            Transform[] options = Array.ConvertAll(parts, part => selector.transform.Find(selector.name + Array.IndexOf(parts, part)));
            for (int i = 0; i < parts.Length; i++)
            {
                if (options[i] != null)
                {
                    options[i].name = selector.name + parts[i];
                }
            }
        }

        private static LocText GetEyeName(Color color, string zh, string en)
        {
            string dot = $"<size=16><color=#{ColorUtility.ToHtmlStringRGB(color)}>●</color></size>  ";
            return new LocText(dot + zh, dot + en);
        }
    }
}
