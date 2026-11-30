using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using SkiaSharp.Views.Windows;
using System;
using System.Runtime.InteropServices;

namespace FramesToMMSpriteResources;

// While a canvas is being resized it's turned off completely (collapsed): a swap chain panel stretches its last frame
// and lags behind while its size changes. Collapsed, it doesn't draw and its swap chain isn't resized at every step.
// It's turned back on once the resizing is over, and redrawn at its new size.
public sealed partial class FrameCoordinateEditor
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const int SM_SWAPBUTTON = 23;
    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;

    private ResizeHider _coordinateResizeHider = null!;
    private ResizeHider _previewResizeHider = null!;

    // Called from the constructor
    private void SetUpResizeHiding()
    {
        // A collapsed panel doesn't get size changes, so they are watched on what it fills
        _coordinateResizeHider = new ResizeHider(CoordinateCanvas, this);
        _previewResizeHider = new ResizeHider(AnimationPreviewCanvas, AnimationPreviewHostBorder);

        // If the drag gets interrupted (for example by switching windows), it counts as released
        PreviewResizeLeftHandle.PointerCaptureLost += PreviewResizeHandle_PointerReleased;
        PreviewResizeBottomHandle.PointerCaptureLost += PreviewResizeHandle_PointerReleased;
        PreviewResizeCornerHandle.PointerCaptureLost += PreviewResizeHandle_PointerReleased;
    }

    // The physical button that acts as the primary one (they can be swapped for left handed use)
    private static bool IsPrimaryMouseButtonDown()
    {
        int button = GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
        return (GetAsyncKeyState(button) & 0x8000) != 0;
    }

    private sealed class ResizeHider
    {
        // How long the size has to stay the same before the resizing counts as over
        private static readonly TimeSpan SETTLE_TIME = TimeSpan.FromMilliseconds(150);
        // After turning back on it's redrawn on this many frames too: the swap chain may only pick up its new size
        // after its first frame, which would leave the old picture on it
        private const int REFRESH_FRAMES_AFTER_TURNING_ON = 3;

        private readonly SKSwapChainPanel _panel;
        private readonly DispatcherTimer _settleTimer = new() { Interval = SETTLE_TIME };

        private bool _isHidden;
        private bool _isResizingExplicitly;
        private int _refreshFramesLeft;
        private bool _isRefreshing;

        public ResizeHider(SKSwapChainPanel panel, FrameworkElement sizeSource)
        {
            _panel = panel;
            _settleTimer.Tick += (_, _) => OnSettleTimerTick();
            sizeSource.SizeChanged += (_, e) => OnSizeChanged(e);
        }

        // Resizing with a clear start and end (dragging the preview's handles): off for the whole time
        public void BeginResize()
        {
            _isResizingExplicitly = true;
            _settleTimer.Stop();
            Hide();
        }

        public void EndResize()
        {
            if (!_isResizingExplicitly)
                return;
            _isResizingExplicitly = false;
            TurnBackOn();
        }

        // Any other size change (for example the window getting resized):
        // off until the size stops changing and the mouse button is released (while dragging the window's edge)
        private void OnSizeChanged(SizeChangedEventArgs e)
        {
            // The first size: nothing has been shown yet
            if (e.PreviousSize.Width <= 0 || e.PreviousSize.Height <= 0)
                return;

            Hide();
            if (!_isResizingExplicitly)
            {
                _settleTimer.Stop();
                _settleTimer.Start();
            }
        }

        private void OnSettleTimerTick()
        {
            _settleTimer.Stop();
            if (IsPrimaryMouseButtonDown())
            {
                // still dragging
                _settleTimer.Start();
                return;
            }
            TurnBackOn();
        }

        // Turns the panel off completely: it isn't drawn and isn't resized
        private void Hide()
        {
            _isHidden = true;
            _panel.Visibility = Visibility.Collapsed;
        }

        private void TurnBackOn()
        {
            if (!_isHidden || _isResizingExplicitly)
                return;

            _isHidden = false;
            _panel.Visibility = Visibility.Visible;

            // Redrawn once the layout gave it its new size, and on the next few frames
            _panel.LayoutUpdated -= OnLayoutUpdated;
            _panel.LayoutUpdated += OnLayoutUpdated;

            _refreshFramesLeft = REFRESH_FRAMES_AFTER_TURNING_ON;
            if (!_isRefreshing)
            {
                _isRefreshing = true;
                CompositionTarget.Rendering += OnRendering;
            }
        }

        private void OnLayoutUpdated(object? sender, object e)
        {
            _panel.LayoutUpdated -= OnLayoutUpdated;
            if (!_isHidden)
            {
                _panel.Invalidate();
            }
        }

        private void OnRendering(object? sender, object e)
        {
            // Turned off again, or refreshed enough
            if (_isHidden || _refreshFramesLeft <= 0)
            {
                CompositionTarget.Rendering -= OnRendering;
                _isRefreshing = false;
                return;
            }

            _refreshFramesLeft--;
            _panel.Invalidate();
        }
    }
}
