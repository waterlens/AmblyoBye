using UnityEngine;
using UnityEngine.UI;

namespace AmblyoBye.UI
{
    /// <summary>Raycast target without geometry: no draw call, no overdraw.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class NonDrawingGraphic : MaskableGraphic
    {
        public override void SetMaterialDirty()
        {
        }

        public override void SetVerticesDirty()
        {
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
        }
    }
}
