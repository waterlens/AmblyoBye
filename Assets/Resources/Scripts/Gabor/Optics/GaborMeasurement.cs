#if AMBLYOBYE_VERIFY
using System;
using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace AmblyoBye.Gabor
{
    // Proof on the headset: draws the real plane with the real shader into a texture of the format of the eye texture, adds up
    // the bytes of many pictures and compares the mean with formulas of its own.
    internal static class GaborMeasurement
    {
        private const int Size = 256;
        private const int FewestFrames = 200;
        private const int WaitFrames = 300;

        // 0 = the noise of the specification, 1 = the wider noise that is always used otherwise (GABOR_NOISE_SPREAD in
        // GaborCore.hlsl). Arena and measurement follow from the next frame on.
        internal static void SetDither(float setting)
        {
            GaborShader.UsesPlainNoise = setting < 0.5f;
        }

        // Runs inside the hook. report gets one line.
        internal static IEnumerator Measure(float contrast, float cpd, float orientationDeg, int frames, Action<string> report)
        {
            if (!GaborShader.TryLoad(out Shader shader))
            {
                report("the shader is missing");
                yield break;
            }

            frames = Mathf.Max(FewestFrames, frames);
            float pixelsPerDegree = GaborDisplay.PixelsPerDegree;
            float halfTangent = 0.5f * Size / (pixelsPerDegree * Mathf.Rad2Deg);

            Material material = GaborShader.CreatePlaneMaterial(shader);
            GaborShader.SetEye(material, GaborEye.Both);
            GaborShader.SetPattern(material, cpd, orientationDeg, 0f);
            GaborShader.SetContrast(material, contrast, 0f);
            GaborShader.SetFixation(material, 0f);
            Mesh plane = GaborShader.CreatePlane();

            const GraphicsFormat Format = GraphicsFormat.R8G8B8A8_SRGB;
            var target = new RenderTexture(Size, Size, 0, Format) { name = "Gabor Measurement", antiAliasing = 1 };
            var commands = new CommandBuffer { name = "Gabor Measurement" };
            var sum = new double[Size * Size];
            var linear = new double[256];
            for (int i = 0; i < linear.Length; i++)
            {
                double srgb = i / 255.0;
                linear[i] = srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
            }

            int received = 0;
            int failed = 0;
            int lowest = 255;
            int highest = 0;
            Action<AsyncGPUReadbackRequest> add = request =>
            {
                if (request.hasError)
                {
                    failed++;
                    return;
                }

                var bytes = request.GetData<Color32>();
                for (int i = 0; i < sum.Length; i++)
                {
                    int level = bytes[i].g;
                    sum[i] += linear[level];
                    lowest = Math.Min(lowest, level);
                    highest = Math.Max(highest, level);
                }

                received++;
            };

            // Looks along +Z from the origin, like the eye at the plane, with the pixels per degree of the eye texture.
            Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            Matrix4x4 projection = Matrix4x4.Perspective(2f * Mathf.Atan(halfTangent) * Mathf.Rad2Deg, 1f, 0.1f, 10f);
            Matrix4x4 place = Matrix4x4.Translate(new Vector3(0f, 0f, GaborShader.PlaneDistance));
            for (int frame = 0; frame < frames; frame++)
            {
                GaborShader.SetFrame(material, frame);
                commands.Clear();
                commands.DisableShaderKeyword("STEREO_MULTIVIEW_ON");
                commands.DisableShaderKeyword("STEREO_INSTANCING_ON");
                commands.SetRenderTarget(target);
                commands.ClearRenderTarget(false, true, Color.black);
                commands.SetViewProjectionMatrices(view, projection);
                commands.DrawMesh(plane, place, material, 0, 0);
                Graphics.ExecuteCommandBuffer(commands);
                AsyncGPUReadback.Request(target, 0, Format, add);
                yield return null;
            }

            for (int i = 0; i < WaitFrames && received + failed < frames; i++)
            {
                yield return null;
            }

            commands.Release();
            target.Release();
            UnityEngine.Object.Destroy(target);
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(plane);

            if (received == 0)
            {
                report("no picture came back from the GPU");
                yield break;
            }

            Fit upright = Evaluate(sum, received, halfTangent, cpd, orientationDeg);
            // Some graphics interfaces hand the rows out from the top. At 45 and 135 degrees that looks like the other diagonal.
            Fit mirrored = Evaluate(sum, received, halfTangent, cpd, -orientationDeg);
            bool isMirrored = Math.Abs(mirrored.Contrast) > 2.0 * Math.Abs(upright.Contrast) + 4.0 * upright.Error;
            Fit fit = isMirrored ? mirrored : upright;
            report(string.Format(CultureInfo.InvariantCulture,
                "measure wanted {0:0.000}% measured {1:0.0000}% +- {2:0.0000}% (ratio {3:0.0000}), grey {4:0.000000} (ideal 0.214000), "
                + "{5:0.0} cpd {6:0} deg{7}, {8:0.0} ppd, levels {9}..{10}, frames {11}, failed {12}, dither {13}",
                100.0 * contrast, 100.0 * fit.Contrast, 100.0 * fit.Error, contrast > 0f ? fit.Contrast / contrast : 0.0, fit.Grey,
                cpd, orientationDeg, isMirrored ? " (rows from the top)" : string.Empty, pixelsPerDegree, lowest, highest, received, failed,
                GaborShader.UsesPlainNoise ? 0 : 1));
        }

        private struct Fit
        {
            public double Grey;
            public double Contrast;
            public double Error;
        }

        // Least squares: mean picture = grey * (1 + contrast * patch). Written out again instead of shared with the shader.
        private static Fit Evaluate(double[] sum, int count, float halfTangent, float cpd, float orientationDeg)
        {
            double cos = Math.Cos(orientationDeg * Math.PI / 180.0);
            double sin = Math.Sin(orientationDeg * Math.PI / 180.0);
            var patch = new double[sum.Length];
            double n = sum.Length, g = 0.0, gg = 0.0, l = 0.0, gl = 0.0;
            for (int row = 0; row < Size; row++)
            {
                for (int column = 0; column < Size; column++)
                {
                    double x = ((column + 0.5) / Size * 2.0 - 1.0) * halfTangent;
                    double y = ((row + 0.5) / Size * 2.0 - 1.0) * halfTangent;
                    double radius = Math.Sqrt(x * x + y * y);
                    double cycles = radius > 0.0 ? Math.Atan(radius) / radius * 180.0 / Math.PI * cpd : 0.0;
                    double u = (x * cos + y * sin) * cycles;
                    double v = (y * cos - x * sin) * cycles;
                    double value = Math.Cos(2.0 * Math.PI * u) * Math.Exp(-0.5 * (u * u + v * v));
                    int index = row * Size + column;
                    double luminance = sum[index] / count;
                    patch[index] = value;
                    g += value;
                    gg += value * value;
                    l += luminance;
                    gl += value * luminance;
                }
            }

            double spread = gg - g * g / n;
            double slope = (gl - g * l / n) / spread;
            double grey = (l - slope * g) / n;
            double rest = 0.0;
            for (int i = 0; i < sum.Length; i++)
            {
                double difference = sum[i] / count - grey - slope * patch[i];
                rest += difference * difference;
            }

            return new Fit
            {
                Grey = grey,
                Contrast = slope / grey,
                Error = Math.Sqrt(rest / (n - 2.0) / spread) / grey,
            };
        }
    }
}
#endif
