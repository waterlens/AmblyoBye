using System;
using System.Runtime.InteropServices;

namespace AmblyoBye.Media
{
    /// <summary>
    /// Pixel work for covers: 4 bytes per pixel in the order R, G, B, A. No engine calls, so it runs on the worker.
    /// </summary>
    internal static class CoverImage
    {
        public const int Width = VideoThumbnailService.TextureWidth;
        public const int Height = VideoThumbnailService.TextureHeight;
        public const int PictureBytes = Width * Height * 4;

        /// <summary>The smallest level is 20 x 11; covers are never shown smaller than that.</summary>
        public const int MipCount = 5;

        /// <summary>Most positions that are tried in one movie.</summary>
        public const int MaxPositions = 3;

        // Luminance of 0 to 255. A title card has a few bright letters on black, so the brightest 5 % do not count.
        private const int DarkLimit = 40;
        private const int FlatLimit = 12;
        private const int IgnoredPercent = 5;

        /// <summary>Size of all mip levels, largest first, without gaps.</summary>
        public static int MipChainBytes
        {
            get
            {
                int bytes = 0;
                for (int level = 0; level < MipCount; level++)
                {
                    bytes += (Width >> level) * (Height >> level) * 4;
                }

                return bytes;
            }
        }

        /// <summary>
        /// Where to look for a frame, in milliseconds: behind the opening, and further on in case that is a fade or a title
        /// card. Returns the number of positions. A duration of zero is unknown.
        /// </summary>
        public static int GetPositions(long duration, Span<long> positions)
        {
            if (duration <= 0)
            {
                positions[0] = 10_000;
                positions[1] = 0;
                return 2;
            }

            positions[0] = Math.Min(90_000, duration * 15 / 100);
            positions[1] = Math.Min(240_000, duration * 30 / 100);
            positions[2] = Math.Min(600_000, duration / 2);
            return 3;
        }

        /// <summary>
        /// Fills the 16:9 picture with the centre of a frame. Every source pixel counts with its area, so large frames do
        /// not flicker or alias. Rows run from top to bottom in both.
        /// </summary>
        public static void CropAndScale(ReadOnlySpan<byte> frame, int width, int height, int stride, Span<byte> picture)
        {
            double scale = Math.Min((double)width / Width, (double)height / Height);
            double left = (width - Width * scale) * 0.5;
            double top = (height - Height * scale) * 0.5;

            // Source columns of each target column: first, last, and how much of these two belongs to it.
            Span<int> first = stackalloc int[Width];
            Span<int> last = stackalloc int[Width];
            Span<float> firstWeight = stackalloc float[Width];
            Span<float> lastWeight = stackalloc float[Width];
            for (int x = 0; x < Width; x++)
            {
                GetOverlap(left + x * scale, left + (x + 1) * scale, width, out first[x], out last[x], out firstWeight[x], out lastWeight[x]);
            }

            Span<float> sums = stackalloc float[Width * 3];
            float normalize = (float)(1.0 / (scale * scale));
            for (int y = 0; y < Height; y++)
            {
                sums.Clear();
                GetOverlap(top + y * scale, top + (y + 1) * scale, height, out int firstRow, out int lastRow, out float firstRowWeight, out float lastRowWeight);
                for (int row = firstRow; row <= lastRow; row++)
                {
                    float rowWeight = row == firstRow ? firstRowWeight : row == lastRow ? lastRowWeight : 1f;
                    AddRow(MemoryMarshal.Cast<byte, uint>(frame.Slice(row * stride, width * 4)), first, last, firstWeight, lastWeight, rowWeight, sums);
                }

                Span<byte> target = picture.Slice(y * Width * 4, Width * 4);
                for (int x = 0; x < Width; x++)
                {
                    target[x * 4] = ToByte(sums[x * 3] * normalize);
                    target[x * 4 + 1] = ToByte(sums[x * 3 + 1] * normalize);
                    target[x * 4 + 2] = ToByte(sums[x * 3 + 2] * normalize);
                    target[x * 4 + 3] = 255;
                }
            }
        }

        /// <summary>Turns the picture upside down, as textures start at the bottom, and appends the smaller levels.</summary>
        public static void BuildMipChain(ReadOnlySpan<byte> picture, Span<byte> chain)
        {
            const int stride = Width * 4;
            for (int y = 0; y < Height; y++)
            {
                picture.Slice((Height - 1 - y) * stride, stride).CopyTo(chain.Slice(y * stride, stride));
            }

            int source = 0;
            for (int level = 1; level < MipCount; level++)
            {
                int sourceStride = (Width >> (level - 1)) * 4;
                int width = Width >> level;
                int height = Height >> level;
                int target = source + sourceStride * (Height >> (level - 1));
                for (int y = 0; y < height; y++)
                {
                    ReadOnlySpan<byte> lower = chain.Slice(source + 2 * y * sourceStride, sourceStride);
                    ReadOnlySpan<byte> upper = chain.Slice(source + (2 * y + 1) * sourceStride, sourceStride);
                    Span<byte> row = chain.Slice(target + y * width * 4, width * 4);
                    for (int i = 0; i < row.Length; i++)
                    {
                        // Byte i of a pixel and the same byte of its right neighbour, in two rows.
                        int left = (i >> 2) * 8 + (i & 3);
                        row[i] = (byte)((lower[left] + lower[left + 4] + upper[left] + upper[left + 4] + 2) >> 2);
                    }
                }

                source = target;
            }
        }

        /// <summary>
        /// Distance between the dark and the bright parts of a picture, 0 to 255. The picture is blank when it is almost
        /// black or has a single colour: fades, intros, title cards.
        /// </summary>
        public static int MeasureContrast(ReadOnlySpan<byte> picture, out bool isBlank)
        {
            Span<int> histogram = stackalloc int[256];
            histogram.Clear();
            ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(picture);
            foreach (uint pixel in pixels)
            {
                uint luminance = ((pixel & 0xFF) * 54 + ((pixel >> 8) & 0xFF) * 183 + ((pixel >> 16) & 0xFF) * 19) >> 8;
                histogram[(int)luminance]++;
            }

            int ignored = pixels.Length * IgnoredPercent / 100;
            int dark = 0;
            for (int count = histogram[0]; count <= ignored && dark < 255; count += histogram[dark])
            {
                dark++;
            }

            int bright = 255;
            for (int count = histogram[255]; count <= ignored && bright > 0; count += histogram[bright])
            {
                bright--;
            }

            int contrast = Math.Max(0, bright - dark);
            isBlank = bright < DarkLimit || contrast < FlatLimit;
            return contrast;
        }

        private static void AddRow(ReadOnlySpan<uint> row, ReadOnlySpan<int> first, ReadOnlySpan<int> last, ReadOnlySpan<float> firstWeight,
            ReadOnlySpan<float> lastWeight, float rowWeight, Span<float> sums)
        {
            for (int x = 0; x < Width; x++)
            {
                int start = first[x];
                int end = last[x];
                uint red = 0;
                uint green = 0;
                uint blue = 0;
                for (int i = start + 1; i < end; i++)
                {
                    uint inner = row[i];
                    red += inner & 0xFF;
                    green += (inner >> 8) & 0xFF;
                    blue += (inner >> 16) & 0xFF;
                }

                uint a = row[start];
                uint b = row[end];
                float weightA = firstWeight[x];
                float weightB = lastWeight[x];
                sums[x * 3] += (red + (a & 0xFF) * weightA + (b & 0xFF) * weightB) * rowWeight;
                sums[x * 3 + 1] += (green + ((a >> 8) & 0xFF) * weightA + ((b >> 8) & 0xFF) * weightB) * rowWeight;
                sums[x * 3 + 2] += (blue + ((a >> 16) & 0xFF) * weightA + ((b >> 16) & 0xFF) * weightB) * rowWeight;
            }
        }

        // Pixels between start and end. When both lie in one pixel, its whole share is in the first weight.
        private static void GetOverlap(double start, double end, int limit, out int first, out int last, out float firstWeight, out float lastWeight)
        {
            first = Math.Min(Math.Max((int)start, 0), limit - 1);
            last = Math.Min(Math.Max((int)Math.Ceiling(end) - 1, first), limit - 1);
            firstWeight = (float)(Math.Min(end, first + 1) - start);
            lastWeight = last > first ? (float)(end - last) : 0f;
        }

        private static byte ToByte(float value)
        {
            return value >= 254.5f ? (byte)255 : value <= 0f ? (byte)0 : (byte)(value + 0.5f);
        }
    }
}
