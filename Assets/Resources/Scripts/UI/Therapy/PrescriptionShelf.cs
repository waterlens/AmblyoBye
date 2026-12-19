using System;
using AmblyoBye.Core;
using TMPro;
using UnityEngine;

namespace AmblyoBye.UI
{
    /// <summary>
    /// The three prescriptions of the user. A filled card applies itself on a click, its pencil renames, overwrites or clears it;
    /// an empty one saves the current treatment.
    /// </summary>
    internal sealed class PrescriptionShelf
    {
        public const float Height = 92f;

        private const float PlusSize = 22f;
        private const float PencilSize = 18f;
        private const int MaxNameLength = 16;

        private enum Command
        {
            Rename = 0,
            Overwrite = 1,
            Clear = 2
        }

        private sealed class Slot
        {
            public TreatmentCard Card;
            public UIButton Edit;
            public UIButton Save;
            public TherapyProfile Profile;
        }

        private readonly AppServices _services;
        private readonly TherapyProfileStore _profiles;
        private readonly Action<Action, Func<LocText>> _change;
        private readonly Slot[] _slots = new Slot[TherapyProfileStore.CustomSlotCount];
        private readonly UIMenu _menu;
        private int _menuSlot;

        /// <param name="change">Runs a change of the treatment and offers to undo it. The message for the toast is asked for afterwards.</param>
        public PrescriptionShelf(RectTransform page, AppServices services, float x, float y, Action<Action, Func<LocText>> change)
        {
            _services = services;
            _profiles = services.Profiles;
            _change = change;
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = CreateSlot(page, i, x + i * TreatmentCard.Pitch, y);
            }

            _menu = UIBuilder.CreateMenu(page, "PrescriptionMenu", 300f, OnCommand);
            _menu.SetItems(new[]
            {
                new UIMenuItem(new LocText("重命名", "Rename"), UIIcon.Edit),
                new UIMenuItem(new LocText("用当前参数覆盖", "Overwrite with current"), UIIcon.Save),
                new UIMenuItem(new LocText("清空", "Clear"), UIIcon.Trash)
            });
        }

        /// <summary>Reads the store again.</summary>
        public void Refresh(in TherapyParameters current)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                Slot slot = _slots[i];
                TherapyProfile profile = null;
                bool isFilled = _profiles != null && _profiles.TryGetCustomSlot(i, out profile);
                slot.Profile = profile;
                slot.Card.Button.gameObject.SetActive(isFilled);
                slot.Save.gameObject.SetActive(!isFilled);
                slot.Save.Interactable = _profiles != null;
                if (isFilled)
                {
                    ShowName(slot.Card.Title, TherapyText.GetProfileName(profile, i));
                    slot.Card.ShowRatio(profile.Parameters.EyeBias);
                    slot.Card.ShowSummary(TherapyText.GetSummary(profile.Parameters));
                }
            }

            ShowCurrent(current);
        }

        /// <summary>Marks the card that equals the current treatment.</summary>
        public void ShowCurrent(in TherapyParameters parameters)
        {
            foreach (Slot slot in _slots)
            {
                slot.Card.IsActive = slot.Profile != null && TherapyText.IsSame(slot.Profile.Parameters, parameters);
            }
        }

        public void CloseMenu()
        {
            _menu.Close();
        }

        private Slot CreateSlot(Transform page, int index, float x, float y)
        {
            int number = index + 1;

            // The pencil reacts on 50 pixels, a little beyond the edge of the card, and ends where the texts end.
            const float pencilArea = UITheme.HitMin;
            const float pencilX = TreatmentCard.Width - PageGrid.Hang - (pencilArea + PencilSize) * 0.5f;
            const float pencilY = TreatmentCard.FirstLine + (TreatmentCard.LineHeight - pencilArea) * 0.5f;
            const float titleWidth = pencilX + (pencilArea - PencilSize) * 0.5f - 6f - PageGrid.Hang;
            var slot = new Slot
            {
                Card = new TreatmentCard(page, "PrescriptionCard" + number, x, y, Height, titleWidth, () => Apply(index)),
                Save = UIBuilder.CreateSurfaceButton(page, "PrescriptionSave" + number, x - PageGrid.Hang, y, TreatmentCard.Width, Height,
                    () => SaveCurrent(index))
            };
            slot.Edit = UIBuilder.CreateGlyphButton(slot.Card.Button.Content, "PrescriptionEdit" + number, pencilX, pencilY, pencilArea, pencilArea,
                UIIcon.Edit, PencilSize, new LocText("改名、覆盖或清空", "Rename, overwrite or clear"), () => OpenMenu(index));

            // On the lines of the filled cards. The plus has empty margins of its own.
            Transform empty = slot.Save.Content;
            UIBuilder.CreateIcon(empty, "Icon", PageGrid.Hang - 4f, TreatmentCard.FirstLine + 3f, PlusSize, UIIcon.Plus, UITheme.Glyph);
            UIBuilder.CreateLabel(empty, "Label", PageGrid.Hang, TreatmentCard.SecondLine, TreatmentCard.TextWidth, TreatmentCard.LineHeight,
                new LocText("保存当前参数", "Save current"), UITheme.SecondarySize, UITheme.TextSecondary);
            return slot;
        }

        private void Apply(int index)
        {
            if (_profiles == null || !_profiles.TryGetCustomSlot(index, out TherapyProfile profile))
            {
                return;
            }

            _change(() => _services.Therapy.ApplyProfile(profile),
                () => TherapyText.GetApplied(TherapyText.GetProfileName(profile, index), profile.Parameters.EyeBias));
        }

        private void SaveCurrent(int index)
        {
            if (_profiles == null || _profiles.TryGetCustomSlot(index, out _))
            {
                return;
            }

            // Without a name the card is called "处方 2" in either language until the user renames it.
            _profiles.SaveCustomSlot(index, _services.Therapy.CaptureProfile(string.Empty));
            LocText name = TherapyText.GetProfileName(null, index);
            _services.ShowActionToast?.Invoke(I18n.T($"已保存到「{name.Zh}」", $"Saved as “{name.En}”"), new LocText("重命名", "Rename"),
                () => Rename(index));
        }

        private void OpenMenu(int index)
        {
            _menuSlot = index;
            _menu.Toggle((RectTransform)_slots[index].Edit.transform);
        }

        private void OnCommand(int command)
        {
            switch ((Command)command)
            {
                case Command.Rename:
                    Rename(_menuSlot);
                    break;
                case Command.Overwrite:
                    AskOverwrite(_menuSlot);
                    break;
                case Command.Clear:
                    AskClear(_menuSlot);
                    break;
            }
        }

        private void Rename(int index)
        {
            if (!_profiles.TryGetCustomSlot(index, out TherapyProfile profile))
            {
                return;
            }

            string oldName = TherapyText.GetProfileName(profile, index).Value;
            _services.Prompt?.Invoke(new PromptRequest
            {
                Title = new LocText("给处方起个名字", "Name this preset"),
                InitialText = oldName,
                MaxLength = MaxNameLength,
                OnSubmit = text => SubmitName(index, oldName, text)
            });
        }

        private void SubmitName(int index, string oldName, string text)
        {
            string name = text?.Trim();

            // A translated default name that was left as it is stays translated.
            if (string.IsNullOrEmpty(name) || name == oldName)
            {
                return;
            }

            _profiles.RenameCustomSlot(index, name);
            _services.ShowToast?.Invoke(I18n.T($"已改名为「{name}」", $"Renamed to “{name}”"), ToastKind.Success);
        }

        private void AskOverwrite(int index)
        {
            if (!_profiles.TryGetCustomSlot(index, out TherapyProfile old))
            {
                return;
            }

            TherapyParameters current = _services.Therapy.Parameters;
            LocText name = TherapyText.GetProfileName(old, index);
            if (old.Parameters == current && old.SmoothMorph == _services.Therapy.SmoothMorph)
            {
                _services.ShowToast?.Invoke(I18n.T($"「{name.Zh}」已经是当前参数", $"“{name.En}” already holds the current values"), ToastKind.Info);
                return;
            }

            LocText from = TherapyText.GetLongSummary(old.Parameters);
            LocText to = TherapyText.GetLongSummary(current);
            _services.Confirm?.Invoke(new ConfirmRequest
            {
                Title = new LocText("覆盖这个处方？", "Overwrite this preset?"),
                Message = I18n.T($"「{name.Zh}」现在是 {from.Zh}，会换成当前的 {to.Zh}。",
                    $"“{name.En}” holds {from.En}. It will be replaced by the current {to.En}."),
                ConfirmLabel = new LocText("覆盖", "Overwrite"),
                IsDanger = true,
                OnConfirm = () => Overwrite(index, old, name)
            });
        }

        private void Overwrite(int index, TherapyProfile old, LocText name)
        {
            _profiles.SaveCustomSlot(index, _services.Therapy.CaptureProfile(TherapyText.IsFromUpgrade(old) ? string.Empty : old.Name));
            OfferRestore(index, old, new LocText($"已覆盖「{name.Zh}」", $"“{name.En}” overwritten"));
        }

        private void AskClear(int index)
        {
            if (!_profiles.TryGetCustomSlot(index, out TherapyProfile old))
            {
                return;
            }

            LocText name = TherapyText.GetProfileName(old, index);
            LocText summary = TherapyText.GetLongSummary(old.Parameters);
            _services.Confirm?.Invoke(new ConfirmRequest
            {
                Title = new LocText("清空这个处方？", "Clear this preset?"),
                Message = I18n.T($"「{name.Zh}」（{summary.Zh}）会被删除。正在使用的参数不变。",
                    $"“{name.En}” ({summary.En}) will be deleted. The values in use stay as they are."),
                ConfirmLabel = new LocText("清空", "Clear"),
                IsDanger = true,
                OnConfirm = () =>
                {
                    _profiles.ClearCustomSlot(index);
                    OfferRestore(index, old, new LocText($"已清空「{name.Zh}」", $"“{name.En}” cleared"));
                }
            });
        }

        // Putting back the very same object keeps the name, the date and every bit of the values.
        private void OfferRestore(int index, TherapyProfile old, LocText message)
        {
            _services.ShowActionToast?.Invoke(message.Value, TherapyText.Undo, () => _profiles.SaveCustomSlot(index, old));
        }

        // Equal in both languages means typed by the user: tags in it are text.
        private static void ShowName(TMP_Text label, LocText name)
        {
            if (name.Zh == name.En)
            {
                UIBuilder.SetPlainText(label, name.Zh);
            }
            else
            {
                I18n.Bind(label, name);
            }
        }
    }
}
