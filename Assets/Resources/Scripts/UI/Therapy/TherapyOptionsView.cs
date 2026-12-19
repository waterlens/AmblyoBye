using System;
using AmblyoBye.Core;
using AmblyoBye.Therapy;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>The gentle start, with its countdown while it runs, and the switch for the original picture.</summary>
    internal sealed class TherapyOptionsView
    {
        // The skip button appears where "5 minutes" was clicked, and the other way round. A double click must not hit both.
        private const float SwapGuardSeconds = 0.6f;

        private const float ChoiceWidth = 300f;
        private const float SkipWidth = 88f;

        private static readonly LocText[] WarmUpNames =
        {
            new LocText("关闭", "Off"), new LocText("3 分钟", "3 min"), new LocText("5 分钟", "5 min")
        };

        private readonly AppServices _services;
        private readonly DichopticController _therapy;
        private readonly AppSettingsStore _settings;
        private readonly GameObject _choice;
        private readonly GameObject _running;
        private readonly UISelector _warmUp;
        private readonly TextMeshProUGUI _countdown;
        private readonly UIProgressBar _progress;
        private readonly UISwitch _clearView;
        private int _shownSeconds = -1;
        private float _swappedAt = float.NegativeInfinity;

        /// <param name="warmUpY">Middle of the first line.</param>
        /// <param name="clearViewY">Middle of the second line.</param>
        public TherapyOptionsView(Transform page, AppServices services, float warmUpY, float clearViewY)
        {
            _services = services;
            _therapy = services.Therapy;
            _settings = services.Settings;
            const float height = WordButton.Height;
            float top = warmUpY - height * 0.5f;
            RectTransform choice = UIBuilder.CreateRect(page, "WarmUpChoice", PageGrid.Left, top, PageGrid.HalfWidth, height);
            _choice = choice.gameObject;
            UIBuilder.CreateLabel(choice, "Title", 0f, 0f, 208f, height, new LocText("开场柔和渐进", "Gentle start"), UITheme.SecondarySize);
            _warmUp = UIBuilder.CreateSegmented(choice, "WarmUpSelector", PageGrid.HalfWidth - ChoiceWidth, 0f, ChoiceWidth, height, WarmUpNames,
                GetWarmUpIndex(), ChooseWarmUp);

            // Changes every second, so it gets a canvas of its own.
            RectTransform running = UIBuilder.CreateNestedCanvas(page, "WarmUpCanvas", PageGrid.Left, top, PageGrid.HalfWidth, height);
            _running = running.gameObject;
            _countdown = UIBuilder.CreateLabel(running, "WarmUpCountdown", 0f, 8f, 400f, 28f, string.Empty, UITheme.SecondarySize);
            _progress = UIBuilder.CreateProgressBar(running, "WarmUpProgress", 0f, 42f, 400f, 4f);
            WordButton.Create(running, "WarmUpSkipButton", PageGrid.HalfWidth - SkipWidth, height * 0.5f, SkipWidth, new LocText("跳过", "Skip"), SkipWarmUp);
            _running.SetActive(false);

            _clearView = UIBuilder.CreateSwitchRow(page, "ClearViewSwitch", PageGrid.Left, clearViewY - height * 0.5f, PageGrid.HalfWidth, height,
                new LocText("一直显示原画", "Always show the original"), default, false, SetClearView);
        }

        public void Show(bool animated)
        {
            bool isRunning = _therapy.IsWarmUpActive;
            if (isRunning != _running.activeSelf)
            {
                _swappedAt = Time.unscaledTime;
                _choice.SetActive(!isRunning);
                _running.SetActive(isRunning);
            }

            _warmUp.SetSelected(GetWarmUpIndex(), animated);

            // The timed Clear View ends by itself and belongs to the player, not to this switch.
            _clearView.SetValue(_therapy.IsClearViewActive && !_therapy.IsClearViewTimed);
            ShowCountdown();
        }

        /// <summary>Writes only when another second is shown.</summary>
        public void ShowCountdown()
        {
            if (!_therapy.IsWarmUpActive)
            {
                _shownSeconds = -1;
                return;
            }

            int seconds = Mathf.CeilToInt(_therapy.WarmUpRemainingSec);
            if (seconds == _shownSeconds)
            {
                return;
            }

            _shownSeconds = seconds;
            string clock = TherapyText.GetCountdown(seconds);
            I18n.Bind(_countdown, new LocText($"渐进适应中，还剩 {clock}", $"Easing in, {clock} left"));
            _progress.Value = _therapy.WarmUpProgress01;
        }

        private int GetWarmUpIndex()
        {
            return Array.IndexOf(AppSettingsStore.WarmUpOptions, _settings.WarmUpMinutes);
        }

        private void ChooseWarmUp(int index)
        {
            if (WasJustSwapped())
            {
                _warmUp.SetSelected(GetWarmUpIndex(), false);
                return;
            }

            _settings.WarmUpMinutes = AppSettingsStore.WarmUpOptions[index];
        }

        private void SkipWarmUp()
        {
            if (WasJustSwapped())
            {
                return;
            }

            _therapy.SkipWarmUp();
            _services.ShowToast?.Invoke(I18n.T("已跳过渐进，马上到完整强度", "Skipped, full strength in a moment"), ToastKind.Info);
        }

        private void SetClearView(bool isOn)
        {
            if (isOn)
            {
                _therapy.HoldClearView();
            }
            else
            {
                _therapy.StopClearView();
            }

            // The switch has flipped by itself. Shows what the engine made of it.
            Show(true);
        }

        private bool WasJustSwapped()
        {
            return Time.unscaledTime - _swappedAt < SwapGuardSeconds;
        }
    }
}
