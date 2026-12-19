using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Cubic-out tweens without garbage. A new tween on the same target and channel replaces the running one and continues from
    /// the current value. Nothing runs, and no canvas is touched, while every tween has ended.
    /// </summary>
    public static class UIAnimator
    {
        public const float PanelSeconds = 0.18f;
        public const float HoverSeconds = 0.11f;

        private static readonly List<IUITickable> Tickables = new List<IUITickable>(32);
        private static readonly List<Action> Finished = new List<Action>(8);
        private static Tween[] _tweens = new Tween[32];
        private static int _count;

        private enum Channel
        {
            Alpha,
            Scale,
            Position,
            Size,
            Color
        }

        private struct Tween
        {
            public UnityEngine.Object Target;
            public Channel Channel;
            public Vector4 From;
            public Vector4 To;
            public float Elapsed;
            public float Seconds;
            public Action OnDone;
        }

        public static bool IsIdle => _count == 0 && Tickables.Count == 0;

        public static void Alpha(CanvasGroup target, float to, float seconds = PanelSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Start(target, Channel.Alpha, new Vector4(target.alpha, 0f), new Vector4(to, 0f), seconds, delay, onDone);
            }
        }

        /// <summary>Uniform local scale.</summary>
        public static void Scale(Transform target, float to, float seconds = HoverSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Start(target, Channel.Scale, new Vector4(target.localScale.x, 0f), new Vector4(to, 0f), seconds, delay, onDone);
            }
        }

        /// <summary>anchoredPosition. For the top-left coordinates used by UIBuilder see <see cref="MoveTo"/>.</summary>
        public static void Position(RectTransform target, Vector2 to, float seconds = PanelSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Start(target, Channel.Position, target.anchoredPosition, to, seconds, delay, onDone);
            }
        }

        /// <summary>Moves a rect made by UIBuilder to a new top-left position in design pixels.</summary>
        public static void MoveTo(RectTransform target, float x, float y, float seconds = PanelSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Vector2 size = target.sizeDelta;
                Vector2 pivot = target.pivot;
                Position(target, new Vector2(x + size.x * pivot.x, -y - size.y * (1f - pivot.y)), seconds, delay, onDone);
            }
        }

        /// <summary>sizeDelta.</summary>
        public static void Size(RectTransform target, Vector2 to, float seconds = PanelSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Start(target, Channel.Size, target.sizeDelta, to, seconds, delay, onDone);
            }
        }

        public static void Tint(Graphic target, Color to, float seconds = HoverSeconds, float delay = 0f, Action onDone = null)
        {
            if (target != null)
            {
                Start(target, Channel.Color, target.color, to, seconds, delay, onDone);
            }
        }

        /// <summary>Ends all tweens of a target where they are. Pending callbacks are dropped.</summary>
        public static void Stop(UnityEngine.Object target)
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_tweens[i].Target, target))
                {
                    RemoveAt(i);
                }
            }
        }

        /// <summary>Linear progress toward a goal. Returns true while it still moves.</summary>
        internal static bool Approach(ref float value, float goal, float step)
        {
            if (value == goal)
            {
                return false;
            }

            value = Mathf.MoveTowards(value, goal, step);
            return true;
        }

        internal static float EaseOut(float t)
        {
            float rest = 1f - Mathf.Clamp01(t);
            return 1f - rest * rest * rest;
        }

        internal static void Add(IUITickable item)
        {
            if (!Tickables.Contains(item))
            {
                Tickables.Add(item);
                UIRuntime.Wake();
            }
        }

        internal static void Remove(IUITickable item)
        {
            int index = Tickables.IndexOf(item);
            if (index >= 0)
            {
                // Keep the slot: the list may be in the middle of an iteration.
                Tickables[index] = null;
            }
        }

        internal static void Tick(float deltaTime)
        {
            TickTweens(deltaTime);
            TickItems(deltaTime);
        }

        private static void TickItems(float deltaTime)
        {
            int count = Tickables.Count;
            for (int i = 0; i < count; i++)
            {
                IUITickable item = Tickables[i];
                if (item != null && (IsDestroyed(item) || !TryTick(item, deltaTime)) && ReferenceEquals(Tickables[i], item))
                {
                    Tickables[i] = null;
                }
            }

            int kept = 0;
            for (int i = 0; i < Tickables.Count; i++)
            {
                if (Tickables[i] != null)
                {
                    Tickables[kept++] = Tickables[i];
                }
            }

            Tickables.RemoveRange(kept, Tickables.Count - kept);
        }

        /// <summary>One failing callback must not stop every other animation of the interface.</summary>
        private static bool TryTick(IUITickable item, float deltaTime)
        {
            try
            {
                return item.Tick(deltaTime);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                return false;
            }
        }

        private static void TickTweens(float deltaTime)
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                ref Tween tween = ref _tweens[i];
                if (tween.Target == null)
                {
                    RemoveAt(i);
                    continue;
                }

                tween.Elapsed += deltaTime;
                if (tween.Elapsed < 0f)
                {
                    continue;
                }

                bool done = tween.Elapsed >= tween.Seconds;
                Apply(in tween, done ? tween.To : Vector4.LerpUnclamped(tween.From, tween.To, EaseOut(tween.Elapsed / tween.Seconds)));
                if (done)
                {
                    if (tween.OnDone != null)
                    {
                        Finished.Add(tween.OnDone);
                    }

                    RemoveAt(i);
                }
            }

            // Callbacks run last, because they usually start the next tween.
            for (int i = 0; i < Finished.Count; i++)
            {
                try
                {
                    Finished[i]();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }

            Finished.Clear();
        }

        private static void Start(UnityEngine.Object target, Channel channel, Vector4 from, Vector4 to, float seconds, float delay,
            Action onDone)
        {
            int index = -1;
            for (int i = 0; i < _count; i++)
            {
                if (_tweens[i].Channel == channel && ReferenceEquals(_tweens[i].Target, target))
                {
                    index = i;
                    break;
                }
            }

            var tween = new Tween
            {
                Target = target, Channel = channel, From = from, To = to, Elapsed = -delay, Seconds = Mathf.Max(seconds, 0.0001f),
                OnDone = onDone
            };

            if (index < 0)
            {
                if (_count == _tweens.Length)
                {
                    Array.Resize(ref _tweens, _count * 2);
                }

                index = _count++;
            }

            _tweens[index] = tween;
            UIRuntime.Wake();
        }

        private static void RemoveAt(int index)
        {
            _count--;
            _tweens[index] = _tweens[_count];
            _tweens[_count] = default;
        }

        private static void Apply(in Tween tween, Vector4 value)
        {
            switch (tween.Channel)
            {
                case Channel.Alpha:
                    ((CanvasGroup)tween.Target).alpha = value.x;
                    break;
                case Channel.Scale:
                    ((Transform)tween.Target).localScale = new Vector3(value.x, value.x, value.x);
                    break;
                case Channel.Position:
                    ((RectTransform)tween.Target).anchoredPosition = value;
                    break;
                case Channel.Size:
                    ((RectTransform)tween.Target).sizeDelta = value;
                    break;
                default:
                    ((Graphic)tween.Target).color = value;
                    break;
            }
        }

        private static bool IsDestroyed(IUITickable item)
        {
            return item is UnityEngine.Object unityObject && unityObject == null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Tickables.Clear();
            Finished.Clear();
            Array.Clear(_tweens, 0, _tweens.Length);
            _count = 0;
        }
    }

    /// <summary>Work that runs every frame until Tick returns false.</summary>
    internal interface IUITickable
    {
        bool Tick(float deltaTime);
    }

    /// <summary>
    /// Placement that depends on measured text. Runs once, after missing glyphs were added. Hidden components are skipped, so
    /// request it again in OnEnable.
    /// </summary>
    internal interface IUILayout
    {
        void Relayout();
    }

    /// <summary>The only per-frame hook of the kit. It switches itself off as soon as there is nothing left to do.</summary>
    [DefaultExecutionOrder(10000)]
    [AddComponentMenu("")]
    internal sealed class UIRuntime : MonoBehaviour
    {
        // A long frame, for example while a panel is built, must not swallow a whole transition.
        private const float MaxStep = 1f / 30f;

        private static readonly List<IUILayout> Layouts = new List<IUILayout>(32);
        private static readonly List<Canvas> CanvasesWithoutCamera = new List<Canvas>(4);
        private static UIRuntime _instance;
        private static bool _isQuitting;

        private AudioSource _audio;

        public static void Wake()
        {
            if (_isQuitting || !Application.isPlaying)
            {
                return;
            }

            if (_instance == null)
            {
                var host = new GameObject("[AmblyoBye UI Runtime]") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(host);
                _instance = host.AddComponent<UIRuntime>();
            }

            _instance.enabled = true;
        }

        public static void RequestLayout(IUILayout item)
        {
            if (!Layouts.Contains(item))
            {
                Layouts.Add(item);
                Wake();
            }
        }

        /// <summary>World canvases convert hits through their camera, which may appear later than the interface.</summary>
        public static void RequestCamera(Canvas canvas)
        {
            CanvasesWithoutCamera.Add(canvas);
            Wake();
        }

        public static void PlaySound(AudioClip clip, float volume)
        {
            Wake();
            if (_instance == null || clip == null)
            {
                return;
            }

            if (_instance._audio == null)
            {
                _instance._audio = _instance.gameObject.AddComponent<AudioSource>();
                _instance._audio.playOnAwake = false;
                _instance._audio.spatialBlend = 0f;
                _instance._audio.ignoreListenerPause = true;
            }

            _instance._audio.PlayOneShot(clip, volume);
        }

        private void LateUpdate()
        {
            DynamicFontLoader.FlushRequested();
            RunLayouts();
            UIAnimator.Tick(Mathf.Min(Time.unscaledDeltaTime, MaxStep));
            bool warming = DynamicFontLoader.TickPrewarm();
            AssignCameras();

            if (!warming && UIAnimator.IsIdle && Layouts.Count == 0 && CanvasesWithoutCamera.Count == 0)
            {
                enabled = false;
            }
        }

        private static void RunLayouts()
        {
            // Index loop: a layout may request another one.
            for (int i = 0; i < Layouts.Count; i++)
            {
                IUILayout item = Layouts[i];
                if (!(item is Behaviour behaviour) || (behaviour != null && behaviour.isActiveAndEnabled))
                {
                    try
                    {
                        item.Relayout();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
            }

            Layouts.Clear();
        }

        private static void AssignCameras()
        {
            if (CanvasesWithoutCamera.Count == 0)
            {
                return;
            }

            Camera main = Camera.main;
            if (main == null)
            {
                return;
            }

            for (int i = 0; i < CanvasesWithoutCamera.Count; i++)
            {
                Canvas canvas = CanvasesWithoutCamera[i];

                // Nested canvases always report the camera of their root.
                Canvas root = canvas != null ? canvas.rootCanvas : null;
                if (root != null && root.worldCamera == null)
                {
                    root.worldCamera = main;
                }
            }

            CanvasesWithoutCamera.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Layouts.Clear();
            CanvasesWithoutCamera.Clear();
            _instance = null;
            _isQuitting = false;
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
        }

        private static void OnQuitting()
        {
            _isQuitting = true;
            DynamicFontLoader.Release();
#if UNITY_EDITOR
            // Generated assets are hidden from scene unloading, so leaving play mode has to remove them.
            UIAssets.Release();
#endif
        }
    }
}
