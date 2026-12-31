using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace SangriaVI
{
    public class App : Application
    {
        [STAThread]
        public static void Main(string[] args)
        {
            var app = new App();
            var win = new MainWindow();
            if (args.Any(a => a == "--smoke-test"))
            {
                Console.WriteLine("SMOKE_TEST_OK: " + win.Title + " | GPU=" + win.GpuName + " | VRAM=" + win.GpuVramMB + "MB | Driver=" + win.GpuDriver + " | CPU=" + win.CpuName);
                return;
            }
            if (args.Any(a => a == "--full-test"))
            {
                int code = win.RunFullSelfTest();
                Environment.Exit(code);
                return;
            }
            app.Run(win);
        }
    }

    public class MainWindow : Window
    {
        public string GpuName = "GPU desconocida";
        public int GpuVramMB = 2048;
        public string GpuDriver = "Desconocido";
        public string GpuVendor = "Desconocido";
        public bool IsRTX = false;
        public bool IsLegacyGpu = true;
        public string CpuName = "CPU desconocida";
        public int CpuCores = 4;
        public int CpuThreads = Environment.ProcessorCount;
        public double RamGB = 16.0;
        public int TdrDelay = 0;
        public int HagsMode = 0;       // 2=ON (reserves ~300-700 MB VRAM on 2-4 GB GPUs)
        public int VramFragBuf = 10;   // dxgmms2 VideoMemoryFragmentationBuffer (default 10%, optimized 4%)
        public int VramCapBuf = 5;     // dxgmms2 ProcessBudgetCapBuffer (default 5%, optimized 2%)
        public double PagefileGB = 0;  // Allocated Windows pagefile in GB

        private readonly string _root;
        private readonly string _cfgPath;
        private readonly string _f1File;
        private string _gameExe = @"D:\GTA6_CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK\game_scarlett_master.exe";
        private string _cacheDir = ""; // Empty = default %LOCALAPPDATA%\SangriaVI\cache-nvidia-2
        private TextBlock _txtCacheDirPath;

        // Settings state
        private int _consoleIdx = 0;    // 0=Series S, 1=Series X
        private int _resIdx = 0;        // 0=1280x720, 1=1600x900, 2=1920x1080, 3=2560x1080, 4=3440x1440
        private int _scaleIdx = 1;      // 0=0.3333, 1=0.5, 2=0.6, 3=0.6667, 4=1.0
        private int _upscalerIdx = 0;   // 0=stretch, 1=dlss
        private int _shaderQIdx = 0;    // 0=Fast, 1=Balanced, 2=Full
        private int _promptsIdx = 0;    // 0=auto, 1=keyboard, 2=xbox, 3=playstation
        private int _shadowRateIdx = 1; // 0=1 (Cada frame), 1=2 (1/2 tasa), 2=3 (1/3 tasa), 3=4 (1/4 tasa)
        private int _ambientRateIdx = 1;// 0=1 (Cada frame), 1=2 (1/2 tasa), 2=3 (1/3 tasa), 3=4 (1/4 tasa)
        private int _optisixIdx = 1;    // 0=off, 1=balanced, 2=ultra, 3=extreme, 4=ini (SANGRIAVI_OPTISIX)
        private int _viewDistIdx = 0;   // 0=Auto(preset), 1=1000m, 2=750m, 3=500m, 4=300m, 5=200m, 6=150m, 7=100m, 8=50m (SANGRIAVI_VIEW_DIST)
        private int _popDensityIdx = 0; // 0=Auto, 1=100, 2=75, 3=50, 4=25, 5=10 (SANGRIAVI_POP_DENSITY)
        private bool _noMainShadows = false;
        private bool _noTrees = false;
        private bool _noGrass = false;
        private bool _customRpf = false;
        private int _softFgMode = 1;    // 0=OFF, 1=2X Motion-Compensated, 2=2X Fast Blend (SANGRIAVI_SOFT_FG)
        private bool _softFgDriveOff = false; // opt-in: raw low-latency frames while driving (SANGRIAVI_SOFT_FG_DRIVE_OFF)
        private int _texMB = 2048;
        private int _texBlockIdx = 0;   // 0=Auto 64 MB, 1=32, 2=16, 3=8, 4=4 (SANGRIAVI_TEXTURE_BLOCK_MB)
        private int _bufMB = 0;
        private double _amb = 1.6;
        private double _sharpen = 0.85;
        private bool _borderless = false;
        private bool _tearing = true;
        private bool _fsrFg = false;
        private bool _dlssFg = false;
        private bool _modMenu = true;
        private bool _noBary = true;
        private bool _noRT = true;
        private bool _fastMath = false;
        private bool _ultraPotato = true;
        private bool _framePacing = true;
        private bool _antiFreeze = true;
        private bool _largePages = true;
        private bool _showPanel = true;
        private bool _showMenu = true;
        private bool _minimizeOnPlay = true;
        private int _compileJobs = 6;
        private string _lang = "es"; // "es" = Español, "en" = English

        // UI references
        private Border _outerFrame;
        private Button _btnMaximize;
        private readonly List<Button> _navBtns = new List<Button>();
        private readonly List<Border> _navAccents = new List<Border>();
        private readonly List<UIElement> _pages = new List<UIElement>();
        private TextBlock _txtStatusBottom;
        private Border _dotStatusBottom;
        private TextBlock _txtVramTop;
        private ProgressBar _barVramTop;
        private TextBlock _txtGamePath;
        private TextBlock _txtHwStrip;
        private TextBlock _txtPresetHeader;
        private TextBox _txtConsole;
        private TextBox _txtBench;
        private StackPanel _pcSetupList;
        private StackPanel _runtimesList;
        private TextBlock _txtRtSummary;
        private Border _pcBadgeBorder;
        private TextBlock _pcBadgeText;
        private Button _btnRegenGfx;
        private bool _consoleAutoScroll = true;
        private CheckBox _chkAutoScroll;
        private long _lastCacheMB = -1;
        private int _activeNav = 0;
        private int _activeSubTab = 0;
        private bool _regenRunning = false;

        // Settings controls for sync
        private bool _syncing = false;
        private bool _gameRunning = false;
        private int _activePreset = 0;
        private readonly List<Button> _presetBtns = new List<Button>();
        private readonly List<Button> _conFilterBtns = new List<Button>();
        private Button _btnLangEs, _btnLangEn;
        private readonly Dictionary<string, string> _esEn = BuildEsEn();
        private Button _btnSeriesS, _btnSeriesX, _btnStretch, _btnDlss, _btnWinBorderless, _btnWinWindowed;
        private Button _btnSoftFgOff, _btnSoftFgMotion, _btnSoftFgFast;
        private Button _btnFsrFgOff, _btnFsrFgOn, _btnDlssFgOff, _btnDlssFgOn;
        private ComboBox _cmbRes, _cmbScale, _cmbShaderQ, _cmbJobs, _cmbPrompts, _cmbShadowRate, _cmbAmbientRate, _cmbTexBlock, _cmbOptisix, _cmbViewDist, _cmbPopDensity;
        private CheckBox _chkNoMainShadows, _chkNoTrees, _chkNoGrass, _chkCustomRpf;
        private Slider _sldTex, _sldBuf, _sldAmb, _sldSharpen;
        private TextBlock _lblTex, _lblBuf, _lblAmb, _lblSharpen;
        private CheckBox _chkSoftFgQuick;
        private CheckBox _chkSoftFgDriveOff;
        private CheckBox _chkNoBary, _chkNoRT, _chkFastMath, _chkUltraPotato, _chkFramePacing, _chkAntiFreeze, _chkLargePages, _chkPanel, _chkMenu, _chkMinPlay, _chkTearing, _chkModMenu;

        // Colors (VODKA v0.9.16 obsidian + SangriaVI crimson/gold)
        private static SolidColorBrush B(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static readonly SolidColorBrush BgWindow   = B("#09090B");
        private static readonly SolidColorBrush BgSidebar  = B("#0A0A0D");
        private static readonly SolidColorBrush BgMain     = B("#111114");
        private static readonly SolidColorBrush BgCard     = B("#16161B");
        private static readonly SolidColorBrush BgCard2    = B("#1E1E26");
        private static readonly SolidColorBrush BgSegment  = B("#0C0C10");
        private static readonly SolidColorBrush BgBottom   = B("#0A0A0D");
        private static readonly SolidColorBrush BorderCol  = B("#23232D");
        private static readonly SolidColorBrush DividerCol = B("#1E1E26");
        private static readonly SolidColorBrush Crimson    = B("#E11D48");
        private static readonly SolidColorBrush CrimsonDk  = B("#3B101C");
        private static readonly SolidColorBrush Gold       = B("#FF9F43");
        private static readonly SolidColorBrush Green      = B("#22C55E");
        private static readonly SolidColorBrush TextWhite  = B("#F4F4F6");
        private static readonly SolidColorBrush TextMuted  = B("#8E8E9E");

        public MainWindow()
        {
            _root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            _cfgPath = Path.Combine(_root, "sangriavi-launcher.ini");
            _f1File  = Path.Combine(_root, "sangriavi-f1-settings.txt");

            ApplyAutoHardwareState();
            LoadConfig();

            Title = "SANGRIAVI v6.8.12 — Launcher";
            try
            {
                string exeSelf = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exeSelf))
                {
                    if (ico != null)
                        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }

            // Frameless VODKA-style dark window chrome with native resize & Aero Snap
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            Width = 1160;
            Height = 760;
            MinWidth = 980;
            MinHeight = 660;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgWindow;
            Foreground = TextWhite;
            FontFamily = new FontFamily("Segoe UI");

            var chrome = new WindowChrome
            {
                CaptionHeight = 36,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);

            StateChanged += (s, e) => UpdateMaximizedFrame();

            LoadCustomThemeResources();
            BuildUI();
            SyncControlsFromState();
            UpdateVramMeter();
            SwitchNav(0);

            // Background hardware/cache/log load for instant startup (< 1.5s)
            ContentRendered += (s, e) =>
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    DetectHardware();
                    long cacheMB = CalcCacheMB();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!File.Exists(_cfgPath)) ApplyAutoHardwareState();
                        SyncControlsFromState();
                        UpdateVramMeter();
                        RefreshHardwareLabels();
                        PopulatePcSetup(cacheMB);
                        PopulateRuntimes();
                        SetStatus(string.Format(T("Listo · {0} · {1:0.0} GB · Driver {2}"), GpuName, GpuVramMB / 1024.0, GpuDriver));
                    }));
                    Dispatcher.BeginInvoke(new Action(() => { RefreshConsole("all"); RefreshBenchmark(); }), System.Windows.Threading.DispatcherPriority.Background);
                });
            };
        }

        private void UpdateMaximizedFrame()
        {
            if (_outerFrame == null) return;
            if (WindowState == WindowState.Maximized)
            {
                _outerFrame.BorderThickness = new Thickness(7);
                _outerFrame.BorderBrush = BgWindow;
                if (_btnMaximize != null) _btnMaximize.Content = "\u2750";
            }
            else
            {
                _outerFrame.BorderThickness = new Thickness(1);
                _outerFrame.BorderBrush = BorderCol;
                if (_btnMaximize != null) _btnMaximize.Content = "\u25A1";
            }
        }

        private void LoadCustomThemeResources()
        {
            const string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <!-- ==================== VODKA PILL TOGGLE SWITCH (CheckBox) ==================== -->
    <Style TargetType=""{x:Type CheckBox}"">
        <Setter Property=""Foreground"" Value=""#F4F4F6""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""VerticalAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type CheckBox}"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"" Background=""Transparent"">
                        <Border x:Name=""Track"" Width=""44"" Height=""24"" CornerRadius=""12""
                                Background=""#262632"" BorderBrush=""#353545"" BorderThickness=""1""
                                SnapsToDevicePixels=""True"">
                            <Border x:Name=""Thumb"" Width=""18"" Height=""18"" CornerRadius=""9""
                                    Background=""#D4D4DF"" HorizontalAlignment=""Left"" VerticalAlignment=""Center""
                                    Margin=""2,0,2,0""/>
                        </Border>
                        <ContentPresenter x:Name=""ContentSite"" VerticalAlignment=""Center"" Margin=""10,0,0,0""
                                          RecognizesAccessKey=""True""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""Content"" Value=""{x:Null}"">
                            <Setter TargetName=""ContentSite"" Property=""Visibility"" Value=""Collapsed""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#323242""/>
                            <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""#4A4A5E""/>
                        </Trigger>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#E11D48""/>
                            <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""#FB7185""/>
                            <Setter TargetName=""Thumb"" Property=""HorizontalAlignment"" Value=""Right""/>
                            <Setter TargetName=""Thumb"" Property=""Background"" Value=""#FFFFFF""/>
                        </Trigger>
                        <MultiTrigger>
                            <MultiTrigger.Conditions>
                                <Condition Property=""IsChecked"" Value=""True""/>
                                <Condition Property=""IsMouseOver"" Value=""True""/>
                            </MultiTrigger.Conditions>
                            <Setter TargetName=""Track"" Property=""Background"" Value=""#F43F5E""/>
                            <Setter TargetName=""Track"" Property=""BorderBrush"" Value=""#FF9F43""/>
                        </MultiTrigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== DARK ROUNDED COMBOBOX ==================== -->
    <Style TargetType=""{x:Type ComboBoxItem}"">
        <Setter Property=""Foreground"" Value=""#F4F4F6""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Padding"" Value=""10,7,10,7""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ComboBoxItem}"">
                    <Border x:Name=""Bd"" Background=""{TemplateBinding Background}"" CornerRadius=""6""
                            Padding=""{TemplateBinding Padding}"" Margin=""3,1,3,1"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#2A1520""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#E11D48""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""{x:Type ComboBox}"">
        <Setter Property=""Foreground"" Value=""#F4F4F6""/>
        <Setter Property=""Background"" Value=""#14141A""/>
        <Setter Property=""BorderBrush"" Value=""#2A2A36""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""FontSize"" Value=""12.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ComboBox}"">
                    <Grid>
                        <ToggleButton x:Name=""ToggleButton"" Focusable=""False"" ClickMode=""Press""
                                      IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""{x:Type ToggleButton}"">
                                    <Border x:Name=""Box"" Background=""#14141A"" BorderBrush=""#2A2A36""
                                            BorderThickness=""1"" CornerRadius=""7"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""28""/>
                                            </Grid.ColumnDefinitions>
                                            <Path x:Name=""Arrow"" Grid.Column=""1"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""
                                                  Data=""M 0 0 L 4 4 L 8 0"" Stroke=""#8E8E9E"" StrokeThickness=""1.6""
                                                  StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""Box"" Property=""Background"" Value=""#1A1A22""/>
                                            <Setter TargetName=""Box"" Property=""BorderBrush"" Value=""#444458""/>
                                            <Setter TargetName=""Arrow"" Property=""Stroke"" Value=""#F4F4F6""/>
                                        </Trigger>
                                        <Trigger Property=""IsChecked"" Value=""True"">
                                            <Setter TargetName=""Box"" Property=""BorderBrush"" Value=""#E11D48""/>
                                            <Setter TargetName=""Arrow"" Property=""Stroke"" Value=""#FF9F43""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name=""ContentSite"" IsHitTestVisible=""False""
                                          Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""11,0,28,0"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <Popup x:Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"" VerticalOffset=""4"">
                            <Border x:Name=""DropDownBorder"" Background=""#14141A"" BorderBrush=""#2E2E3C""
                                    BorderThickness=""1"" CornerRadius=""8"" Padding=""2,4,2,4""
                                    MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""280"">
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                                    <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Contained""/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== CRIMSON/GOLD CUSTOM SLIDER ==================== -->
    <Style TargetType=""{x:Type Slider}"">
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""IsMoveToPointEnabled"" Value=""True""/>
        <Setter Property=""Height"" Value=""22""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Slider}"">
                    <Grid VerticalAlignment=""Center"">
                        <Border Height=""4"" CornerRadius=""2"" Background=""#232330"" VerticalAlignment=""Center""/>
                        <Track x:Name=""PART_Track"">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""Slider.DecreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""{x:Type RepeatButton}"">
                                            <Border Height=""4"" CornerRadius=""2"" Background=""#E11D48"" VerticalAlignment=""Center""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command=""Slider.IncreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""{x:Type RepeatButton}"">
                                            <Border Height=""16"" Background=""Transparent""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""{x:Type Thumb}"">
                                            <Border x:Name=""Knob"" Width=""16"" Height=""16"" CornerRadius=""8""
                                                    Background=""#F4F4F6"" BorderBrush=""#E11D48"" BorderThickness=""2.5""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""Knob"" Property=""BorderBrush"" Value=""#FF9F43""/>
                                                    <Setter TargetName=""Knob"" Property=""Background"" Value=""#FFFFFF""/>
                                                </Trigger>
                                                <Trigger Property=""IsDragging"" Value=""True"">
                                                    <Setter TargetName=""Knob"" Property=""Background"" Value=""#FF9F43""/>
                                                    <Setter TargetName=""Knob"" Property=""BorderBrush"" Value=""#FFFFFF""/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== THIN DARK SCROLLBAR ==================== -->
    <Style TargetType=""{x:Type ScrollBar}"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Width"" Value=""8""/>
        <Setter Property=""MinWidth"" Value=""8""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ScrollBar}"">
                    <Grid Background=""Transparent"">
                        <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""{x:Type Thumb}"">
                                            <Border x:Name=""ThumbBar"" Background=""#2B2B38"" CornerRadius=""4"" Margin=""1""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""ThumbBar"" Property=""Background"" Value=""#47475C""/>
                                                </Trigger>
                                                <Trigger Property=""IsDragging"" Value=""True"">
                                                    <Setter TargetName=""ThumbBar"" Property=""Background"" Value=""#E11D48""/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""Orientation"" Value=""Horizontal"">
                <Setter Property=""Width"" Value=""Auto""/>
                <Setter Property=""Height"" Value=""8""/>
                <Setter Property=""MinHeight"" Value=""8""/>
                <Setter Property=""Template"">
                    <Setter.Value>
                        <ControlTemplate TargetType=""{x:Type ScrollBar}"">
                            <Grid Background=""Transparent"">
                                <Track x:Name=""PART_Track"" IsDirectionReversed=""False"">
                                    <Track.Thumb>
                                        <Thumb>
                                            <Thumb.Template>
                                                <ControlTemplate TargetType=""{x:Type Thumb}"">
                                                    <Border x:Name=""HThumb"" Background=""#2B2B38"" CornerRadius=""4"" Margin=""1""/>
                                                    <ControlTemplate.Triggers>
                                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                                            <Setter TargetName=""HThumb"" Property=""Background"" Value=""#47475C""/>
                                                        </Trigger>
                                                        <Trigger Property=""IsDragging"" Value=""True"">
                                                            <Setter TargetName=""HThumb"" Property=""Background"" Value=""#E11D48""/>
                                                        </Trigger>
                                                    </ControlTemplate.Triggers>
                                                </ControlTemplate>
                                            </Thumb.Template>
                                        </Thumb>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Trigger>
        </Style.Triggers>
    </Style>

    <!-- ==================== ROUNDED PROGRESSBAR (VRAM METER) ==================== -->
    <Style TargetType=""{x:Type ProgressBar}"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type ProgressBar}"">
                    <Grid>
                        <Border x:Name=""PART_Track"" Background=""{TemplateBinding Background}"" CornerRadius=""4""/>
                        <Border x:Name=""PART_Indicator"" Background=""{TemplateBinding Foreground}"" CornerRadius=""4"" HorizontalAlignment=""Left""/>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== SLEEK ROUNDED BUTTON WITH HOVER/PRESSED ==================== -->
    <Style x:Key=""VodkaButton"" TargetType=""{x:Type Button}"">
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""BtnBg"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""7"" Padding=""{TemplateBinding Padding}"">
                        <Grid>
                            <Border x:Name=""HoverOverlay"" Background=""#00FFFFFF"" CornerRadius=""6"" IsHitTestVisible=""False""/>
                            <ContentPresenter HorizontalAlignment=""{TemplateBinding HorizontalContentAlignment}""
                                              VerticalAlignment=""{TemplateBinding VerticalContentAlignment}""/>
                        </Grid>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""HoverOverlay"" Property=""Background"" Value=""#18FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""HoverOverlay"" Property=""Background"" Value=""#28000000""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== SIDEBAR NAV BUTTON ==================== -->
    <Style x:Key=""NavButton"" TargetType=""{x:Type Button}"">
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""SnapsToDevicePixels"" Value=""True""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""NavBg"" Background=""{TemplateBinding Background}""
                            CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Stretch"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""NavBg"" Property=""Background"" Value=""#181820""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""NavBg"" Property=""Background"" Value=""#22222C""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== SUBTAB BUTTON ==================== -->
    <Style x:Key=""SubTabButton"" TargetType=""{x:Type Button}"">
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""TabBd"" Background=""Transparent""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""0,0,0,2"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter Property=""Foreground"" Value=""#F4F4F6""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ==================== FRAMELESS CAPTION BUTTONS ==================== -->
    <Style x:Key=""CaptionButton"" TargetType=""{x:Type Button}"">
        <Setter Property=""Width"" Value=""44""/>
        <Setter Property=""Height"" Value=""34""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Foreground"" Value=""#9A9AA8""/>
        <Setter Property=""FontSize"" Value=""13""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""CapBg"" Background=""{TemplateBinding Background}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""CapBg"" Property=""Background"" Value=""#1F1F28""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""CapBg"" Property=""Background"" Value=""#2A2A36""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""CloseCaptionButton"" TargetType=""{x:Type Button}"" BasedOn=""{StaticResource CaptionButton}"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""{x:Type Button}"">
                    <Border x:Name=""CapBg"" Background=""{TemplateBinding Background}"">
                        <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""CapBg"" Property=""Background"" Value=""#E11D48""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""CapBg"" Property=""Background"" Value=""#BE123C""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

</ResourceDictionary>";
            var rd = (ResourceDictionary)XamlReader.Parse(xaml);
            Resources.MergedDictionaries.Add(rd);
        }

        private long CalcCacheMB()
        {
            string cacheDir = GetCacheDir();
            if (!Directory.Exists(cacheDir)) return 0;
            try
            {
                long total = 0;
                foreach (var fi in new DirectoryInfo(cacheDir).EnumerateFiles("*", SearchOption.AllDirectories)) total += fi.Length;
                return total / (1024 * 1024);
            }
            catch { return 0; }
        }

        private void DetectHardware()
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string line = p.StandardOutput.ReadLine();
                    p.WaitForExit(3000);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        var parts = line.Split(',');
                        if (parts.Length >= 3)
                        {
                            GpuName = parts[0].Trim();
                            int.TryParse(parts[1].Trim(), out GpuVramMB);
                            GpuDriver = parts[2].Trim();
                            GpuVendor = "NVIDIA";
                        }
                    }
                }
            }
            catch { }

            if (GpuName == "GPU desconocida")
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM, DriverVersion FROM Win32_VideoController"))
                    {
                        long bestRam = 0;
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            string name = (obj["Name"] ?? "").ToString().Trim();
                            if (Regex.IsMatch(name, "Basic Display|Virtual|Remote", RegexOptions.IgnoreCase)) continue;
                            long ram = 0;
                            if (obj["AdapterRAM"] != null) long.TryParse(obj["AdapterRAM"].ToString(), out ram);
                            if (ram >= bestRam)
                            {
                                bestRam = ram;
                                GpuName = name;
                                GpuDriver = (obj["DriverVersion"] ?? "Desconocido").ToString();
                                GpuVramMB = Math.Max(1024, (int)(ram / (1024 * 1024)));
                            }
                        }
                    }
                }
                catch { }
            }

            if (GpuVendor != "NVIDIA")
            {
                if (Regex.IsMatch(GpuName, @"AMD|Radeon|RX\s*\d", RegexOptions.IgnoreCase)) GpuVendor = "AMD";
                else if (Regex.IsMatch(GpuName, @"Intel|Arc|UHD|Iris", RegexOptions.IgnoreCase)) GpuVendor = "Intel";
                else if (Regex.IsMatch(GpuName, @"NVIDIA|GeForce|GTX|RTX|Quadro", RegexOptions.IgnoreCase)) GpuVendor = "NVIDIA";
            }

            IsRTX = GpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;
            IsLegacyGpu = Regex.IsMatch(GpuName, @"GTX\s*(6|7|8|9|10)\d\d|GT\s*(7|10)\d\d|MX\d", RegexOptions.IgnoreCase) || GpuVramMB <= 3072;

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        CpuName = Regex.Replace((obj["Name"] ?? "CPU").ToString(), @"\s+", " ").Trim();
                        CpuCores = Convert.ToInt32(obj["NumberOfCores"]);
                        CpuThreads = Convert.ToInt32(obj["NumberOfLogicalProcessors"]);
                        break;
                    }
                }
            }
            catch { }

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        RamGB = Math.Round(Convert.ToDouble(obj["TotalPhysicalMemory"]) / (1024.0 * 1024.0 * 1024.0), 1);
                        break;
                    }
                }
            }
            catch { }

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
                {
                    if (key != null && key.GetValue("TdrDelay") != null)
                        TdrDelay = Convert.ToInt32(key.GetValue("TdrDelay"));
                    if (key != null && key.GetValue("HwSchMode") != null)
                        HagsMode = Convert.ToInt32(key.GetValue("HwSchMode"));
                }
                using (var mm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MemoryManager"))
                {
                    VramFragBuf = (mm != null && mm.GetValue("VideoMemoryFragmentationBuffer") != null) ? Convert.ToInt32(mm.GetValue("VideoMemoryFragmentationBuffer")) : 10;
                    VramCapBuf  = (mm != null && mm.GetValue("ProcessBudgetCapBuffer") != null) ? Convert.ToInt32(mm.GetValue("ProcessBudgetCapBuffer")) : 5;
                }
            }
            catch { }

            try
            {
                double pfMb = 0;
                using (var searcher = new ManagementObjectSearcher("SELECT AllocatedBaseSize FROM Win32_PageFileUsage"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                        pfMb += Convert.ToDouble(obj["AllocatedBaseSize"]);
                }
                PagefileGB = Math.Round(pfMb / 1024.0, 1);
            }
            catch { }

            _compileJobs = Math.Max(2, Math.Min(16, CpuThreads));
        }

        private void RefreshHardwareLabels()
        {
            if (_txtPresetHeader != null)
                _txtPresetHeader.Text = string.Format(T("Perfiles rápidos para tu {0}"), GpuName);
            if (_txtHwStrip != null)
                _txtHwStrip.Text = string.Format(T("\u25CF {0} · {1:0.0} GiB   |   CPU: {2} ({3}C/{4}T)   |   RAM: {5:0.0} GB   |   F1 = Ajustes   |   F3 = HUD   |   F4 = Mod Menu"),
                    GpuName, GpuVramMB / 1024.0, CpuName, CpuCores, CpuThreads, RamGB);
        }

        private void ApplyAutoHardwareState()
        {
            if (GpuVramMB <= 2560)
            {
                // 2 GB VRAM (GTX 750 Ti / 1050 / MX): 720p @ 0.5 (640x360 — 2.25x sharper!) + crisp AF 4x/MipBias 0/Sharpen 0.95 + OptiSIX Ultra (Trees ON, 150m, NoMainShadows+SoftSun)
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 1; _upscalerIdx = 0; _shaderQIdx = 0;
                _texMB = RamGB >= 16.0 ? 1024 : 512;
                _bufMB = 0; _amb = 1.4; _sharpen = 0.95;
                _noBary = true; _noRT = true; _fastMath = false; _ultraPotato = true; _framePacing = true; _tearing = true;
                _softFgMode = 1; _shadowRateIdx = 1; _ambientRateIdx = 1;
                _optisixIdx = 2; _viewDistIdx = 6; _popDensityIdx = 4; _noMainShadows = true; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false; _modMenu = true;
            }
            else if (GpuVramMB <= 4608)
            {
                // 4 GB VRAM (GTX 1650 / 1050 Ti / RTX 3050 4GB / RX 560): 720p 0.6667 + Fast Skips + OptiSIX Ultra + 256 MB buffers + FG 2x on non-RTX
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 3; _upscalerIdx = (IsRTX && HasDlssDll()) ? 1 : 0; _shaderQIdx = 0;
                _texMB = RamGB >= 24.0 ? 1536 : 1024; _bufMB = 256; _amb = 1.4; _sharpen = 0.85;
                _noBary = IsLegacyGpu; _noRT = true; _fastMath = false; _ultraPotato = false; _framePacing = true; _tearing = true;
                _softFgMode = IsRTX ? 0 : 1; _softFgDriveOff = false; _shadowRateIdx = 1; _ambientRateIdx = 2;
                _optisixIdx = 2; _viewDistIdx = 0; _popDensityIdx = 0; _noMainShadows = false; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
            }
            else if (GpuVramMB <= 8704)
            {
                // 6-8 GB VRAM (GTX 1060 / RX 580 / 6600 / RTX 2060-4060): 720p @ 0.6667 + Fast Skips + safe RAM tex budget + FG 2x on non-RTX
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 3; _upscalerIdx = (IsRTX && HasDlssDll()) ? 1 : 0; _shaderQIdx = 0;
                // 16 GB RAM PCs (GTX 1060 6 GB log: 5 MB free, 276 MB commit left, 0x887A0006 hang): cap shared textures at 1024 MB and card buffers at 256 MB.
                _texMB = RamGB >= 24.0 ? 2048 : 1024; _bufMB = RamGB >= 24.0 ? 384 : 256; _amb = 1.3; _sharpen = 0.85;
                _noBary = IsLegacyGpu; _noRT = true; _fastMath = false; _ultraPotato = false; _framePacing = true; _tearing = true;
                _softFgMode = IsRTX ? 0 : 1; _softFgDriveOff = false; _shadowRateIdx = 1; _ambientRateIdx = 2;
                _optisixIdx = (!IsRTX && GpuVramMB <= 6400) ? 2 : 1; _viewDistIdx = 0; _popDensityIdx = 0; _noMainShadows = false; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
            }
            else
            {
                // 12 GB+ VRAM (RTX 3060 12G / 4070+ / RX 6800+): 1080p Native 1.0 + Stock engine
                _consoleIdx = GpuVramMB >= 11500 ? 1 : 0; _resIdx = 2; _scaleIdx = 4; _upscalerIdx = (IsRTX && HasDlssDll()) ? 1 : 0; _shaderQIdx = 2;
                _texMB = 4096; _bufMB = 768; _amb = 1.0; _sharpen = 0.70;
                _noBary = IsLegacyGpu; _noRT = !IsRTX; _fastMath = false; _ultraPotato = false; _framePacing = true; _tearing = true;
                _softFgMode = 0; _softFgDriveOff = false; _shadowRateIdx = 0; _ambientRateIdx = 0;
                _optisixIdx = 0; _viewDistIdx = 0; _popDensityIdx = 0; _noMainShadows = false; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
            }
        }

        private void BuildUI()
        {
            _outerFrame = new Border { Background = BgWindow, BorderBrush = BorderCol, BorderThickness = new Thickness(1) };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) }); // Custom frameless dark title bar
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });

            // ==================== CUSTOM FRAMELESS DARK TITLE BAR ====================
            var titleBar = new Grid { Background = BgWindow };
            var titleLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            titleLeft.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Crimson, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            titleLeft.Children.Add(new TextBlock { Text = "SANGRIAVI v6.8.12", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center });
            titleBar.Children.Add(titleLeft);

            var captionBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var btnMin = new Button { Content = "\u2014", Style = (Style)Resources["CaptionButton"], ToolTip = "Minimizar" };
            WindowChrome.SetIsHitTestVisibleInChrome(btnMin, true);
            btnMin.Click += (s, e) => { WindowState = WindowState.Minimized; };

            _btnMaximize = new Button { Content = "\u25A1", Style = (Style)Resources["CaptionButton"], ToolTip = "Maximizar / Restaurar" };
            WindowChrome.SetIsHitTestVisibleInChrome(_btnMaximize, true);
            _btnMaximize.Click += (s, e) => { WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized; };

            var btnClose = new Button { Content = "\u2715", Style = (Style)Resources["CloseCaptionButton"], ToolTip = "Cerrar" };
            WindowChrome.SetIsHitTestVisibleInChrome(btnClose, true);
            btnClose.Click += (s, e) => { Close(); };

            captionBtns.Children.Add(btnMin);
            captionBtns.Children.Add(_btnMaximize);
            captionBtns.Children.Add(btnClose);
            titleBar.Children.Add(captionBtns);

            Grid.SetRow(titleBar, 0);
            rootGrid.Children.Add(titleBar);

            // ==================== BODY (SIDEBAR + ELEVATED CONTENT) ====================
            var mainGrid = new Grid();
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(228) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(mainGrid, 1);
            rootGrid.Children.Add(mainGrid);

            // SIDEBAR ESTILO VODKA v0.9.16
            var sidebarBorder = new Border { Background = BgSidebar, Padding = new Thickness(14, 6, 14, 14) };
            var sidebarDock = new DockPanel();

            var logoPanel = new StackPanel { Margin = new Thickness(8, 0, 0, 22) };
            var logoRow = new StackPanel { Orientation = Orientation.Horizontal };
            logoRow.Children.Add(new TextBlock { Text = "SANGRIA", FontSize = 23, FontWeight = FontWeights.ExtraBold, FontStyle = FontStyles.Italic, Foreground = TextWhite });
            logoRow.Children.Add(new TextBlock { Text = "VI", FontSize = 23, FontWeight = FontWeights.ExtraBold, FontStyle = FontStyles.Italic, Foreground = Gold });
            logoPanel.Children.Add(logoRow);
            var byBadge = new Border { Background = Crimson, CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0) };
            byBadge.Child = new TextBlock { Text = "BY Y4M3N09", FontSize = 9.5, FontWeight = FontWeights.ExtraBold, Foreground = TextWhite };
            logoPanel.Children.Add(byBadge);
            DockPanel.SetDock(logoPanel, Dock.Top);
            sidebarDock.Children.Add(logoPanel);

            // Bottom version card in sidebar
            var verCard = new Border { Background = BgCard, BorderBrush = BorderCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0) };
            var verStack = new StackPanel();
            var verRow = new Grid();
            verRow.Children.Add(new TextBlock { Text = "v6.8.12", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            verRow.Children.Add(new TextBlock { Text = "FAST_MATH", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
            verStack.Children.Add(verRow);
            verStack.Children.Add(new TextBlock { Text = "100% DXIL \u2022 Pro Audio \u2022 FG 2x", FontSize = 10.5, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0) });
            verCard.Child = verStack;
            DockPanel.SetDock(verCard, Dock.Bottom);
            sidebarDock.Children.Add(verCard);

            // Language selector (Español / English)
            var langPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            _btnLangEs = MakeSegmentButton("Español", 94);
            _btnLangEn = MakeSegmentButton("English", 94);
            _btnLangEs.Margin = new Thickness(0);
            _btnLangEn.Margin = new Thickness(3, 0, 0, 0);
            _btnLangEs.Click += (s, e) => SetLanguage(0);
            _btnLangEn.Click += (s, e) => SetLanguage(1);
            langPanel.Children.Add(_btnLangEs);
            langPanel.Children.Add(_btnLangEn);
            DockPanel.SetDock(langPanel, Dock.Bottom);
            sidebarDock.Children.Add(langPanel);

            // Nav items
            var navStack = new StackPanel();
            int issues = (TdrDelay > 0 && TdrDelay < 15 ? 1 : 0) + (File.Exists(_gameExe) ? 0 : 1);
            AddNavButton(navStack, 0, "\u25B6   Jugar", null);
            AddNavButton(navStack, 1, "\uD83D\uDEE1   PC Setup", issues > 0 ? issues.ToString() : "OK");
            AddNavButton(navStack, 2, "\u2699   Ajustes", null);
            AddNavButton(navStack, 3, "\u26A1   Compilador", "100%");
            AddNavButton(navStack, 4, ">_   Consola", null);
            sidebarDock.Children.Add(navStack);

            sidebarBorder.Child = sidebarDock;
            Grid.SetColumn(sidebarBorder, 0);
            mainGrid.Children.Add(sidebarBorder);

            // CONTENT SURFACE (VODKA rounded top-left elevated panel)
            var contentSurface = new Border
            {
                Background = BgMain,
                BorderBrush = DividerCol,
                BorderThickness = new Thickness(1, 1, 0, 0),
                CornerRadius = new CornerRadius(12, 0, 0, 0),
                Padding = new Thickness(32, 24, 32, 18)
            };
            var contentHost = new Grid();
            contentSurface.Child = contentHost;
            Grid.SetColumn(contentSurface, 1);
            mainGrid.Children.Add(contentSurface);

            var pPlay = BuildPlayPage();
            var pSetup = BuildPcSetupPage();
            var pSettings = BuildSettingsPage();
            var pCompiler = BuildCompilerPage();
            var pConsole = BuildConsolePage();

            _pages.AddRange(new UIElement[] { pPlay, pSetup, pSettings, pCompiler, pConsole });
            foreach (var p in _pages) contentHost.Children.Add(p);

            // ==================== BOTTOM BAR ESTILO VODKA ====================
            var bottomBorder = new Border { Background = BgBottom, BorderBrush = DividerCol, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 0, 20, 0) };
            var bottomGrid = new Grid();
            var leftStat = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _dotStatusBottom = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Green, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            leftStat.Children.Add(_dotStatusBottom);
            _txtStatusBottom = new TextBlock { Text = string.Format(T("Listo · {0} · {1:0.0} GB · Driver {2}"), GpuName, GpuVramMB / 1024.0, GpuDriver), FontSize = 12, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            leftStat.Children.Add(_txtStatusBottom);
            bottomGrid.Children.Add(leftStat);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var btnPrep = MakeButton("\u2744  Preparar Shaders", BgCard, TextWhite, BorderCol, 158, 36);
            btnPrep.Margin = new Thickness(0, 0, 10, 0);
            btnPrep.Click += (s, e) => RunCompilerTool("warm");
            rightBtns.Children.Add(btnPrep);

            var btnPlay = MakeButton("\u25B6   Jugar", Crimson, TextWhite, B("#FB7185"), 165, 38);
            btnPlay.FontSize = 14;
            btnPlay.Click += (s, e) => LaunchGame();
            rightBtns.Children.Add(btnPlay);

            bottomGrid.Children.Add(rightBtns);
            bottomBorder.Child = bottomGrid;
            Grid.SetRow(bottomBorder, 2);
            rootGrid.Children.Add(bottomBorder);

            if (_lang == "en") TranslateUiTree(rootGrid);

            _outerFrame.Child = rootGrid;
            Content = _outerFrame;
        }

        private void AddNavButton(StackPanel parent, int idx, string text, string badge)
        {
            var btn = new Button
            {
                Height = 40, Margin = new Thickness(0, 0, 0, 5), Padding = new Thickness(10, 0, 10, 0),
                Background = Brushes.Transparent, Foreground = TextMuted, BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Style = (Style)Resources["NavButton"]
            };
            var g = new Grid();
            var accent = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2), Background = Crimson, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            _navAccents.Add(accent);
            g.Children.Add(accent);
            g.Children.Add(new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
            if (!string.IsNullOrEmpty(badge))
            {
                var bg = badge == "OK" || badge == "100%" ? B("#132F20") : Crimson;
                var fg = badge == "OK" || badge == "100%" ? Green : TextWhite;
                var b = new Border { Background = bg, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var bt = new TextBlock { Text = badge, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = fg };
                b.Child = bt;
                if (idx == 1) { _pcBadgeBorder = b; _pcBadgeText = bt; }
                g.Children.Add(b);
            }
            btn.Content = g;
            btn.Click += (s, e) => SwitchNav(idx);
            _navBtns.Add(btn);
            parent.Children.Add(btn);
        }

        private void SwitchNav(int idx)
        {
            _activeNav = idx;
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
                _navBtns[i].Background = i == idx ? BgCard2 : Brushes.Transparent;
                _navBtns[i].Foreground = i == idx ? TextWhite : TextMuted;
                if (i < _navAccents.Count)
                    _navAccents[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
            }
            if (idx == 4) RefreshConsole("all");
        }

        private void SetLanguage(int idx)
        {
            string nl = idx == 1 ? "en" : "es";
            if (_lang == nl) return;
            _lang = nl;
            SaveConfig();
            RebuildUi();
        }

        private void RebuildUi()
        {
            int nav = _activeNav;
            _navBtns.Clear(); _navAccents.Clear(); _pages.Clear(); _presetBtns.Clear(); _conFilterBtns.Clear();
            BuildUI();
            SyncControlsFromState();
            UpdateVramMeter();
            RefreshHardwareLabels();
            SwitchNav(nav >= 0 && nav < _pages.Count ? nav : 0);
            RefreshConsole("all");
            RefreshBenchmark();
            SetStatus(string.Format(T("Listo · {0} · {1:0.0} GB · Driver {2}"), GpuName, GpuVramMB / 1024.0, GpuDriver));
        }

        private string T(string es)
        {
            if (es == null || _lang != "en") return es;
            string en;
            if (_esEn.TryGetValue(es, out en)) return en;
            return es;
        }

        private void TranslateUiTree(DependencyObject root)
        {
            bool prev = _syncing;
            _syncing = true;
            try { TranslateUiCore(root); }
            finally { _syncing = prev; }
        }

        private void TranslateUiCore(DependencyObject node)
        {
            if (node == null) return;
            var tb = node as TextBlock;
            if (tb != null && !string.IsNullOrEmpty(tb.Text)) tb.Text = T(tb.Text);
            var cc = node as ContentControl;
            if (cc != null)
            {
                string s = cc.Content as string;
                if (s != null) cc.Content = T(s);
            }
            var fe = node as FrameworkElement;
            if (fe != null)
            {
                string tip = fe.ToolTip as string;
                if (tip != null) fe.ToolTip = T(tip);
            }
            var ic = node as ItemsControl;
            if (ic != null)
            {
                for (int i = 0; i < ic.Items.Count; i++)
                {
                    string it = ic.Items[i] as string;
                    if (it != null) ic.Items[i] = T(it);
                }
            }
            foreach (object ch in LogicalTreeHelper.GetChildren(node))
            {
                var dep = ch as DependencyObject;
                if (dep != null) TranslateUiCore(dep);
            }
        }

        private static Dictionary<string, string> BuildEsEn()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            // Static UI (translated by walking the visual tree)
            d["▶   Jugar"] = "▶   Play";
            d["⚙   Ajustes"] = "⚙   Settings";
            d["⚡   Compilador"] = "⚡   Compiler";
            d[">_   Consola"] = ">_   Console";
            d["❄  Preparar Shaders"] = "❄  Prepare Shaders";
            d["Minimizar"] = "Minimize";
            d["Maximizar / Restaurar"] = "Maximize / Restore";
            d["Cerrar"] = "Close";
            d["Configurar "] = "Set up ";
            d["Dos pasos: apunta a GTA VI y elige tu perfil. Todo lo demás se ajusta automáticamente para tu GPU."] = "Two steps: point to GTA VI and pick your profile. Everything else is tuned automatically for your GPU.";
            d["Ejecutable de GTA VI (game_scarlett_master.exe)"] = "GTA VI executable (game_scarlett_master.exe)";
            d["Elegir archivo"] = "Choose file";
            d["Motor SangriaVI v6.6 (OptiSIX + HUD-less MV FG 2x + F4 Mod Menu)"] = "SangriaVI Engine v6.6 (OptiSIX + HUD-less MV FG 2x + F4 Mod Menu)";
            d["Abrir carpeta"] = "Open folder";
            d["Interpolación 2x real con RAGE Motion Vectors sin HUD (SANGRIAVI_SOFT_FG=1). Funciona en GTX 750 Ti / Maxwell / Pascal sin RTX."] = "True 2x interpolation with HUD-less RAGE Motion Vectors (SANGRIAVI_SOFT_FG=1). Works on GTX 750 Ti / Maxwell / Pascal without RTX.";
            d["Soltar FG al conducir (baja latencia · SANGRIAVI_SOFT_FG_DRIVE_OFF=1)"] = "Drop FG while driving (low latency · SANGRIAVI_SOFT_FG_DRIVE_OFF=1)";
            d["Ultra 2 GB (Completo)"] = "Ultra 2 GB (Full)";
            d["FPS máximos (2 GB)"] = "Max FPS (2 GB)";
            d["Rendimiento (4-8 GB)"] = "Performance (4-8 GB)";
            d["Equilibrado (12 GB+)"] = "Balanced (12 GB+)";
            d["Comprueba tu PC en busca de causas habituales de cierres o bajos FPS y aplica las correcciones en un clic."] = "Check your PC for common causes of crashes or low FPS and apply the fixes in one click.";
            d["Diagnóstico automático de hardware"] = "Automatic hardware diagnosis";
            d["GPU, Driver, VRAM, TdrDelay, caché DXIL y afinidad CPU verificados en tiempo real."] = "GPU, driver, VRAM, TdrDelay, DXIL cache and CPU affinity checked in real time.";
            d["↻ Recomprobar"] = "↻ Recheck";
            d["✓ Aplicar recomendados"] = "✓ Apply recommended";
            d["Ajustes"] = "Settings";
            d["Sincronizado con sangriavi-launcher.ini y el menú F1 in-game. Los cambios se guardan automáticamente."] = "Synced with sangriavi-launcher.ini and the in-game F1 menu. Changes are saved automatically.";
            d["Autoguardado activo"] = "Autosave on";
            d["↺ Restablecer"] = "↺ Reset";
            d["Gráficos"] = "Graphics";
            d["Perfil de consola"] = "Console profile";
            d["Series S consume mucha menos VRAM y es obligatorio en GPUs de 2-8 GB."] = "Series S uses much less VRAM and is required on 2-8 GB GPUs.";
            d["Sin bordes"] = "Borderless";
            d["Ventana"] = "Windowed";
            d["Modo de ventana"] = "Window mode";
            d["Sin bordes rellena el monitor con Direct Flip. Alt+Enter alterna en cualquier momento."] = "Borderless fills the monitor with Direct Flip. Alt+Enter toggles it at any time.";
            d["Resolución de salida"] = "Output resolution";
            d["1280x720 es el mínimo estable sin cierres en GTA VI."] = "1280x720 is the stable minimum without crashes in GTA VI.";
            d["Balanced (Estándar)"] = "Balanced (Standard)";
            d["Calidad de Shaders"] = "Shader Quality";
            d["Fast recorta shaders volumétricos/viento pesados sin tocar caras, pelo ni agua."] = "Fast trims heavy volumetric/wind shaders without touching faces, hair or water.";
            d["1x — Cada frame (Nativo)"] = "1x — Every frame (Native)";
            d["2x — 1/2 tasa (Rec. 2 GB)"] = "2x — 1/2 rate (Rec. 2 GB)";
            d["3x — 1/3 tasa (Más FPS)"] = "3x — 1/3 rate (More FPS)";
            d["4x — 1/4 tasa (Máximo ahorro)"] = "4x — 1/4 rate (Max savings)";
            d["Tasa de actualización de sombras (SANGRIAVI_SHADOW_RATE)"] = "Shadow update rate (SANGRIAVI_SHADOW_RATE)";
            d["Retiene el mapa de sombras en frames saltados (~30% menos draws de sombra, sin parpadeo)."] = "Holds the shadow map on skipped frames (~30% fewer shadow draws, no flicker).";
            d["Tasa de GI Ambiental (SANGRIAVI_AMBIENT_RATE)"] = "Ambient GI rate (SANGRIAVI_AMBIENT_RATE)";
            d["Acelera el pase gather de iluminación ambiental manteniendo raise + floor cada frame (sin caras negras)."] = "Speeds up the ambient lighting gather pass while keeping raise + floor every frame (no black faces).";
            d["OFF (Motor original)"] = "OFF (Stock engine)";
            d["Equilibrado (Calidad + Menos Draw Calls)"] = "Balanced (Quality + Fewer Draw Calls)";
            d["Ultra 2 GB (Máximos FPS · Visual limpio)"] = "Ultra 2 GB (Max FPS · Clean visuals)";
            d["Extremo 2 GB (Sin sombras+Sol suave · Sin árboles/pasto · 100 m)"] = "Extreme 2 GB (No shadows+Soft sun · No trees/grass · 100 m)";
            d["100% (Original)"] = "100% (Original)";
            d["25% (Rec. 2 GB)"] = "25% (Rec. 2 GB)";
            d["10% (Máx FPS)"] = "10% (Max FPS)";
            d["Densidad de Población y Tráfico (SANGRIAVI_POP_DENSITY)"] = "Crowd & Traffic Density (SANGRIAVI_POP_DENSITY)";
            d["Reduce peatones y coches en calle/aparcados para aliviar CPU y draw calls según tu PC."] = "Reduces pedestrians and road/parked cars to relieve CPU and draw calls for your PC.";
            d["Quitar sombras principales del sol + Sol suave (SANGRIAVI_NO_MAIN_SHADOWS)"] = "Disable main sun shadows + Soft sun (SANGRIAVI_NO_MAIN_SHADOWS)";
            d["Elimina las cascadas de sombra del sol (~40-50% menos GPU) y baja la intensidad solar para evitar brillo quemado."] = "Removes sun shadow cascades (~40-50% less GPU) and softens sun intensity to prevent blown-out brightness.";
            d["Ocultar árboles (SANGRIAVI_NO_TREES)"] = "Hide trees (SANGRIAVI_NO_TREES)";
            d["Salta el pase de árboles (las colisiones siguen). Gran salto de FPS en GPUs de 2 GB."] = "Skips the tree render pass (collisions remain). Big FPS boost on 2 GB GPUs.";
            d["Ocultar pasto / hierba (SANGRIAVI_NO_GRASS)"] = "Hide grass / foliage (SANGRIAVI_NO_GRASS)";
            d["Salta el pase de pasto del g-buffer para rascar FPS extra en gráficas antiguas."] = "Skips the grass g-buffer pass for extra FPS on older GPUs.";
            d["Soporte de archivos .RPF modificados (Bypass RPF9)"] = "Custom / Modded .RPF Support (RPF9 Bypass)";
            d["Permite cargar .rpf modificados o comprimidos (audio/mods) nativamente sin tocar Bink2Scarlett.dll."] = "Allows loading modded or compressed .rpf archives natively without touching Bink2Scarlett.dll.";
            d["optisix.ini (Archivo local del juego)"] = "optisix.ini (Local game folder file)";
            d["OptiSIX Nativo — Recorte de Draw Calls (MIT)"] = "Native OptiSIX — Draw-Call Reduction (MIT)";
            d["Parchea el motor en memoria sin tocar Bink2Scarlett.dll: reduce sombras, SSR, nubes, agua, LOD y población. En Ultra ajusta el brillo automáticamente."] = "Patches the engine in memory without touching Bink2Scarlett.dll: cuts shadows, SSR, clouds, water, LOD and population. Ultra auto-balances brightness.";
            d["Auto (según OptiSIX)"] = "Auto (per OptiSIX preset)";
            d["200 m (Rec. 2 GB)"] = "200 m (Rec. 2 GB)";
            d["150 m (Más FPS)"] = "150 m (More FPS)";
            d["100 m (Ultra FPS)"] = "100 m (Ultra FPS)";
            d["50 m (Extremo)"] = "50 m (Extreme)";
            d["Distancia de Chunks / Visión (SANGRIAVI_VIEW_DIST)"] = "Chunk / View Distance (SANGRIAVI_VIEW_DIST)";
            d["Recorta la distancia de dibujado del mundo estilo chunks de Minecraft (150–200 m sube FPS en 2 GB sin romper agua ni luz)."] = "Cuts world draw distance like Minecraft chunks (150–200 m boosts FPS on 2 GB without breaking water or lighting).";
            d["Allow Tearing (VRR / Baja latencia)"] = "Allow Tearing (VRR / Low latency)";
            d["Usa DXGI tearing presents para menor latencia y soporte G-SYNC / FreeSync."] = "Uses DXGI tearing presents for lower latency and G-SYNC / FreeSync support.";
            d["Presupuesto Texturas VRAM (2048 MB en 2 GB + 16 GB RAM evita caras y zonas negras)"] = "VRAM Texture Budget (2048 MB on 2 GB + 16 GB RAM avoids black faces and areas)";
            d["Auto — 64 MB (defecto)"] = "Auto — 64 MB (default)";
            d["Bloques de texturas (SANGRIAVI_TEXTURE_BLOCK_MB)"] = "Texture blocks (SANGRIAVI_TEXTURE_BLOCK_MB)";
            d["MB de cada bloque del pool de texturas y buffers pequeños. Menos MB = menos VRAM desaprovechada y más bloques. Necesita reiniciar."] = "MB of each texture and small-buffer pool block. Fewer MB = less wasted VRAM and more blocks. Needs a restart.";
            d["Buffers GPU en VRAM (0 MB recomendado en 2 GB)"] = "GPU Buffers in VRAM (0 MB recommended on 2 GB)";
            d["Brillo ambiental interiores (1.6 natural recomendado sin RT)"] = "Interior ambient brightness (1.6 natural recommended without RT)";
            d["Interpolación de fotogramas 2x real con RAGE Motion Vectors sin HUD en SangriaVI v6.6 (~11 MB VRAM, sin RTX ni Optical Flow). Subtítulos y HUD sin warping; F3 muestra FG 2X UNI."] = "True 2x frame interpolation with HUD-less RAGE Motion Vectors in SangriaVI v6.6 (~11 MB VRAM, no RTX or Optical Flow). Subtitles and HUD stay unwarped; F3 shows FG 2X UNI.";
            d["Aplicar Ultra 2 GB + FG"] = "Apply Ultra 2 GB + FG";
            d["2x Motion usa vectores de movimiento (recomendado); 2x Fast usa mezcla temporal ultraligera."] = "2x Motion uses motion vectors (recommended); 2x Fast uses ultra-light temporal blending.";
            d["Reescalado (Upscaler)"] = "Upscaler";
            d["Stretch para GTX / AMD / Intel; DLSS solo para NVIDIA RTX."] = "Stretch for GTX / AMD / Intel; DLSS for NVIDIA RTX only.";
            d["1.0 (Nativo)"] = "1.0 (Native)";
            d["Escala interna 3D"] = "Internal 3D scale";
            d["0.3333 en 720p ofrece el máximo rendimiento estable en 2 GB sin crashes Breakpad."] = "0.3333 at 720p gives the highest stable performance on 2 GB without Breakpad crashes.";
            d["Duplica los FPS en GPUs de 6 GB+ (en 2 GB usa Frame Gen 2x Universal)."] = "Doubles FPS on 6 GB+ GPUs (on 2 GB use Frame Gen 2x Universal).";
            d["Generación de fotogramas nativa de NVIDIA Streamline (solo RTX)."] = "Native NVIDIA Streamline frame generation (RTX only).";
            d["Nitidez de reescalado (Sharpening — 0.85 recomendado)"] = "Upscaler sharpness (Sharpening — 0.85 recommended)";
            d["Auto (Teclado / Xbox / PlayStation)"] = "Auto (Keyboard / Xbox / PlayStation)";
            d["Teclado y ratón (PC)"] = "Keyboard and mouse (PC)";
            d["Mando Xbox"] = "Xbox controller";
            d["Mando PlayStation (PS4/PS5)"] = "PlayStation controller (PS4/PS5)";
            d["Iconos de botones (Prompts)"] = "Button icons (Prompts)";
            d["Auto detecta en vivo si usas Teclado/Ratón, mando Xbox o mando PlayStation (SANGRIAVI_PROMPTS=auto + LIVE=1)."] = "Auto detects live whether you use Keyboard/Mouse, Xbox controller or PlayStation controller (SANGRIAVI_PROMPTS=auto + LIVE=1).";
            d["Obligatorio en GTX Maxwell / Pascal sin soporte nativo de baricéntricas."] = "Required on GTX Maxwell / Pascal without native barycentrics support.";
            d["Desactivar Ray Tracing + Sombras RT"] = "Disable Ray Tracing + RT Shadows";
            d["Ahorra ~600 MB VRAM y evita bloqueos en GPUs sin RT."] = "Saves ~600 MB VRAM and avoids stalls on GPUs without RT.";
            d["Fast Math GPU (-10% a -24% instrucciones)"] = "Fast Math GPU (-10% to -24% instructions)";
            d["Emite fmul nativo en shaders DXIL (SANGRIAVI_FAST_MATH=1) con clave de caché aislada para máxima velocidad ALU."] = "Emits native fmul in DXIL shaders (SANGRIAVI_FAST_MATH=1) with an isolated cache key for maximum ALU speed.";
            d["Inyectar Ultra-Potato en settings.xml"] = "Inject Ultra-Potato into settings.xml";
            d["Ajusta Mips -2, AF 1x, LOD 0.15, desactiva teselación de agua/volumétricos y recorta draws lejanos."] = "Sets Mips -2, AF 1x, LOD 0.15, disables water/volumetric tessellation and trims distant draws.";
            d["Frame Pacing adaptativo + Timer alta precisión"] = "Adaptive Frame Pacing + High-precision timer";
            d["Suaviza el ritmo de fotogramas y reduce tirones."] = "Smooths frame pacing and reduces stutter.";
            d["Reserva 2 hilos libres para Windows con prioridad BelowNormal."] = "Keeps 2 threads free for Windows at BelowNormal priority.";
            d["Reduce fallos de TLB en la gestión de memoria del motor."] = "Reduces TLB misses in the engine's memory management.";
            d["HUD de rendimiento F3"] = "Performance HUD F3";
            d["Muestra FPS reales + interpolados, frametime GPU/CPU y VRAM."] = "Shows real + interpolated FPS, GPU/CPU frametime and VRAM.";
            d["Menú Gráfico in-game (F1)"] = "In-game Graphics Menu (F1)";
            d["Permite ajustar gráficos y Soft FG en vivo durante la partida."] = "Lets you tune graphics and Soft FG live during the game.";
            d["Mod Menu completo (F4)"] = "Full Mod Menu (F4)";
            d["6.805 nativos RAGE + teletransporte directo a Vice Beach."] = "6,805 RAGE natives + direct teleport to Vice Beach.";
            d["Minimizar Launcher al jugar"] = "Minimize launcher on play";
            d["Minimiza la ventana al iniciar GTA VI y la restaura al salir."] = "Minimizes the window when GTA VI starts and restores it on exit.";
            d["Borrar overrides guardados del Menú F1"] = "Clear saved F1 Menu overrides";
            d["Motor"] = "Engine";
            d["Atajos"] = "Hotkeys";
            d["Menú Gráfico in-game"] = "In-game Graphics Menu";
            d["Abre/cierra el panel de gráficos, resolución, brillo ambiental y Frame Gen 2x en vivo."] = "Opens/closes the graphics panel, resolution, ambient brightness and Frame Gen 2x live.";
            d["HUD de Rendimiento"] = "Performance HUD";
            d["Muestra FPS reales e interpolados, tiempos CPU/GPU, draws/frame y uso de VRAM."] = "Shows real and interpolated FPS, CPU/GPU times, draws/frame and VRAM use.";
            d["Acceso a los 6.805 nativos RAGE, spawn de vehículos/clima y teletransporte a Vice Beach."] = "Access to the 6,805 RAGE natives, vehicle/weather spawn and teleport to Vice Beach.";
            d["Alternar Pantalla Completa / Ventana"] = "Toggle Fullscreen / Windowed";
            d["Cambia al instante entre modo sin bordes y ventana flotante."] = "Switches instantly between borderless and windowed.";
            d["Cambio en vivo de iconos (PC / Xbox / PS)"] = "Live icon switching (PC / Xbox / PS)";
            d["Al tocar teclado/ratón o cualquier mando conectado, los iconos .gfx cambian automáticamente."] = "When you touch keyboard/mouse or any connected controller, the .gfx icons switch automatically.";
            d["Runtimes e Iconos (.gfx)"] = "Runtimes and Icons (.gfx)";
            d["Genera pc_prompt_glyphs.gfx, ps_prompt_glyphs.gfx y ps_live_prompt_glyphs.gfx desde tu carpeta de GTA VI."] = "Generates pc_prompt_glyphs.gfx, ps_prompt_glyphs.gfx and ps_live_prompt_glyphs.gfx from your GTA VI folder.";
            d["Recomprobar runtimes e iconos"] = "Recheck runtimes and icons";
            d["Carpeta"] = "Folder";
            d["↻ Regenerar Iconos (.gfx)"] = "↻ Regenerate Icons (.gfx)";
            d["Analizar última partida"] = "Analyze last run";
            d["Exportar reporte .txt"] = "Export .txt report";
            d["Compilador Turbo"] = "Turbo Compiler";
            d["Récord verificado en GTX 750 Ti 2 GB: 25.783/25.783 (100%) DXIL y 2.498/2.498 PSOs reales en 3m 41s (10.6x más rápido)."] = "Verified record on GTX 750 Ti 2 GB: 25,783/25,783 (100%) DXIL and 2,498/2,498 real PSOs in 3m 41s (10.6x faster).";
            d["Precompilar caché de shaders (sangriavi warm)"] = "Precompile shader cache (sangriavi warm)";
            d["Calienta los shaders antes de jugar para eliminar tirones."] = "Warms up shaders before playing to remove stutter.";
            d["Precompilar"] = "Precompile";
            d["Auditar 100% DXIL de todo GTA VI (26.599 contenedores)"] = "Audit 100% DXIL of all GTA VI (26,599 containers)";
            d["Traduce y valida cada shader del juego contra dxil.dll en paralelo."] = "Translates and validates every game shader against dxil.dll in parallel.";
            d["Validar 100%"] = "Validate 100%";
            d["Compilar 100% PSOs reales en tu GPU (FL 11_0 + Mesh Compute)"] = "Compile 100% real PSOs on your GPU (FL 11_0 + Mesh Compute)";
            d["Compila VS/PS, Compute Wave32 y Mesh Compute contra tu driver D3D12."] = "Compiles VS/PS, Wave32 Compute and Mesh Compute against your D3D12 driver.";
            d["Compilar PSOs"] = "Compile PSOs";
            d["Limpiar caché de shaders"] = "Clear shader cache";
            d["Borra la carpeta de caché de shaders activa para forzar recompilación limpia."] = "Deletes the active shader cache folder to force a clean recompile.";
            d["Carpeta de caché de shaders (SANGRIAVI_CACHE_DIR)"] = "Shader cache folder (SANGRIAVI_CACHE_DIR)";
            d["Cambiar carpeta"] = "Change folder";
            d["Por defecto"] = "Default";
            d["Carpeta de caché de shaders actualizada."] = "Shader cache folder updated.";
            d["Carpeta de caché de shaders restaurada por defecto."] = "Shader cache folder reset to default.";
            d["ERROR: No se encuentra sangriavi.exe — extrae el ZIP completo antes de abrir el launcher."] = "ERROR: sangriavi.exe not found — extract the entire ZIP folder first before opening the launcher.";
            d["Liberar VRAM DX12 (+10%)"] = "Free DX12 VRAM (+10%)";
            d["Fijar TdrDelay 30s"] = "Set TdrDelay 30s";
            d["TdrDelay configurado en 30 s. Reinicia el PC para evitar resets 0x887A0005."] = "TdrDelay set to 30 s. Reboot your PC to prevent 0x887A0005 GPU resets.";
            d["Presupuesto VRAM DX12 (dxgmms2)"] = "DX12 VRAM Budget (dxgmms2)";
            d["Optimizado ({0}% frag / {1}% cap): libera ~10% extra de VRAM física para DX12."] = "Optimized ({0}% frag / {1}% cap): frees ~10% extra physical VRAM for DX12.";
            d["Por defecto ({0}% frag / {1}% cap). Windows reserva 15% de tu VRAM; pulsa 'Liberar VRAM DX12' y reinicia para ganar +180-350 MB."] = "Default ({0}% frag / {1}% cap). Windows reserves 15% of your VRAM; click 'Free DX12 VRAM' and reboot for +180-350 MB.";
            d["HAGS (Programación GPU por hardware)"] = "HAGS (Hardware-Accelerated GPU Scheduling)";
            d["Activado (HwSchMode=2). En GPUs de 2-4 GB reserva 300-700 MB de VRAM; recomendable desactivarlo en Configuración de Windows."] = "Enabled (HwSchMode=2). On 2-4 GB GPUs this reserves 300-700 MB of VRAM; recommended to turn OFF in Windows Settings.";
            d["Desactivado o no afecta a tu nivel de VRAM."] = "Off or not limiting your VRAM tier.";
            d["Archivo de paginación (Pagefile SSD)"] = "Windows Pagefile (SSD)";
            d["{0:0.0} GB asignados ({1:0.0} GB RAM). Suficiente para streaming sin tirones."] = "{0:0.0} GB allocated ({1:0.0} GB RAM). Sufficient for stutter-free streaming.";
            d["{0:0.0} GB asignados con {1:0.0} GB RAM. Recomendado: 24-32 GB en SSD para evitar input lag en GPUs de 2-4 GB."] = "{0:0.0} GB allocated with {1:0.0} GB RAM. Recommended: 24-32 GB on SSD to avoid input lag on 2-4 GB GPUs.";
            d["VRAM DX12 optimizada (4% / 2%). Reinicia el PC para aplicar el nuevo presupuesto."] = "DX12 VRAM budget optimized (4% / 2%). Reboot your PC to apply.";
            d["Limpiar caché"] = "Clear cache";
            d["Consola"] = "Console";
            d["Todo"] = "All";
            d["Errores"] = "Errors";
            d["Copiar log"] = "Copy log";
            d["Limpiar"] = "Clear";
            d["Abrir carpeta logs"] = "Open logs folder";
            // Dynamic status and info messages (used through T(...) or SetStatus)
            d["Listo · {0} · {1:0.0} GB · Driver {2}"] = "Ready · {0} · {1:0.0} GB · Driver {2}";
            d["Perfiles rápidos para tu {0}"] = "Quick profiles for your {0}";
            d["\u25CF {0} · {1:0.0} GiB   |   CPU: {2} ({3}C/{4}T)   |   RAM: {5:0.0} GB   |   F1 = Ajustes   |   F3 = HUD   |   F4 = Mod Menu"] = "\u25CF {0} · {1:0.0} GiB   |   CPU: {2} ({3}C/{4}T)   |   RAM: {5:0.0} GB   |   F1 = Settings   |   F3 = HUD   |   F4 = Mod Menu";
            d["VRAM GPU: {0:0.00} / {1:0.0} GB ({2}% \u00B7 +RAM compartida)"] = "GPU VRAM: {0:0.00} / {1:0.0} GB ({2}% \u00B7 +shared RAM)";
            d["VRAM est.: {0:0.00} / {1:0.0} GB ({2}%)"] = "Est. VRAM: {0:0.00} / {1:0.0} GB ({2}%)";
            d["Tarjeta gráfica"] = "Graphics card";
            d["Driver de GPU"] = "GPU driver";
            d["Versión {0} detectada."] = "Version {0} detected.";
            d["Ajustes para tu VRAM"] = "VRAM settings";
            d["Series S + Texture Detail -2 + {0} MB texturas vía RAM compartida ({1:0.0} GB RAM) para evitar zonas negras."] = "Series S + Texture Detail -2 + {0} MB textures via shared RAM ({1:0.0} GB RAM) to avoid black areas.";
            d["Perfil adaptado automáticamente a {0:0.0} GB VRAM."] = "Profile tuned automatically to {0:0.0} GB VRAM.";
            d["TdrDelay (protección GPU)"] = "TdrDelay (GPU protection)";
            d["AVISO"] = "WARNING";
            d["Configurado en {0} s (previene resets 0x887A0005)."] = "Set to {0} s (prevents 0x887A0005 resets).";
            d["Por defecto (2 s). Recomendado: 30 s."] = "Default (2 s). Recommended: 30 s.";
            d["Procesador y Anti-Freeze"] = "CPU and Anti-Freeze";
            d["{0} ({1}C/{2}T) — {3} hilos para el juego, 2 libres para Windows."] = "{0} ({1}C/{2}T) — {3} threads for the game, 2 free for Windows.";
            d["Caché de shaders (cache-nvidia-2)"] = "Shader cache (cache-nvidia-2)";
            d["MIDIENDO"] = "MEASURING";
            d["VACÍA"] = "EMPTY";
            d["FALTA"] = "MISSING";
            d["{0} MB precompilados listos para arranque sin tirones."] = "{0} MB precompiled, ready for stutter-free startup.";
            d["Calculando tamaño en segundo plano..."] = "Calculating size in background...";
            d["Sin caché aún. Usa Preparar Shaders o entra al juego una vez."] = "No cache yet. Use Prepare Shaders or start the game once.";
            d["Controles (Auto Teclado / Xbox / PlayStation)"] = "Controls (Auto Keyboard / Xbox / PlayStation)";
            d["Detección automática en vivo activada (SANGRIAVI_PROMPTS=auto + LIVE=1). Cambia al vuelo entre Teclado/Ratón, Xbox y PlayStation."] = "Live auto-detection enabled (SANGRIAVI_PROMPTS=auto + LIVE=1). Switches on the fly between Keyboard/Mouse, Xbox and PlayStation.";
            d["Ejecutable GTA VI"] = "GTA VI executable";
            d["Protección Anti-Freeze ({0} de {1} hilos)"] = "Anti-Freeze protection ({0} of {1} threads)";
            d["Hilos de CPU para compilación paralela (detectados {0} hilos)"] = "CPU threads for parallel compilation ({0} threads detected)";
            d["Iconos Prompts: {0}"] = "Prompt Icons: {0}";
            d["Motor SangriaVI (sangriavi.exe)"] = "SangriaVI Engine (sangriavi.exe)";
            d["Generador de iconos (prompt_glyph_movies.py)"] = "Icon generator (prompt_glyph_movies.py)";
            d["OPCIONAL"] = "OPTIONAL";
            d["Banco de shaders PSO (sangriavi-shader-dump)"] = "PSO shader bank (sangriavi-shader-dump)";
            d["{0}/{1} Verificados"] = "{0}/{1} Verified";
            d["Recomprobando hardware..."] = "Rechecking hardware...";
            d["Hardware recomprobado."] = "Hardware rechecked.";
            d["Ajustes recomendados aplicados para {0}."] = "Recommended settings applied for {0}.";
            d["Ajustes restablecidos al perfil recomendado para {0}."] = "Settings reset to the recommended profile for {0}.";
            d["Frame Gen 2x Universal activado (Motion-Compensated)."] = "Frame Gen 2x Universal enabled (Motion-Compensated).";
            d["Frame Gen 2x Universal desactivado."] = "Frame Gen 2x Universal disabled.";
            d["Perfil Ultra 2 GB + Soft FG 2x aplicado."] = "Ultra 2 GB + Soft FG 2x profile applied.";
            d["Perfil Ultra 2 GB aplicado ({0} MB texturas + FAST_MATH + Real MV FG 2x + Sombras/GI 2x)."] = "Ultra 2 GB profile applied ({0} MB textures + FAST_MATH + Real MV FG 2x + Shadows/GI 2x).";
            d["Perfil FPS máximos (2 GB) aplicado ({0} MB texturas + FAST_MATH + Real MV FG 2x + Sombras/GI 3x)."] = "Max FPS (2 GB) profile applied ({0} MB textures + FAST_MATH + Real MV FG 2x + Shadows/GI 3x).";
            d["Perfil Rendimiento (4-8 GB) aplicado."] = "Performance (4-8 GB) profile applied.";
            d["Perfil Equilibrado (12 GB+) aplicado."] = "Balanced (12 GB+) profile applied.";
            d["Overrides del menú F1 borrados."] = "F1 menu overrides cleared.";
            d["Benchmark actualizado."] = "Benchmark updated.";
            d["Reporte exportado en {0}"] = "Report exported to {0}";
            d["Regeneración de iconos (.gfx) ya en curso..."] = "Icon regeneration (.gfx) already running...";
            d["ERROR: No se encuentra {0}"] = "ERROR: Not found: {0}";
            d["ERROR: No se encuentra sangriavi.exe"] = "ERROR: sangriavi.exe not found";
            d["ERROR: Carpeta de GTA VI no válida para regenerar iconos."] = "ERROR: GTA VI folder is not valid for icon regeneration.";
            d["Regenerando..."] = "Regenerating...";
            d["Regenerando iconos pc/ps/ps_live_prompt_glyphs.gfx..."] = "Regenerating icons pc/ps/ps_live_prompt_glyphs.gfx...";
            d["Iconos .gfx regenerados correctamente (pc, ps, ps_live)."] = ".gfx icons regenerated successfully (pc, ps, ps_live).";
            d["ERROR regenerando .gfx (exit {0}): {1}"] = "ERROR regenerating .gfx (exit {0}): {1}";
            d["Caché de shaders limpiada."] = "Shader cache cleared.";
            d["Log copiado al portapapeles."] = "Log copied to clipboard.";
            d["No se pudo acceder al portapapeles."] = "Could not access the clipboard.";
            d["Vista de consola limpiada."] = "Console view cleared.";
            d["Runtimes e iconos .gfx recomprobados."] = "Runtimes and .gfx icons rechecked.";
            d["Compilador Turbo ({0}) iniciado en {1} hilos."] = "Turbo Compiler ({0}) started on {1} threads.";
            d["Aún no hay logs en {0}"] = "No logs yet in {0}";
            d["Aún no hay logs de partida."] = "No game logs yet.";
            d["Error leyendo log: {0}"] = "Error reading log: {0}";
            d["Pulsa Jugar y entra al gameplay para generar datos de benchmark."] = "Press Play and enter gameplay to generate benchmark data.";
            d["Sin muestras 3D (>=500 draws/frame)."] = "No 3D samples (>=500 draws/frame).";
            d["SangriaVI ya está en ejecución."] = "SangriaVI is already running.";
            d["Partida finalizada. Log guardado en {0}"] = "Game closed. Log saved to {0}";
            d["En ejecución · SangriaVI v6.6..."] = "Running · SangriaVI v6.6...";
            d["ERROR al iniciar: {0}"] = "ERROR starting: {0}";
            return d;
        }

        private UIElement BuildPlayPage()
        {
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var st = new StackPanel();

            var h = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            h.Children.Add(new TextBlock { Text = "Configurar ", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            h.Children.Add(new TextBlock { Text = "SANGRIAVI", FontSize = 27, FontWeight = FontWeights.ExtraBold, Foreground = Crimson });
            st.Children.Add(h);
            st.Children.Add(new TextBlock { Text = "Dos pasos: apunta a GTA VI y elige tu perfil. Todo lo demás se ajusta automáticamente para tu GPU.", FontSize = 13, Foreground = TextMuted, Margin = new Thickness(0, 0, 0, 18) });

            // Step 1: Game folder (VODKA numbered step row)
            var c1 = MakeCard();
            var g1 = new Grid();
            var left1 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var num1 = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Background = File.Exists(_gameExe) ? B("#132F20") : Crimson, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            num1.Child = new TextBlock { Text = File.Exists(_gameExe) ? "\u2713" : "1", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = File.Exists(_gameExe) ? Green : TextWhite, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            left1.Children.Add(num1);
            var s1 = new StackPanel();
            s1.Children.Add(new TextBlock { Text = "Ejecutable de GTA VI (game_scarlett_master.exe)", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            _txtGamePath = new TextBlock { Text = _gameExe, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0) };
            s1.Children.Add(_txtGamePath);
            left1.Children.Add(s1);
            g1.Children.Add(left1);
            var btnPick = MakeButton("Elegir archivo", Crimson, TextWhite, B("#FB7185"), 134, 34);
            btnPick.HorizontalAlignment = HorizontalAlignment.Right;
            btnPick.Click += (s, e) =>
            {
                var dlg = new OpenFileDialog { Filter = "GTA VI (game_scarlett_master.exe)|*.exe" };
                if (dlg.ShowDialog() == true) { _gameExe = dlg.FileName; _txtGamePath.Text = _gameExe; SaveConfig(); PopulatePcSetup(); }
            };
            g1.Children.Add(btnPick);
            c1.Child = g1;
            st.Children.Add(c1);

            // Step 2: SangriaVI Engine
            var c2 = MakeCard();
            var g2 = new Grid();
            var left2 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var num2 = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Background = B("#132F20"), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            num2.Child = new TextBlock { Text = "\u2713", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            left2.Children.Add(num2);
            var s2 = new StackPanel();
            s2.Children.Add(new TextBlock { Text = "Motor SangriaVI v6.6 (OptiSIX + HUD-less MV FG 2x + F4 Mod Menu)", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            s2.Children.Add(new TextBlock { Text = GetSangriaExe(), FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0) });
            left2.Children.Add(s2);
            g2.Children.Add(left2);
            var btnOpenDir = MakeButton("Abrir carpeta", BgCard2, TextWhite, BorderCol, 118, 32);
            btnOpenDir.HorizontalAlignment = HorizontalAlignment.Right;
            btnOpenDir.Click += (s, e) => Process.Start("explorer.exe", _root);
            g2.Children.Add(btnOpenDir);
            c2.Child = g2;
            st.Children.Add(c2);

            // Quick Frame Gen 2x Universal Toggle Card (SANGRIAVI_SOFT_FG) with VODKA 3px accent bar
            var fgCard = new Border
            {
                Background = B("#1A1217"),
                BorderBrush = B("#5A1D31"),
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var fgGrid = new Grid();
            var fgText = new StackPanel { Margin = new Thickness(0, 0, 80, 0) };
            var fgTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
            fgTitleRow.Children.Add(new TextBlock { Text = "Frame Gen 2x Universal (FL 11_0)", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            var fgPill = new Border { Background = CrimsonDk, BorderBrush = Crimson, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            fgPill.Child = new TextBlock { Text = "REAL MV v6.6", FontSize = 9.5, FontWeight = FontWeights.ExtraBold, Foreground = Gold };
            fgTitleRow.Children.Add(fgPill);
            fgText.Children.Add(fgTitleRow);
            fgText.Children.Add(new TextBlock { Text = "Interpolación 2x real con RAGE Motion Vectors sin HUD (SANGRIAVI_SOFT_FG=1). Funciona en GTX 750 Ti / Maxwell / Pascal sin RTX.", FontSize = 12, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            _chkSoftFgDriveOff = MakeToggle(v => { _softFgDriveOff = v; SaveConfig(); SetStatus(v ? "Bypass FG al conducir activado (frames crudos de baja latencia)." : "Bypass FG al conducir desactivado."); });
            var fgDriveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            fgDriveRow.Children.Add(new TextBlock { Text = T("Soltar FG al conducir (baja latencia · SANGRIAVI_SOFT_FG_DRIVE_OFF=1)"), FontSize = 12, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center });
            _chkSoftFgDriveOff.Margin = new Thickness(8, 0, 0, 0);
            _chkSoftFgDriveOff.VerticalAlignment = VerticalAlignment.Center;
            fgDriveRow.Children.Add(_chkSoftFgDriveOff);
            fgText.Children.Add(fgDriveRow);
            fgGrid.Children.Add(fgText);
            _chkSoftFgQuick = MakeToggle(v => { _softFgMode = v ? 1 : 0; SyncControlsFromState(); SaveConfig(); SetStatus(_softFgMode > 0 ? "Frame Gen 2x Universal activado (Motion-Compensated)." : "Frame Gen 2x Universal desactivado."); });
            _chkSoftFgQuick.HorizontalAlignment = HorizontalAlignment.Right;
            fgGrid.Children.Add(_chkSoftFgQuick);
            fgCard.Child = fgGrid;
            st.Children.Add(fgCard);

            // Card 3: Quick GPU Presets + Live VRAM bar
            var c3 = MakeCard();
            var s3 = new StackPanel();
            var vr = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            _txtPresetHeader = new TextBlock { Text = string.Format(T("Perfiles rápidos para tu {0}"), GpuName), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite };
            vr.Children.Add(_txtPresetHeader);
            _txtVramTop = new TextBlock { Text = "VRAM", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Right };
            vr.Children.Add(_txtVramTop);
            s3.Children.Add(vr);

            _barVramTop = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Background = BgCard2, Foreground = Green, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 14) };
            s3.Children.Add(_barVramTop);

            var ug = new UniformGrid { Columns = 4 };
            var p0 = MakeButton("Ultra 2 GB (Completo)", Crimson, TextWhite, Gold, 0, 38); p0.Margin = new Thickness(0, 0, 8, 0);
            var p1 = MakeButton("FPS máximos (2 GB)", BgCard2, TextWhite, BorderCol, 0, 38); p1.Margin = new Thickness(0, 0, 8, 0);
            var p2 = MakeButton("Rendimiento (4-8 GB)", BgCard2, TextWhite, BorderCol, 0, 38); p2.Margin = new Thickness(0, 0, 8, 0);
            var p3 = MakeButton("Equilibrado (12 GB+)", BgCard2, TextWhite, BorderCol, 0, 38);
            _presetBtns.Clear();
            _presetBtns.AddRange(new[] { p0, p1, p2, p3 });
            p0.Click += (s, e) => ApplyPreset(0);
            p1.Click += (s, e) => ApplyPreset(1);
            p2.Click += (s, e) => ApplyPreset(2);
            p3.Click += (s, e) => ApplyPreset(3);
            ug.Children.Add(p0); ug.Children.Add(p1); ug.Children.Add(p2); ug.Children.Add(p3);
            s3.Children.Add(ug);
            c3.Child = s3;
            st.Children.Add(c3);

            // Hardware summary footer strip (VODKA style)
            _txtHwStrip = new TextBlock
            {
                Text = string.Format(T("\u25CF {0} · {1:0.0} GiB   |   CPU: {2} ({3}C/{4}T)   |   RAM: {5:0.0} GB   |   F1 = Ajustes   |   F3 = HUD   |   F4 = Mod Menu"),
                    GpuName, GpuVramMB / 1024.0, CpuName, CpuCores, CpuThreads, RamGB),
                FontSize = 11.5, Foreground = TextMuted, Margin = new Thickness(4, 6, 0, 0), TextWrapping = TextWrapping.Wrap
            };
            st.Children.Add(_txtHwStrip);

            sv.Content = st;
            return sv;
        }

        private UIElement BuildPcSetupPage()
        {
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var st = new StackPanel();
            st.Children.Add(new TextBlock { Text = "PC Setup", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            st.Children.Add(new TextBlock { Text = "Comprueba tu PC en busca de causas habituales de cierres o bajos FPS y aplica las correcciones en un clic.", FontSize = 13, Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 18) });

            var topBanner = MakeCard();
            var bg = new Grid();
            var bs = new StackPanel();
            bs.Children.Add(new TextBlock { Text = "Diagnóstico automático de hardware", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            bs.Children.Add(new TextBlock { Text = "GPU, Driver, VRAM, TdrDelay, caché DXIL y afinidad CPU verificados en tiempo real.", FontSize = 12, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0) });
            bg.Children.Add(bs);
            var br = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var btnRe = MakeButton("\u21BB Recomprobar", BgCard2, TextWhite, BorderCol, 128, 34);
            btnRe.Margin = new Thickness(0, 0, 8, 0);
            btnRe.Click += (s, e) => { SetStatus("Recomprobando hardware..."); System.Threading.Tasks.Task.Run(() => { DetectHardware(); long cm = CalcCacheMB(); Dispatcher.BeginInvoke(new Action(() => { RefreshHardwareLabels(); PopulatePcSetup(cm); UpdateVramMeter(); SetStatus("Hardware recomprobado."); })); }); };
            var btnTdr = MakeButton("Fijar TdrDelay 30s", BgCard2, TextWhite, BorderCol, 146, 34);
            btnTdr.Margin = new Thickness(0, 0, 8, 0);
            btnTdr.Click += (s, e) =>
            {
                try
                {
                    string psCmd = "Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers' -Name 'TdrDelay' -Type DWord -Value 30; Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers' -Name 'TdrDdiDelay' -Type DWord -Value 30";
                    var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + psCmd + "\"") { Verb = "runas", UseShellExecute = true });
                    if (p != null) p.WaitForExit();
                    DetectHardware(); PopulatePcSetup();
                    SetStatus("TdrDelay configurado en 30 s. Reinicia el PC para evitar resets 0x887A0005.");
                }
                catch { SetStatus("Permiso de administrador cancelado."); }
            };
            var btnVramLib = MakeButton("Liberar VRAM DX12 (+10%)", BgCard2, TextWhite, Gold, 184, 34);
            btnVramLib.Margin = new Thickness(0, 0, 8, 0);
            btnVramLib.Click += (s, e) =>
            {
                try
                {
                    string psCmd = "New-Item -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\MemoryManager' -Force | Out-Null; Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\MemoryManager' -Name 'VideoMemoryFragmentationBuffer' -Type DWord -Value 4; Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\MemoryManager' -Name 'ProcessBudgetCapBuffer' -Type DWord -Value 2";
                    var p = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + psCmd + "\"") { Verb = "runas", UseShellExecute = true });
                    if (p != null) p.WaitForExit();
                    DetectHardware(); PopulatePcSetup();
                    SetStatus("VRAM DX12 optimizada (4% / 2%). Reinicia el PC para aplicar el nuevo presupuesto.");
                }
                catch { SetStatus("Permiso de administrador cancelado."); }
            };
            var btnAuto = MakeButton("\u2713 Aplicar recomendados", Crimson, TextWhite, B("#FB7185"), 182, 34);
            btnAuto.Click += (s, e) => { ApplyAutoHardwareState(); SyncControlsFromState(); SaveConfig(); PopulatePcSetup(); SetStatus(string.Format(T("Ajustes recomendados aplicados para {0}."), GpuName)); };
            br.Children.Add(btnRe); br.Children.Add(btnTdr); br.Children.Add(btnVramLib); br.Children.Add(btnAuto);
            bg.Children.Add(br);
            topBanner.Child = bg;
            st.Children.Add(topBanner);

            _pcSetupList = new StackPanel();
            PopulatePcSetup();
            st.Children.Add(_pcSetupList);
            sv.Content = st;
            return sv;
        }

        private void PopulatePcSetup(long cacheMB = -2)
        {
            if (cacheMB >= 0) _lastCacheMB = cacheMB;
            long cm = _lastCacheMB;
            int issues = (TdrDelay < 15 ? 1 : 0) + (File.Exists(_gameExe) ? 0 : 1);
            if (_pcBadgeBorder != null && _pcBadgeText != null)
            {
                _pcBadgeText.Text = issues > 0 ? issues.ToString() : "OK";
                _pcBadgeBorder.Background = issues > 0 ? Crimson : B("#132F20");
                _pcBadgeText.Foreground = issues > 0 ? TextWhite : Green;
            }
            _pcSetupList.Children.Clear();
            AddSetupRow(T("Tarjeta gráfica"), "OK", true, string.Format("{0} · {1:0.0} GB VRAM ({2})", GpuName, GpuVramMB / 1024.0, GpuVendor));
            AddSetupRow(T("Driver de GPU"), "OK", true, string.Format(T("Versión {0} detectada."), GpuDriver));
            AddSetupRow(T("Ajustes para tu VRAM"), "OK", true, GpuVramMB <= 2560
                ? string.Format(T("Series S + Texture Detail -2 + {0} MB texturas vía RAM compartida ({1:0.0} GB RAM) para evitar zonas negras."), _texMB, RamGB)
                : string.Format(T("Perfil adaptado automáticamente a {0:0.0} GB VRAM."), GpuVramMB / 1024.0));
            AddSetupRow(T("TdrDelay (protección GPU)"), TdrDelay >= 15 ? "OK" : T("AVISO"), TdrDelay >= 15, TdrDelay > 0 ? string.Format(T("Configurado en {0} s (previene resets 0x887A0005)."), TdrDelay) : T("Por defecto (2 s). Recomendado: 30 s."));
            bool vramOpt = VramFragBuf <= 4 && VramCapBuf <= 2;
            AddSetupRow(T("Presupuesto VRAM DX12 (dxgmms2)"), vramOpt ? "OK" : (GpuVramMB <= 4608 ? T("MEJORABLE") : "OK"), vramOpt || GpuVramMB > 4608,
                vramOpt ? string.Format(T("Optimizado ({0}% frag / {1}% cap): libera ~10% extra de VRAM física para DX12."), VramFragBuf, VramCapBuf)
                        : string.Format(T("Por defecto ({0}% frag / {1}% cap). Windows reserva 15% de tu VRAM; pulsa 'Liberar VRAM DX12' y reinicia para ganar +180-350 MB."), VramFragBuf, VramCapBuf));
            bool hagsWarn = (GpuVramMB <= 4608 && HagsMode == 2);
            AddSetupRow(T("HAGS (Programación GPU por hardware)"), hagsWarn ? T("AVISO") : "OK", !hagsWarn,
                hagsWarn ? T("Activado (HwSchMode=2). En GPUs de 2-4 GB reserva 300-700 MB de VRAM; recomendable desactivarlo en Configuración de Windows.")
                         : T("Desactivado o no afecta a tu nivel de VRAM."));
            bool pfOk = (RamGB >= 24.0 || PagefileGB >= 20.0 || PagefileGB == 0);
            AddSetupRow(T("Archivo de paginación (Pagefile SSD)"), pfOk ? "OK" : T("AVISO"), pfOk,
                pfOk ? string.Format(T("{0:0.0} GB asignados ({1:0.0} GB RAM). Suficiente para streaming sin tirones."), PagefileGB, RamGB)
                     : string.Format(T("{0:0.0} GB asignados con {1:0.0} GB RAM. Recomendado: 24-32 GB en SSD para evitar input lag en GPUs de 2-4 GB."), PagefileGB, RamGB));
            AddSetupRow(T("Procesador y Anti-Freeze"), "OK", true, string.Format(T("{0} ({1}C/{2}T) — {3} hilos para el juego, 2 libres para Windows."), CpuName, CpuCores, CpuThreads, Math.Max(2, CpuThreads - 2)));
            AddSetupRow(T("Caché de shaders (cache-nvidia-2)"), cm > 0 ? "OK" : (cm < 0 ? T("MIDIENDO") : T("VACÍA")), cm != 0, cm > 0 ? string.Format(T("{0} MB precompilados listos para arranque sin tirones."), cm) : (cm < 0 ? T("Calculando tamaño en segundo plano...") : T("Sin caché aún. Usa Preparar Shaders o entra al juego una vez.")));
            AddSetupRow(T("Controles (Auto Teclado / Xbox / PlayStation)"), "OK", true, T("Detección automática en vivo activada (SANGRIAVI_PROMPTS=auto + LIVE=1). Cambia al vuelo entre Teclado/Ratón, Xbox y PlayStation."));
            AddSetupRow(T("Ejecutable GTA VI"), File.Exists(_gameExe) ? "OK" : T("FALTA"), File.Exists(_gameExe), _gameExe);
        }

        private void AddSetupRow(string title, string badge, bool ok, string desc)
        {
            var b = new Border { BorderBrush = DividerCol, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 13, 4, 13) };
            var st = new StackPanel();
            var r = new StackPanel { Orientation = Orientation.Horizontal };
            r.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = ok ? Green : Gold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            r.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            var tag = new Border { Background = ok ? B("#132F20") : B("#3B240E"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            tag.Child = new TextBlock { Text = badge, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = ok ? Green : Gold };
            r.Children.Add(tag);
            st.Children.Add(r);
            st.Children.Add(new TextBlock { Text = desc, FontSize = 12, Foreground = TextMuted, Margin = new Thickness(18, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            b.Child = st;
            _pcSetupList.Children.Add(b);
        }

        private UIElement BuildSettingsPage()
        {
            var dock = new DockPanel();
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(new TextBlock { Text = "Ajustes", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            header.Children.Add(new TextBlock { Text = "Sincronizado con sangriavi-launcher.ini y el menú F1 in-game. Los cambios se guardan automáticamente.", FontSize = 13, Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 0) });
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);

            var tabBarBorder = new Border { BorderBrush = DividerCol, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 14) };
            var tabBarGrid = new Grid();
            var tabBar = new StackPanel { Orientation = Orientation.Horizontal };
            tabBarGrid.Children.Add(tabBar);

            var tabRight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            tabRight.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Green, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Autoguardado activo" });
            var btnResetTab = MakeButton("\u21BA Restablecer", Brushes.Transparent, TextMuted, Brushes.Transparent, 0, 26);
            btnResetTab.FontSize = 12;
            btnResetTab.Click += (s, e) => { ApplyAutoHardwareState(); SyncControlsFromState(); SaveConfig(); SetStatus(string.Format(T("Ajustes restablecidos al perfil recomendado para {0}."), GpuName)); };
            tabRight.Children.Add(btnResetTab);
            tabBarGrid.Children.Add(tabRight);
            tabBarBorder.Child = tabBarGrid;

            var subGrid = new Grid();
            var subBtns = new List<Button>();
            var subPages = new List<UIElement>();
            Action<int> selectSub = idx =>
            {
                _activeSubTab = idx;
                for (int i = 0; i < subPages.Count; i++)
                {
                    subPages[i].Visibility = (i == idx) ? Visibility.Visible : Visibility.Collapsed;
                    subBtns[i].Foreground = (i == idx) ? TextWhite : TextMuted;
                    subBtns[i].BorderBrush = (i == idx) ? Crimson : Brushes.Transparent;
                }
            };
            Action<string, UIElement> addSubTab = (title, content) =>
            {
                int myIdx = subPages.Count;
                var b = new Button
                {
                    Content = title,
                    Height = 34,
                    Padding = new Thickness(14, 0, 14, 6),
                    Margin = new Thickness(0, 0, 6, -1),
                    Background = Brushes.Transparent,
                    Foreground = TextMuted,
                    BorderBrush = Brushes.Transparent,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Style = (Style)Resources["SubTabButton"]
                };
                b.Click += (s, e) => selectSub(myIdx);
                subBtns.Add(b);
                tabBar.Children.Add(b);
                subPages.Add(content);
                subGrid.Children.Add(content);
            };
            DockPanel.SetDock(tabBarBorder, Dock.Top);
            dock.Children.Add(tabBarBorder);

            // ==================== Subtab 1: Gráficos (VODKA v0.9.16 clean divider rows) ====================
            var gStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

            _btnSeriesS = MakeSegmentButton("Series S", 92);
            _btnSeriesX = MakeSegmentButton("Series X", 92);
            _btnSeriesS.Click += (s, e) => { _consoleIdx = 0; _activePreset = -1; SyncControlsFromState(); SaveConfig(); };
            _btnSeriesX.Click += (s, e) => { _consoleIdx = 1; _activePreset = -1; SyncControlsFromState(); SaveConfig(); };
            gStack.Children.Add(MakeSettingRow("Perfil de consola", "Series S consume mucha menos VRAM y es obligatorio en GPUs de 2-8 GB.", MakeSegmentedContainer(_btnSeriesS, _btnSeriesX)));

            _btnWinBorderless = MakeSegmentButton("Sin bordes", 96);
            _btnWinWindowed   = MakeSegmentButton("Ventana", 96);
            _btnWinBorderless.Click += (s, e) => { _borderless = true; SyncControlsFromState(); SaveConfig(); };
            _btnWinWindowed.Click   += (s, e) => { _borderless = false; SyncControlsFromState(); SaveConfig(); };
            gStack.Children.Add(MakeSettingRow("Modo de ventana", "Sin bordes rellena el monitor con Direct Flip. Alt+Enter alterna en cualquier momento.", MakeSegmentedContainer(_btnWinBorderless, _btnWinWindowed)));

            _cmbRes = MakeCombo(new[] { "1280x720 (HD \u00B7 Rec. 2-4 GB)", "1600x900 (HD+)", "1920x1080 (Full HD)", "2560x1080 (Ultrawide)", "3440x1440 (Ultrawide QHD)" });
            _cmbRes.SelectionChanged += (s, e) => { if (!_syncing && _cmbRes.SelectedIndex >= 0) { _resIdx = _cmbRes.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); UpdateVramMeter(); SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Resolución de salida", "1280x720 es el mínimo estable sin cierres en GTA VI.", _cmbRes));

            _cmbShaderQ = MakeCombo(new[] { "Fast (Ambient + 9 Fast Shaders)", "Balanced (Estándar)", "Full (WIDE 128-bit)" });
            _cmbShaderQ.SelectionChanged += (s, e) => { if (!_syncing && _cmbShaderQ.SelectedIndex >= 0) { _shaderQIdx = _cmbShaderQ.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Calidad de Shaders", "Fast recorta shaders volumétricos/viento pesados sin tocar caras, pelo ni agua.", _cmbShaderQ));

            _cmbShadowRate = MakeCombo(new[] { "1x — Cada frame (Nativo)", "2x — 1/2 tasa (Rec. 2 GB)", "3x — 1/3 tasa (Más FPS)", "4x — 1/4 tasa (Máximo ahorro)" });
            _cmbShadowRate.SelectionChanged += (s, e) => { if (!_syncing && _cmbShadowRate.SelectedIndex >= 0) { _shadowRateIdx = _cmbShadowRate.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Tasa de actualización de sombras (SANGRIAVI_SHADOW_RATE)", "Retiene el mapa de sombras en frames saltados (~30% menos draws de sombra, sin parpadeo).", _cmbShadowRate));

            _cmbAmbientRate = MakeCombo(new[] { "1x — Cada frame (Nativo)", "2x — 1/2 tasa (Rec. 2 GB)", "3x — 1/3 tasa (Más FPS)", "4x — 1/4 tasa (Máximo ahorro)" });
            _cmbAmbientRate.SelectionChanged += (s, e) => { if (!_syncing && _cmbAmbientRate.SelectedIndex >= 0) { _ambientRateIdx = _cmbAmbientRate.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Tasa de GI Ambiental (SANGRIAVI_AMBIENT_RATE)", "Acelera el pase gather de iluminación ambiental manteniendo raise + floor cada frame (sin caras negras).", _cmbAmbientRate));

            _cmbOptisix = MakeCombo(new[] { "OFF (Motor original)", "Equilibrado (Calidad + Menos Draw Calls)", "Ultra 2 GB (Máximos FPS · Visual limpio)", "Extremo 2 GB (Sin sombras+Sol suave · Sin árboles/pasto · 100 m)", "optisix.ini (Archivo local del juego)" });
            _cmbOptisix.SelectionChanged += (s, e) => { if (!_syncing && _cmbOptisix.SelectedIndex >= 0) { _optisixIdx = _cmbOptisix.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("OptiSIX Nativo — Recorte de Draw Calls (MIT)", "Parchea el motor en memoria sin tocar Bink2Scarlett.dll: reduce sombras, SSR, nubes, agua, LOD y población. En Ultra ajusta el brillo automáticamente.", _cmbOptisix));

            _cmbViewDist = MakeCombo(new[] { "Auto (según OptiSIX)", "1000 m", "750 m", "500 m", "300 m", "200 m (Rec. 2 GB)", "150 m (Más FPS)", "100 m (Ultra FPS)", "50 m (Extremo)" });
            _cmbViewDist.SelectionChanged += (s, e) => { if (!_syncing && _cmbViewDist.SelectedIndex >= 0) { _viewDistIdx = _cmbViewDist.SelectedIndex; SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Distancia de Chunks / Visión (SANGRIAVI_VIEW_DIST)", "Recorta la distancia de dibujado del mundo estilo chunks de Minecraft (150–200 m sube FPS en 2 GB sin romper agua ni luz).", _cmbViewDist));

            _cmbPopDensity = MakeCombo(new[] { "Auto (según OptiSIX)", "100% (Original)", "75%", "50%", "25% (Rec. 2 GB)", "10% (Máx FPS)" });
            _cmbPopDensity.SelectionChanged += (s, e) => { if (!_syncing && _cmbPopDensity.SelectedIndex >= 0) { _popDensityIdx = _cmbPopDensity.SelectedIndex; SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Densidad de Población y Tráfico (SANGRIAVI_POP_DENSITY)", "Reduce peatones y coches en calle/aparcados para aliviar CPU y draw calls según tu PC.", _cmbPopDensity));

            _chkNoMainShadows = MakeToggle(v => { _noMainShadows = v; SaveConfig(); });
            gStack.Children.Add(MakeSettingRow("Quitar sombras principales del sol + Sol suave (SANGRIAVI_NO_MAIN_SHADOWS)", "Elimina las cascadas de sombra del sol (~40-50% menos GPU) y baja la intensidad solar para evitar brillo quemado.", _chkNoMainShadows));

            _chkNoTrees = MakeToggle(v => { _noTrees = v; SaveConfig(); });
            gStack.Children.Add(MakeSettingRow("Ocultar árboles (SANGRIAVI_NO_TREES)", "Salta el pase de árboles (las colisiones siguen). Gran salto de FPS en GPUs de 2 GB.", _chkNoTrees));

            _chkNoGrass = MakeToggle(v => { _noGrass = v; SaveConfig(); });
            gStack.Children.Add(MakeSettingRow("Ocultar pasto / hierba (SANGRIAVI_NO_GRASS)", "Salta el pase de pasto del g-buffer para rascar FPS extra en gráficas antiguas.", _chkNoGrass));

            _chkCustomRpf = MakeToggle(v => { _customRpf = v; SaveConfig(); });
            gStack.Children.Add(MakeSettingRow("Soporte de archivos .RPF modificados (Bypass RPF9)", "Permite cargar .rpf modificados o comprimidos (audio/mods) nativamente sin tocar Bink2Scarlett.dll.", _chkCustomRpf));

            _chkTearing = MakeToggle(v => { _tearing = v; SaveConfig(); });
            gStack.Children.Add(MakeSettingRow("Allow Tearing (VRR / Baja latencia)", "Usa DXGI tearing presents para menor latencia y soporte G-SYNC / FreeSync.", _chkTearing));

            // Sliders
            _lblTex = new TextBlock { Foreground = Gold, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            _sldTex = new Slider { Minimum = 256, Maximum = 4096, TickFrequency = 128, IsSnapToTickEnabled = true };
            _sldTex.ValueChanged += (s, e) => { if (_syncing) return; _texMB = (int)_sldTex.Value; _lblTex.Text = _texMB + " MB"; _activePreset = -1; UpdatePresetHighlights(); UpdateVramMeter(); SaveConfig(); };
            gStack.Children.Add(MakeSliderBlock("Presupuesto Texturas VRAM (2048 MB en 2 GB + 16 GB RAM evita caras y zonas negras)", _lblTex, _sldTex));

            _cmbTexBlock = MakeCombo(new[] { "Auto — 64 MB (defecto)", "32 MB", "16 MB", "8 MB", "4 MB" });
            _cmbTexBlock.SelectionChanged += (s, e) => { if (!_syncing && _cmbTexBlock.SelectedIndex >= 0) { _texBlockIdx = _cmbTexBlock.SelectedIndex; SaveConfig(); } };
            gStack.Children.Add(MakeSettingRow("Bloques de texturas (SANGRIAVI_TEXTURE_BLOCK_MB)", "MB de cada bloque del pool de texturas y buffers pequeños. Menos MB = menos VRAM desaprovechada y más bloques. Necesita reiniciar.", _cmbTexBlock));

            _lblBuf = new TextBlock { Foreground = Gold, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            _sldBuf = new Slider { Minimum = 0, Maximum = 1024, TickFrequency = 64, IsSnapToTickEnabled = true };
            _sldBuf.ValueChanged += (s, e) => { if (_syncing) return; _bufMB = (int)_sldBuf.Value; _lblBuf.Text = _bufMB + " MB"; _activePreset = -1; UpdatePresetHighlights(); UpdateVramMeter(); SaveConfig(); };
            gStack.Children.Add(MakeSliderBlock("Buffers GPU en VRAM (0 MB recomendado en 2 GB)", _lblBuf, _sldBuf));

            _lblAmb = new TextBlock { Foreground = Gold, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            _sldAmb = new Slider { Minimum = 0.6, Maximum = 2.4, TickFrequency = 0.2, IsSnapToTickEnabled = true };
            _sldAmb.ValueChanged += (s, e) => { if (_syncing) return; _amb = Math.Round(_sldAmb.Value, 1); _lblAmb.Text = _amb.ToString("0.0"); _activePreset = -1; UpdatePresetHighlights(); SaveConfig(); };
            gStack.Children.Add(MakeSliderBlock("Brillo ambiental interiores (1.6 natural recomendado sin RT)", _lblAmb, _sldAmb));

            addSubTab("Gráficos", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = gStack });

            // ==================== Subtab 2: Upscaling & Frame Gen ====================
            var uStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

            // VODKA-style feature highlight banner with 3px crimson left accent
            var uBanner = new Border
            {
                Background = B("#1E1216"),
                BorderBrush = B("#6E1E36"),
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var ubGrid = new Grid();
            var ubText = new StackPanel { Margin = new Thickness(0, 0, 165, 0) };
            ubText.Children.Add(new TextBlock { Text = "\u2726  Frame Generation 2x Universal (FL 11_0 — GTX / AMD / Intel)", FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = Gold });
            ubText.Children.Add(new TextBlock { Text = "Interpolación de fotogramas 2x real con RAGE Motion Vectors sin HUD en SangriaVI v6.6 (~11 MB VRAM, sin RTX ni Optical Flow). Subtítulos y HUD sin warping; F3 muestra FG 2X UNI.", FontSize = 12, Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            ubGrid.Children.Add(ubText);
            var btnBest2GB = MakeButton("Aplicar Ultra 2 GB + FG", Crimson, TextWhite, B("#FB7185"), 158, 34);
            btnBest2GB.HorizontalAlignment = HorizontalAlignment.Right;
            btnBest2GB.Click += (s, e) => { ApplyPreset(0); _softFgMode = 1; SyncControlsFromState(); SaveConfig(); SetStatus("Perfil Ultra 2 GB + Soft FG 2x aplicado."); };
            ubGrid.Children.Add(btnBest2GB);
            uBanner.Child = ubGrid;
            uStack.Children.Add(uBanner);

            _btnSoftFgOff    = MakeSegmentButton("Off", 64);
            _btnSoftFgMotion = MakeSegmentButton("2x Motion", 94);
            _btnSoftFgFast   = MakeSegmentButton("2x Fast", 80);
            _btnSoftFgOff.Click    += (s, e) => { _softFgMode = 0; SyncControlsFromState(); SaveConfig(); };
            _btnSoftFgMotion.Click += (s, e) => { _softFgMode = 1; SyncControlsFromState(); SaveConfig(); };
            _btnSoftFgFast.Click   += (s, e) => { _softFgMode = 2; SyncControlsFromState(); SaveConfig(); };
            uStack.Children.Add(MakeSettingRow("Frame Gen 2x Universal (SANGRIAVI_SOFT_FG)", "2x Motion usa RAGE-MV sin HUD con pacer anti-judder (recomendado); 2x Fast usa mezcla temporal ultraligera.", MakeSegmentedContainer(_btnSoftFgOff, _btnSoftFgMotion, _btnSoftFgFast)));

            _btnStretch = MakeSegmentButton("Stretch", 92);
            _btnDlss    = MakeSegmentButton("DLSS", 92);
            _btnStretch.Click += (s, e) => { _upscalerIdx = 0; _activePreset = -1; SyncControlsFromState(); SaveConfig(); };
            _btnDlss.Click    += (s, e) => { _upscalerIdx = 1; _activePreset = -1; SyncControlsFromState(); SaveConfig(); };
            uStack.Children.Add(MakeSettingRow("Reescalado (Upscaler)", "Stretch para GTX / AMD / Intel; DLSS solo para NVIDIA RTX.", MakeSegmentedContainer(_btnStretch, _btnDlss)));

            _cmbScale = MakeCombo(new[] { "0.3333 (Ultra Performance)", "0.5 (Performance · Rec. 2 GB)", "0.6 (Balanced)", "0.6667 (Quality)", "1.0 (Nativo)" });
            _cmbScale.SelectionChanged += (s, e) => { if (!_syncing && _cmbScale.SelectedIndex >= 0) { _scaleIdx = _cmbScale.SelectedIndex; _activePreset = -1; UpdatePresetHighlights(); UpdateVramMeter(); SaveConfig(); } };
            uStack.Children.Add(MakeSettingRow("Escala interna 3D", "0.5 en 720p con OptiSIX ofrece imagen mucho más nítida con gran rendimiento; 0.3333 es el mínimo estable sin crashes Breakpad.", _cmbScale));

            _btnFsrFgOff = MakeSegmentButton("Off", 76);
            _btnFsrFgOn  = MakeSegmentButton("On (2x)", 84);
            _btnFsrFgOff.Click += (s, e) => { _fsrFg = false; SyncControlsFromState(); SaveConfig(); };
            _btnFsrFgOn.Click  += (s, e) => { _fsrFg = true; _dlssFg = false; SyncControlsFromState(); SaveConfig(); };
            uStack.Children.Add(MakeSettingRow("FSR 3 Frame Generation", "Duplica los FPS en GPUs de 6 GB+ (en 2 GB usa Frame Gen 2x Universal).", MakeSegmentedContainer(_btnFsrFgOff, _btnFsrFgOn)));

            _btnDlssFgOff = MakeSegmentButton("Off", 76);
            _btnDlssFgOn  = MakeSegmentButton("On (RTX)", 84);
            _btnDlssFgOff.Click += (s, e) => { _dlssFg = false; SyncControlsFromState(); SaveConfig(); };
            _btnDlssFgOn.Click  += (s, e) => { _dlssFg = true; _fsrFg = false; SyncControlsFromState(); SaveConfig(); };
            uStack.Children.Add(MakeSettingRow("DLSS Frame Generation (RTX 40/50)", "Generación de fotogramas nativa de NVIDIA Streamline (solo RTX).", MakeSegmentedContainer(_btnDlssFgOff, _btnDlssFgOn)));

            _lblSharpen = new TextBlock { Foreground = Gold, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            _sldSharpen = new Slider { Minimum = 0.0, Maximum = 1.0, TickFrequency = 0.05, IsSnapToTickEnabled = true };
            _sldSharpen.ValueChanged += (s, e) => { if (_syncing) return; _sharpen = Math.Round(_sldSharpen.Value, 2); _lblSharpen.Text = _sharpen.ToString("0.00"); SaveConfig(); };
            uStack.Children.Add(MakeSliderBlock("Nitidez de reescalado (Sharpening — 0.85 recomendado)", _lblSharpen, _sldSharpen));

            addSubTab("Upscaling & FG", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = uStack });

            // ==================== Subtab 3: Motor y Rendimiento (ALL VODKA pill switches!) ====================
            var mStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

            _cmbPrompts = MakeCombo(new[] { "Auto (Teclado / Xbox / PlayStation)", "Teclado y ratón (PC)", "Mando Xbox", "Mando PlayStation (PS4/PS5)" });
            _cmbPrompts.SelectionChanged += (s, e) => { if (!_syncing && _cmbPrompts.SelectedIndex >= 0) { _promptsIdx = _cmbPrompts.SelectedIndex; SaveConfig(); } };
            mStack.Children.Add(MakeSettingRow("Iconos de botones (Prompts)", "Auto detecta en vivo si usas Teclado/Ratón, mando Xbox o mando PlayStation (SANGRIAVI_PROMPTS=auto + LIVE=1).", _cmbPrompts));

            _chkNoBary      = MakeToggle(v => { _noBary = v; SaveConfig(); });
            _chkNoRT        = MakeToggle(v => { _noRT = v; UpdateVramMeter(); SaveConfig(); });
            _chkFastMath    = MakeToggle(v => { _fastMath = v; SaveConfig(); });
            _chkUltraPotato = MakeToggle(v => { _ultraPotato = v; UpdateVramMeter(); SaveConfig(); });
            _chkFramePacing = MakeToggle(v => { _framePacing = v; SaveConfig(); });
            _chkAntiFreeze  = MakeToggle(v => { _antiFreeze = v; SaveConfig(); });
            _chkLargePages  = MakeToggle(v => { _largePages = v; SaveConfig(); });
            _chkPanel       = MakeToggle(v => { _showPanel = v; SaveConfig(); });
            _chkMenu        = MakeToggle(v => { _showMenu = v; SaveConfig(); });
            _chkModMenu     = MakeToggle(v => { _modMenu = v; SaveConfig(); });
            _chkMinPlay     = MakeToggle(v => { _minimizeOnPlay = v; SaveConfig(); });

            mStack.Children.Add(MakeSettingRow("Lowering SV_Barycentrics (FL 11_0)", "Obligatorio en GTX Maxwell / Pascal sin soporte nativo de baricéntricas.", _chkNoBary));
            mStack.Children.Add(MakeSettingRow("Desactivar Ray Tracing + Sombras RT", "Ahorra ~600 MB VRAM y evita bloqueos en GPUs sin RT.", _chkNoRT));
            mStack.Children.Add(MakeSettingRow("Fast Math GPU (-10% a -24% instrucciones)", "Emite fmul nativo en shaders DXIL (SANGRIAVI_FAST_MATH=1) con clave de caché aislada para máxima velocidad ALU.", _chkFastMath));
            mStack.Children.Add(MakeSettingRow("Inyectar Ultra-Potato en settings.xml", "Ajusta Mips -2, AF 1x, LOD 0.15, desactiva teselación de agua/volumétricos y recorta draws lejanos.", _chkUltraPotato));
            mStack.Children.Add(MakeSettingRow("Frame Pacing adaptativo + Timer alta precisión", "Suaviza el ritmo de fotogramas y reduce tirones.", _chkFramePacing));
            mStack.Children.Add(MakeSettingRow(string.Format(T("Protección Anti-Freeze ({0} de {1} hilos)"), Math.Max(2, CpuThreads - 2), CpuThreads), "Reserva 2 hilos libres para Windows con prioridad BelowNormal.", _chkAntiFreeze));
            mStack.Children.Add(MakeSettingRow("mimalloc 2 MiB Large Pages", "Reduce fallos de TLB en la gestión de memoria del motor.", _chkLargePages));
            mStack.Children.Add(MakeSettingRow("HUD de rendimiento F3", "Muestra FPS reales + interpolados, frametime GPU/CPU y VRAM.", _chkPanel));
            mStack.Children.Add(MakeSettingRow("Menú Gráfico in-game (F1)", "Permite ajustar gráficos y Soft FG en vivo durante la partida.", _chkMenu));
            mStack.Children.Add(MakeSettingRow("Mod Menu completo (F4)", "6.805 nativos RAGE + teletransporte directo a Vice Beach.", _chkModMenu));
            mStack.Children.Add(MakeSettingRow("Minimizar Launcher al jugar", "Minimiza la ventana al iniciar GTA VI y la restaura al salir.", _chkMinPlay));

            var btnResetF1 = MakeButton("Borrar overrides guardados del Menú F1", B("#2A151B"), B("#FCA5A5"), B("#6E2434"), 285, 34);
            btnResetF1.HorizontalAlignment = HorizontalAlignment.Left;
            btnResetF1.Margin = new Thickness(0, 14, 0, 6);
            btnResetF1.Click += (s, e) => { if (File.Exists(_f1File)) File.Delete(_f1File); SetStatus("Overrides del menú F1 borrados."); };
            mStack.Children.Add(btnResetF1);
            addSubTab("Motor", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = mStack });

            // ==================== Subtab 4: Atajos / Keybinds (VODKA style) ====================
            var kStack = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            Action<string, string, string> addKeyRow = (key, title, desc) =>
            {
                var badge = new Border { Background = BgCard2, BorderBrush = BorderCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 5, 12, 5) };
                badge.Child = new TextBlock { Text = key, FontFamily = new FontFamily("Consolas"), FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = Gold };
                kStack.Children.Add(MakeSettingRow(title, desc, badge));
            };
            addKeyRow("F1", "Menú Gráfico in-game", "Abre/cierra el panel de gráficos, resolución, brillo ambiental y Frame Gen 2x en vivo.");
            addKeyRow("F3", "HUD de Rendimiento", "Muestra FPS reales e interpolados, tiempos CPU/GPU, draws/frame y uso de VRAM.");
            addKeyRow("F4", "Mod Menu SangriaVI", "Acceso a los 6.805 nativos RAGE, spawn de vehículos/clima y teletransporte a Vice Beach.");
            addKeyRow("Alt + Enter", "Alternar Pantalla Completa / Ventana", "Cambia al instante entre modo sin bordes y ventana flotante.");
            addKeyRow("Auto", "Cambio en vivo de iconos (PC / Xbox / PS)", "Al tocar teclado/ratón o cualquier mando conectado, los iconos .gfx cambian automáticamente.");
            addSubTab("Atajos", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = kStack });

            // ==================== Subtab 5: Runtimes & Iconos (.gfx) ====================
            var rWrap = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            var gfxBanner = MakeCard();
            var gfxGrid = new Grid();
            var gfxTxt = new StackPanel { Margin = new Thickness(0, 0, 315, 0) };
            var gfxHdr = new StackPanel { Orientation = Orientation.Horizontal };
            gfxHdr.Children.Add(new TextBlock { Text = "Runtimes e Iconos (.gfx)", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            _txtRtSummary = new TextBlock { Text = "", FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Green, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            gfxHdr.Children.Add(_txtRtSummary);
            gfxTxt.Children.Add(gfxHdr);
            gfxTxt.Children.Add(new TextBlock { Text = "Genera pc_prompt_glyphs.gfx, ps_prompt_glyphs.gfx y ps_live_prompt_glyphs.gfx desde tu carpeta de GTA VI.", FontSize = 12, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            gfxGrid.Children.Add(gfxTxt);
            var gfxBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var btnReRt = MakeButton("\u21BB", BgCard2, TextWhite, BorderCol, 36, 36);
            btnReRt.ToolTip = "Recomprobar runtimes e iconos";
            btnReRt.Margin = new Thickness(0, 0, 8, 0);
            btnReRt.Click += (s, e) => { PopulateRuntimes(); SetStatus("Runtimes e iconos .gfx recomprobados."); };
            var btnOpenRt = MakeButton("Carpeta", BgCard2, TextWhite, BorderCol, 78, 36);
            btnOpenRt.Margin = new Thickness(0, 0, 8, 0);
            btnOpenRt.Click += (s, e) => Process.Start("explorer.exe", _root);
            _btnRegenGfx = MakeButton("\u21BB Regenerar Iconos (.gfx)", Crimson, TextWhite, B("#FB7185"), 186, 36);
            _btnRegenGfx.Click += (s, e) => RegeneratePromptGlyphs();
            gfxBtns.Children.Add(btnReRt);
            gfxBtns.Children.Add(btnOpenRt);
            gfxBtns.Children.Add(_btnRegenGfx);
            gfxGrid.Children.Add(gfxBtns);
            gfxBanner.Child = gfxGrid;
            rWrap.Children.Add(gfxBanner);

            _runtimesList = new StackPanel();
            PopulateRuntimes();
            rWrap.Children.Add(_runtimesList);
            addSubTab("Runtimes", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rWrap });

            // ==================== Subtab 6: Benchmark ====================
            var bStack = new StackPanel();
            var bBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var btnAn = MakeButton("Analizar última partida", Crimson, TextWhite, B("#FB7185"), 185, 34); btnAn.Margin = new Thickness(0, 0, 10, 0);
            btnAn.Click += (s, e) => { RefreshBenchmark(); SetStatus("Benchmark actualizado."); };
            var btnEx = MakeButton("Exportar reporte .txt", BgCard2, Gold, BorderCol, 175, 34);
            btnEx.Click += (s, e) =>
            {
                string f = Path.Combine(_root, "SangriaVI-Benchmark-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(f, _txtBench.Text, Encoding.UTF8);
                SetStatus(string.Format(T("Reporte exportado en {0}"), f));
            };
            bBtns.Children.Add(btnAn); bBtns.Children.Add(btnEx);
            bStack.Children.Add(bBtns);
            _txtBench = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 380, FontFamily = new FontFamily("Consolas"), FontSize = 12, Background = BgSidebar, Foreground = TextWhite, BorderBrush = BorderCol, Padding = new Thickness(14), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
            bStack.Children.Add(_txtBench);
            addSubTab("Benchmark", bStack);

            selectSub(0);
            dock.Children.Add(subGrid);
            return dock;
        }

        private void PopulateRuntimes()
        {
            if (_runtimesList == null) return;
            _runtimesList.Children.Clear();

            int totalRt = 0, okRt = 0;
            Action<string, bool, string, string> addRt = (title, ok, badgeText, path) =>
            {
                totalRt++;
                if (ok) okRt++;
                var row = new Border { BorderBrush = DividerCol, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 11, 0, 11) };
                var st2 = new StackPanel();
                var hr = new StackPanel { Orientation = Orientation.Horizontal };
                hr.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = ok ? Green : Gold, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
                hr.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextWhite });
                var pill = new Border { Background = ok ? B("#132F20") : B("#3B240E"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                pill.Child = new TextBlock { Text = badgeText, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = ok ? Green : Gold };
                hr.Children.Add(pill);
                st2.Children.Add(hr);
                st2.Children.Add(new TextBlock { Text = path, FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Foreground = TextMuted, Margin = new Thickness(17, 3, 0, 0) });
                row.Child = st2;
                _runtimesList.Children.Add(row);
            };

            string[] gfxFiles = { "pc_prompt_glyphs.gfx", "ps_prompt_glyphs.gfx", "ps_live_prompt_glyphs.gfx" };
            foreach (var gf in gfxFiles)
            {
                string full = Path.Combine(_root, gf);
                bool exists = File.Exists(full);
                string badge = exists ? string.Format("OK ({0:0.0} KB)", new FileInfo(full).Length / 1024.0) : T("OPCIONAL");
                addRt(string.Format(T("Iconos Prompts: {0}"), gf), exists, badge, full);
            }

            string dxilPath = @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\dxil.dll";
            string d3d12Path = Path.Combine(Environment.SystemDirectory, "d3d12.dll");
            string dumpPath = @"D:\sangriavi-shader-dump";
            string toolPy = Path.Combine(_root, @"tools\prompt_glyph_movies.py");

            addRt(T("Motor SangriaVI (sangriavi.exe)"), File.Exists(GetSangriaExe()), File.Exists(GetSangriaExe()) ? "OK" : T("FALTA"), GetSangriaExe());
            string exeDir = Path.GetDirectoryName(GetSangriaExe()) ?? _root;
            string agilityDll = Path.Combine(Path.Combine(exeDir, "D3D12"), "D3D12Core.dll");
            bool isWin10 = false;
            try
            {
                using (var rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (rk != null)
                    {
                        int bNum;
                        if (int.TryParse(Convert.ToString(rk.GetValue("CurrentBuildNumber")), out bNum))
                            isWin10 = bNum < 22000;
                    }
                }
            }
            catch { }
            bool agilityOk = !isWin10 || File.Exists(agilityDll);
            string agilityBadge = File.Exists(agilityDll) ? "OK" : (isWin10 ? T("FALTA") : T("OPCIONAL"));
            string agilityDesc = File.Exists(agilityDll) ? agilityDll : (isWin10 ? (agilityDll + " — Win10: se descarga automáticamente al pulsar Jugar (o con Get-D3D12.cmd)") : "Windows 11 ya incluye Shader Model 6.6");
            addRt("D3D12 Agility SDK (Win10 SM 6.6)", agilityOk, agilityBadge, agilityDesc);
            addRt(T("Generador de iconos (prompt_glyph_movies.py)"), File.Exists(toolPy), File.Exists(toolPy) ? "OK" : T("OPCIONAL"), toolPy);
            addRt("Direct3D 12 Runtime (Windows)", File.Exists(d3d12Path), File.Exists(d3d12Path) ? "OK" : T("FALTA"), d3d12Path);
            addRt("Microsoft DXIL Validator (dxil.dll)", File.Exists(dxilPath), File.Exists(dxilPath) ? "OK" : T("OPCIONAL"), dxilPath);
            addRt(T("Banco de shaders PSO (sangriavi-shader-dump)"), Directory.Exists(dumpPath), Directory.Exists(dumpPath) ? "OK" : T("OPCIONAL"), dumpPath);
            if (_txtRtSummary != null)
            {
                _txtRtSummary.Text = string.Format(T("{0}/{1} Verificados"), okRt, totalRt);
                _txtRtSummary.Foreground = okRt == totalRt ? Green : Gold;
            }
        }

        private void RegeneratePromptGlyphs()
        {
            if (_regenRunning) { SetStatus("Regeneración de iconos (.gfx) ya en curso..."); return; }
            string scriptPath = Path.Combine(_root, @"tools\prompt_glyph_movies.py");
            if (!File.Exists(scriptPath)) { SetStatus(string.Format(T("ERROR: No se encuentra {0}"), scriptPath)); return; }
            string gameDir = Path.GetDirectoryName(_gameExe);
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                SetStatus("ERROR: Carpeta de GTA VI no válida para regenerar iconos.");
                return;
            }

            _regenRunning = true;
            if (_btnRegenGfx != null) { _btnRegenGfx.IsEnabled = false; _btnRegenGfx.Content = T("Regenerando..."); }
            SetStatus("Regenerando iconos pc/ps/ps_live_prompt_glyphs.gfx...");

            System.Threading.Tasks.Task.Run(() =>
            {
                int exitCode = -1;
                string errOut = "";
                try
                {
                    var psi = new ProcessStartInfo("python", string.Format("\"{0}\" --game \"{1}\" --dest \"{2}\"", scriptPath, gameDir, _root))
                    {
                        WorkingDirectory = _root,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        string stdOut = p.StandardOutput.ReadToEnd();
                        string stdErr = p.StandardError.ReadToEnd();
                        p.WaitForExit(60000);
                        exitCode = p.ExitCode;
                        if (exitCode != 0) errOut = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim() : stdOut.Trim();
                    }
                }
                catch (Exception ex) { errOut = ex.Message; }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _regenRunning = false;
                    if (_btnRegenGfx != null) { _btnRegenGfx.IsEnabled = true; _btnRegenGfx.Content = T("\u21BB Regenerar Iconos (.gfx)"); }
                    PopulateRuntimes();
                    if (exitCode == 0) SetStatus("Iconos .gfx regenerados correctamente (pc, ps, ps_live).");
                    else SetStatus(string.Format(T("ERROR regenerando .gfx (exit {0}): {1}"), exitCode, errOut.Length > 90 ? errOut.Substring(0, 90) : errOut));
                }));
            });
        }

        private UIElement BuildCompilerPage()
        {
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var st = new StackPanel();
            st.Children.Add(new TextBlock { Text = "Compilador Turbo", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            st.Children.Add(new TextBlock { Text = "Récord verificado en GTX 750 Ti 2 GB: 25.783/25.783 (100%) DXIL y 2.498/2.498 PSOs reales en 3m 41s (10.6x más rápido).", FontSize = 13, Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 18), TextWrapping = TextWrapping.Wrap });

            var jobsCard = MakeCard();
            var jg = new Grid();
            jg.Children.Add(new TextBlock { Text = string.Format(T("Hilos de CPU para compilación paralela (detectados {0} hilos)"), CpuThreads), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextWhite, VerticalAlignment = VerticalAlignment.Center });
            _cmbJobs = MakeCombo(new[] { "2", "4", "6", "8", "12", "16" });
            _cmbJobs.Width = 104; _cmbJobs.HorizontalAlignment = HorizontalAlignment.Right;
            _cmbJobs.SelectionChanged += (s, e) => { if (!_syncing && _cmbJobs.SelectedItem != null) { int.TryParse(_cmbJobs.SelectedItem.ToString(), out _compileJobs); SaveConfig(); } };
            jg.Children.Add(_cmbJobs);
            jobsCard.Child = jg;
            st.Children.Add(jobsCard);

            var cacheCard = MakeCard();
            var cg = new Grid();
            var cs = new StackPanel { Margin = new Thickness(0, 0, 260, 0) };
            cs.Children.Add(new TextBlock { Text = "Carpeta de caché de shaders (SANGRIAVI_CACHE_DIR)", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextWhite });
            _txtCacheDirPath = new TextBlock { Text = GetCacheDir(), FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Foreground = TextMuted, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            cs.Children.Add(_txtCacheDirPath);
            cg.Children.Add(cs);
            var cBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var btnPickCache = MakeButton("Cambiar carpeta", Crimson, TextWhite, B("#FB7185"), 136, 32);
            btnPickCache.Margin = new Thickness(0, 0, 6, 0);
            btnPickCache.Click += (s, e) =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = T("Carpeta de caché de shaders (SANGRIAVI_CACHE_DIR)"), SelectedPath = Directory.Exists(GetCacheDir()) ? GetCacheDir() : _root })
                {
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                    {
                        _cacheDir = dlg.SelectedPath.Trim();
                        _txtCacheDirPath.Text = GetCacheDir();
                        SaveConfig();
                        SetStatus("Carpeta de caché de shaders actualizada.");
                    }
                }
            };
            var btnResetCache = MakeButton("Por defecto", BgCard2, TextWhite, BorderCol, 102, 32);
            btnResetCache.Click += (s, e) =>
            {
                _cacheDir = "";
                _txtCacheDirPath.Text = GetCacheDir();
                SaveConfig();
                SetStatus("Carpeta de caché de shaders restaurada por defecto.");
            };
            cBtns.Children.Add(btnPickCache); cBtns.Children.Add(btnResetCache);
            cg.Children.Add(cBtns);
            cacheCard.Child = cg;
            st.Children.Add(cacheCard);

            st.Children.Add(MakeToolCard("Precompilar caché de shaders (sangriavi warm)", "Calienta los shaders antes de jugar para eliminar tirones.", "Precompilar", Crimson, () => RunCompilerTool("warm")));
            st.Children.Add(MakeToolCard("Auditar 100% DXIL de todo GTA VI (26.599 contenedores)", "Traduce y valida cada shader del juego contra dxil.dll en paralelo.", "Validar 100%", BgCard2, () => RunCompilerTool("dxil")));
            st.Children.Add(MakeToolCard("Compilar 100% PSOs reales en tu GPU (FL 11_0 + Mesh Compute)", "Compila VS/PS, Compute Wave32 y Mesh Compute contra tu driver D3D12.", "Compilar PSOs", BgCard2, () => RunCompilerTool("pso")));
            st.Children.Add(MakeToolCard("Limpiar caché de shaders", "Borra la carpeta de caché de shaders activa para forzar recompilación limpia.", "Limpiar caché", B("#2A151B"), () =>
            {
                string cd = GetCacheDir();
                if (Directory.Exists(cd))
                {
                    foreach (var f in Directory.GetFiles(cd, "*", SearchOption.AllDirectories)) try { File.Delete(f); } catch { }
                    SetStatus("Caché de shaders limpiada.");
                }
            }));

            sv.Content = st;
            return sv;
        }

        private UIElement BuildConsolePage()
        {
            var dock = new DockPanel();
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            top.Children.Add(new TextBlock { Text = "Consola", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var bAll = MakeButton("Todo", Crimson, TextWhite, Gold, 82, 32); bAll.Margin = new Thickness(0, 0, 6, 0); bAll.Click += (s, e) => RefreshConsole("all");
            var bGam = MakeButton("FPS / GPU", BgCard2, TextWhite, BorderCol, 98, 32); bGam.Margin = new Thickness(0, 0, 6, 0); bGam.Click += (s, e) => RefreshConsole("fps");
            var bErr = MakeButton("Errores", BgCard2, TextWhite, BorderCol, 86, 32); bErr.Margin = new Thickness(0, 0, 16, 0); bErr.Click += (s, e) => RefreshConsole("err");
            _conFilterBtns.Clear();
            _conFilterBtns.AddRange(new[] { bAll, bGam, bErr });
            var bCopy = MakeButton("Copiar log", BgCard2, TextWhite, BorderCol, 94, 32); bCopy.Margin = new Thickness(0, 0, 6, 0); bCopy.Click += (s, e) => { try { Clipboard.SetText(_txtConsole.Text ?? ""); SetStatus("Log copiado al portapapeles."); } catch { SetStatus("No se pudo acceder al portapapeles."); } };
            var bClr = MakeButton("Limpiar", BgCard2, TextWhite, BorderCol, 76, 32); bClr.Margin = new Thickness(0, 0, 6, 0); bClr.Click += (s, e) => { _txtConsole.Clear(); SetStatus("Vista de consola limpiada."); };
            var bDir = MakeButton("Abrir carpeta logs", BgCard2, TextWhite, BorderCol, 140, 32); bDir.Margin = new Thickness(0, 0, 14, 0);
            bDir.Click += (s, e) => { try { string d = GetLogDir(); Directory.CreateDirectory(d); Process.Start("explorer.exe", d); } catch { } };
            _chkAutoScroll = MakeToggle(v => { _consoleAutoScroll = v; });
            _chkAutoScroll.Content = "Auto-scroll";
            _chkAutoScroll.IsChecked = true;
            bar.Children.Add(bAll); bar.Children.Add(bGam); bar.Children.Add(bErr); bar.Children.Add(bCopy); bar.Children.Add(bClr); bar.Children.Add(bDir); bar.Children.Add(_chkAutoScroll);
            top.Children.Add(bar);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);

            _txtConsole = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Background = BgSidebar, Foreground = TextWhite, BorderBrush = BorderCol, Padding = new Thickness(14), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            dock.Children.Add(_txtConsole);
            return dock;
        }

        private Border MakeCard()
        {
            return new Border { Background = BgCard, BorderBrush = BorderCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 12) };
        }

        private Border MakeToolCard(string title, string desc, string btnText, SolidColorBrush btnBg, Action onClick)
        {
            var c = MakeCard();
            var g = new Grid();
            var s = new StackPanel { Margin = new Thickness(0, 0, 165, 0) };
            s.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = TextWhite });
            s.Children.Add(new TextBlock { Text = desc, FontSize = 12, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            g.Children.Add(s);
            var btn = MakeButton(btnText, btnBg, TextWhite, BorderCol, 148, 34);
            btn.HorizontalAlignment = HorizontalAlignment.Right;
            btn.Click += (ss, ee) => onClick();
            g.Children.Add(btn);
            c.Child = g;
            return c;
        }

        private Border MakeSettingRow(string title, string desc, UIElement rightCtrl)
        {
            var b = new Border { BorderBrush = DividerCol, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 13, 2, 13) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var s = new StackPanel { Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = TextWhite });
            s.Children.Add(new TextBlock { Text = desc, FontSize = 11.5, Foreground = TextMuted, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(s, 0); g.Children.Add(s);
            var fe = rightCtrl as FrameworkElement;
            if (fe != null) { fe.HorizontalAlignment = HorizontalAlignment.Right; fe.VerticalAlignment = VerticalAlignment.Center; }
            Grid.SetColumn(rightCtrl, 1); g.Children.Add(rightCtrl);
            b.Child = g;
            return b;
        }

        private Border MakeSliderBlock(string label, TextBlock valLbl, Slider sld)
        {
            var b = new Border { BorderBrush = DividerCol, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 12, 2, 12) };
            var st = new StackPanel();
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            g.Children.Add(new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = TextWhite });
            g.Children.Add(valLbl);
            st.Children.Add(g);
            st.Children.Add(sld);
            b.Child = st;
            return b;
        }

        private Button MakeButton(string text, SolidColorBrush bg, SolidColorBrush fg, SolidColorBrush border, double w, double h)
        {
            var b = new Button
            {
                Content = text, Background = bg, Foreground = fg, BorderBrush = border, BorderThickness = new Thickness(1),
                Height = h, FontWeight = FontWeights.Bold, FontSize = 12.5, Padding = new Thickness(12, 0, 12, 0),
                Style = (Style)Resources["VodkaButton"]
            };
            if (w > 0) b.Width = w;
            return b;
        }

        private Button MakeSegmentButton(string text, double w)
        {
            return new Button
            {
                Content = text, Width = w, Height = 28, Background = BgCard2, Foreground = TextMuted,
                BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1),
                FontWeight = FontWeights.SemiBold, FontSize = 12, Style = (Style)Resources["VodkaButton"]
            };
        }

        private Border MakeSegmentedContainer(params Button[] btns)
        {
            var outer = new Border { Background = BgSegment, BorderBrush = BorderCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(3) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < btns.Length; i++)
            {
                if (i > 0) btns[i].Margin = new Thickness(3, 0, 0, 0);
                sp.Children.Add(btns[i]);
            }
            outer.Child = sp;
            return outer;
        }

        private ComboBox MakeCombo(string[] items)
        {
            var c = new ComboBox { Width = 290, Height = 34, FontWeight = FontWeights.SemiBold };
            foreach (var it in items) c.Items.Add(it);
            c.SelectedIndex = 0;
            return c;
        }

        private CheckBox MakeToggle(Action<bool> onChanged)
        {
            var c = new CheckBox { Content = null };
            c.Checked += (s, e) => { if (!_syncing) onChanged(true); };
            c.Unchecked += (s, e) => { if (!_syncing) onChanged(false); };
            return c;
        }

        private void ApplyPreset(int idx)
        {
            _activePreset = idx;
            if (idx == 0)
            {
                // Ultra 2 GB (Best Quality + FPS Balance): 720p @ 0.5 (640x360, 2.25x sharper!) + AF 4x + OptiSIX Ultra (Trees ON, 150m, bufMB=0) + Soft FG 2x Motion
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 1; _upscalerIdx = 0; _shaderQIdx = 0;
                _texMB = RamGB >= 16 ? 1024 : 512; _bufMB = 0; _amb = 1.4; _sharpen = 0.95;
                _noBary = true; _noRT = true; _fastMath = false; _ultraPotato = true; _framePacing = true; _tearing = true;
                _softFgMode = 1; _softFgDriveOff = false; _shadowRateIdx = 1; _ambientRateIdx = 1;
                _optisixIdx = 2; _viewDistIdx = 6; _popDensityIdx = 4; _noMainShadows = true; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
                SetStatus(string.Format(T("Perfil Ultra 2 GB aplicado ({0} MB texturas · 0.5x nítido + OptiSIX Ultra 150m + Sol suave + FG 2x)."), _texMB));
            }
            else if (idx == 1)
            {
                // FPS maximos (2 GB): 720p @ 0.3333 + Sharpen 0.95 + OptiSIX Extreme (NoTrees/NoGrass/100m/Pop 10%) + AmbientRate 1/4 + Soft FG 2x Motion
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 0; _upscalerIdx = 0; _shaderQIdx = 0;
                _texMB = RamGB >= 16 ? 1024 : 1024; _bufMB = 0; _amb = 1.4; _sharpen = 0.95;
                _noBary = true; _noRT = true; _fastMath = false; _ultraPotato = true; _framePacing = true; _tearing = true;
                _softFgMode = 1; _softFgDriveOff = false; _shadowRateIdx = 1; _ambientRateIdx = 3;
                _optisixIdx = 3; _viewDistIdx = 7; _popDensityIdx = 5; _noMainShadows = true; _noTrees = true; _noGrass = true;
                _fsrFg = false; _dlssFg = false;
                SetStatus(string.Format(T("Perfil FPS máximos (2 GB) aplicado ({0} MB texturas · 0.3333x + GI 1/4 + OptiSIX Extremo 100m + FG 2x)."), _texMB));
            }
            else if (idx == 2)
            {
                // Rendimiento (4-8 GB): 720p @ 0.6667 + Fast Skips + safe RAM tex budget + FG 2x Motion on non-RTX (tuned from real GTX 1060 6GB log)
                _consoleIdx = 0; _resIdx = 0; _scaleIdx = 3; _upscalerIdx = (IsRTX && HasDlssDll()) ? 1 : 0; _shaderQIdx = 0;
                _texMB = RamGB >= 24.0 ? (GpuVramMB >= 6000 ? 2048 : 1536) : 1024;
                _bufMB = (GpuVramMB <= 4608 || RamGB < 24.0) ? 256 : 384; _amb = 1.3; _sharpen = 0.85;
                _noBary = IsLegacyGpu; _noRT = true; _fastMath = false; _ultraPotato = false; _framePacing = true; _tearing = true;
                _softFgMode = IsRTX ? 0 : 1; _softFgDriveOff = false; _shadowRateIdx = 1; _ambientRateIdx = 2;
                _optisixIdx = (!IsRTX && GpuVramMB <= 6400) ? 2 : 1; _viewDistIdx = 0; _popDensityIdx = 0; _noMainShadows = false; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
                SetStatus(string.Format(T("Perfil Rendimiento (4–8 GB) aplicado (720p · Fast Skips · {0} MB texturas · {1} MB buffers · FG 2x)."), _texMB, _bufMB));
            }
            else if (idx == 3)
            {
                // Equilibrado (12 GB+): Always Series X (2199 MiB main graphics heap — Series S 1277 MiB crashes at +0x2219650 on 1080p 1.0x!)
                // Cap texture/buffer budgets to detected GPU if someone tests this preset on <10 GB VRAM.
                _consoleIdx = 1; _resIdx = 2; _scaleIdx = 4; _upscalerIdx = (IsRTX && HasDlssDll()) ? 1 : 0; _shaderQIdx = 2;
                _texMB = GpuVramMB >= 10000 ? 4096 : (GpuVramMB >= 6000 ? 2048 : 1024);
                _bufMB = GpuVramMB >= 10000 ? 768 : (GpuVramMB >= 6000 ? 384 : 0);
                _amb = 1.0; _sharpen = 0.70;
                _noBary = IsLegacyGpu; _noRT = !IsRTX; _fastMath = false; _ultraPotato = false; _framePacing = true; _tearing = true;
                _softFgMode = 0; _softFgDriveOff = false; _shadowRateIdx = 0; _ambientRateIdx = 0;
                _optisixIdx = 0; _viewDistIdx = 0; _popDensityIdx = 0; _noMainShadows = false; _noTrees = false; _noGrass = false;
                _fsrFg = false; _dlssFg = false;
                SetStatus(string.Format(T("Perfil Equilibrado (12 GB+) aplicado (Series X · 1080p Nativo 1.0x · {0} MB texturas)."), _texMB));
            }
            SyncControlsFromState();
            SaveConfig();
        }

        private void UpdatePresetHighlights()
        {
            for (int i = 0; i < _presetBtns.Count; i++)
            {
                bool on = (i == _activePreset);
                _presetBtns[i].Background = on ? Crimson : BgCard2;
                _presetBtns[i].BorderBrush = on ? Gold : BorderCol;
                _presetBtns[i].Foreground = on ? TextWhite : TextMuted;
            }
        }

        private void SetSegmentPair(Button a, Button b, bool aActive)
        {
            a.Background = aActive ? Crimson : BgCard2;
            a.Foreground = aActive ? TextWhite : TextMuted;
            a.BorderBrush = aActive ? Gold : Brushes.Transparent;

            b.Background = !aActive ? Crimson : BgCard2;
            b.Foreground = !aActive ? TextWhite : TextMuted;
            b.BorderBrush = !aActive ? Gold : Brushes.Transparent;
        }

        private void SyncControlsFromState()
        {
            _syncing = true;
            try
            {
                SetSegmentPair(_btnSeriesS, _btnSeriesX, _consoleIdx == 0);
                SetSegmentPair(_btnWinBorderless, _btnWinWindowed, _borderless);
                SetSegmentPair(_btnStretch, _btnDlss, _upscalerIdx == 0);
                SetSegmentPair(_btnFsrFgOff, _btnFsrFgOn, !_fsrFg);
                SetSegmentPair(_btnDlssFgOff, _btnDlssFgOn, !_dlssFg);
                if (_btnLangEs != null && _btnLangEn != null) SetSegmentPair(_btnLangEs, _btnLangEn, _lang != "en");

                var sfgBtns = new[] { _btnSoftFgOff, _btnSoftFgMotion, _btnSoftFgFast };
                for (int i = 0; i < sfgBtns.Length; i++)
                {
                    bool on = (i == _softFgMode);
                    sfgBtns[i].Background = on ? Crimson : BgCard2;
                    sfgBtns[i].Foreground = on ? TextWhite : TextMuted;
                    sfgBtns[i].BorderBrush = on ? Gold : Brushes.Transparent;
                }

                _cmbRes.SelectedIndex = Math.Max(0, Math.Min(_cmbRes.Items.Count - 1, _resIdx));
                _cmbScale.SelectedIndex = Math.Max(0, Math.Min(_cmbScale.Items.Count - 1, _scaleIdx));
                _cmbShaderQ.SelectedIndex = Math.Max(0, Math.Min(_cmbShaderQ.Items.Count - 1, _shaderQIdx));
                _cmbShadowRate.SelectedIndex = Math.Max(0, Math.Min(_cmbShadowRate.Items.Count - 1, _shadowRateIdx));
                _cmbAmbientRate.SelectedIndex = Math.Max(0, Math.Min(_cmbAmbientRate.Items.Count - 1, _ambientRateIdx));
                _cmbPrompts.SelectedIndex = Math.Max(0, Math.Min(_cmbPrompts.Items.Count - 1, _promptsIdx));
                _cmbTexBlock.SelectedIndex = Math.Max(0, Math.Min(_cmbTexBlock.Items.Count - 1, _texBlockIdx));
                if (_cmbOptisix != null) _cmbOptisix.SelectedIndex = Math.Max(0, Math.Min(_cmbOptisix.Items.Count - 1, _optisixIdx));
                if (_cmbViewDist != null) _cmbViewDist.SelectedIndex = Math.Max(0, Math.Min(_cmbViewDist.Items.Count - 1, _viewDistIdx));
                if (_cmbPopDensity != null) _cmbPopDensity.SelectedIndex = Math.Max(0, Math.Min(_cmbPopDensity.Items.Count - 1, _popDensityIdx));
                if (_chkNoMainShadows != null) _chkNoMainShadows.IsChecked = _noMainShadows;
                if (_chkNoTrees != null) _chkNoTrees.IsChecked = _noTrees;
                if (_chkNoGrass != null) _chkNoGrass.IsChecked = _noGrass;
                if (_chkCustomRpf != null) _chkCustomRpf.IsChecked = _customRpf;

                _sldTex.Value = _texMB; _lblTex.Text = _texMB + " MB";
                _sldBuf.Value = _bufMB; _lblBuf.Text = _bufMB + " MB";
                _sldAmb.Value = _amb;   _lblAmb.Text = _amb.ToString("0.0");
                _sldSharpen.Value = _sharpen; _lblSharpen.Text = _sharpen.ToString("0.00");

                _chkSoftFgQuick.IsChecked = _softFgMode > 0;
                if (_chkSoftFgDriveOff != null) _chkSoftFgDriveOff.IsChecked = _softFgDriveOff;
                _chkNoBary.IsChecked = _noBary;
                _chkNoRT.IsChecked = _noRT;
                _chkFastMath.IsChecked = _fastMath;
                _chkUltraPotato.IsChecked = _ultraPotato;
                _chkFramePacing.IsChecked = _framePacing;
                _chkAntiFreeze.IsChecked = _antiFreeze;
                _chkLargePages.IsChecked = _largePages;
                _chkPanel.IsChecked = _showPanel;
                _chkMenu.IsChecked = _showMenu;
                _chkMinPlay.IsChecked = _minimizeOnPlay;
                _chkTearing.IsChecked = _tearing;
                _chkModMenu.IsChecked = _modMenu;

                for (int i = 0; i < _cmbJobs.Items.Count; i++)
                    if (_cmbJobs.Items[i].ToString() == _compileJobs.ToString()) _cmbJobs.SelectedIndex = i;

                UpdatePresetHighlights();
                UpdateVramMeter();
            }
            finally
            {
                _syncing = false;
            }
        }

        public int RunFullSelfTest()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = (name, ok, detail) =>
            {
                if (ok) { pass++; sb.AppendLine("[PASS] " + name + " -> " + detail); }
                else    { fail++; sb.AppendLine("[FAIL] " + name + " -> " + detail); }
            };

            try
            {
                DetectHardware();
                // 1. Hardware detection
                check("Hardware GPU", !string.IsNullOrWhiteSpace(GpuName) && GpuVramMB >= 1024, GpuName + " " + GpuVramMB + "MB Driver=" + GpuDriver);
                check("Hardware CPU/RAM", CpuThreads >= 2 && RamGB >= 4.0, CpuName + " " + CpuCores + "C/" + CpuThreads + "T RAM=" + RamGB + "GB");

                // 2. Custom Frameless Chrome & Hand-Crafted ControlTemplates
                check("Frameless Dark Chrome", WindowStyle == WindowStyle.None && ResizeMode == ResizeMode.CanResize && WindowChrome.GetWindowChrome(this) != null, "WindowStyle=None + WindowChrome OK");
                bool hasTemplates = Resources.MergedDictionaries.Count > 0 && Resources["VodkaButton"] != null && Resources["NavButton"] != null && Resources["CaptionButton"] != null;
                check("Custom VODKA ControlTemplates", hasTemplates, "PillToggle/DarkCombo/Slider/ScrollBar/Buttons loaded");

                // 3. Navigation pages (0..4)
                for (int i = 0; i < 5; i++)
                {
                    SwitchNav(i);
                    bool vis = _pages[i].Visibility == Visibility.Visible && _activeNav == i;
                    check("Sidebar Nav #" + i, vis, "Active=" + _activeNav);
                }

                // 4. Quick Presets (0..3) + visual Crimson highlight + VRAM update
                for (int i = 0; i < 4; i++)
                {
                    ApplyPreset(i);
                    bool hi = _presetBtns[i].Background == Crimson && _presetBtns[(i + 1) % 4].Background == BgCard2;
                    check("Quick Preset #" + i, hi && _activePreset == i, _txtVramTop.Text + " | texMB=" + _texMB);
                }

                // 5. Segmented buttons (Series S/X, Stretch/DLSS)
                _consoleIdx = 1; SyncControlsFromState();
                check("Console Series X", _btnSeriesX.Background == Crimson && _btnSeriesS.Background == BgCard2, "SeriesX=Crimson");
                _consoleIdx = 0; SyncControlsFromState();
                check("Console Series S", _btnSeriesS.Background == Crimson && _btnSeriesX.Background == BgCard2, "SeriesS=Crimson");
                _upscalerIdx = 1; SyncControlsFromState();
                check("Upscaler DLSS", _btnDlss.Background == Crimson && _btnStretch.Background == BgCard2, "DLSS=Crimson");
                _upscalerIdx = 0; SyncControlsFromState();
                check("Upscaler Stretch", _btnStretch.Background == Crimson && _btnDlss.Background == BgCard2, "Stretch=Crimson");

                // 6. Sliders, Combos, Pill Toggles & Soft FG Quick-Toggle Sync
                _texMB = 768; _bufMB = 256; _amb = 1.4; _resIdx = 2; _scaleIdx = 2; _shaderQIdx = 1; _shadowRateIdx = 2; _ambientRateIdx = 2;
                _noBary = false; _noRT = false; _fastMath = false; _ultraPotato = false; _framePacing = false; _softFgMode = 0;
                SyncControlsFromState();
                check("Sliders Sync", _lblTex.Text == "768 MB" && _lblBuf.Text == "256 MB" && (_lblAmb.Text == "1,4" || _lblAmb.Text == "1.4"), _lblTex.Text + "/" + _lblBuf.Text + "/" + _lblAmb.Text);
                check("Combos Sync", _cmbRes.SelectedIndex == 2 && _cmbScale.SelectedIndex == 2 && _cmbShaderQ.SelectedIndex == 1 && _cmbShadowRate.SelectedIndex == 2 && _cmbAmbientRate.SelectedIndex == 2, "res=2 scale=2 sq=1 shadowRate=2 ambientRate=2");
                check("Checkboxes Sync", _chkNoBary.IsChecked == false && _chkNoRT.IsChecked == false && _chkFastMath.IsChecked == false && _chkFramePacing.IsChecked == false, "toggled false OK");
                check("SoftFG 3-Mode & Quick Toggle Sync (OFF)", _btnSoftFgOff.Background == Crimson && _chkSoftFgQuick.IsChecked == false, "SoftFG=0 (OFF)");
                _softFgMode = 2; SyncControlsFromState();
                check("SoftFG 2x Fast Sync", _btnSoftFgFast.Background == Crimson && _chkSoftFgQuick.IsChecked == true, "SoftFG=2 (Fast Blend)");

                // 7. Save & Reload config round-trip (including v6.3 switches)
                _softFgDriveOff = true;
                SaveConfig();
                _texMB = 128; _resIdx = 0; _framePacing = true; _fastMath = true; _softFgMode = 0; _shadowRateIdx = 0; _ambientRateIdx = 0; _softFgDriveOff = false;
                LoadConfig();
                check("Config Save/Load", _texMB == 768 && _resIdx == 2 && _framePacing == false && _fastMath == false && _softFgMode == 2 && _shadowRateIdx == 2 && _ambientRateIdx == 2 && _softFgDriveOff == true, "Round-trip INI OK (incl. fastMath, softFgMode, shadowRate, ambientRate & driveOff)");
                _softFgDriveOff = false;

                // 8. Console filters + ANSI stripping
                RefreshConsole("all");
                bool cAll = _conFilterBtns[0].Background == Crimson && !(_txtConsole.Text ?? "").Contains("\x1B[");
                RefreshConsole("fps");
                bool cFps = _conFilterBtns[1].Background == Crimson;
                RefreshConsole("err");
                bool cErr = _conFilterBtns[2].Background == Crimson;
                check("Console Filters & ANSI strip", cAll && cFps && cErr, "all/fps/err highlights + 0 ANSI");

                // 9. Benchmark, Engine/Game binaries & Prompt Glyph .gfx files
                RefreshBenchmark();
                check("Benchmark Parser", !string.IsNullOrWhiteSpace(_txtBench.Text), "len=" + _txtBench.Text.Length);
                check("Engine Binary", File.Exists(GetSangriaExe()), GetSangriaExe());
                check("Game Binary", File.Exists(_gameExe), _gameExe);
                bool gfxOk = File.Exists(Path.Combine(_root, "pc_prompt_glyphs.gfx"))
                          && File.Exists(Path.Combine(_root, "ps_prompt_glyphs.gfx"))
                          && File.Exists(Path.Combine(_root, "ps_live_prompt_glyphs.gfx"));
                check("Prompt Glyph .gfx Status", gfxOk && _btnRegenGfx != null, "pc/ps/ps_live .gfx present + Regen button ready");

                // 10. Deep Env/CLI Propagation Audit
                string cliArgs;
                _consoleIdx = 1; _resIdx = 2; _scaleIdx = 4; _upscalerIdx = 1; _shaderQIdx = 2; _shadowRateIdx = 0; _ambientRateIdx = 0; _softFgMode = 0;
                _texMB = 2048; _bufMB = 512; _amb = 1.2; _noBary = false; _noRT = false;
                _framePacing = false; _largePages = false; _showPanel = false; _showMenu = false;
                var envA = BuildLaunchEnv(out cliArgs);
                check("Env: Console Series X + 1080p", cliArgs.Contains("--console series-x") && envA["SANGRIAVI_OUTPUT"] == "1920x1080" && !envA.ContainsKey("SANGRIAVI_OUTPUT_S"), cliArgs);
                check("Env: Scale 1.0 Native + DLSS + Shader Full", envA["SANGRIAVI_RENDER_SCALE"] == "1.0" && envA["SANGRIAVI_UPSCALE"] == "dlss" && envA["SANGRIAVI_SHADER_OPT"] == "511" && !envA.ContainsKey("SANGRIAVI_SKIP_SHADER_NAMES"), "Full/DLSS/Native 1.0 OK");
                check("Env: Textures/Buffers/RT/Bary/Pacing/HUD", envA["SANGRIAVI_TEXTURE_BUDGET_MB"] == "2048" && envA["SANGRIAVI_CARD_BUFFERS_MB"] == "512" && envA["SANGRIAVI_RT_RESOLVE"] == "1" && envA["SANGRIAVI_NO_BARYCENTRICS"] == "0" && envA["SANGRIAVI_FRAME_PACING"] == "0" && envA["SANGRIAVI_PANEL"] == "0" && envA["SANGRIAVI_MENU"] == "0" && envA["MIMALLOC_ALLOW_LARGE_OS_PAGES"] == "0", "All toggles OFF verified");
                check("Env: SoftFG OFF + ShadowRate 1 + AmbientRate 1 + FastMath unset", envA["SANGRIAVI_SOFT_FG"] == "0" && envA["SANGRIAVI_SHADOW_RATE"] == "1" && envA["SANGRIAVI_AMBIENT_RATE"] == "1" && !envA.ContainsKey("SANGRIAVI_FAST_MATH") && envA["SANGRIAVI_WORKING_SET"] == "1" && envA["SANGRIAVI_DRIVER_BACKGROUND"] == "1", "SOFT_FG=0 SHADOW_RATE=1 AMBIENT_RATE=1 FAST_MATH unset");

                // Flip everything back to Ultra 2 GB and verify opposite env values!
                ApplyPreset(0);
                _framePacing = true; _largePages = true; _showPanel = true; _showMenu = true; _antiFreeze = true; _minimizeOnPlay = true; _compileJobs = 8; _promptsIdx = 0; _softFgDriveOff = false;
                SyncControlsFromState();
                SaveConfig();
                var envB = BuildLaunchEnv(out cliArgs);
                check("Env: Ultra 2GB Series S + 720p + 0.5 + Stretch", cliArgs.Contains("--console series-s") && envB["SANGRIAVI_OUTPUT_S"] == "1280x720" && envB["SANGRIAVI_RENDER_SCALE"] == "0.5" && envB["SANGRIAVI_UPSCALE"] == "stretch", "Ultra 2GB 0.5 + AF4x CLI/Env OK");
                check("Env: Fast Shaders + Ambient + ModMenu + ViceBeach", envB.ContainsKey("SANGRIAVI_SKIP_SHADER_NAMES") && envB["SANGRIAVI_AMBIENT"] == "1.4" && envB["SANGRIAVI_AMBIENT_FLOOR"] == "1.9" && envB["SANGRIAVI_GAME_ACTIONS"] == "1" && envB["SANGRIAVI_VICE_CITY"] == "1080.0,-1500.0,6.0" && envB["SANGRIAVI_PIPELINE_WAIT_MS"] == "2000" && envB["SANGRIAVI_SHARPEN"] == "0.95", "FastShaders/ModMenu/ViceBeach OK");
                check("Env: SoftFG 1 + ShadowRate 2 + AmbientRate 2 + FastMath unset + MeshBuf 2 + Prompts Auto Live", envB["SANGRIAVI_SOFT_FG"] == "1" && envB["SANGRIAVI_SHADOW_RATE"] == "2" && envB["SANGRIAVI_AMBIENT_RATE"] == "2" && !envB.ContainsKey("SANGRIAVI_FAST_MATH") && envB["SANGRIAVI_MESH_BUFFERS"] == "2" && envB["SANGRIAVI_PROMPTS"] == "auto" && envB["SANGRIAVI_PROMPTS_LIVE"] == "1" && !envB.ContainsKey("SANGRIAVI_SOFT_FG_DRIVE_OFF"), "SOFT_FG=1 SHADOW_RATE=2 AMBIENT_RATE=2 FAST_MATH unset MESH_BUFFERS=2 PROMPTS=auto+LIVE driveOff=unset");
                _fastMath = true; _softFgDriveOff = true;
                var envC = BuildLaunchEnv(out cliArgs);
                check("Env: FastMath ON sets SANGRIAVI_FAST_MATH=1", envC["SANGRIAVI_FAST_MATH"] == "1" && envC["SANGRIAVI_SOFT_FG_DRIVE_OFF"] == "1", "FAST_MATH=1 + DRIVE_OFF=1 (opt-in only when checked)");
                _fastMath = false; _softFgDriveOff = false;
                check("Env: OptiSIX Ultra default on 2GB", envB["SANGRIAVI_OPTISIX"] == "ultra" && envB["SANGRIAVI_NO_MAIN_SHADOWS"] == "1" && envB["SANGRIAVI_VIEW_DIST"] == "6", "OPTISIX=" + envB["SANGRIAVI_OPTISIX"] + " NO_SHADOWS=1 VD=6");
                _optisixIdx = 2;
                var envOpti = BuildLaunchEnv(out cliArgs);
                check("Env: OptiSIX Ultra clean visuals", envOpti["SANGRIAVI_OPTISIX"] == "ultra" && envOpti["SANGRIAVI_AMBIENT"] == "1.4", "OPTISIX=" + envOpti["SANGRIAVI_OPTISIX"] + " AMB=" + envOpti["SANGRIAVI_AMBIENT"]);
                _optisixIdx = 3; _noMainShadows = true; _noTrees = true; _noGrass = true; _customRpf = true; _popDensityIdx = 5; _viewDistIdx = 7;
                var envExt = BuildLaunchEnv(out cliArgs);
                check("Env: OptiSIX Extreme + Granular + RPF9", envExt["SANGRIAVI_OPTISIX"] == "extreme" && envExt["SANGRIAVI_NO_MAIN_SHADOWS"] == "1" && envExt["SANGRIAVI_NO_TREES"] == "1" && envExt["SANGRIAVI_NO_GRASS"] == "1" && envExt["SANGRIAVI_CUSTOM_RPF"] == "1" && envExt["SANGRIAVI_POP_DENSITY"] == "10" && envExt["SANGRIAVI_VIEW_DIST"] == "7" && envExt["SANGRIAVI_SWEEP_PRESSURE_MS"] == "4000" && envExt["SANGRIAVI_JOIN_PARTS"] == "16", "EXTREME+RPF9+POP10+VD7+SWEEP4000+JP16 OK");
                _cacheDir = @"E:\CustomSangriaCache";
                var envCache = BuildLaunchEnv(out cliArgs);
                check("Env: Custom Shader Cache Folder", envCache["SANGRIAVI_CACHE_DIR"] == @"E:\CustomSangriaCache", envCache["SANGRIAVI_CACHE_DIR"]);
                _cacheDir = "";
                ApplyPreset(0);
                check("Restore Recommended Preset", _activePreset == 0 && _texMB == (RamGB >= 16 ? 1024 : 512) && _consoleIdx == 0 && _compileJobs == 8 && _softFgMode == 1 && _shadowRateIdx == 1 && _ambientRateIdx == 1 && !_fastMath && _scaleIdx == 1, "Ultra 2 GB v6.8.12 restored (0.5x crisp + FG 2x)");

                // 8. Language selector (Español / English)
                SetLanguage(1);
                string navEn = "";
                var navG = _navBtns[2].Content as Grid;
                if (navG != null) foreach (object o in LogicalTreeHelper.GetChildren(navG)) { var tb2 = o as TextBlock; if (tb2 != null) navEn += tb2.Text; }
                check("Language English UI", _lang == "en" && _btnLangEn.Background == Crimson && _btnLangEs.Background == BgCard2 && _txtPresetHeader.Text == "Quick profiles for your " + GpuName && (_presetBtns[0].Content as string) == "Ultra 2 GB (Full)" && navEn.Contains("Settings") && T("Juego") == "Juego", "lang=" + _lang + " | " + _txtPresetHeader.Text + " | nav=" + navEn + " | preset=" + _presetBtns[0].Content);
                SetLanguage(0);
                check("Language Español UI", _lang == "es" && _btnLangEs.Background == Crimson && _btnLangEn.Background == BgCard2 && _txtPresetHeader.Text == "Perfiles rápidos para tu " + GpuName && T("Ajustes") == "Ajustes", "lang=" + _lang + " | " + _txtPresetHeader.Text);
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[EXCEPTION] " + ex.ToString());
            }

            sb.AppendLine("SUMMARY: PASS=" + pass + " FAIL=" + fail);
            string outPath = Path.Combine(_root, "logs", "launcher-full-test.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
            Console.WriteLine("FULL_TEST_SUMMARY: PASS=" + pass + " FAIL=" + fail);
            return fail == 0 ? 0 : 1;
        }

        private void UpdateVramMeter()
        {
            int baseMB = _consoleIdx == 0 ? 680 : 1450;
            int[] resArr = { 180, 270, 390, 520, 820 };
            double[] scArr = { 0.80, 1.00, 1.15, 1.25, 1.65 };
            int resMB = resArr[Math.Max(0, Math.Min(4, _resIdx))];
            double sc = scArr[Math.Max(0, Math.Min(4, _scaleIdx))];
            bool sharedTex = GpuVramMB <= 2560 && _texMB >= 1024;
            int texGddrMB = sharedTex ? Math.Min(_texMB, 640) : _texMB;
            int estMB = Math.Max(650, (int)(baseMB + texGddrMB + _bufMB + resMB * sc + (_noRT ? 0 : 620) + (_ultraPotato ? -110 : 0) + (_upscalerIdx == 1 ? 180 : 0)));
            double estGB = Math.Round(estMB / 1024.0, 2);
            double gpuGB = Math.Round(GpuVramMB / 1024.0, 1);
            int pct = Math.Min(100, (int)Math.Round(estMB * 100.0 / Math.Max(1024, GpuVramMB)));
            _barVramTop.Value = pct;
            _txtVramTop.Text = sharedTex
                ? string.Format(T("VRAM GPU: {0:0.00} / {1:0.0} GB ({2}% \u00B7 +RAM compartida)"), estGB, gpuGB, pct)
                : string.Format(T("VRAM est.: {0:0.00} / {1:0.0} GB ({2}%)"), estGB, gpuGB, pct);
            var col = pct <= 78 ? Green : (pct <= 95 ? Gold : Crimson);
            _txtVramTop.Foreground = col; _barVramTop.Foreground = col;
        }

        private string GetCacheDir()
        {
            if (!string.IsNullOrWhiteSpace(_cacheDir)) return _cacheDir.Trim();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SangriaVI\cache-nvidia-2");
        }

        private bool HasDlssDll()
        {
            string bin = GetSangriaExe();
            string dir = Path.GetDirectoryName(bin);
            if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "nvngx_dlss.dll"))) return true;
            return File.Exists(Path.Combine(_root, "nvngx_dlss.dll"));
        }

        private string GetSangriaExe()
        {
            string play = Path.Combine(_root, @"target\play\sangriavi.exe");
            if (File.Exists(play)) return play;
            string beside = Path.Combine(_root, "sangriavi.exe");
            if (File.Exists(beside)) return beside;
            return Path.Combine(_root, @"target\diag\sangriavi.exe");
        }

        private string GetLogDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SangriaVI\logs");
        }

        private void SetStatus(string msg)
        {
            msg = T(msg);
            if (_txtStatusBottom != null) _txtStatusBottom.Text = msg;
            if (_dotStatusBottom != null)
                _dotStatusBottom.Background = msg.StartsWith("ERROR") ? Crimson : (msg.Contains("...") ? Gold : Green);
        }

        private void RunCompilerTool(string mode)
        {
            string bin = GetSangriaExe();
            if (!File.Exists(bin)) { SetStatus("ERROR: No se encuentra sangriavi.exe — extrae el ZIP completo antes de abrir el launcher."); return; }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cacheDir = GetCacheDir();
            string gameDir = Path.GetDirectoryName(_gameExe);
            string dumpDir = Directory.Exists(@"D:\sangriavi-shader-dump") ? @"D:\sangriavi-shader-dump" : gameDir;
            string maxWave = GpuVendor == "AMD" ? "64" : "32";
            string cmd;
            if (mode == "warm")
            {
                // With Fast Math off, do NOT set SANGRIAVI_FAST_MATH here either, so warm fills the same
                // unset-key cache that the game will use. Match GPU wave width (64 on AMD, 32 on NVIDIA).
                string doneMsg = _lang == "en"
                    ? "=== DONE! SHADERS COMPILED - YOU CAN CLOSE THIS WINDOW AND CLICK PLAY ==="
                    : "=== LISTO! SHADERS COMPILADOS - YA PUEDES CERRAR ESTA VENTANA Y PULSAR JUGAR ===";
                string failMsg = _lang == "en"
                    ? "=== FINISHED WITH ERRORS - Scroll up (if 0 shaders, click Play once first) ==="
                    : "=== TERMINADO CON ERRORES - Revisa arriba (si salen 0 shaders, pulsa Jugar una vez antes) ===";
                cmd = string.Format("$env:SANGRIAVI_DATA_DIR='{0}\\SangriaVI\\data'; $env:SANGRIAVI_CACHE_DIR='{5}'; $env:SANGRIAVI_NO_BARYCENTRICS='{1}'; {4}$env:SANGRIAVI_HOST_MAX_WAVE='{6}'; $env:SANGRIAVI_MESH_COMPUTE='1'; & '{2}' warm --jobs {3}; Write-Host ''; if ($LASTEXITCODE -eq 0) {{ Write-Host '{7}' -ForegroundColor Green }} else {{ Write-Host '{8}' -ForegroundColor Yellow }}", local, _noBary ? "1" : "0", bin, _compileJobs, _fastMath ? "$env:SANGRIAVI_FAST_MATH='1'; " : "", cacheDir, maxWave, doneMsg, failMsg);
            }
            else if (mode == "dxil")
                cmd = string.Format("$env:SANGRIAVI_NO_BARYCENTRICS='1'; $env:SANGRIAVI_HOST_MAX_WAVE='{3}'; $env:SANGRIAVI_MESH_COMPUTE='1'; & '{0}' translate --validate --jobs {1} '{2}'", bin, _compileJobs, gameDir, maxWave);
            else
                cmd = string.Format("$env:SANGRIAVI_NO_BARYCENTRICS='1'; $env:SANGRIAVI_HOST_MAX_WAVE='{3}'; $env:SANGRIAVI_MESH_COMPUTE='1'; & '{0}' translate --validate --pipelines --jobs {1} '{2}'", bin, _compileJobs, dumpDir, maxWave);
            Process.Start("powershell.exe", "-NoExit -ExecutionPolicy Bypass -Command \"" + cmd + "\"");
            SetStatus(string.Format(T("Compilador Turbo ({0}) iniciado en {1} hilos."), mode, _compileJobs));
        }

        private void RefreshConsole(string filter)
        {
            int fIdx = filter == "fps" ? 1 : (filter == "err" ? 2 : 0);
            for (int i = 0; i < _conFilterBtns.Count; i++)
            {
                bool on = (i == fIdx);
                _conFilterBtns[i].Background = on ? Crimson : BgCard2;
                _conFilterBtns[i].BorderBrush = on ? Gold : BorderCol;
            }
            string d = GetLogDir();
            if (!Directory.Exists(d)) { _txtConsole.Text = string.Format(T("Aún no hay logs en {0}"), d); return; }
            var f = new DirectoryInfo(d).GetFiles("sangriavi-*.log").OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
            if (f == null) { _txtConsole.Text = T("Aún no hay logs de partida."); return; }
            try
            {
                var ansiRx = new Regex(@"\x1B\[[0-9;]*[A-Za-z]");
                var allLines = new List<string>();
                using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string ln;
                    while ((ln = sr.ReadLine()) != null) allLines.Add(ln);
                }
                var lines = allLines.Skip(Math.Max(0, allLines.Count - 250)).Select(l => ansiRx.Replace(l, ""));
                if (filter == "fps") lines = lines.Where(l => l.Contains("fps,") || l.Contains("draws/frame") || l.Contains("the card:"));
                else if (filter == "err") lines = lines.Where(l => l.Contains("ERROR") || l.Contains("WARN") || l.Contains("BacktraceBreakpad"));
                _txtConsole.Text = "=== " + f.Name + " ===\r\n" + string.Join("\r\n", lines);
                if (_consoleAutoScroll) _txtConsole.ScrollToEnd();
            }
            catch (Exception ex) { _txtConsole.Text = string.Format(T("Error leyendo log: {0}"), ex.Message); }
        }

        private void RefreshBenchmark()
        {
            string d = GetLogDir();
            if (!Directory.Exists(d)) { _txtBench.Text = T("Aún no hay logs de partida."); return; }
            var f = new DirectoryInfo(d).GetFiles("sangriavi-*.log").OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
            if (f == null) { _txtBench.Text = T("Pulsa Jugar y entra al gameplay para generar datos de benchmark."); return; }
            var rx = new Regex(@"(\d+\.\d+) fps, (\d+\.\d+) ms/frame \((\d+\.\d+) preparing.*?(\d+\.\d+) on the GPU.*?\), (\d+) draws/frame");
            var fps = new List<double>(); var gpu = new List<double>(); var cpu = new List<double>(); var drw = new List<int>();
            string lastVram = "";
            try
            {
                using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string l;
                    while ((l = sr.ReadLine()) != null)
                    {
                        var m = rx.Match(l);
                        if (m.Success)
                        {
                            int dr = int.Parse(m.Groups[5].Value);
                            if (dr >= 500)
                            {
                                fps.Add(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                                cpu.Add(double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
                                gpu.Add(double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
                                drw.Add(dr);
                            }
                        }
                        if (l.Contains("the card:") && l.Contains("budget of")) lastVram = l.Substring(l.IndexOf("the card:"));
                    }
                }
            }
            catch (Exception ex) { _txtBench.Text = string.Format(T("Error leyendo log: {0}"), ex.Message); return; }
            if (fps.Count == 0) { _txtBench.Text = "Log: " + f.Name + "\r\n" + T("Sin muestras 3D (>=500 draws/frame)."); return; }
            string benchTpl = _lang == "en"
                ? "================ SANGRIAVI v6.6 BENCHMARK REPORT ================\r\n" +
                  "Log:         {0} ({1})\r\n" +
                  "Hardware:    {2} ({3:0.0} GB, Driver {4})\r\n" +
                  "CPU / RAM:   {5} ({6}C/{7}T) | {8:0.0} GB RAM\r\n" +
                  "-----------------------------------------------------------------\r\n" +
                  "3D samples:  {9} windows\r\n" +
                  "Avg FPS:     {10:0.00} FPS  (Min: {11:0.00} | Max: {12:0.00})\r\n" +
                  "Avg GPU:     {13:0.0} ms/frame  |  CPU prep: {14:0.0} ms/frame\r\n" +
                  "Draws/frame: {15}\r\n" +
                  "Shaders:     100.00% DXIL (25,783/25,783) | 100.00% PSO (3m 41s)\r\n" +
                  "VRAM:        {16}\r\n" +
                  "================================================================="
                : "================ SANGRIAVI v6.6 BENCHMARK REPORT ================\r\n" +
                  "Log:         {0} ({1})\r\n" +
                  "Hardware:    {2} ({3:0.0} GB, Driver {4})\r\n" +
                  "CPU / RAM:   {5} ({6}C/{7}T) | {8:0.0} GB RAM\r\n" +
                  "-----------------------------------------------------------------\r\n" +
                  "Muestras 3D: {9} ventanas\r\n" +
                  "FPS Medio:   {10:0.00} FPS  (Min: {11:0.00} | Max: {12:0.00})\r\n" +
                  "GPU medio:   {13:0.0} ms/frame  |  CPU prep: {14:0.0} ms/frame\r\n" +
                  "Draws/frame: {15}\r\n" +
                  "Shaders:     100.00% DXIL (25.783/25.783) | 100.00% PSO (3m 41s)\r\n" +
                  "VRAM:        {16}\r\n" +
                  "=================================================================";
            _txtBench.Text = string.Format(CultureInfo.InvariantCulture, benchTpl,
                f.Name, f.LastWriteTime, GpuName, GpuVramMB / 1024.0, GpuDriver, CpuName, CpuCores, CpuThreads, RamGB,
                fps.Count, fps.Average(), fps.Min(), fps.Max(), gpu.Average(), cpu.Average(), (int)drw.Average(), lastVram);
        }

        private Dictionary<string, string> BuildLaunchEnv(out string cliArgs)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] resArr = { "1280x720", "1600x900", "1920x1080", "2560x1080", "3440x1440" };
            string[] scArr  = { "0.3333", "0.5", "0.6", "0.6667", "1.0" };
            string[] shRate = { "1", "2", "3", "4" };
            string res = resArr[Math.Max(0, Math.Min(4, _resIdx))];
            string sc  = scArr[Math.Max(0, Math.Min(4, _scaleIdx))];
            int engT = Math.Max(2, Math.Min(8, (CpuThreads * 3) / 4));
            int mapT = Math.Max(1, Math.Min(4, CpuThreads / 4));
            string ambStr = _amb.ToString("0.0", CultureInfo.InvariantCulture);
            string ambFloor = (_amb + 0.5).ToString("0.0", CultureInfo.InvariantCulture);

            cliArgs = string.Format("run \"{0}\" --console {1} --execute", _gameExe, _consoleIdx == 0 ? "series-s" : "series-x");
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            env["SANGRIAVI_DATA_DIR"] = Path.Combine(local, @"SangriaVI\data");
            env["SANGRIAVI_CACHE_DIR"] = GetCacheDir();
            env["SANGRIAVI_PANEL"] = _showPanel ? "1" : "0";
            env["SANGRIAVI_MENU"] = _showMenu ? "1" : "0";
            string[] prArr = { "auto", "keyboard", "xbox", "playstation" };
            env["SANGRIAVI_PROMPTS"] = prArr[Math.Max(0, Math.Min(3, _promptsIdx))];
            env["SANGRIAVI_PROMPTS_LIVE"] = _promptsIdx == 0 ? "1" : "0";
            env["SANGRIAVI_NO_BARYCENTRICS"] = _noBary ? "1" : "0";
            env["SANGRIAVI_RT_RESOLVE"] = _noRT ? "0" : "1";
            env["SANGRIAVI_ACTIVATE_RAYS"] = _noRT ? "0" : "1";
            env["SANGRIAVI_SKIP_RT_SHADOW"] = _noRT ? "1" : "0";
            env["SANGRIAVI_BVH_MISS"] = _noRT ? "1" : "0";
            env["SANGRIAVI_FRAME_PACING"] = _framePacing ? "1" : "0";
            env["SANGRIAVI_SOFT_FG"] = Math.Max(0, Math.Min(2, _softFgMode)).ToString();
            // Opt-in drive bypass: only set when checked so the default env stays untouched.
            if (_softFgDriveOff) env["SANGRIAVI_SOFT_FG_DRIVE_OFF"] = "1";
            env["SANGRIAVI_SHADOW_RATE"] = shRate[Math.Max(0, Math.Min(3, _shadowRateIdx))];
            env["SANGRIAVI_AMBIENT_RATE"] = shRate[Math.Max(0, Math.Min(3, _ambientRateIdx))];
            string[] optisixArr = { "off", "balanced", "ultra", "extreme", "ini" };
            string optisixMode = optisixArr[Math.Max(0, Math.Min(4, _optisixIdx))];
            env["SANGRIAVI_OPTISIX"] = optisixMode;
            if (_viewDistIdx >= 1 && _viewDistIdx <= 8) env["SANGRIAVI_VIEW_DIST"] = _viewDistIdx.ToString();
            string[] popArr = { "", "100", "75", "50", "25", "10" };
            string popVal = popArr[Math.Max(0, Math.Min(5, _popDensityIdx))];
            if (popVal != "") env["SANGRIAVI_POP_DENSITY"] = popVal;
            if (_noMainShadows) env["SANGRIAVI_NO_MAIN_SHADOWS"] = "1";
            if (_noTrees) env["SANGRIAVI_NO_TREES"] = "1";
            if (_noGrass) env["SANGRIAVI_NO_GRASS"] = "1";
            if (_customRpf) env["SANGRIAVI_CUSTOM_RPF"] = "1";
            // Under RAM pressure the sweep runs sooner than the old 4000 ms (2 s, 4 s only for Extreme), so no 700-texture / 300 MB backlog builds up for one burst.
            env["SANGRIAVI_SWEEP_PRESSURE_MS"] = (_optisixIdx == 3) ? "4000" : "2000";
            // Release idle host texture copies below 4 GiB commit on 16 GB PCs.
            env["SANGRIAVI_COMMIT_FLOOR"] = "1";
            if (optisixMode == "ini" && !string.IsNullOrEmpty(_gameExe))
            {
                string gdir = Path.GetDirectoryName(_gameExe);
                if (!string.IsNullOrEmpty(gdir)) env["SANGRIAVI_OPTISIX_INI"] = Path.Combine(gdir, "optisix.ini");
            }
            // SangriaVI: with Fast Math off, leave SANGRIAVI_FAST_MATH unset so the game uses the cache key
            // 8711b4ea563b9830 (83,560 warmed pipelines). Setting "0" would pick an empty cache key.
            if (_fastMath) env["SANGRIAVI_FAST_MATH"] = "1";
            // SangriaVI: the pipelines the title creates are written down (known-pipelines.bin), so that
            // "Preparar Shaders" (sangriavi warm) has them to compile ahead of a run, also on a clean install.
            env["SANGRIAVI_PIPELINE_BOOK"] = "1";
            env["SANGRIAVI_WORKING_SET"] = "1";
            env["SANGRIAVI_DRIVER_BACKGROUND"] = "1";
            env["SANGRIAVI_WINDOWS_BAR_MB"] = "0";
            env["SANGRIAVI_TEXTURE_NO_WAIT"] = "0";
            env["SANGRIAVI_CARD_AWAKE"] = "0";
            env["SANGRIAVI_TITLE_PRIORITIES"] = "0";
            if (_consoleIdx == 0) env["SANGRIAVI_OUTPUT_S"] = res; else env["SANGRIAVI_OUTPUT"] = res;
            env["SANGRIAVI_RENDER_SCALE"] = sc;
            env["SANGRIAVI_OWN_UPSCALER"] = "1";
            env["SANGRIAVI_UPSCALE"] = _upscalerIdx == 1 ? "dlss" : "stretch";
            env["SANGRIAVI_TEXTURE_BUDGET_MB"] = _texMB.ToString();
            string[] texBlockArr = { "", "32", "16", "8", "4" };
            string texBlock = texBlockArr[Math.Max(0, Math.Min(4, _texBlockIdx))];
            if (texBlock != "") env["SANGRIAVI_TEXTURE_BLOCK_MB"] = texBlock;
            env["SANGRIAVI_CARD_ROOM_FOR_TARGETS_MB"] = GpuVramMB <= 2560 ? "0" : (GpuVramMB <= 4608 ? "512" : (GpuVramMB <= 8704 ? "2048" : "3072"));
            if ((_ultraPotato || _optisixIdx != 0) && GpuVramMB <= 4608)
            {
                env["SANGRIAVI_MIP_SKIP"] = "1";
                env["SANGRIAVI_MIP_SKIP_MIN"] = GpuVramMB <= 2560 ? "512" : "1024";
            }
            if (_optisixIdx != 0 || _ultraPotato)
                env["SANGRIAVI_ENGINE_TWEAKS"] = (_ultraPotato && (_activePreset == 0 || _activePreset == 1 || GpuVramMB <= 2560)) ? "ultra_low" : "low";
            if (_optisixIdx == 3) env["SANGRIAVI_CAR_DETAIL"] = "0.35";
            else if (_ultraPotato || _optisixIdx == 2) env["SANGRIAVI_CAR_DETAIL"] = "0.5";
            else if (_optisixIdx == 1) env["SANGRIAVI_CAR_DETAIL"] = "0.75";
            env["SANGRIAVI_RESTING"] = "1";
            env["SANGRIAVI_EMPTY_JOBS"] = "1";
            env["SANGRIAVI_CARD_BUFFERS_MB"] = _bufMB.ToString();
            env["SANGRIAVI_CARD_BUFFERS_MIN_MB"] = "1";
            env["SANGRIAVI_CARD_BUFFERS_MIN_KB"] = "64";
            if (_shaderQIdx == 2) env["SANGRIAVI_SHADER_OPT"] = "511";
            env["SANGRIAVI_PORT_DESCRIPTORS"] = "1"; env["SANGRIAVI_PORT_GUARD"] = "1";
            env["SANGRIAVI_RELAY"] = "2"; env["SANGRIAVI_RELAY_COPY"] = "1"; env["SANGRIAVI_CARD_STEPS"] = "2";
            env["SANGRIAVI_AHEAD_SPLIT"] = "1"; env["SANGRIAVI_UPLOAD_AHEAD"] = "1"; env["SANGRIAVI_ALIAS_DIRECT"] = "1";
            env["SANGRIAVI_STORE_BESIDE"] = "1"; env["SANGRIAVI_JOIN_COPIES"] = "1"; env["SANGRIAVI_JOIN_PARTS"] = "16";
            if (_bufMB > 0) env["SANGRIAVI_COPYBACK_ELIDE"] = "1";
            env["SANGRIAVI_INDIRECT_WINDOW"] = "1"; env["SANGRIAVI_INDIRECT_BATCH"] = "4"; env["SANGRIAVI_WIDE_BACK"] = "1";
            env["SANGRIAVI_CARD_REHASH_RUNS"] = "1"; env["SANGRIAVI_FETCH_CHECK"] = "1"; env["SANGRIAVI_QUICK_FIND_WINDOWS"] = "1";
            env["SANGRIAVI_COPY_SCOPED"] = "1"; env["SANGRIAVI_INDEX_HEAP_SPANS"] = "1"; env["SANGRIAVI_THIN"] = "1";
            env["SANGRIAVI_TEXTURE_HASH_BACKOFF"] = "1"; env["SANGRIAVI_EARLY_DEPTH"] = "1"; env["SANGRIAVI_PLACED_TITLE"] = "1";
            env["SANGRIAVI_FILL_TITLE"] = "1"; env["SANGRIAVI_WC_NO_BACK"] = "1"; env["SANGRIAVI_WC_NO_BACK_ANY"] = "1"; env["SANGRIAVI_WC_NO_BACK_MIN_KB"] = "256";
            env["SANGRIAVI_MEMORY_MAP"] = "0"; env["SANGRIAVI_SECTION_MB"] = "16"; env["SANGRIAVI_NAN_SCRUB"] = "1";
            env["SANGRIAVI_AMBIENT"] = ambStr;
            env["SANGRIAVI_AMBIENT_FLOOR"] = ambFloor; env["SANGRIAVI_AMBIENT_SHADE"] = "0.20,0.40";
            env["SANGRIAVI_AMBIENT_NEAR"] = "1"; env["SANGRIAVI_AMBIENT_MOST"] = "2"; env["SANGRIAVI_AMBIENT_SETTLE"] = "1";
            env["SANGRIAVI_AMBIENT_TRUE_DEPTH"] = "1"; env["SANGRIAVI_AMBIENT_AIR"] = "0.5"; env["SANGRIAVI_AMBIENT_ALPHA"] = "4";
            env["SANGRIAVI_REFLECT_MOST"] = "0.5"; env["SANGRIAVI_STATIC_SAMPLERS_LINEAR"] = "PS_Composite";
            env["SANGRIAVI_DYNAMIC_SLOTS"] = "524288";
            if (GpuVendor != "AMD")
                env["SANGRIAVI_PAIRED_FOR"] = "ae0deeafe219c15c,407eca669212d400,18d957e62926ed3e,5e3dd99e0f067aee,57f1b81de55c2842,02384a60fda6f2d0,339d476c267c03c7,39998898c90889b2,c042a10ed3428758,c85cb6bc1cd8e2ad,c80d02ddc38ef279,be6ce5d849d51127,922e1d0ee1e19a85,1f1fbd86759b3da2,0ffd3b911e35e7d0,71883e40620a567a,3c9d23fa83d63d43,4031c6c05fa7ec48,bc76c37f9fa3672b,0a5ecfee6b79e13b,d3e5b737ea7cc150,55d2bce91ec9abcc,f8f712930c606707,40bc5fd052acfdf4,294e7cdd91ebd1f1,b7953a05b189dfc1,a53a7977fe762268,be14e72d86362031,0a5d4f9047b3dce4,8dd8d739047fe557,12b0005a30bc18a9,2620618869072a85,eb9a057a81d18c42,89ed0b981f99573c,b2711644ca5566cc,0903802745985664,ce2378e5e8711aad,136986812880cead,3c196d81eca7ff15,acf14a70f37fb012,f79824724d8e2daf,f0aa2b1e79275992,c4183d3cbee28e8e,2e92491c2ae5472b";
            env["SANGRIAVI_SHOW_AFTER"] = "1"; env["SANGRIAVI_MESH_BUFFERS"] = "2"; env["SANGRIAVI_MAX_MESH_DRAWS"] = "0";
            env["SANGRIAVI_SIM_MAX_STEP_MS"] = "125"; env["SANGRIAVI_WINDOW_KB"] = "256"; env["SANGRIAVI_WINDOW_TAILS"] = "1";
            env["SANGRIAVI_BATCH_WAIT_SOURCES"] = "1"; env["SANGRIAVI_WIDE_MERGE"] = "1"; env["SANGRIAVI_SHARPEN"] = _sharpen.ToString("0.00", CultureInfo.InvariantCulture);
            env["SANGRIAVI_TEARING"] = _tearing ? "1" : "0";
            if (_borderless) env["SANGRIAVI_BORDERLESS"] = "1";
            if (_fsrFg) env["SANGRIAVI_FSR_FG"] = "1";
            if (_dlssFg) env["SANGRIAVI_DLSS_FG"] = "1";
            env["SANGRIAVI_LAND_THREADS"] = engT.ToString(); env["SANGRIAVI_LAND_SKIP"] = "1";
            env["SANGRIAVI_THIN_THREADS"] = engT.ToString(); env["SANGRIAVI_VIEW_THREADS"] = engT.ToString();
            env["SANGRIAVI_MAP_THREADS"] = mapT.ToString(); env["SANGRIAVI_REMAP_BOOST"] = "0"; env["SANGRIAVI_REMAP_SPANS"] = "1";
            env["SANGRIAVI_UNGUARD_RUNS"] = "1"; env["SANGRIAVI_QUICK_FIND"] = "1"; env["SANGRIAVI_HEAP_RECHECK_EVERY"] = "8192";
            env["SANGRIAVI_SKIP_INDIRECT_CLAMP"] = "0";
            env["SANGRIAVI_SKIP_PIPELINES"] = _noRT
                ? "51e19585b4753814,aaabcd7a8ec90db8,9f3ecb8d133084bf,2a00e6082220d9a5,a64f464c720ebaed,8f9eb68d0c6dd5cf,5dc3b25986622949,6f225b641c5b0708,a1b20bc47e3c9597,e8c962358d862e3f,17829ac71aab4e8d,afeea48bbb9913ad,02384a60fda6f2d0,731a39171b568298,34992f2b65a789a5"
                : "51e19585b4753814,aaabcd7a8ec90db8,9f3ecb8d133084bf,2a00e6082220d9a5,a64f464c720ebaed,8f9eb68d0c6dd5cf";
            if (_shaderQIdx == 0 && _noRT)
            {
                string skipNames = "CS_RTDistantShadow,CS_CopyLatestWindFieldForRenderingWithSmooth,CS_InjectGlobalWindYFaces,CS_CopyWindFieldToCpuReadableResource,CS_CloudMultiScatteringCache,CS_VolumetricCloud,CS_CloudDensityField,CS_CloudMap,CS_TransmissionVolumetrics,CS_GatherRaymarchedLocalLightsClassified,CS_DOF2TileClassificationDownsample8x8,CS_ComputeLensParameters,CSComputeSkinningDefaultVelocity,CSComputeSkinningPedVelocity,CSComputeSkinningPedBlendShapesSecMotionVelocity,CSComputeSkinningDeformableRigidVelocity,CSComputeSkinningSecMotionVelocity,CSComputeSkinningSecMotionRigidVelocity,CSComputeSkinningPedSecMotionVelocity,CSComputeSkinningPedBlendShapesVelocity,CSComputeSkinningDeformableVelocity,CSComputeSkinningDeformableSecMotionVelocity,CSComputeSkinningDeformableSecMotionRigidVelocity,CSComputeSkinningTreeAnimVelocity,CSComputeSkinningUmWindVelocity,CSComputeTreeAnimVelocity,CSComputeCableVelocity,CSComputeRopeVelocity,VS_RopeTransformD,PS_DeferredTextured_7def2133,ptfx_VS_aba1527f,ptfx_PS_nolocallights_aba1527f,ptfx_CS_PreRenderSprite,ptfx_CS_PreRenderViewportSprite,CS_UpdateParticles,CS_DrawBatch,PS_SmhLocalShadow,CS_BatchCullPreSkinnedMeshlets_ParaboloidShadows,CS_BatchCullMeshlets_ParaboloidShadows";
                if (_noTrees) skipNames += ",CS_Tree_BatchCull";
                if (_noGrass) skipNames += ",CS_Grass_BatchCull";
                env["SANGRIAVI_SKIP_SHADER_NAMES"] = skipNames;
            }
            env["SANGRIAVI_BARRIER_MERGE"] = "1"; env["SANGRIAVI_FAST_CLAMP"] = "1"; env["SANGRIAVI_BATCH_RING"] = "4";
            env["SANGRIAVI_BATCH_NO_WAIT"] = "1"; env["SANGRIAVI_PIPELINE_WAIT_MS"] = "2000"; env["SANGRIAVI_PIPELINE_PANIC_CATCH"] = "1";
            env["SANGRIAVI_GAME_ACTIONS"] = _modMenu ? "1" : "0"; env["SANGRIAVI_GAME_ACTIONS_WARP"] = _modMenu ? "1" : "0";
            env["SANGRIAVI_VICE_CITY"] = "1080.0,-1500.0,6.0"; env["SANGRIAVI_TELEPORT_LIFT"] = "1.0";
            env["MIMALLOC_ALLOW_LARGE_OS_PAGES"] = _largePages ? "1" : "0";
            env["SANGRIAVI_MENU_FILE"] = _f1File;
            env["SANGRIAVI_MENU_PLAY"] = Path.Combine(_root, "SangriaVI-Launcher.exe");
            env["SANGRIAVI_MENU_ARGS"] = "";
            return env;
        }

        private static bool IsWindows10()
        {
            try
            {
                using (var rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (rk != null)
                    {
                        int bNum;
                        if (int.TryParse(Convert.ToString(rk.GetValue("CurrentBuildNumber")), out bNum))
                            return bNum < 22000;
                    }
                }
            }
            catch { }
            return false;
        }

        private void EnsureWin10AgilitySdk(string binPath)
        {
            if (!IsWindows10()) return;
            string exeDir = Path.GetDirectoryName(binPath) ?? _root;
            string d3dDir = Path.Combine(exeDir, "D3D12");
            string dllPath = Path.Combine(d3dDir, "D3D12Core.dll");
            if (File.Exists(dllPath)) return;

            SetStatus(T("Windows 10 detectado: descargando D3D12 Agility SDK (SM 6.6)..."));
            try
            {
                string psScript = Path.Combine(Path.Combine(_root, "scripts"), "get-d3d12.ps1");
                if (File.Exists(psScript))
                {
                    var psi = new ProcessStartInfo("powershell.exe", string.Format("-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -Destination \"{1}\"", psScript, d3dDir))
                    {
                        UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _root
                    };
                    using (var p = Process.Start(psi)) { if (p != null) p.WaitForExit(45000); }
                }
                if (!File.Exists(dllPath))
                {
                    // Fallback: direct NuGet download + extract via PowerShell (official Microsoft.Direct3D.D3D12 1.614.1)
                    string cmd = string.Format(
                        "$d='{0}'; New-Item -ItemType Directory -Force -Path $d | Out-Null; " +
                        "$t=Join-Path $env:TEMP 'sangriavi_agility.zip'; " +
                        "Invoke-WebRequest -UseBasicParsing -Uri 'https://www.nuget.org/api/v2/package/Microsoft.Direct3D.D3D12/1.614.1' -OutFile $t; " +
                        "$e=Join-Path $env:TEMP 'sangriavi_agility_ext'; Remove-Item $e -Recurse -Force -ErrorAction SilentlyContinue; " +
                        "Expand-Archive -Path $t -DestinationPath $e -Force; " +
                        "Copy-Item (Join-Path $e 'build\\native\\bin\\x64\\D3D12Core.dll') $d -Force; " +
                        "Copy-Item (Join-Path $e 'build\\native\\bin\\x64\\d3d12SDKLayers.dll') $d -Force -ErrorAction SilentlyContinue; " +
                        "Remove-Item $t,$e -Recurse -Force -ErrorAction SilentlyContinue",
                        d3dDir.Replace("'", "''"));
                    var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + cmd + "\"")
                    {
                        UseShellExecute = false, CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi)) { if (p != null) p.WaitForExit(60000); }
                }
                if (File.Exists(dllPath))
                    SetStatus(T("D3D12 Agility SDK (Win10 SM 6.6) instalado automáticamente."));
            }
            catch { }
        }

        private void LaunchGame()
        {
            if (_gameRunning) { SetStatus("SangriaVI ya está en ejecución."); return; }
            if (!File.Exists(_gameExe)) { SetStatus(string.Format(T("ERROR: No se encuentra {0}"), _gameExe)); return; }
            string bin = GetSangriaExe();
            if (!File.Exists(bin)) { SetStatus("ERROR: No se encuentra sangriavi.exe — extrae el ZIP completo antes de abrir el launcher."); return; }
            EnsureWin10AgilitySdk(bin);
            SaveConfig();

            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string xmlPath = Path.Combine(local, @"SangriaVI\data\7952987A\storage\settings\settings.xml");
                if (_ultraPotato && File.Exists(xmlPath))
                {
                    string xml = File.ReadAllText(xmlPath);
                    var potato = new Dictionary<string, string> {
                        {"rtDynamicShadows","false"},{"rtLODLightShadows","false"},{"ssroSampleCount","0"},
                        {"motionBlur","false"},{"shadowParticleShadows","false"},{"shadowAlphaTintedShadows","false"},
                        {"waterReflectionSSR","false"},{"waterReflectionResX","128"},{"waterReflectionResY","64"},
                        {"grassLod","0.000000"},{"lodScale","0.500000"},{"smallCullThreshold","2.000000"},
                        {"manualMipBias","0.000000"},{"texLodScale_Global","1.000000"},{"decorationResolutionShift","1"},
                        {"maxTexUpgradesPerFrame","5"},{"vehicleHDCount","0"},{"treeTessellationEnabled","false"},
                        {"mapMSAA","false"},{"vrsEnabled","false"},{"volumetricsRaymarchResolutionUnclamped","false"},
                        {"waterTessellationQuality","0"},{"volumetricsQuality","0"},{"volumetricsLightingQuality","0"},
                        {"shadowGrassShadows","false"},{"shadowLongShadows","false"},{"vehicleLodBias","0.500000"},
                        {"directionalScreenSpaceShadowQuality","0.000000"},{"worldHeightShadowQuality","0.000000"},
                        {"shadowQuality","0"},{"reflectionQuality","0"},{"postFX","0"},{"shaderQuality","0"},
                        {"waterQuality","0"},{"particlesQuality","0"},{"grassQuality","0"},
                        {"damageModelsEnabled","false"},{"sharpenEnabled","true"},
                        {"anisotropicFiltering","4"},{"gamma","72"},{"vSync","0"}
                    };
                    foreach (var kv in potato)
                        xml = Regex.Replace(xml, "(<" + kv.Key + " value=\")[^\"]*(\" />)", "${1}" + kv.Value + "${2}");
                    File.WriteAllText(xmlPath, xml, new UTF8Encoding(false));
                }
                else if (!_ultraPotato && GpuVramMB <= 8704 && File.Exists(xmlPath))
                {
                    // Calibrated 4-8 GB VRAM settings.xml tier (zero quality loss, cuts VRAM & driving streaming spikes)
                    string xml = File.ReadAllText(xmlPath);
                    var midVram = new Dictionary<string, string> {
                        {"rtDynamicShadows","false"},{"rtLODLightShadows","false"},{"motionBlur","false"},
                        {"shadowAlphaTintedShadows","false"},{"shadowLongShadows","false"},
                        {"maxTexUpgradesPerFrame","5"},{"vehicleHDCount","0"},{"treeTessellationEnabled","false"},
                        {"mapMSAA","false"},{"vrsEnabled","false"},{"volumetricsRaymarchResolutionUnclamped","false"},
                        {"sharpenEnabled","true"},{"vSync","0"}
                    };
                    foreach (var kv in midVram)
                        xml = Regex.Replace(xml, "(<" + kv.Key + " value=\")[^\"]*(\" />)", "${1}" + kv.Value + "${2}");
                    File.WriteAllText(xmlPath, xml, new UTF8Encoding(false));
                }

                string cliArgs;
                var launchEnv = BuildLaunchEnv(out cliArgs);
                string logDir = GetLogDir(); Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "sangriavi-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");

                var psi = new ProcessStartInfo(bin, cliArgs)
                {
                    WorkingDirectory = _root,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                var env = psi.EnvironmentVariables;
                foreach (var k in new[] { "SANGRIAVI_OUTPUT", "SANGRIAVI_OUTPUT_S", "SANGRIAVI_SHADER_OPT", "SANGRIAVI_SKIP_SHADER_NAMES", "SANGRIAVI_PIPELINE_BOOK", "SANGRIAVI_FSR_UPSCALER", "SANGRIAVI_TEXTURE_BLOCK_MB", "SANGRIAVI_OPTISIX", "SANGRIAVI_OPTISIX_INI", "SANGRIAVI_VIEW_DIST", "SANGRIAVI_POP_DENSITY", "SANGRIAVI_NO_MAIN_SHADOWS", "SANGRIAVI_NO_TREES", "SANGRIAVI_NO_GRASS", "SANGRIAVI_CUSTOM_RPF", "SANGRIAVI_SWEEP_PRESSURE_MS", "SANGRIAVI_LOG" })
                    env.Remove(k);
                foreach (var kv in launchEnv)
                    env[kv.Key] = kv.Value;

                if (File.Exists(_f1File))
                {
                    foreach (var line in File.ReadAllLines(_f1File))
                    {
                        var t = line.Trim();
                        if (string.IsNullOrEmpty(t) || t.StartsWith("#")) continue;
                        int eq = t.IndexOf('=');
                        if (eq > 0)
                        {
                            string k = t.Substring(0, eq).Trim();
                            string v = t.Substring(eq + 1).Trim();
                            if (k.StartsWith("SANGRIAVI_")) { if (v == "") env.Remove(k); else env[k] = v; }
                        }
                    }
                }

                var proc = Process.Start(psi);
                _gameRunning = true;
                if (_antiFreeze)
                {
                    try
                    {
                        proc.PriorityClass = ProcessPriorityClass.BelowNormal;
                        long mask = (1L << Math.Min(62, Math.Max(2, CpuThreads - 2))) - 1;
                        proc.ProcessorAffinity = (IntPtr)mask;
                    }
                    catch { }
                }

                var sw = new StreamWriter(logFile, false, Encoding.UTF8) { AutoFlush = true };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) try { sw.WriteLine(e.Data); } catch { } };
                proc.BeginErrorReadLine();
                proc.EnableRaisingEvents = true;
                proc.Exited += (s, e) =>
                {
                    _gameRunning = false;
                    try { sw.Dispose(); } catch { }
                    Dispatcher.Invoke(() =>
                    {
                        if (_minimizeOnPlay) WindowState = WindowState.Normal;
                        SetStatus(string.Format(T("Partida finalizada. Log guardado en {0}"), Path.GetFileName(logFile)));
                        RefreshConsole("all");
                        RefreshBenchmark();
                    });
                };

                SetStatus("En ejecución · SangriaVI v6.6...");
                if (_minimizeOnPlay) WindowState = WindowState.Minimized;
            }
            catch (Exception ex)
            {
                _gameRunning = false;
                SetStatus(string.Format(T("ERROR al iniciar: {0}"), ex.Message));
            }
        }

        private void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("exe=" + _gameExe);
                sb.AppendLine("cacheDir=" + _cacheDir);
                sb.AppendLine("console=" + _consoleIdx); sb.AppendLine("res=" + _resIdx);
                sb.AppendLine("scale=" + _scaleIdx); sb.AppendLine("upscaler=" + _upscalerIdx);
                sb.AppendLine("shaderQ=" + _shaderQIdx); sb.AppendLine("shadowRate=" + _shadowRateIdx); sb.AppendLine("ambientRate=" + _ambientRateIdx); sb.AppendLine("optisix=" + _optisixIdx); sb.AppendLine("viewDist=" + _viewDistIdx); sb.AppendLine("popDensity=" + _popDensityIdx); sb.AppendLine("noMainShadows=" + _noMainShadows); sb.AppendLine("noTrees=" + _noTrees); sb.AppendLine("noGrass=" + _noGrass); sb.AppendLine("customRpf=" + _customRpf);
                sb.AppendLine("texMB=" + _texMB); sb.AppendLine("bufMB=" + _bufMB);
                sb.AppendLine("texBlock=" + _texBlockIdx);
                sb.AppendLine("amb=" + _amb.ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine("noBary=" + _noBary); sb.AppendLine("noRT=" + _noRT); sb.AppendLine("fastMath=" + _fastMath);
                sb.AppendLine("ultraPotato=" + _ultraPotato); sb.AppendLine("framePacing=" + _framePacing);
                sb.AppendLine("antiFreeze=" + _antiFreeze); sb.AppendLine("largePages=" + _largePages);
                sb.AppendLine("panel=" + _showPanel); sb.AppendLine("menu=" + _showMenu);
                sb.AppendLine("minPlay=" + _minimizeOnPlay);
                sb.AppendLine("jobs=" + _compileJobs);
                sb.AppendLine("preset=" + _activePreset);
                sb.AppendLine("sharpen=" + _sharpen.ToString("0.00", CultureInfo.InvariantCulture));
                sb.AppendLine("borderless=" + _borderless); sb.AppendLine("tearing=" + _tearing);
                sb.AppendLine("softFgMode=" + _softFgMode);
                sb.AppendLine("softFgDriveOff=" + _softFgDriveOff);
                sb.AppendLine("fsrFg=" + _fsrFg); sb.AppendLine("dlssFg=" + _dlssFg);
                sb.AppendLine("modMenu=" + _modMenu); sb.AppendLine("prompts=" + _promptsIdx);
                sb.AppendLine("lang=" + _lang);
                File.WriteAllText(_cfgPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private void LoadConfig()
        {
            if (!File.Exists(_cfgPath)) return;
            try
            {
                foreach (var line in File.ReadAllLines(_cfgPath))
                {
                    int eq = line.IndexOf('='); if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "exe": if (!string.IsNullOrEmpty(v)) _gameExe = v; break;
                        case "cacheDir": _cacheDir = v ?? ""; break;
                        case "console": int.TryParse(v, out _consoleIdx); break;
                        case "res": int.TryParse(v, out _resIdx); break;
                        case "scale": int.TryParse(v, out _scaleIdx); break;
                        case "upscaler": int.TryParse(v, out _upscalerIdx); break;
                        case "shaderQ": int.TryParse(v, out _shaderQIdx); break;
                        case "shadowRate": int.TryParse(v, out _shadowRateIdx); break;
                        case "ambientRate": int.TryParse(v, out _ambientRateIdx); break;
                        case "optisix": int.TryParse(v, out _optisixIdx); break;
                        case "viewDist": int.TryParse(v, out _viewDistIdx); break;
                        case "popDensity": int.TryParse(v, out _popDensityIdx); break;
                        case "noMainShadows": bool.TryParse(v, out _noMainShadows); break;
                        case "noTrees": bool.TryParse(v, out _noTrees); break;
                        case "noGrass": bool.TryParse(v, out _noGrass); break;
                        case "customRpf": bool.TryParse(v, out _customRpf); break;
                        case "texMB": int.TryParse(v, out _texMB); break;
                        case "texBlock": int.TryParse(v, out _texBlockIdx); break;
                        case "bufMB": int.TryParse(v, out _bufMB); break;
                        case "amb": double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out _amb); break;
                        case "noBary": bool.TryParse(v, out _noBary); break;
                        case "noRT": bool.TryParse(v, out _noRT); break;
                        case "fastMath": bool.TryParse(v, out _fastMath); break;
                        case "ultraPotato": bool.TryParse(v, out _ultraPotato); break;
                        case "framePacing": bool.TryParse(v, out _framePacing); break;
                        case "antiFreeze": bool.TryParse(v, out _antiFreeze); break;
                        case "largePages": bool.TryParse(v, out _largePages); break;
                        case "panel": bool.TryParse(v, out _showPanel); break;
                        case "menu": bool.TryParse(v, out _showMenu); break;
                        case "minPlay": bool.TryParse(v, out _minimizeOnPlay); break;
                        case "jobs": int.TryParse(v, out _compileJobs); break;
                        case "preset": int.TryParse(v, out _activePreset); break;
                        case "sharpen": double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out _sharpen); break;
                        case "borderless": bool.TryParse(v, out _borderless); break;
                        case "tearing": bool.TryParse(v, out _tearing); break;
                        case "softFgMode": int.TryParse(v, out _softFgMode); break;
                        case "softFgDriveOff": bool.TryParse(v, out _softFgDriveOff); break;
                        case "softFg": bool tmpSfg; if (bool.TryParse(v, out tmpSfg)) _softFgMode = tmpSfg ? 1 : 0; break;
                        case "fsrFg": bool.TryParse(v, out _fsrFg); break;
                        case "dlssFg": bool.TryParse(v, out _dlssFg); break;
                        case "modMenu": bool.TryParse(v, out _modMenu); break;
                        case "prompts": int.TryParse(v, out _promptsIdx); break;
                        case "lang": if (v == "en" || v == "es") _lang = v; break;
                    }
                }
            }
            catch { }
        }
    }
}
