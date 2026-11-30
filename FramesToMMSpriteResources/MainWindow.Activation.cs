using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace FramesToMMSpriteResources
{
    // Window activation and the loading screen.
    //
    // Window.Activated doesn't always report the right state (it can report an activation while another window is in the foreground,
    // or the events arrive late when switching quickly), so it is only used as a signal: the real state is read from the foreground window.
    public sealed partial class MainWindow
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static readonly TimeSpan ACTIVATION_RECHECK_DELAY = TimeSpan.FromMilliseconds(150);

        private DispatcherQueueTimer? _activationTimer;
        private bool _isInitialLoadStarted = false;
        private bool _isFullLoadInProgress = false;
        private bool _isSystemDialogOpen = false;

        // null if it can't be told right now (for example while the foreground window is changing)
        static bool? IsOurAppForeground()
        {
            IntPtr foregroundWindow = GetForegroundWindow();
            if (foregroundWindow == IntPtr.Zero)
                return null;

            GetWindowThreadProcessId(foregroundWindow, out uint processId);
            // Popups and dialogs of the program count as the program
            return processId == (uint)Environment.ProcessId;
        }

        void ScheduleActivationSync()
        {
            // Right after the pending work, and once more a bit later in case the foreground window wasn't updated yet
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, SyncActivationState);

            if (_activationTimer == null)
            {
                _activationTimer = DispatcherQueue.CreateTimer();
                _activationTimer.IsRepeating = false;
                _activationTimer.Interval = ACTIVATION_RECHECK_DELAY;
                _activationTimer.Tick += (_, _) => SyncActivationState();
            }
            _activationTimer.Stop();
            _activationTimer.Start();
        }

        void SyncActivationState()
        {
            // Not loaded yet / loading everything: checked again when it's done
            if (!_isActivated || _isFullLoadInProgress || _isSystemDialogOpen)
                return;

            bool? isForeground = IsOurAppForeground();
            if (isForeground == true && !IsWindowActive)
            {
                ActivateProgram();
            }
            else if (isForeground == false && IsWindowActive)
            {
                DeactivateProgram();
            }
        }

        async Task ShowLoadingScreenAsync()
        {
            LoadingBorder.Visibility = Visibility.Visible;
            LoadingProgressRing.IsActive = true;
            // Let it get on screen before the UI thread gets busy with loading
            await WaitForRenderedFramesAsync(2);
        }

        void HideLoadingScreen()
        {
            LoadingProgressRing.IsActive = false;
            LoadingBorder.Visibility = Visibility.Collapsed;
        }

        static async Task WaitForRenderedFramesAsync(int frameCount)
        {
            var renderedTask = new TaskCompletionSource();
            int remaining = frameCount;

            void OnRendering(object? sender, object e)
            {
                if (--remaining > 0)
                    return;
                CompositionTarget.Rendering -= OnRendering;
                renderedTask.TrySetResult();
            }

            CompositionTarget.Rendering += OnRendering;

            // Don't wait forever if nothing gets rendered (for example the window is minimized)
            if (await Task.WhenAny(renderedTask.Task, Task.Delay(250)) != renderedTask.Task)
            {
                CompositionTarget.Rendering -= OnRendering;
            }
        }

        // Runs once, right after the window got loaded
        async void StartInitialLoad()
        {
            if (_isInitialLoadStarted)
                return;
            _isInitialLoadStarted = true;

            _isFullLoadInProgress = true;
            try
            {
                await ShowLoadingScreenAsync();

                ProgramConfig = LoadProgramConfig();

                WorkingPathTextBox.TextChanged -= WorkingPathTextBox_TextChanged;
                WorkingPathTextBox.Text = ProgramConfig.WorkingPath;
                WorkingPathTextBox.TextChanged += WorkingPathTextBox_TextChanged;

                SetUpTreeViewAndConfigs();

                CheckForUpdate();

                if (TreeViewControl.SelectedNode != null)
                {
                    ScrollToSelectedNodeAsync();
                }

                _isActivated = true;
                ApplyProgramConfigToUi();
            }
            finally
            {
                _isFullLoadInProgress = false;
                HideLoadingScreen();
            }

            // Usable right away if the window is in the foreground, otherwise once it gets activated
            if (IsOurAppForeground() != false)
            {
                MarkWindowActive();
            }
        }

        // Reloads everything from disk behind the loading screen.
        // Used when the changes can't be applied step by step (wrong hierarchy, the watcher lost events, unexpected error...).
        async void ReloadEverythingWithLoadingScreen()
        {
            if (_isFullLoadInProgress)
                return;

            _isFullLoadInProgress = true;
            try
            {
                if (!_isHierarchyError)
                {
                    // Keep the changes made in the program since the last save
                    SaveAllConfigs();
                }
                FrameCoordinateEditorControl.UnloadAnimation();
                AnimationSpriteFramePath = new string[3];
                StopFileSystemWatcher(); // started again by the reload

                await ShowLoadingScreenAsync();

                ReloadTreeViewAndConfigs();
                SyncWorkingPathHistoryFromConfig();
            }
            catch (Exception ex)
            {
                SetInfoBar(InfoBarSeverity.Error, "Reload failed", ex.Message);
            }
            finally
            {
                _isFullLoadInProgress = false;
                HideLoadingScreen();
            }

            // The window might have been activated / deactivated in the meantime
            SyncActivationState();
        }
    }
}
