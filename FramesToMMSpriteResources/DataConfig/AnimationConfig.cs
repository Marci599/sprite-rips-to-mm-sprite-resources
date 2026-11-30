using FramesToMMSpriteResources.DataConfig;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace FramesToMMSpriteResources
{

    public class AnimationConfig : ParentConfig
    {
        [JsonPropertyName("regenerate")]
        public bool Regenerate = true;

  

        [JsonPropertyName("delay")]
        public int Delay = 1;

        [JsonPropertyName("loop_type")]
        public int LoopType = 0;

        [JsonPropertyName("skip")]
        public int Step = 1;

        [JsonPropertyName("offset")]
        public Vector2? Offset;

        [JsonPropertyName("recover_cropped_offset")]
        public RecoverCroppedOffset RecoverCroppedOffset = new();

        [JsonPropertyName("frame_configs")]
        public List<FrameConfig> FrameCongfigs;

        [JsonPropertyName("also_known_as")]
        public Dictionary<string, RangeConfig> AlsoKnownAs = new();

        [JsonPropertyName("processing_overwrite")]
        public ProcessingConfig? ProcessingOverwrite = null;

        // Only used when the animation has exactly one frame: then the turning frames are made from it in memory while generating
        [JsonPropertyName("rotating_frames")]
        public RotatingFramesConfig RotatingFrames = new();

        public AnimationConfig() { }

        public AnimationInterfaceConfig GetInterfaceConfig()
        {
            return (InterfaceConfig as AnimationInterfaceConfig)!;
    }
    }

    public class RotatingFramesConfig
    {
        // The total frame count, the original included. 1 means no rotating frames.
        [JsonPropertyName("frame_count")]
        public int FrameCount = 1;

        // 180 or 90 (degrees)
        [JsonPropertyName("angle")]
        public int Angle = 180;

        // The opacity (0-100) of the black overlay when the frame is seen from its edge
        [JsonPropertyName("darkening")]
        public int Darkening = 0;

        public RotatingFramesConfig() { }
    }

    public class RecoverCroppedOffset
    {
        public bool X = true;
        public bool Y = true;

        public RecoverCroppedOffset() { }
        public RecoverCroppedOffset(bool x, bool y)
        {
            this.X = x;
            this.Y = y;
        }
    }
}
