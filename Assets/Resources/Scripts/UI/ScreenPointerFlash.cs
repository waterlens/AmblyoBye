using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>Short answer in the middle of the picture: an icon after a click, the sum of the steps or the target of a seek.</summary>
    internal sealed class ScreenPointerFlash : MonoBehaviour
    {
        private const float InSeconds = 0.08f;
        private const float OutSeconds = 0.35f;
        private const float IconSeconds = 0.35f;
        private const float SeekSeconds = 0.6f;

        // One unit of the old player canvas is 2.5 mm. This gives the texts the size they have on the HUD, two centimetres in
        // front of the picture and therefore in front of the filter.
        private const float Scale = 0.625f;
        private const float Depth = -8f;

        private static readonly LocText AtStart = new LocText("已经在开头", "At the start");
        private static readonly LocText AtEnd = new LocText("已经到结尾", "At the end");
        private static readonly LocText Unchanged = new LocText("回到原处", "Back where it was");

        private CinemaHudCommands _commands;
        private CanvasGroup _group;
        private GameObject _iconPlate;
        private Image _icon;
        private GameObject _seekPlate;
        private TextMeshProUGUI _seekText;
        private bool _isSeekShown;
        private float _shownUntil;

        public static ScreenPointerFlash Create(RectTransform surface, CinemaHudCommands commands)
        {
            RectTransform rect = UIBuilder.CreateNestedCanvas(surface, "ScreenFlashCanvas", 0f, 0f, 400f, 140f, 3, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition3D = new Vector3(0f, 0f, Depth);
            rect.localScale = Vector3.one * Scale;

            var flash = rect.gameObject.AddComponent<ScreenPointerFlash>();
            flash.Build(rect, commands);
            return flash;
        }

        public void ShowIcon(UIIcon icon)
        {
            if (icon == UIIcon.None)
            {
                return;
            }

            UIBuilder.SetIcon(_icon, icon);
            enabled = false;
            Show(false);
            UIAnimator.Alpha(_group, 1f, InSeconds, 0f, () => FadeOut(IconSeconds));
        }

        private void Build(RectTransform rect, CinemaHudCommands commands)
        {
            _commands = commands;
            _group = rect.gameObject.AddComponent<CanvasGroup>();
            _group.alpha = 0f;

            // Opaque like everything in front of the movie: each eye sees another picture behind it.
            UISurface iconPlate = UIBuilder.CreateSurface(rect, "Icon", 152f, 22f, 96f, 96f, UITheme.Popover, 48f);
            _iconPlate = iconPlate.gameObject;
            _icon = UIBuilder.CreateIcon(iconPlate.transform, "Image", 24f, 24f, 48f, UIIcon.Play, UITheme.GlyphHover);

            UISurface seekPlate = UIBuilder.CreateSurface(rect, "Seek", 60f, 38f, 280f, 64f, UITheme.Popover, 32f);
            _seekPlate = seekPlate.gameObject;
            _seekText = UIBuilder.CreateLabel(seekPlate.transform, "Text", 16f, 0f, 248f, 64f, string.Empty, UITheme.HeadingSize,
                UITheme.TextPrimary, TextAlignmentOptions.Center);
            _seekText.overflowMode = TextOverflowModes.Overflow;

            if (_commands != null)
            {
                _commands.Changed += OnStepsChanged;
                _commands.Jumped += OnJumped;
            }

            enabled = false;
            rect.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_commands != null)
            {
                _commands.Changed -= OnStepsChanged;
                _commands.Jumped -= OnJumped;
            }
        }

        // Runs only between a seek and its picture: the old picture stands still until then, and the text says why.
        private void Update()
        {
            if (Time.unscaledTime >= _shownUntil && !_commands.IsSeeking)
            {
                enabled = false;
                _isSeekShown = false;
                FadeOut(0f);
            }
        }

        private void OnStepsChanged()
        {
            if (_commands.IsSeekPending)
            {
                enabled = false;
                WriteSteps();
                ShowSeek();
            }
            else if (_isSeekShown)
            {
                WaitForPicture();
            }
        }

        private void OnJumped(double seconds)
        {
            UIBuilder.SetPlainText(_seekText, I18n.T("跳到 ", "Go to ") + CinemaHudText.GetClock(seconds));
            ShowSeek();
            WaitForPicture();
        }

        private void WriteSteps()
        {
            double sum = _commands.PendingSec;
            if (!_commands.IsPendingSumUseful)
            {
                double position = _commands.PositionSec;
                double duration = _commands.DurationSec;
                bool isAtEnd = duration > 0.0 && position >= duration - 2.0;
                I18n.Bind(_seekText, position < 1.0 ? AtStart : isAtEnd ? AtEnd : Unchanged);
                return;
            }

            UIBuilder.SetPlainText(_seekText, (sum > 0.0 ? I18n.T("快进 ", "Forward ") : I18n.T("快退 ", "Back ")) + CinemaHudText.GetSpan(sum));
        }

        private void ShowSeek()
        {
            Show(true);
            UIAnimator.Alpha(_group, 1f, InSeconds);
        }

        private void WaitForPicture()
        {
            _shownUntil = Time.unscaledTime + SeekSeconds;
            enabled = true;
        }

        private void Show(bool isSeek)
        {
            _isSeekShown = isSeek;
            gameObject.SetActive(true);
            _iconPlate.SetActive(!isSeek);
            _seekPlate.SetActive(isSeek);
        }

        private void FadeOut(float delay)
        {
            UIAnimator.Alpha(_group, 0f, OutSeconds, delay, () => gameObject.SetActive(false));
        }
    }
}
