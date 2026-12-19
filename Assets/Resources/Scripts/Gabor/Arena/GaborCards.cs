using System;
using System.Collections.Generic;
using System.Globalization;
using AmblyoBye.Cinema;
using AmblyoBye.UI;
using TMPro;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    // The three things with buttons in the arena: the pause bar, the card between two blocks and the result. At most one of
    // them is open. Opaque, and for both eyes.
    internal sealed class GaborCards : MonoBehaviour
    {
        private const int Order = 60;
        private const float Pad = 36f;
        private const float ButtonHeight = 60f;

        private const float BarItemHeight = 60f;
        private const float BarPad = 10f;
        private const float BarLineY = 14f;
        private const float BarLineHeight = 24f;
        private const float BarItemsY = BarLineY + BarLineHeight + 2f;

        private const float CardWidth = 520f;
        private const float RestHeight = 278f;
        private const float RingSize = 60f;

        private const float RowTop = 92f;
        private const float RowPitch = 42f;

        // A training session has seven blocks at most.
        private const int MaxRows = 8;

        private static readonly LocText ResumeText = new LocText("继续", "Resume");
        private static readonly LocText RecenterText = new LocText("重居中", "Recentre");
        private static readonly LocText ExitText = new LocText("保存并退出", "Save and exit");
        private static readonly LocText ContinueText = new LocText("继续", "Continue");
        private static readonly LocText DoneText = new LocText("完成", "Done");
        private static readonly LocText AgainText = new LocText("再来一组", "One more");
        private static readonly LocText ThresholdText = new LocText("阈值", "Threshold");

        private readonly GaborCardPlace _place = new GaborCardPlace();
        private readonly List<Row> _rows = new List<Row>(MaxRows);
        private UIPanel _bar;
        private TextMeshProUGUI _barPattern;
        private UIPanel _card;

        private RectTransform _rest;
        private TextMeshProUGUI _restTitle;
        private TextMeshProUGUI _restValue;
        private UIRing _ring;
        private TextMeshProUGUI _seconds;
        private float _restTotal;
        private int _warmUpStep;

        private RectTransform _result;
        private TextMeshProUGUI _resultTitle;
        private UIButton _done;
        private UIButton _again;

        public event Action Resumed;

        public event Action Recentred;

        public event Action Exited;

        // "Continue", "Done".
        public event Action Continued;

        public event Action AgainChosen;

        public bool IsOpen => (_bar != null && _bar.IsOpen) || (_card != null && _card.IsOpen);

        public Vector3 Position => _place.Position;

        public Vector3 Up => _place.Up;

        public static GaborCards Create(Transform parent)
        {
            var host = new GameObject("Gabor Cards") { layer = GaborBackstage.Layer };
            host.transform.SetParent(parent, false);
            var cards = host.AddComponent<GaborCards>();
            cards.Build();
            return cards;
        }

        // ------------------------------------------------------------------------------------------ opening

        // block: the one that waits behind the bar, or null.
        public void OpenBar(in HeadPose head, GaborBlock block, float fadeSeconds = UIAnimator.PanelSeconds)
        {
            Place(head);
            _card.Close(fadeSeconds);
            _bar.Open(fadeSeconds);
            I18n.Bind(_barPattern, block != null ? GetPattern(block, true) : default);
        }

        // number: from 1.
        public void OpenRest(in HeadPose head, int number, int count, GaborBlock block, in GaborBlockResult result, float seconds,
            float fadeSeconds = UIAnimator.PanelSeconds)
        {
            OpenCard(head, _rest, fadeSeconds);
            I18n.Bind(_restTitle, new LocText("第 " + number + " / " + count + " 组", "Block " + number + " / " + count));
            ShowThreshold(_restValue, result);
            _restTotal = seconds;
            ShowSeconds(seconds);
        }

        // One line per block that was finished since the arena opened.
        public void OpenResult(in HeadPose head, LocText title, IReadOnlyList<GaborBlock> blocks, IReadOnlyList<GaborBlockResult> results, bool canRepeat,
            float fadeSeconds = UIAnimator.PanelSeconds)
        {
            OpenCard(head, _result, fadeSeconds);
            I18n.Bind(_resultTitle, title);
            int count = Mathf.Min(results.Count, MaxRows);
            int skipped = results.Count - count;
            for (int i = 0; i < MaxRows; i++)
            {
                bool isUsed = i < count;
                _rows[i].SetVisible(isUsed);
                if (isUsed)
                {
                    I18n.Bind(_rows[i].Pattern, GetPattern(blocks[skipped + i], false));
                    ShowThreshold(_rows[i].Threshold, results[skipped + i]);
                }
            }

            float y = RowTop + Mathf.Max(count, 1) * RowPitch + 26f;
            UIBuilder.Place((RectTransform)_done.transform, Pad, y, 150f, ButtonHeight);
            UIBuilder.Place((RectTransform)_again.transform, Pad + 162f, y, 170f, ButtonHeight);
            _again.gameObject.SetActive(canRepeat);
            SetHeight(_result, y + ButtonHeight + 30f);
        }

        public void Close(float fadeSeconds = UIAnimator.PanelSeconds)
        {
            _warmUpStep = 0;
            _bar.Close(fadeSeconds);
            _card.Close(fadeSeconds);
        }

        // Shows all three once, with what they are going to say. The first time, shaders, glyphs and meshes are made for them,
        // which takes longer than a frame. Once per frame while nobody can see it; false = done, and everything is closed.
        public bool WarmUp(in HeadPose head, LocText title, GaborSessionPlan plan)
        {
            switch (_warmUpStep++)
            {
                case 0:
                    OpenBar(head, plan.Blocks[plan.FirstBlock], 0f);
                    return true;
                case 1:
                    OpenRest(head, 1, plan.Blocks.Count, plan.Blocks[0], new GaborBlockResult(), plan.RestSeconds, 0f);
                    return true;
                case 2:
                    OpenResult(head, title, plan.Blocks, new GaborBlockResult[plan.Blocks.Count], plan.Kind == GaborSessionKind.Lab, 0f);
                    return true;
                default:
                    Close(0f);
                    return false;
            }
        }

        // After the view was recentred, or when the stage has been moved to the gaze.
        public void Place(in HeadPose head)
        {
            _place.Place(head);
            Write();
        }

        // ------------------------------------------------------------------------------------------ every frame

        public void Follow(in HeadPose head, float deltaTime)
        {
            if (_place.Follow(head, deltaTime))
            {
                Write();
            }
        }

        public void ShowSeconds(float remaining)
        {
            bool isRunning = remaining > 0f;
            if (_ring.gameObject.activeSelf != isRunning)
            {
                _ring.gameObject.SetActive(isRunning);
                _seconds.gameObject.SetActive(isRunning);
            }

            if (isRunning)
            {
                _ring.Value = remaining / Mathf.Max(_restTotal, 0.01f);
                UIFormat.SetNumber(_seconds, Mathf.Ceil(remaining));
            }
        }

        // ------------------------------------------------------------------------------------------ building

        private void Build()
        {
            BuildBar();
            BuildCard();
        }

        private void BuildBar()
        {
            const float resume = 150f;
            const float recentre = 168f;
            const float exit = 204f;
            var size = new Vector2(BarPad * 2f + resume + recentre + exit, BarItemsY + BarItemHeight + BarPad);
            RectTransform canvas = CreateCanvas("GaborBarCanvas", size);

            // Round about the buttons, not about the whole height.
            CreateGlass(canvas, BarPad + BarItemHeight * 0.5f);
            _barPattern = UIBuilder.CreateLabel(canvas, "BarPattern", 0f, BarLineY, size.x, BarLineHeight, string.Empty, UITheme.SmallSize,
                UITheme.TextSecondary, TextAlignmentOptions.Center);

            float x = BarPad;
            Pill(UIBuilder.CreateButton(canvas, "GaborResume", x, BarItemsY, resume, BarItemHeight, ResumeText, () => Resumed?.Invoke(),
                UIButtonStyle.Secondary, UIIcon.Play, 22f));
            x += resume;
            Pill(UIBuilder.CreateButton(canvas, "GaborRecenter", x, BarItemsY, recentre, BarItemHeight, RecenterText, () => Recentred?.Invoke(),
                UIButtonStyle.Secondary, UIIcon.Recenter, 24f));
            x += recentre;
            Pill(UIBuilder.CreateButton(canvas, "GaborExit", x, BarItemsY, exit, BarItemHeight, ExitText, () => Exited?.Invoke()));
            _bar = UIPanel.Attach(canvas);
        }

        private void BuildCard()
        {
            RectTransform canvas = CreateCanvas("GaborCardCanvas", new Vector2(CardWidth, RestHeight));
            _rest = UIBuilder.CreateStretched(canvas, "Rest");
            CreateGlass(_rest, UITheme.RadiusCanvas);
            _restTitle = UIBuilder.CreateLabel(_rest, "RestTitle", Pad, 34f, 330f, 34f, string.Empty, UITheme.HeadingSize, bold: true);
            _restValue = UIBuilder.CreateLabel(_rest, "RestThreshold", Pad, 88f, 190f, 56f, string.Empty, UITheme.NumberSize, bold: true);
            UIBuilder.CreateLabel(_rest, "RestThresholdName", Pad, 144f, 120f, 28f, ThresholdText, UITheme.SmallSize, UITheme.TextSecondary);
            _ring = UIBuilder.CreateRing(_rest, "RestRing", CardWidth - Pad - RingSize, 26f, RingSize, 3f, 1f);
            _seconds = UIBuilder.CreateLabel(_rest, "RestSeconds", CardWidth - Pad - RingSize, 26f, RingSize, RingSize, string.Empty,
                UITheme.BodySize, UITheme.TextPrimary, TextAlignmentOptions.Center);
            float y = RestHeight - 30f - ButtonHeight;
            UIBuilder.CreateButton(_rest, "GaborContinue", Pad, y, 150f, ButtonHeight, ContinueText, () => Continued?.Invoke(), UIButtonStyle.Primary);
            UIBuilder.CreateButton(_rest, "GaborExit", Pad + 162f, y, 190f, ButtonHeight, ExitText, () => Exited?.Invoke());

            _result = UIBuilder.CreateStretched(canvas, "Result");
            CreateGlass(_result, UITheme.RadiusCanvas);
            UIBuilder.CreateIcon(_result, "ResultIcon", Pad, 35f, 32f, UIIcon.CheckCircle, UITheme.Success);
            _resultTitle = UIBuilder.CreateLabel(_result, "ResultTitle", Pad + 46f, 34f, 320f, 34f, string.Empty, UITheme.HeadingSize, bold: true);
            for (int i = 0; i < MaxRows; i++)
            {
                _rows.Add(new Row(_result, i));
            }

            _done = UIBuilder.CreateButton(_result, "GaborDone", Pad, RowTop, 150f, ButtonHeight, DoneText, () => Continued?.Invoke(),
                UIButtonStyle.Primary);
            _again = UIBuilder.CreateButton(_result, "GaborAgain", Pad, RowTop, 170f, ButtonHeight, AgainText, () => AgainChosen?.Invoke());
            _card = UIPanel.Attach(canvas);
        }

        private RectTransform CreateCanvas(string canvasName, Vector2 size)
        {
            RectTransform canvas = UIBuilder.CreateWorldCanvas(transform, canvasName, size, UITheme.PanelMetresPerPx, Order, new Vector2(0.5f, 0.5f));

            // Far beyond the view: whatever is behind the arena gets no click and no stick.
            UIBuilder.CreateHitArea(canvas, canvasName + "Outside", -2500f, -2500f, 5000f + size.x, 5000f + size.y).gameObject.AddComponent<UIScrollSink>();
            return canvas;
        }

        // Follows the size of its parent. The shadow stays small: the grey around it should remain even.
        private static void CreateGlass(RectTransform parent, float radius)
        {
            var glass = UIBuilder.CreateStretched(parent, "Glass").gameObject.AddComponent<UISurface>();
            glass.Radius = radius;
            glass.SetFill(UITheme.CanvasGlass).SetBorder(UITheme.Hairline).SetGlow(UITheme.Shade(0.35f), 24f);
            glass.raycastTarget = true;
        }

        private static void Pill(UIButton button)
        {
            button.Surface.Radius = BarItemHeight * 0.5f;
        }

        private void OpenCard(in HeadPose head, RectTransform content, float fadeSeconds)
        {
            Place(head);
            _bar.Close(fadeSeconds);

            // First of all, because text only settles on active objects.
            _card.Open(fadeSeconds);
            _rest.gameObject.SetActive(content == _rest);
            _result.gameObject.SetActive(content == _result);
            SetHeight(_rest, RestHeight);
        }

        // The canvas keeps its pivot in the centre, so the card stays centred on the gaze.
        private void SetHeight(RectTransform content, float height)
        {
            if (content.gameObject.activeSelf)
            {
                ((RectTransform)_card.transform).sizeDelta = new Vector2(CardWidth, height);
            }
        }

        private void Write()
        {
            Vector3 forward = _place.Direction;
            transform.SetPositionAndRotation(_place.Position, Quaternion.LookRotation(forward, _place.Up));
        }

        private static void ShowThreshold(TMP_Text label, in GaborBlockResult result)
        {
            UIFormat.SetNumber(label, result.Threshold * 100f, result.Threshold < 0.01f ? 2 : 1, "%");

            // Quiet when the block does not say much: too few reversals, or the easy trials were missed as well.
            label.color = result.IsReliable ? UITheme.TextPrimary : UITheme.TextHint;
        }

        // "4.5 cpd, 3λ", and "4.5 cpd, 3λ, 0°" where the orientation is wanted and the block has only one.
        private static LocText GetPattern(GaborBlock block, bool showsOrientation)
        {
            string cpd = block.Cpd.ToString("0.0", CultureInfo.InvariantCulture) + " cpd";
            var text = new LocText(cpd, cpd);
            if (block.FlankerLambda > 0f)
            {
                text = Join(text, block.FlankerLambda.ToString("0", CultureInfo.InvariantCulture) + "λ");
            }

            return showsOrientation && block.Orientations.Length == 1 ? Join(text, block.Orientations[0] + "°") : text;
        }

        private static LocText Join(LocText text, string part)
        {
            return new LocText(text.Zh + "，" + part, text.En + ", " + part);
        }

        private sealed class Row
        {
            public readonly TextMeshProUGUI Pattern;
            public readonly TextMeshProUGUI Threshold;

            public Row(RectTransform parent, int index)
            {
                float y = RowTop + index * RowPitch;
                Pattern = UIBuilder.CreateLabel(parent, "ResultPattern" + index, Pad, y, 250f, 32f, string.Empty, UITheme.SecondarySize,
                    UITheme.TextSecondary);
                Threshold = UIBuilder.CreateLabel(parent, "ResultThreshold" + index, CardWidth - Pad - 160f, y, 160f, 32f, string.Empty,
                    UITheme.BodySize, UITheme.TextPrimary, TextAlignmentOptions.Right, bold: true);
            }

            public void SetVisible(bool isVisible)
            {
                Pattern.gameObject.SetActive(isVisible);
                Threshold.gameObject.SetActive(isVisible);
            }
        }
    }
}
