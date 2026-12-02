using CommunityToolkit.WinUI;
using FramesToMMSpriteResources.DataConfig;
using Microsoft.ML.OnnxRuntime;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage.Pickers;
using static System.Net.Mime.MediaTypeNames;

//TODO: SHIFT RANGE SELECT

namespace FramesToMMSpriteResources
{
    public sealed partial class MainWindow : Window
    {
        private static readonly object[] _temp =
        {
            new CountToVisibilityConverter(),
            new BoolToVisibilityConverter(),
            new DepthToIconGlyphConverter(),
            new DepthToMarginConverter()
        };

        //PROGRAM CONFIG
        private static readonly string CONFIG_FILENAME = "config.json";
        private static readonly string INTERFACE_CONFIG_FILENAME = "interface.json";

        private const int _fadeOutMs = 50;
        private const int _fadeInMs = 100;

        private static readonly char IGNORE_CHAR = '_';

        private readonly JsonSerializerOptions jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            IncludeFields = true,
            TypeInfoResolverChain =
            {
                ConfigJsonContext.Default
            }
        };

        //VARIABLES
        static string GetExePath()
        {
            return Path.GetDirectoryName(Environment.ProcessPath);
        }

        public static string WorkingPath = GetExePath();

        public static ProgramConfig ProgramConfig;

        private HashSet<object> _currentConfigs;
        private HashSet<TreeItem> _selectedTreeItems = new();

        bool _isActivated = false;
 
        bool _isHierarchyError = true;

        private static bool _isCtrlHeld = false;
        public static bool IsCtrlHeld => _isCtrlHeld;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private bool _isGeneratePanelShowed = true;

        public string[] AnimationSpriteFramePath = new string[3];

        public ObservableCollection<string> BreadcrumbItems { get; } = new();

        public ObservableCollection<string> WorkingPathHistory { get; } = new();

        public ObservableCollection<AlsoKnownAsEntry> AlsoKnownAsEntries { get; } = new();

        bool _isPanelChangeInProgress = false;
        public bool IsPanelChangeInProgress
        {
            get => _isPanelChangeInProgress;
            set
            {
                _isPanelChangeInProgress = value;
                CheckForAllowNavigating();
            }
        }

        bool _isWindowActive = false;
        public bool IsWindowActive
        {
            get => _isWindowActive;
            set
            {
                _isWindowActive = value;
                CheckForAllowFrameEditing();
                CheckForAllowNavigating();
                CheckForAllowGenerating();
            }
        }

        bool _isGenerating = false;
        public bool IsGenerating
        {
            get => _isGenerating;
            set
            {
                _isGenerating = value;
                CheckForAllowProgramEditing();
                CheckForAllowNavigating();
            }
        }

        bool _isEnoughFrames = false;
        public bool IsEnoughFrames
        {
            get => _isEnoughFrames;
            set
            {
                _isEnoughFrames = value;
                CheckForAllowGenerating();
            }
        }

        bool _isLoadingFrames = false;
        public bool IsLoadingFrames
        {
            get => _isLoadingFrames;
            set
            {
                _isLoadingFrames = value;
                CheckForAllowFrameEditing();
            }
        }

        void CheckForAllowFrameEditing()
        {
            if (!_isLoadingFrames)
            {
                FrameCoordinateEditorControl.GetFramesLoadingBorder.Child.Visibility = Visibility.Collapsed;
            }
            else
            {
                FrameCoordinateEditorControl.GetFramesLoadingBorder.Child.Visibility = Visibility.Visible;
            }

            if (!_isGenerating && !_isLoadingFrames && _isWindowActive)
            {
                FrameCoordinateEditorControl.GetFramesLoadingBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                FrameCoordinateEditorControl.GetFramesLoadingBorder.Visibility = Visibility.Visible;
            }
            
        }

        void CheckForAllowGenerating()
        {
            bool isEnabled = (!_isGenerating && _isEnoughFrames && _isWindowActive);

            GenerateButton.IsEnabled = ReduceFileSizeCheckBox.IsEnabled = isEnabled;
            if (isEnabled)
            {
                ReduceFileSizeCheckBoxTexts.Opacity = 1;
            }
            else
            {
                ReduceFileSizeCheckBoxTexts.Opacity = 0.5;
            }
        }

        void CheckForAllowNavigating()
        {
            TreeViewControl.IsEnabled = HeaderBreadcrumbBar.IsEnabled = SettingsToggleButton.IsEnabled = (!_isPanelChangeInProgress && _isWindowActive && !_isGenerating);
        }

        void CheckForAllowProgramEditing()
        {
            ControlEnabler.IsEnabled = !_isGenerating;
            CheckForAllowNavigating();
            CheckForAllowGenerating();
            CheckForAllowFrameEditing();
        }
        string appVersion;

        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(TreeItem))]
        public MainWindow()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            appVersion = GetCurrentVersion();

            InitializeComponent();

     
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 625));
            
     
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "icon.ico"));

            AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;

            OverlappedPresenter presenter = OverlappedPresenter.Create();
            presenter.PreferredMinimumWidth = 735;
            presenter.PreferredMinimumHeight = 400;

            AppWindow.SetPresenter(presenter);

            Activated += MainWindow_Activated;

            HeaderBreadcrumbBar.ItemsSource = BreadcrumbItems;
            HeaderBreadcrumbBar.ItemClicked += BreadcrumbBar_ItemClicked;

            ProcessingCardControl.GetCropSpritesCheckBox.Click += CropSpritesCheckBox_Click;

            ProcessingOverwriteCardControl.GetCropSpritesCheckBox.Click += CropSpritesOverwriteCheckBox_Click;

            ProgramNameTextBlock.Text += appVersion == "9.9.9" ? "?.?.?" : appVersion;
        
            AppWindow.Closing += AppWindow_Closing;

            if (Content is UIElement root)
            {
                root.AddHandler(UIElement.PointerPressedEvent,
                    new PointerEventHandler(MainWindow_PointerPressed),
                    handledEventsToo: true);
            }

            // Everything gets loaded right after the window shows up, behind the loading screen
            MainRootGrid.Loaded += (_, _) => StartInitialLoad();


#if PORTABLE
        RemoveProgramTipText.Visibility = Visibility.Visible;
        WorkingPathTextBox.PlaceholderText = "Default";
      
#else
        UninstallButton.Visibility = Visibility.Visible;
        UninstallButton.Click += UninstallButton_Click;
        WorkingPathTextBox.PlaceholderText = "Missing";
#endif

        }

        private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            // The reported state isn't always right, so the event is only used as a signal to check the real state
            ScheduleActivationSync();
        }

        private void MainWindow_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            // A click inside the window means it's in the foreground: corrects the state if an activation event got lost
            SyncActivationState();
        }

        void DeactivateProgram()
        {
            if (!IsWindowActive) return;

            // Otherwise the text box would show the typed path while the previous one is loaded
            ApplyPendingWorkingPathChange();

            LoopTypeComboBox.IsDropDownOpen = false;
            RotatingAngleComboBox.IsDropDownOpen = false;
            ProcessingCardControl.GetMipmapComboBox.IsDropDownOpen = false;
            ProcessingCardControl.GetSamplingComboBox.IsDropDownOpen = false;
            ProcessingOverwriteCardControl.GetMipmapComboBox.IsDropDownOpen = false;
            ProcessingOverwriteCardControl.GetSamplingComboBox.IsDropDownOpen = false;

            IsWindowActive = false;

            ClearKeyboardState();
            EnableAlignButtons(false);
            FrameCoordinateEditorControl.UnloadAnimation();

            cts?.Cancel();

            SaveAllConfigs();
        }

        void ActivateProgram()
        {
            if (IsWindowActive || !_isActivated || _isFullLoadInProgress) return;

            AssetConfig? previousAssetConfig = ProgramConfig.AssetConfig;
            ProgramConfig = LoadProgramConfig();

            WorkingPathTextBox.TextChanged -= WorkingPathTextBox_TextChanged;
            WorkingPathTextBox.Text = ProgramConfig.WorkingPath;
            WorkingPathTextBox.TextChanged += WorkingPathTextBox_TextChanged;

            if (CanUpdateIncrementally(previousAssetConfig))
            {
                // Only what changed on disk since the window got deactivated is reloaded
                ProgramConfig.AssetConfig = previousAssetConfig;
                UpdateIncrementallyOnActivation();
            }
            else if (IsShownHierarchyErrorStillValid())
            {
                // Nothing is loaded and nothing that matters changed: no need to reload
                ClearPendingFsChanges();
            }
            else
            {
                ReloadEverythingWithLoadingScreen();
            }

            ApplyProgramConfigToUi();
            MarkWindowActive();
        }

        void ApplyProgramConfigToUi()
        {
            SyncWorkingPathHistoryFromConfig();

            ReduceFileSizeCheckBox.Click -= ReduceFileSizeCheckBox_Click;
            ReduceFileSizeCheckBox.IsChecked = ProgramConfig.ReduceFileSize;
            ReduceFileSizeCheckBox.Click += ReduceFileSizeCheckBox_Click;

            HintsToggle.Toggled -= HintsToggle_Toggled;
            HintsToggle.IsOn = ProgramConfig.ShowHints;
            ToggleTips(HintsToggle.IsOn);
            HintsToggle.Toggled += HintsToggle_Toggled;
        }

        void MarkWindowActive()
        {
            IsWindowActive = true;
            IsPanelChangeInProgress = false;

            SyncKeyboardState();
        }

        private void HintsToggle_Toggled(object sender, RoutedEventArgs e)
        {
            var ts = (sender as ToggleSwitch)!;
            ToggleTips(ts.IsOn);
    
            ProgramConfig.ShowHints = ts.IsOn;
        }

        void ToggleTips(bool isOn)
        {
            var visibility = Visibility.Visible;
            if (!isOn)
            {
                visibility = Visibility.Collapsed;
            }
            AutoSizeHelperText.Visibility = visibility;
            CropHelperText.Visibility = visibility;
            SkipStepsHelperText.Visibility = visibility;
            AnimationOffsetHelperText.Visibility = visibility;
            RecoverOffsetsEnabledHelperText.Visibility = visibility;
            AlsoKnownAsHelperText.Visibility = visibility;
            RemoveMovementHelperText.Visibility = visibility;

            
            HdPngHelperText.Visibility = visibility;
            RecoverOffsetsDisabledHelperText.Visibility = visibility;

            ProcessingCardControl.GetProcessingColorHelperText.Visibility = visibility;
            ProcessingCardControl.GetProcessingCroppingHelperText1.Visibility = visibility;
            ProcessingCardControl.GetProcessingCroppingHelperText2.Visibility = visibility;

            ProcessingOverwriteCardControl.GetProcessingColorHelperText.Visibility = visibility;
            ProcessingOverwriteCardControl.GetProcessingCroppingHelperText1.Visibility = visibility;
            ProcessingOverwriteCardControl.GetProcessingCroppingHelperText2.Visibility = visibility;

            RotatingFramesHelperText.Visibility = visibility;

        }

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            args.Cancel = true;
            _ = DispatcherQueue.TryEnqueue(async () =>
            {
                SetInfoBar(InfoBarSeverity.Informational, "Saving", "The program will close soon");
                SavePendingWorkingPathChangeWithoutLoading();
                SaveAllConfigs();
                StopFileSystemWatcher();
                Close();
            });
        }

        private static readonly TimeSpan WORKING_PATH_TYPING_DELAY = TimeSpan.FromMilliseconds(350);
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _workingPathTimer;

        private void WorkingPathTextBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (ProgramConfig.WorkingPath == sender.Text)
            {
                _workingPathTimer?.Stop();
                return;
            }

            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                if (WorkingPathHistory.Count > 0)
                {
                    sender.IsSuggestionListOpen = true;
                }

                // While typing, it's only loaded once the typing pauses, not on every key press
                if (_workingPathTimer == null)
                {
                    _workingPathTimer = DispatcherQueue.CreateTimer();
                    _workingPathTimer.IsRepeating = false;
                    _workingPathTimer.Interval = WORKING_PATH_TYPING_DELAY;
                    _workingPathTimer.Tick += (_, _) => ApplyWorkingPathFromTextBox();
                }
                _workingPathTimer.Stop();
                _workingPathTimer.Start();
                return;
            }

            // Picked from the list or browsed: right away
            ApplyWorkingPathFromTextBox();
        }

        void ApplyWorkingPathFromTextBox()
        {
            _workingPathTimer?.Stop();

            string newPath = WorkingPathTextBox.Text;
            if (ProgramConfig.WorkingPath == newPath) return;

            SaveAllConfigs();
            ProgramConfig.WorkingPath = newPath;
            AddWorkingPathToHistoryIfValid(newPath);
            SyncWorkingPathHistoryFromConfig();
            FrameCoordinateEditorControl.UnloadAnimation();

            ReloadTreeViewAndConfigs();
        }

        // A path that was typed but not loaded yet
        void ApplyPendingWorkingPathChange()
        {
            if (_workingPathTimer?.IsRunning == true)
            {
                ApplyWorkingPathFromTextBox();
            }
        }

        // When closing there's no need to load it, it only has to be saved for the next start
        void SavePendingWorkingPathChangeWithoutLoading()
        {
            if (_workingPathTimer?.IsRunning != true) return;
            _workingPathTimer.Stop();

            string newPath = WorkingPathTextBox.Text;
            if (ProgramConfig.WorkingPath == newPath) return;

            SaveAllConfigs(); // what's loaded belongs to the previous path
            ProgramConfig.WorkingPath = newPath;
            AddWorkingPathToHistoryIfValid(newPath);
        }

        private void WorkingPathTextBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is string path)
            {
            
                sender.Text = path;
            }
        }

        private void WorkingPathTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            SyncWorkingPathHistoryFromConfig();
            if (WorkingPathHistory.Count > 0)
            {
                WorkingPathTextBox.IsSuggestionListOpen = true;
            }
        }

        private void SyncWorkingPathHistoryFromConfig()
        {
            WorkingPathHistory.Clear();
            foreach (var path in GetValidWorkingPathHistory(WorkingPathTextBox.Text))
            {
                WorkingPathHistory.Add(path);
            }
        }

        private IEnumerable<string> GetValidWorkingPathHistory(string? excludedPath = null)
        {
            return (ProgramConfig.WorkingPathHistory ?? [])
                .Where(path => !string.Equals(path, excludedPath, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(10);
        }

        private bool IsValidWorkingPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return false;
            }

     
            return AreSubjectsCorrect(path);
        
        }

        private void AddWorkingPathToHistoryIfValid(string? path)
        {
            if (!IsValidWorkingPath(path))
            {
                return;
            }

            ProgramConfig.WorkingPathHistory ??= [];
            ProgramConfig.WorkingPathHistory.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
            ProgramConfig.WorkingPathHistory.Insert(0, path!);
            ProgramConfig.WorkingPathHistory = GetValidWorkingPathHistory()
                .ToList();

            SyncWorkingPathHistoryFromConfig();
        }

        private void GeneratePathTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            ProgramConfig.AssetConfig!.InterfaceConfig.GeneratePath = (sender as TextBox)!.Text;
        }

        private void ReduceFileSizeCheckBox_Click(object sender, RoutedEventArgs e)
        {
            ProgramConfig.ReduceFileSize = (sender as CheckBox)!.IsChecked!.Value;
        }

        void SaveAllConfigs()
        { 
            SaveProgramConfig();
            if (_isHierarchyError || ProgramConfig.AssetConfig?.SubjectConfigs == null)
                return;

            SaveJson(Path.Combine(WorkingPath, CONFIG_FILENAME), ProgramConfig.AssetConfig);
            SaveJson(Path.Combine(WorkingPath, INTERFACE_CONFIG_FILENAME), ProgramConfig.AssetConfig.InterfaceConfig);

            // Only what's loaded is saved. Folders that appeared on disk in the meantime have no config in memory yet.
            foreach (var (subjectName, subjectConfig) in ProgramConfig.AssetConfig.SubjectConfigs)
            {
                string subjectDir = Path.Combine(WorkingPath, subjectName);
                if (Directory.Exists(subjectDir))
                {
                    SaveSubjectConfigs(subjectDir, subjectConfig);
                }
            }
        }

        void SaveSubjectConfigs(string subjectDir, SubjectConfig subjectConfig)
        {
            SaveJson(Path.Combine(subjectDir, CONFIG_FILENAME), subjectConfig);
            SaveJson(Path.Combine(subjectDir, INTERFACE_CONFIG_FILENAME), subjectConfig.InterfaceConfig);
            if (subjectConfig.AnimationConfigs == null)
                return;

            foreach (var (animationName, animationConfig) in subjectConfig.AnimationConfigs)
            {
                string animationDir = Path.Combine(subjectDir, animationName);
                if (Directory.Exists(animationDir))
                {
                    SaveAnimationConfigs(animationDir, animationConfig);
                }
            }
        }

        void SaveAnimationConfigs(string animationDir, AnimationConfig animationConfig)
        {
            SaveJson(Path.Combine(animationDir, CONFIG_FILENAME), animationConfig);
            SaveJson(Path.Combine(animationDir, INTERFACE_CONFIG_FILENAME), animationConfig.InterfaceConfig);
        }

        private void SaveJson(string filePath, object classToSave)
        {
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(classToSave, jsonOptions);
                if (IsKnownJsonContent(filePath, bytes) && File.Exists(filePath))
                    return; // nothing changed since it was last written or read
                File.WriteAllBytes(filePath, bytes);
                RememberJsonContent(filePath, bytes);
            }
            catch (Exception ex)
            {
                var title = "Config save Failed";
                var filename = string.IsNullOrEmpty(filePath) ? "" : Path.GetFileName(filePath);
                SetInfoBar(InfoBarSeverity.Error, title, $"Could not save {filename}\n{ex.Message}");
            }
        }

        private T LoadJson<T>(string filePath) where T : new()
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    RememberJsonContent(filePath, Array.Empty<byte>());
                    return new T();
                }
                var bytes = File.ReadAllBytes(filePath);
                RememberJsonContent(filePath, bytes);
                if (bytes == null || bytes.Length == 0)
                    return new T();

                var obj = JsonSerializer.Deserialize<T>(bytes, jsonOptions);
                return obj ?? new T();
            }
            catch (Exception ex)
            {
                var title = "Config failed to load";
                SetInfoBar(InfoBarSeverity.Error, title, $"Could not load {filePath}\n{ex.Message}");

                return new T();
            }
        }

        public static string GetUserConfigDirectory()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Marci599","FramesToSpriteResources");
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return dir;
        }

        private ProgramConfig LoadProgramConfig()
        {
            var configPath = Path.Combine(GetUserConfigDirectory(), CONFIG_FILENAME);

            //Debug.WriteLine(configPath);
            //Debug.WriteLine(Path.Exists(configPath));
            var loaded = LoadJson<ProgramConfig>(configPath);
            return loaded;
        }

        void SaveProgramConfig()
        {
            var configPath = Path.Combine(GetUserConfigDirectory(), CONFIG_FILENAME);
            SaveJson(configPath, ProgramConfig);
            //Debug.WriteLine(configPath);
        }

        void ReloadTreeViewAndConfigs()
        {
            TreeViewControl.RootNodes.Clear();
            ProgramConfig.AssetConfig = null;
            TryCloseInfoBar();
            SetUpTreeViewAndConfigs();
        }

        void SetUpTreeViewAndConfigs()
        {
   
            _isHierarchyError = false;
            ClearPendingFsChanges();
                              
            TreeViewControl.ItemInvoked -= TreeViewControl_ItemInvoked;
            TreeViewControl.ItemInvoked += TreeViewControl_ItemInvoked;

            TreeViewControl.PointerPressed -= TreeViewControl_PointerPressed;
            TreeViewControl.PointerPressed += TreeViewControl_PointerPressed;

            TreeViewControl.Expanding -= TreeViewControl_Expanding;
            TreeViewControl.Expanding += TreeViewControl_Expanding;

            TreeViewControl.Collapsed -= TreeViewControl_Collapsed;
            TreeViewControl.Collapsed += TreeViewControl_Collapsed;

            AssetConfigBorder.Visibility = Visibility.Collapsed;
            WorkingPathHelperText.Visibility = Visibility.Visible;
            WorkingPathTextBox.CornerRadius = new CornerRadius(4, 0, 0, 4);
            BrowseFolderButton.CornerRadius = new CornerRadius(0, 4, 4, 0);
            GeneratePathTextBox.TextChanged -= GeneratePathTextBox_TextChanged;
            IsHdCheckBox.Click -= ClickIsHdCheckBox;

#if PORTABLE
            WorkingPath = GetExePath();
            if (!string.IsNullOrWhiteSpace(ProgramConfig.WorkingPath))
            {
                WorkingPath = ProgramConfig.WorkingPath;
                AddWorkingPathToHistoryIfValid(ProgramConfig.WorkingPath);
            }
#else
            WorkingPath = ProgramConfig.WorkingPath;
            if (!string.IsNullOrWhiteSpace(ProgramConfig.WorkingPath))
            {
                AddWorkingPathToHistoryIfValid(ProgramConfig.WorkingPath);
            }
            else
            {
                StopFileSystemWatcher();
                _isHierarchyError = true;
                _shownHierarchyState = HierarchyState.Missing;
                TreeViewPlaceHolderButton.Visibility = Visibility.Collapsed;
                TreeViewPlaceHolderStackPanel.Visibility = Visibility.Visible;
                TreeViewPlaceHolderText.Text = "Cannot display hierarchy";
                OpenSettingsAndHideGeneratePanelImmediately();
                return;
            }
#endif


      

            if (!Directory.Exists(WorkingPath))
            {
                StopFileSystemWatcher();
                _isHierarchyError = true;
                _shownHierarchyState = HierarchyState.Missing;
                
                TreeViewPlaceHolderButton.Visibility = Visibility.Collapsed;
                TreeViewPlaceHolderStackPanel.Visibility = Visibility.Visible;
                TreeViewPlaceHolderText.Text = "Cannot display hierarchy";
                OpenSettingsAndHideGeneratePanelImmediately();
                SetInfoBar(InfoBarSeverity.Error, "Working directory path is incorrect", $"{WorkingPath} does not exist", false);
                return;
            }

            // Also watches while the hierarchy is wrong / empty, so fixing it gets noticed
            EnsureFileSystemWatcher();

            if (Directory.GetDirectories(WorkingPath).Length == 0)
            {
                _isHierarchyError = true;
                _shownHierarchyState = HierarchyState.Empty;
                TreeViewPlaceHolderText.Text = "Empty working directory";
                TreeViewPlaceHolderButton.Visibility = Visibility.Visible;
                TreeViewPlaceHolderStackPanel.Visibility = Visibility.Visible;
                OpenSettingsAndHideGeneratePanelImmediately();
                return;
            }
  
            if (AreSubjectsCorrect())
            {
                _shownHierarchyState = HierarchyState.Correct;
                SetUpSubjectTreeViewAndConfigs();
                TreeViewPlaceHolderStackPanel.Visibility = Visibility.Collapsed;

                if (TreeViewControl.SelectedNode == null)
                {
                    OpenSettingsAndHideGeneratePanelImmediately();
                }
                else
                {
                    ChangeConfigPanelIfNecessary(TreeViewControl.SelectedNode, false, true);
                
                }
            }
            else
            {
                _isHierarchyError = true;
    
                TreeViewPlaceHolderText.Text = "Cannot display hierarchy";
                TreeViewPlaceHolderButton.Visibility = Visibility.Collapsed;
                TreeViewPlaceHolderStackPanel.Visibility = Visibility.Visible;
                _shownHierarchyState = HierarchyState.Wrong;
                OpenSettingsAndHideGeneratePanelImmediately();
                if (!string.IsNullOrWhiteSpace(ProgramConfig.WorkingPath))
                {
                    SetInfoBar(InfoBarSeverity.Error, "Wrong hierarchy or missing folders", "The way you've set your files and folders up is wrong...", false);
                }
            }            
        }

        async void ScrollToSelectedNodeAsync()
        {
            await Task.Delay(60);
     
            if (TreeViewControl.FindDescendant<TreeViewList>() is TreeViewList list)
            {
                list.ScrollIntoView(TreeViewControl.SelectedNode);
            }
        }

        void SetUpSubjectTreeViewAndConfigs()
        {
            AssetConfigBorder.Visibility = Visibility.Visible;
            WorkingPathHelperText.Visibility = Visibility.Collapsed;
            WorkingPathTextBox.CornerRadius = new CornerRadius(4, 0, 0, 0);
            BrowseFolderButton.CornerRadius = new CornerRadius(0, 4, 0, 0);
            ProgramConfig.AssetConfig = LoadJson<AssetConfig>(Path.Combine(WorkingPath, CONFIG_FILENAME));
            ProgramConfig.AssetConfig.InterfaceConfig = LoadJson<AssetInterfaceConfig>(Path.Combine(WorkingPath, INTERFACE_CONFIG_FILENAME));

            ProgramConfig.SelectedNodePath ??= [];

            GeneratePathTextBox.Text = ProgramConfig.AssetConfig!.InterfaceConfig.GeneratePath;
            IsHdCheckBox.IsChecked = ProgramConfig.AssetConfig!.IsHd;
            GeneratePathTextBox.TextChanged += GeneratePathTextBox_TextChanged;
            IsHdCheckBox.Click += ClickIsHdCheckBox;

            _selectedTreeItems = [];

            foreach (string subjectName in GetValidChildDirectoryNames(WorkingPath))
            {
                SubjectConfig subjectConfig = LoadSubjectConfigFromDisk(subjectName);
                ProgramConfig.AssetConfig!.SubjectConfigs![subjectName] = subjectConfig;
                TreeViewControl.RootNodes.Add(BuildSubjectNode(subjectName, subjectConfig));
            }

            RestoreSelectionFromConfig();
        }

        // Names of the folders directly inside the given folder, without the ignored ones
        static List<string> GetValidChildDirectoryNames(string path)
        {
            List<string> names = [];
            foreach (string directory in Directory.GetDirectories(path))
            {
                string name = Path.GetFileName(directory);
                if (!string.IsNullOrEmpty(name) && !name.StartsWith(IGNORE_CHAR))
                {
                    names.Add(name);
                }
            }
            return names;
        }

        SubjectConfig LoadSubjectConfigFromDisk(string subjectName)
        {
            string subjectDir = Path.Combine(WorkingPath, subjectName);
            SubjectConfig subjectConfig = LoadJson<SubjectConfig>(Path.Combine(subjectDir, CONFIG_FILENAME));
            subjectConfig.InterfaceConfig = LoadJson<SubjectInterfaceConfig>(Path.Combine(subjectDir, INTERFACE_CONFIG_FILENAME));
            subjectConfig.Processing ??= (ProcessingConfig)ProgramConfig.AssetConfig!.ProcessingDefault.Clone();
            return subjectConfig;
        }

        AnimationConfig LoadAnimationConfigFromDisk(string subjectName, string animationName)
        {
            string animationDir = Path.Combine(WorkingPath, subjectName, animationName);
            AnimationConfig animationConfig = LoadJson<AnimationConfig>(Path.Combine(animationDir, CONFIG_FILENAME));
            animationConfig.InterfaceConfig = LoadJson<AnimationInterfaceConfig>(Path.Combine(animationDir, INTERFACE_CONFIG_FILENAME));
            return animationConfig;
        }

        // Builds a subject node with all of its animations and frames.
        // Animation configs that are already in memory are kept, the missing ones are loaded from disk.
        TreeViewNode BuildSubjectNode(string subjectName, SubjectConfig subjectConfig)
        {
            var subjectTreeItem = new TreeItem(subjectName, ItemDepth.Subject);
            var subjectTreeViewNode = new TreeViewNode { Content = subjectTreeItem, IsExpanded = subjectConfig.InterfaceConfig.IsExpanded };

            subjectConfig.AnimationConfigs ??= [];
            List<string> animationNames = GetValidChildDirectoryNames(Path.Combine(WorkingPath, subjectName));
            foreach (string animationName in animationNames)
            {
                if (!subjectConfig.AnimationConfigs.TryGetValue(animationName, out AnimationConfig? animationConfig))
                {
                    animationConfig = LoadAnimationConfigFromDisk(subjectName, animationName);
                    subjectConfig.AnimationConfigs[animationName] = animationConfig;
                }
                subjectTreeViewNode.Children.Add(BuildAnimationNode(subjectName, animationName, animationConfig));
            }
            PruneMissing(subjectConfig.AnimationConfigs, animationNames);

            UpdateSubjectCount(subjectTreeViewNode);
            return subjectTreeViewNode;
        }

        TreeViewNode BuildAnimationNode(string subjectName, string animationName, AnimationConfig animationConfig)
        {
            var animationTreeItem = new TreeItem(animationName, ItemDepth.Animation);
            var animationTreeViewNode = new TreeViewNode { Content = animationTreeItem, IsExpanded = animationConfig.InterfaceConfig.IsExpanded };
            SyncFrames(subjectName, animationName, animationConfig, animationTreeViewNode);
            return animationTreeViewNode;
        }

        // Matches the frame configs and the frame nodes of an animation to the png files in its folder.
        // Returns true if the list of frames changed.
        bool SyncFrames(string subjectName, string animationName, AnimationConfig animationConfig, TreeViewNode animationTreeViewNode)
        {
            var animationTreeItem = (TreeItem)animationTreeViewNode.Content;
            animationConfig.FrameCongfigs ??= [];

            List<string> previousFrameNames = animationConfig.FrameCongfigs
                .Take(animationTreeViewNode.Children.Count)
                .Select(frameConfig => frameConfig.Name)
                .ToList();
            List<string> frameNames = [];

            string animationDir = Path.Combine(WorkingPath, subjectName, animationName);
            int frameIndex = 0;
            foreach (string frameFile in Directory.GetFiles(animationDir, "*.png"))
            {
                string fileName = Path.GetFileNameWithoutExtension(frameFile);
                frameNames.Add(fileName);

                if (frameIndex < animationConfig.FrameCongfigs.Count)
                {
                    animationConfig.FrameCongfigs[frameIndex].Name = fileName;
                }
                else if (animationConfig.FrameCongfigs.Count == 0)
                {
                    animationConfig.FrameCongfigs.Add(new FrameConfig(fileName));
                }
                else
                {
                    var frameConfigCopy = (FrameConfig)animationConfig.FrameCongfigs[animationConfig.FrameCongfigs.Count - 1].Clone();
                    frameConfigCopy.Name = fileName;
                    animationConfig.FrameCongfigs.Add(frameConfigCopy);
                }
                frameIndex++;
            }

            if (animationConfig.GetInterfaceConfig().GeneratedFrameCount == -1)
            {
                animationConfig.GetInterfaceConfig().GeneratedFrameCount = frameIndex;
            }

            animationTreeItem.Count = frameIndex;
            animationTreeItem.CountText = /*$"{animationConfig.GeneratedFrameCount} → */frameIndex.ToString();

            // Frame nodes are named by their index, so only the end of the list changes
            IList<TreeViewNode> frameNodes = animationTreeViewNode.Children;
            while (frameNodes.Count > frameIndex)
            {
                frameNodes.RemoveAt(frameNodes.Count - 1);
            }
            for (int i = frameNodes.Count; i < frameIndex; i++)
            {
                frameNodes.Add(new TreeViewNode { Content = new TreeItem(i.ToString("D4"), ItemDepth.Frame) });
            }

            return !previousFrameNames.SequenceEqual(frameNames);
        }

        static void UpdateSubjectCount(TreeViewNode subjectTreeViewNode)
        {
            int framesSum = 0;
            foreach (TreeViewNode animationTreeViewNode in subjectTreeViewNode.Children)
            {
                framesSum += ((TreeItem)animationTreeViewNode.Content).Count;
            }
            var subjectTreeItem = (TreeItem)subjectTreeViewNode.Content;
            subjectTreeItem.Count = framesSum;
            subjectTreeItem.CountText = framesSum.ToString();
        }

        // Removes the entries whose folder is gone, and puts the rest in the folders' order (the tree's order).
        // A new entry would be added to the end of the dictionary (or into the hole of a removed one), but the order matters:
        // it's the order the configs are saved in. Same instance, so every reference to it sees the new order.
        static void PruneMissing<T>(Dictionary<string, T> dictionary, List<string> existingNames)
        {
            var ordered = new List<KeyValuePair<string, T>>(dictionary.Count);
            foreach (string name in existingNames)
            {
                if (dictionary.TryGetValue(name, out T? value))
                {
                    ordered.Add(new KeyValuePair<string, T>(name, value));
                }
            }

            if (ordered.Count == dictionary.Count && dictionary.Keys.SequenceEqual(ordered.Select(pair => pair.Key)))
                return;

            dictionary.Clear();
            foreach (var (name, value) in ordered)
            {
                dictionary[name] = value;
            }
        }

        static TreeViewNode? FindChild(IList<TreeViewNode> children, string name)
        {
            foreach (TreeViewNode child in children)
            {
                if (((TreeItem)child.Content).Text == name)
                    return child;
            }
            return null;
        }

        IList<TreeViewNode>? FindChildrenByPath(List<string> path)
        {
            IList<TreeViewNode> children = TreeViewControl.RootNodes;
            foreach (string name in path)
            {
                TreeViewNode? node = FindChild(children, name);
                if (node == null)
                    return null;
                children = node.Children;
            }
            return children;
        }

        // Marks the nodes in ProgramConfig.SelectedNodePath / SelectedNodes as selected and drops the ones that don't exist anymore.
        // Returns the node that became the TreeView's selected node (null if nothing is selected).
        TreeViewNode? RestoreSelectionFromConfig()
        {
            ClearAllTreeItemSelections();

            List<string> selectedNames = ProgramConfig.SelectedNodes ?? [];
            IList<TreeViewNode>? siblings = FindChildrenByPath(ProgramConfig.SelectedNodePath ?? []);

            List<string> trimmedSelectedNodes = [];
            TreeViewNode? primaryNode = null;
            if (siblings != null)
            {
                foreach (string name in selectedNames)
                {
                    TreeViewNode? node = FindChild(siblings, name);
                    if (node == null || trimmedSelectedNodes.Contains(name))
                        continue;

                    trimmedSelectedNodes.Add(name);
                    var treeItem = (TreeItem)node.Content;
                    treeItem.IsSelected = true;
                    _selectedTreeItems.Add(treeItem);
                    primaryNode = node; // the last one is the primary selection
                }
            }

            ProgramConfig.SelectedNodes = trimmedSelectedNodes;
            if (TreeViewControl.SelectedNode != primaryNode)
            {
                TreeViewControl.SelectedNode = primaryNode;
            }
            return primaryNode;
        }

        void UpdateBreadcrumb(params string[] items)
        {
            BreadcrumbItems.Clear();
            foreach (var item in items)
                BreadcrumbItems.Add(item);
        }

        private async void BreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
        {
            int clickedIndex = args.Index;

            while (ProgramConfig.SelectedNodePath!.Count > clickedIndex + 1)
            {
                ProgramConfig.SelectedNodePath.RemoveAt(ProgramConfig.SelectedNodePath.Count - 1);
            }

            TreeViewNode? selectedNode = null;

            foreach (TreeViewNode subjectNode in TreeViewControl.RootNodes)
            {
                if ((subjectNode.Content as TreeItem)!.Text == ProgramConfig.SelectedNodePath[0])
                {
                    if (ProgramConfig.SelectedNodePath.Count == 1)
                    {
                        TreeViewControl.SelectedNode = subjectNode;
                        selectedNode = subjectNode;
                        break;
                    }
                    else
                    {
                        foreach (TreeViewNode animationNode in subjectNode.Children)
                        {
                            if ((animationNode.Content as TreeItem)!.Text == ProgramConfig.SelectedNodePath[1])
                            {
                                if (ProgramConfig.SelectedNodePath.Count == 2)
                                {
                                    TreeViewControl.SelectedNode = animationNode;
                                    selectedNode = animationNode;
                                    break;
                                }
                            }
                        }
                        break;
                    }
                }
            }

            FadeOutAllPanels(false, true);
            ChangeConfigPanelAsync(selectedNode!, true);
        }

        private async void AnimateGeneratePanel(bool show)
        {
            if (_isGeneratePanelShowed == show) return;
            _isGeneratePanelShowed = show;

            var compositor = ElementCompositionPreview.GetElementVisual(SaveBarBorder).Compositor;
            var saveBarVisual = ElementCompositionPreview.GetElementVisual(SaveBarBorder);
            var bottomPanelVisual = ElementCompositionPreview.GetElementVisual(BottomBarStackPanel);

            var animationDuration = TimeSpan.FromMilliseconds(_fadeOutMs + _fadeInMs);

            if (show)
            {
                PrimaryInfoBar.CornerRadius = new CornerRadius(8, 8, 0, 0);

                var cubicEaseOut = compositor.CreateCubicBezierEasingFunction(
                       new System.Numerics.Vector2(0.215f, 0.61f),
                       new System.Numerics.Vector2(0.355f, 1.0f)
                   );

                var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();

                opacityAnimation.InsertKeyFrame(0f, 0f);
                opacityAnimation.InsertKeyFrame(1f, 1f, cubicEaseOut);

                opacityAnimation.Duration = animationDuration;

                saveBarVisual.StartAnimation("Opacity", opacityAnimation);

                var offsetAnimation = compositor.CreateVector3KeyFrameAnimation();

                offsetAnimation.InsertKeyFrame(0f, new Vector3(0, (float)SaveBarBorder.ActualHeight, 0));
                offsetAnimation.InsertKeyFrame(1f, Vector3.Zero, cubicEaseOut);

                offsetAnimation.Duration = animationDuration;

                bottomPanelVisual.StartAnimation("Offset", offsetAnimation);
            }
            else
            {
                var cubicEaseIn = compositor.CreateCubicBezierEasingFunction(
                      new System.Numerics.Vector2(0.55f, 0.055f),
                      new System.Numerics.Vector2(0.675f, 0.19f)
                   );

                var saveBarHeight = SaveBarBorder.ActualHeight;

                var opacityAnimation = compositor.CreateScalarKeyFrameAnimation();

                opacityAnimation.InsertKeyFrame(0f, 1f);
                opacityAnimation.InsertKeyFrame(1f, 0f, cubicEaseIn);

                opacityAnimation.Duration = animationDuration;

                saveBarVisual.StartAnimation("Opacity", opacityAnimation);

                var offsetAnimation = compositor.CreateVector3KeyFrameAnimation();

                offsetAnimation.InsertKeyFrame(0f, Vector3.Zero);
                offsetAnimation.InsertKeyFrame(1f, new Vector3(0, (float)saveBarHeight, 0), cubicEaseIn);

                offsetAnimation.Duration = animationDuration;

                bottomPanelVisual.StartAnimation("Offset", offsetAnimation);

                await Task.Delay(animationDuration);
                PrimaryInfoBar.CornerRadius = new CornerRadius(8, 8, 8, 8);
            }
        }

        void TryCloseInfoBar()
        {
            if (!PrimaryInfoBar.IsClosable && PrimaryInfoBar.Title != "Generating")
            {
                PrimaryInfoBar.IsOpen = false;
                SaveBarBorder.CornerRadius = new CornerRadius(8, 8, 8, 8);
            }
        }

        private static bool AreSubjectsCorrect()
        {
            return AreSubjectsCorrect(WorkingPath);
        }

        // The hierarchy is right if the deepest folder is exactly 2 levels deep (subject / animation).
        // Only looks 3 levels deep, anything deeper is wrong anyway (a big wrong folder used to be walked completely).
        private static bool AreSubjectsCorrect(string workingPath)
        {
            try
            {
                bool hasAnimation = false;
                foreach (string subjectDir in Directory.EnumerateDirectories(workingPath))
                {
                    foreach (string animationDir in Directory.EnumerateDirectories(subjectDir))
                    {
                        if (Directory.EnumerateDirectories(animationDir).Any())
                            return false;
                        hasAnimation = true;
                    }
                }
                return hasAnimation;
            }
            catch
            {
                return false;
            }
        }

        private void TreeViewControl_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
        {
            var node = (args.InvokedItem as TreeViewNode)!;

            var selectedNodesCount = ProgramConfig.SelectedNodes?.Count ?? 0;

            bool isMultiSelectScenario =
                selectedNodesCount > 1 ||
                (selectedNodesCount == 1 && IsCtrlHeld && TreeViewControl.SelectedNode != node);

            if (isMultiSelectScenario)
            {
                if (TreeViewControl.SelectedNode == node)
                {
                    var nodeTreeItem = (TreeItem)node.Content!;
                    nodeTreeItem.IsSelected = false;
                    _selectedTreeItems.Remove(nodeTreeItem);

                    ProgramConfig.SelectedNodes!.RemoveAt(
                        ProgramConfig.SelectedNodes.Count - 1);
                   

                    var lastSelected = ProgramConfig.SelectedNodes.Last();

                    node = node.Parent.Children
                        .Cast<TreeViewNode>()
                        .First(n => ((TreeItem)n.Content!).Text == lastSelected);
                }

                TreeViewControl.SelectedNode = node;
                ChangeConfigPanelIfNecessary(node, true);
                WaitThenSelect(node);
                return;
            }

            if (TreeViewControl.SelectedNode == node)
            {
                TreeViewControl.SelectedNode = null;
            }
            else
            {
                TreeViewControl.SelectedNode = node;
                ChangeConfigPanelIfNecessary(node, true);
            }
        }

        async void WaitThenSelect(TreeViewNode node)
        {
            await Task.Yield();
            TreeViewControl.SelectedNode = node;
        }

        void ChangeConfigPanelIfNecessary(TreeViewNode node, bool animate = true, bool nowGenerated = false)
        { 
            SettingsToggleButton.IsChecked = false;

            ItemDepth depth = (node.Content as TreeItem)!.Depth;
            bool sameDepth = false;
            if(ProgramConfig.SelectedNodes != null && (
               depth == ItemDepth.Subject && ProgramConfig.SelectedNodePath!.Count == 0 ||
               depth == ItemDepth.Animation && ProgramConfig.SelectedNodePath!.Count == 1 ||
               depth == ItemDepth.Frame && ProgramConfig.SelectedNodePath!.Count == 2))
            {
                sameDepth = true;
                animate = false;
            }

            FadeOutAllPanels(sameDepth, animate);
            ChangeConfigPanelAsync(node, animate, nowGenerated);
        }

        void FadeOutAllPanels(bool sameDepth, bool animate = true)
        {
            var panels = new[] { SubjectPanel, AnimationsPanel, FramePanel, HelpPanel };
            foreach (var panel in panels)
            {
                if (panel.Visibility == Visibility.Visible)
                {
                    if (animate)
                    {
                        FadeOutPanel(panel, sameDepth);
                    }
                    else if (!sameDepth)
                    {
                        panel.Visibility = Visibility.Collapsed;
                    }               
                }
            }
        }

        void FadeOutPanel(UIElement panel, bool sameDepth)
        {
            var storyboard = new Storyboard();
            var doubleAnimation = new DoubleAnimation
            {
                From = 1.0,
                To = 0.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(_fadeOutMs)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            Storyboard.SetTarget(doubleAnimation, panel);
            Storyboard.SetTargetProperty(doubleAnimation, "Opacity");
            storyboard.Children.Add(doubleAnimation);
    
            storyboard.Completed += (s, e) =>
            {
                if (!sameDepth)
                {
                    panel.Visibility = Visibility.Collapsed;
                }
                panel.Opacity = 1.0;
            };

            storyboard.Begin();
        }

        static void FadeInPanel(UIElement panel)
        {
            panel.Opacity = 0.0;
            panel.Visibility = Visibility.Visible;

            if (panel.RenderTransform is not TranslateTransform translateTransform)
            {
                translateTransform = new TranslateTransform();
                panel.RenderTransform = translateTransform;
            }

            var storyboard = new Storyboard();
            var opacityAnimation = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(_fadeInMs)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(opacityAnimation, panel);
            Storyboard.SetTargetProperty(opacityAnimation, "Opacity");
            storyboard.Children.Add(opacityAnimation);

            var translateAnimation = new DoubleAnimation
            {
                From = 10.0,
                To = 0.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(_fadeInMs)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(translateAnimation, translateTransform);
            Storyboard.SetTargetProperty(translateAnimation, "Y");
            storyboard.Children.Add(translateAnimation);

            storyboard.Begin();
        }

        void CheckFrameCountAndDisplayWarning(int count)
        {
            if (count <= 0)
            {
                SetInfoBar(InfoBarSeverity.Warning, "Animations are empty", "Add at least one frame to at least one animation.", false);
                IsEnoughFrames = false;
            }
            else
            {
                IsEnoughFrames = true;
                TryCloseInfoBar();
            }
        }

        void HandleSelection(TreeItem selectedNode, bool nowGenerated, List<string> newSelectedNodePath)
        {
            bool inSamePath = ProgramConfig.SelectedNodePath!.SequenceEqual(newSelectedNodePath);
            if ((!inSamePath || !IsCtrlHeld) && !nowGenerated)
            {
                ProgramConfig.SelectedNodes = [];
                ClearAllTreeItemSelections();
            }

            ProgramConfig.SelectedNodePath = newSelectedNodePath;
            // Nothing was selected (for example Settings was open) and Ctrl was held, so the list wasn't recreated above
            ProgramConfig.SelectedNodes ??= [];
            ProgramConfig.SelectedNodes.Remove(selectedNode.Text);
            ProgramConfig.SelectedNodes.Add(selectedNode.Text);
            RemoveMovementButton.IsEnabled = ProgramConfig.SelectedNodes.Count > 1;
            selectedNode.IsSelected = true;
            _selectedTreeItems.Add(selectedNode);
        }

        async void ChangeConfigPanelAsync(TreeViewNode node, bool animate = true, bool nowGenerated = false)
        {
            startedEditingListViewOnce = false;
            UIElement panelToShow = HelpPanel;

            ItemDepth depth = (node.Content as TreeItem)!.Depth;
            AnimateGeneratePanel(show: true);
            var selectedNode = (node.Content as TreeItem)!;

            SettingsToggleButton.IsChecked = false;
            switch (depth)
            {
                case ItemDepth.Subject:
                    panelToShow = SubjectPanel;  
                    var subjectName = (node.Content as TreeItem)!.Text;
                    HandleSelection(selectedNode, nowGenerated, []);
                    UpdateBreadcrumb(string.Join(", ", ProgramConfig.SelectedNodes!.OrderBy(s => s)));
                    CheckFrameCountAndDisplayWarning((node.Content as TreeItem)!.Count);

                    GenerateButton.Content = $"Generate {selectedNode.Text}";

                    _currentConfigs = [];
                    foreach (string selectedNodeName in ProgramConfig.SelectedNodes!)
                    {
                        _currentConfigs.Add(ProgramConfig.AssetConfig!.SubjectConfigs![selectedNodeName]);
                    }
                    var subjectConfig = ProgramConfig.AssetConfig!.SubjectConfigs![subjectName];
                    if (animate)
                    {
                        IsPanelChangeInProgress = true;
                        await Task.Delay(_fadeOutMs);
                        FadeInPanel(panelToShow);
                    }
                    else
                    {
                        panelToShow.Visibility = Visibility.Visible;
                    }
                    DisplaySubjectConfigAsync(subjectConfig);
                    break;

                case ItemDepth.Animation:
                    panelToShow = AnimationsPanel;
                    subjectName = (node.Parent.Content as TreeItem)!.Text;
                    string animationName = (node.Content as TreeItem)!.Text;
                    HandleSelection(selectedNode!, nowGenerated, [subjectName]);
                    UpdateBreadcrumb(subjectName, string.Join(", ", ProgramConfig.SelectedNodes!.OrderBy(s => s)));
                    CheckFrameCountAndDisplayWarning((node.Parent.Content as TreeItem)!.Count);

                    GenerateButton.Content = $"Generate {ProgramConfig.SelectedNodePath![0]}";

                    _currentConfigs = [];
                    foreach (string selectedNodeName in ProgramConfig.SelectedNodes!)
                    {
                        _currentConfigs.Add(ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![selectedNodeName]);
                    }

                    var animationConfig = ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName];
                    subjectConfig = ProgramConfig.AssetConfig!.SubjectConfigs![subjectName];
                    if (animate)
                    {
                        IsPanelChangeInProgress = true;
                        await Task.Delay(_fadeOutMs);
                        FadeInPanel(panelToShow);
                    }
                    else
                    {
  
                        panelToShow.Visibility = Visibility.Visible;
                    }
                    DisplayAnimationCongifAsync(subjectConfig, animationConfig);
                    break;

                case ItemDepth.Frame:
                    panelToShow = FramePanel;
                    subjectName = (node.Parent.Parent.Content as TreeItem)!.Text;
                    animationName = (node.Parent.Content as TreeItem)!.Text;
                    string frameName = (node.Content as TreeItem)!.Text;
                    bool isFromFramePanel = (ProgramConfig.SelectedNodePath != null && ProgramConfig.SelectedNodePath.Count == 2);
                    HandleSelection(selectedNode, nowGenerated, [subjectName, animationName]);
                    UpdateBreadcrumb(subjectName, animationName, string.Join(", ", ProgramConfig.SelectedNodes!.OrderBy(s => s)));
                    CheckFrameCountAndDisplayWarning((node.Parent.Parent.Content as TreeItem)!.Count);

                    GenerateButton.Content = $"Generate {ProgramConfig.SelectedNodePath![0]}";

                    _currentConfigs = [];
                    foreach (string selectedNodeName in ProgramConfig.SelectedNodes!)
                    {
                        _currentConfigs.Add(ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName].FrameCongfigs[int.Parse(selectedNodeName)]);
                    }

                    subjectConfig = ProgramConfig.AssetConfig!.SubjectConfigs![subjectName];
                    animationConfig = subjectConfig.AnimationConfigs![animationName];
               
     
                    int frameCount = TreeViewControl.SelectedNode!.Parent.Children.Count;
                    EnableAlignButtons(false);
                    if (animate)
                    {
                        IsPanelChangeInProgress = true;
                        await Task.Delay(_fadeOutMs);
                        FadeInPanel(panelToShow);
                    }
                    else
                    {
               
                        panelToShow.Visibility = Visibility.Visible;
                    }
                    DisplayFrameConfigAsync(subjectName, animationName, frameName, isFromFramePanel, frameCount, subjectConfig, animationConfig);               
                    break;

                default:
                    break;
            }
            if (animate)
            {
                await Task.Delay(_fadeInMs);
                IsPanelChangeInProgress = false;
            }
       
        }

        void DisplaySubjectConfigAsync(SubjectConfig subjectConfig)
        {
            ProcessingCardControl.GetRemoveBackgroundCheckBox.Click -= ClickRemoveBackground;
            ProcessingCardControl.GetCropLeftCheckBox.Click -= ClickCropLeftCheckBox;
            ProcessingCardControl.GetCropTopCheckBox.Click -= ClickCropTopCheckBox;
            ProcessingCardControl.GetCropRightCheckBox.Click -= ClickCropRightCheckBox;
            ProcessingCardControl.GetCropBottomCheckBox.Click -= ClickCropBottomCheckBox;

            ProcessingCardControl.GetResizeTextBox.ValueChanged -= ResizeTextBox_ValueChanged;
            ProcessingCardControl.GetSamplingComboBox.SelectionChanged -= SamplingComboBox_SelectionChanged;
            ProcessingCardControl.GetMipmapComboBox.SelectionChanged -= MipmapComboBox_SelectionChanged;
            ProcessingCardControl.GetColorTextBox.ValueChanged -= ColorTextBox_TextChanged;
            ProcessingCardControl.GetColorTextBox.TextChanged -= ProcessingCardControl.ColorTextBox_TextChanged;
            ProcessingCardControl.GetThresholdTextBox.ValueChanged -= ThresholdTextBox_ValueChanged;

            SheetWidthTextBox.ValueChanged -= SheetWidthTextBox_ValueChanged;
            SheetHeightTextBox.ValueChanged -= SheetHeightTextBox_ValueChanged;

            NoteTextBox.TextChanged -= NoteTextBox_ValueChanged;

            subjectConfig.Export ??= new SubjectExportConfig();

            ProcessingCardControl.GetRemoveBackgroundCheckBox.IsChecked = subjectConfig.Processing.RemoveBackground;
            ProcessingCardControl.GetCropLeftCheckBox.IsChecked = subjectConfig.Processing.CropLeft;
            ProcessingCardControl.GetCropTopCheckBox.IsChecked = subjectConfig.Processing.CropTop;
            ProcessingCardControl.GetCropRightCheckBox.IsChecked = subjectConfig.Processing.CropRight;
            ProcessingCardControl.GetCropBottomCheckBox.IsChecked = subjectConfig.Processing.CropBottom;

            ProcessingCardControl.GetResizeTextBox.Value = subjectConfig.Processing.ResizeToPercent;
            ProcessingCardControl.GetSamplingComboBox.SelectedIndex = subjectConfig.Processing.FilterMode;
            ProcessingCardControl.GetMipmapComboBox.SelectedIndex = subjectConfig.Processing.MipmapMode;

            ProcessingCardControl.GetThresholdTextBox.Value = subjectConfig.Processing.ColorThreshold;
            SheetWidthTextBox.Value = subjectConfig.Export.Width;
            SheetHeightTextBox.Value = subjectConfig.Export.Height;

            NoteTextBox.Text = subjectConfig.Note;

            ProcessingCardControl.GetColorTextBox.Value = subjectConfig.Processing.BackgroundColor;
            ProcessingCardControl.UpdateColorPreview();

            ProcessingCardControl.GetRemoveBackgroundCheckBox.Click += ClickRemoveBackground;
            ProcessingCardControl.GetCropLeftCheckBox.Click += ClickCropLeftCheckBox;
            ProcessingCardControl.GetCropTopCheckBox.Click += ClickCropTopCheckBox;
            ProcessingCardControl.GetCropRightCheckBox.Click += ClickCropRightCheckBox;
            ProcessingCardControl.GetCropBottomCheckBox.Click += ClickCropBottomCheckBox;

            ProcessingCardControl.GetResizeTextBox.ValueChanged += ResizeTextBox_ValueChanged;
            ProcessingCardControl.GetSamplingComboBox.SelectionChanged += SamplingComboBox_SelectionChanged;
            ProcessingCardControl.GetMipmapComboBox.SelectionChanged += MipmapComboBox_SelectionChanged;
            ProcessingCardControl.GetColorTextBox.ValueChanged += ColorTextBox_TextChanged;
            ProcessingCardControl.GetColorTextBox.TextChanged += ProcessingCardControl.ColorTextBox_TextChanged;
            ProcessingCardControl.GetThresholdTextBox.ValueChanged += ThresholdTextBox_ValueChanged;

            SheetWidthTextBox.ValueChanged += SheetWidthTextBox_ValueChanged;
            SheetHeightTextBox.ValueChanged += SheetHeightTextBox_ValueChanged;

            NoteTextBox.TextChanged += NoteTextBox_ValueChanged;

            SetCheckedState();
        }

        void DisplayAnimationCongifAsync(SubjectConfig subjectConfig, AnimationConfig animationConfig)
        {
            RegenerateCheckBox.Click -= ClickRegenerateCheckBox;
    
            RecoverXCheckBox.Click -= ClickRecoverXCheckBox;
            RecoverYCheckBox.Click -= ClickRecoverYCheckBox;

            DelayTextBox.ValueChanged -= DelayTextBox_ValueChanged;
            LoopTypeComboBox.SelectionChanged -= LoopTypeComboBox_SelectionChanged;
            SkipTextBox.ValueChanged -= SkipTextBox_ValueChanged;

            AnimationOffsetXTextBox.ValueChanged -= AnimationOffsetXTextBox_ValueChanged;
            AnimationOffsetYTextBox.ValueChanged -= AnimationOffsetYTextBox_ValueChanged;

            AlsoKnownAsTextBox.TextChanged -= AlsoKnownAsTextBox_TextChanged;
            AlsoKnownAsAddButton.Click -= AlsoKnownAsAddButton_Click;

            animationConfig.RecoverCroppedOffset ??= new RecoverCroppedOffset();
            animationConfig.Offset ??= new Vector2(0, 0);

            RegenerateCheckBox.IsChecked = animationConfig.Regenerate;
      
            RecoverXCheckBox.IsChecked = animationConfig.RecoverCroppedOffset.X;
            RecoverYCheckBox.IsChecked = animationConfig.RecoverCroppedOffset.Y;

            DelayTextBox.Value = animationConfig.Delay;

            LoopTypeComboBox.SelectedIndex = animationConfig.LoopType;

            SkipTextBox.Value = animationConfig.Step;

            AnimationOffsetXTextBox.Value = animationConfig.Offset.Value.X;
            AnimationOffsetYTextBox.Value = animationConfig.Offset.Value.Y;

            AlsoKnownAsTextBox.Text = (animationConfig.InterfaceConfig as AnimationInterfaceConfig)!.AlsoKnownAs;

            RegenerateCheckBox.Click += ClickRegenerateCheckBox;
          
            RecoverXCheckBox.Click += ClickRecoverXCheckBox;
            RecoverYCheckBox.Click += ClickRecoverYCheckBox;

            DelayTextBox.ValueChanged += DelayTextBox_ValueChanged;
            LoopTypeComboBox.SelectionChanged += LoopTypeComboBox_SelectionChanged;

            SkipTextBox.ValueChanged += SkipTextBox_ValueChanged;

            AnimationOffsetXTextBox.ValueChanged += AnimationOffsetXTextBox_ValueChanged;
            AnimationOffsetYTextBox.ValueChanged += AnimationOffsetYTextBox_ValueChanged;

            AlsoKnownAsTextBox.TextChanged += AlsoKnownAsTextBox_TextChanged;    
            AlsoKnownAsAddButton.Click += AlsoKnownAsAddButton_Click;

            PopulateAlsoKnownAsList();
            AlsoKnownAsListView.ItemsSource = AlsoKnownAsEntries;
            CheckAlsoKnownAsAddButtonState(subjectConfig);



            ProcessingConfig configToSetFrom;

            if (animationConfig.ProcessingOverwrite != null)
            {
                configToSetFrom = animationConfig.ProcessingOverwrite;
                RemoveOverwriteButton.Visibility = Visibility.Visible;
            }
            else
            {
                configToSetFrom = subjectConfig.Processing??new();
                RemoveOverwriteButton.Visibility = Visibility.Collapsed;
            }

            UpdateOverwriteUI(configToSetFrom);
            DisplayRotatingFramesConfig(animationConfig);
        }

        void UpdateOverwriteUI(ProcessingConfig configToSetFrom)
        {

            ProcessingOverwriteCardControl.GetRemoveBackgroundCheckBox.Click -= ClickOverwriteRemoveBackground;
            ProcessingOverwriteCardControl.GetCropLeftCheckBox.Click -= ClickOverwriteCropLeftCheckBox;
            ProcessingOverwriteCardControl.GetCropTopCheckBox.Click -= ClickOverwriteCropTopCheckBox;
            ProcessingOverwriteCardControl.GetCropRightCheckBox.Click -= ClickOverwriteCropRightCheckBox;
            ProcessingOverwriteCardControl.GetCropBottomCheckBox.Click -= ClickOverwriteCropBottomCheckBox;

            ProcessingOverwriteCardControl.GetResizeTextBox.ValueChanged -= ResizeOverwriteTextBox_ValueChanged;
            ProcessingOverwriteCardControl.GetSamplingComboBox.SelectionChanged -= SamplingOverwriteComboBox_SelectionChanged;
            ProcessingOverwriteCardControl.GetMipmapComboBox.SelectionChanged -= MipmapOverwriteComboBox_SelectionChanged;
            ProcessingOverwriteCardControl.GetColorTextBox.ValueChanged -= ColorOverwriteTextBox_TextChanged;
            ProcessingOverwriteCardControl.GetThresholdTextBox.ValueChanged -= ThresholdOverwriteTextBox_ValueChanged;

            ProcessingOverwriteCardControl.GetColorTextBox.TextChanged -= ProcessingOverwriteCardControl.ColorTextBox_TextChanged;

            ProcessingOverwriteCardControl.GetRemoveBackgroundCheckBox.IsChecked = configToSetFrom.RemoveBackground;
            ProcessingOverwriteCardControl.GetCropLeftCheckBox.IsChecked = configToSetFrom.CropLeft;
            ProcessingOverwriteCardControl.GetCropTopCheckBox.IsChecked = configToSetFrom.CropTop;
            ProcessingOverwriteCardControl.GetCropRightCheckBox.IsChecked = configToSetFrom.CropRight;
            ProcessingOverwriteCardControl.GetCropBottomCheckBox.IsChecked = configToSetFrom.CropBottom;

            ProcessingOverwriteCardControl.GetResizeTextBox.Value = configToSetFrom.ResizeToPercent;
            ProcessingOverwriteCardControl.GetSamplingComboBox.SelectedIndex = configToSetFrom.FilterMode;
            ProcessingOverwriteCardControl.GetMipmapComboBox.SelectedIndex = configToSetFrom.MipmapMode;
            ProcessingOverwriteCardControl.GetThresholdTextBox.Value = configToSetFrom.ColorThreshold;
            ProcessingOverwriteCardControl.GetColorTextBox.Value = configToSetFrom.BackgroundColor;
            ProcessingOverwriteCardControl.UpdateColorPreview();


            ProcessingOverwriteCardControl.GetRemoveBackgroundCheckBox.Click += ClickOverwriteRemoveBackground;
            ProcessingOverwriteCardControl.GetCropLeftCheckBox.Click += ClickOverwriteCropLeftCheckBox;
            ProcessingOverwriteCardControl.GetCropTopCheckBox.Click += ClickOverwriteCropTopCheckBox;
            ProcessingOverwriteCardControl.GetCropRightCheckBox.Click += ClickOverwriteCropRightCheckBox;
            ProcessingOverwriteCardControl.GetCropBottomCheckBox.Click += ClickOverwriteCropBottomCheckBox;

            ProcessingOverwriteCardControl.GetResizeTextBox.ValueChanged += ResizeOverwriteTextBox_ValueChanged;
            ProcessingOverwriteCardControl.GetSamplingComboBox.SelectionChanged += SamplingOverwriteComboBox_SelectionChanged;
            ProcessingOverwriteCardControl.GetMipmapComboBox.SelectionChanged += MipmapOverwriteComboBox_SelectionChanged;
            ProcessingOverwriteCardControl.GetColorTextBox.ValueChanged += ColorOverwriteTextBox_TextChanged;
            ProcessingOverwriteCardControl.GetThresholdTextBox.ValueChanged += ThresholdOverwriteTextBox_ValueChanged;

            ProcessingOverwriteCardControl.GetColorTextBox.TextChanged += ProcessingOverwriteCardControl.ColorTextBox_TextChanged;

            SetOverwriteCheckedState();
        }

        CancellationTokenSource? cts= null;

        async void DisplayFrameConfigAsync(string subjectName, string animationName, string frameName, bool isFromFramePanel, int frameCount, SubjectConfig subjectConfig, AnimationConfig animationConfig)
        {

            DirectionTextBox.ValueChanged -= DirectionTextBox_ValueChanged;
            SpeedTextBox.ValueChanged -= SpeedTextBox_ValueChanged;

            BasedOnRadioButtons.SelectionChanged -= BasedOnRadioButtons_SelectionChanged;
            AlignOnXAxis.Click -= AlignOnXAxis_Click;
            AlignOnYAxis.Click -= AlignOnYAxis_Click;

            OffsetXTextBox.ValueChanged -= OffsetXTextBox_ValueChanged;
            OffsetYTextBox.ValueChanged -= OffsetYTextBox_ValueChanged;
            MultiplyTextBox.ValueChanged -= MultiplyTextBox_ValueChanged;
       
            string[] newPath = [subjectName, animationName];

            bool subjectEquals = (AnimationSpriteFramePath[0] == newPath[0]);
            bool animationEquals = (subjectEquals && AnimationSpriteFramePath[1] == newPath[1]);
            bool isCancelled = false;
            if (!animationEquals)
            {
   
                if (!subjectEquals || (!isFromFramePanel && animationName != AnimationSpriteFramePath[1]))
                {
                    FrameCoordinateEditorControl.UnloadAnimation();
                }
                FrameCoordinateEditorControl.PreviewSpriteFrames = [];
                AnimationSpriteFramePath = newPath;
                cts?.Cancel();
                isCancelled = true;
            }


            int selectedIndex = int.Parse(frameName);
            var frameConfig = animationConfig.FrameCongfigs[selectedIndex];

            AnimationInterfaceConfig animationInterfaceConfig = (animationConfig.InterfaceConfig as AnimationInterfaceConfig)!;

            DirectionTextBox.Value = animationInterfaceConfig.Direction;
            SpeedTextBox.Value = animationInterfaceConfig.Speed;

            BasedOnRadioButtons.SelectedIndex = (int)animationInterfaceConfig.AlignBasedOn;
            AlignOnXAxis.IsChecked = animationInterfaceConfig.AlignOnXAxis;
            AlignOnYAxis.IsChecked = animationInterfaceConfig.AlignOnYAxis;

            OffsetXTextBox.Value = frameConfig.Offset.X;
            OffsetYTextBox.Value = frameConfig.Offset.Y;
            MultiplyTextBox.Value = frameConfig.MultipyDelayBy;

            DirectionTextBox.ValueChanged += DirectionTextBox_ValueChanged;
            SpeedTextBox.ValueChanged += SpeedTextBox_ValueChanged;

            BasedOnRadioButtons.SelectionChanged += BasedOnRadioButtons_SelectionChanged;
            AlignOnXAxis.Click += AlignOnXAxis_Click;
            AlignOnYAxis.Click += AlignOnYAxis_Click;

            OffsetXTextBox.ValueChanged += OffsetXTextBox_ValueChanged;
            OffsetYTextBox.ValueChanged += OffsetYTextBox_ValueChanged;
            MultiplyTextBox.ValueChanged += MultiplyTextBox_ValueChanged;
            if (IsLoadingFrames && !isCancelled) return;
            cts = new();
            try
            {
                await LoadCoordinateEditorAsync(subjectName, animationName, subjectConfig, frameName, selectedIndex, frameConfig, frameCount, cts.Token);
            }
            catch
            {
                IsLoadingFrames = false;
            }
            finally
            {
                cts = null;
            }
        }

        // Runs on a background thread
        static SpriteFrame LoadPreviewSpriteFrame(string framePath, SubjectConfig subjectConfig, ProcessingConfig processingConfig, SKColor backgroundSKColor, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            SKBitmap? skb;
            using (var stream = File.OpenRead(framePath))
            using (var codec = SKCodec.Create(stream))
            {
                if (codec == null)
                    throw new Exception($"Failed to decode image: {framePath}");

                // Always 4 bytes per pixel in BGRA order (grayscale or 16 bit pngs too), which the pixel helpers expect
                var desiredInfo = new SKImageInfo(
                    width: codec.Info.Width,
                    height: codec.Info.Height,
                    colorType: SKColorType.Bgra8888,
                    alphaType: SKAlphaType.Unpremul
                );
                skb = SKBitmap.Decode(codec, desiredInfo);
            }
            if (skb == null)
                throw new Exception($"Failed to decode image: {framePath}");

            IntVector2 originalSize = new(skb.Width, skb.Height);

            if (backgroundSKColor.Alpha != 0 && processingConfig.RemoveBackground)
                ColorHelper.RemoveColorWithThresholdInPlace(skb, backgroundSKColor.Red, backgroundSKColor.Green, backgroundSKColor.Blue, backgroundSKColor.Alpha, processingConfig.ColorThreshold);

            var (left, top, right, bottom) = ColorHelper.RectTrimColor(skb, subjectConfig, (backgroundSKColor.Red, backgroundSKColor.Green, backgroundSKColor.Blue, backgroundSKColor.Alpha), processingConfig);
            SKRectI rect = new(left, top, right, bottom);

            bool isSame = (left == 0 && top == 0 && right == skb.Width && bottom == skb.Height);
            if ((processingConfig.CropLeft || processingConfig.CropTop || processingConfig.CropRight || processingConfig.CropBottom || processingConfig.RemoveBackground || backgroundSKColor.Alpha == 0) && !isSame)
            {
                if (right <= left || bottom <= top)
                {
                    // nothing but background: everything is trimmed, nothing is drawn
                    skb.Dispose();
                    return new SpriteFrame(null, rect, originalSize);
                }

                var cropped = ColorHelper.CropBitmap(skb, left, top, right - left, bottom - top);
                skb.Dispose(); // only the cropped copy is kept
                return new SpriteFrame(cropped, rect, originalSize);
            }
            return new SpriteFrame(skb, rect, originalSize);
        }

        async Task LoadCoordinateEditorAsync(string subjectName, string animationName, SubjectConfig subjectConfig, string frameName, int selectedIndex, FrameConfig frameConfig, int frameCount, CancellationToken ct)
        {

            FrameCoordinateEditorControl.SpritePositionMoved -= SpriteOffset_ValueMoved;
            string animationPath = Path.Combine(WorkingPath, subjectName, animationName);
            var animationConfig = subjectConfig.AnimationConfigs![animationName];
            if (FrameCoordinateEditorControl.PreviewSpriteFrames.Count == 0)
            {
                IsLoadingFrames = true;

                ProcessingConfig processingConfig = animationConfig.ProcessingOverwrite ?? subjectConfig.Processing!;

                ColorHelper.TryParse(processingConfig.BackgroundColor, out byte a, out byte r, out byte g, out byte b);
                SKColor backgroundSKColor = new(r, g, b, a);

                // The paths are read here, the frames are decoded and processed in parallel
                string[] framePaths = new string[frameCount];
                for (int i = 0; i < frameCount; i++)
                {
                    framePaths[i] = Path.Combine(animationPath, $"{animationConfig.FrameCongfigs[i].Name}.png");
                }

                var loadedFrames = new SpriteFrame?[frameCount];
                try
                {
                    await Task.Run(() =>
                    {
                        var parallelOptions = new ParallelOptions
                        {
                            CancellationToken = ct,
                            MaxDegreeOfParallelism = Environment.ProcessorCount
                        };
                        Parallel.For(0, frameCount, parallelOptions, i =>
                        {
                            loadedFrames[i] = LoadPreviewSpriteFrame(framePaths[i], subjectConfig, processingConfig, backgroundSKColor, ct);
                        });
                    }, ct);
                }
                catch
                {
                    // cancelled or failed: the frames that got loaded are not used
                    foreach (SpriteFrame? loadedFrame in loadedFrames)
                    {
                        loadedFrame?.WriteableBitmap?.Dispose();
                    }
                    throw;
                }

                List<SpriteFrame> tempAnimationSpriteFrames = new(frameCount);
                foreach (SpriteFrame? loadedFrame in loadedFrames)
                {
                    tempAnimationSpriteFrames.Add(loadedFrame!);
                }


                var selectedNodeAfter = TreeViewControl.SelectedNode;
                if (selectedNodeAfter != null)
                {
                    var selectedNodeAfterContent = selectedNodeAfter.Content as TreeItem;
                    if (selectedNodeAfterContent!.Depth == ItemDepth.Frame)
                    {
                        frameName = selectedNodeAfterContent.Text;
                        selectedIndex = int.Parse(frameName);
                        frameConfig = animationConfig.FrameCongfigs[selectedIndex];
                    }
                }

                IsLoadingFrames = false;
                FrameCoordinateEditorControl.LoadAnimation(tempAnimationSpriteFrames, subjectConfig, animationName, backgroundSKColor);
            }
            
            FrameCoordinateEditorControl.SetSpriteIndex(selectedIndex);
            EnableAlignButtons(true);
            FrameCoordinateEditorControl.SpritePositionMoved += SpriteOffset_ValueMoved;

            if (IsWindowActive)
            {
                SyncKeyboardState();
            }                  
        }

        FrameConfig GetCurrentFrameConfig()
        {
            var subjectName = (TreeViewControl.SelectedNode.Parent.Parent.Content as TreeItem)!.Text;
            var animationName = (TreeViewControl.SelectedNode.Parent.Content as TreeItem)!.Text;
            string frameName = (TreeViewControl.SelectedNode.Content as TreeItem)!.Text;
            return ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName].FrameCongfigs[int.Parse(frameName)];
        }

        AnimationConfig GetCurrentFrameAnimationConfig()
        {
            var node = TreeViewControl.SelectedNode;
            var subjectName = (node.Parent.Parent.Content as TreeItem)!.Text;
            var animationName = (node.Parent.Content as TreeItem)!.Text;
            return ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName];
        }

        AnimationConfig GetCurrentAnimationConfig()
        {
            var node = TreeViewControl.SelectedNode;
            var subjectName = (node.Parent.Content as TreeItem)!.Text;
            var animationName = (node.Content as TreeItem)!.Text;
            return ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName];
        }

        SubjectConfig GetCurrentAnimationSubjectConfig()
        {
            var node = TreeViewControl.SelectedNode;
            var subjectName = (node.Parent.Content as TreeItem)!.Text;
            return ProgramConfig.AssetConfig!.SubjectConfigs![subjectName];
        }

        SubjectConfig GetCurrentSubjectConfig()
        {
            var node = TreeViewControl.SelectedNode;
            var subjectName = (node.Content as TreeItem)!.Text;
            return ProgramConfig.AssetConfig!.SubjectConfigs![subjectName];
        }

        public void RefreshOffsetFieldVisually()
        {
            OffsetXTextBox.ValueChanged -= OffsetXTextBox_ValueChanged;
            OffsetYTextBox.ValueChanged -= OffsetYTextBox_ValueChanged;

            var frameConfig = GetCurrentFrameConfig();

            OffsetXTextBox.Value = frameConfig.Offset.X;
            OffsetYTextBox.Value = frameConfig.Offset.Y;

            OffsetXTextBox.ValueChanged += OffsetXTextBox_ValueChanged;
            OffsetYTextBox.ValueChanged += OffsetYTextBox_ValueChanged;
        }
        private void RemoveMovementButton_Click(object sender, RoutedEventArgs e)
        {
            var animationNode = TreeViewControl.SelectedNode.Parent;

            AnimationConfig animationConfig = GetCurrentFrameAnimationConfig();
            AnimationInterfaceConfig animationInterfaceConfig = (animationConfig.InterfaceConfig as AnimationInterfaceConfig)!;
            List<FrameConfig> frameConfigList = animationConfig.FrameCongfigs;

            Vector2? initialPosition = null;
            for (int i = 0; i < animationNode.Children.Count; i++)
            {
                var frameNodeContent = (animationNode.Children[i].Content as TreeItem)!;
                if (frameNodeContent.IsSelected)
                {
                    if (initialPosition == null)
                    {
                        initialPosition = new(frameConfigList[i].Offset.X, frameConfigList[i].Offset.Y);
                    }
                    else
                    {
                        initialPosition -= ConvertToVector2(animationInterfaceConfig.Direction, animationInterfaceConfig.Speed);
                        frameConfigList[i].Offset = new((int)Math.Round(initialPosition.Value.X), (int)Math.Round(initialPosition.Value.Y));
                    }
                }
            }
            // The shown frame's offset may have changed (refreshing it doesn't change anything)
            RefreshOffsetFieldVisually();
            FrameCoordinateEditorControl.UpdateVisuals();
        }

        public Vector2 ConvertToVector2(double angleInDegrees, float distance)
        {
            double radians = (angleInDegrees * Math.PI) / 180.0;

            float x = (float)(Math.Sin(radians) * distance);
            float y = (float)(Math.Cos(radians) * distance);

            return new Vector2(x, y);
        }


        private enum HorizontalAlign
        {
            Left,
            Center,
            Right
        }

        private enum VerticalAlign
        {
            Top,
            Center,
            Bottom
        }

        void EnableAlignButtons(bool isEnable)
        {
            AlignDownRightButton.IsEnabled = isEnable;
            AlignDownButton.IsEnabled = isEnable;
            AlignDownLeftButton.IsEnabled = isEnable;

            AlignRightButton.IsEnabled = isEnable;
            AlignCenterButton.IsEnabled = isEnable;
            AlignLeftButton.IsEnabled = isEnable;

            AlignUpRightButton.IsEnabled = isEnable;
            AlignUpButton.IsEnabled = isEnable;
            AlignUpLeftButton.IsEnabled = isEnable;
        }

        private void AlignButton_Click(HorizontalAlign horizontal, VerticalAlign vertical)
        {
            AnimationConfig animationConfig = GetCurrentFrameAnimationConfig();
            AnimationInterfaceConfig animationInterfaceConfig = (animationConfig.InterfaceConfig as AnimationInterfaceConfig)!;

            var selectedNode = TreeViewControl.SelectedNode;
            var animationNode = selectedNode.Parent!;
            List<FrameConfig> frameConfigs = animationConfig.FrameCongfigs;

            int originalWidth = FrameCoordinateEditorControl.PreviewSpriteFrames[0].OriginalSize.X;
            int originalHeight = FrameCoordinateEditorControl.PreviewSpriteFrames[0].OriginalSize.Y;

            int GetRawX() => horizontal switch
            {
                HorizontalAlign.Left => 0,
                HorizontalAlign.Center => -(originalWidth / 2),
                HorizontalAlign.Right => -originalWidth,
                _ => 0
            };

            int GetRawY() => vertical switch
            {
                VerticalAlign.Top => 0,
                VerticalAlign.Center => originalHeight / 2,
                VerticalAlign.Bottom => originalHeight,
                _ => 0
            };

            for (int i = 0; i < animationNode.Children.Count; i++)
            {
                var frameNodeContent = animationNode.Children[i].Content as TreeItem;
                if (frameNodeContent is null || !frameNodeContent.IsSelected)
                    continue;

                int x = frameConfigs[i].Offset.X;
                int y = frameConfigs[i].Offset.Y;

                if (animationInterfaceConfig.AlignBasedOn == AlignBasedOn.RawSpriteSie)
                {
                    if (animationInterfaceConfig.AlignOnXAxis)
                        x = GetRawX();

                    if (animationInterfaceConfig.AlignOnYAxis)
                        y = GetRawY();
                }
                else
                {
                    var spriteFrame = FrameCoordinateEditorControl.PreviewSpriteFrames[i];
                    var rect = spriteFrame.CroppedRect;

                    if (rect.Width <= 0 || rect.Height <= 0)
                    {
                        // An empty frame (everything trimmed) was cropped to its middle:
                        // every button centers it on its raw sprite
                        if (animationInterfaceConfig.AlignOnXAxis)
                            x = -(spriteFrame.OriginalSize.X / 2);
                        if (animationInterfaceConfig.AlignOnYAxis)
                            y = spriteFrame.OriginalSize.Y / 2;

                        frameConfigs[i].Offset = new(x, y);
                        continue;
                    }

                    if (animationInterfaceConfig.AlignOnXAxis)
                    {
                        x = horizontal switch
                        {
                            HorizontalAlign.Left => -rect.Left,
                            HorizontalAlign.Center => -(rect.Left + rect.Width / 2),
                            HorizontalAlign.Right => -rect.Right,
                            _ => x
                        };
                    }

                    if (animationInterfaceConfig.AlignOnYAxis)
                    {
                        y = vertical switch
                        {
                            VerticalAlign.Top => rect.Top,
                            VerticalAlign.Center => rect.Top + rect.Height / 2,
                            VerticalAlign.Bottom => rect.Bottom,
                            _ => y
                        };
                    }
                }

                frameConfigs[i].Offset = new(x, y);
            }

            RefreshOffsetFieldVisually();
            FrameCoordinateEditorControl.UpdateVisuals();
        }


        private void AlignDownRightButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Right, VerticalAlign.Bottom);
        }

        private void AlignDownButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Center, VerticalAlign.Bottom);
        }

        private void AlignDownLeftButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Left, VerticalAlign.Bottom);
        }

        private void AlignRightButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Right, VerticalAlign.Center);
        }

        private void AlignCenterButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Center, VerticalAlign.Center);
        }

        private void AlignLeftButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Left, VerticalAlign.Center);
        }

        private void AlignUpRightButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Right, VerticalAlign.Top);
        }

        private void AlignUpButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Center, VerticalAlign.Top);
        }

        private void AlignUpLeftButton_Click(object sender, RoutedEventArgs e)
        {
            AlignButton_Click(HorizontalAlign.Left, VerticalAlign.Top);
        }

        private void OffsetXTextBox_ValueChanged(object sender, float? number)
        {
            SpriteOffset_ValueChanged(new((int)number!, GetCurrentFrameConfig().Offset.Y));
            FrameCoordinateEditorControl.UpdateVisuals();
        }

        private void OffsetYTextBox_ValueChanged(object sender, float? number)
        {
            SpriteOffset_ValueChanged(new IntVector2(GetCurrentFrameConfig().Offset.X, (int)number!));
            FrameCoordinateEditorControl.UpdateVisuals();
        }

        private void MultiplyTextBox_ValueChanged(object sender, float? number)
        {
            GetCurrentFrameConfig().MultipyDelayBy = (int)number!;
        }

        private AnimationInterfaceConfig GetCurrentFrameAnimationInterfaceConfig()
        {
            return (GetCurrentFrameAnimationConfig().InterfaceConfig as AnimationInterfaceConfig)!;
        }

        private void BasedOnRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            GetCurrentFrameAnimationInterfaceConfig().AlignBasedOn = (AlignBasedOn)(sender as RadioButtons)!.SelectedIndex;
        }

        private void AlignOnXAxis_Click(object sender, RoutedEventArgs e)
        {
            GetCurrentFrameAnimationInterfaceConfig().AlignOnXAxis = (sender as CheckBox)!.IsChecked!.Value;
        }

        private void AlignOnYAxis_Click(object sender, RoutedEventArgs e)
        {
            GetCurrentFrameAnimationInterfaceConfig().AlignOnYAxis = (sender as CheckBox)!.IsChecked!.Value;
        }

        private void DirectionTextBox_ValueChanged(object sender, float? number)
        {
            GetCurrentFrameAnimationInterfaceConfig().Direction = (float)number!;
        }

        private void SpeedTextBox_ValueChanged(object sender, float? number)
        {
            GetCurrentFrameAnimationInterfaceConfig().Speed = (float)number!;
        }

        private void SpriteOffset_ValueChanged(IntVector2 intVector2)
        {
            foreach (FrameConfig currentConfig in _currentConfigs)
            {
                currentConfig.Offset = intVector2;
            }
        }

        private void SpriteOffset_ValueMoved(IntVector2 intVector2)
        {
            foreach (FrameConfig currentConfig in _currentConfigs)
            {
                currentConfig.Offset = new(currentConfig.Offset.X + intVector2.X, currentConfig.Offset.Y + intVector2.Y);
            }
            RefreshOffsetFieldVisually();
        }

        private void AnimationOffsetYTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig!.Offset = new Vector2((currentConfig).Offset!.Value.X, (float)number!);
            }         
        }

        private void SkipTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.Step = (int)number!;
            }
        }

        private void AnimationOffsetXTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.Offset = new Vector2((float)number!, (currentConfig).Offset!.Value.Y);
            }
        }

        private void DelayTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.Delay = (int)number!;
            }
        }

        private void LoopTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.LoopType = (sender as ComboBox)!.SelectedIndex;
            }
        }

        private void SheetHeightTextBox_ValueChanged(object sender, float? number)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Export.Height = (int?)number;
            }
        }

        private void SheetWidthTextBox_ValueChanged(object sender, float? number)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Export.Width = (int?)number;
            }
        }

        private void NoteTextBox_ValueChanged(object sender, RoutedEventArgs args)
        {
            string text = (sender as TextBox)!.Text;
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Note = text;
            }
        }

        private void ColorTextBox_TextChanged(object sender, string text)
        {

            string backgroundColor = (sender as CustomTextBox)!.Value;
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.BackgroundColor = backgroundColor;
            }
            AnimationSpriteFramePath = new string[3];
        }

        private void ThresholdTextBox_ValueChanged(object sender, float? number)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.ColorThreshold = (int)number!;
            }
            AnimationSpriteFramePath = new string[3];
        }

        private void ClickRemoveBackground(object sender, RoutedEventArgs e)
        {
            bool removeBackground = (sender as CheckBox)!.IsChecked!.Value;
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.RemoveBackground = removeBackground;
            }
            AnimationSpriteFramePath = new string[3];
        }

        private void ResizeTextBox_ValueChanged(object sender, float? number)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.ResizeToPercent = (float)number!;
            }
        }

        private void SamplingComboBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.FilterMode = (sender as ComboBox)!.SelectedIndex;
            }
        }

        private void MipmapComboBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.MipmapMode = (sender as ComboBox)!.SelectedIndex;
            }
        }

        private void ClickCropLeftCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.CropLeft = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetCheckedState();
        }

        private void ClickCropTopCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.CropTop = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetCheckedState();
        }

        private void ClickCropRightCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.CropRight = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetCheckedState();
        }

        private void ClickCropBottomCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.CropBottom = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetCheckedState();
        }

        private void ClickRecoverYCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.RecoverCroppedOffset.Y = (sender as CheckBox)!.IsChecked!.Value;
            }
        }

        private void ClickRecoverXCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.RecoverCroppedOffset.X = (sender as CheckBox)!.IsChecked!.Value;
            }
        }

        private void ClickRegenerateCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.Regenerate = (sender as CheckBox)!.IsChecked!.Value;
            }
        }


        private void AlsoKnownAsTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var subjConf = GetCurrentAnimationSubjectConfig();
            CheckAlsoKnownAsAddButtonState(subjConf);

            var animConf = subjConf.AnimationConfigs[(TreeViewControl.SelectedNode.Content as TreeItem)!.Text];
            (animConf.InterfaceConfig as AnimationInterfaceConfig)!.AlsoKnownAs = AlsoKnownAsTextBox.Text;  
        }

        void CheckAlsoKnownAsAddButtonState(SubjectConfig subjConf)
        {
     
            bool isAllowedToAdd = !string.IsNullOrWhiteSpace(AlsoKnownAsTextBox.Text);
            foreach ((string animationName, AnimationConfig animationConfig) in subjConf.AnimationConfigs!)
            {
                if (animationName == AlsoKnownAsTextBox.Text || (animationConfig.AlsoKnownAs != null && animationConfig.AlsoKnownAs.ContainsKey(AlsoKnownAsTextBox.Text)))
                    isAllowedToAdd = false;
            }
            AlsoKnownAsAddButton.IsEnabled = isAllowedToAdd;
        }

        private void ColorOverwriteTextBox_TextChanged(object sender, string text)
        {

            string backgroundColor = (sender as CustomTextBox)!.Value;
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.BackgroundColor = backgroundColor;
            }
            AnimationSpriteFramePath = new string[3];
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ThresholdOverwriteTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.ColorThreshold = (int)number!;
            }
            AnimationSpriteFramePath = new string[3];
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ClickOverwriteRemoveBackground(object sender, RoutedEventArgs e)
        {
            bool removeBackground = (sender as CheckBox)!.IsChecked!.Value;
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.RemoveBackground = removeBackground;
            }
            AnimationSpriteFramePath = new string[3];
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ResizeOverwriteTextBox_ValueChanged(object sender, float? number)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.ResizeToPercent = (float)number!;
            }
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void SamplingOverwriteComboBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.FilterMode = (sender as ComboBox)!.SelectedIndex;
            }
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void MipmapOverwriteComboBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.MipmapMode = (sender as ComboBox)!.SelectedIndex;
            }
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ClickOverwriteCropLeftCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.CropLeft = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetOverwriteCheckedState();
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ClickOverwriteCropTopCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.CropTop = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetOverwriteCheckedState();
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ClickOverwriteCropRightCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.CropRight = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetOverwriteCheckedState();
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void ClickOverwriteCropBottomCheckBox(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.CropBottom = (sender as CheckBox)!.IsChecked!.Value;
            }
            AnimationSpriteFramePath = new string[3];
            SetOverwriteCheckedState();
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        void SetEveryCrop(bool isChecked)
        {
            ProcessingCardControl.GetCropLeftCheckBox.IsChecked = ProcessingCardControl.GetCropTopCheckBox.IsChecked = ProcessingCardControl.GetCropRightCheckBox.IsChecked = ProcessingCardControl.GetCropBottomCheckBox.IsChecked = isChecked;
            foreach (SubjectConfig currentConfig in _currentConfigs)
            {
                currentConfig.Processing.CropLeft = isChecked;
                currentConfig.Processing.CropTop = isChecked;
                currentConfig.Processing.CropRight = isChecked;
                currentConfig.Processing.CropBottom = isChecked;
            }
            AnimationSpriteFramePath = new string[3];
        }

        void SetEveryOverwriteCrop(bool isChecked)
        {
            ProcessingOverwriteCardControl.GetCropLeftCheckBox.IsChecked = ProcessingOverwriteCardControl.GetCropTopCheckBox.IsChecked = ProcessingOverwriteCardControl.GetCropRightCheckBox.IsChecked = ProcessingOverwriteCardControl.GetCropBottomCheckBox.IsChecked = isChecked;
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite ??= (ProcessingConfig)GetCurrentAnimationSubjectConfig().Processing.Clone();
                currentConfig.ProcessingOverwrite.CropLeft = isChecked;
                currentConfig.ProcessingOverwrite.CropTop = isChecked;
                currentConfig.ProcessingOverwrite.CropRight = isChecked;
                currentConfig.ProcessingOverwrite.CropBottom = isChecked;
            }
            AnimationSpriteFramePath = new string[3];
            RemoveOverwriteButton.Visibility = Visibility.Visible;
        }

        private void CropSpritesCheckBox_Click(object sender, RoutedEventArgs e)
        {
            var checkBox = (sender as CheckBox)!;
            if (checkBox.IsChecked == null)
            {
                if (ProcessingCardControl.GetCropLeftCheckBox.IsChecked == true &&
                    ProcessingCardControl.GetCropTopCheckBox.IsChecked == true &&
                    ProcessingCardControl.GetCropRightCheckBox.IsChecked == true &&
                    ProcessingCardControl.GetCropBottomCheckBox.IsChecked == true)
                {
                    ProcessingCardControl.GetCropSpritesCheckBox.IsChecked = false;
                    SetEveryCrop(false);
                }
            }
            else
            {
                if (checkBox.IsChecked == true)
                {
                    SetEveryCrop(true);
                }
                else
                {
                    SetEveryCrop(false);
                }
            }
        }

        private void CropSpritesOverwriteCheckBox_Click(object sender, RoutedEventArgs e)
        {
            var checkBox = (sender as CheckBox)!;
            if (checkBox.IsChecked == null)
            {
                if (ProcessingOverwriteCardControl.GetCropLeftCheckBox.IsChecked == true &&
                    ProcessingOverwriteCardControl.GetCropTopCheckBox.IsChecked == true &&
                    ProcessingOverwriteCardControl.GetCropRightCheckBox.IsChecked == true &&
                    ProcessingOverwriteCardControl.GetCropBottomCheckBox.IsChecked == true)
                {
                    ProcessingOverwriteCardControl.GetCropSpritesCheckBox.IsChecked = false;
                    SetEveryOverwriteCrop(false);
                }
            }
            else
            {
                if (checkBox.IsChecked == true)
                {
                    SetEveryOverwriteCrop(true);
                }
                else
                {
                    SetEveryOverwriteCrop(false);
                }
            }
        }

        private void SetCheckedState()
        {     
            if (ProcessingCardControl.GetCropLeftCheckBox.IsChecked == true &&
                ProcessingCardControl.GetCropTopCheckBox.IsChecked == true &&
                ProcessingCardControl.GetCropRightCheckBox.IsChecked == true &&
                ProcessingCardControl.GetCropBottomCheckBox.IsChecked == true)
            {
                ProcessingCardControl.GetCropSpritesCheckBox.IsChecked = true;
            }
            else if (ProcessingCardControl.GetCropLeftCheckBox.IsChecked == false &&
                ProcessingCardControl.GetCropTopCheckBox.IsChecked == false &&
                ProcessingCardControl.GetCropRightCheckBox.IsChecked == false &&
                ProcessingCardControl.GetCropBottomCheckBox.IsChecked == false)
            {
                ProcessingCardControl.GetCropSpritesCheckBox.IsChecked = false;
            }
            else
            {
                ProcessingCardControl.GetCropSpritesCheckBox.IsChecked = null;
            }         
        }

        private void SetOverwriteCheckedState()
        {
            if (ProcessingOverwriteCardControl.GetCropLeftCheckBox.IsChecked == true &&
                ProcessingOverwriteCardControl.GetCropTopCheckBox.IsChecked == true &&
                ProcessingOverwriteCardControl.GetCropRightCheckBox.IsChecked == true &&
                ProcessingOverwriteCardControl.GetCropBottomCheckBox.IsChecked == true)
            {
                ProcessingOverwriteCardControl.GetCropSpritesCheckBox.IsChecked = true;
            }
            else if (ProcessingOverwriteCardControl.GetCropLeftCheckBox.IsChecked == false &&
                ProcessingOverwriteCardControl.GetCropTopCheckBox.IsChecked == false &&
                ProcessingOverwriteCardControl.GetCropRightCheckBox.IsChecked == false &&
                ProcessingOverwriteCardControl.GetCropBottomCheckBox.IsChecked == false)
            {
                ProcessingOverwriteCardControl.GetCropSpritesCheckBox.IsChecked = false;
            }
            else
            {
                ProcessingOverwriteCardControl.GetCropSpritesCheckBox.IsChecked = null;
            }
        }

        private void RemoveOverwriteButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (AnimationConfig currentConfig in _currentConfigs)
            {
                currentConfig.ProcessingOverwrite = null;
            }
            AnimationSpriteFramePath = new string[3];

            RemoveOverwriteButton.Visibility = Visibility.Collapsed;
        
            UpdateOverwriteUI(GetCurrentAnimationSubjectConfig().Processing);
    
        }

        private void MirrorButton_Click(object sender, RoutedEventArgs e)
        {
            MirrorFrames(-1, 1);
        }

        private void MirrorFrames(int hor, int ver)
        {
            var node = TreeViewControl.SelectedNode;
            var subjectName = (node.Parent.Content as TreeItem)!.Text;
            var animationName = (node.Content as TreeItem)!.Text;
            string animationPath = Path.Combine(WorkingPath, subjectName, animationName);
            var animationConfig = ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName];
            SetInfoBar(InfoBarSeverity.Informational, "Mirroring", $"{animationName} frames are being mirrored");
            try
            {
                for (int i = 0; i < animationConfig.FrameCongfigs.Count; i++)
                {
                    var frameConfig = animationConfig.FrameCongfigs[i];
                    string framePath = Path.Combine(animationPath, frameConfig.Name + ".png");
                    if (!File.Exists(framePath))
                        continue;

                    byte[] fileBytes = File.ReadAllBytes(framePath);

                    using var src = SKBitmap.Decode(fileBytes);
                    if (src == null)
                        continue;

                    var flipped = new SKBitmap(src.Info.Width, src.Info.Height, src.ColorType, src.AlphaType);
                    using (var canvas = new SKCanvas(flipped))
                    {
                        canvas.Scale(hor, ver);
                        canvas.Translate(hor==-1?-src.Width:0, ver==-1?-src.Height:0);
                        canvas.DrawBitmap(src, 0, 0);
                        canvas.Flush();
                    }
   
                    using (var data = flipped.Encode(SKEncodedImageFormat.Png, 100))
                    using (var outStream = File.Open(framePath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        data.SaveTo(outStream);
                    }
           
                    flipped.Dispose();                  
                }
                SetInfoBar(InfoBarSeverity.Success, "Mirrored", $"Mirrored every frame in {animationName}");        
            }
            catch (Exception ex)
            {
                SetInfoBar(InfoBarSeverity.Error, "Mirror failed", ex.Message);
            }
            AnimationSpriteFramePath = new string[3];
        }


        private void MirrorButtonVertical_Click(object sender, RoutedEventArgs e)
        {
            MirrorFrames(1, -1);
        }
        private void ClickIsHdCheckBox(object sender, RoutedEventArgs e)
        {
            ProgramConfig.AssetConfig!.IsHd = (sender as CheckBox)!.IsChecked!.Value;
        }

       
        private void TreeViewControl_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
        {
            TreeViewNode node = args.Node;
            ItemDepth depth = (node.Content as TreeItem)!.Depth;

            switch (depth)
            {
                case ItemDepth.Subject:
                    ProgramConfig.AssetConfig!.SubjectConfigs![(node.Content as TreeItem)!.Text].InterfaceConfig.IsExpanded = true;
                    break;
                case ItemDepth.Animation:
                    ProgramConfig.AssetConfig!.SubjectConfigs![(node.Parent.Content as TreeItem)!.Text].AnimationConfigs![(node.Content as TreeItem)!.Text].InterfaceConfig.IsExpanded = true;
                    break;
                default:
                    break;
            }
        }

        private void TreeViewControl_Collapsed(TreeView sender, TreeViewCollapsedEventArgs args)
        {
            TreeViewNode node = args.Node;
            ItemDepth depth = (node.Content as TreeItem)!.Depth;

            switch (depth)
            {
                case ItemDepth.Subject:
                    ProgramConfig.AssetConfig!.SubjectConfigs![(node.Content as TreeItem)!.Text].InterfaceConfig.IsExpanded = false;
                    break;
                case ItemDepth.Animation:
                    ProgramConfig.AssetConfig!.SubjectConfigs![(node.Parent.Content as TreeItem)!.Text].AnimationConfigs![(node.Content as TreeItem)!.Text].InterfaceConfig.IsExpanded = false;
                    break;
                default:
                    break;
            }
        }

        private async void ClickSettings(object sender, RoutedEventArgs e)
        {   
            OpenSettingsAsync();
            IsPanelChangeInProgress = true;
            await Task.Delay(_fadeOutMs + _fadeInMs);
            IsPanelChangeInProgress = false;
        }

        async void OpenSettingsAsync()
        {
            SettingsToggleButton.IsChecked = true;
            ClearAllTreeItemSelections();
            TreeViewControl.SelectedNode = null;
            ProgramConfig.SelectedNodePath = [];
            ProgramConfig.SelectedNodes = null;

            if (HelpPanel.Visibility == Visibility.Visible)
            {
                return;
            }


            FadeOutAllPanels(false, true);

            UpdateBreadcrumb("Settings & Help");
            AnimateGeneratePanel(show: false);
            TryCloseInfoBar();
       
            await Task.Delay(_fadeOutMs);

            if (TreeViewControl.SelectedNode != null)
            {
       
                return;
            }
            FadeInPanel(HelpPanel);
        }

        public void OpenSettingsAndHideGeneratePanelImmediately()
        {
            if (!_isActivated)
            {
                SaveBarBorder.Opacity = 0;

                BottomBarStackPanel.LayoutUpdated -= BottomBarStackPanel_LayoutUpdated;
                BottomBarStackPanel.LayoutUpdated += BottomBarStackPanel_LayoutUpdated;
            }

            OpenSettingsAsync();
        }

        private void BottomBarStackPanel_LayoutUpdated(object? sender, object e)
        {
            BottomBarStackPanel.LayoutUpdated -= BottomBarStackPanel_LayoutUpdated;

            var bottomPanelVisual = ElementCompositionPreview.GetElementVisual(BottomBarStackPanel);
            bottomPanelVisual.Offset = new Vector3(0, (float)SaveBarBorder.ActualHeight, 0);
        }

        private void SetInfoBar(string debug)
        {
            SetInfoBar(InfoBarSeverity.Informational, debug, "");
        }

        private void SetInfoBar(InfoBarSeverity severity, string title, string message, bool isClosable = true)
        {
            PrimaryInfoBar.Title = title;
            PrimaryInfoBar.Message = message;
            PrimaryInfoBar.Severity = severity;
            PrimaryInfoBar.IsClosable = isClosable;

            SaveBarBorder.CornerRadius = new CornerRadius(0, 0, 8, 8);
            PrimaryInfoBar.IsOpen = true;

            switch (severity)
            {
                case InfoBarSeverity.Success:
                    SystemSounds.Asterisk.Play();
                    break;
                case InfoBarSeverity.Error:
                    SystemSounds.Hand.Play();
                    break;
                default:
                    break;
            }
        }

        private void ClickPrimaryInfoBar(InfoBar sender, object args)
        {
            SaveBarBorder.CornerRadius = new CornerRadius(8, 8, 8, 8);
        }

        private void ClickGenerateHieararchy(object sender, RoutedEventArgs e)
        {
            var subject1Path = Path.Combine(WorkingPath, "Subject1");
            var subject2Path = Path.Combine(WorkingPath, "Subject2");
            Directory.CreateDirectory(Path.Combine(subject1Path, "Anim1"));
            Directory.CreateDirectory(Path.Combine(subject1Path, "Anim2"));
            Directory.CreateDirectory(Path.Combine(subject1Path, "Anim3"));

            Directory.CreateDirectory(Path.Combine(subject2Path, "Anim1"));
            Directory.CreateDirectory(Path.Combine(subject2Path, "Anim2"));

            SetInfoBar(InfoBarSeverity.Success, "Example generated", "Rename your folders, create new ones, or remove them accordingly, then put your frames inside the animation folders");
       
            ReloadTreeViewAndConfigs();
        }



 

        private async void GenerateButton_Click(object sender, RoutedEventArgs e)
        {
            List<string> fullSelectionPath = [];
            fullSelectionPath.AddRange(ProgramConfig.SelectedNodePath!);
            fullSelectionPath.Add(ProgramConfig.SelectedNodes!.Last());
            string subjectName = fullSelectionPath[0];

            SetInfoBar(InfoBarSeverity.Informational, "Generating", $"{subjectName} is being generated", false);
            IsGenerating = true;
            
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await Task.Run(async () => await Processer.StartProcessAsync(subjectName));
                stopwatch.Stop();
                if (string.IsNullOrWhiteSpace(ProgramConfig.AssetConfig!.InterfaceConfig.GeneratePath))
                {
                    SetInfoBar(InfoBarSeverity.Success, "Successfully generated", $"You can find the spritesheet in _generated ({stopwatch.ElapsedMilliseconds}ms)");
                }
                else
                {
                    SetInfoBar(InfoBarSeverity.Success, "Successfully generated", $"You can find the spritesheet in {ProgramConfig.AssetConfig!.InterfaceConfig.GeneratePath} ({stopwatch.ElapsedMilliseconds}ms)");
                }  
            }
            catch (Exception er)
            {
                stopwatch.Stop();
                SetInfoBar(InfoBarSeverity.Error, "Generation failed", er.Message);
            }

            IsGenerating = false;
        }

        private async void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var folderPicker = new FolderPicker();
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);

            _isWindowActive = false;
            _isSystemDialogOpen = true;
            Windows.Storage.StorageFolder? folder;
            try
            {
                folder = await folderPicker.PickSingleFolderAsync();
            }
            finally
            {
                _isSystemDialogOpen = false;
                _isWindowActive = true;
            }
            ScheduleActivationSync(); // the program might have lost the focus in the meantime
            if (folder != null)
            {
                WorkingPathTextBox.Text = folder.Path;
            }
        }

        private async void BrowseGenerateFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var folderPicker = new FolderPicker();
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);
            _isWindowActive = false;
            _isSystemDialogOpen = true;
            Windows.Storage.StorageFolder? folder;
            try
            {
                folder = await folderPicker.PickSingleFolderAsync();
            }
            finally
            {
                _isSystemDialogOpen = false;
                _isWindowActive = true;
            }
            ScheduleActivationSync(); // the program might have lost the focus in the meantime
            if (folder != null)
            {
                GeneratePathTextBox.Text = folder.Path;
            }
        }
#if !PORTABLE
        private async void UninstallButton_Click(object sender, RoutedEventArgs e)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:appsfeatures"));
        }
#endif


        private async void TreeViewControl_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (!e.GetCurrentPoint(TreeViewControl).Properties.IsRightButtonPressed)
                return;

            var originalSource = e.OriginalSource as DependencyObject;
            while (originalSource != null && originalSource is not TreeViewItem)
                originalSource = VisualTreeHelper.GetParent(originalSource);

            if (originalSource is not TreeViewItem item)
                return;
                
            var node = TreeViewControl.NodeFromContainer(item);

            if (node == null)
                return;
            
            string? configPath = null;
            ItemDepth depth = (node.Content as TreeItem)!.Depth;
            switch (depth)
            {
                case ItemDepth.Subject:
                    configPath = Path.Combine(WorkingPath, ((node.Content as TreeItem)!).Text);
                    break;
                case ItemDepth.Animation:
                    configPath = Path.Combine(WorkingPath, ((node.Parent.Content as TreeItem)!).Text, ((node.Content as TreeItem)!).Text);
                    break;
                case ItemDepth.Frame:
                    var subjectName = (node.Parent.Parent.Content as TreeItem)!.Text;
                    var animationName = (node.Parent.Content as TreeItem)!.Text;
                    var frameIndex = int.Parse((node.Content as TreeItem)!.Text);
                    configPath = Path.Combine(WorkingPath, subjectName, animationName, ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName].FrameCongfigs[frameIndex].Name + ".png");
                    break;
            }

            if (configPath == null)
                return;
            
            if (Directory.Exists(configPath))
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri("file:///" + configPath.Replace('\\', '/')));
            }     
            else if(File.Exists(configPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{configPath}\"",
                    UseShellExecute = true
                });
            }        
        }

        private void BottomBarStackPanel_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if ((HelpPanel.Children[0] as ScrollViewer) == null) return;
            var HelpStackPanel = ((HelpPanel.Children[0] as ScrollViewer)!.Content as StackPanel)!;
            HelpStackPanel.Padding = new Thickness(
                HelpStackPanel.Padding.Left,
                HelpStackPanel.Padding.Top,
                HelpStackPanel.Padding.Right,
                PrimaryInfoBar.ActualHeight + 12);

            var SubjectStackPanel = ((SubjectPanel.Children[0] as ScrollViewer)!.Content as StackPanel)!;
            SubjectStackPanel.Padding = new Thickness(
                SubjectStackPanel.Padding.Left,
                SubjectStackPanel.Padding.Top,
                SubjectStackPanel.Padding.Right,
                BottomBarStackPanel.ActualHeight + 12 * 2);

            var AnimationStackPanel = ((AnimationsPanel.Children[0] as ScrollViewer)!.Content as StackPanel)!;
            AnimationStackPanel.Padding = new Thickness(
                AnimationStackPanel.Padding.Left,
                AnimationStackPanel.Padding.Top,
                AnimationStackPanel.Padding.Right,
                BottomBarStackPanel.ActualHeight + 12 * 2);

            CanvasBorder.Margin = new Thickness(
                CanvasBorder.Margin.Left,
                CanvasBorder.Margin.Top,
                CanvasBorder.Margin.Right,
                BottomBarStackPanel.ActualHeight + 12 * 2);

            FrameConfigPanel.Padding = new Thickness(
                FrameConfigPanel.Padding.Left,
                FrameConfigPanel.Padding.Top,
                FrameConfigPanel.Padding.Right,
                BottomBarStackPanel.ActualHeight + 12 * 2);
            }

        private async void ProgramDirectoryButton_Click(object sender, RoutedEventArgs e)
        {

#if PORTABLE
           var exeDir = AppContext.BaseDirectory;
#else
           var exeDir = GetExePath();     
#endif

            await Windows.System.Launcher.LaunchUriAsync(new Uri("file:///" + exeDir.Replace('\\', '/')));
        }

        private void ClearKeyboardState()
        {
            _isCtrlHeld = false;
            FrameCoordinateEditorControl.ClearNudgeKeyState();
        }

        private void SyncKeyboardState()
        {
            _isCtrlHeld = IsVirtualKeyDown(Windows.System.VirtualKey.Control) ||
                          IsVirtualKeyDown(Windows.System.VirtualKey.LeftControl) ||
                          IsVirtualKeyDown(Windows.System.VirtualKey.RightControl);

            bool isFrameEditorOpen =
                FramePanel.Visibility == Visibility.Visible &&
                TreeViewControl.SelectedNode != null &&
                (TreeViewControl.SelectedNode.Content as TreeItem)!.Depth == ItemDepth.Frame &&
                FrameCoordinateEditorControl.PreviewSpriteFrames.Count > 0;

            if (isFrameEditorOpen)
            {
                FrameCoordinateEditorControl.SyncNudgeKeyState(IsVirtualKeyDown);
            }
            else
            {
                FrameCoordinateEditorControl.ClearNudgeKeyState();
            }
        }

        private static bool IsVirtualKeyDown(Windows.System.VirtualKey key)
            => (GetAsyncKeyState((int)key) & 0x8000) != 0;

        private void MainRootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.R && FramePanel.Visibility == Visibility.Visible)
            {
                FrameCoordinateEditorControl.ToggleShowPreviousFrame();
                e.Handled = true;
                return;
            }

            if (HandleTreeViewHotkeys(e))
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.Control ||
                e.Key == Windows.System.VirtualKey.LeftControl ||
                e.Key == Windows.System.VirtualKey.RightControl)
            {
                _isCtrlHeld = true;
                return;
            }

            bool isFrameEditorOpen =
                FramePanel.Visibility == Visibility.Visible &&
                TreeViewControl.SelectedNode != null &&
                (TreeViewControl.SelectedNode.Content as TreeItem)!.Depth == ItemDepth.Frame &&
                FrameCoordinateEditorControl.PreviewSpriteFrames.Count > 0;

            if (isFrameEditorOpen && FrameCoordinateEditorControl.HandleNudgeKeyDown(e.Key))
            {
                e.Handled = true;
            }
        }

        private void MainRootGrid_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Control ||
                e.Key == Windows.System.VirtualKey.LeftControl ||
                e.Key == Windows.System.VirtualKey.RightControl)
            {
                _isCtrlHeld = false;
            }

            FrameCoordinateEditorControl.HandleNudgeKeyUp(e.Key);
        }

        private bool HandleTreeViewHotkeys(KeyRoutedEventArgs e)
        {
            TreeViewNode? selectedNode = TreeViewControl.SelectedNode;
            if (selectedNode == null)
            {
                return false;
            }

            bool ctrlHeld = e.KeyStatus.IsMenuKeyDown || IsCtrlHeld ||
                            e.Key == Windows.System.VirtualKey.Control ||
                            e.Key == Windows.System.VirtualKey.LeftControl ||
                            e.Key == Windows.System.VirtualKey.RightControl;

            if (ctrlHeld && e.Key == Windows.System.VirtualKey.A)
            {
                IList<TreeViewNode> siblings = selectedNode.Parent?.Children ?? TreeViewControl.RootNodes;
                ProgramConfig.SelectedNodes = [];
     
                ItemDepth depth = (selectedNode.Content as TreeItem)!.Depth;
                switch (depth)
                {
                    case ItemDepth.Subject:
                        _currentConfigs = [.. ProgramConfig.AssetConfig!.SubjectConfigs!.Values];
                        break;
                    case ItemDepth.Animation:
                        var subjectName = (selectedNode.Parent!.Content as TreeItem)!.Text;
                        _currentConfigs = [.. ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs!.Values];
                        break;
                    case ItemDepth.Frame:
                        subjectName = (selectedNode.Parent!.Parent.Content as TreeItem)!.Text;
                        string animationName = (selectedNode.Parent.Content as TreeItem)!.Text;
                        _currentConfigs = [.. ProgramConfig.AssetConfig!.SubjectConfigs![subjectName].AnimationConfigs![animationName].FrameCongfigs!];
                        break;                  
                    default:
                        _currentConfigs = [];
                        break;
                }

                foreach (TreeViewNode sibling in siblings)
                {
                    var node = (sibling.Content as TreeItem)!;
                    ProgramConfig.SelectedNodes.Add(node.Text);
                    node.IsSelected = true;
                    _selectedTreeItems.Add(node);
                }
    
                ChangeConfigPanelAsync(siblings.First(), false);
                TreeViewControl.SelectedNode = siblings.First();
                
                return true;
            }

            if (e.Key != Windows.System.VirtualKey.Q && e.Key != Windows.System.VirtualKey.E || FocusManager.GetFocusedElement(this.Content.XamlRoot) is TextBox)
            {
                return false;
            }

            IList<TreeViewNode> siblingList = selectedNode.Parent?.Children ?? TreeViewControl.RootNodes;
            int currentIndex = -1;
            for (int i = 0; i < siblingList.Count; i++)
            {
                if (siblingList[i] == selectedNode)
                {
                    currentIndex = i;
                    break;
                }
            }

            int newIndex = e.Key == Windows.System.VirtualKey.Q ? currentIndex - 1 : currentIndex + 1;
            if (newIndex < 0)
            {
                newIndex = siblingList.Count - 1;
            }
            else if (newIndex >= siblingList.Count)
            {
                newIndex = 0;
            }

            TreeViewControl.SelectedNode = siblingList[newIndex];
            ChangeConfigPanelAsync(siblingList[newIndex], false);
     
            return true;
        }

        private void ClearAllTreeItemSelections()
        {
        
            foreach (TreeItem item in _selectedTreeItems)
            {
                item.IsSelected = false;
            }
            _selectedTreeItems = [];
        }


        async void CheckForUpdate()
        {
            // The update check must never break the program
            try
            {
                var now = DateTime.UtcNow;

                if (!ProgramConfig.LastUpdateCheck.HasValue || ProgramConfig.LastUpdateCheck.Value.Date != now.Date)
                {
                    string? latest = await UpdateChecker.GetLatestVersionAsync();
                    if (latest != null)
                    {
                        // Only a successful check counts, otherwise it's tried again on the next start.
                        // ProgramConfig is read again after the await: it gets reloaded on activation, so it's saved right away.
                        ProgramConfig.LatestVersion = latest;
                        ProgramConfig.LastUpdateCheck = now;
                        SaveProgramConfig();
                    }
                }

                if (ProgramConfig.LatestVersion != null && IsNewer(ProgramConfig.LatestVersion, appVersion))
                {
                    UpdateBadge.Visibility = Visibility.Visible;
                    UpdateInfoBar.IsOpen = true;
                }
            }
            catch (Exception)
            {
            }
        }


        private string GetCurrentVersion()
        {
            var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();

    
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

            if (string.IsNullOrEmpty(info))
            {
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(asm.Location);
                    info = !string.IsNullOrEmpty(fvi.ProductVersion) ? fvi.ProductVersion : fvi.FileVersion;
                }
                catch
                {
                   
                }
            }

            if (string.IsNullOrEmpty(info))
            {
                info = asm.GetName().Version?.ToString() ?? "unknown";
            }

         
            var plusIndex = info.IndexOf('+');
            if (plusIndex >= 0) info = info.Substring(0, plusIndex);

            return info;
        }

        public static bool IsNewer(string latest, string current)
        {
            // A version that can't be read (for example "unknown") is never newer
            return TryParseVersion(latest, out Version? latestVersion)
                && TryParseVersion(current, out Version? currentVersion)
                && latestVersion > currentVersion;
        }

        // Accepts tags like "v2.1.0", "2.1.0-beta" or "2.1.0+build" (read as 2.1.0)
        static bool TryParseVersion(string text, [NotNullWhen(true)] out Version? version)
        {
            string trimmed = text.Trim().TrimStart('v', 'V');
            int suffixIndex = trimmed.IndexOfAny(new[] { '-', '+', ' ' });
            if (suffixIndex >= 0)
            {
                trimmed = trimmed.Substring(0, suffixIndex);
            }
            return Version.TryParse(trimmed, out version);
        }

        void CheckIfAlsoKnownAsHeaderNeeded()
        {
            if(AlsoKnownAsEntries != null && AlsoKnownAsEntries.Count > 0)
            {
                ListViewHeaderGrid.Visibility = Visibility.Visible;
            }
            else
            {
                ListViewHeaderGrid.Visibility = Visibility.Collapsed;
            }
        }

        private void PopulateAlsoKnownAsList()
        {
            var animConf = GetCurrentAnimationConfig();
            AlsoKnownAsEntries.Clear();
            var defaultRange = (animConf.InterfaceConfig as AnimationInterfaceConfig)?.Range ?? new RangeConfig();
            if(animConf.AlsoKnownAs != null)
            {
                foreach (var kv in animConf.AlsoKnownAs.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    var range = kv.Value ?? new RangeConfig(defaultRange.From, defaultRange.To);
                    AlsoKnownAsEntries.Add(new AlsoKnownAsEntry(kv.Key, range));
                }
            }
            CheckIfAlsoKnownAsHeaderNeeded();
        }

        private void AlsoKnownAsAddButton_Click(object sender, RoutedEventArgs e)
        {
            string newItem = AlsoKnownAsTextBox.Text.Trim();
            if (string.IsNullOrEmpty(newItem)) return;

            var animConf = GetCurrentAnimationConfig();
            animConf.AlsoKnownAs ??= [];

            RangeConfig range = new();
            animConf.AlsoKnownAs[newItem] = range;

            int insertIndex = 0;
            for (int i = 0; i < AlsoKnownAsEntries.Count; i++)
            {
                if (string.Compare(newItem, AlsoKnownAsEntries[i].Name, StringComparison.Ordinal) < 0)
                {
                    insertIndex = i;
                    break;
                }
                insertIndex = i + 1;
            }

            AlsoKnownAsEntries.Insert(insertIndex, new AlsoKnownAsEntry(newItem, range));
            AlsoKnownAsTextBox.Text = "";

            ListViewHeaderGrid.Visibility = Visibility.Visible;
        }

        private void AlsoKnownAsRemoveButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button?.DataContext is AlsoKnownAsEntry entry)
            {
                var animConf = GetCurrentAnimationConfig();
                animConf.AlsoKnownAs?.Remove(entry.Name);
                AlsoKnownAsEntries.Remove(entry);
            }

            CheckIfAlsoKnownAsHeaderNeeded();
        }

        private void CustomTextBox_Loaded(object sender, RoutedEventArgs e)
        {
            var textBox = (sender as CustomTextBox)!;
        
            textBox.CheckRule = (s =>
            {
                string newValue = s.Trim();

                if (string.IsNullOrEmpty(newValue))
                    return false;

                var subjConf = GetCurrentAnimationSubjectConfig();
                foreach ((string animationName, AnimationConfig animationConfig) in subjConf.AnimationConfigs!)
                {
                    if (animationName == newValue || (animationConfig.AlsoKnownAs != null && animationConfig.AlsoKnownAs.ContainsKey(newValue)))
                        return false;
                }


                return true;
            });
        }



        bool startedEditingListViewOnce = false;
        private void AlsoKnownAsEditTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            startedEditingListViewOnce = true;
        }

        private void AlsoKnownAsEditTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!startedEditingListViewOnce) return;
            var editBox = (sender as CustomTextBox)!;

            var entry = editBox.DataContext as AlsoKnownAsEntry;
            if (entry == null) return;

      
            string newValue = editBox.Value;


            var oldRange = entry.Range;
    

            int index = AlsoKnownAsEntries.IndexOf(entry);
            if (index >= 0)
            {
                AlsoKnownAsEntries.RemoveAt(index);

                int insertIndex = 0;
                for (int i = 0; i < AlsoKnownAsEntries.Count; i++)
                {
                    if (string.Compare(newValue, AlsoKnownAsEntries[i].Name, StringComparison.Ordinal) < 0)
                    {
                        insertIndex = i;
                        break;
                    }
                    insertIndex = i + 1;
                }

                var newEntry = new AlsoKnownAsEntry(newValue, oldRange);
                AlsoKnownAsEntries.Insert(insertIndex, newEntry);
            }
        }

        private void CustomTextBox_ValueChanged(object sender, string text)
        {
            if (sender is not CustomTextBox editBox || editBox.DataContext is not AlsoKnownAsEntry entry) return;
            var animConf = GetCurrentAnimationConfig();
            var oldRange = animConf.AlsoKnownAs[entry.Name];
            animConf.AlsoKnownAs.Remove(entry.Name);
            animConf.AlsoKnownAs.Add(text, oldRange);
            entry.Name = text;
        }

        private void AlsoKnownAsEditTextBox_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is not CustomTextBox textBox || args.NewValue is not AlsoKnownAsEntry entry) return;
            textBox.Value = entry.Name;
        }

        private void AlsoFromCustomNumberBox_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is not CustomNumberBox textBox || args.NewValue is not AlsoKnownAsEntry entry) return;
            textBox.Value = entry.Range.From;
 
        }

        private void AlsoFromCustomNumberBox_ValueChanged(object sender, float? value)
        {
            if (sender is not CustomNumberBox editBox || editBox.DataContext is not AlsoKnownAsEntry entry || value == null) return;
            var animConf = GetCurrentAnimationConfig();
            entry.Range.From = (int)value!;
            animConf.AlsoKnownAs[entry.Name].From = entry.Range.From;
            
        }

        private void AlsoToCustomNumberBox_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is not CustomNumberBox textBox || args.NewValue is not AlsoKnownAsEntry entry) return;
            textBox.Value = entry.Range.To;
        }

        private void AlsoToCustomNumberBox_ValueChanged(object sender, float? value)
        {
            if (sender is not CustomNumberBox editBox || editBox.DataContext is not AlsoKnownAsEntry entry || value == null) return;
            var animConf = GetCurrentAnimationConfig();
            entry.Range.To = (int)value!;
            animConf.AlsoKnownAs[entry.Name].To = entry.Range.To;
        }

        private async void ProgramSaveDirectoryButton_Click(object sender, RoutedEventArgs e)
        {           
            await Windows.System.Launcher.LaunchUriAsync(new Uri("file:///" + GetUserConfigDirectory().Replace('\\', '/')));
        }

        private void SetAsDefaultProcesingButton_Click(object sender, RoutedEventArgs e)
        {
            ProgramConfig.AssetConfig!.ProcessingDefault = (ProcessingConfig)GetCurrentSubjectConfig().Processing.Clone();
        }
  

    }
}
