using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// Vertical scrolling shared by lists and free content: drag, inertia, thumbstick and a wide scrollbar. Everything that moves
    /// sits in an own canvas, so scrolling never rebuilds the panel around it. Costs nothing while it rests.
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class UIScroller : MonoBehaviour, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler,
        IPointerDownHandler, IScrollHandler, IUITickable, IUILayout
    {
        public const float LaneWidth = 52f;

        private const float BarWidth = 4f;
        private const float BarWidthHover = 6f;
        private const float MinHandle = 56f;
        private const float StickDeadzone = 0.15f;
        private const float Friction = 4.2f;
        private const float MaxSpeed = 9000f;

        private RectTransform _rect;
        private RectTransform _content;
        private RectTransform _lane;
        private UISurface _handle;
        private float _barGrowth;
        private Handle _handleControl;
        private float _contentHeight;
        private float _offset;
        private float _velocity;
        private float _stick;
        private int _stickFrame = -1;
        private float _dragStartOffset;
        private float _dragStartY;
        private float _lastDragY;
        private float _lastDragTime;
        private bool _isDragging;
        private float _glideFrom;
        private float _glideTo;
        private float _glide = 1f;
        private Vector2 _laidOutSize;

        /// <summary>Raised after every movement, before the canvas is drawn.</summary>
        public event Action Moved;

        /// <summary>Raised once after the rect got another size, before the canvas is drawn.</summary>
        public event Action Resized;

        /// <summary>Speed at full thumbstick deflection, in pixels per second.</summary>
        public float StickSpeed { get; set; } = 900f;

        public float Offset => _offset;

        public float ViewHeight => _rect.rect.height;

        /// <summary>Width left of the scrollbar.</summary>
        public float ContentWidth => _rect.rect.width - LaneWidth;

        public RectTransform Content => _content;

        public float MaxOffset => Mathf.Max(0f, _contentHeight - ViewHeight);

        public static UIScroller Create(RectTransform rect)
        {
            // Canvas, raycaster and mask on one object: the mask also keeps hidden rows from being hit.
            UIBuilder.AddCanvas(rect, true);
            rect.gameObject.AddComponent<UICanvasOrder>().SetRelative(1);
            rect.gameObject.AddComponent<RectMask2D>();
            var scroller = rect.gameObject.AddComponent<UIScroller>();
            scroller.Build(rect);
            return scroller;
        }

        /// <summary>Keeps the offset when possible and stops movement that would leave the content.</summary>
        public void SetContentHeight(float height)
        {
            _contentHeight = Mathf.Max(0f, height);
            _content.sizeDelta = new Vector2(_content.sizeDelta.x, _contentHeight);
            SetOffset(_offset);
            LayoutBar();
        }

        /// <summary>Jumps. Ends inertia and glides, but a hand that holds the content keeps holding it.</summary>
        public void JumpTo(float offset)
        {
            float before = _offset;
            _velocity = 0f;
            _stick = 0f;
            _glide = 1f;
            SetOffset(offset);
            _dragStartOffset += _offset - before;
        }

        public void GlideTo(float offset)
        {
            Stop();
            _glideFrom = _offset;
            _glideTo = Mathf.Clamp(offset, 0f, MaxOffset);

            // Far targets start closer: nobody wants to watch thousands of rows fly by.
            float limit = ViewHeight * 1.5f;
            if (Mathf.Abs(_glideTo - _glideFrom) > limit)
            {
                _glideFrom = _glideTo - Mathf.Sign(_glideTo - _glideFrom) * limit;
            }

            _glide = 0f;
            UIAnimator.Add(this);
        }

        public void Stop()
        {
            _velocity = 0f;
            _stick = 0f;
            _glide = 1f;
            _isDragging = false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            // Touching a gliding list catches it.
            _velocity = 0f;
            _glide = 1f;
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            _velocity = 0f;
            _glide = 1f;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !UIPointer.TryGetLocalPoint(_rect, eventData, out Vector2 point))
            {
                return;
            }

            _isDragging = true;
            _dragStartOffset = _offset;
            _dragStartY = point.y;
            _lastDragY = point.y;
            _lastDragTime = Time.unscaledTime;
            _velocity = 0f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging || !UIPointer.TryGetLocalPoint(_rect, eventData, out Vector2 point))
            {
                return;
            }

            float now = Time.unscaledTime;
            float elapsed = now - _lastDragTime;
            if (elapsed > 0f)
            {
                float speed = Mathf.Clamp((_lastDragY - point.y) / elapsed, -MaxSpeed, MaxSpeed);
                _velocity = Mathf.Lerp(_velocity, speed, Mathf.Clamp01(elapsed * 18f));
            }

            _lastDragY = point.y;
            _lastDragTime = now;
            SetOffset(_dragStartOffset + _dragStartY - point.y);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;

            // A pause before letting go means: stay here.
            if (Time.unscaledTime - _lastDragTime > 0.1f)
            {
                _velocity = 0f;
            }

            UIAnimator.Add(this);
        }

        public void OnScroll(PointerEventData eventData)
        {
            Vector2 stick = UIPointer.GetStick(eventData);
            if (!(eventData is UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceEventData))
            {
                SetOffset(_offset - stick.y * StickSpeed * 0.04f);
                return;
            }

            // Horizontal deflection belongs to seeking, diagonal wobble must not scroll.
            if (Mathf.Abs(stick.y) < StickDeadzone || Mathf.Abs(stick.x) > Mathf.Abs(stick.y))
            {
                return;
            }

            float strength = (Mathf.Abs(stick.y) - StickDeadzone) / (1f - StickDeadzone);
            _stick = -Mathf.Sign(stick.y) * Mathf.Pow(strength, 1.6f);
            _stickFrame = Time.frameCount;
            _glide = 1f;
            UIAnimator.Add(this);
        }

        void IUILayout.Relayout()
        {
            _laidOutSize = _rect.rect.size;
            _content.sizeDelta = new Vector2(ContentWidth, _contentHeight);
            SetOffset(_offset);
            LayoutBar();
            Resized?.Invoke();
        }

        bool IUITickable.Tick(float deltaTime)
        {
            if (_isDragging)
            {
                return false;
            }

            if (_glide < 1f)
            {
                _glide = Mathf.Min(1f, _glide + deltaTime / 0.26f);
                SetOffset(Mathf.LerpUnclamped(_glideFrom, _glideTo, UIAnimator.EaseOut(_glide)));
                return _glide < 1f;
            }

            if (Time.frameCount - _stickFrame <= 1)
            {
                // Speed, not distance per event: the event rate depends on the frame rate.
                _velocity = Mathf.Lerp(_velocity, _stick * StickSpeed, 1f - Mathf.Exp(-deltaTime * 14f));
            }
            else
            {
                _velocity *= Mathf.Exp(-deltaTime * Friction * (_stickFrame >= 0 ? 2.5f : 1f));
            }

            if (Mathf.Abs(_velocity) < 8f && Time.frameCount - _stickFrame > 1)
            {
                _velocity = 0f;
                _stickFrame = -1;
                return false;
            }

            float before = _offset;
            SetOffset(_offset + _velocity * deltaTime);
            if (_offset == before)
            {
                _velocity = 0f;
            }

            return true;
        }

        private void Build(RectTransform rect)
        {
            _rect = rect;

            // Gaps between rows still scroll. It lies behind the content.
            RectTransform catcher = UIBuilder.CreateStretched(rect, "Background");
            catcher.gameObject.AddComponent<NonDrawingGraphic>();

            _content = UIBuilder.NewRect(rect, "Content");
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(0f, 1f);
            _content.pivot = new Vector2(0f, 1f);
            _content.sizeDelta = new Vector2(ContentWidth, 0f);
            _content.anchoredPosition = Vector2.zero;

            _laidOutSize = rect.rect.size;
            _lane = UIBuilder.NewRect(rect, name + "Scrollbar");
            _lane.anchorMin = new Vector2(1f, 0f);
            _lane.anchorMax = Vector2.one;
            _lane.pivot = Vector2.one;
            _lane.sizeDelta = new Vector2(LaneWidth, 0f);
            _lane.anchoredPosition = Vector2.zero;
            _lane.gameObject.AddComponent<NonDrawingGraphic>();
            _handle = UIBuilder.CreateSurface(_lane, "Handle", (LaneWidth - BarWidth) * 0.5f, 3f, BarWidth, MinHandle, UITheme.Track, BarWidth * 0.5f);
            _handleControl = _lane.gameObject.AddComponent<Handle>();
            _handleControl.Owner = this;
            _handleControl.Surface = _handle;
            _handleControl.SnapState();
            _lane.gameObject.SetActive(false);
        }

        private void SetOffset(float offset)
        {
            offset = Mathf.Clamp(offset, 0f, MaxOffset);
            if (offset == _offset)
            {
                return;
            }

            _offset = offset;
            _content.anchoredPosition = new Vector2(0f, offset);
            MoveBar();
            Moved?.Invoke();
        }

        private void LayoutBar()
        {
            bool isNeeded = MaxOffset > 0.5f;
            if (_lane.gameObject.activeSelf != isNeeded)
            {
                _lane.gameObject.SetActive(isNeeded);
            }

            MoveBar();
        }

        private float HandleHeight()
        {
            float view = ViewHeight;
            return Mathf.Clamp(view * view / Mathf.Max(_contentHeight, 1f), MinHandle, Mathf.Max(view - 6f, MinHandle));
        }

        private void MoveBar()
        {
            if (MaxOffset <= 0.5f)
            {
                return;
            }

            float height = HandleHeight();
            float room = ViewHeight - 6f - height;
            RectTransform handle = _handle.rectTransform;
            float width = Mathf.LerpUnclamped(BarWidth, BarWidthHover, _barGrowth);
            _handle.Radius = width * 0.5f;
            UIBuilder.Place(handle, (LaneWidth - width) * 0.5f, 3f + room * (_offset / MaxOffset), width, height);
        }

        private void OnEnable()
        {
            RequestLayoutAfterResize();
        }

        private void OnDisable()
        {
            Stop();
            UIAnimator.Remove(this);
        }

        private void OnRectTransformDimensionsChange()
        {
            RequestLayoutAfterResize();
        }

        /// <summary>Deferred, because Unity also reports sizes in the middle of an activation, where nothing may be shown or hidden.</summary>
        private void RequestLayoutAfterResize()
        {
            if (_rect != null && _lane != null && _rect.rect.size != _laidOutSize)
            {
                UIRuntime.RequestLayout(this);
            }
        }

        /// <summary>The whole lane reacts: pressing beside the handle moves it there, then it can be dragged on.</summary>
        [AddComponentMenu("")]
        private sealed class Handle : UIInteractable, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler
        {
            public UIScroller Owner;
            public UISurface Surface;

            private float _grab;
            private bool _isGrabbed;

            public void OnInitializePotentialDrag(PointerEventData eventData)
            {
                eventData.useDragThreshold = false;
            }

            // Keeps the drag away from the list behind.
            public void OnBeginDrag(PointerEventData eventData)
            {
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (_isGrabbed && UIPointer.TryGetLocalPoint((RectTransform)transform, eventData, out Vector2 point))
                {
                    MoveHandle(point.y - _grab);
                }
            }

            protected override void OnPressed(PointerEventData eventData)
            {
                if (!UIPointer.TryGetLocalPoint((RectTransform)transform, eventData, out Vector2 point))
                {
                    return;
                }

                Owner.Stop();
                UIHaptics.Click(eventData);
                float height = Owner.HandleHeight();
                float top = -Surface.rectTransform.anchoredPosition.y - height * 0.5f;
                bool isOnHandle = point.y >= top && point.y <= top + height;
                _grab = isOnHandle ? point.y - top : height * 0.5f;
                _isGrabbed = true;
                if (!isOnHandle)
                {
                    MoveHandle(point.y - _grab);
                }
            }

            protected override void OnReleased(PointerEventData eventData)
            {
                _isGrabbed = false;
            }

            protected override void ApplyState(float hover, float press, float selection, float enabledness)
            {
                if (Surface != null)
                {
                    Surface.SetFill(Color.LerpUnclamped(Color.LerpUnclamped(UITheme.Rgb(0x4A5464), UITheme.Glyph, hover), UITheme.GlyphHover, press));
                    Owner._barGrowth = Mathf.Max(hover, press);
                    Owner.MoveBar();
                }
            }

            private void MoveHandle(float top)
            {
                float room = Owner.ViewHeight - 6f - Owner.HandleHeight();
                Owner.SetOffset(room <= 0f ? 0f : (top - 3f) / room * Owner.MaxOffset);
            }
        }
    }

    /// <summary>Scrollable area for free content.</summary>
    public sealed class UIScrollView : MonoBehaviour
    {
        private UIScroller _scroller;

        /// <summary>Parent for the content. Same coordinates as everywhere: top-left origin, y down.</summary>
        public RectTransform Content => _scroller.Content;

        public float ContentWidth => _scroller.ContentWidth;

        public float ScrollOffset => _scroller.Offset;

        public void SetContentHeight(float height)
        {
            _scroller.SetContentHeight(height);
        }

        public void ScrollTo(float offset, bool animated = false)
        {
            if (animated)
            {
                _scroller.GlideTo(offset);
            }
            else
            {
                _scroller.JumpTo(offset);
            }
        }

        internal static UIScrollView Create(RectTransform rect, float contentHeight)
        {
            UIScroller scroller = UIScroller.Create(rect);
            var view = rect.gameObject.AddComponent<UIScrollView>();
            view._scroller = scroller;
            scroller.SetContentHeight(contentHeight);
            return view;
        }
    }
}
