using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>
    /// One of several options as a picture with its name below. Nothing around it: the chosen one is bright and its name lies on the
    /// same faint pill as a chosen word, the others stand back.
    /// </summary>
    internal abstract class CinemaTabViewOption : UIInteractable
    {
        public const float Width = 160f;

        private const float NameHeight = 42f;
        private const float NameMargin = 6f;

        private static readonly Color Dimmed = UITheme.Rgb(0x65728A);

        private UISurface _pill;
        private TextMeshProUGUI _name;
        private Action _onChosen;

        protected override void OnClicked(PointerEventData eventData)
        {
            Feedback(eventData);
            _onChosen();
        }

        protected override void ApplyState(float hover, float press, float selection, float enabledness)
        {
            // Not finished yet, or the page is being thrown away.
            if (_name == null)
            {
                return;
            }

            Color veil = UITheme.ActiveVeil;
            float touched = Mathf.LerpUnclamped(UITheme.HoverVeil.a, UITheme.PressVeil.a, press) * hover;
            veil.a = Mathf.LerpUnclamped(touched, UITheme.ActiveVeil.a + touched * 0.5f, selection);
            _pill.SetFill(veil);
            _name.color = Color.LerpUnclamped(UITheme.Glyph, UITheme.GlyphHover, Mathf.Max(hover, selection));
            _name.fontStyle = IsSelected ? FontStyles.Bold : FontStyles.Normal;
            PaintPicture(Color.LerpUnclamped(Color.LerpUnclamped(Dimmed, UITheme.Glyph, hover), UITheme.GlyphHover, selection));
        }

        /// <summary>The colour for the lines of the picture, whenever the state has changed.</summary>
        protected abstract void PaintPicture(Color line);

        protected static T CreateArea<T>(Transform parent, string name, float x, float y, float height)
            where T : CinemaTabViewOption
        {
            return UIBuilder.CreateHitArea(parent, name, x, y, Width, height).gameObject.AddComponent<T>();
        }

        /// <summary>Comes last, because the first painting needs the whole picture.</summary>
        protected void Finish(float height, LocText name, Action onChosen)
        {
            _onChosen = onChosen;
            _pill = UIBuilder.CreateSurface(transform, "Pill", NameMargin, height - NameHeight, Width - NameMargin * 2f, NameHeight, Color.clear,
                NameHeight * 0.5f);
            _name = UIBuilder.CreateLabel(transform, "Name", NameMargin, height - NameHeight, Width - NameMargin * 2f, NameHeight, name,
                UITheme.SecondarySize, alignment: TextAlignmentOptions.Center);
            SnapState();
        }
    }

    /// <summary>One posture to choose, drawn from the side: the viewer, the screen and the line of sight between them.</summary>
    internal sealed class CinemaTabViewPosture : CinemaTabViewOption
    {
        public const float Height = 160f;

        // All four lie or sit on the same floor.
        private const float Floor = 104f;
        private const float HeadRadius = 10f;
        private const float BodyWidth = 7f;
        private const float ScreenDistance = 56f;
        private const float ScreenWidth = 5f;

        private UISurface _body;
        private UISurface _head;
        private UISurface _screen;

        public int Degrees { get; private set; }

        public static CinemaTabViewPosture Create(Transform parent, float x, float y, int degrees, Action onChosen)
        {
            var posture = CreateArea<CinemaTabViewPosture>(parent, "Posture" + degrees, x, y, Height);
            posture.Degrees = degrees;
            posture.Draw();
            posture.Finish(Height, GetName(degrees), onChosen);
            return posture;
        }

        protected override void PaintPicture(Color line)
        {
            _body.SetFill(line);
            _head.SetFill(line);
            _screen.SetFill(line);
        }

        private void Draw()
        {
            // Everything from the middle of the head, y down.
            float pitch = Degrees * Mathf.Deg2Rad;
            Vector2 screen = new Vector2(Mathf.Cos(pitch), -Mathf.Sin(pitch)) * ScreenDistance;
            var along = new Vector2(Mathf.Sin(pitch), Mathf.Cos(pitch));

            // The body leans back with the head; flat on the back it needs a little room below it.
            float lean = pitch * 0.94f;
            bool isFlat = Degrees >= 80;
            var neck = new Vector2(-7f * Mathf.Sin(lean), isFlat ? 2f : 13f * Mathf.Cos(lean));
            var feet = new Vector2(-30f * Mathf.Sin(lean), isFlat ? 4f : 34f * Mathf.Cos(lean));

            // The whole picture stands in the middle above its name.
            float left = Mathf.Min(-HeadRadius, feet.x - BodyWidth * 0.5f);
            float right = screen.x + along.x * 22f + ScreenWidth * 0.5f;
            var head = new Vector2((Width - left - right) * 0.5f, Floor - Mathf.Max(HeadRadius, feet.y + BodyWidth * 0.5f));

            var sight = UIBuilder.CreateRect(transform, "Sight", 0f, 0f, Width, Height).gameObject.AddComponent<CinemaTabViewCone>();
            sight.raycastTarget = false;
            sight.color = UITheme.ActiveVeil;
            sight.SetCorners(head, head + screen - along * 20f, head + screen + along * 20f);
            _body = DrawLine("Body", head + neck, head + feet, BodyWidth);
            _head = UIBuilder.CreateSurface(transform, "Head", head.x - HeadRadius, head.y - HeadRadius, HeadRadius * 2f, HeadRadius * 2f,
                Color.clear, HeadRadius);
            _screen = DrawLine("Screen", head + screen - along * 22f, head + screen + along * 22f, ScreenWidth);
        }

        // A pill that is turned around its middle.
        private UISurface DrawLine(string name, Vector2 from, Vector2 to, float thickness)
        {
            Vector2 center = (from + to) * 0.5f;
            Vector2 direction = to - from;
            float length = direction.magnitude + thickness;
            UISurface line = UIBuilder.CreateSurface(transform, name, center.x - thickness * 0.5f, center.y - length * 0.5f, thickness, length,
                Color.clear, thickness * 0.5f);
            line.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg);
            return line;
        }

        private static LocText GetName(int degrees)
        {
            string angle = " " + degrees + "°";
            if (degrees < 15)
            {
                return new LocText("坐姿" + angle, "Sitting" + angle);
            }

            if (degrees < 45)
            {
                return new LocText("半躺" + angle, "Relaxed" + angle);
            }

            return degrees < 75
                ? new LocText("靠躺" + angle, "Reclined" + angle)
                : new LocText("平躺" + angle, "Lying" + angle);
        }
    }

    /// <summary>One brightness of the room to choose: the screen in front of a wall of that brightness.</summary>
    internal sealed class CinemaTabViewRoom : CinemaTabViewOption
    {
        public const float Height = 116f;

        // A small patch looks much darker than a whole room.
        private const float Lift = 2.2f;

        private UISurface _screen;

        public static CinemaTabViewRoom Create(Transform parent, string name, float x, float y, Color wall, LocText text, Action onChosen)
        {
            var room = CreateArea<CinemaTabViewRoom>(parent, name, x, y, Height);
            UIBuilder.CreateSurface(room.transform, "Room", 41f, 6f, 78f, 50f, new Color(wall.r * Lift, wall.g * Lift, wall.b * Lift), 10f);
            room._screen = UIBuilder.CreateSurface(room.transform, "Screen", 61f, 20f, 38f, 22f, Color.clear, 3f);
            room.Finish(Height, text, onChosen);
            return room;
        }

        protected override void PaintPicture(Color line)
        {
            _screen.SetFill(line);
        }
    }

    /// <summary>A filled triangle.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [AddComponentMenu("")]
    internal sealed class CinemaTabViewCone : MaskableGraphic
    {
        private Vector2 _a;
        private Vector2 _b;
        private Vector2 _c;

        // The texture of all other shapes, so that the page stays in one batch.
        public override Texture mainTexture => UIAssets.Atlas != null ? UIAssets.Atlas : Texture2D.whiteTexture;

        /// <summary>Design pixels from the top-left corner of the rect, y down.</summary>
        public void SetCorners(Vector2 a, Vector2 b, Vector2 c)
        {
            _a = a;
            _b = b;
            _c = c;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            UIAssets.Cell solid = UIAssets.GetSolid();
            var uv = new Vector4(solid.U0, solid.V0);
            Rect rect = rectTransform.rect;
            AddCorner(vh, rect, _a, uv);
            AddCorner(vh, rect, _b, uv);
            AddCorner(vh, rect, _c, uv);
            vh.AddTriangle(0, 1, 2);
        }

        private void AddCorner(VertexHelper vh, Rect rect, Vector2 corner, Vector4 uv)
        {
            vh.AddVert(new Vector3(rect.xMin + corner.x, rect.yMax - corner.y), color, uv);
        }
    }
}
