using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FramesToMMSpriteResources
{
    public class SpriteFrame
    {
        // null if everything got trimmed (the frame is nothing but background): there's nothing to draw
        public SKBitmap? WriteableBitmap;
        public bool IsEmpty => WriteableBitmap == null;
        public SKRectI CroppedRect;
        public IntVector2 OriginalSize;

        public SpriteFrame(SKBitmap? writeableBitmap, SKRectI croppedRect, IntVector2 originalSize)
        {
            WriteableBitmap = writeableBitmap;
            CroppedRect = croppedRect;
            OriginalSize = originalSize;
        }
    }
}
