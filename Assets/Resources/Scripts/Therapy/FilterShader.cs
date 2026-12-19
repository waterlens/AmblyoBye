using AmblyoBye.Core;
using UnityEngine;

namespace AmblyoBye.Therapy
{
    // Material properties of DichopticCore.hlsl, which the filter and the two previews share. A null material is ignored.
    internal static class FilterShader
    {
        private static readonly int BlobClippingId = Shader.PropertyToID("_BlobClipping");
        private static readonly int BlobScaleId = Shader.PropertyToID("_BlobScale");
        private static readonly int BlobOffsetId = Shader.PropertyToID("_BlobOffset");
        private static readonly int PreviousBlobOffsetId = Shader.PropertyToID("_PrevBlobOffset");
        private static readonly int BlobMorphId = Shader.PropertyToID("_BlobMorph");
        private static readonly int BlobStretchId = Shader.PropertyToID("_BlobStretch");
        private static readonly int BlobColorId = Shader.PropertyToID("_BlobColor");
        private static readonly int LuminanceId = Shader.PropertyToID("_Luminance");
        private static readonly int MasterFadeId = Shader.PropertyToID("_MasterFade");
        private static readonly int PreviewEyeId = Shader.PropertyToID("_PreviewEye");

        public static void SetTreatment(Material material, in TherapyParameters parameters)
        {
            if (material == null)
            {
                return;
            }

            float grey = parameters.BlobGrey / TherapyParameters.MaxGrey;
            material.SetFloat(BlobClippingId, parameters.EyeBias);
            material.SetFloat(BlobScaleId, parameters.BlobScale);
            material.SetColor(BlobColorId, new Color(grey, grey, grey, 0f));
            material.SetFloat(LuminanceId, parameters.Luminance);
        }

        public static void SetMask(Material material, MaskMotion mask)
        {
            if (material == null)
            {
                return;
            }

            material.SetVector(BlobOffsetId, mask.Offset);
            material.SetVector(PreviousBlobOffsetId, mask.PreviousOffset);
            material.SetFloat(BlobMorphId, mask.Progress);
        }

        // The stretch is the only property of the blobs that is tuned in the material asset. Nothing writes to it there: a
        // stretch that followed the shape of the picture would change how often an eye sees nothing at all.
        public static void CopyBlobStretch(Material source, Material target)
        {
            if (source != null && target != null)
            {
                target.SetVector(BlobStretchId, source.GetVector(BlobStretchId));
            }
        }

        // 1 = the whole filter, 0 = invisible.
        public static void SetFade(Material material, float fade)
        {
            if (material != null)
            {
                material.SetFloat(MasterFadeId, fade);
            }
        }

        // 0 = left, 1 = right.
        public static void SetPreviewEye(Material material, int eyeIndex)
        {
            material.SetFloat(PreviewEyeId, eyeIndex);
        }
    }
}
