using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FramesToMMSpriteResources
{
    // "Generate rotating frames" in the Generating card: the settings of the turning card made from an animation's only frame.
    // A frame count of 1 means it's off. The frames themselves are only made in memory while generating (see RotatingFrameGenerator and Processer).
    public sealed partial class MainWindow
    {
        // Only offered when the selected animation has exactly one frame
        void UpdateRotatingFramesVisibility()
        {
            bool hasSingleFrame = TreeViewControl.SelectedNode?.Content is TreeItem { Depth: ItemDepth.Animation, Count: 1 };
            RotatingFramesPanel.Visibility = hasSingleFrame ? Visibility.Visible : Visibility.Collapsed;
        }

        // The angle and the darkening only matter when there are frames to generate
        void UpdateRotatingFramesEnabledState(int frameCount)
        {
            bool active = frameCount >= RotatingFrameGenerator.MIN_FRAME_COUNT;
            RotatingAngleComboBox.IsEnabled = active;
            RotatingDarkeningNumberBox.IsEnabled = active;
        }

        void DisplayRotatingFramesConfig(AnimationConfig animationConfig)
        {
            RotatingAngleComboBox.SelectionChanged -= RotatingAngleComboBox_SelectionChanged;
            RotatingFrameCountNumberBox.ValueChanged -= RotatingFrameCountNumberBox_ValueChanged;
            RotatingDarkeningNumberBox.ValueChanged -= RotatingDarkeningNumberBox_ValueChanged;

            RotatingFramesConfig config = animationConfig.RotatingFrames ??= new RotatingFramesConfig();

            RotatingFrameCountNumberBox.Value = config.FrameCount;
            RotatingAngleComboBox.SelectedIndex = config.Angle == 90 ? 1 : 0;
            RotatingDarkeningNumberBox.Value = config.Darkening;
            UpdateRotatingFramesEnabledState(config.FrameCount);

            RotatingAngleComboBox.SelectionChanged += RotatingAngleComboBox_SelectionChanged;
            RotatingFrameCountNumberBox.ValueChanged += RotatingFrameCountNumberBox_ValueChanged;
            RotatingDarkeningNumberBox.ValueChanged += RotatingDarkeningNumberBox_ValueChanged;

            UpdateRotatingFramesVisibility();
        }

        private void RotatingFrameCountNumberBox_ValueChanged(object sender, float? number)
        {
            if (number == null) return;
            int frameCount = (int)number;
            UpdateRotatingFramesEnabledState(frameCount);
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                (currentConfig.RotatingFrames ??= new RotatingFramesConfig()).FrameCount = frameCount;
            }
        }

        private void RotatingAngleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int angle = (sender as ComboBox)!.SelectedIndex == 1 ? 90 : 180;
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                (currentConfig.RotatingFrames ??= new RotatingFramesConfig()).Angle = angle;
            }
        }

        private void RotatingDarkeningNumberBox_ValueChanged(object sender, float? number)
        {
            if (number == null) return;
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                (currentConfig.RotatingFrames ??= new RotatingFramesConfig()).Darkening = (int)number;
            }
        }
    }
}
