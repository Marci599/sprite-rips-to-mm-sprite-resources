using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace FramesToMMSpriteResources
{
    internal class ColorHelper
    {

        public static SKColor RotateSkColor(SKColor color, float degrees)
        {

            color.ToHsl(out float h, out float s, out float l);

 
            float newHue = (h + degrees) % 360f;
            if (newHue < 0) newHue += 360f;

            float flippedValue = 100f - l;

         
            return SKColor.FromHsl(newHue, s, flippedValue, color.Alpha);
        }
        public static SKBitmap CropBitmap(SKBitmap src, int left, int top, int width, int height)
        {
            var cropped = new SKBitmap(new SKImageInfo(width, height, src.ColorType, src.AlphaType));
            using (var canvas = new SKCanvas(cropped))
            {
                canvas.Clear(SKColors.Transparent);
                var sourceRect = new SKRect(left, top, left + width, top + height);
                var destRect = new SKRect(0, 0, width, height);
                canvas.DrawBitmap(src, sourceRect, destRect);
            }
            return cropped;
        }

        // The bounds of the pixels that are kept (not background), as (left, top, right, bottom) with right / bottom exclusive.
        // If there's nothing but background, the bounds are empty (0 x 0, in the middle of the image).
        // Instead of looking at every pixel, it only scans inwards from the edges until it hits a kept pixel.
        public static (int left, int top, int right, int bottom) RectTrimColor(SKBitmap src, SubjectConfig subjectConfig, (byte r, byte g, byte b, byte a)? parsedBackgroundColor, ProcessingConfig processingConfig)
        {
            EnsureBgra8888(src);

            int width = src.Width;
            int height = src.Height;
            int rowBytes = src.RowBytes;
            ReadOnlySpan<byte> pixels = src.GetPixelSpan();

            var background = new PixelMatcher(
                trimByAlpha: parsedBackgroundColor!.Value.a == 0 || processingConfig.RemoveBackground,
                r: parsedBackgroundColor?.r ?? 0,
                g: parsedBackgroundColor?.g ?? 0,
                b: parsedBackgroundColor?.b ?? 0,
                a: parsedBackgroundColor?.a ?? 0,
                threshold2: (long)processingConfig.ColorThreshold * processingConfig.ColorThreshold);

            // Top: first row with a kept pixel (that pixel is also the first left candidate)
            int top = -1;
            int left = width;
            for (int y = 0; y < height && top < 0; y++)
            {
                ReadOnlySpan<uint> row = GetRow(pixels, y, rowBytes, width);
                for (int x = 0; x < width; x++)
                {
                    if (background.IsKept(row[x]))
                    {
                        top = y;
                        left = x;
                        break;
                    }
                }
            }

            if (top < 0)
            {
                // nothing to keep: everything gets trimmed
                return (width / 2, height / 2, width / 2, height / 2);
            }

            // Bottom: last row with a kept pixel
            int bottom = top;
            for (int y = height - 1; y > top; y--)
            {
                ReadOnlySpan<uint> row = GetRow(pixels, y, rowBytes, width);
                bool hasKeptPixel = false;
                for (int x = 0; x < width; x++)
                {
                    if (background.IsKept(row[x]))
                    {
                        hasKeptPixel = true;
                        break;
                    }
                }
                if (hasKeptPixel)
                {
                    bottom = y;
                    break;
                }
            }

            // Left / right: in each row only the part outside of the bounds found so far has to be checked
            int right = -1;
            for (int y = top; y <= bottom; y++)
            {
                ReadOnlySpan<uint> row = GetRow(pixels, y, rowBytes, width);
                for (int x = 0; x < left; x++)
                {
                    if (background.IsKept(row[x]))
                    {
                        left = x;
                        break;
                    }
                }
                for (int x = width - 1; x > right; x--)
                {
                    if (background.IsKept(row[x]))
                    {
                        right = x;
                        break;
                    }
                }
            }

            return (left, top, right + 1, bottom + 1);
        }

        public static void RemoveColorWithThresholdInPlace(SKBitmap bitmap, byte r, byte g, byte b, byte a, int colorThreshold, bool resetRGBtoo = false)
        {
            EnsureBgra8888(bitmap);

            int width = bitmap.Width;
            int height = bitmap.Height;
            int rowBytes = bitmap.RowBytes;
            Span<byte> pixels = bitmap.GetPixelSpan();
            int thresholdSquared = colorThreshold * colorThreshold;

            for (int y = 0; y < height; y++)
            {
                Span<uint> row = MemoryMarshal.Cast<byte, uint>(pixels.Slice(y * rowBytes, width * 4));
                for (int x = 0; x < row.Length; x++)
                {
                    // BGRA in memory = 0xAARRGGBB as a little endian uint
                    uint pixel = row[x];
                    int db = (int)(pixel & 0xFF) - b;
                    int dg = (int)((pixel >> 8) & 0xFF) - g;
                    int dr = (int)((pixel >> 16) & 0xFF) - r;
                    int da = (int)(pixel >> 24) - a;
                    if ((dr * dr) + (dg * dg) + (db * db) + (da * da) <= thresholdSquared)
                    {
                        row[x] = resetRGBtoo ? 0u : (pixel & 0x00FFFFFFu);
                    }
                }
            }

            bitmap.NotifyPixelsChanged();
        }

        static ReadOnlySpan<uint> GetRow(ReadOnlySpan<byte> pixels, int y, int rowBytes, int width)
        {
            return MemoryMarshal.Cast<byte, uint>(pixels.Slice(y * rowBytes, width * 4));
        }

        static void EnsureBgra8888(SKBitmap bitmap)
        {
            if (bitmap.ColorType != SKColorType.Bgra8888)
                throw new InvalidOperationException($"Unsupported pixel format: {bitmap.ColorType} (Bgra8888 expected)");
        }

        // Tells whether a pixel is kept or is background when trimming
        private readonly struct PixelMatcher
        {
            private readonly bool _trimByAlpha;
            private readonly int _r, _g, _b, _a;
            private readonly long _threshold2;

            public PixelMatcher(bool trimByAlpha, byte r, byte g, byte b, byte a, long threshold2)
            {
                _trimByAlpha = trimByAlpha;
                _r = r;
                _g = g;
                _b = b;
                _a = a;
                _threshold2 = threshold2;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool IsKept(uint pixel)
            {
                if (_trimByAlpha)
                    return (pixel >> 24) != 0;

                long db = (long)(pixel & 0xFF) - _b;
                long dg = (long)((pixel >> 8) & 0xFF) - _g;
                long dr = (long)((pixel >> 16) & 0xFF) - _r;
                long da = (long)(pixel >> 24) - _a;
                return (dr * dr) + (dg * dg) + (db * db) + (da * da) > _threshold2;
            }
        }

        public static bool IsWithinThreshold(byte pr, byte pg, byte pb, byte pa, byte r, byte g, byte b, byte a, int colorThreshold)
        {
            int dr = pr - r;
            int dg = pg - g;
            int db = pb - b;
            int da = pa - a;
            int dist2 = (dr * dr) + (dg * dg) + (db * db) + (da * da);
            int thresholdSquared = colorThreshold * colorThreshold;
            return dist2 <= thresholdSquared;
        }

        public static bool TryParse(string? input, out byte a, out byte r, out byte g, out byte b)
        {
            a = r = g = b = 0;

            if (string.IsNullOrWhiteSpace(input))
                return false;

            string s = input.Trim();

            if (s.StartsWith('#'))
                s = s[1..];

            if (!CanParse(s, out uint value))
                return false;

            if (s.Length == 6)
            {
                r = (byte)((value >> 16) & 0xFF);
                g = (byte)((value >> 8) & 0xFF);
                b = (byte)(value & 0xFF);
                a = 255;
            }
            else // 8
            {
                r = (byte)((value >> 24) & 0xFF);
                g = (byte)((value >> 16) & 0xFF);
                b = (byte)((value >> 8) & 0xFF);
                a = (byte)(value & 0xFF);
            }

            return true;
        }

        public static bool CanParse(string s, out uint value)
        {
            value = 0;
            if (s.Length != 6 && s.Length != 8)
                return false;

            if (!uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out value))
                return false;

            return true;
        }
    }
}
