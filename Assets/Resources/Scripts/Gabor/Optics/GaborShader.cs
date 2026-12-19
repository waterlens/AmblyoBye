using UnityEngine;

namespace AmblyoBye.Gabor
{
    // GaborStimulus.shader and its properties. A null material is ignored: without the shader the arena stays grey, but nothing
    // breaks.
    internal static class GaborShader
    {
        public const float PlaneDistance = 2f;

        private const string ShaderPath = "Shaders/GaborStimulus";
        private const string DomeKeyword = "GABOR_DOME";
        private const float PlaneDegrees = 24f;
        private const float SmallestFixationRadius = 1.8f;

        private static readonly int DistanceId = Shader.PropertyToID("_Distance");
        private static readonly int AxisId = Shader.PropertyToID("_Axis");
        private static readonly int CpdId = Shader.PropertyToID("_Cpd");
        private static readonly int FlankerDistanceId = Shader.PropertyToID("_FlankerDistance");
        private static readonly int TargetContrastId = Shader.PropertyToID("_TargetContrast");
        private static readonly int FlankerContrastId = Shader.PropertyToID("_FlankerContrast");
        private static readonly int FixationRadiusId = Shader.PropertyToID("_FixationRadius");
        private static readonly int FixationStrengthId = Shader.PropertyToID("_FixationStrength");
        private static readonly int EyeWeightsId = Shader.PropertyToID("_EyeWeights");
        private static readonly int FrameId = Shader.PropertyToID("_Frame");

#if AMBLYOBYE_VERIFY
        // Only for comparisons on the headset (GaborMeasurement.SetDither).
        internal static bool UsesPlainNoise;
        private static readonly int PlainNoiseId = Shader.PropertyToID("_PlainNoise");
#endif

        public static bool TryLoad(out Shader shader)
        {
            shader = Resources.Load<Shader>(ShaderPath);
            if (shader != null && shader.isSupported)
            {
                return true;
            }

            Debug.LogError($"[{nameof(GaborStage)}] The shader {ShaderPath} is missing or not supported; there is no Gabor training.");
            return false;
        }

        public static Material CreatePlaneMaterial(Shader shader)
        {
            var material = new Material(shader) { name = "Gabor Plane", hideFlags = HideFlags.DontSave };
            material.SetFloat(DistanceId, PlaneDistance);
            return material;
        }

        public static Material CreateDomeMaterial(Shader shader)
        {
            var material = new Material(shader) { name = "Gabor Dome", hideFlags = HideFlags.DontSave };
            material.EnableKeyword(DomeKeyword);
            return material;
        }

        // Metres, centre at the origin, in the XY plane.
        public static Mesh CreatePlane()
        {
            float half = PlaneDistance * Mathf.Tan(0.5f * PlaneDegrees * Mathf.Deg2Rad);
            var mesh = new Mesh { name = "Gabor Plane", hideFlags = HideFlags.DontSave };
            mesh.SetVertices(new[]
            {
                new Vector3(-half, -half),
                new Vector3(-half, half),
                new Vector3(half, half),
                new Vector3(half, -half),
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            return mesh;
        }

        public static void SetPattern(Material material, float cpd, float orientationDeg, float flankerLambda)
        {
            if (material == null)
            {
                return;
            }

            // Sigma of the patches is one wavelength. The lines keep clear of all that can be seen of them.
            float wavelength = 1f / cpd;
            float flankerDistance = Mathf.Max(0f, flankerLambda) * wavelength;
            float patternRadius = flankerDistance > 0f ? flankerDistance + 2.2f * wavelength : 2.5f * wavelength;
            float angle = orientationDeg * Mathf.Deg2Rad;

            material.SetFloat(CpdId, cpd);
            material.SetVector(AxisId, new Vector4(Mathf.Cos(angle), Mathf.Sin(angle), 0f, 0f));
            material.SetFloat(FlankerDistanceId, flankerDistance);
            material.SetFloat(FixationRadiusId, Mathf.Max(SmallestFixationRadius, patternRadius));
        }

        public static void SetContrast(Material material, float target, float flankers)
        {
            if (material != null)
            {
                material.SetFloat(TargetContrastId, Mathf.Clamp01(target));
                material.SetFloat(FlankerContrastId, Mathf.Clamp01(flankers));
            }
        }

        public static void SetFixation(Material material, float strength)
        {
            if (material != null)
            {
                material.SetFloat(FixationStrengthId, Mathf.Clamp01(strength));
            }
        }

        public static void SetEye(Material material, GaborEye eye)
        {
            if (material != null)
            {
                material.SetVector(EyeWeightsId, new Vector4(eye == GaborEye.Right ? 0f : 1f, eye == GaborEye.Left ? 0f : 1f, 0f, 0f));
            }
        }

        // Every picture needs a number of its own, or the noise stands still.
        public static void SetFrame(Material material, int frame)
        {
            if (material != null)
            {
                // A float counts exactly up to 2^24. After 4 hours the noise starts again.
                material.SetFloat(FrameId, frame & 0xFFFFF);
#if AMBLYOBYE_VERIFY
                material.SetFloat(PlainNoiseId, UsesPlainNoise ? 1f : 0f);
#endif
            }
        }
    }
}
