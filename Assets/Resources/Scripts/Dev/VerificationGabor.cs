#if AMBLYOBYE_VERIFY
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using AmblyoBye.Gabor;
using AmblyoBye.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmblyoBye.Dev
{
    /// <summary>Answers like a person with a given threshold. Without any engine call, so that it can be tested on a computer.</summary>
    internal sealed class VerifyObserver
    {
        // Weibull function for a choice between two flashes, with the slope usual for contrast and a few slips.
        private const double Slope = 3.5;
        private const double Lapse = 0.01;

        // So many answers are right at the threshold: 0.7937 to the power of 3 is one half, and there the staircase settles.
        private const double ShareAtThreshold = 0.7937;

        private readonly System.Random _random;
        private readonly double _scale;

        internal VerifyObserver(double threshold, System.Random random)
        {
            Threshold = threshold;
            _random = random;
            _scale = threshold / Math.Pow(-Math.Log(1.0 - (ShareAtThreshold - 0.5) / (0.5 - Lapse)), 1.0 / Slope);
        }

        internal double Threshold { get; }

        internal double GetShareOfRightAnswers(double contrast)
        {
            return 0.5 + (0.5 - Lapse) * (1.0 - Math.Exp(-Math.Pow(contrast / _scale, Slope)));
        }

        internal bool IsRight(double contrast)
        {
            return _random.NextDouble() < GetShareOfRightAnswers(contrast);
        }
    }

    /// <summary>The commands "gabor ...": sessions in the arena without anybody in the headset.</summary>
    internal sealed class VerificationGabor
    {
        private const string CommandNames = "baseline, session, lab, eye, observer, answer, hold, release, pause, resume, exit, continue, wait, " +
                                            "state, measure, dither, display, press, stick";
        private const string Closed = "closed";
        private const string Opening = "opening";
        private const string Answer = "answer";
        private const string Feedback = "feedback";
        private const string Paused = "pause";
        private const string Card = "card";
        private const string Result = "result";
        private const string Trials = "trials";

        private static readonly string[] TrialPhases = { "ready", "first", "gap", "second", Answer, Feedback };
        private static readonly string[] OtherPhases = { Closed, Opening, Paused, Card, Result, "hold", "leaving" };

        // The arena gives up on a display that never settles after two seconds.
        private const float OpenSeconds = 15f;
        private const float CloseSeconds = 10f;
        private const float ReactSeconds = 3f;

        // Fixation, two flashes and the gap take less than two seconds.
        private const float TrialSeconds = 10f;

        // The observer: long enough for a frame without stimulus, and for a look at the card.
        private const float ThinkingSeconds = 0.15f;
        private const float CardSeconds = 2f;

        // A finger on a button, and a thumb on a stick: long enough for a rig that glides instead of jumping.
        private const float PressSeconds = 0.1f;
        private const float StickSeconds = 0.35f;

        // Longer than the fade of the Control Center, and shorter than the fixation and the flash of the next trial.
        private const float EffectSeconds = 0.45f;

        // A card ignores A and X for its first 0.7 seconds.
        private const float CardGuardSeconds = 1f;

        private const float RigMetres = 0.001f;
        private const float RigDegrees = 0.1f;

        private const int MostFlashFrames = 40;
        private const int ReportedBlocks = 7;

        private readonly VerificationApp _app;
        private readonly VerificationControllers _controllers = new VerificationControllers();

        // How often a flash has lasted so many frames since the arena opened.
        private readonly int[] _flashes = new int[MostFlashFrames + 1];
        private VerifyObserver _observer;
        private string _phase = Closed;
        private float _phaseSeconds;

        internal VerificationGabor(VerificationApp app)
        {
            _app = app;
        }

        internal bool IsOpen => Phase != Closed;

        private GaborArenaController Arena => VerificationApp.Require(_app.Services?.Gabor, "the arena");

        private GaborTrainingStore Store => VerificationApp.Require(_app.Services?.GaborStore, "the results of the Gabor training");

        private GaborProgram Program => VerificationApp.Require(_app.Services?.GaborProgram, "the Gabor programme");

        private string Phase
        {
            get
            {
                GaborArenaController arena = _app.Services?.Gabor;
                return arena != null ? arena.VerifyPhase : Closed;
            }
        }

        /// <summary>Call in every frame: counts the flashes, and answers when there is an observer. Allocates nothing.</summary>
        internal void Step(float deltaTime)
        {
            string previous = _phase;
            _phase = Phase;
            bool isNew = _phase != previous;
            _phaseSeconds = isNew ? 0f : _phaseSeconds + deltaTime;
            if (isNew)
            {
                CountFlash(previous);
            }

            if (_observer == null)
            {
                return;
            }

            GaborArenaController arena = _app.Services?.Gabor;
            if (_phase == Answer && _phaseSeconds >= ThinkingSeconds)
            {
                arena.VerifyAnswer(_observer.IsRight(arena.VerifyContrast) ? arena.VerifyTarget : 3 - arena.VerifyTarget);
            }
            else if (_phase == Card && _phaseSeconds >= CardSeconds)
            {
                arena.VerifyContinue();
            }
        }

        // The arena counts a flash in the frame that ends it.
        private void CountFlash(string previous)
        {
            if (_phase == Opening)
            {
                Array.Clear(_flashes, 0, _flashes.Length);
            }
            else if ((previous == "first" && _phase == "gap") || (previous == "second" && (_phase == Answer || _phase == Feedback)))
            {
                _flashes[Mathf.Clamp(_app.Services.Gabor.VerifyFrames, 0, MostFlashFrames)]++;
            }
        }

        /// <summary>Returns null when the command is done at once.</summary>
        internal IEnumerator Execute(VerifyArgs args, VerifyAnswer answer)
        {
            switch (args.Value(0, string.Empty))
            {
                case "baseline":
                    return Open(Program.CreateBaseline(Store.SelectedEye), answer);
                case "session":
                    return Open(Program.CreateTraining(Store.SelectedEye), answer);
                case "lab":
                    return Open(Program.CreateLab(), answer);
                case "eye":
                    Store.SelectedEye = ParseEye(args.Value(1, string.Empty));
                    answer.Add(DescribeProgram());
                    return null;
                case "observer":
                    SetObserver(args);
                    answer.Add(DescribeObserver());
                    return null;
                case "answer":
                    return GiveAnswer(args.Value(1, string.Empty), answer);
                case "hold":
                    return Hold(args, answer);
                case "release":
                    Arena.VerifyRelease();
                    answer.Add(DescribeTrial());
                    return null;
                case "pause":
                    Arena.Pause();
                    return WaitForPhase(Paused, ReactSeconds, answer);
                case "resume":
                    Arena.Resume();
                    return WaitForPhase(Trials, ReactSeconds, answer);
                case "exit":
                    return Exit(answer);
                case "continue":
                    return Continue(answer);
                case "wait":
                    return WaitForPhase(args.Value(1, string.Empty), args.Number(2, 60f), answer);
                case "state":
                    answer.Add(Describe());
                    return null;
                case "measure":
                    return Measure(args, answer);
                case "dither":
                    GaborMeasurement.SetDither(args.Number(1, 0f));
                    return null;
                case "display":
                    return SetDisplay(args, answer);
                case "press":
                    return Press(args, answer);
                case "stick":
                    return Push(IsRight(args), "stick", ParseDirection(args.Value(2, string.Empty)), answer);
                default:
                    throw new VerifyException("gabor needs one of: " + CommandNames);
            }
        }

        private static GaborEye ParseEye(string text)
        {
            return text switch
            {
                "left" => GaborEye.Left,
                "right" => GaborEye.Right,
                "both" => GaborEye.Both,
                _ => throw new VerifyException("gabor eye needs left, right or both")
            };
        }

        private void SetObserver(VerifyArgs args)
        {
            if (args.Value(1, string.Empty) == "off")
            {
                _observer = null;
                return;
            }

            float threshold = args.Number(1, 0f);
            if (threshold <= 0f || threshold >= 1f)
            {
                throw new VerifyException("gabor observer needs a threshold between 0 and 1, like 0.05, or off");
            }

            _observer = new VerifyObserver(threshold, new System.Random());
        }

        private IEnumerator Open(GaborSessionPlan plan, VerifyAnswer answer)
        {
            GaborArenaController arena = Arena;
            if (arena.IsOpen)
            {
                throw new VerifyException("the arena is open already, phase " + Phase);
            }

            if (!arena.Begin(plan))
            {
                throw new VerifyException("the arena refuses to open");
            }

            float start = Time.realtimeSinceStartup;
            yield return VerificationCommands.WaitFor(() => Phase != Opening, OpenSeconds, "the arena is still opening");
            if (Phase == Closed)
            {
                throw new VerifyException("the arena has closed again, the reason is in the log of the app");
            }

            answer.Add($"open after {VerifyText.Number(Time.realtimeSinceStartup - start)} s, {DescribeTrial()}; display: {GaborDisplay.Describe()}");
        }

        private IEnumerator Exit(VerifyAnswer answer)
        {
            GaborArenaController arena = Arena;
            if (!arena.IsOpen)
            {
                throw new VerifyException("the arena is closed");
            }

            arena.SaveAndExit();
            return WaitUntilGone(answer);
        }

        // The app is back when the arena says so, and it can be seen when the cover is gone. Then the arena switches itself off.
        private IEnumerator WaitUntilGone(VerifyAnswer answer)
        {
            GaborArenaController arena = Arena;
            float start = Time.realtimeSinceStartup;
            yield return VerificationCommands.WaitFor(() => !arena.IsOpen, CloseSeconds, "the arena is still open");
            yield return VerificationCommands.WaitFor(() => !arena.enabled, CloseSeconds, "the grey is still there");
            answer.Add($"closed after {VerifyText.Number(Time.realtimeSinceStartup - start)} s; display: {GaborDisplay.Describe()}");
            yield return VerificationCommands.WaitFor(
                () => VerificationUi.GetOpacity(VerificationUi.ControlCenter) > VerificationUi.Opaque &&
                      Object.FindFirstObjectByType<GaborTabView>(FindObjectsInactive.Exclude) != null,
                CloseSeconds, "the Gabor page is not back");
        }

        private IEnumerator Continue(VerifyAnswer answer)
        {
            GaborArenaController arena = Arena;
            string phase = Phase;
            if (phase != Card && phase != Result)
            {
                throw new VerifyException("there is no card, phase " + phase);
            }

            arena.VerifyContinue();
            return phase == Card ? WaitForPhase(Trials, ReactSeconds, answer) : WaitUntilGone(answer);
        }

        // "right" and "wrong" know where the pattern was.
        private IEnumerator GiveAnswer(string text, VerifyAnswer answer)
        {
            if (Array.IndexOf(new[] { "1", "2", "right", "wrong", "repeat" }, text) < 0)
            {
                throw new VerifyException("gabor answer needs 1, 2, right, wrong or repeat");
            }

            if (_observer != null)
            {
                throw new VerifyException("the observer answers, send gabor observer off first");
            }

            GaborArenaController arena = Arena;
            yield return WaitForPhase(Answer, TrialSeconds, null);
            string before = DescribeTrial();
            if (text == "repeat")
            {
                arena.VerifyRepeat();
                yield return WaitForPhase("ready", ReactSeconds, null);
                answer.Add(before + "; once more");
                yield break;
            }

            int target = arena.VerifyTarget;
            int interval = text == "right" ? target : text == "wrong" ? 3 - target : (int)VerifyText.ToNumber(text);
            if (!arena.VerifyAnswer(interval))
            {
                throw new VerifyException("the arena takes no answer, phase " + Phase);
            }

            yield return WaitForPhase(Feedback, ReactSeconds, null);
            answer.Add($"{before}; answer {interval} is {(interval == target ? "right" : "wrong")}; next level " +
                       Percent(arena.VerifyStaircase != null ? arena.VerifyStaircase.Contrast : 0f));
        }

        private IEnumerator Hold(VerifyArgs args, VerifyAnswer answer)
        {
            GaborArenaController arena = Arena;
            float contrast = args.Number(1, 0.45f);
            float cpd = args.Number(2, 3f);
            float orientation = args.Number(3, 0f);
            float flanker = args.Number(4, 0f);
            if (contrast < 0f || contrast > 1f || cpd <= 0f)
            {
                throw new VerifyException("gabor hold needs a contrast from 0 to 1 and a frequency above 0");
            }

            yield return VerificationCommands.WaitFor(() => Phase != Opening, OpenSeconds, "the arena is still opening");
            if (!arena.VerifyHold(contrast, cpd, orientation, flanker))
            {
                throw new VerifyException("nothing can be shown in phase " + Phase);
            }

            // What is sent now is on the display a few frames later.
            yield return VerificationCommands.Pause(0.1f);
            answer.Add($"{Percent(contrast)} {VerifyText.Number(cpd)} cpd {VerifyText.Number(orientation)} deg" +
                       (flanker > 0f ? $", flankers at {VerifyText.Number(flanker)} waves" : string.Empty) +
                       (cpd > GaborDisplay.MaxSafeCpd ? $", FINER THAN THE LIMIT OF {VerifyText.Number(GaborDisplay.MaxSafeCpd)} cpd" : string.Empty));
        }

        /// <param name="wanted">A phase, or "trials" for any part of a trial.</param>
        /// <param name="answer">Gets the state then. May be null.</param>
        private IEnumerator WaitForPhase(string wanted, float seconds, VerifyAnswer answer)
        {
            if (wanted != Trials && Array.IndexOf(TrialPhases, wanted) < 0 && Array.IndexOf(OtherPhases, wanted) < 0)
            {
                throw new VerifyException($"phases: {Trials}, {string.Join(", ", TrialPhases)}, {string.Join(", ", OtherPhases)}");
            }

            float end = Time.realtimeSinceStartup + seconds;

            // What was sent just now takes effect in the next frame.
            yield return null;
            yield return null;
            while (!IsReached())
            {
                if (Time.realtimeSinceStartup > end || StandsStill())
                {
                    throw new VerifyException($"no {wanted}, the arena is in phase {DescribeTrial()}");
                }

                yield return null;
            }

            answer?.Add(DescribeTrial());

            bool IsReached()
            {
                return wanted == Trials ? Array.IndexOf(TrialPhases, Phase) >= 0 : Phase == wanted;
            }
        }

        // Only a command gets it out of there, and that one would come after this one.
        private bool StandsStill()
        {
            string phase = Phase;
            return phase == Closed || phase == Paused || phase == "hold" || phase == Result || (_observer == null && (phase == Answer || phase == Card));
        }

        private static IEnumerator Measure(VerifyArgs args, VerifyAnswer answer)
        {
            string report = null;
            yield return GaborMeasurement.Measure(args.Number(1, 0.01f), args.Number(2, 3f), args.Number(3, 0f), (int)args.Number(4, 0f), text => report = text);
            if (report == null || !report.StartsWith("measure ", StringComparison.Ordinal))
            {
                throw new VerifyException(report ?? "the measurement says nothing");
            }

            answer.Add(report);
        }

        // Until the app ends. Also while the arena is open: then the headset makes new textures at once.
        private static IEnumerator SetDisplay(VerifyArgs args, VerifyAnswer answer)
        {
            float pixelsPerDegree = args.Number(1, 0f);
            var msaa = (int)args.Number(2, 1f);
            if (pixelsPerDegree < 10f || pixelsPerDegree > 50f || Array.IndexOf(new[] { 1, 2, 4, 8 }, msaa) < 0)
            {
                throw new VerifyException("gabor display needs 10 to 50 pixels per degree and 1, 2, 4 or 8 samples, like 24.5 1");
            }

            GaborDisplay.SetArenaTarget(pixelsPerDegree, msaa);
            yield return null;
            yield return VerificationCommands.WaitFor(() => GaborDisplay.IsSettled, ReactSeconds, "the display does not settle");
            answer.Add(GaborDisplay.Describe());
        }

        // ------------------------------------------------------------------------------------------ controllers

        private IEnumerator Press(VerifyArgs args, VerifyAnswer answer)
        {
            switch (args.Value(1, string.Empty))
            {
                case "on":
                    return Connect(answer);
                case "off":
                    answer.Add(_controllers.Remove());
                    return null;
                default:
                    string button = args.Value(2, string.Empty);
                    return VerificationControllers.IsButton(button)
                        ? Push(IsRight(args), button, Vector2.zero, answer)
                        : throw new VerifyException("gabor press needs on, off, or left or right and one of " + VerificationControllers.ButtonNames);
            }
        }

        private static bool IsRight(VerifyArgs args)
        {
            return args.Value(1, string.Empty) switch
            {
                "left" => false,
                "right" => true,
                _ => throw new VerifyException("which hand? left or right")
            };
        }

        private static Vector2 ParseDirection(string text)
        {
            return text switch
            {
                "up" => Vector2.up,
                "down" => Vector2.down,
                "left" => Vector2.left,
                "right" => Vector2.right,
                _ => throw new VerifyException("gabor stick needs a hand and up, down, left or right")
            };
        }

        // They stay until "gabor press off".
        private IEnumerator Connect(VerifyAnswer answer)
        {
            if (!_controllers.IsConnected)
            {
                answer.Add(_controllers.Connect());

                // The rig switches its own objects when a controller appears.
                yield return VerificationCommands.Pause(0.3f);
            }

            answer.Add("bound: " + VerificationControllers.DescribeBindings(out int unbound));
            if (unbound > 0)
            {
                answer.Fail(unbound + " ACTIONS ARE BOUND TO NOTHING");
            }
        }

        /// <summary>Presses, lets go, and compares what has happened with what this button is for.</summary>
        /// <param name="stick">The direction when the button is "stick".</param>
        private IEnumerator Push(bool isRight, string button, Vector2 stick, VerifyAnswer answer)
        {
            if (_observer != null && IsOpen)
            {
                throw new VerifyException("the observer answers, send gabor observer off first");
            }

            if (!_controllers.IsConnected)
            {
                yield return Connect(new VerifyAnswer());
            }

            string phase = Phase;
            if (Array.IndexOf(TrialPhases, phase) >= 0)
            {
                yield return WaitForPhase(Answer, TrialSeconds, null);
            }
            else if (phase == Card || phase == Result)
            {
                yield return VerificationCommands.Pause(CardGuardSeconds);
            }

            Situation before = Look();
            string listeners = _controllers.DescribeListeners(isRight, button);
            bool hasArrived;
            try
            {
                _controllers.Press(isRight, button, stick);
                yield return VerificationCommands.Pause(button == "stick" ? StickSeconds : PressSeconds);
                hasArrived = _controllers.IsPressed(isRight, button);
            }
            finally
            {
                _controllers.Release(isRight);
            }

            yield return VerificationCommands.Pause(EffectSeconds);
            Situation after = Look();
            answer.Add(Judge(isRight, button, stick, before, after, out bool isExpected));
            float moved = Vector3.Distance(before.Rig.position, after.Rig.position);
            float turned = Quaternion.Angle(before.Rig.rotation, after.Rig.rotation);
            answer.Add($"rig moved {VerifyText.Number(moved, "0.000")} m, turned {VerifyText.Number(turned, "0.0")} deg; heard by {listeners}");
            if (!hasArrived)
            {
                answer.Fail("THE INPUT SYSTEM HAS NOT TAKEN THE PRESS");
            }

            if (!isExpected)
            {
                answer.Fail("THAT IS NOT WHAT THE BUTTON IS FOR");
            }

            if (moved > RigMetres || turned > RigDegrees)
            {
                answer.Fail("THE RIG HAS MOVED");
            }
        }

        // What a button can change.
        private struct Situation
        {
            public string Phase;
            public int Block;
            public int Target;
            public int Answers;
            public int RightAnswers;
            public bool IsPanelOpen;
            public bool IsClearView;

            /// <summary>What the rig does to the head. The head itself always moves a little.</summary>
            public Pose Rig;
        }

        private Situation Look()
        {
            Transform head = VerificationApp.Require(Camera.main, "a main camera").transform;
            Transform rig = head.parent != null ? head.parent : head;
            var situation = new Situation
            {
                Phase = Phase,
                IsPanelOpen = VerificationUi.GetOpacity(VerificationUi.ControlCenter) > 0f,
                IsClearView = _app.Services?.Therapy != null && _app.Services.Therapy.IsClearViewActive,
                Rig = new Pose(rig.position, rig.rotation)
            };
            GaborArenaController arena = _app.Services?.Gabor;
            if (arena != null && arena.VerifyStaircase != null)
            {
                GaborBlockResult result = arena.VerifyStaircase.GetResult();
                situation.Block = arena.VerifyBlock;
                situation.Target = arena.VerifyTarget;
                situation.Answers = result.Trials + result.CatchTrials;
                situation.RightAnswers = result.Correct + result.CatchCorrect;
            }

            return situation;
        }

        private static string Judge(bool isRight, string button, Vector2 stick, in Situation before, in Situation after, out bool isExpected)
        {
            bool isPauseButton = button == "stickclick" || button == "menu";
            bool isInTrial = Array.IndexOf(TrialPhases, after.Phase) >= 0;
            string phases = before.Phase + " -> " + after.Phase;
            switch (before.Phase)
            {
                case Answer when isPauseButton:
                    isExpected = after.Phase == Paused && after.Answers == before.Answers;
                    return phases;
                case Answer when button == "secondary":
                    isExpected = after.Answers == before.Answers && isInTrial && after.Phase != Answer && after.Phase != Feedback;
                    return phases + (isExpected ? ", the same trial once more" : ", NO REPETITION");
                case Answer:
                    // Left hand, up and left mean the first flash.
                    int wanted = button != "stick" ? (isRight ? 2 : 1) : stick.y > 0f || stick.x < 0f ? 1 : 2;
                    int taken = after.Answers != before.Answers + 1 ? 0 : after.RightAnswers > before.RightAnswers ? before.Target : 3 - before.Target;
                    isExpected = taken == wanted;
                    return $"{phases}, answer {(taken > 0 ? taken.ToString() : "NONE")}, wanted {wanted}, the pattern was in {before.Target}, {after.Answers} answers so far";
                case Paused:
                    isExpected = isPauseButton ? isInTrial : after.Phase == Paused;
                    return phases;
                case Card when button == "primary":
                    isExpected = isInTrial && after.Block == before.Block + 1;
                    return $"{phases}, block {before.Block} -> {after.Block}";
                case Result when button == "primary":
                    isExpected = after.Phase == "leaving" || after.Phase == Closed;
                    return phases;
                case Closed:
                    isExpected = (after.IsPanelOpen != before.IsPanelOpen) == (button == "stickclick") &&
                                 (after.IsClearView != before.IsClearView) == (button == "secondary");
                    return $"Control Center {Word(before.IsPanelOpen)} -> {Word(after.IsPanelOpen)}, Clear View {Word(before.IsClearView)} -> {Word(after.IsClearView)}";
                default:
                    isExpected = true;
                    return phases;
            }

            static string Word(bool isOn) => isOn ? "on" : "off";
        }

        // ------------------------------------------------------------------------------------------ in words

        private string Describe()
        {
            return $"{DescribeTrial()}; {DescribeObserver()}; {DescribeProgram()}; display: {GaborDisplay.Describe()}; {DescribeBlocks()}";
        }

        private string DescribeTrial()
        {
            string phase = Phase;
            if (phase == Closed)
            {
                return phase;
            }

            GaborArenaController arena = _app.Services.Gabor;
            PsychophysicalStaircase staircase = arena.VerifyStaircase;
            var text = new StringBuilder(phase);
            text.Append(", ").Append(arena.IsTraining ? "time counts" : "time stands still");
            if (staircase == null)
            {
                return text.ToString();
            }

            text.Append($", block {arena.VerifyBlock} of {arena.VerifyBlockCount}, trial {staircase.Trials + 1}, contrast {Percent(arena.VerifyContrast)}")
                .Append(arena.VerifyIsCatch ? " (easy one in between)" : string.Empty)
                .Append($", level {Percent(staircase.Contrast)}, {staircase.Reversals} reversals, last flash {arena.VerifyFrames} frames, all flashes:");
            for (int frames = 0; frames < _flashes.Length; frames++)
            {
                if (_flashes[frames] > 0)
                {
                    text.Append($" {_flashes[frames]}x{frames}");
                }
            }

            return text.ToString();
        }

        private string DescribeObserver()
        {
            return _observer != null ? "observer with threshold " + Percent(_observer.Threshold) : "no observer";
        }

        private string DescribeProgram()
        {
            GaborEye eye = Store.SelectedEye;
            GaborProgramStatus status = Program.GetStatus(eye);
            return $"eye {eye}, {status.State}, session {status.SessionNumber} of {status.SessionCount}, next block {status.NextBlock + 1} of " +
                   $"{status.BlockCount}, {Store.GetCompletedSessions(eye)} sessions done, peak sensitivity {VerifyText.Number(status.PeakSensitivity, "0.0")}";
        }

        private string DescribeBlocks()
        {
            var blocks = new List<GaborBlockRecord>();
            Store.GetBlocks(Store.SelectedEye, blocks);
            List<string> last = blocks.GetRange(Mathf.Max(0, blocks.Count - ReportedBlocks), Mathf.Min(blocks.Count, ReportedBlocks)).ConvertAll(block =>
                $"{block.Kind} {VerifyText.Number(block.Cpd)} cpd{(block.FlankerLambda > 0f ? " +" + VerifyText.Number(block.FlankerLambda) : string.Empty)} " +
                $"{Percent(block.Threshold)}{(block.IsReliable ? string.Empty : " UNRELIABLE")} {block.Result.Trials} trials {block.Result.Reversals} reversals " +
                $"{VerifyText.Number(block.Result.ShownMs, "0.0")} ms {VerifyText.Number(block.Result.ActiveSeconds, "0")} s");
            return $"{blocks.Count} blocks{(last.Count > 0 ? ", the last: " + string.Join(", ", last) : string.Empty)}";
        }

        private static string Percent(double share)
        {
            return VerifyText.Number(share * 100.0, "0.00") + "%";
        }
    }
}
#endif
