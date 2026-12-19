#if AMBLYOBYE_VERIFY
namespace AmblyoBye.Gabor
{
    // What the test hook sees and does. Nothing of it exists in the released app.
    public sealed partial class GaborArenaController
    {
        private const float FlankerContrast = 0.45f;

        private State _heldFrom;

        internal string VerifyPhase
        {
            get
            {
                switch (_state)
                {
                    case State.Closed:
                        return "closed";
                    case State.Covering:
                    case State.Switching:
                        return "opening";
                    case State.Adapting:
                        return "ready";
                    case State.Paused:
                        return "pause";
                    case State.Resting:
                        return "card";
                    case State.Finished:
                        return "result";
                    case State.Held:
                        return "hold";
                    case State.Leaving:
                        return "leaving";
                    default:
                        return GetTrialPhase(_run.Phase);
                }
            }
        }

        // 1 or 2: the right answer of this trial.
        internal int VerifyTarget => _run != null ? _run.TargetInterval : 0;

        // From 1.
        internal int VerifyBlock => _blockIndex + 1;

        internal int VerifyBlockCount => _plan != null ? _plan.Blocks.Count : 0;

        // So many frames of the display the last flash has really lasted.
        internal int VerifyFrames => _shownFrames;

        internal bool VerifyIsCatch => _run != null && _run.Staircase.IsCatch;

        internal float VerifyContrast => _run != null ? _run.Contrast : 0f;

        internal PsychophysicalStaircase VerifyStaircase => _run?.Staircase;

        // false when no answer is expected now. Otherwise it arrives like a press in the next frame.
        internal bool VerifyAnswer(int interval)
        {
            if (_state != State.Running || !_run.CanAnswer)
            {
                return false;
            }

            _injected |= interval == 1 ? GaborPress.First : GaborPress.Second;
            return true;
        }

        internal void VerifyRepeat()
        {
            _injected |= GaborPress.Repeat;
        }

        // Like the blue button of the card.
        internal void VerifyContinue()
        {
            Continue();
        }

        // The sequence stops and this pattern stays until VerifyRelease.
        internal bool VerifyHold(float contrast, float cpd, float orientationDeg, float flankerLambda)
        {
            if (!IsOpen || _stage == null || _state == State.Covering || _state == State.Switching || _state == State.Leaving)
            {
                return false;
            }

            if (_state != State.Held)
            {
                _heldFrom = _state;
                StopTrial();
                CloseCards();
                Enter(State.Held);
            }

            _stage.SetPattern(cpd, orientationDeg, flankerLambda);
            _stage.Show(contrast, flankerLambda > 0f ? FlankerContrast : 0f);
            SetFixation(1f);
            return true;
        }

        // Nothing of it counts: the trial begins again, or the bar or the card is back.
        internal void VerifyRelease()
        {
            if (_state != State.Held)
            {
                return;
            }

            _stage.Hide();
            ShowPattern();
            switch (_heldFrom)
            {
                case State.Paused:
                    OpenBar();
                    break;
                case State.Resting:
                case State.Finished:
                    OpenCard();
                    break;
                default:
                    if (_run.IsDecided)
                    {
                        // Held during the last feedback.
                        OpenCard();
                    }
                    else
                    {
                        Adapt(AdaptingSeconds);
                    }

                    break;
            }
        }

        private static string GetTrialPhase(GaborPhase phase)
        {
            switch (phase)
            {
                case GaborPhase.First:
                    return "first";
                case GaborPhase.Gap:
                    return "gap";
                case GaborPhase.Second:
                    return "second";
                case GaborPhase.Answer:
                    return "answer";
                case GaborPhase.Feedback:
                    return "feedback";
                default:
                    return "ready";
            }
        }
    }
}
#endif
