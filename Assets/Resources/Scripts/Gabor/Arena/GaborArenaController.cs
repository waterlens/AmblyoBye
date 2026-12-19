using System;
using System.Collections.Generic;
using System.IO;
using AmblyoBye.Cinema;
using AmblyoBye.UI;
using UnityEngine;

namespace AmblyoBye.Gabor
{
    /// <summary>
    /// A Gabor session from the first grey to the result: takes the rest of the app out of sight, runs the blocks of the plan one
    /// after another and puts everything back when the viewer leaves.
    /// </summary>
    /// <remarks>
    /// Buttons and calls from outside only change what the arena is going to do; rays and controllers are switched in the next
    /// Update. Everything that is taken from the app is given back in <see cref="GiveBack"/>, also after a fault.
    /// </remarks>
    public sealed partial class GaborArenaController : MonoBehaviour
    {
        // The eyes get used to the grey before the first trial, and for a moment after every dark card.
        private const float FirstAdaptingSeconds = 1.5f;
        private const float AdaptingSeconds = 0.8f;
        private const float FixationFadeSeconds = 0.4f;

        // Until the new resolution is on the display. The second one is for a display that never reports it.
        private const int FewestSettlingFrames = 10;
        private const int MostSettlingFrames = 150;

        // The pose of the head follows a recentring of the system a few frames later.
        private const int OriginFrames = 5;

        // The last answer may have been given with A or X. It must not press the blue button of the card as well.
        private const float CardGuardSeconds = 0.7f;

        // While the arena waits for an answer, the hairlines breathe between 60 % and 100 %.
        private const float WaitingPeriodSeconds = 2f;

        // The headset may have slept since the last frame.
        private const float LongestFrameSeconds = 0.1f;

        private enum State
        {
            Closed,

            // The grey comes up in front of the app.
            Covering,

            // Behind the grey: room, resolution and stage change.
            Switching,
            Adapting,
            Running,
            Paused,
            Resting,
            Finished,

            // A test keeps one picture on the stage.
            Held,

            // The grey comes back, then everything else does.
            Leaving,
        }

        private readonly GaborBackstage _backstage = new GaborBackstage();
        private readonly GaborCover _cover = new GaborCover();
        private readonly GaborViewerWatch _viewer = new GaborViewerWatch();
        private readonly HeadTracker _head = new HeadTracker();
        private readonly System.Random _random = new System.Random();
        private readonly Func<float, int> _getFrames = GaborDisplay.GetFrames;
        private readonly List<GaborBlock> _doneBlocks = new List<GaborBlock>();
        private readonly List<GaborBlockResult> _doneResults = new List<GaborBlockResult>();

        private AppServices _services;
        private GaborTelemetry _telemetry;
        private GaborInput _input;
        private GaborStage _stage;
        private GaborSignals _signals;
        private GaborCards _cards;

        private State _state;
        private float _stateSeconds;
        private int _stateFrames;
        private float _adaptingSeconds;
        private bool _pausesWhenReady;
        private bool _leavesWhenReady;
        private bool _areHandsVisible;
        private bool _isDisplayChanged;
        private int _originFrames;

        private GaborSessionPlan _plan;
        private int _blockIndex;
        private GaborBlockRun _run;
        private Vector3 _direction = Vector3.forward;
        private Vector3 _up = Vector3.up;
        private GaborPress _injected;

        private bool _isFlashing;
        private double _flashStart;
        private int _shownFrames;
        private float _fixation = -1f;
        private float _waitingSeconds;

        /// <summary>true at the start of opening, false after everything behind the arena is back.</summary>
        public event Action<bool> OpenChanged;

        public bool IsOpen { get; private set; }

        /// <summary>Trials are running: not paused, no card, headset worn, and the viewer answers.</summary>
        public bool IsTraining => _state == State.Running && _run.IsActive && _viewer.IsThere;

        public static GaborArenaController Create(GameObject host, AppServices services)
        {
            var arena = host.AddComponent<GaborArenaController>();
            arena._services = services;
            arena._telemetry = new GaborTelemetry(new GaborTelemetryLog(Path.Combine(StorageHandler.SettingsRoot, GaborTelemetryLog.FileName)));
            arena.enabled = false;
            return arena;
        }

        // ------------------------------------------------------------------------------------------ commands

        /// <summary>false = not possible now.</summary>
        public bool Begin(GaborSessionPlan plan)
        {
            Camera head = _head.MainCamera;
            if (IsOpen || plan == null || head == null || plan.FirstBlock < 0 || plan.FirstBlock >= plan.Blocks.Count)
            {
                return false;
            }

            try
            {
                _cover.Prepare(head);
                _input ??= new GaborInput();
                _input.Enable();
            }
            catch (Exception exception)
            {
                LogFailure("Opening the arena", exception);
                return false;
            }

            _plan = plan;
            _doneBlocks.Clear();
            _doneResults.Clear();
            _run = null;
            _pausesWhenReady = false;
            _leavesWhenReady = false;
            _injected = GaborPress.None;
            _viewer.Reset();

            // Only what happens from now on counts as a recentring.
            _head.FindHeadset();
            _head.TakeOriginMoved();
            _originFrames = 0;

            // The panel is still where the viewer has just read it.
            AimAtPanel();

            IsOpen = true;
            enabled = true;
            Enter(State.Covering);
            _cover.Close();
            Attempt("Opening the arena", () => OpenChanged?.Invoke(true));
            Attempt("Control Center", () => _services.CloseControlCenter?.Invoke());
            Attempt("Movie", () =>
            {
                if (_services.Playback != null)
                {
                    _services.Playback.Pause();
                }
            });
            return true;
        }

        /// <summary>Interrupts the trial and opens the bar. Safe in every state, also twice.</summary>
        public void Pause()
        {
            switch (_state)
            {
                case State.Covering:
                case State.Switching:
                    _pausesWhenReady = true;
                    break;
                case State.Adapting:
                case State.Running:
                    StopTrial();
                    if (_run.IsDecided)
                    {
                        // Only the last feedback was still running.
                        OpenCard();
                    }
                    else
                    {
                        OpenBar();
                    }

                    break;
            }
        }

        public void Resume()
        {
            _pausesWhenReady = false;
            if (_state == State.Paused)
            {
                Adapt(AdaptingSeconds);
            }
        }

        /// <summary>Brings the stage to where the bar is, or to the gaze when no bar is open.</summary>
        public void Recenter()
        {
            switch (_state)
            {
                case State.Adapting:
                case State.Running:
                case State.Held:
                    AimAtGaze();
                    break;
                case State.Paused:
                case State.Resting:
                case State.Finished:
                    if (TryGetHead(out HeadPose head))
                    {
                        Aim(_cards.Position - head.Position, _cards.Up);
                    }

                    break;
            }
        }

        /// <summary>Back to the app. Finished blocks are stored already; the running one is dropped.</summary>
        public void SaveAndExit()
        {
            switch (_state)
            {
                case State.Closed:
                case State.Leaving:
                    break;
                case State.Covering:
                case State.Switching:
                    _leavesWhenReady = true;
                    break;
                default:
                    StopTrial();
                    Leave();
                    break;
            }
        }

        // "Continue" between two blocks, "Done" at the end.
        private void Continue()
        {
            if (_state == State.Resting)
            {
                BeginBlock(_blockIndex + 1);
                Adapt(AdaptingSeconds);
            }
            else if (_state == State.Finished)
            {
                Leave();
            }
        }

        // The laboratory runs the same block once more.
        private void RunAgain()
        {
            if (_state == State.Finished && _plan.Kind == GaborSessionKind.Lab)
            {
                _doneBlocks.Clear();
                _doneResults.Clear();
                BeginBlock(_plan.FirstBlock);
                Adapt(AdaptingSeconds);
            }
        }

        // ------------------------------------------------------------------------------------------ every frame

        // Switched off while the arena is closed.
        private void Update()
        {
            try
            {
                Step(Mathf.Min(Time.unscaledDeltaTime, LongestFrameSeconds));
            }
            catch (Exception exception)
            {
                // Nobody may be locked into the grey.
                LogFailure("The arena", exception);
                _cover.Remove();
                GiveBack();
                ReturnRays();
            }
        }

        private void Step(float deltaTime)
        {
            _stateSeconds += deltaTime;
            _stateFrames++;
            _cover.Step(deltaTime);
            if (_state == State.Closed)
            {
                FinishClosing();
                return;
            }

            // In every state, so that a button counts as released as soon as it is.
            GaborPress press = _input.Read() | _injected;
            _injected = GaborPress.None;
            if (_viewer.HasLeft(deltaTime))
            {
                Pause();
            }

            FollowOrigin();
            ShowHands();
            switch (_state)
            {
                case State.Covering:
                    if (_cover.IsClosed)
                    {
                        Enter(State.Switching);
                    }

                    break;
                case State.Switching:
                    Switch();
                    break;
                case State.Adapting:
                    UpdateAdapting(press);
                    break;
                case State.Running:
                    UpdateTrial(press, deltaTime);
                    break;
                case State.Paused:
                case State.Resting:
                case State.Finished:
                    UpdateCard(press, deltaTime);
                    break;
                case State.Leaving:
                    if (_cover.IsClosed)
                    {
                        GiveBack();
                    }

                    break;
            }
        }

        private void Enter(State state)
        {
            _state = state;
            _stateSeconds = 0f;
            _stateFrames = 0;
        }

        // ------------------------------------------------------------------------------------------ opening and leaving

        // One step per frame. Nobody sees it, but short frames keep the head tracking smooth.
        private void Switch()
        {
            if (_leavesWhenReady)
            {
                Leave();
                return;
            }

            switch (_stateFrames)
            {
                case 1:
                    _backstage.Hide(_head.MainCamera, _services.Cinema);
                    _areHandsVisible = false;
                    break;
                case 2:
                    Build();
                    break;
                case 3:
                    _isDisplayChanged = true;
                    GaborDisplay.EnterArena();
                    break;
                case 4:
                    _stage.SetEye(_plan.Eye);
                    _stage.Hide();
                    SetFixation(0f);
                    _stage.Place(_direction, _up);
                    _stage.SetVisible(true);
                    break;
                default:
                    // Only now the real resolution and refresh rate are known, and shaders can be made for this kind of picture.
                    if (!IsDisplaySettled() || WarmUp())
                    {
                        break;
                    }

                    BeginBlock(_plan.FirstBlock);
                    if (_pausesWhenReady)
                    {
                        OpenBar();
                    }
                    else
                    {
                        Adapt(FirstAdaptingSeconds);
                    }

                    _cover.Open();
                    break;
            }
        }

        // Returns true while it needs another frame.
        private bool WarmUp()
        {
            bool isBusy = _cards.WarmUp(GetHead(), GetTitle(_plan), _plan);
            _backstage.WarmUpHands(isBusy);
            return isBusy;
        }

        private void Build()
        {
            if (_stage == null)
            {
                _stage = GaborStage.Create(transform);
            }

            if (!_stage.IsUsable)
            {
                // Better no arena than a grey without patterns.
                throw new InvalidOperationException("The stage has no shader.");
            }

            GaborBackstage.SetLayer(_stage.transform);
            if (_signals == null)
            {
                _signals = GaborSignals.Create(transform);
            }

            if (_cards == null)
            {
                _cards = GaborCards.Create(transform);
                _cards.Resumed += Resume;
                _cards.Recentred += Recenter;
                _cards.Exited += SaveAndExit;
                _cards.Continued += Continue;
                _cards.AgainChosen += RunAgain;
            }
        }

        private void Leave()
        {
            CloseCards();
            Enter(State.Leaving);
            _cover.Close();
        }

        // Every step by itself: whatever fails, the viewer gets the app back. Only the rays wait until the grey opens, or
        // the next press could hit a button that nobody sees.
        private void GiveBack()
        {
            // First, because it also writes down the resolution. Does nothing after a finished block.
            Attempt("Trial log", () => _telemetry.EndBlock(_run));
            Attempt("Stage", () =>
            {
                if (_stage != null && _stage.IsUsable)
                {
                    _stage.Hide();
                    _stage.SetVisible(false);
                }
            });
            Attempt("Cards", CloseCards);
            Attempt("Display", RestoreDisplay);
            Attempt("Room", _backstage.Restore);
            Attempt("Controllers", () => _input?.Disable());

            _run = null;
            _isFlashing = false;
            _fixation = -1f;
            Enter(State.Closed);
            bool wasOpen = IsOpen;
            IsOpen = false;
            if (!wasOpen)
            {
                return;
            }

            Attempt("Closing the arena", () => OpenChanged?.Invoke(false));
            Attempt("Control Center", () => _services.OpenControlCenter?.Invoke(ControlCenterTab.Gabor));
        }

        private void ReturnRays()
        {
            Attempt("Rays", _backstage.ReturnRays);
        }

        private void RestoreDisplay()
        {
            if (_isDisplayChanged)
            {
                _isDisplayChanged = false;
                GaborDisplay.LeaveArena();
            }
        }

        // The grey stays until the old resolution is back on the display.
        private void FinishClosing()
        {
            if (IsDisplaySettled())
            {
                _cover.Open();
                _backstage.ReturnRays();
                enabled = !_cover.IsGone;
            }
        }

        // Since the beginning of this state.
        private bool IsDisplaySettled()
        {
            return _stateFrames >= FewestSettlingFrames && (GaborDisplay.IsSettled || _stateFrames >= MostSettlingFrames);
        }

        private void OnApplicationPause(bool isPaused)
        {
            if (isPaused)
            {
                Pause();
                Attempt("Trial log", _telemetry.Flush);
            }
        }

        private void OnDestroy()
        {
            // The rest of the scene is going as well.
            OpenChanged = null;
            _services = new AppServices();
            GiveBack();
            ReturnRays();
            _cover.Remove();
            Attempt("Trial log", _telemetry.Flush);
            Attempt("Controllers", () => _input?.Dispose());
            _head.Forget();
        }

        // ------------------------------------------------------------------------------------------ blocks and trials

        private void BeginBlock(int index)
        {
            _blockIndex = index;
            _run = new GaborBlockRun(_plan.Blocks[index], _getFrames, _random);
            _telemetry.BeginBlock(_plan, index);

            // The hairlines stand around the pattern. They have to be in their place before they come up.
            ShowPattern();
        }

        private void ShowPattern()
        {
            _stage.SetPattern(_run.Block.Cpd, _run.Orientation, _run.Block.FlankerLambda);
        }

        private void Adapt(float seconds)
        {
            CloseCards();
            _input.RequireRelease();
            _adaptingSeconds = seconds;
            Enter(State.Adapting);
        }

        private void UpdateAdapting(GaborPress press)
        {
            if ((press & GaborPress.Pause) != 0)
            {
                Pause();
                return;
            }

            // Something to look at before the first trial. In its place nothing moves any more when it begins.
            float shown = (_stateSeconds - (_adaptingSeconds - FixationFadeSeconds)) / FixationFadeSeconds;
            SetFixation(Mathf.Max(_fixation, Mathf.Clamp01(shown)));
            if (_stateSeconds >= _adaptingSeconds)
            {
                Enter(State.Running);
            }
        }

        private void UpdateTrial(GaborPress press, float deltaTime)
        {
            if ((press & GaborPress.Pause) != 0)
            {
                Pause();
                return;
            }

            GaborFrame frame = _run.Advance(press, deltaTime, Time.unscaledTimeAsDouble);
            if (frame.IsBlockOver)
            {
                OpenCard();
                return;
            }

            GaborBlock block = _run.Block;
            if (frame.IsNewTrial)
            {
                ShowPattern();
            }

            ShowFlash(block);
            _signals.Play(frame.Cue, _input.LastHand);
            _waitingSeconds = frame.Phase == GaborPhase.Answer ? _waitingSeconds + deltaTime : 0f;
            SetFixation(0.8f + 0.2f * Mathf.Cos(_waitingSeconds * 2f * Mathf.PI / WaitingPeriodSeconds));
            if (frame.IsAnswered)
            {
                _telemetry.Add(_run.LastTrial);
            }

            if (frame.IsLastAnswer)
            {
                Store();
            }
        }

        private void ShowFlash(GaborBlock block)
        {
            bool isFlash = _run.IsFlash;
            if (isFlash == _isFlashing)
            {
                return;
            }

            _isFlashing = isFlash;
            double now = Time.unscaledTimeAsDouble;
            if (isFlash)
            {
                _flashStart = now;
                _stage.Show(_run.ShowsTarget ? _run.Contrast : 0f, block.FlankerContrast);
            }
            else
            {
                // More than planned when the app was too slow for a frame and the display repeated one.
                _shownFrames = (int)Math.Round((now - _flashStart) * GaborDisplay.RefreshRate);
                _telemetry.AddFlash(_shownFrames, _run.FlashFrames);
                _stage.Hide();
            }
        }

        private void StopTrial()
        {
            if (_run != null)
            {
                _run.Interrupt();
            }

            _isFlashing = false;
            _stage.Hide();
        }

        // At once, before the feedback and the card: whatever happens now, the block is not lost.
        private void Store()
        {
            GaborBlockResult result = _run.GetResult();
            result.ShownMs = GaborDisplay.GetMs(_run.FlashFrames);
            _doneBlocks.Add(_run.Block);
            _doneResults.Add(result);
            Attempt("Storing a block", () => _services.GaborStore?.AddBlock(_plan, _blockIndex, result));
            Attempt("Trial log", () => _telemetry.EndBlock(_run));
        }

        private void SetFixation(float strength)
        {
            if (_fixation != strength)
            {
                _fixation = strength;
                _stage.SetFixation(strength);
            }
        }

        // ------------------------------------------------------------------------------------------ bar and cards

        private void OpenBar()
        {
            Enter(State.Paused);
            _input.RequireRelease();

            // The hairlines show where the stage is, and so whether it has to be recentred.
            SetFixation(1f);
            _cards.OpenBar(GetHead(), _run?.Block);
        }

        private void OpenCard()
        {
            StopTrial();
            SetFixation(0f);
            _input.RequireRelease();
            bool isLast = _blockIndex >= _plan.Blocks.Count - 1;
            Enter(isLast ? State.Finished : State.Resting);
            if (isLast)
            {
                _cards.OpenResult(GetHead(), GetTitle(_plan), _doneBlocks, _doneResults, _plan.Kind == GaborSessionKind.Lab);
            }
            else
            {
                _cards.OpenRest(GetHead(), _blockIndex + 1, _plan.Blocks.Count, _run.Block, _doneResults[_doneResults.Count - 1], _plan.RestSeconds);
            }
        }

        private void CloseCards()
        {
            if (_cards != null)
            {
                _cards.Close();
            }
        }

        private void UpdateCard(GaborPress press, float deltaTime)
        {
            _cards.Follow(GetHead(), deltaTime);
            if (_state == State.Paused)
            {
                // The button that has opened the bar also closes it.
                if ((press & GaborPress.Pause) != 0)
                {
                    Resume();
                }

                return;
            }

            if (_state == State.Resting)
            {
                _cards.ShowSeconds(_plan.RestSeconds - _stateSeconds);
            }

            if ((press & GaborPress.Primary) != 0 && _stateSeconds >= CardGuardSeconds)
            {
                Continue();
            }
        }

        private static LocText GetTitle(GaborSessionPlan plan)
        {
            switch (plan.Kind)
            {
                case GaborSessionKind.Baseline:
                    return new LocText("基线测评", "Baseline CSF");
                case GaborSessionKind.Lab:
                    return new LocText("自由实验", "Lab");
                default:
                    return new LocText("第 " + plan.SessionNumber + " 节", "Session " + plan.SessionNumber);
            }
        }

        private void ShowHands()
        {
            bool isCardOpen = _state == State.Paused || _state == State.Resting || _state == State.Finished;
            if (_areHandsVisible != isCardOpen)
            {
                _areHandsVisible = isCardOpen;
                _backstage.SetHandsVisible(isCardOpen);
            }
        }

        // ------------------------------------------------------------------------------------------ place

        private void FollowOrigin()
        {
            _head.FindHeadset();
            if (_head.TakeOriginMoved())
            {
                _originFrames = OriginFrames;
            }

            if (_originFrames == 0 || --_originFrames > 0)
            {
                return;
            }

            AimAtGaze();
            if (_state == State.Paused || _state == State.Resting || _state == State.Finished)
            {
                _cards.Place(GetHead());
            }
        }

        private void AimAtPanel()
        {
            if (_services.Cinema == null || _services.Cinema.PanelAnchor == null || !TryGetHead(out HeadPose head))
            {
                AimAtGaze();
                return;
            }

            Transform panel = _services.Cinema.PanelAnchor;
            Aim(panel.position - head.Position, panel.up);
        }

        private void AimAtGaze()
        {
            HeadPose head = GetHead();
            Aim(head.Forward, GaborCardPlace.GetUp(head, head.Forward));

            // The picture has jumped: the trial begins again.
            if (_state == State.Running || _state == State.Adapting)
            {
                StopTrial();
                if (_run.IsDecided)
                {
                    OpenCard();
                }
                else
                {
                    Adapt(AdaptingSeconds);
                }
            }
        }

        private void Aim(Vector3 direction, Vector3 up)
        {
            _direction = direction.normalized;
            _up = GaborCardPlace.GetAcross(up, _direction);
            if (_stage != null)
            {
                _stage.Place(_direction, _up);
            }
        }

        private bool TryGetHead(out HeadPose head)
        {
            return _head.TryGetPose(out head);
        }

        // Without a camera nothing can be seen anyway; the arena only has to survive it.
        private HeadPose GetHead()
        {
            return TryGetHead(out HeadPose head) ? head : new HeadPose(Vector3.zero, Vector3.forward, Vector3.up);
        }

        // ------------------------------------------------------------------------------------------ helpers

        private static void Attempt(string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                LogFailure(name, exception);
            }
        }

        private static void LogFailure(string name, Exception exception)
        {
            Debug.LogError("[GaborArena] " + name + " failed: " + exception);
        }
    }
}
