using BuzzGUI.Common;
using BuzzGUI.Common.Settings;
using BuzzGUI.Interfaces;
using BuzzGUI.MachineView;
using BuzzGUI.MachineView.HDRecorder;
using BuzzGUI.PianoKeyboard;
using BuzzGUI.SequenceEditor;
using BuzzGUI.ToolBar;
using BuzzGUI.WavetableView;
using ReBuzz.AppViews;
using ReBuzz.Common;
using ReBuzz.Core;
using ReBuzz.FileOps;
using ReBuzz.MachineManagement;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ReBuzz
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged, IInitializationObserver
    {
        ReBuzzCore Buzz { get; set; }
        EditorView EditorView { get; set; }
        SequenceEditor seqenceEditor;
        MachineView MachineView { get; set; }
        WavetableVM WavetableVM { get; set; }
        UserControl WavetableControl { get; set; }
        InfoView InfoView { get; set; }

        PreferencesWindow preferencesWindow;

        readonly DebugWindow debugWindow;

        StatusWindow statusWindow;
        HDRecorderWindow hDRecorderWindow;

        readonly SplashScreenWindow splashScreenWindow;
        KeyboardWindow keyboardWindow = null;

        WDE.ModernSequenceEditor.SequenceEditor ModernSequenceEditor { get; set; }
        WDE.ModernSequenceEditorHorizontal.SequenceEditor ModernSequenceEditorHorizontal { get; set; }

        MachineManager machineManager;
        ToolBarVM ToolBarVM { get; set; }

        IMachineDatabase MachineDB { get; set; }

        public event PropertyChangedEventHandler PropertyChanged;

        string statusBarItem1;
        public string StatusBarItem1
        {
            get { return statusBarItem1; }
            set
            {
                if (value != statusBarItem1)
                {
                    statusBarItem1 = value;
                    PropertyChanged.Raise(this, "StatusBarItem1");
                }
            }
        }

        string statusBarItem2;
        private WindowStyle mainWindowStyle;
        private UserControl ToolBarControl;
        private readonly IUiDispatcher windowsGuiDispatcher = new WindowsGuiDispatcher();
        private readonly IRegistryEx registryEx = new WindowsRegistry();
        private readonly string buzzPath = Global.BuzzPath;

        private ReBuzzCoreInitialization reBuzzCoreInitialization;

        public string StatusBarItem2
        {
            get { return statusBarItem2; }
            set
            {
                if (value != statusBarItem2)
                {
                    statusBarItem2 = value;
                    PropertyChanged.Raise(this, "StatusBarItem2");
                }
            }
        }

        void IInitializationObserver.NotifyMachineManagerCreated(MachineManager machineManager)
        {
            this.machineManager = machineManager;
        }

        public MainWindow()
        {
            var generalSettings = Global.GeneralSettings;
            var engineSettings = Global.EngineSettings;
            var registryRoot = Global.RegistryRoot;
            debugWindow = DebugWindow.CreateAsync(buzzPath);

            DataContext = this;

            InitializeComponent();

            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                ReBuzzCore.SafeMode = true;
            }

            Buzz = new ReBuzzCore(
                generalSettings,
                engineSettings,
                buzzPath,
                registryRoot,
                new MachineDLLScanner(windowsGuiDispatcher, engineSettings),
                windowsGuiDispatcher,
                registryEx,
                new FileNameToLoadChoiceThroughOpenFileDialog(),
                new FileNameToSaveChoiceThroughSaveFileDialog(),
                new UserMessagesViaMessageBox(), new WindowsKeyboard());

            reBuzzCoreInitialization = new ReBuzzCoreInitialization(Buzz, buzzPath, windowsGuiDispatcher, registryEx, new WindowsKeyboard(), Global.EngineSettings);
            reBuzzCoreInitialization.StartReBuzzEngineStep1(Buzz_PropertyChanged);

            if (ReBuzzCore.SafeMode)
            {
                debugWindow.Show();
            }

            BuzzGUIStartup.PreInit();

            splashScreenWindow = SplashScreenWindow.CreateAsync("Loading..", this, buzzPath);

            generalSettings.PropertyChanged += GeneralSettings_PropertyChanged;
            if (generalSettings.WPFIdealFontMetrics)
            {
                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            }
            else
            {
                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            }

            reBuzzCoreInitialization.StartReBuzzEngineStep2(new WindowInteropHelper(this).EnsureHandle());

            var buzzCore = Buzz;
            var song = buzzCore.SongCore;

            song.ShowMachineViewContextMenu += (x, y) =>
            {
                MachineView.ContextMenu.IsOpen = true;
            };

            if (MachineView.StaticSettings.ShowEngineThreads)
                Buzz.dtEngineThread.Start();

            MachineView.StaticSettings.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "ShowEngineThreads")
                {
                    if (MachineView.StaticSettings.ShowEngineThreads)
                        Buzz.dtEngineThread.Start();
                    else
                        Buzz.dtEngineThread.Stop();
                }
            };

            reBuzzCoreInitialization.StartReBuzzEngineStep3(engineSettings, this);

            splashScreenWindow.UpdateText("Scan Plugin DLLs");
            MachineDB = new MachineDatabase(buzzCore, buzzPath, windowsGuiDispatcher, Global.EngineSettings);

            reBuzzCoreInitialization.StartReBuzzEngineStep4(MachineDB,
              machineDbDatabaseEvent: (str) =>
              {
                  splashScreenWindow.UpdateText(str);
              },
              onPatternEditorActivated: Buzz_PatternEditorActivated,
              onSequenceEditorActivated: Buzz_SequenceEditorActivated,
              onShowSettings: (activeTab) =>
              {
                  SettingsWindow.Show(MachineView,
              activeTab);
              },
              onSetPatternEditorControl: (control) =>
              {
                  EditorView.SetEditorControl(control);
              },
              onFullScreenChanged: (fullScreen) =>
              {
                  if (fullScreen)
                  {
                      mainWindowStyle = mainWindow.WindowStyle;
                      mainWindow.WindowState = WindowState.Maximized;
                      mainWindow.WindowStyle = WindowStyle.None;
                  }
                  else
                  {
                      mainWindow.WindowStyle = mainWindowStyle;
                      mainWindow.WindowState = WindowState.Normal;
                  }
              },
              onThemeChanged: (theme) =>
              {
                  Buzz.ActiveView = BuzzView.MachineView; // ToDo: Machine View issue without changing the ActiveView
                  CreateThemedGUI();
              });

            SizeChanged += (sender, e) =>
            {
                ResizeModernSequenceEditor();
            };

            reBuzzCoreInitialization.StartReBuzzEngineStep5(onOpenFile: fileName =>
            {
                statusWindow = StatusWindow.CreateAsync(fileName, this, buzzPath);
                Buzz.FileEvent += Buzz_FileEvent;
            });

            this.Loaded += (sender, e) =>
            {
                splashScreenWindow.UpdateText("Init views");

                Utils.RestoreWindowStateFromRegistry(this, registryEx, "MainWindowWP");
                Utils.RestoreWindowStateFromRegistry(debugWindow, registryEx, "DebugWindowWP");

                Utils.InitUtils(this);

                Buzz.StartTimer();

                var rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.MainWindow.Source, buzzPath);
                this.Style = rd["ThemeWindowStyle"] as Style;
                this.Resources.MergedDictionaries.Add(rd);

                // Machine View
                rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.MachineView.Source, buzzPath);
                MachineView = new MachineView(buzzCore, rd);
                MachineView.MachineGraph = song;
                MachineView.Foreground = new SolidColorBrush(Global.Buzz.ThemeColors["MV Text"]);
                borderMachineView.Child = MachineView;

                Buzz.ActiveView = BuzzView.MachineView;

                // Wavetable
                WavetableVM = new WavetableVM();
                WavetableControl = Utils.GetUserControlXAML<UserControl>(Buzz.Theme.WavetableView.Source, buzzPath);
                WavetableControl.DataContext = WavetableVM;
                WavetableVM.Wavetable = song.Wavetable;

                // Info view
                InfoView = new InfoView(Buzz);
                rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.InfoView.Source, buzzPath);
                InfoView.Resources.MergedDictionaries.Add(rd);
                borderInfo.Child = InfoView;

                // Editor view
                var res = Utils.GetBuzzThemeResources(Buzz.Theme.SequenceEditor.Source, buzzPath);
                seqenceEditor = new BuzzGUI.SequenceEditor.SequenceEditor(Buzz, res);
                seqenceEditor.SetVisibility(true);
                EditorView = new EditorView(Buzz, registryEx);
                EditorView.SequenceEditor = seqenceEditor;
                borderEditor.Child = EditorView;

                // Load ToolBar
                ToolBarVM = new ToolBarVM();
                ToolBarVM.Buzz = Buzz;
                ToolBarVM.Song = song;
                ToolBarControl = Common.Utils.GetUserControlXAML<UserControl>(Buzz.Theme.ToolBar.Source, buzzPath);
                ToolBarControl.DataContext = ToolBarVM;
                mainGrid.Children.Add(ToolBarControl);
                Grid.SetRow(ToolBarControl, 0);

                // All set up
                BuzzGUIStartup.Startup();
                seqenceEditor.Song = song;

                CreateSequenceView(song);

                reBuzzCoreInitialization.StartReBuzzEngineStep6();

                song.SongEnd = 16;
                song.LoopEnd = 16;

                UpdateTitle();

                SetStatusBarText("Ready!", 0);
                this.InvalidateMeasure();

                ParseArgs();

                splashScreenWindow.UpdateText("Done");
                splashScreenWindow.CloseWindow();
                Activate();
                Topmost = true;  // important
                Topmost = false; // important
                Focus();         // important

                if (generalSettings.CheckForUpdates)
                {
                    BuzzGUI.BuzzUpdate.UpdateService.CheckForUpdates(Buzz);
                }
            };

            mainGrid.Loaded += (s, e2) =>
            {
                BuzzGUI.Common.ContextMenuDpiBehavior.UpdateDpi(mainGrid);
            };

            this.Closing += (sender, e) =>
            {
                if (!CloseReBuzz())
                { 
                    e.Cancel = true;
                    return;
                }
            };

            this.Closed += (sender, e) =>
            {
                // For some reason, Environment.Exit(0) does not always end the app process.
                Process.GetCurrentProcess().Kill();
                //Environment.Exit(0);
            };

            Buzz.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == "ActiveView")
                {
                    UpdateTitle();
                }
                else if (e.PropertyName == "Modified")
                {
                    UpdateTitle();
                }
                else if (e.PropertyName == "InfoText")
                {
                    InfoView.tbInfo.Text = Buzz.InfoText;
                }
                else if (e.PropertyName == "IsHardDiskRecorderWindowVisible")
                {
                    if (hDRecorderWindow == null && Buzz.IsHardDiskRecorderWindowVisible == true)
                    {
                        hDRecorderWindow = new HDRecorderWindow();
                        var rd = Utils.GetUserControlXAML<ResourceDictionary>("MachineView\\MachineView.xaml", buzzPath);
                        hDRecorderWindow.Resources.MergedDictionaries.Add(rd);

                        hDRecorderWindow.MachineGraph = Buzz.SongCore;

                        hDRecorderWindow.Topmost = true;
                        var interop = new WindowInteropHelper(hDRecorderWindow);
                        interop.Owner = Buzz.MachineViewHWND;

                        hDRecorderWindow.Closed += (sender, e) =>
                  {
                      hDRecorderWindow.MachineGraph = null;
                      hDRecorderWindow = null;
                      Buzz.IsHardDiskRecorderWindowVisible = false;
                  };
                    }

                    if (Buzz.IsHardDiskRecorderWindowVisible == true)
                    {
                        hDRecorderWindow.Show();
                    }
                    else if (hDRecorderWindow != null)
                    {
                        hDRecorderWindow.Close();
                    }
                }
                else if (e.PropertyName == "IsPianoKeyboardVisible")
                {
                    if (keyboardWindow == null)
                    {
                        keyboardWindow = new KeyboardWindow(Buzz);

                        if (Global.GeneralSettings.PianoKeyboardTopmost)
                            keyboardWindow.Topmost = true;

                        var interop = new WindowInteropHelper(keyboardWindow);
                        interop.Owner = Buzz.MachineViewHWND;

                        Utils.RestoreWindowStateFromRegistry(keyboardWindow, registryEx, "PianoKeyboardWP");
                    }

                    if (Buzz.IsPianoKeyboardVisible == true)
                    {
                        keyboardWindow.Show();
                    }
                    else
                    {   
                        keyboardWindow.Hide();
                    }
                }
            };

            Buzz.Song.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == "Name")
                {
                    UpdateTitle();
                }
            };

            Buzz.BuzzCommandRaised += (cmd) =>
            {
                switch (Buzz.ActiveView)
                {
                    case BuzzView.PatternView:
                        {
                            if (seqenceEditor.IsKeyboardFocused)
                            {
                                if (cmd == BuzzCommand.Copy)
                                {
                                    if (seqenceEditor.CopyCommand.CanExecute(null))
                                        seqenceEditor.CopyCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Cut)
                                {
                                    if (seqenceEditor.CutCommand.CanExecute(null))
                                        seqenceEditor.CutCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Paste)
                                {
                                    if (seqenceEditor.PasteCommand.CanExecute(null))
                                        seqenceEditor.PasteCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Undo)
                                {
                                    if (seqenceEditor.UndoCommand.CanExecute(null))
                                        seqenceEditor.UndoCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Redo)
                                {
                                    if (seqenceEditor.RedoCommand.CanExecute(null))
                                        seqenceEditor.RedoCommand.Execute(null);
                                }
                            }
                            else
                            {
                                // Send commands to editor
                                if (cmd == BuzzCommand.Copy || cmd == BuzzCommand.Cut || cmd == BuzzCommand.Paste ||
                          cmd == BuzzCommand.Undo || cmd == BuzzCommand.Redo)
                                {
                                    Buzz.PatternEditorCommand(cmd);
                                }
                            }

                        }
                        break;
                    case BuzzView.MachineView:
                        {
                            if (cmd == BuzzCommand.Copy)
                            {
                                if (MachineView.CopyCommand.CanExecute(null))
                                    MachineView.CopyCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Cut)
                            {
                                if (MachineView.CutCommand.CanExecute(null))
                                    MachineView.CutCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Paste)
                            {
                                if (MachineView.PasteCommand.CanExecute(null))
                                    MachineView.PasteCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Undo)
                            {
                                if (song.CanUndo)
                                    song.Undo();
                            }
                            else if (cmd == BuzzCommand.Redo)
                            {
                                if (song.CanRedo)
                                    song.Redo();
                            }
                        }
                        break;
                    case BuzzView.SequenceView:
                        {
                            // FIXME
                            if (generalSettings.SequenceView == SequenceEditorType.ModernVertical)
                            {
                                if (cmd == BuzzCommand.Copy)
                                {
                                    if (ModernSequenceEditor.CopyCommand.CanExecute(null))
                                        ModernSequenceEditor.CopyCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Cut)
                                {
                                    if (ModernSequenceEditor.CutCommand.CanExecute(null))
                                        ModernSequenceEditor.CutCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Paste)
                                {
                                    if (ModernSequenceEditor.PasteCommand.CanExecute(null))
                                        ModernSequenceEditor.PasteCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Undo)
                                {
                                    if (ModernSequenceEditor.UndoCommand.CanExecute(null))
                                        ModernSequenceEditor.UndoCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Redo)
                                {
                                    if (ModernSequenceEditor.RedoCommand.CanExecute(null))
                                        ModernSequenceEditor.RedoCommand.Execute(null);
                                }
                            }
                            else
                            {
                                if (cmd == BuzzCommand.Copy)
                                {
                                    if (ModernSequenceEditorHorizontal.CopyCommand.CanExecute(null))
                                        ModernSequenceEditorHorizontal.CopyCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Cut)
                                {
                                    if (ModernSequenceEditorHorizontal.CutCommand.CanExecute(null))
                                        ModernSequenceEditorHorizontal.CutCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Paste)
                                {
                                    if (ModernSequenceEditorHorizontal.PasteCommand.CanExecute(null))
                                        ModernSequenceEditorHorizontal.PasteCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Undo)
                                {
                                    if (ModernSequenceEditorHorizontal.UndoCommand.CanExecute(null))
                                        ModernSequenceEditorHorizontal.UndoCommand.Execute(null);
                                }
                                else if (cmd == BuzzCommand.Redo)
                                {
                                    if (ModernSequenceEditorHorizontal.RedoCommand.CanExecute(null))
                                        ModernSequenceEditorHorizontal.RedoCommand.Execute(null);
                                }
                            }
                        }
                        break;
                    case BuzzView.WaveTableView:
                        {
                            if (cmd == BuzzCommand.Copy)
                            {
                                if (WavetableVM.CopyCommand.CanExecute(null))
                                    WavetableVM.CopyCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Cut)
                            {
                                if (WavetableVM.CutCommand.CanExecute(null))
                                    WavetableVM.CutCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Paste)
                            {
                                if (WavetableVM.PasteCommand.CanExecute(null))
                                    WavetableVM.PasteCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Undo)
                            {
                                if (WavetableVM.UndoCommand.CanExecute(null))
                                    WavetableVM.UndoCommand.Execute(null);
                            }
                            else if (cmd == BuzzCommand.Redo)
                            {
                                if (WavetableVM.RedoCommand.CanExecute(null))
                                    WavetableVM.RedoCommand.Execute(null);
                            }
                        }
                        break;
                    case BuzzView.SongInfoView:
                        {
                            // ToDo
                        }
                        break;
                }
                if (cmd == BuzzCommand.About)
                {
                    AboutWindow aboutWindow = new AboutWindow(buzzCore, "(build " + Buzz.BuildNumber + ")");
                    aboutWindow.Owner = this;
                    aboutWindow.Topmost = true;
                    var rdw = Utils.GetUserControlXAML<Window>("ParameterWindowShell.xaml", buzzPath);

                    aboutWindow.Resources.MergedDictionaries.Add(rdw.Resources);
                    aboutWindow.ShowDialog();
                }
                else if (cmd == BuzzCommand.NewFile)
                {
                    SequenceEditor.ViewSettings.TimeSignatureList.Set(0, 16);
                    song.Associations.Clear();
                    seqenceEditor.Song = song;
                    EditorView.Clear();
                }
                else if (cmd == BuzzCommand.OpenFile)
                {
                    EditorView.Clear();
                }
                else if (cmd == BuzzCommand.Exit)
                {
                    if (!CloseReBuzz())
                        return;

                    Process.GetCurrentProcess().Kill();
                    //Environment.Exit(0);
                }
                else if (cmd == BuzzCommand.DebugConsole)
                {
                    debugWindow.Show();
                    debugWindow.BringToTop();
                }
                else if (cmd == BuzzCommand.Preferences)
                {
                    if (preferencesWindow == null)
                    {
                        preferencesWindow = new PreferencesWindow(Buzz, registryEx)
                        {
                            Owner = this
                        };

                        var rd = Utils.GetUserControlXAML<ResourceDictionary>("MachineView\\MVResources.xaml", buzzPath);
                        preferencesWindow.Resources.MergedDictionaries.Add(rd);
                        if (preferencesWindow.ShowDialog() == true)
                        {
                            Buzz.MidiInOutEngine.ReleaseAll();
                            Buzz.MidiInOutEngine.Midi2.CreateMidi2Endpoint();

                            Dictionary<string, Int32> midiIns = new Dictionary<string, Int32>();
                            foreach (var item in preferencesWindow.MidiInControllerCheckboxes)
                            {
                                midiIns[item.Label] = item.Checked ? 1 : 0;
                            }
                            Buzz.MidiInOutEngine.SetMidiInputDevices(midiIns);
                            Buzz.MidiInOutEngine.OpenMidiInDevices();

                            Dictionary<string, Int32> midiOuts = new Dictionary<string, Int32>();
                            foreach (var item in preferencesWindow.MidiOutControllerCheckboxes)
                            {
                                midiOuts[item.Label] = item.Checked ? 1 : 0;
                            }
                            Buzz.MidiInOutEngine.SetMidiOutputDevices(midiOuts);
                            Buzz.MidiInOutEngine.OpenMidiOutDevices();

                            Buzz.MidiControllerAssignments.ClearAll();
                            foreach (PreferencesWindow.ControllerVM item in preferencesWindow.lvControllers.Items)
                            {
                                int controller = -1;
                                if (int.TryParse(item.Controller, out int c))
                                {
                                    controller = c;
                                }

                                int midiNote = -1;
                                try
                                {
                                    midiNote = BuzzNote.ToMIDINote(BuzzNote.Parse(item.Note));
                                }
                                catch { }
                                Buzz.MidiControllerAssignments.Add(item.Name, item.Channel - 1, controller, midiNote, item.Value);
                            }

                            foreach (PreferencesWindow.ControllerVM item in preferencesWindow.lvDAWControllers.Items)
                            {
                                int controller = -1;
                                if (int.TryParse(item.Controller, out int c))
                                {
                                    controller = c;
                                }

                                int midiNote = -1;
                                try
                                {
                                    midiNote = BuzzNote.ToMIDINote(BuzzNote.Parse(item.Note));
                                }
                                catch { }

                                Buzz.MidiControllerAssignments.AddDAWController(item.DAWControllerType, item.Channel - 1, controller, midiNote, item.Value);
                            }

                            Buzz.MIDIControllers = Buzz.MidiControllerAssignments.GetMidiControllerNames().ToReadOnlyCollection();

                            Buzz.AudioEngine.FinalStop();
                            Buzz.AudioEngine.ReleaseAudioDriver();

                            long processorAffinity = preferencesWindow.GetProcessorAffinity();
                            registryEx.Write("ProcessorAffinity", processorAffinity, "Settings");

                            int threadCount = preferencesWindow.cbAudioThreads.SelectedIndex + 1;
                            registryEx.Write("AudioThreads", threadCount, "Settings");

                            int algorithm = preferencesWindow.cbAlgorithms.SelectedIndex;
                            registryEx.Write("WorkAlgorithm", algorithm, "Settings");

                            if (Buzz.SelectedAudioDriver != null)
                            {
                                try
                                {
                                    Buzz.AudioEngine.CreateAudioOut(Buzz.SelectedAudioDriver);
                                    Buzz.AudioEngine.Play();
                                }
                                catch { }
                            }

                            Utils.SetProcessorAffinityMask(registryEx, true);
                        }
                        preferencesWindow = null;
                    }
                }
            };

            this.PreviewKeyDown += (sender, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.None)
                {
                    if (e.Key == Key.F1)
                    {
                        // Help
                        var ps = new ProcessStartInfo(System.IO.Path.Combine(buzzPath, "Help/index.html"))
                        {
                            UseShellExecute = true,
                            Verb = "open"
                        };
                        Process.Start(ps);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F2)
                    {
                        Buzz.ActiveView = BuzzView.PatternView;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F3)
                    {
                        Buzz.ActiveView = BuzzView.MachineView;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F4)
                    {
                        Buzz.ActiveView = BuzzView.SequenceView;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F5)
                    {
                        // Play
                        Buzz.Playing = true;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F6)
                    {
                        // Play from cursur pos
                        seqenceEditor.PlayCursor();
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F7)
                    {
                        // Record
                        Buzz.Recording = !Buzz.Recording;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F8)
                    {
                        // Stop
                        Buzz.Playing = false;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F9)
                    {
                        // Wavetable
                        Buzz.ActiveView = BuzzView.WaveTableView;
                        e.Handled = true;
                    }
                    else if (e.SystemKey == Key.F10)
                    {
                        // Info
                        Buzz.ActiveView = BuzzView.SongInfoView;
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F11)
                    {
                        // Dialogs
                        foreach (var m in song.Machines)
                        {
                            var mac = m as MachineCore;
                            var pw = mac.ParameterWindow;
                            if (pw != null)
                            {
                                if (pw.Visibility == Visibility.Visible)
                                {
                                    pw.Visibility = Visibility.Collapsed;
                                }
                                else
                                {
                                    pw.Visibility = Visibility.Visible;
                                }
                            }

                            var mgw = mac.MachineGUIWindow; ;
                            if (mgw != null)
                            {
                                if (mgw.Visibility == Visibility.Visible)
                                {
                                    mgw.Visibility = Visibility.Collapsed;
                                }
                                else
                                {
                                    mgw.Visibility = Visibility.Visible;
                                }
                            }
                        }

                        Application.Current.Dispatcher.BeginInvoke(() =>
                        {
                            Focus();
                        });
                        e.Handled = true;
                    }
                    else if (e.Key == Key.F12)
                    {
                        // Reset Audio
                        buzzCore.AudioEngine.Reset();
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Space)
                    {
                        if (Buzz.ActiveView == BuzzView.PatternView)
                        {
                            if (Buzz.PatternEditorPattern != null)
                            {
                                if (!Buzz.PatternEditorPattern.IsPlayingSolo && Buzz.Playing)
                                {
                                    Buzz.Playing = false;
                                }
                                else
                                {
                                    Buzz.PatternEditorPattern.IsPlayingSolo ^= true;
                                }
                            }
                            e.Handled = true;
                        }
                    }
                }
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    if (e.Key == Key.Space)
                    {
                        if (Buzz.ActiveView == BuzzView.PatternView)
                        {
                            if (Buzz.PatternEditorPattern != null)
                            {
                                if (Buzz.PatternEditorPattern.IsPlayingSolo)
                                {
                                    Buzz.PatternEditorPattern.IsPlayingSolo = false;
                                }
                                else
                                {
                                    var pattern = Buzz.PatternEditorPattern as PatternCore;
                                    pattern.PlayFormPatternEditorPosition();
                                }
                            }
                            e.Handled = true;
                        }
                    }
                }

                if (Keyboard.Modifiers == ModifierKeys.Control)
                {
                    if (Buzz.ActiveView != BuzzView.SongInfoView && Buzz.ActiveView != BuzzView.WaveTableView)
                    {
                        if (e.Key == Key.C)
                        {
                            Buzz.ExecuteCommand(BuzzCommand.Copy);
                            e.Handled = true;
                        }
                        else if (e.Key == Key.X)
                        {
                            Buzz.ExecuteCommand(BuzzCommand.Cut);
                            e.Handled = true;
                        }
                        else if (e.Key == Key.V)
                        {
                            Buzz.ExecuteCommand(BuzzCommand.Paste);
                            e.Handled = true;
                        }
                        else if (e.Key == Key.Z)
                        {
                            Buzz.ExecuteCommand(BuzzCommand.Undo);
                            e.Handled = true;
                        }
                    }
                    
                    if (e.Key == Key.Y)
                    {
                        Buzz.ExecuteCommand(BuzzCommand.Redo);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.S)
                    {
                        Buzz.ExecuteCommand(BuzzCommand.SaveFile);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.N)
                    {
                        Buzz.ExecuteCommand(BuzzCommand.NewFile);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.O)
                    {
                        Buzz.ExecuteCommand(BuzzCommand.OpenFile);
                        e.Handled = true;
                    }
                }

                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    if (e.Key == Key.S)
                    {
                        Buzz.ExecuteCommand(BuzzCommand.SaveFileAs);
                        e.Handled = true;
                    }
                }
            };
        }

        private bool CloseReBuzz()
        {
            if (Buzz.Modified)
            {
                var song = Buzz.Song;
                var result = Utils.MessageBox("Save changes to " + (song.SongName == null ? "Untitled" : song.SongName), "ReBuzz", MessageBoxButton.YesNoCancel);
                if (result == MessageBoxResult.Yes)
                {
                    Buzz.SaveSongFile(song.SongName);
                }
                else if (result == MessageBoxResult.Cancel)
                {   
                    return false;
                }
            }
            Utils.SaveWindowStateToRegistry(this, registryEx, "MainWindowWP");
            Utils.SaveWindowStateToRegistry(debugWindow, registryEx, "DebugWindowWP");
            Utils.SaveWindowStateToRegistry(keyboardWindow, registryEx, "PianoKeyboardWP");

            debugWindow.CloseWindow();

            Buzz.Playing = false;
            
            reBuzzCoreInitialization.ShutDownReBuzzEngine();

            ShutDownSequenceEditor(seqenceEditor);

            ToolBarVM.Song = null;
            ToolBarVM.Buzz = null;

            Buzz.PropertyChanged -= Buzz_PropertyChanged;
            Global.GeneralSettings.PropertyChanged -= GeneralSettings_PropertyChanged;

            Buzz.Release();

            return true;
        }

        private static void ShutDownSequenceEditor(SequenceEditor sequenceEditor)
        {
            sequenceEditor.Song = null;
            sequenceEditor.Release();
        }

        private void CreateSequenceView(ISong song)
        {
            if (ModernSequenceEditor != null)
            {
                ModernSequenceEditor.SizeChanged -= ModernSequenceEditorHorizontal_SizeChanged;
                ModernSequenceEditor.Song = null;
                ModernSequenceEditor.Release();
            }
            if (ModernSequenceEditorHorizontal != null)
            {
                ModernSequenceEditorHorizontal.SizeChanged -= ModernSequenceEditorHorizontal_SizeChanged;
                ModernSequenceEditorHorizontal.Song = null;
                ModernSequenceEditorHorizontal.Release();
            }

            if (Global.GeneralSettings.SequenceView == SequenceEditorType.ModernVertical)
            {
                ModernSequenceEditor = new WDE.ModernSequenceEditor.SequenceEditor(Buzz, Utils.GetBuzzThemeResources(Buzz.Theme.SequenceEditor.Source, buzzPath), true);
                borderSequenceEditor.Child = ModernSequenceEditor;
                ModernSequenceEditor.SizeChanged += ModernSequenceEditorHorizontal_SizeChanged;

                ModernSequenceEditor.Song = song;
                ModernSequenceEditor.SetVisibility(true);
                ModernSequenceEditor.MinHeight = 400;
                ModernSequenceEditor.MinWidth = 600;
                ModernSequenceEditor.Foreground = new SolidColorBrush(Global.Buzz.ThemeColors["SE Text"]);
            }
            else
            {
                ModernSequenceEditorHorizontal = new WDE.ModernSequenceEditorHorizontal.SequenceEditor(Buzz, Utils.GetBuzzThemeResources(Buzz.Theme.SequenceEditor.Source, buzzPath), true);
                borderSequenceEditor.Child = ModernSequenceEditorHorizontal;
                ModernSequenceEditorHorizontal.SizeChanged += ModernSequenceEditorHorizontal_SizeChanged;

                ModernSequenceEditorHorizontal.Song = song;
                ModernSequenceEditorHorizontal.SetVisibility(true);
                ModernSequenceEditorHorizontal.MinHeight = 400;
                ModernSequenceEditorHorizontal.MinWidth = 600;
                ModernSequenceEditorHorizontal.Foreground = new SolidColorBrush(Global.Buzz.ThemeColors["SE Text"]);
            }
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            BuzzGUI.Common.ContextMenuDpiBehavior.UpdateDpi(mainGrid);
        }

        private void ModernSequenceEditorHorizontal_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ResizeModernSequenceEditor();
        }

        private void ParseArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1; i < args.Length; i++)
            {
                if (File.Exists(args[i]))
                {
                    // Open after all has been initialized
                    Application.Current.Dispatcher.BeginInvoke(() =>
                    {
                        Buzz.OpenSongFile(args[i]);
                    });
                    break;
                }
            }
        }

        private void GeneralSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "WPFIdealFontMetrics")
            {
                if (Global.GeneralSettings.WPFIdealFontMetrics)
                {
                    TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
                }
                else
                {
                    TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
                }
            }
            else if (e.PropertyName == "SequenceView")
            {
                CreateSequenceView(Buzz.Song);
            }
            else if (e.PropertyName == "DpiScaling")
            {
                BuzzGUI.Common.ContextMenuDpiBehavior.UpdateDpi(mainGrid);
            }
        }

        private void Buzz_FileEvent(FileEventType type, string text, object o)
        {
            if (type == FileEventType.StatusUpdate)
            {
                statusWindow?.UpdateText(text);
                Utils.AllowUIToUpdate();
            }
            else if (type == FileEventType.Close)
            {
                var machines = (IEnumerable<MachineCore>)o;

                if (machines != null)
                {
                    foreach (MachineCore machine in machines)
                    {
                        var mt = MachineView.Machines.FirstOrDefault(mc => mc.Machine == machine);
                        if (mt != null)
                        {
                            mt.IsSelected = true;
                        }
                    }
                }
                statusWindow?.CloseWindow();
                Buzz.FileEvent -= Buzz_FileEvent;

                // Opening a song replaces the tracks and the pattern editor, which can leave the
                // keyboard focus nowhere useful. Give it back once the new ones are laid out.
                Dispatcher.BeginInvoke(new Action(FocusEditorInActiveView), System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        private void ResizeModernSequenceEditor()
        {
            if (ModernSequenceEditor != null)
            {
                double h = mainGrid.ActualHeight - mainGrid.RowDefinitions[0].ActualHeight - mainGrid.RowDefinitions[2].ActualHeight;
                if (h != ModernSequenceEditor.ActualHeight)
                    ModernSequenceEditor.Height = h;
            }
            else if (ModernSequenceEditorHorizontal != null)
            {
                double h = mainGrid.ActualHeight - mainGrid.RowDefinitions[0].ActualHeight - mainGrid.RowDefinitions[2].ActualHeight;
                if (h != ModernSequenceEditorHorizontal.ActualHeight)
                    ModernSequenceEditorHorizontal.Height = h;
            }
        }

        private void CreateThemedGUI()
        {
            if (EditorView != null)
            {
                EditorView.SetEditorControl(null);
            }

            Buzz.ThemeColors = Utils.GetThemeColors(buzzPath);
            var song = Buzz.Song;

            // Main Window
            var rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.MainWindow.Source, buzzPath);
            this.Style = rd["ThemeWindowStyle"] as Style;
            this.Resources.MergedDictionaries.Clear();
            this.Resources.MergedDictionaries.Add(rd);

            // Machine View
            borderMachineView.Child = null;
            if (MachineView != null)
            {
                MachineView.MachineGraph = null;
                MachineView.Release();

            }
            rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.MachineView.Source, buzzPath);
            MachineView = new MachineView(Buzz, rd);
            MachineView.MachineGraph = song;
            MachineView.Foreground = new SolidColorBrush(Global.Buzz.ThemeColors["MV Text"]);
            borderMachineView.Child = MachineView;

            MachineView.Loaded += (s, e) =>
            {
                // Hack to force MachineView to update
                MachineView.Visibility = Visibility.Visible;
                this.Width--;
                this.Width++;
            };

            // Wavetable
            if (WavetableVM != null)
            {
                borderWavetable.Child = null;
                WavetableVM.Wavetable = null;
            }
            if (WavetableControl != null)
            {
                WavetableControl.DataContext = null;
            }
            WavetableVM = new WavetableVM();
            WavetableControl = Utils.GetUserControlXAML<UserControl>(Buzz.Theme.WavetableView.Source, buzzPath);
            WavetableControl.DataContext = WavetableVM;
            WavetableVM.Wavetable = song.Wavetable;

            // Info view
            InfoView = new InfoView(Buzz);
            rd = Utils.GetUserControlXAML<ResourceDictionary>(Buzz.Theme.InfoView.Source, buzzPath);
            InfoView.Resources.MergedDictionaries.Add(rd);
            borderInfo.Child = InfoView;

            // Editor view
            if (seqenceEditor != null)
            {
                seqenceEditor.Song = null;
                seqenceEditor.Release();
            }
            var res = Utils.GetBuzzThemeResources(Buzz.Theme.SequenceEditor.Source, buzzPath);
            seqenceEditor = new SequenceEditor(Buzz, res);
            seqenceEditor.SetVisibility(true);
            EditorView.SequenceEditor = seqenceEditor;
            borderEditor.Child = EditorView;

            // Load ToolBar
            if (ToolBarControl != null)
            {
                mainGrid.Children.Remove(ToolBarControl);

                // ToDo: something is not released?
                //ToolBarVM.Buzz = null;
                //ToolBarVM.Song = null;
            }

            ToolBarVM = new ToolBarVM();
            ToolBarVM.Buzz = Buzz;
            ToolBarVM.Song = song;
            ToolBarControl = Utils.GetUserControlXAML<UserControl>(Buzz.Theme.ToolBar.Source, buzzPath);
            ToolBarControl.DataContext = ToolBarVM;
            mainGrid.Children.Add(ToolBarControl);
            Grid.SetRow(ToolBarControl, 0);

            // All set up
            seqenceEditor.Song = song;
            CreateSequenceView(song);

            UpdateTitle();
            SetStatusBarText("Ready!", 0);
        }

        private void Buzz_PatternEditorActivated()
        {
            if (Buzz.ActiveView != BuzzView.PatternView)
            {
                Buzz.ActiveView = BuzzView.PatternView;
            }

            EditorView.PatternEditorActivated();
        }

        private void Buzz_SequenceEditorActivated()
        {
            seqenceEditor.Focus();
        }

        private void UpdateTitle()
        {
            string currentView = "[Machines]";
            if (Buzz.ActiveView == BuzzView.SongInfoView)
                currentView = "[Info]";
            else if (Buzz.ActiveView == BuzzView.PatternView)
                currentView = "[Patterns]";
            else if (Buzz.ActiveView == BuzzView.SequenceView)
                currentView = "[Sequences]";
            else if (Buzz.ActiveView == BuzzView.WaveTableView)
                currentView = "[Wavetable]";

            this.Title = (Buzz.SongCore.SongName == null ? "Untitled" : Buzz.SongCore.SongName) + (Buzz.Modified == true ? "*" : "") + " | " + "ReBuzz Digital Audio Workstation | " + currentView;
        }

        internal void SetStatusBarText(string text, int item)
        {
            if (item == 0)
            {
                StatusBarItem1 = text;
            }
            else
            {
                StatusBarItem2 = text;
            }
        }

        private void Buzz_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "IsCPUMonitorWindowVisible")
            {
                MachineView.IsCPUMonitorVisible = Buzz.IsCPUMonitorWindowVisible;
            }
            else if (e.PropertyName == "ActiveView")
            {
                ChangeActiveview();
            }
        }

        private void FocusEditorInActiveView()
        {
            if (Buzz.ActiveView == BuzzView.PatternView)
            {
                if (Buzz.NewSequenceEditorActivate)
                    EditorView?.FocusSequenceEditor();
                else
                    EditorView?.FocusEditor();
            }
            else if (Buzz.ActiveView == BuzzView.SequenceView)
            {
                if (Global.GeneralSettings.SequenceView == SequenceEditorType.ModernVertical)
                    ModernSequenceEditor?.Focus();
                else
                    ModernSequenceEditorHorizontal?.Focus();
            }
        }

        private void ChangeActiveview()
        {
            borderEditor.Visibility = borderMachineView.Visibility = borderSequenceEditor.Visibility =
                borderWavetable.Visibility = borderInfo.Visibility = Visibility.Collapsed;

            foreach (var rd in contentGrid.RowDefinitions)
            {
                rd.Height = GridLength.Auto;
            }

            switch (Buzz.ActiveView)
            {
                case BuzzView.PatternView:
                    borderEditor.Visibility = Visibility.Visible;
                    contentGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                    borderEditor.Focus();

                    // Force draw to that editor can get keyboard focus
                    Utils.Refresh(this);

                    FocusEditorInActiveView();
                    break;
                case BuzzView.MachineView:
                    borderMachineView.Visibility = Visibility.Visible;
                    // Main Grid behaves strange if row height is not "star"
                    contentGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
                    borderMachineView.Focus();
                    MachineView.Focus();
                    break;
                case BuzzView.SequenceView:
                    borderSequenceEditor.Visibility = Visibility.Visible;
                    borderSequenceEditor.Focus();
                    FocusEditorInActiveView();
                    break;
                case BuzzView.WaveTableView:
                    // WT is a special case...
                    borderWavetable.Child = WavetableControl;
                    contentGrid.RowDefinitions[3].Height = new GridLength(1, GridUnitType.Star);
                    borderWavetable.Visibility = Visibility.Visible;
                    borderWavetable.Focus();
                    WavetableControl.Focus();
                    break;
                case BuzzView.SongInfoView:
                    contentGrid.RowDefinitions[4].Height = new GridLength(1, GridUnitType.Star);
                    borderInfo.Visibility = Visibility.Visible;
                    borderInfo.Focus();
                    InfoView.Focus();
                    break;
            }
        }

        internal UserControl GetActiveView()
        {
            switch (Buzz.ActiveView)
            {
                case BuzzView.PatternView:
                    return seqenceEditor;
                case BuzzView.MachineView:
                    return MachineView;
                case BuzzView.SequenceView:
                    if (Global.GeneralSettings.SequenceView == SequenceEditorType.ModernVertical)
                        return ModernSequenceEditor;
                    else
                        return ModernSequenceEditorHorizontal;
                case BuzzView.WaveTableView:
                    return WavetableControl;
                case BuzzView.SongInfoView:
                    return InfoView;
                default:
                    return null;
            }
        }

        internal IActionStack GetActiveActionStack()
        {
            var view = GetActiveView();
            if (view != null)
                return view as IActionStack;
            else
                return null;
        }
    }
}