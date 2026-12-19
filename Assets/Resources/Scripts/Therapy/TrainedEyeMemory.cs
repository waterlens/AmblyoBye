using System.Collections.Generic;
using AmblyoBye.Core;

namespace AmblyoBye.Therapy
{
    // Which eye the stages train. The bias alone cannot tell: a slider passes the middle by accident and may rest on the
    // wrong side for a moment. A known eye changes only with a choice of the user or after real training on the other side.
    internal sealed class TrainedEyeMemory
    {
        private const float LearningSeconds = 30f;

        // The toast of the last change can still offer its undo when the next change has begun.
        private const int MaxCaptures = 4;

        private readonly AppSettingsStore _store;

        // The eye of the treatment found at the start, if any. Saved with the first change: the start itself writes nothing.
        private readonly AmblyopicEye _initialEye;

        private readonly List<(TherapyProfile Profile, AmblyopicEye Eye)> _captures =
            new List<(TherapyProfile, AmblyopicEye)>(MaxCaptures);

        // Where a slider points while no eye is known. Not saved, so overshooting on the first drag teaches nothing wrong.
        private AmblyopicEye _sliderEye;

        private float _trainedSec;

        public TrainedEyeMemory(AppSettingsStore store, AmblyopicEye initialEye)
        {
            _store = store;
            _initialEye = initialEye;
        }

        // Balanced = not known.
        public AmblyopicEye Eye => KnownEye != AmblyopicEye.Balanced ? KnownEye : _sliderEye;

        private AmblyopicEye KnownEye => _store.LastTrainedEye != AmblyopicEye.Balanced ? _store.LastTrainedEye : _initialEye;

        // The user picked an eye, or a stage, preset or prescription that favours it. Balanced leaves the known eye as it is.
        public void Choose(AmblyopicEye eye)
        {
            if (!_store.HasAmblyopicEye || _store.AmblyopicEye != eye)
            {
                _store.AmblyopicEye = eye;
            }
        }

        // After every change of the bias, whatever caused it.
        public void OnBiasChanged(AmblyopicEye favouredEye)
        {
            _trainedSec = 0f;
            if (_store.LastTrainedEye != AmblyopicEye.Balanced)
            {
                return;
            }

            if (_initialEye != AmblyopicEye.Balanced)
            {
                // From now on the stored bias may belong to the other eye.
                Choose(_initialEye);
            }
            else if (favouredEye != AmblyopicEye.Balanced)
            {
                _sliderEye = favouredEye;
            }
        }

        // Time in which a movie was really seen with the present bias.
        public void AddTraining(AmblyopicEye favouredEye, float deltaTime)
        {
            if (favouredEye == AmblyopicEye.Balanced || favouredEye == KnownEye)
            {
                return;
            }

            _trainedSec += deltaTime;
            if (_trainedSec >= LearningSeconds)
            {
                Choose(favouredEye);
            }
        }

        public void Capture(TherapyProfile profile)
        {
            if (_captures.Count == MaxCaptures)
            {
                _captures.RemoveAt(0);
            }

            _captures.Add((profile, Eye));
        }

        // False for a profile that was not captured here. Going back to a captured one is no choice: it may have been taken
        // while the slider was on the other side for a moment.
        public bool TryRestore(TherapyProfile profile, AmblyopicEye favouredEye)
        {
            int index = _captures.FindIndex(capture => ReferenceEquals(capture.Profile, profile));
            if (index < 0)
            {
                return false;
            }

            AmblyopicEye eye = _captures[index].Eye;
            if (KnownEye == AmblyopicEye.Balanced)
            {
                _sliderEye = eye;
            }
            else if (eye != AmblyopicEye.Balanced)
            {
                Choose(eye);
            }

            if (favouredEye == AmblyopicEye.Balanced)
            {
                Choose(AmblyopicEye.Balanced);
            }

            return true;
        }
    }
}
