using FramesToMMSpriteResources.DataConfig;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace FramesToMMSpriteResources
{
    // Watches the working directory and reloads only the parts of the hierarchy that changed on disk.
    //
    // While the window is active, changes are applied live (a short time after the file system got quiet).
    // While it's inactive they are collected, and applied when the window gets activated again (instead of reloading everything).
    // If something can't be handled step by step (wrong hierarchy, the watcher lost events, unexpected error), it falls back to a full reload.
    public sealed partial class MainWindow
    {
        // Changes are applied once the file system has been quiet for this long...
        private static readonly TimeSpan FS_QUIET_PERIOD = TimeSpan.FromMilliseconds(400);
        // ...but at the latest this long after the first change, even if events keep coming (for example during a long copy)
        private static readonly TimeSpan FS_MAX_DELAY = TimeSpan.FromSeconds(2);
        // How many times a config file that can't be read yet (probably still being written) is retried
        private const int FS_MAX_RETRIES = 10;

        private readonly record struct FsChange(WatcherChangeTypes Type, string FullPath, string? OldFullPath, bool IsOverflow = false, int Attempt = 0);

        private enum JsonFileState { Own, External, Unreadable }

        private enum HierarchyState { Missing, Empty, Wrong, Correct }

        // What the working directory looked like at the last full load
        private HierarchyState _shownHierarchyState = HierarchyState.Missing;

        // What has to be reloaded, collected from a batch of file system events
        private sealed class FsUpdatePlan
        {
            public bool RootStructure;          // subject folders added / removed / renamed
            public bool HierarchyCheck;         // a folder changed somewhere, the hierarchy might have become wrong (or right)
            public bool AssetConfigReload;      // the working directory's own config was edited outside of the program
            public readonly HashSet<string> SubjectStructure = [];                                  // animation folders added / removed / renamed
            public readonly HashSet<string> SubjectConfigReloads = [];
            public readonly HashSet<(string Subject, string Animation)> AnimationFrames = [];       // png files added / removed / changed
            public readonly HashSet<(string Subject, string Animation)> AnimationConfigReloads = [];
            public readonly List<(string[] OldSegments, string[] NewSegments)> Renames = [];
            public readonly List<FsChange> Retries = [];
        }

        private FileSystemWatcher? _fsWatcher;
        private string? _fsWatchedPath;
        private ConcurrentQueue<FsChange> _fsChanges = new();
        private DispatcherQueueTimer? _fsTimer;
        private DateTime? _fsFirstPendingUtc;
        private int _fsSignalPending;

        // The content of every config file as the program last wrote or read it,
        // so the program's own saves can be told apart from edits made outside of it
        private readonly Dictionary<string, byte[]> _knownJsonContents = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _knownJsonLock = new();

        #region Watcher

        void EnsureFileSystemWatcher()
        {
            if (_fsWatcher != null && string.Equals(_fsWatchedPath, WorkingPath, StringComparison.OrdinalIgnoreCase))
                return;

            StopFileSystemWatcher();

            var queue = new ConcurrentQueue<FsChange>();
            DispatcherQueue dispatcherQueue = DispatcherQueue;

            // Runs on a background thread
            void Enqueue(FsChange change)
            {
                queue.Enqueue(change);
                // Wake up the UI thread only once, no matter how many events arrive in the meantime
                if (Interlocked.Exchange(ref _fsSignalPending, 1) == 0)
                {
                    dispatcherQueue.TryEnqueue(() =>
                    {
                        Interlocked.Exchange(ref _fsSignalPending, 0);
                        OnFsChangeQueued();
                    });
                }
            }

            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(WorkingPath)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024
                };
                watcher.Created += (_, e) => Enqueue(new FsChange(WatcherChangeTypes.Created, e.FullPath, null));
                watcher.Deleted += (_, e) => Enqueue(new FsChange(WatcherChangeTypes.Deleted, e.FullPath, null));
                watcher.Changed += (_, e) => Enqueue(new FsChange(WatcherChangeTypes.Changed, e.FullPath, null));
                watcher.Renamed += (_, e) => Enqueue(new FsChange(WatcherChangeTypes.Renamed, e.FullPath, e.OldFullPath));
                // Too many events at once (buffer overflow) or the watched folder became unavailable: a full reload is needed
                watcher.Error += (_, _) => Enqueue(new FsChange(default, "", null, IsOverflow: true));
                watcher.EnableRaisingEvents = true;
            }
            catch
            {
                // Without a watcher, the program reloads everything on activation like before
                watcher?.Dispose();
                return;
            }

            _fsWatcher = watcher;
            _fsWatchedPath = WorkingPath;
            _fsChanges = queue;
        }

        void StopFileSystemWatcher()
        {
            if (_fsWatcher != null)
            {
                try
                {
                    _fsWatcher.EnableRaisingEvents = false;
                    _fsWatcher.Dispose();
                }
                catch
                {
                }
            }
            _fsWatcher = null;
            _fsWatchedPath = null;
            _fsChanges = new ConcurrentQueue<FsChange>();
            _fsFirstPendingUtc = null;
            _fsTimer?.Stop();
        }

        // Everything that happened until now is going to be read from disk anyway (full reload)
        void ClearPendingFsChanges()
        {
            _fsChanges.Clear();
            _fsFirstPendingUtc = null;
            _fsTimer?.Stop();
        }

        void OnFsChangeQueued()
        {
            DateTime now = DateTime.UtcNow;
            _fsFirstPendingUtc ??= now;

            // Keep postponing while events keep coming, but not longer than FS_MAX_DELAY
            if (_fsTimer != null && _fsTimer.IsRunning && now - _fsFirstPendingUtc.Value >= FS_MAX_DELAY)
                return;

            StartFsTimer();
        }

        void StartFsTimer()
        {
            if (_fsTimer == null)
            {
                _fsTimer = DispatcherQueue.CreateTimer();
                _fsTimer.IsRepeating = false;
                _fsTimer.Interval = FS_QUIET_PERIOD;
                _fsTimer.Tick += (_, _) => ProcessFileSystemChanges(force: false, refreshPanel: true);
            }
            _fsTimer.Stop();
            _fsTimer.Start();
        }

        #endregion

        #region Activation

        static string? ResolveWorkingPath(ProgramConfig programConfig)
        {
#if PORTABLE
            return string.IsNullOrWhiteSpace(programConfig.WorkingPath) ? GetExePath() : programConfig.WorkingPath;
#else
            return programConfig.WorkingPath;
#endif
        }

        bool CanUpdateIncrementally(AssetConfig? previousAssetConfig)
        {
            return _fsWatcher != null
                && previousAssetConfig?.SubjectConfigs != null
                && !_isHierarchyError
                && string.Equals(ResolveWorkingPath(ProgramConfig), WorkingPath, StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(WorkingPath);
        }

        static HierarchyState GetCurrentHierarchyState()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(WorkingPath) || !Directory.Exists(WorkingPath))
                    return HierarchyState.Missing;
                if (!Directory.EnumerateDirectories(WorkingPath).Any())
                    return HierarchyState.Empty;
                return AreSubjectsCorrect() ? HierarchyState.Correct : HierarchyState.Wrong;
            }
            catch
            {
                return HierarchyState.Missing;
            }
        }

        // An error (missing / empty / wrong working directory) is shown, and a full reload would show the same
        bool IsShownHierarchyErrorStillValid()
        {
            return _isHierarchyError
                && string.Equals(ResolveWorkingPath(ProgramConfig), WorkingPath, StringComparison.OrdinalIgnoreCase)
                && GetCurrentHierarchyState() == _shownHierarchyState;
        }

        // Replaces the full reload on activation: applies what changed since the window got deactivated, then shows the panel again
        void UpdateIncrementallyOnActivation()
        {
            ProgramConfig.SelectedNodePath ??= [];
            TryCloseInfoBar();

            if (ProcessFileSystemChanges(force: true, refreshPanel: false))
                return; // it fell back to a full reload, which sets up the panels itself

            TreeViewNode? selectedNode = RestoreSelectionFromConfig();
            if (selectedNode == null)
            {
                OpenSettingsAndHideGeneratePanelImmediately();
            }
            else
            {
                ChangeConfigPanelIfNecessary(selectedNode, false, true);
            }
        }

        #endregion

        #region Processing

        // Returns true if it ended up doing a full reload
        bool ProcessFileSystemChanges(bool force, bool refreshPanel)
        {
            if (_fsChanges.IsEmpty)
            {
                _fsFirstPendingUtc = null;
                return false;
            }

            // Don't change anything under a running generation or panel change, try again a bit later
            bool isBusy = IsGenerating || !_isActivated || _isFullLoadInProgress || (!force && (!IsWindowActive || IsPanelChangeInProgress || IsLoadingFrames));
            if (isBusy)
            {
                StartFsTimer();
                return false;
            }

            _fsFirstPendingUtc = null;
            List<FsChange> changes = [];
            while (_fsChanges.TryDequeue(out FsChange queuedChange))
            {
                changes.Add(queuedChange);
            }

            if (_isHierarchyError)
            {
                // Nothing is loaded: only reload if it would show something else (for example the hierarchy got fixed).
                // Otherwise a big folder with the wrong hierarchy would reload on every change inside it.
                if (GetCurrentHierarchyState() == _shownHierarchyState)
                    return false;

                ReloadEverythingWithLoadingScreen();
                return true;
            }

            if (ProgramConfig.AssetConfig?.SubjectConfigs == null || !Directory.Exists(WorkingPath) || changes.Any(c => c.IsOverflow))
            {
                ReloadEverythingWithLoadingScreen();
                return true;
            }

            var plan = new FsUpdatePlan();
            foreach (FsChange change in changes)
            {
                if (change.Type == WatcherChangeTypes.Renamed && change.OldFullPath != null)
                {
                    ClassifyFsChange(plan, change.OldFullPath, WatcherChangeTypes.Deleted, change.Attempt);
                    ClassifyFsChange(plan, change.FullPath, WatcherChangeTypes.Created, change.Attempt);
                    RegisterFsRename(plan, change.OldFullPath, change.FullPath);
                }
                else
                {
                    ClassifyFsChange(plan, change.FullPath, change.Type, change.Attempt);
                }
            }

            foreach (FsChange retry in plan.Retries)
            {
                _fsChanges.Enqueue(retry);
            }
            if (plan.Retries.Count > 0)
            {
                StartFsTimer();
            }

            if (plan.HierarchyCheck && !AreSubjectsCorrect())
            {
                ReloadEverythingWithLoadingScreen();
                return true;
            }

            try
            {
                ApplyFsUpdatePlan(plan, refreshPanel);
            }
            catch (Exception)
            {
                // For example a folder disappeared while it was being read: start over from what's on disk
                ReloadEverythingWithLoadingScreen();
                return true;
            }
            return false;
        }

        void ClassifyFsChange(FsUpdatePlan plan, string fullPath, WatcherChangeTypes type, int attempt)
        {
            string[]? segments = GetRelativeSegments(fullPath);
            if (segments == null || segments.Length == 0)
                return;

            int depth = segments.Length;
            string name = segments[^1];
            bool isPng = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            bool isConfig = IsConfigFileName(name);
            bool isDirectory = type != WatcherChangeTypes.Deleted && Directory.Exists(fullPath);

            // A folder's timestamp changes whenever something inside it changes, that change gets its own event
            if (type == WatcherChangeTypes.Changed && isDirectory)
                return;

            // Only folders can make the hierarchy wrong (or right again)
            if (isDirectory || (type == WatcherChangeTypes.Deleted && !isPng && !isConfig))
            {
                plan.HierarchyCheck = true;
            }

            // Ignored folders and everything inside them are not part of the hierarchy.
            // If the ignored item itself changed (for example it got renamed to or from an ignored name), its parent's children may have changed.
            for (int i = 0; i < Math.Min(depth, 2); i++)
            {
                if (segments[i].StartsWith(IGNORE_CHAR))
                {
                    if (i == depth - 1)
                    {
                        if (i == 0)
                            plan.RootStructure = true;
                        else
                            plan.SubjectStructure.Add(segments[0]);
                    }
                    return;
                }
            }

            if (isConfig && !isDirectory)
            {
                if (depth > 3)
                    return;

                switch (GetJsonFileState(fullPath))
                {
                    case JsonFileState.Own:
                        return;
                    case JsonFileState.Unreadable when attempt < FS_MAX_RETRIES:
                        plan.Retries.Add(new FsChange(WatcherChangeTypes.Changed, fullPath, null, false, attempt + 1));
                        return;
                }

                // Edited outside of the program
                if (depth == 1)
                    plan.AssetConfigReload = true;
                else if (depth == 2)
                    plan.SubjectConfigReloads.Add(segments[0]);
                else
                    plan.AnimationConfigReloads.Add((segments[0], segments[1]));
                return;
            }

            switch (depth)
            {
                case 1: // a subject folder (or a file next to them)
                    plan.RootStructure = true;
                    break;
                case 2: // an animation folder (or a file next to them)
                    plan.SubjectStructure.Add(segments[0]);
                    break;
                case 3: // a frame
                    if (isPng)
                        plan.AnimationFrames.Add((segments[0], segments[1]));
                    break;
                default: // deeper levels only matter for the hierarchy check
                    break;
            }
        }

        // Renamed (or moved) subject / animation folders keep the settings that are in memory
        void RegisterFsRename(FsUpdatePlan plan, string oldFullPath, string newFullPath)
        {
            string[]? oldSegments = GetRelativeSegments(oldFullPath);
            string[]? newSegments = GetRelativeSegments(newFullPath);
            if (oldSegments == null || newSegments == null)
                return;
            if (oldSegments.Length != newSegments.Length || oldSegments.Length == 0 || oldSegments.Length > 2)
                return;

            plan.Renames.Add((oldSegments, newSegments));
        }

        void ApplyFsUpdatePlan(FsUpdatePlan plan, bool refreshPanel)
        {
            Dictionary<string, SubjectConfig> subjects = ProgramConfig.AssetConfig!.SubjectConfigs!;

            var changedSubjects = new HashSet<string>();                 // something visible about the subject changed
            var replacedSubjects = new HashSet<string>();                // the subject itself (or its config) got added, removed, renamed or reloaded
            var changedAnimations = new HashSet<(string, string)>();     // the animation's frames, files or config changed
            var builtSubjects = new HashSet<string>();
            var builtAnimations = new HashSet<(string, string)>();

            TreeViewNode? previousSelectedNode = TreeViewControl.SelectedNode;

            // 1. Renamed / moved folders
            foreach (var (oldSegments, newSegments) in plan.Renames)
            {
                ApplyFsRename(oldSegments, newSegments, changedSubjects, replacedSubjects, changedAnimations);
            }

            // 2. Configs edited outside of the program
            if (plan.AssetConfigReload)
            {
                ReloadAssetConfigFromDisk();
            }

            foreach (string subjectName in plan.SubjectConfigReloads)
            {
                if (!subjects.TryGetValue(subjectName, out SubjectConfig? oldSubjectConfig) || !Directory.Exists(Path.Combine(WorkingPath, subjectName)))
                    continue;

                SubjectConfig subjectConfig = LoadSubjectConfigFromDisk(subjectName);
                subjectConfig.AnimationConfigs = oldSubjectConfig.AnimationConfigs; // those have their own files
                subjects[subjectName] = subjectConfig;

                TreeViewNode? subjectNode = FindChild(TreeViewControl.RootNodes, subjectName);
                if (subjectNode != null)
                {
                    subjectNode.IsExpanded = subjectConfig.InterfaceConfig.IsExpanded;
                }
                changedSubjects.Add(subjectName);
                replacedSubjects.Add(subjectName);
            }

            foreach (var (subjectName, animationName) in plan.AnimationConfigReloads)
            {
                if (!subjects.TryGetValue(subjectName, out SubjectConfig? subjectConfig) ||
                    subjectConfig.AnimationConfigs == null ||
                    !subjectConfig.AnimationConfigs.ContainsKey(animationName) ||
                    !Directory.Exists(Path.Combine(WorkingPath, subjectName, animationName)))
                    continue;

                AnimationConfig animationConfig = LoadAnimationConfigFromDisk(subjectName, animationName);
                subjectConfig.AnimationConfigs[animationName] = animationConfig;

                TreeViewNode? subjectNode = FindChild(TreeViewControl.RootNodes, subjectName);
                TreeViewNode? animationNode = subjectNode == null ? null : FindChild(subjectNode.Children, animationName);
                if (animationNode != null)
                {
                    animationNode.IsExpanded = animationConfig.InterfaceConfig.IsExpanded;
                }

                plan.AnimationFrames.Add((subjectName, animationName)); // the frame configs came from the file, match them to the frames again
                changedSubjects.Add(subjectName);
                changedAnimations.Add((subjectName, animationName));
            }

            // 3. Subject folders added / removed
            if (plan.RootStructure)
            {
                List<string> subjectNames = GetValidChildDirectoryNames(WorkingPath);
                var (added, removed) = SyncChildNodes(TreeViewControl.RootNodes, subjectNames, subjectName =>
                {
                    if (!subjects.TryGetValue(subjectName, out SubjectConfig? subjectConfig))
                    {
                        subjectConfig = LoadSubjectConfigFromDisk(subjectName);
                        subjects[subjectName] = subjectConfig;
                    }
                    builtSubjects.Add(subjectName);
                    return BuildSubjectNode(subjectName, subjectConfig);
                });
                PruneMissing(subjects, subjectNames);

                changedSubjects.UnionWith(added);
                changedSubjects.UnionWith(removed);
                replacedSubjects.UnionWith(added);
                replacedSubjects.UnionWith(removed);
            }

            // 4. Animation folders added / removed in a subject
            foreach (string subjectName in plan.SubjectStructure)
            {
                if (builtSubjects.Contains(subjectName))
                    continue;
                if (!subjects.TryGetValue(subjectName, out SubjectConfig? foundSubjectConfig))
                    continue;

                SubjectConfig subjectConfig = foundSubjectConfig;
                string subjectDir = Path.Combine(WorkingPath, subjectName);
                TreeViewNode? subjectNode = FindChild(TreeViewControl.RootNodes, subjectName);
                if (subjectNode == null || !Directory.Exists(subjectDir))
                    continue;

                subjectConfig.AnimationConfigs ??= [];
                Dictionary<string, AnimationConfig> animationConfigs = subjectConfig.AnimationConfigs;

                List<string> animationNames = GetValidChildDirectoryNames(subjectDir);
                var (added, removed) = SyncChildNodes(subjectNode.Children, animationNames, animationName =>
                {
                    if (!animationConfigs.TryGetValue(animationName, out AnimationConfig? animationConfig))
                    {
                        animationConfig = LoadAnimationConfigFromDisk(subjectName, animationName);
                        animationConfigs[animationName] = animationConfig;
                    }
                    builtAnimations.Add((subjectName, animationName));
                    return BuildAnimationNode(subjectName, animationName, animationConfig);
                });
                PruneMissing(animationConfigs, animationNames);

                if (added.Count > 0 || removed.Count > 0)
                {
                    UpdateSubjectCount(subjectNode);
                    changedSubjects.Add(subjectName);
                    foreach (string animationName in added.Concat(removed))
                    {
                        changedAnimations.Add((subjectName, animationName));
                    }
                }
            }

            // 5. Frames added / removed / changed in an animation
            foreach (var (subjectName, animationName) in plan.AnimationFrames)
            {
                // even if the list of frames stays the same, the images might have changed
                changedAnimations.Add((subjectName, animationName));

                if (builtSubjects.Contains(subjectName) || builtAnimations.Contains((subjectName, animationName)))
                    continue;
                if (!subjects.TryGetValue(subjectName, out SubjectConfig? subjectConfig) ||
                    subjectConfig.AnimationConfigs == null ||
                    !subjectConfig.AnimationConfigs.TryGetValue(animationName, out AnimationConfig? animationConfig))
                    continue;

                TreeViewNode? subjectNode = FindChild(TreeViewControl.RootNodes, subjectName);
                TreeViewNode? animationNode = subjectNode == null ? null : FindChild(subjectNode.Children, animationName);
                if (subjectNode == null || animationNode == null || !Directory.Exists(Path.Combine(WorkingPath, subjectName, animationName)))
                    continue;

                if (SyncFrames(subjectName, animationName, animationConfig, animationNode))
                {
                    UpdateSubjectCount(subjectNode);
                    changedSubjects.Add(subjectName);
                }
            }

            if (changedSubjects.Count == 0 && changedAnimations.Count == 0)
                return;

            // 6. Selection, frame editor and panel
            TreeViewNode? selectedNode = RestoreSelectionFromConfig();

            string? editorSubject = AnimationSpriteFramePath.Length > 0 ? AnimationSpriteFramePath[0] : null;
            string? editorAnimation = AnimationSpriteFramePath.Length > 1 ? AnimationSpriteFramePath[1] : null;
            if (editorSubject != null && editorAnimation != null &&
                (replacedSubjects.Contains(editorSubject) || changedAnimations.Contains((editorSubject, editorAnimation))))
            {
                // the frames shown in the editor are outdated, they get loaded again next time they are shown
                FrameCoordinateEditorControl.UnloadAnimation();
                AnimationSpriteFramePath = new string[3];
            }

            if (!refreshPanel)
                return;

            if (selectedNode == null)
            {
                // the selected items don't exist anymore
                if (previousSelectedNode != null)
                {
                    OpenSettingsAndHideGeneratePanelImmediately();
                }
                return;
            }

            List<string> selectedPath = ProgramConfig.SelectedNodePath ?? [];
            List<string> selectedSubjects = selectedPath.Count > 0 ? new List<string> { selectedPath[0] } : (ProgramConfig.SelectedNodes ?? new List<string>());

            bool isSelectionAffected = selectedNode != previousSelectedNode
                || selectedSubjects.Any(changedSubjects.Contains)
                || (selectedPath.Count == 2 && changedAnimations.Contains((selectedPath[0], selectedPath[1])));

            if (isSelectionAffected)
            {
                ChangeConfigPanelIfNecessary(selectedNode, false, true);
            }
        }

        void ApplyFsRename(string[] oldSegments, string[] newSegments, HashSet<string> changedSubjects, HashSet<string> replacedSubjects, HashSet<(string, string)> changedAnimations)
        {
            Dictionary<string, SubjectConfig> subjects = ProgramConfig.AssetConfig!.SubjectConfigs!;
            List<string>? selectedPath = ProgramConfig.SelectedNodePath;
            List<string>? selectedNodes = ProgramConfig.SelectedNodes;

            if (oldSegments.Length == 1)
            {
                // Subject
                string oldName = oldSegments[0];
                string newName = newSegments[0];
                if (!subjects.Remove(oldName, out SubjectConfig? subjectConfig))
                    return;

                changedSubjects.Add(oldName);
                changedSubjects.Add(newName);
                replacedSubjects.Add(oldName);
                replacedSubjects.Add(newName);

                if (newName.StartsWith(IGNORE_CHAR))
                {
                    // Ignored from now on: its latest settings are kept in its own files
                    string newDir = Path.Combine(WorkingPath, newName);
                    if (Directory.Exists(newDir))
                    {
                        SaveSubjectConfigs(newDir, subjectConfig);
                    }
                    return;
                }

                subjects[newName] = subjectConfig;

                if (selectedPath != null && selectedPath.Count > 0 && selectedPath[0] == oldName)
                {
                    selectedPath[0] = newName;
                }
                else if (selectedPath != null && selectedPath.Count == 0 && selectedNodes != null)
                {
                    ReplaceName(selectedNodes, oldName, newName);
                }
            }
            else
            {
                // Animation (possibly moved to another subject)
                string oldSubject = oldSegments[0];
                string oldName = oldSegments[1];
                string newSubject = newSegments[0];
                string newName = newSegments[1];

                if (!subjects.TryGetValue(oldSubject, out SubjectConfig? oldSubjectConfig) ||
                    oldSubjectConfig.AnimationConfigs == null ||
                    !oldSubjectConfig.AnimationConfigs.Remove(oldName, out AnimationConfig? animationConfig))
                    return;

                changedSubjects.Add(oldSubject);
                changedSubjects.Add(newSubject);
                changedAnimations.Add((oldSubject, oldName));
                changedAnimations.Add((newSubject, newName));

                if (newName.StartsWith(IGNORE_CHAR) || !subjects.TryGetValue(newSubject, out SubjectConfig? newSubjectConfig))
                {
                    // Ignored from now on (or moved into a folder that isn't loaded): its latest settings are kept in its own files
                    string newDir = Path.Combine(WorkingPath, newSubject, newName);
                    if (Directory.Exists(newDir))
                    {
                        SaveAnimationConfigs(newDir, animationConfig);
                    }
                    return;
                }

                newSubjectConfig.AnimationConfigs ??= [];
                newSubjectConfig.AnimationConfigs[newName] = animationConfig;

                if (selectedPath != null && selectedPath.Count == 2 && selectedPath[0] == oldSubject && selectedPath[1] == oldName)
                {
                    selectedPath[0] = newSubject;
                    selectedPath[1] = newName;
                }
                else if (selectedPath != null && selectedPath.Count == 1 && selectedPath[0] == oldSubject && oldSubject == newSubject && selectedNodes != null)
                {
                    ReplaceName(selectedNodes, oldName, newName);
                }
            }
        }

        void ReloadAssetConfigFromDisk()
        {
            AssetConfig assetConfig = ProgramConfig.AssetConfig!;
            AssetConfig loadedAssetConfig = LoadJson<AssetConfig>(Path.Combine(WorkingPath, CONFIG_FILENAME));

            // The same object is kept, only its saved values are replaced
            assetConfig.IsHd = loadedAssetConfig.IsHd;
            assetConfig.Note = loadedAssetConfig.Note;
            assetConfig.ProcessingDefault = loadedAssetConfig.ProcessingDefault;
            assetConfig.InterfaceConfig = LoadJson<AssetInterfaceConfig>(Path.Combine(WorkingPath, INTERFACE_CONFIG_FILENAME));

            GeneratePathTextBox.TextChanged -= GeneratePathTextBox_TextChanged;
            IsHdCheckBox.Click -= ClickIsHdCheckBox;
            GeneratePathTextBox.Text = assetConfig.InterfaceConfig.GeneratePath;
            IsHdCheckBox.IsChecked = assetConfig.IsHd;
            GeneratePathTextBox.TextChanged += GeneratePathTextBox_TextChanged;
            IsHdCheckBox.Click += ClickIsHdCheckBox;
        }

        #endregion

        #region Helpers

        // Makes the children match the given names (in that order). Nodes that stay keep their state (expanded, selected...).
        static (List<string> Added, List<string> Removed) SyncChildNodes(IList<TreeViewNode> children, List<string> desiredNames, Func<string, TreeViewNode> createNode)
        {
            List<string> added = [];
            List<string> removed = [];
            var desiredSet = new HashSet<string>(desiredNames);

            for (int i = children.Count - 1; i >= 0; i--)
            {
                string name = ((TreeItem)children[i].Content).Text;
                if (!desiredSet.Contains(name))
                {
                    children.RemoveAt(i);
                    removed.Add(name);
                }
            }

            for (int i = 0; i < desiredNames.Count; i++)
            {
                string name = desiredNames[i];
                if (i < children.Count && ((TreeItem)children[i].Content).Text == name)
                    continue;

                int existingIndex = -1;
                for (int j = i + 1; j < children.Count; j++)
                {
                    if (((TreeItem)children[j].Content).Text == name)
                    {
                        existingIndex = j;
                        break;
                    }
                }

                if (existingIndex >= 0)
                {
                    // only the order changed
                    TreeViewNode node = children[existingIndex];
                    children.RemoveAt(existingIndex);
                    children.Insert(i, node);
                }
                else
                {
                    children.Insert(i, createNode(name));
                    added.Add(name);
                }
            }

            return (added, removed);
        }

        static void ReplaceName(List<string> names, string oldName, string newName)
        {
            int index = names.IndexOf(oldName);
            if (index >= 0)
            {
                names[index] = newName;
            }
        }

        static bool IsConfigFileName(string name)
        {
            return string.Equals(name, CONFIG_FILENAME, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, INTERFACE_CONFIG_FILENAME, StringComparison.OrdinalIgnoreCase);
        }

        // The path's parts relative to the working directory (null if it's not inside it)
        static string[]? GetRelativeSegments(string fullPath)
        {
            string relative;
            try
            {
                relative = Path.GetRelativePath(WorkingPath, fullPath);
            }
            catch
            {
                return null;
            }

            if (relative == "." || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative))
                return null;

            return relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        }

        static string NormalizeJsonKey(string filePath)
        {
            try
            {
                return Path.GetFullPath(filePath);
            }
            catch
            {
                return filePath;
            }
        }

        void RememberJsonContent(string filePath, byte[] content)
        {
            lock (_knownJsonLock)
            {
                _knownJsonContents[NormalizeJsonKey(filePath)] = content;
            }
        }

        bool IsKnownJsonContent(string filePath, byte[] content)
        {
            byte[]? knownContent;
            lock (_knownJsonLock)
            {
                _knownJsonContents.TryGetValue(NormalizeJsonKey(filePath), out knownContent);
            }
            return knownContent != null && knownContent.AsSpan().SequenceEqual(content);
        }

        JsonFileState GetJsonFileState(string filePath)
        {
            byte[] content;
            try
            {
                content = File.Exists(filePath) ? File.ReadAllBytes(filePath) : Array.Empty<byte>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return JsonFileState.Unreadable;
            }

            if (IsKnownJsonContent(filePath, content))
                return JsonFileState.Own;

            if (content.Length > 0)
            {
                try
                {
                    using (JsonDocument.Parse(new ReadOnlyMemory<byte>(content), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }))
                    {
                    }
                }
                catch (JsonException)
                {
                    return JsonFileState.Unreadable; // probably still being written
                }
            }
            return JsonFileState.External;
        }

        #endregion
    }
}
