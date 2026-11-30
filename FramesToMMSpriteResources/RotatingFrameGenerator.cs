using SkiaSharp;
using System;
using System.Runtime.InteropServices;

namespace FramesToMMSpriteResources
{
    // Makes the frames of a 180° (or 90°) turn around the vertical axis going through the frame's origin,
    // as if the frame was a flat card turning in 3D, seen with an orthographic camera.
    // Frame 0 is the original (0°), the others go evenly up to the chosen angle
    // (180°: turned around, so mirrored; 90°: seen from its edge, so empty).
    internal static class RotatingFrameGenerator
    {
        public const int MIN_FRAME_COUNT = 2;
        public const int MAX_FRAME_COUNT = 360;

        // Rotating frames are only made when there are more frames than the original
        public static bool IsActive(RotatingFramesConfig? config)
            => config != null && config.FrameCount >= MIN_FRAME_COUNT;

        public static int GetFrameCount(RotatingFramesConfig config)
            => Math.Clamp(config.FrameCount, MIN_FRAME_COUNT, MAX_FRAME_COUNT);

        public static double GetAngle(RotatingFramesConfig config, int index)
        {
            double totalAngle = config.Angle == 90 ? Math.PI / 2 : Math.PI;
            return totalAngle * index / (GetFrameCount(config) - 1);
        }

        // source: Bgra8888, axisX: the x of the axis in the source's pixels.
        // The result is wide enough for the card at every angle, with the axis in its middle (at halfWidth).
        // fillPixel goes where the card doesn't cover the frame. isBackground tells which pixels mustn't be darkened.
        public static SKBitmap Create(SKBitmap source, int axisX, double angle, double darkeningOpacity, uint fillPixel, Func<uint, bool> isBackground, out int halfWidth)
        {
            if (source.ColorType != SKColorType.Bgra8888)
                throw new InvalidOperationException("Rotating frames need a Bgra8888 bitmap");

            int width = source.Width;
            int height = source.Height;

            // Twice as far as the card's farthest edge is from the axis
            halfWidth = Math.Max(1, Math.Max(Math.Abs(axisX), Math.Abs(width - axisX)));
            int newWidth = halfWidth * 2;

            double cos = Math.Cos(angle);

            // Seen from the front, every column of the card gets cos(angle) times as far from the axis
            // (past 90° to the other side, so the card shows up mirrored). Nearest pixel, so pixel art stays sharp.
            var sourceColumns = new int[newWidth];
            for (int x = 0; x < newWidth; x++)
            {
                int sourceX = -1;
                if (Math.Abs(cos) > 1e-9)
                {
                    double distanceFromAxis = x + 0.5 - halfWidth;
                    sourceX = (int)Math.Floor(axisX + distanceFromAxis / cos);
                }
                sourceColumns[x] = sourceX >= 0 && sourceX < width ? sourceX : -1;
            }

            // The less the card faces the camera, the darker it is: a black overlay whose opacity is darkeningOpacity·(1 - |cos|).
            // Fixed point (0-256) multiplier for the color channels; the alpha stays as it is.
            double darkness = Math.Clamp(darkeningOpacity, 0, 1) * (1 - Math.Abs(cos));
            uint brightness = (uint)Math.Round((1 - darkness) * 256);
            bool darken = brightness < 256;

            var frame = new SKBitmap(new SKImageInfo(newWidth, height, SKColorType.Bgra8888, source.AlphaType));
            ReadOnlySpan<byte> sourcePixels = source.GetPixelSpan();
            Span<byte> framePixels = frame.GetPixelSpan();
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<uint> sourceRow = MemoryMarshal.Cast<byte, uint>(sourcePixels.Slice(y * source.RowBytes, width * 4));
                Span<uint> frameRow = MemoryMarshal.Cast<byte, uint>(framePixels.Slice(y * frame.RowBytes, newWidth * 4));
                for (int x = 0; x < newWidth; x++)
                {
                    int sourceX = sourceColumns[x];
                    if (sourceX < 0)
                    {
                        frameRow[x] = fillPixel;
                        continue;
                    }

                    uint pixel = sourceRow[sourceX];
                    // The background (and fully transparent pixels) stay untouched, so background removal and cropping still find them
                    if (darken && (pixel >> 24) != 0 && !isBackground(pixel))
                    {
                        uint blue = ((pixel & 0xFF) * brightness) >> 8;
                        uint green = (((pixel >> 8) & 0xFF) * brightness) >> 8;
                        uint red = (((pixel >> 16) & 0xFF) * brightness) >> 8;
                        pixel = (pixel & 0xFF000000) | (red << 16) | (green << 8) | blue;
                    }
                    frameRow[x] = pixel;
                }
            }
            frame.NotifyPixelsChanged();
            return frame;
        }
    }
}
