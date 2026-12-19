using System;
using AmblyoBye.Gabor;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The laboratory: one free block. Its values at the left, at the right what they look like and the last result.</summary>
    internal sealed class GaborLabView
    {
        private const float FirstRow = 148f;
        private const float RowPitch = 92f;
        private const float RowHeight = 56f;
        private const float LabelWidth = 148f;
        private const float ValueWidth = 88f;
        private const float StartWidth = 272f;
        private const string RandomPart = "Random";
        private const float DeadZonePx = 10f;
        private const float PreviewX = PageGrid.RightHalf + (PageGrid.HalfWidth - GaborPreviewView.Size) * 0.5f;
        private const float PreviewY = 164f;
        private const float ResultY = PreviewY + GaborPreviewView.Size + 48f;

        // Both rows of options begin in the same column and have the same steps. Only "Random" needs more room.
        private const float OptionWidth = 74f;
        private const float RandomWidth = 92f;
        private const float OptionsWidth = OptionWidth * 4f + RandomWidth;

        private readonly AppServices _services;
        private readonly RectTransform _root;
        private readonly UIStepperSlider _frequency;
        private readonly UISelector _flankers;
        private readonly UISelector _orientation;
        private readonly UIStepperSlider _duration;
        private readonly UIStepperSlider _contrast;
        private readonly UIButton _start;
        private readonly GaborPreviewView _preview;
        private readonly GameObject _result;
        private readonly TextMeshProUGUI _threshold;

        // What the controls show. It reaches the store when the user lets go.
        private GaborLabSettings _lab;

        public GaborLabView(Transform parent, AppServices services, Action<GaborSessionPlan> onBegin)
        {
            _services = services;
            _lab = services.GaborStore.Lab;

            // A drag redraws the canvas of its slider in every frame. The rest of the panel stays out of it.
            _root = UIBuilder.CreateNestedCanvas(parent, "GaborLabCanvas", 0f, 0f, UITheme.TabSize.x, UITheme.TabSize.y);
            _frequency = CreateSlider(0, "GaborFrequency", new LocText("空间频率", "Frequency"), new UISliderSpec
            {
                Min = GaborLabSettings.MinCpd,
                Max = GaborDisplay.MaxSafeCpd,
                Step = GaborLabSettings.CpdStep,
                Decimals = 1,
                Unit = " cpd",
                OnChanged = value => _lab.Cpd = value
            });
            _flankers = CreateOptions(1, "GaborFlanker", new LocText("侧向斑", "Flankers"),
                Array.ConvertAll(GaborLabSettings.FlankerOptions, GetFlankerName),
                Array.ConvertAll(GaborLabSettings.FlankerOptions, lambda => lambda > 0f ? lambda.ToString("0") : "Off"),
                index => _lab.FlankerLambda = GaborLabSettings.FlankerOptions[index]);
            _orientation = CreateOptions(2, "GaborOrientation", new LocText("朝向", "Orientation"),
                Array.ConvertAll(GaborLabSettings.OrientationOptions, GetOrientationName),
                Array.ConvertAll(GaborLabSettings.OrientationOptions, degrees => degrees >= 0 ? degrees.ToString() : RandomPart),
                index => _lab.Orientation = GaborLabSettings.OrientationOptions[index]);

            // Runs over whole frames, because nothing between two of them can be shown.
            _duration = CreateSlider(3, "GaborDuration", new LocText("闪现时长", "Duration"), new UISliderSpec
            {
                Min = GetFewestFrames(),
                Max = GetMostFrames(),
                Step = 1f,
                Format = (label, frames) => UIFormat.SetNumber(label, GaborDisplay.GetMs(Mathf.RoundToInt(frames)), 0, " ms"),
                OnChanged = frames => _lab.DurationMs = GaborDisplay.GetMs(Mathf.RoundToInt(frames))
            });
            _contrast = CreateSlider(4, "GaborContrast", new LocText("起始对比度", "Start contrast"), new UISliderSpec
            {
                Min = GaborLabSettings.MinStartContrast,
                Max = GaborLabSettings.MaxStartContrast,
                Step = 0.01f,
                DisplayScale = 100f,
                Unit = "%",
                OnChanged = value => _lab.StartContrast = value
            });
            _start = UIBuilder.CreateButton(_root, "GaborLabStart", PageGrid.Left, PageGrid.LastRow - RowHeight * 0.5f, StartWidth, RowHeight,
                new LocText("开始单组", "Start block"), () => onBegin(_services.GaborProgram.CreateLab()), UIButtonStyle.Primary, UIIcon.Play);

            _preview = new GaborPreviewView(_root, PreviewX, PreviewY);
            RectTransform result = UIBuilder.CreateRect(_root, "GaborLabResult", PageGrid.RightHalf, ResultY, PageGrid.HalfWidth, 82f);
            _result = result.gameObject;
            UIBuilder.CreateLabel(result, "Title", 0f, 0f, PageGrid.HalfWidth, 28f, new LocText("上次阈值", "Last threshold"), UITheme.SecondarySize,
                UITheme.TextSecondary, TextAlignmentOptions.Center);
            _threshold = UIBuilder.CreateLabel(result, "Threshold", 0f, 30f, PageGrid.HalfWidth, 52f, string.Empty, 40f, null, TextAlignmentOptions.Center);
        }

        public bool IsVisible
        {
            set => _root.gameObject.SetActive(value);
        }

        public void Show(GaborEye eye, bool animated)
        {
            _lab = _services.GaborStore.Lab;

            // The refresh rate and the resolution may have changed since the last visit.
            _frequency.Slider.SetRange(GaborLabSettings.MinCpd, GaborDisplay.MaxSafeCpd);
            _duration.Slider.SetRange(GetFewestFrames(), GetMostFrames());
            ShowValue(_frequency, _lab.Cpd);
            ShowValue(_duration, GaborDisplay.GetFrames(_lab.DurationMs));
            ShowValue(_contrast, _lab.StartContrast);
            _flankers.SetSelected(Array.IndexOf(GaborLabSettings.FlankerOptions, _lab.FlankerLambda), animated);
            _orientation.SetSelected(Array.IndexOf(GaborLabSettings.OrientationOptions, _lab.Orientation), animated);
            _start.Interactable = _services.Gabor != null;
            _preview.Show(_lab, _frequency.Value);

            bool hasResult = _services.GaborStore.TryGetLastLab(eye, out GaborBlockRecord block);
            _result.SetActive(hasResult);
            if (hasResult)
            {
                UIBuilder.SetPlainText(_threshold, GaborText.GetPercent(block.Threshold));
            }
        }

        public void Tick()
        {
            _preview.Tick();
        }

        public void Destroy()
        {
            _preview.Destroy();
        }

        private static LocText GetFlankerName(float lambda)
        {
            return lambda > 0f ? new LocText($"{lambda:0}λ", $"{lambda:0}λ") : new LocText("关闭", "Off");
        }

        private static LocText GetOrientationName(int degrees)
        {
            return degrees >= 0 ? new LocText($"{degrees}°", $"{degrees}°") : new LocText("随机", "Random");
        }

        private static int GetFewestFrames()
        {
            int frames = GaborDisplay.GetFrames(GaborLabSettings.MinDurationMs);
            return GaborDisplay.GetMs(frames) < GaborLabSettings.MinDurationMs - 0.5f ? frames + 1 : frames;
        }

        private static int GetMostFrames()
        {
            int frames = GaborDisplay.GetFrames(GaborLabSettings.MaxDurationMs);
            return GaborDisplay.GetMs(frames) > GaborLabSettings.MaxDurationMs + 0.5f ? frames - 1 : frames;
        }

        // After a change of the range the read-out has to be written even if the value is still the same.
        private static void ShowValue(UIStepperSlider row, float value)
        {
            row.SetWithoutNotify(value);
            row.Refresh();
        }

        private UIStepperSlider CreateSlider(int row, string name, LocText label, UISliderSpec spec)
        {
            Action<float> change = spec.OnChanged;
            spec.DeadZone = DeadZonePx;
            spec.TrackJumps = false;
            spec.OnChanged = value =>
            {
                change(value);
                _preview.Show(_lab, _frequency.Value);
            };
            spec.OnCommitted = _ => Store();
            return UIBuilder.CreateStepperSlider(_root, name, PageGrid.Left, FirstRow + row * RowPitch - RowHeight * 0.5f, PageGrid.HalfWidth, RowHeight,
                label, spec, LabelWidth, ValueWidth);
        }

        private UISelector CreateOptions(int row, string name, LocText label, LocText[] options, string[] parts, Action<int> change)
        {
            float y = FirstRow + row * RowPitch - RowHeight * 0.5f;
            UIBuilder.CreateLabel(_root, name + "Label", PageGrid.Left, y, PageGrid.HalfWidth - OptionsWidth, RowHeight, label, UITheme.SecondarySize);
            float[] widths = Array.ConvertAll(parts, part => part == RandomPart ? RandomWidth : OptionWidth);
            float width = 0f;
            foreach (float option in widths)
            {
                width += option;
            }

            UISelector selector = UIBuilder.CreateSegmented(_root, name, PageGrid.Left + PageGrid.HalfWidth - OptionsWidth, y, width, RowHeight,
                options, -1, index =>
                {
                    change(index);
                    Store();
                }, null, widths);
            ModeStrip.NameParts(selector, parts);
            return selector;
        }

        private void Store()
        {
            _services.GaborStore.Lab = _lab;
            _preview.Show(_lab, _frequency.Value);
        }
    }
}
