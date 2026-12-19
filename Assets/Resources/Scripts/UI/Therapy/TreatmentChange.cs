using AmblyoBye.Core;
using AmblyoBye.Therapy;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One change of the treatment that can be taken back from the toast. Knows no widgets, because the toast outlives the page.
    /// </summary>
    internal sealed class TreatmentChange
    {
        private readonly AppServices _services;
        private readonly TherapyProfile _before;
        private readonly AmblyopicEye _lastTrainedEye;

        private TreatmentChange(AppServices services)
        {
            _services = services;
            _before = services.Therapy.CaptureProfile(string.Empty);
            _lastTrainedEye = services.Settings.LastTrainedEye;
        }

        public TherapyParameters Before => _before.Parameters;

        public bool HasEffect => _services.Therapy.Parameters != _before.Parameters || _services.Therapy.SmoothMorph != _before.SmoothMorph;

        /// <summary>Remembers the exact present state. Call it before the engine is touched.</summary>
        public static TreatmentChange Begin(AppServices services)
        {
            return new TreatmentChange(services);
        }

        public void Announce(LocText message)
        {
            if (HasEffect)
            {
                _services.ShowActionToast?.Invoke(message.Value, TherapyText.Undo, Revert);
            }
            else
            {
                _services.ShowToast?.Invoke(I18n.T("已经是这组参数", "These values are already in use"), ToastKind.Info);
            }
        }

        private void Revert()
        {
            DichopticController therapy = _services.Therapy;
            if (therapy == null)
            {
                return;
            }

            therapy.ApplyProfile(_before);
            RestoreLastTrainedEye();
            string ratio = TherapyText.GetRatio(_before.Parameters.EyeBias);
            _services.ShowToast?.Invoke(I18n.T($"已撤销，回到 {ratio}", $"Undone, back to {ratio}"), ToastKind.Success);
        }

        // On the way back to balanced the engine remembers the eye of the change that is being undone, and the stages would then
        // train the wrong eye. The setting only learns an eye by being set to it. An eye that was never known cannot be unlearned.
        private void RestoreLastTrainedEye()
        {
            AppSettingsStore settings = _services.Settings;
            bool isBalanced = TherapyText.GetTrainedEye(_before.Parameters.EyeBias) == AmblyopicEye.Balanced;
            if (isBalanced && _lastTrainedEye != AmblyopicEye.Balanced && settings.LastTrainedEye != _lastTrainedEye)
            {
                settings.AmblyopicEye = _lastTrainedEye;
                settings.AmblyopicEye = AmblyopicEye.Balanced;
            }
        }
    }
}
