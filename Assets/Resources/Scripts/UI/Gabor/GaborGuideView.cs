using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The guide: how a trial works and the buttons at the left, what the numbers mean at the right. It never changes.</summary>
    internal sealed class GaborGuideView
    {
        private const float FirstRow = 148f;
        private const float HeadingGap = 56f;
        private const float RowHeight = 32f;

        // Room for a second line, which some English sentences need.
        private const float SentenceHeight = 60f;
        private const float RulePitch = 48f;
        private const float KeyPitch = 48f;
        private const float KeyWidth = 148f;
        private const float TermPitch = 108f;
        private const float TermLine = 34f;

        // The second heading at the left stands beside the third term.
        private const float ControlsRow = FirstRow + HeadingGap + TermPitch * 2f;

        private readonly RectTransform _root;

        public GaborGuideView(Transform parent)
        {
            _root = UIBuilder.CreateNestedCanvas(parent, "GaborGuideCanvas", 0f, 0f, UITheme.TabSize.x, UITheme.TabSize.y);

            AddHeading(PageGrid.Left, FirstRow, new LocText("操作规则", "How it works"));
            AddRule(0, new LocText("双眼自然睁开，注视准星围住的中心。", "Keep both eyes open and look at the centre."));
            AddRule(1, new LocText("听两声提示音，判断淡斑在哪一闪。", "Listen for two tones and pick the flash with the patch."));
            AddRule(2, new LocText("看不清时直觉盲猜，系统会自动调节。", "Guess by instinct when faint, contrast adjusts automatically."));

            AddHeading(PageGrid.Left, ControlsRow, new LocText("手柄按键", "Controls"));
            AddControl(0, new LocText("选第 1 闪", "First flash"), new LocText("左扳机，X 键，摇杆上 / 左", "Left trigger, X, stick up / left"));
            AddControl(1, new LocText("选第 2 闪", "Second flash"), new LocText("右扳机，A 键，摇杆下 / 右", "Right trigger, A, stick down / right"));
            AddControl(2, new LocText("眨眼重闪", "Repeat trial"), new LocText("B 键，Y 键", "B, Y"));
            AddControl(3, new LocText("暂停菜单", "Pause menu"), new LocText("按下摇杆，菜单键", "Stick click, Menu"));

            AddHeading(PageGrid.RightHalf, FirstRow, new LocText("核心术语", "Terminology"));
            AddTerm(0, new LocText("对比度阈值 (%)", "Threshold (%)"),
                new LocText("能分辨的最淡明暗差，数值越低越好。", "Faintest visible contrast, lower is better."));
            AddTerm(1, new LocText("对比敏感度 (CSF)", "Sensitivity (CSF)"),
                new LocText("对比度阈值的倒数，曲线越高越好。", "Reciprocal of threshold, higher is better."));
            AddTerm(2, new LocText("空间频率 (cpd)", "Frequency (cpd)"),
                new LocText("每度视角的条纹数，越大条纹越细。", "Stripes per degree, higher means finer bars."));
            AddTerm(3, new LocText("侧向斑 (2λ–6λ)", "Flankers (2λ–6λ)"),
                new LocText("目标两端的引导斑，间距按波长计。", "Collinear guide patches, spaced in wavelengths."));
        }

        public bool IsVisible
        {
            set => _root.gameObject.SetActive(value);
        }

        private void AddHeading(float x, float middle, LocText text)
        {
            UIBuilder.CreateLabel(_root, "Heading", x, middle - 20f, PageGrid.HalfWidth, 40f, text, UITheme.HeadingSize, bold: true);
        }

        private void AddRule(int index, LocText text)
        {
            AddSentence(PageGrid.Left, FirstRow + HeadingGap + index * RulePitch, text);
        }

        private void AddControl(int index, LocText key, LocText value)
        {
            float y = ControlsRow + HeadingGap + index * KeyPitch - RowHeight * 0.5f;
            UIBuilder.CreateLabel(_root, "Key", PageGrid.Left, y, KeyWidth, RowHeight, key, UITheme.SecondarySize);
            UIBuilder.CreateLabel(_root, "Value", PageGrid.Left + KeyWidth, y, PageGrid.HalfWidth - KeyWidth, RowHeight, value, UITheme.SecondarySize,
                UITheme.TextSecondary);
        }

        private void AddTerm(int index, LocText key, LocText text)
        {
            float middle = FirstRow + HeadingGap + index * TermPitch;
            UIBuilder.CreateLabel(_root, "Term", PageGrid.RightHalf, middle - RowHeight * 0.5f, PageGrid.HalfWidth, RowHeight, key, UITheme.SecondarySize);
            AddSentence(PageGrid.RightHalf, middle + TermLine, text);
        }

        /// <param name="middle">Of the first line.</param>
        private void AddSentence(float x, float middle, LocText text)
        {
            TextMeshProUGUI label = UIBuilder.CreateLabel(_root, "Sentence", x, middle - 12f, PageGrid.HalfWidth, SentenceHeight, text,
                UITheme.SecondarySize, UITheme.TextSecondary);
            UIBuilder.MakeParagraph(label);
        }
    }
}
