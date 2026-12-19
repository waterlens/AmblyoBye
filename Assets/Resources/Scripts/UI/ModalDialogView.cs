using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One question at a time, in front of everything: a confirmation, or a line of text to enter. Whatever ends it without an
    /// answer counts as "cancel".
    /// </summary>
    public sealed class ModalDialogView : MonoBehaviour
    {
        private const float Pad = 32f;
        private const float ContentWidth = UITheme.DialogWidth - Pad * 2f;
        private const float ContentTop = 84f;
        private const float LongestMessage = 320f;
        private const float FieldHeight = 60f;
        private const float ButtonHeight = 56f;
        private const float ButtonMargin = 28f;
        private const float ClosedScale = 0.96f;

        // Toward the viewer, so that the question stands out from the panel.
        private const float DepthMetres = 0.03f;

        // The system keyboard covers the lower half of the panel.
        private const float PromptTop = 170f;

        private static readonly LocText OkLabel = new LocText("确定", "OK");

        private AppServices _services;
        private ControlCenterUI _controlCenter;
        private UIPanel _panel;
        private UISurface _dim;
        private RectTransform _card;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _message;
        private UITextField _field;
        private UIButton _cancelButton;
        private UIButton _confirmButton;
        private UIButton _dangerButton;

        // Exactly one of them is set while the dialog is open.
        private ConfirmRequest _confirm;
        private PromptRequest _prompt;

        public bool IsOpen => _panel != null && _panel.IsOpen;

        /// <param name="controlCenter">The panel to dim. May be null when it could not be built.</param>
        public static ModalDialogView Create(Transform panelAnchor, AppServices services, ControlCenterUI controlCenter)
        {
            RectTransform canvas = UIBuilder.CreateWorldCanvas(panelAnchor, "ModalDialogCanvas", UITheme.ControlCenterSize,
                UITheme.PanelMetresPerPx, UITheme.ModalOrder, new Vector2(0.5f, 0.5f));
            var dialog = canvas.gameObject.AddComponent<ModalDialogView>();
            dialog._services = services;
            dialog._controlCenter = controlCenter;
            dialog.Build(canvas);
            services.Confirm = dialog.Confirm;
            services.Prompt = dialog.Prompt;
            return dialog;
        }

        public void Confirm(ConfirmRequest request)
        {
            Cancel();
            _confirm = request;
            Show(request.Title, request.ConfirmLabel, request.IsDanger);

            bool hasMessage = !string.IsNullOrEmpty(request.Message);
            _message.gameObject.SetActive(hasMessage);
            _field.gameObject.SetActive(false);
            float height = 0f;
            if (hasMessage)
            {
                UIBuilder.SetPlainText(_message, request.Message);
                DynamicFontLoader.FlushRequested();
                height = Mathf.Min(Mathf.Ceil(_message.GetPreferredValues(ContentWidth, LongestMessage).y), LongestMessage);
                UIBuilder.Place(_message.rectTransform, Pad, ContentTop, ContentWidth, height);
            }

            Arrange(height, null);
        }

        public void Prompt(PromptRequest request)
        {
            Cancel();
            _prompt = request;
            Show(request.Title, OkLabel, false);

            _message.gameObject.SetActive(false);
            _field.gameObject.SetActive(true);
            _field.Input.characterLimit = Mathf.Max(request.MaxLength, 0);
            _field.SetTextWithoutNotify(request.InitialText);
            OnTextChanged(request.InitialText);
            Arrange(FieldHeight, PromptTop);
            _field.Focus();
        }

        /// <summary>Ends an open question without an answer. Nothing happens when there is none.</summary>
        public void Cancel()
        {
            if (!IsOpen)
            {
                return;
            }

            Action onCancel = _confirm?.OnCancel;
            Hide();
            Run(onCancel);
        }

        private void Build(RectTransform canvas)
        {
            // Covers far more than the panel: nothing behind the question reacts, and a click beside it is a way out.
            UIBuilder.CreateHitArea(canvas, "DialogOutside", -2000f, -2000f, 5360f, 4840f).gameObject.AddComponent<OutsideClick>().Owner = this;
            Vector2 size = UITheme.ControlCenterSize;
            _dim = UIBuilder.CreateSurface(canvas, "Dim", 0f, 0f, size.x, size.y, UITheme.Shade(0.55f), UITheme.RadiusCanvas);

            _card = UIBuilder.CreateRect(canvas, "Card", (size.x - UITheme.DialogWidth) * 0.5f, PromptTop, UITheme.DialogWidth, 256f);
            Vector3 position = _card.localPosition;
            position.z = -DepthMetres / UITheme.PanelMetresPerPx;
            _card.localPosition = position;

            // Stretched, because the height of the card follows the message.
            var surface = UIBuilder.CreateStretched(_card, "Surface").gameObject.AddComponent<UISurface>();
            surface.Radius = UITheme.RadiusCardLarge;
            surface.SetFill(UITheme.Popover).SetBorder(UITheme.Hairline).SetGlow(UITheme.Shade(0.75f), 60f);
            surface.raycastTarget = true;
            surface.gameObject.AddComponent<UIScrollSink>();

            _title = UIBuilder.CreateLabel(_card, "DialogTitle", Pad, 28f, ContentWidth, 40f, string.Empty, UITheme.HeadingSize, bold: true);
            _message = UIBuilder.MakeParagraph(UIBuilder.CreateLabel(_card, "DialogMessage", Pad, ContentTop, ContentWidth, FieldHeight, string.Empty,
                UITheme.BodySize, UITheme.TextSecondary));
            _field = UIBuilder.CreateTextField(_card, "DialogTextField", Pad, ContentTop, ContentWidth, FieldHeight,
                new LocText("输入名称", "Enter a name"), OnTextChanged, _ => Answer());

            _cancelButton = UIBuilder.CreateButton(_card, "DialogCancelButton", Pad, ContentTop, 132f, ButtonHeight, new LocText("取消", "Cancel"), Cancel);

            // The style of a button is fixed. Only one of the two is ever active.
            _confirmButton = UIBuilder.CreateButton(_card, "DialogConfirmButton", Pad, ContentTop, 132f, ButtonHeight, OkLabel, Answer,
                UIButtonStyle.Primary);
            _dangerButton = UIBuilder.CreateButton(_card, "DialogConfirmButton", Pad, ContentTop, 132f, ButtonHeight, OkLabel, Answer,
                UIButtonStyle.DangerFilled);

            _panel = UIPanel.Attach(canvas, startsOpen: false, scales: false);
        }

        private void Show(LocText title, LocText confirmLabel, bool isDanger)
        {
            bool isPanelOpen = _controlCenter != null && _controlCenter.IsOpen;
            if (!isPanelOpen && _services.Cinema != null)
            {
                _services.Cinema.PlacePanel();
            }

            // First of all, because text can only be measured on active objects.
            _panel.Open();
            _dim.enabled = isPanelOpen;
            _card.localScale = Vector3.one * ClosedScale;
            UIAnimator.Scale(_card, 1f, UITheme.PanelSeconds);

            I18n.Bind(_title, title);
            _confirmButton.gameObject.SetActive(!isDanger);
            _dangerButton.gameObject.SetActive(isDanger);
            UIButton confirm = isDanger ? _dangerButton : _confirmButton;
            confirm.SetText(string.IsNullOrEmpty(confirmLabel.Value) ? OkLabel : confirmLabel);
            confirm.Interactable = true;
        }

        // Title, content, buttons from right to left.
        private void Arrange(float contentHeight, float? top)
        {
            float y = contentHeight > 0f ? ContentTop + contentHeight + ButtonMargin : ContentTop;
            UIButton confirm = _dangerButton.gameObject.activeSelf ? _dangerButton : _confirmButton;
            float x = PlaceButton(confirm, UITheme.DialogWidth - Pad, y);
            PlaceButton(_cancelButton, x - 12f, y);

            float height = y + ButtonHeight + ButtonMargin;
            Vector2 panel = UITheme.ControlCenterSize;
            UIBuilder.Place(_card, (panel.x - UITheme.DialogWidth) * 0.5f, top ?? (panel.y - height) * 0.5f, UITheme.DialogWidth, height);
        }

        private static float PlaceButton(UIButton button, float right, float y)
        {
            float width = Mathf.Clamp(UIBuilder.MeasureWidth(button.Label) + 56f, 132f, 300f);
            UIBuilder.Place((RectTransform)button.transform, right - width, y, width, ButtonHeight);
            return right - width;
        }

        private void OnTextChanged(string text)
        {
            _confirmButton.Interactable = !string.IsNullOrWhiteSpace(text);
        }

        private void Answer()
        {
            string text = _field.Text.Trim();
            if (!IsOpen || (_prompt != null && text.Length == 0))
            {
                return;
            }

            Action onConfirm = _confirm?.OnConfirm;
            Action<string> onSubmit = _prompt?.OnSubmit;
            Hide();
            Run(onConfirm);
            Run(onSubmit != null ? () => onSubmit(text) : (Action)null);
        }

        // Always before the answer is passed on: it may well ask the next question.
        private void Hide()
        {
            _confirm = null;
            _prompt = null;
            _field.Unfocus();
            _panel.Close();
            UIAnimator.Scale(_card, ClosedScale, UITheme.PanelSeconds);
        }

        private static void Run(Action answer)
        {
            try
            {
                answer?.Invoke();
            }
            catch (Exception exception)
            {
                Debug.LogError("[AmblyoBye] Answer of the dialog failed: " + exception);
            }
        }

        [AddComponentMenu("")]
        private sealed class OutsideClick : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IScrollHandler
        {
            public ModalDialogView Owner;

            // Without this, XRI gives the press to the first parent that wants it and then drops the click.
            public void OnPointerDown(PointerEventData eventData)
            {
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                Owner.Cancel();
            }

            public void OnScroll(PointerEventData eventData)
            {
            }
        }
    }
}
