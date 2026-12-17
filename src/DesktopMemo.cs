// 桌面常駐備忘錄 — 桌面待辦清單掛件
// 以 Windows 內建 .NET Framework 4.x 的 csc.exe 編譯（C# 5 語法），執行 build.ps1 即可。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Calendar = System.Windows.Controls.Calendar;

namespace DesktopMemo
{
    // ───────────────────────── 資料模型 ─────────────────────────

    [DataContract]
    public class TodoItem
    {
        [DataMember(Order = 1)] public string Id { get; set; }
        [DataMember(Order = 2)] public string Text { get; set; }
        [DataMember(Order = 3)] public bool Done { get; set; }
        [DataMember(Order = 4)] public bool Star { get; set; }
        [DataMember(Order = 5)] public string Due { get; set; }      // yyyy-MM-dd
        [DataMember(Order = 6)] public string Created { get; set; }
        [DataMember(Order = 7)] public string DoneAt { get; set; }
        [DataMember(Order = 8)] public string Color { get; set; }     // 月曆上點點的顏色，例如 #FFD166；空白 = 預設黃色
    }

    // 待辦點點可選的顏色（在深色半透明背景上都看得清楚）
    public static class DotColors
    {
        public const string Default = "#FFD166";
        public static readonly string[] Hex = { "#FFD166", "#FF9F5A", "#FF6B6B", "#FF8FC8", "#B79CFF", "#5B9DFF", "#4FD1C5", "#7BD389", "#E6E6E6" };
        public static readonly string[] Names = { "黃", "橘", "紅", "粉", "紫", "藍", "青", "綠", "白" };
        static readonly Dictionary<string, Brush> cache = new Dictionary<string, Brush>();

        public static Brush Get(string hex)
        {
            if (string.IsNullOrEmpty(hex)) hex = Default;
            Brush b;
            if (cache.TryGetValue(hex, out b)) return b;
            try { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Default)); }
            b.Freeze();
            cache[hex] = b;
            return b;
        }

        public static string Name(string hex)
        {
            int i = Array.IndexOf(Hex, string.IsNullOrEmpty(hex) ? Default : hex);
            return i >= 0 ? Names[i] : "自訂";
        }
    }

    // 進度規劃：排在某一天要做的事（例如考試前每天的複習範圍），可以連到一個待辦目標
    [DataContract]
    public class PlanItem
    {
        [DataMember(Order = 1)] public string Id { get; set; }
        [DataMember(Order = 2)] public string Date { get; set; }     // yyyy-MM-dd
        [DataMember(Order = 3)] public string Text { get; set; }
        [DataMember(Order = 4)] public bool Done { get; set; }
        [DataMember(Order = 5)] public string GoalId { get; set; }   // 對應的待辦項目 Id，可為空
        [DataMember(Order = 6)] public string Created { get; set; }
    }

    [DataContract]
    public class TodoData
    {
        [DataMember(Order = 1)] public string Title { get; set; }
        [DataMember(Order = 2)] public bool CompletedCollapsed { get; set; }
        [DataMember(Order = 3)] public List<TodoItem> Items { get; set; }
        [DataMember(Order = 4)] public List<PlanItem> Plans { get; set; }

        public TodoData() { Defaults(); }
        [OnDeserializing] void OnDes(StreamingContext c) { Defaults(); }
        void Defaults()
        {
            Title = "待辦事項";
            Items = new List<TodoItem>();
            Plans = new List<PlanItem>();
        }
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember(Order = 1)] public bool HasPosition { get; set; }
        [DataMember(Order = 2)] public double Left { get; set; }
        [DataMember(Order = 3)] public double Top { get; set; }
        [DataMember(Order = 4)] public double Width { get; set; }
        [DataMember(Order = 5)] public double Height { get; set; }
        [DataMember(Order = 6)] public int BgOpacity { get; set; }    // 0–100
        [DataMember(Order = 7)] public double FontSize { get; set; }
        [DataMember(Order = 8)] public bool TextShadow { get; set; }
        [DataMember(Order = 9)] public bool ShowCalendar { get; set; }
        [DataMember(Order = 10)] public bool ShowPlans { get; set; }
        [DataMember(Order = 11)] public bool StartupReminder { get; set; }
        [DataMember(Order = 12)] public string LastReminder { get; set; }   // 上次開機提醒的時間（避免短時間內重複）
        [DataMember(Order = 13)] public bool EveningReminder { get; set; }  // 截止前一天晚上提醒
        [DataMember(Order = 14)] public int EveningHour { get; set; }       // 晚上幾點提醒（18–23）
        [DataMember(Order = 15)] public string LastEvening { get; set; }    // 上次晚上提醒的日期 yyyy-MM-dd

        public AppSettings() { Defaults(); }
        [OnDeserializing] void OnDes(StreamingContext c) { Defaults(); }
        void Defaults()
        {
            HasPosition = false;
            Width = 440;
            Height = 320;
            BgOpacity = 20;
            FontSize = 14;
            TextShadow = true;
            ShowCalendar = true;
            ShowPlans = true;
            StartupReminder = true;
            EveningReminder = true;
            EveningHour = 20;
        }

        public void Normalize()
        {
            if (Width < 220 || Width > 4000) Width = 440;
            if (Height < 120 || Height > 4000) Height = 320;
            BgOpacity = Math.Max(0, Math.Min(100, BgOpacity));
            if (FontSize < 10 || FontSize > 28) FontSize = 14;
            if (EveningHour < 18 || EveningHour > 23) EveningHour = 20;
        }
    }

    static class Storage
    {
        // 記憶體內的快照（用來「復原」刪除）
        public static string ToJson<T>(T obj)
        {
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static T FromJson<T>(string json) where T : class
        {
            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(ms);
            }
            catch (Exception ex) { Log.Write("FromJson failed: " + ex.Message); return null; }
        }

        public static T Load<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var ser = new DataContractJsonSerializer(typeof(T));
                    return (T)ser.ReadObject(fs);
                }
            }
            catch (Exception ex)
            {
                // 檔案損壞時保留一份備份，避免資料被覆蓋掉
                try { File.Copy(path, path + ".bad-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
                Log.Write("Load failed: " + path + " " + ex.Message);
                return null;
            }
        }

        public static void Save<T>(string path, T obj)
        {
            try
            {
                string tmp = path + ".tmp";
                using (var fs = File.Create(tmp))
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), false, true, "  "))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(w, obj);
                    w.Flush();
                }
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch { File.Copy(tmp, path, true); File.Delete(tmp); }
                }
                else File.Move(tmp, path);
            }
            catch (Exception ex) { Log.Write("Save failed: " + path + " " + ex.Message); }
        }
    }

    static class Log
    {
        public static void Write(string msg)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }

    // ───────────────────────── Win32 ─────────────────────────

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPOS
        {
            public IntPtr hwnd, hwndInsertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int idx, IntPtr v);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong32(IntPtr h, int idx, int v);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] static extern IntPtr GetWindowLongPtr64(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(IntPtr h, int idx);

        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        public static readonly IntPtr HWND_TOP = IntPtr.Zero;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        const int GWL_EXSTYLE = -20, GWL_HWNDPARENT = -8;
        const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;

        static IntPtr SetLong(IntPtr h, int idx, IntPtr v)
        {
            return IntPtr.Size == 8 ? SetWindowLongPtr64(h, idx, v) : new IntPtr(SetWindowLong32(h, idx, v.ToInt32()));
        }
        static IntPtr GetLong(IntPtr h, int idx)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(h, idx) : new IntPtr(GetWindowLong32(h, idx));
        }

        public static void MakeToolWindow(IntPtr h)
        {
            long ex = GetLong(h, GWL_EXSTYLE).ToInt64();
            ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetLong(h, GWL_EXSTYLE, new IntPtr(ex));
        }

        public static void SetOwner(IntPtr h, IntPtr owner) { SetLong(h, GWL_HWNDPARENT, owner); }
        public static IntPtr GetOwner(IntPtr h) { return GetWindow(h, 4 /* GW_OWNER */); }

        // 找出放桌面圖示 (SHELLDLL_DefView) 的頂層視窗：可能是 Progman，也可能是 WorkerW（使用 Wallpaper Engine 時常見）
        public static IntPtr FindDesktopHost()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            if (found == IntPtr.Zero) found = FindWindow("Progman", null);
            return found;
        }
    }

    // ───────────────────────── 捷徑 ─────────────────────────

    static class Shortcuts
    {
        public const string Name = "桌面常駐備忘錄.lnk";
        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        public static string StartupLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Name); } }
        public static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name); } }

        public static bool Create(string lnkPath)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { ExePath });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(ExePath) });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { ExePath + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "桌面常駐待辦清單掛件" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                Marshal.FinalReleaseComObject(lnk);
                Marshal.FinalReleaseComObject(shell);
                return true;
            }
            catch (Exception ex) { Log.Write("Create shortcut failed: " + ex.Message); return false; }
        }

        public static void Delete(string lnkPath)
        {
            try { if (File.Exists(lnkPath)) File.Delete(lnkPath); } catch (Exception ex) { Log.Write("Delete shortcut failed: " + ex.Message); }
        }
    }

    // ───────────────────────── 程式進入點 ─────────────────────────

    static class Program
    {
        public static bool RestartRequested, SessionEnding, StartedByRestart;
        public static readonly DateTime StartTime = DateTime.Now;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--uninstall"))
            {
                Shortcuts.Delete(Shortcuts.StartupLnk);
                Shortcuts.Delete(Shortcuts.DesktopLnk);
                return 0;
            }
            if (args.Contains("--install"))
            {
                Shortcuts.Create(Shortcuts.DesktopLnk);
                Shortcuts.Create(Shortcuts.StartupLnk);
            }
            StartedByRestart = args.Contains("--restarted");

            bool created;
            var mutex = new Mutex(true, @"Local\DesktopMemoWidget_v1", out created);
            var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DesktopMemoWidget_Show_v1");
            if (!created)
            {
                Native.AllowSetForegroundWindow(-1);   // 讓已執行的那一份可以取得前景焦點
                showEvt.Set();   // 已經在執行：請它浮到最上層讓使用者看到
                return 0;
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.SessionEnding += delegate { SessionEnding = true; };
            app.DispatcherUnhandledException += (s, e) => { Log.Write("Unhandled: " + e.Exception); e.Handled = true; };

            var w = new MemoWindow(showEvt);
            w.Show();
            app.Run();

            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();

            // 檔案總管重新啟動時，桌面視窗被銷毀會連帶關閉掛件 → 自動重新開啟
            if (RestartRequested && !SessionEnding)
            {
                bool crashLoop = StartedByRestart && (DateTime.Now - StartTime).TotalSeconds < 15;
                if (!crashLoop)
                {
                    try { Process.Start(Shortcuts.ExePath, "--restarted"); } catch { }
                }
            }
            return 0;
        }
    }

    // ───────────────────────── 主掛件視窗 ─────────────────────────

    public class MemoWindow : Window
    {
        static Brush B(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }
        public static readonly Brush FgMain = B(255, 255, 255, 255);
        public static readonly Brush FgDim = B(165, 255, 255, 255);
        static readonly Brush FgBox = B(210, 255, 255, 255);
        static readonly Brush LineBr = B(48, 255, 255, 255);
        static readonly Brush InputLine = B(120, 255, 255, 255);
        static readonly Brush Accent = B(255, 0xFF, 0xD1, 0x66);
        static readonly Brush Danger = B(255, 0xFF, 0x8A, 0x80);
        static readonly Brush HoverBr = B(30, 255, 255, 255);
        static readonly Brush EditBg = B(45, 255, 255, 255);

        public readonly string Dir;
        readonly string dataPath, settingsPath;
        public TodoData Data;
        public AppSettings St;

        Border root;
        Grid content, header;
        TextBlock titleText, infoText, menuBtn, placeholder;
        TextBox input;
        StackPanel list;
        ScrollViewer scroll;

        // 右側月曆
        Grid shell;
        Border calBorder;
        StackPanel calPanel;
        DateTime calMonth;          // 月曆目前顯示的月份（該月 1 號）
        DateTime? selDate;          // 在月曆上點選的日期：清單只顯示這天截止的項目

        // 進度規劃區
        RowDefinition planRow;
        Grid planSection;
        TextBlock planTitle, planInfo, planPlaceholder;
        TextBox planInput;
        StackPanel planList;
        ScrollViewer planScroll;
        static readonly Brush PlanDot = B(255, 0x8E, 0xC5, 0xFF);
        static readonly Brush GoalTag = B(200, 0xFF, 0xD1, 0x66);

        static string DayKey(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        IntPtr hwnd;
        DispatcherTimer watchdog;
        DateTime renderedDay;
        readonly EventWaitHandle showEvt;
        bool allowTop;          // 從捷徑叫出時暫時浮到最上層，失去焦點後回到桌面層
        public bool UserExit;
        SettingsWindow settingsWin;

        bool dragArmed;
        Point dragStart;
        TodoItem dragItem;

        public MemoWindow(EventWaitHandle evt)
        {
            showEvt = evt;
            Dir = AppDomain.CurrentDomain.BaseDirectory;
            dataPath = Path.Combine(Dir, "data.json");
            settingsPath = Path.Combine(Dir, "settings.json");
            Data = Storage.Load<TodoData>(dataPath) ?? new TodoData();
            if (Data.Items == null) Data.Items = new List<TodoItem>();
            if (Data.Plans == null) Data.Plans = new List<PlanItem>();
            if (string.IsNullOrWhiteSpace(Data.Title)) Data.Title = "待辦事項";
            St = Storage.Load<AppSettings>(settingsPath) ?? new AppSettings();
            St.Normalize();
            DailyBackup();

            Title = "桌面常駐備忘錄";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResize;
            Topmost = false;
            MinWidth = 220;
            MinHeight = 120;
            FontFamily = new FontFamily("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);

            Width = St.Width;
            Height = St.Height;
            PlaceWindow();

            calMonth = FirstOfMonth(DateTime.Today);
            BuildUi();
            ApplyStyle();
            Render();

            SourceInitialized += OnSourceInit;
            Activated += delegate { SendToBottom(); };
            Deactivated += delegate
            {
                if (allowTop) EndPeek();
            };
            PreviewMouseWheel += OnWheel;
            PreviewKeyDown += (s, e) =>
            {
                // Ctrl+Z 復原上一次刪除（正在輸入文字時保留給輸入框自己用）
                if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) != 0
                    && !(Keyboard.FocusedElement is TextBox) && undoSnapshot != null)
                {
                    e.Handled = true;
                    Undo();
                }
            };
            Closing += (s, e) =>
            {
                // Alt+F4 不關閉掛件（避免誤關），要結束請用選單的「結束掛件」
                if (!UserExit && !Program.SessionEnding) e.Cancel = true;
            };
            Closed += delegate
            {
                if (!UserExit) Program.RestartRequested = true;
                Application.Current.Shutdown();
            };

            var t = new Thread(() =>
            {
                while (true)
                {
                    showEvt.WaitOne();
                    Dispatcher.BeginInvoke(new Action(PeekToFront));
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        void PlaceWindow()
        {
            Rect wa = SystemParameters.WorkArea;
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            bool ok = St.HasPosition
                && St.Left + 80 <= vs.Right && St.Left + St.Width - 80 >= vs.Left
                && St.Top >= vs.Top - 5 && St.Top + 40 <= vs.Bottom;
            if (ok) { Left = St.Left; Top = St.Top; }
            else
            {
                Left = wa.Right - Width - 40;
                Top = wa.Top + 60;
            }
        }

        // ── 介面 ──

        void BuildUi()
        {
            root = new Border { Padding = new Thickness(16, 12, 16, 10), SnapsToDevicePixels = true };
            content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            planRow = new RowDefinition { Height = new GridLength(1, GridUnitType.Star) };
            content.RowDefinitions.Add(planRow);

            // 標題列（拖曳可移動）
            header = new Grid { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.SizeAll };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            titleText = new TextBlock { Foreground = FgMain, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            infoText = new TextBlock { Foreground = FgDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
            menuBtn = new TextBlock { Text = "⋯", Foreground = FgDim, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Padding = new Thickness(6, 0, 2, 0), Background = Brushes.Transparent, ToolTip = "選單" };
            Grid.SetColumn(infoText, 1);
            Grid.SetColumn(menuBtn, 2);
            header.Children.Add(titleText);
            header.Children.Add(infoText);
            header.Children.Add(menuBtn);

            menuBtn.MouseEnter += delegate { menuBtn.Foreground = FgMain; };
            menuBtn.MouseLeave += delegate { menuBtn.Foreground = FgDim; };
            menuBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            menuBtn.MouseLeftButtonUp += (s, e) => { e.Handled = true; ShowMainMenu(menuBtn); };

            header.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2 && e.OriginalSource == titleText) { e.Handled = true; EditTitle(); return; }
                if (e.ClickCount == 1)
                {
                    try { DragMove(); } catch { }
                    SaveSettings();
                }
            };
            header.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowMainMenu(null); };
            content.Children.Add(header);

            // 新增輸入框
            var inGrid = new Grid();
            input = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = FgMain,
                CaretBrush = FgMain, Padding = new Thickness(0, 4, 0, 4), SelectionBrush = Accent
            };
            placeholder = new TextBlock { Text = "＋ 新增項目，按 Enter 加入", Foreground = FgDim, IsHitTestVisible = false, Margin = new Thickness(2, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            inGrid.Children.Add(input);
            inGrid.Children.Add(placeholder);
            var inBorder = new Border { BorderBrush = InputLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = inGrid, Margin = new Thickness(0, 0, 0, 4) };
            Grid.SetRow(inBorder, 1);
            content.Children.Add(inBorder);

            input.TextChanged += delegate { UpdatePlaceholder(); };
            input.GotKeyboardFocus += delegate { UpdatePlaceholder(); };
            input.LostKeyboardFocus += delegate { UpdatePlaceholder(); };
            input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    SubmitTodo();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    input.Clear();
                    Keyboard.ClearFocus();
                }
            };

            // 清單
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            list = new StackPanel();
            scroll.Content = list;
            Grid.SetRow(scroll, 2);
            content.Children.Add(scroll);

            // 進度規劃區（待辦清單下方）
            planSection = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            planSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            planSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            planSection.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var ph = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            ph.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ph.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            planTitle = new TextBlock { Text = "進度規劃", Foreground = FgMain, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            planInfo = new TextBlock { Foreground = FgDim, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(planInfo, 1);
            ph.Children.Add(planTitle);
            ph.Children.Add(planInfo);
            var phBorder = new Border { BorderBrush = InputLine, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = ph };
            planSection.Children.Add(phBorder);

            var pGrid = new Grid();
            planInput = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = FgMain,
                CaretBrush = FgMain, Padding = new Thickness(0, 4, 0, 4), SelectionBrush = Accent
            };
            planPlaceholder = new TextBlock { Foreground = FgDim, IsHitTestVisible = false, Margin = new Thickness(2, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            pGrid.Children.Add(planInput);
            pGrid.Children.Add(planPlaceholder);
            var pBorder = new Border { BorderBrush = LineBr, BorderThickness = new Thickness(0, 0, 0, 1), Child = pGrid, Margin = new Thickness(0, 0, 0, 2) };
            Grid.SetRow(pBorder, 1);
            planSection.Children.Add(pBorder);
            planInput.TextChanged += delegate { UpdatePlaceholder(); };
            planInput.GotKeyboardFocus += delegate { UpdatePlaceholder(); };
            planInput.LostKeyboardFocus += delegate { UpdatePlaceholder(); };
            planInput.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; SubmitPlan(); }
                else if (e.Key == Key.Escape) { e.Handled = true; planInput.Clear(); Keyboard.ClearFocus(); }
            };

            planScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            planList = new StackPanel();
            planScroll.Content = planList;
            Grid.SetRow(planScroll, 2);
            planSection.Children.Add(planScroll);
            Grid.SetRow(planSection, 3);
            content.Children.Add(planSection);

            // 外框：左邊待辦、右邊月曆
            shell = new Grid();
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            shell.Children.Add(content);
            calPanel = new StackPanel();
            calBorder = new Border
            {
                BorderBrush = LineBr, BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(18, 0, 0, 0), Margin = new Thickness(18, 0, 0, 0),
                Child = calPanel, Background = Brushes.Transparent
            };
            Grid.SetColumn(calBorder, 1);
            shell.Children.Add(calBorder);

            // 最外層再包一層，讓「已刪除・復原」提示列可以浮在底部
            BuildToast();
            var overlay = new Grid();
            overlay.Children.Add(shell);
            overlay.Children.Add(toast);
            root.Child = overlay;
            Content = root;
        }

        static DateTime FirstOfMonth(DateTime d) { return new DateTime(d.Year, d.Month, 1); }

        double CalCell { get { return Math.Round(St.FontSize * 2.15); } }

        void UpdatePlaceholder()
        {
            placeholder.Text = selDate.HasValue
                ? "＋ 新增 " + selDate.Value.ToString("M/d") + " 截止的項目，按 Enter 加入"
                : "＋ 新增項目，按 Enter 加入";
            placeholder.Visibility = (input.Text.Length == 0 && !input.IsKeyboardFocused) ? Visibility.Visible : Visibility.Collapsed;
            planPlaceholder.Text = selDate.HasValue
                ? "＋ 新增 " + selDate.Value.ToString("M/d") + " 的進度，按 Enter 加入"
                : "＋ 新增進度，按 Enter 選日期";
            planPlaceholder.Visibility = (planInput.Text.Length == 0 && !planInput.IsKeyboardFocused) ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ApplyStyle()
        {
            byte a = (byte)Math.Max(2, Math.Round(St.BgOpacity * 2.55));   // 完全透明會讓滑鼠穿透，所以至少留一點
            root.Background = new SolidColorBrush(Color.FromArgb(a, 0, 0, 0));
            FontSize = St.FontSize;
            titleText.FontSize = St.FontSize + 2;
            infoText.FontSize = Math.Max(10, St.FontSize - 3);
            menuBtn.FontSize = St.FontSize + 4;
            input.FontSize = Math.Max(10, St.FontSize - 1);
            placeholder.FontSize = Math.Max(10, St.FontSize - 1);
            content.Effect = St.TextShadow
                ? new DropShadowEffect { ShadowDepth = 1, BlurRadius = 4, Opacity = 0.75, Color = Colors.Black, Direction = 270 }
                : null;
            calPanel.Effect = St.TextShadow
                ? new DropShadowEffect { ShadowDepth = 1, BlurRadius = 4, Opacity = 0.75, Color = Colors.Black, Direction = 270 }
                : null;
            calBorder.Visibility = St.ShowCalendar ? Visibility.Visible : Visibility.Collapsed;
            if (!St.ShowCalendar) selDate = null;
            MinWidth = 240 + (St.ShowCalendar ? 7 * CalCell + 37 : 0);

            planTitle.FontSize = St.FontSize + 1;
            planInfo.FontSize = Math.Max(10, St.FontSize - 3);
            planInput.FontSize = Math.Max(10, St.FontSize - 1);
            planPlaceholder.FontSize = Math.Max(10, St.FontSize - 1);
            planSection.Visibility = St.ShowPlans ? Visibility.Visible : Visibility.Collapsed;
            planRow.Height = St.ShowPlans ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            MinHeight = St.ShowPlans ? 320 : 120;
        }

        // ── 進度規劃區 ──

        void RenderPlans(string selKey)
        {
            planList.Children.Clear();
            if (!St.ShowPlans) return;
            string tKey = DayKey(DateTime.Today);
            int todayLeft = Data.Plans.Count(p => p.Date == tKey && !p.Done);
            int todayAll = Data.Plans.Count(p => p.Date == tKey);
            planInfo.Text = todayAll == 0 ? "今天沒有安排" : (todayLeft == 0 ? "今天的進度都完成了" : "今天還有 " + todayLeft + " 項");

            if (selKey != null)
            {
                var day = Data.Plans.Where(p => p.Date == selKey).OrderBy(p => p.Done).ToList();
                if (day.Count == 0) PlanHint("這天沒有安排進度。在上方輸入，就會排在這天。");
                foreach (var p in day) planList.Children.Add(MakePlanRow(p, false));
                return;
            }

            var overdue = Data.Plans.Where(p => !p.Done && string.CompareOrdinal(p.Date, tKey) < 0).OrderBy(p => p.Date).ToList();
            var upcoming = Data.Plans.Where(p => string.CompareOrdinal(p.Date, tKey) >= 0)
                                     .GroupBy(p => p.Date).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
            if (overdue.Count == 0 && upcoming.Count == 0)
            {
                PlanHint("還沒有進度計畫。對待辦項目按右鍵選「安排每日進度…」，或在上方直接新增。");
                return;
            }
            if (overdue.Count > 0)
            {
                PlanGroupLabel("之前沒完成的", Danger);
                foreach (var p in overdue) planList.Children.Add(MakePlanRow(p, true));
            }
            foreach (var g in upcoming)
            {
                DateTime d = DateTime.ParseExact(g.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                int diff = (d - DateTime.Today).Days;
                string label = (diff == 0 ? "今天 · " : diff == 1 ? "明天 · " : "") + d.ToString("M/d") + " 週" + "日一二三四五六"[(int)d.DayOfWeek];
                PlanGroupLabel(label, diff == 0 ? Accent : FgDim);
                foreach (var p in g.OrderBy(x => x.Done)) planList.Children.Add(MakePlanRow(p, false));
            }
        }

        void PlanHint(string text)
        {
            planList.Children.Add(new TextBlock
            {
                Text = text, Foreground = FgDim, TextWrapping = TextWrapping.Wrap,
                FontSize = Math.Max(10, St.FontSize - 2), Margin = new Thickness(0, 8, 0, 0)
            });
        }

        void PlanGroupLabel(string text, Brush color)
        {
            planList.Children.Add(new TextBlock
            {
                Text = text, Foreground = color, FontSize = Math.Max(10, St.FontSize - 2),
                Margin = new Thickness(0, 8, 0, 1)
            });
        }

        UIElement MakePlanRow(PlanItem p, bool showDate)
        {
            double fs = Math.Max(10, St.FontSize - 1);
            var row = new Border { BorderBrush = LineBr, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Child = g;

            double box = Math.Round(fs * 0.9);
            var chk = new Border
            {
                Width = box, Height = box, BorderBrush = p.Done ? FgDim : FgBox, BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(box / 2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Margin = new Thickness(0, Math.Max(0, Math.Round((fs * 1.33 - box) / 2)), 10, 0), VerticalAlignment = VerticalAlignment.Top,
                ToolTip = p.Done ? "標記為未完成" : "標記為完成"
            };
            chk.Child = new TextBlock { Text = p.Done ? "✓" : "", FontSize = Math.Max(9, box * 0.75), Foreground = FgDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            chk.MouseEnter += delegate { chk.Background = HoverBr; };
            chk.MouseLeave += delegate { chk.Background = Brushes.Transparent; };
            chk.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            chk.MouseLeftButtonUp += (s, e) => { e.Handled = true; TogglePlan(p); };
            g.Children.Add(chk);

            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = fs, VerticalAlignment = VerticalAlignment.Top, Foreground = p.Done ? FgDim : FgMain };
            if (showDate)
            {
                DateTime d;
                if (DateTime.TryParseExact(p.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    tb.Inlines.Add(new System.Windows.Documents.Run(d.ToString("M/d") + "  ") { Foreground = Danger });
            }
            var main = new System.Windows.Documents.Run(p.Text);
            if (p.Done) main.TextDecorations = TextDecorations.Strikethrough;
            tb.Inlines.Add(main);
            var goal = p.GoalId == null ? null : Data.Items.FirstOrDefault(i => i.Id == p.GoalId);
            if (goal != null)
                tb.Inlines.Add(new System.Windows.Documents.Run("   " + goal.Text) { Foreground = p.Done ? FgDim : GoalTag, FontSize = Math.Max(10, fs - 2) });
            tb.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { e.Handled = true; InlineEdit(g, tb, p.Text, v => { p.Text = v; SaveData(); Render(); }); }
            };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            var m = new ContextMenu();
            AddMenu(m, "編輯文字", () => InlineEdit(g, tb, p.Text, v => { p.Text = v; SaveData(); Render(); }));
            AddMenu(m, p.Done ? "標記為未完成" : "標記為完成", () => TogglePlan(p));
            AddMenu(m, "改到其他天…", () => ChangePlanDate(p, row));
            if (goal != null) AddMenu(m, "重新安排「" + goal.Text + "」的每日進度…", () => SchedulePlans(goal));
            m.Items.Add(new Separator());
            AddMenu(m, "刪除", () =>
            {
                RememberForUndo();
                Data.Plans.Remove(p);
                SaveData();
                Render();
                ShowUndo("已刪除進度「" + Short(p.Text) + "」");
            });
            row.ContextMenu = m;
            return row;
        }

        public void Render()
        {
            renderedDay = DateTime.Today;
            titleText.Text = Data.Title;

            int activeTotal = Data.Items.Count(i => !i.Done);
            infoText.Text = string.Format("{0:M/d} 週{1} · {2}", DateTime.Today,
                "日一二三四五六"[(int)DateTime.Today.DayOfWeek],
                activeTotal == 0 ? "全部完成" : activeTotal + " 項未完成");

            // 月曆選了某一天時，只顯示那天截止的項目
            string selKey = selDate.HasValue ? selDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            IEnumerable<TodoItem> pool = Data.Items;
            if (selKey != null) pool = pool.Where(i => i.Due == selKey);

            var active = pool.Where(i => !i.Done).ToList();
            var ordered = SortByDue(active.Where(i => i.Star)).Concat(SortByDue(active.Where(i => !i.Star))).ToList();
            var done = pool.Where(i => i.Done).OrderByDescending(i => i.DoneAt ?? "").ToList();

            list.Children.Clear();
            if (selKey != null)
            {
                var bar = new TextBlock
                {
                    Foreground = Accent, FontSize = Math.Max(10, St.FontSize - 2), Cursor = Cursors.Hand,
                    Margin = new Thickness(0, 6, 0, 2), Background = Brushes.Transparent,
                    HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "回到全部項目",
                    Text = "只顯示 " + selDate.Value.ToString("M/d") + " 截止的項目　✕ 顯示全部"
                };
                bar.MouseLeftButtonUp += delegate { selDate = null; Render(); };
                list.Children.Add(bar);
            }
            if (active.Count == 0 && done.Count == 0)
            {
                list.Children.Add(new TextBlock
                {
                    Text = selKey != null
                        ? "這天沒有待辦事項。在上方輸入，就會新增成這天截止的項目。"
                        : "目前沒有待辦事項。在上方輸入後按 Enter 新增。",
                    Foreground = FgDim, TextWrapping = TextWrapping.Wrap,
                    FontSize = Math.Max(10, St.FontSize - 1), Margin = new Thickness(0, 10, 0, 0)
                });
            }

            foreach (var it in ordered) list.Children.Add(MakeRow(it));

            if (done.Count > 0)
            {
                var tg = new TextBlock
                {
                    Text = (Data.CompletedCollapsed ? "▸ " : "▾ ") + "已完成 " + done.Count,
                    Foreground = FgDim, FontSize = Math.Max(10, St.FontSize - 2),
                    Margin = new Thickness(0, 12, 0, 2), Cursor = Cursors.Hand,
                    Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left
                };
                tg.MouseLeftButtonUp += delegate
                {
                    Data.CompletedCollapsed = !Data.CompletedCollapsed;
                    SaveData();
                    Render();
                };
                list.Children.Add(tg);
                if (!Data.CompletedCollapsed)
                    foreach (var it in done) list.Children.Add(MakeRow(it));
            }

            RenderPlans(selKey);
            UpdatePlaceholder();
            RenderCalendar();
        }

        // ── 月曆 ──

        TextBlock CalArrow(string glyph, string tip, int delta)
        {
            var t = new TextBlock
            {
                Text = glyph, Foreground = FgDim, FontSize = St.FontSize + 4, Cursor = Cursors.Hand,
                Padding = new Thickness(6, 0, 6, 0), Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = tip
            };
            t.MouseEnter += delegate { t.Foreground = FgMain; };
            t.MouseLeave += delegate { t.Foreground = FgDim; };
            t.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            t.MouseLeftButtonUp += (s, e) => { e.Handled = true; calMonth = calMonth.AddMonths(delta); RenderCalendar(); };
            return t;
        }

        void RenderCalendar()
        {
            calPanel.Children.Clear();
            if (!St.ShowCalendar) return;

            double fs = St.FontSize, cell = CalCell;
            DateTime today = DateTime.Today;

            // 標題列：‹ 2026年12月 ›
            var hd = new Grid { Margin = new Thickness(0, 0, 0, 8), Width = 7 * cell };
            hd.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hd.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hd.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var prev = CalArrow("‹", "上個月", -1);
            var next = CalArrow("›", "下個月", 1);
            bool isThisMonth = calMonth == FirstOfMonth(today);
            var title = new TextBlock
            {
                Text = string.Format("{0} 年 {1} 月", calMonth.Year, calMonth.Month),
                Foreground = FgMain, FontWeight = FontWeights.SemiBold, FontSize = fs + 2,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, Cursor = isThisMonth ? Cursors.Arrow : Cursors.Hand,
                ToolTip = isThisMonth ? null : "回到本月"
            };
            title.MouseLeftButtonUp += delegate { calMonth = FirstOfMonth(today); RenderCalendar(); };
            Grid.SetColumn(title, 1);
            Grid.SetColumn(next, 2);
            hd.Children.Add(prev);
            hd.Children.Add(title);
            hd.Children.Add(next);
            calPanel.Children.Add(hd);

            // 星期列
            var wk = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
            foreach (char c in "日一二三四五六")
                wk.Children.Add(new TextBlock { Text = c.ToString(), Foreground = FgDim, FontSize = Math.Max(10, fs - 3), HorizontalAlignment = HorizontalAlignment.Center });
            calPanel.Children.Add(wk);

            // 這個畫面範圍內，每一天有哪些未完成項目到期
            var dueMap = new Dictionary<string, List<TodoItem>>();
            foreach (var it in Data.Items)
            {
                if (it.Done || !HasValidDue(it)) continue;
                List<TodoItem> l;
                if (!dueMap.TryGetValue(it.Due, out l)) { l = new List<TodoItem>(); dueMap[it.Due] = l; }
                l.Add(it);
            }
            // 每一天安排了哪些進度（未完成的）
            var planMap = new Dictionary<string, List<PlanItem>>();
            foreach (var p in Data.Plans)
            {
                if (p.Done || string.IsNullOrEmpty(p.Date)) continue;
                List<PlanItem> l;
                if (!planMap.TryGetValue(p.Date, out l)) { l = new List<PlanItem>(); planMap[p.Date] = l; }
                l.Add(p);
            }

            var days = new UniformGrid { Columns = 7, Rows = 6 };
            DateTime start = calMonth.AddDays(-(int)calMonth.DayOfWeek);
            Brush onAccent = B(255, 0x2B, 0x2B, 0x2B);
            Brush outMonth = B(70, 255, 255, 255);
            for (int i = 0; i < 42; i++)
            {
                DateTime d = start.AddDays(i);
                string key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool inMonth = d.Month == calMonth.Month;
                bool isToday = d == today;
                bool isSel = selDate.HasValue && selDate.Value == d;
                bool weekend = d.DayOfWeek == DayOfWeek.Sunday || d.DayOfWeek == DayOfWeek.Saturday;
                List<TodoItem> dueItems;
                dueMap.TryGetValue(key, out dueItems);
                List<PlanItem> dayPlans;
                planMap.TryGetValue(key, out dayPlans);
                bool anyDot = dueItems != null || dayPlans != null;

                var g = new Grid();
                var num = new TextBlock
                {
                    Text = d.Day.ToString(), FontSize = Math.Max(10, fs - 1),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = isToday ? onAccent : (!inMonth ? outMonth : (weekend ? FgDim : FgMain)),
                    FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                    Margin = new Thickness(0, 0, 0, anyDot ? 3 : 0)
                };
                g.Children.Add(num);
                if (anyDot)
                {
                    // 實心彩色點 = 每個到期的待辦各一個（用它自己的顏色）；空心藍圈 = 這天有安排進度
                    var dots = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, Math.Round(cell * 0.1)),
                        Opacity = inMonth ? 1 : 0.5
                    };
                    double ds = Math.Max(4, Math.Round(fs * 0.3, 1));
                    if (dueItems != null)
                    {
                        int max = dayPlans != null ? 3 : 4;   // 格子寬度有限，最多畫幾個點；全部項目看滑鼠提示
                        foreach (var it in dueItems.OrderByDescending(x => x.Star).Take(max))
                            dots.Children.Add(new System.Windows.Shapes.Ellipse
                            {
                                Width = ds, Height = ds, Fill = DotColors.Get(it.Color), Margin = new Thickness(0.8, 0, 0.8, 0),
                                Stroke = isToday ? onAccent : null, StrokeThickness = isToday ? 0.8 : 0
                            });
                    }
                    if (dayPlans != null)
                        dots.Children.Add(new System.Windows.Shapes.Ellipse
                        {
                            Width = ds, Height = ds, Fill = null, Stroke = isToday ? onAccent : PlanDot,
                            StrokeThickness = 1.2, Margin = new Thickness(0.8, 0, 0.8, 0)
                        });
                    g.Children.Add(dots);
                }

                double inner = cell - 4;
                var cellBorder = new Border
                {
                    Width = inner, Height = inner, CornerRadius = new CornerRadius(inner / 2),
                    Background = isToday ? Accent : Brushes.Transparent,
                    BorderBrush = isSel ? FgMain : null, BorderThickness = new Thickness(isSel ? 1.5 : 0),
                    Cursor = Cursors.Hand, Child = g
                };
                string tip = d.ToString("M月d日") + " 週" + "日一二三四五六"[(int)d.DayOfWeek];
                if (dueItems != null)
                    tip += "\n截止：\n" + string.Join("\n", dueItems.Select(x => "• " + x.Text));
                if (dayPlans != null)
                    tip += "\n進度：\n" + string.Join("\n", dayPlans.Select(x => "• " + x.Text));
                tip += isSel ? "\n（再點一次顯示全部項目）" : "\n（點一下只看這天的項目）";
                cellBorder.ToolTip = tip;
                if (!isToday)
                {
                    cellBorder.MouseEnter += delegate { cellBorder.Background = HoverBr; };
                    cellBorder.MouseLeave += delegate { cellBorder.Background = Brushes.Transparent; };
                }
                DateTime captured = d;
                cellBorder.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
                cellBorder.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    if (selDate.HasValue && selDate.Value == captured) selDate = null;
                    else
                    {
                        selDate = captured;
                        if (captured.Month != calMonth.Month || captured.Year != calMonth.Year) calMonth = FirstOfMonth(captured);
                    }
                    Render();
                };
                days.Children.Add(cellBorder);
            }
            calPanel.Children.Add(days);

            // 月曆下方：本月還有幾項到期
            int monthDue = Data.Items.Count(it => !it.Done && HasValidDue(it) && it.Due.StartsWith(calMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture)));
            calPanel.Children.Add(new TextBlock
            {
                Text = monthDue == 0 ? "這個月沒有到期的項目" : "這個月有 " + monthDue + " 項未完成的到期項目",
                Foreground = FgDim, FontSize = Math.Max(10, fs - 3), Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        UIElement MakeRow(TodoItem it)
        {
            var row = new Border
            {
                BorderBrush = LineBr, BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 6, 0, 6), Background = Brushes.Transparent
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Child = g;

            double fs = St.FontSize;
            double box = Math.Round(fs * 0.95);
            double topPad = Math.Max(0, Math.Round((fs * 1.33 - box) / 2));

            // 勾選框
            var chk = new Border
            {
                Width = box, Height = box, BorderBrush = it.Done ? FgDim : FgBox,
                BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3),
                Background = Brushes.Transparent, Margin = new Thickness(0, topPad, 10, 0),
                VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand,
                ToolTip = it.Done ? "標記為未完成" : "標記為完成"
            };
            chk.Child = new TextBlock
            {
                Text = it.Done ? "✓" : "", FontSize = Math.Max(9, box * 0.8), Foreground = FgDim,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 0, 0)
            };
            chk.MouseEnter += delegate { chk.Background = HoverBr; };
            chk.MouseLeave += delegate { chk.Background = Brushes.Transparent; };
            chk.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            chk.MouseLeftButtonUp += (s, e) => { e.Handled = true; ToggleDone(it); };
            g.Children.Add(chk);

            // 文字
            var tb = new TextBlock
            {
                Text = it.Text, TextWrapping = TextWrapping.Wrap,
                Foreground = it.Done ? FgDim : FgMain, VerticalAlignment = VerticalAlignment.Top
            };
            if (it.Done) tb.TextDecorations = TextDecorations.Strikethrough;
            tb.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { e.Handled = true; dragArmed = false; BeginEditItem(g, tb, it); }
            };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            // 截止日期
            if (!string.IsNullOrEmpty(it.Due))
            {
                Brush dueBrush;
                string dueText = DueLabel(it, out dueBrush);
                var dl = new TextBlock
                {
                    Text = dueText, Foreground = dueBrush, FontSize = Math.Max(10, fs - 2),
                    VerticalAlignment = VerticalAlignment.Center
                };
                // 日期前的小點：和月曆上的點點同一個顏色，方便對照
                double ds = Math.Max(5, Math.Round(fs * 0.4));
                var dueBox = new StackPanel
                {
                    Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(10, Math.Round(fs * 0.12), 0, 0),
                    ToolTip = "截止日期：" + it.Due + "\n月曆點點：" + DotColors.Name(it.Color) + "色（右鍵可更換）"
                };
                dueBox.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = ds, Height = ds, Fill = DotColors.Get(it.Color), Opacity = it.Done ? 0.5 : 1,
                    Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
                });
                dueBox.Children.Add(dl);
                Grid.SetColumn(dueBox, 2);
                g.Children.Add(dueBox);
            }

            // 重要星號
            var star = new TextBlock
            {
                Text = it.Star ? "★" : "☆", Foreground = it.Star ? (it.Done ? FgDim : Accent) : FgDim,
                Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top,
                Background = Brushes.Transparent, Opacity = it.Star ? 1 : 0,
                ToolTip = it.Star ? "取消重要" : "標記為重要"
            };
            star.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            star.MouseLeftButtonUp += (s, e) => { e.Handled = true; it.Star = !it.Star; SaveData(); Render(); };
            Grid.SetColumn(star, 3);
            g.Children.Add(star);

            row.MouseEnter += delegate { if (!it.Done) star.Opacity = 1; };
            row.MouseLeave += delegate { star.Opacity = it.Star ? 1 : 0; };

            row.ContextMenu = BuildItemMenu(it, g, tb);

            // 拖曳排序（僅未完成項目）
            if (!it.Done)
            {
                row.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount == 1) { dragArmed = true; dragStart = e.GetPosition(this); dragItem = it; }
                };
                row.MouseLeftButtonUp += delegate { dragArmed = false; };
                row.MouseMove += (s, e) =>
                {
                    if (!dragArmed || dragItem != it || e.LeftButton != MouseButtonState.Pressed) return;
                    Point p = e.GetPosition(this);
                    if (Math.Abs(p.Y - dragStart.Y) > SystemParameters.MinimumVerticalDragDistance + 2)
                    {
                        dragArmed = false;
                        row.Opacity = 0.45;
                        DragDrop.DoDragDrop(row, new DataObject("memo-item", it.Id), DragDropEffects.Move);
                        row.Opacity = 1;
                    }
                };
                row.AllowDrop = true;
                row.DragOver += (s, e) =>
                {
                    e.Handled = true;
                    if (!e.Data.GetDataPresent("memo-item")) { e.Effects = DragDropEffects.None; return; }
                    e.Effects = DragDropEffects.Move;
                    bool before = e.GetPosition(row).Y < row.ActualHeight / 2;
                    row.BorderBrush = Accent;
                    row.BorderThickness = before ? new Thickness(0, 2, 0, 0) : new Thickness(0, 0, 0, 2);
                };
                row.DragLeave += delegate { row.BorderBrush = LineBr; row.BorderThickness = new Thickness(0, 0, 0, 1); };
                row.Drop += (s, e) =>
                {
                    e.Handled = true;
                    row.BorderBrush = LineBr;
                    row.BorderThickness = new Thickness(0, 0, 0, 1);
                    var id = e.Data.GetData("memo-item") as string;
                    bool before = e.GetPosition(row).Y < row.ActualHeight / 2;
                    MoveItem(id, it, before);
                };
            }
            return row;
        }

        static bool HasValidDue(TodoItem it)
        {
            DateTime d;
            return !string.IsNullOrEmpty(it.Due)
                && DateTime.TryParseExact(it.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        // 有截止日期的依日期由近到遠排（逾期的自然排最前），同一天維持原本順序；
        // 沒有截止日期的放在後面，維持手動拖曳的順序。
        static IEnumerable<TodoItem> SortByDue(IEnumerable<TodoItem> items)
        {
            var list = items.ToList();
            return list.Where(HasValidDue).OrderBy(i => i.Due, StringComparer.Ordinal)
                       .Concat(list.Where(i => !HasValidDue(i)));
        }

        static string DueLabel(TodoItem it, out Brush brush)
        {
            brush = FgDim;
            DateTime d;
            if (!DateTime.TryParseExact(it.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return it.Due;
            int days = (d.Date - DateTime.Today).Days;
            if (it.Done) return d.ToString("M/d");
            if (days < 0) { brush = Danger; return "逾期 " + d.ToString("M/d"); }
            if (days == 0) { brush = Accent; return "今天"; }
            if (days == 1) { brush = Accent; return "明天"; }
            return d.ToString("M/d");
        }

        ContextMenu BuildItemMenu(TodoItem it, Grid g, TextBlock tb)
        {
            var m = new ContextMenu();
            AddMenu(m, "編輯文字", () => BeginEditItem(g, tb, it));
            AddMenu(m, it.Done ? "標記為未完成" : "標記為完成", () => ToggleDone(it));
            AddMenu(m, it.Star ? "取消重要" : "標記為重要 ★", () => { it.Star = !it.Star; SaveData(); Render(); });
            m.Items.Add(new Separator());
            AddMenu(m, "設定截止日期…", () => PickDue(it));

            // 月曆點點顏色
            var colorMenu = new MenuItem { Header = "月曆點點顏色" };
            string curHex = string.IsNullOrEmpty(it.Color) ? DotColors.Default : it.Color;
            for (int ci = 0; ci < DotColors.Hex.Length; ci++)
            {
                string hex = DotColors.Hex[ci];
                var mi = new MenuItem
                {
                    Header = DotColors.Names[ci] + "色", IsChecked = hex == curHex,
                    Icon = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = DotColors.Get(hex), Stroke = Brushes.Gray, StrokeThickness = 0.5 }
                };
                mi.Click += delegate { SetColor(it, hex); };
                colorMenu.Items.Add(mi);
            }
            m.Items.Add(colorMenu);
            if (!string.IsNullOrEmpty(it.Due))
                AddMenu(m, "清除截止日期", () => { it.Due = null; SaveData(); Render(); });
            m.Items.Add(new Separator());
            if (!it.Done)
            {
                int linked = Data.Plans.Count(p => p.GoalId == it.Id);
                AddMenu(m, linked > 0 ? "調整每日進度…（已排 " + linked + " 天）" : "安排每日進度…", () => SchedulePlans(it));
                m.Items.Add(new Separator());
            }
            int planCount = Data.Plans.Count(p => p.GoalId == it.Id);
            AddMenu(m, planCount > 0 ? "刪除（連同 " + planCount + " 項進度）" : "刪除", () =>
            {
                RememberForUndo();
                Data.Items.Remove(it);
                int removedPlans = Data.Plans.RemoveAll(p => p.GoalId == it.Id);
                SaveData();
                ShowUndo("已刪除「" + Short(it.Text) + "」" + (removedPlans > 0 ? "和 " + removedPlans + " 項進度" : ""));
                Render();
            });
            return m;
        }

        static void AddMenu(ItemsControl m, string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += delegate { act(); };
            m.Items.Add(mi);
        }

        void ShowMainMenu(UIElement target)
        {
            var m = new ContextMenu();
            AddMenu(m, "設定（大小、外觀、開機啟動）…", OpenSettings);
            AddMenu(m, "重新命名標題", EditTitle);
            var clear = new MenuItem { Header = "清除已完成項目", IsEnabled = Data.Items.Any(i => i.Done) };
            clear.Click += delegate { ClearDone(); };
            m.Items.Add(clear);
            AddMenu(m, "從備份還原…", OpenRestore);
            AddMenu(m, "開啟程式資料夾", OpenFolder);
            m.Items.Add(new Separator());
            AddMenu(m, "結束掛件", ExitApp);
            if (target != null) { m.PlacementTarget = target; m.Placement = PlacementMode.Bottom; }
            m.IsOpen = true;
        }

        // ── 行內編輯 ──

        void InlineEdit(Grid parent, TextBlock tb, string initial, Action<string> onCommit)
        {
            var box = new TextBox
            {
                Text = initial, Background = EditBg, Foreground = FgMain, CaretBrush = FgMain,
                BorderThickness = new Thickness(0), FontSize = tb.FontSize, FontWeight = tb.FontWeight,
                TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), Margin = new Thickness(-2, -1, 0, -1),
                SelectionBrush = Accent, VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(box, Grid.GetColumn(tb));
            Grid.SetRow(box, Grid.GetRow(tb));
            tb.Visibility = Visibility.Collapsed;
            parent.Children.Add(box);

            bool finished = false;
            Action<bool> finish = commit =>
            {
                if (finished) return;
                finished = true;
                string v = box.Text.Trim();
                parent.Children.Remove(box);
                tb.Visibility = Visibility.Visible;
                if (commit && v.Length > 0 && v != initial) onCommit(v);
            };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; finish(true); }
                else if (e.Key == Key.Escape) { e.Handled = true; finish(false); }
            };
            box.LostKeyboardFocus += delegate { finish(true); };
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Activate();
                Keyboard.Focus(box);
                box.SelectAll();
            }), DispatcherPriority.Input);
        }

        void BeginEditItem(Grid g, TextBlock tb, TodoItem it)
        {
            InlineEdit(g, tb, it.Text, v => { it.Text = v; SaveData(); Render(); });
        }

        void EditTitle()
        {
            InlineEdit(header, titleText, Data.Title, v => { Data.Title = v; SaveData(); Render(); });
        }

        // ── 動作 ──

        // 在某個元件下方跳出小日曆。回傳 false 表示使用者取消；result 為 null 表示「不設期限」
        bool AskDate(FrameworkElement anchor, string title, string current, bool allowNone, out string result)
        {
            var dlg = new DueDialog(current, AnchorPoint(anchor), title, allowNone);
            bool ok = dlg.ShowDialog() == true;
            result = dlg.Result;
            return ok;
        }

        Point AnchorPoint(FrameworkElement el)
        {
            try
            {
                Point p = el.PointToScreen(new Point(0, el.ActualHeight + 6));
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) p = src.CompositionTarget.TransformFromDevice.Transform(p);
                return p;
            }
            catch { return CursorDip(); }
        }

        // 待辦輸入框按 Enter：先選截止日期（月曆已選某天時直接用那天），再新增
        void SubmitTodo()
        {
            string text = input.Text.Trim();
            if (text.Length == 0) return;
            // 月曆已選某天時，那天會預先選好（再點一下就完成），但仍可先挑顏色
            var dlg = new DueDialog(selDate.HasValue ? DayKey(selDate.Value) : null, AnchorPoint(input),
                                    "「" + text + "」要在哪天之前完成？", true, lastColor, true);
            if (dlg.ShowDialog() != true)
            {
                Keyboard.Focus(input);   // 取消：文字留著，可以再按一次 Enter
                return;
            }
            lastColor = dlg.ResultColor;
            AddItem(text, dlg.Result, dlg.ResultColor);
            input.Clear();
            Activate();
            Keyboard.Focus(input);
        }

        string lastColor = DotColors.Default;   // 記住上次選的顏色，下次預設用它

        void AddItem(string text, string due, string color)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            Data.Items.Add(new TodoItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Text = text,
                Created = DateTime.Now.ToString("s"),
                Due = due,
                Color = color
            });
            SaveData();
            Render();
        }

        // 進度輸入框按 Enter：選要排在哪一天
        void SubmitPlan()
        {
            string text = planInput.Text.Trim();
            if (text.Length == 0) return;
            string day;
            if (selDate.HasValue) day = DayKey(selDate.Value);
            else if (!AskDate(planInput, "「" + text + "」排在哪一天？", null, false, out day) || day == null)
            {
                Keyboard.Focus(planInput);
                return;
            }
            Data.Plans.Add(new PlanItem { Id = Guid.NewGuid().ToString("N"), Date = day, Text = text, Created = DateTime.Now.ToString("s") });
            SaveData();
            Render();
            planInput.Clear();
            Activate();
            Keyboard.Focus(planInput);
        }

        // 為某個待辦目標（例如考試）安排每天的進度
        void SchedulePlans(TodoItem goal)
        {
            if (!HasValidDue(goal))
            {
                string due;
                if (!AskDate(input, "先設定「" + goal.Text + "」的截止日期", null, false, out due) || due == null) return;
                goal.Due = due;
                SaveData();
                Render();
            }
            DateTime dueDate = DateTime.ParseExact(goal.Due, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (dueDate <= DateTime.Today)
            {
                MessageBox.Show("「" + goal.Text + "」的截止日是今天或已經過了，沒有可以安排的日子。\n可以先修改截止日期。", "安排每日進度");
                return;
            }
            var existing = Data.Plans.Where(p => p.GoalId == goal.Id).ToList();
            var dlg = new PlanDialog(goal, dueDate, existing);
            if (dlg.ShowDialog() != true) return;

            foreach (var kv in dlg.Result)
            {
                var same = existing.Where(p => p.Date == kv.Key).ToList();
                if (kv.Value.Length == 0)
                {
                    foreach (var p in same) if (!p.Done) Data.Plans.Remove(p);
                }
                else if (same.Count > 0)
                {
                    same[0].Text = kv.Value;
                }
                else
                {
                    Data.Plans.Add(new PlanItem
                    {
                        Id = Guid.NewGuid().ToString("N"), Date = kv.Key, Text = kv.Value,
                        GoalId = goal.Id, Created = DateTime.Now.ToString("s")
                    });
                }
            }
            SaveData();
            Render();
        }

        void TogglePlan(PlanItem p)
        {
            p.Done = !p.Done;
            SaveData();
            Render();
        }

        void ChangePlanDate(PlanItem p, FrameworkElement anchor)
        {
            string day;
            if (!AskDate(anchor, "把「" + p.Text + "」改到哪一天？", p.Date, false, out day) || day == null) return;
            p.Date = day;
            SaveData();
            Render();
        }

        void ToggleDone(TodoItem it)
        {
            it.Done = !it.Done;
            it.DoneAt = it.Done ? DateTime.Now.ToString("s") : null;
            SaveData();
            Render();
        }

        void MoveItem(string id, TodoItem target, bool before)
        {
            var src = Data.Items.FirstOrDefault(i => i.Id == id);
            if (src == null || src == target) return;
            Data.Items.Remove(src);
            int idx = Data.Items.IndexOf(target);
            if (!before) idx++;
            Data.Items.Insert(Math.Max(0, Math.Min(idx, Data.Items.Count)), src);
            src.Star = target.Star;   // 拖進「重要」區就成為重要項目，反之亦然
            SaveData();
            Render();
        }

        void PickDue(TodoItem it)
        {
            var dlg = new DueDialog(it.Due, CursorDip(), "「" + it.Text + "」要在哪天之前完成？", true, it.Color, true);
            if (dlg.ShowDialog() == true)
            {
                it.Due = dlg.Result;
                it.Color = dlg.ResultColor;
                SaveData();
                Render();
            }
        }

        void SetColor(TodoItem it, string hex)
        {
            it.Color = hex;
            lastColor = hex;
            SaveData();
            Render();
        }

        public void ClearDone()
        {
            int n = Data.Items.Count(i => i.Done);
            if (n == 0) return;
            if (MessageBox.Show("要清除 " + n + " 個已完成項目嗎？\n清除後 8 秒內可以按「復原」救回來。", "清除已完成項目",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            RememberForUndo();
            Data.Items.RemoveAll(i => i.Done);
            SaveData();
            Render();
            ShowUndo("已清除 " + n + " 個已完成項目");
        }

        public void OpenFolder()
        {
            try { Process.Start("explorer.exe", "\"" + Dir.TrimEnd('\\') + "\""); } catch { }
        }

        void OpenSettings()
        {
            if (settingsWin != null) { settingsWin.Activate(); return; }
            settingsWin = new SettingsWindow(this);
            settingsWin.Closed += delegate { settingsWin = null; };
            settingsWin.Show();
            settingsWin.Activate();
        }

        public void ExitApp()
        {
            UserExit = true;
            SaveData();
            SaveSettings();
            if (settingsWin != null) settingsWin.Close();
            Close();
        }

        public void SaveData() { Storage.Save(dataPath, Data); }

        // ── 自動備份 ──

        public string BackupDir { get { return Path.Combine(Dir, "backups"); } }

        // 每天第一次（開機或跨日）把 data.json 複製一份到 backups\data-日期.json，只保留最近 7 份
        void DailyBackup()
        {
            try
            {
                if (!File.Exists(dataPath)) return;
                Directory.CreateDirectory(BackupDir);
                string target = Path.Combine(BackupDir, "data-" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
                if (!File.Exists(target)) File.Copy(dataPath, target);
                foreach (var f in Directory.GetFiles(BackupDir, "data-????-??-??.json").OrderByDescending(x => x, StringComparer.Ordinal).Skip(7))
                    File.Delete(f);
            }
            catch (Exception ex) { Log.Write("Backup failed: " + ex.Message); }
        }

        // 還原某一份備份：先把目前內容另存一份，再換成備份的內容
        public bool RestoreBackup(string file)
        {
            var d = Storage.Load<TodoData>(file);
            if (d == null) return false;
            try
            {
                Directory.CreateDirectory(BackupDir);
                if (File.Exists(dataPath))
                    File.Copy(dataPath, Path.Combine(BackupDir, "before-restore-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json"), true);
                foreach (var f in Directory.GetFiles(BackupDir, "before-restore-*.json").OrderByDescending(x => x, StringComparer.Ordinal).Skip(5))
                    File.Delete(f);
            }
            catch (Exception ex) { Log.Write("Pre-restore copy failed: " + ex.Message); }
            ReplaceData(d);
            return true;
        }

        void ReplaceData(TodoData d)
        {
            if (d.Items == null) d.Items = new List<TodoItem>();
            if (d.Plans == null) d.Plans = new List<PlanItem>();
            if (string.IsNullOrWhiteSpace(d.Title)) d.Title = "待辦事項";
            Data = d;
            selDate = null;
            SaveData();
            Render();
        }

        void OpenRestore()
        {
            var w = new RestoreWindow(this);
            w.ShowDialog();
        }

        // ── 開機提醒（Windows 通知） ──

        static string Names<T>(List<T> items, Func<T, string> text)
        {
            var names = items.Take(2).Select(x => Short(text(x)));
            return string.Join("、", names) + (items.Count > 2 ? " 等 " + items.Count + " 項" : "");
        }

        // 組出提醒內容；沒有任何需要提醒的事就回傳 false
        bool BuildReminder(out string title, out string body)
        {
            DateTime today = DateTime.Today;
            string t = DayKey(today), tm = DayKey(today.AddDays(1));
            title = "今天的待辦提醒 · " + today.ToString("M/d") + " 週" + "日一二三四五六"[(int)today.DayOfWeek];

            var active = Data.Items.Where(i => !i.Done && HasValidDue(i)).ToList();
            var dueToday = active.Where(i => i.Due == t).OrderByDescending(i => i.Star).ToList();
            var overdue = active.Where(i => string.CompareOrdinal(i.Due, t) < 0).OrderBy(i => i.Due).ToList();
            var dueTomorrow = active.Where(i => i.Due == tm).OrderByDescending(i => i.Star).ToList();
            var plansToday = Data.Plans.Where(p => !p.Done && p.Date == t).ToList();
            int oldPlans = Data.Plans.Count(p => !p.Done && string.CompareOrdinal(p.Date, t) < 0);

            var lines = new List<string>();
            if (dueToday.Count > 0) lines.Add("今天截止：" + Names(dueToday, x => x.Text));
            if (overdue.Count > 0) lines.Add("已逾期：" + Names(overdue, x => x.Text));
            if (dueTomorrow.Count > 0) lines.Add("明天截止：" + Names(dueTomorrow, x => x.Text));
            if (plansToday.Count > 0) lines.Add("今天的進度：" + Names(plansToday, x => x.Text));
            if (oldPlans > 0) lines.Add("還有 " + oldPlans + " 項之前沒完成的進度");

            body = string.Join("\n", lines);
            if (body.Length > 250) body = body.Substring(0, 249) + "…";   // Windows 通知文字有長度上限
            return lines.Count > 0;
        }

        // 在右下角跳出 Windows 通知。force = true 時（設定裡的「測試」），沒事可提醒也會顯示一則
        public void ShowReminder(bool force)
        {
            string title, body;
            if (!BuildReminder(out title, out body))
            {
                if (!force) return;
                body = "沒有逾期、今天或明天截止的待辦，也沒有今天的進度。";
            }
            Notify(title, body);
        }

        // 截止前一天晚上的提醒內容：只有「明天截止」的待辦時才提醒
        bool BuildEveningReminder(out string title, out string body)
        {
            DateTime tomorrow = DateTime.Today.AddDays(1);
            string tm = DayKey(tomorrow);
            title = "明天截止提醒 · " + tomorrow.ToString("M/d") + " 週" + "日一二三四五六"[(int)tomorrow.DayOfWeek];
            var due = Data.Items.Where(i => !i.Done && i.Due == tm).OrderByDescending(i => i.Star).ToList();
            var plans = Data.Plans.Where(p => !p.Done && p.Date == tm).ToList();
            var lines = new List<string>();
            if (due.Count > 0)
            {
                // 項目不多就逐行列出，比較清楚
                if (due.Count <= 4) lines.AddRange(due.Select(i => "• " + Short(i.Text)));
                else lines.Add("明天截止：" + Names(due, x => x.Text));
            }
            if (due.Count > 0 && plans.Count > 0) lines.Add("明天的進度：" + Names(plans, x => x.Text));
            body = string.Join("\n", lines);
            if (body.Length > 250) body = body.Substring(0, 249) + "…";
            return due.Count > 0;
        }

        public void ShowEveningReminder(bool force)
        {
            string title, body;
            if (!BuildEveningReminder(out title, out body))
            {
                if (!force) return;
                body = "明天沒有截止的待辦。";
            }
            Notify(title, body);
        }

        // 每 2 秒的檢查裡呼叫：到了設定的時間、今天還沒提醒過，就提醒一次
        void CheckEveningReminder()
        {
            if (!St.EveningReminder || startupReminderPending) return;
            DateTime now = DateTime.Now;
            if (now.Hour < St.EveningHour) return;
            string today = DayKey(now.Date);
            if (St.LastEvening == today) return;
            St.LastEvening = today;
            // 晚上才開機、剛跳過開機提醒（裡面已含明天截止）的話，就不重複提醒
            DateTime last;
            bool justReminded = DateTime.TryParse(St.LastReminder, CultureInfo.InvariantCulture, DateTimeStyles.None, out last)
                                && (now - last).TotalMinutes < 60;
            SaveSettings();
            if (!justReminded) ShowEveningReminder(false);
        }

        void Notify(string title, string body)
        {
            try
            {
                var ni = new System.Windows.Forms.NotifyIcon
                {
                    Icon = System.Drawing.Icon.ExtractAssociatedIcon(Shortcuts.ExePath),
                    Text = "桌面常駐備忘錄",
                    Visible = true
                };
                bool disposed = false;
                Action cleanup = () =>
                {
                    if (disposed) return;
                    disposed = true;
                    ni.Visible = false;
                    ni.Dispose();
                };
                ni.BalloonTipClicked += delegate { PeekToFront(); cleanup(); };   // 點通知就把掛件叫到最前面
                ni.BalloonTipClosed += delegate { cleanup(); };
                ni.MouseClick += delegate { PeekToFront(); cleanup(); };
                ni.ShowBalloonTip(15000, title, body, System.Windows.Forms.ToolTipIcon.None);
                // 保險：一段時間後一定把右下角的小圖示收掉
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                t.Tick += delegate { t.Stop(); cleanup(); };
                t.Start();
            }
            catch (Exception ex) { Log.Write("Reminder failed: " + ex.Message); }
        }

        // 開機（掛件啟動）時排程一次提醒：等 15 秒讓 Windows 登入完成，避免通知被吃掉。
        // 因檔案總管重啟而自動重開、或 1 小時內已經提醒過，就不再提醒。
        bool startupReminderPending;   // 開機提醒還在等待時，先不做晚上提醒，避免同時跳兩則

        void ScheduleStartupReminder()
        {
            if (!St.StartupReminder || Program.StartedByRestart) return;
            DateTime last;
            if (DateTime.TryParse(St.LastReminder, CultureInfo.InvariantCulture, DateTimeStyles.None, out last)
                && (DateTime.Now - last).TotalMinutes < 60) return;
            startupReminderPending = true;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            t.Tick += delegate
            {
                t.Stop();
                startupReminderPending = false;
                if (!St.StartupReminder) return;
                St.LastReminder = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
                SaveSettings();
                ShowReminder(false);
            };
            t.Start();
        }

        // ── 刪除後可復原 ──

        string undoSnapshot;
        Border toast;
        TextBlock toastText;
        DispatcherTimer toastTimer;

        // 在刪除「之前」呼叫：記下目前的完整內容
        void RememberForUndo()
        {
            undoSnapshot = Storage.ToJson(Data);
        }

        // 在刪除「之後」呼叫：顯示提示列，8 秒內可以按「復原」（或 Ctrl+Z）
        void ShowUndo(string message)
        {
            toastText.Text = message;
            toast.Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
        }

        void HideToast()
        {
            toastTimer.Stop();
            toast.Visibility = Visibility.Collapsed;
        }

        void Undo()
        {
            if (undoSnapshot == null) return;
            var d = Storage.FromJson<TodoData>(undoSnapshot);
            undoSnapshot = null;
            HideToast();
            if (d != null) ReplaceData(d);
        }

        static string Short(string s) { return s.Length > 14 ? s.Substring(0, 13) + "…" : s; }

        void BuildToast()
        {
            toastText = new TextBlock { Foreground = FgMain, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
            var undoBtn = new TextBlock
            {
                Text = "復原", Foreground = Accent, FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand,
                Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                TextDecorations = TextDecorations.Underline, Background = Brushes.Transparent, ToolTip = "復原（Ctrl+Z）"
            };
            undoBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            undoBtn.MouseLeftButtonUp += (s, e) => { e.Handled = true; Undo(); };
            var close = new TextBlock { Text = "✕", Foreground = FgDim, Cursor = Cursors.Hand, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            close.MouseLeftButtonDown += (s, e) => { e.Handled = true; };
            close.MouseLeftButtonUp += (s, e) => { e.Handled = true; HideToast(); };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(toastText);
            sp.Children.Add(undoBtn);
            sp.Children.Add(close);
            toast = new Border
            {
                Background = B(235, 0x26, 0x28, 0x30), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 7, 12, 7),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 4), Child = sp, Visibility = Visibility.Collapsed,
                BorderBrush = B(60, 255, 255, 255), BorderThickness = new Thickness(1)
            };
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            toastTimer.Tick += delegate { HideToast(); };
        }

        public void SaveSettings()
        {
            if (WindowState == WindowState.Normal)
            {
                St.Left = Left;
                St.Top = Top;
                St.Width = Width;
                St.Height = Height;
                St.HasPosition = true;
            }
            Storage.Save(settingsPath, St);
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            St.FontSize = Math.Max(10, Math.Min(28, St.FontSize + (e.Delta > 0 ? 1 : -1)));
            ApplyStyle();
            Render();
            SaveSettings();
            if (settingsWin != null) settingsWin.SyncFromMain();
        }

        Point CursorDip()
        {
            try
            {
                Point p = PointToScreen(Mouse.GetPosition(this));
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null) p = src.CompositionTarget.TransformFromDevice.Transform(p);
                return p;
            }
            catch { return new Point(Left + 40, Top + 40); }
        }

        // ── 桌面層級處理 ──

        void OnSourceInit(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
            Native.MakeToolWindow(hwnd);
            EnsureOwner();
            SendToBottom();

            watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            watchdog.Tick += delegate
            {
                if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
                if (!IsVisible) Show();
                EnsureOwner();
                CheckEveningReminder();
                if (DateTime.Today != renderedDay)
                {
                    DailyBackup();
                    // 跨日（或跨月）時，月曆跟著換到新的這個月
                    if (calMonth == FirstOfMonth(renderedDay)) calMonth = FirstOfMonth(DateTime.Today);
                    Render();
                }
            };
            watchdog.Start();

            ScheduleStartupReminder();
        }

        // 把掛件掛在「桌面」視窗之下（owner）：按 Win+D 顯示桌面時不會被藏起來，
        // 而且永遠在桌布（含 Wallpaper Engine）之上、其他程式視窗之下。
        void EnsureOwner()
        {
            if (hwnd == IntPtr.Zero) return;
            IntPtr host = Native.FindDesktopHost();
            if (host != IntPtr.Zero && Native.GetOwner(hwnd) != host)
            {
                Native.SetOwner(hwnd, host);
                SendToBottom();
            }
        }

        void SendToBottom()
        {
            if (hwnd == IntPtr.Zero || allowTop) return;
            Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        DispatcherTimer peekTimer;

        void PeekToFront()
        {
            allowTop = true;
            if (!IsVisible) Show();
            WindowState = WindowState.Normal;
            Native.SetWindowPos(hwnd, Native.HWND_TOP, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE);
            Activate();

            // 保險：只要前景不是掛件（例如啟用失敗、或使用者已點到別處）就退回桌面層
            if (peekTimer == null)
            {
                peekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                peekTimer.Tick += delegate
                {
                    if (!allowTop) { peekTimer.Stop(); return; }
                    if (Native.GetForegroundWindow() != hwnd && !OwnedWindowActive()) EndPeek();
                };
            }
            peekTimer.Stop();
            peekTimer.Start();
        }

        bool OwnedWindowActive()
        {
            // 選單、對話框開著時不要退回
            foreach (Window w in Application.Current.Windows)
                if (w != this && w.IsActive) return true;
            return false;
        }

        void EndPeek()
        {
            allowTop = false;
            if (peekTimer != null) peekTimer.Stop();
            SendToBottom();
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x0084: // WM_NCHITTEST：邊緣可拖曳調整大小
                    {
                        long lp = lParam.ToInt64();
                        int x = (short)(lp & 0xFFFF), y = (short)((lp >> 16) & 0xFFFF);
                        Native.RECT r;
                        Native.GetWindowRect(h, out r);
                        const int b = 8;
                        bool L = x < r.Left + b, R = x >= r.Right - b, T = y < r.Top + b, Bt = y >= r.Bottom - b;
                        int ht = 0;
                        if (T && L) ht = 13; else if (T && R) ht = 14;
                        else if (Bt && L) ht = 16; else if (Bt && R) ht = 17;
                        else if (L) ht = 10; else if (R) ht = 11;
                        else if (T) ht = 12; else if (Bt) ht = 15;
                        if (ht != 0) { handled = true; return new IntPtr(ht); }
                        break;
                    }
                case 0x0046: // WM_WINDOWPOSCHANGING：強制留在最底層
                    if (!allowTop)
                    {
                        var wp = (Native.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Native.WINDOWPOS));
                        if ((wp.flags & Native.SWP_NOZORDER) == 0)
                        {
                            wp.hwndInsertAfter = Native.HWND_BOTTOM;
                            Marshal.StructureToPtr(wp, lParam, false);
                        }
                    }
                    break;
                case 0x0232: // WM_EXITSIZEMOVE：移動/縮放結束時存檔
                    SaveSettings();
                    if (settingsWin != null) settingsWin.SyncFromMain();
                    break;
            }
            return IntPtr.Zero;
        }
    }

    // ───────────────────────── 截止日期對話框 ─────────────────────────

    public class DueDialog : Window
    {
        public string Result;
        public string ResultColor;     // 選到的點點顏色（只有 pickColor 時才有意義）
        readonly Calendar cal;
        readonly List<Border> swatches = new List<Border>();

        public DueDialog(string current, Point near, string prompt, bool allowNone)
            : this(current, near, prompt, allowNone, null, false) { }

        public DueDialog(string current, Point near, string prompt, bool allowNone, string color, bool pickColor)
        {
            ResultColor = string.IsNullOrEmpty(color) ? DotColors.Default : color;
            Title = "選擇日期";
            WindowStyle = WindowStyle.ToolWindow;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
            FontSize = 13;
            Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
            Left = near.X;
            Top = near.Y;

            DateTime cur;
            bool has = DateTime.TryParseExact(current, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out cur);

            var sp = new StackPanel { Margin = new Thickness(12), MaxWidth = 300 };
            sp.Children.Add(new TextBlock { Text = prompt, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
            sp.Children.Add(new TextBlock { Text = pickColor ? "先選點點顏色，再點日期就完成" : "直接點日期就完成", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) });

            if (pickColor)
            {
                sp.Children.Add(new TextBlock { Text = "月曆上的點點顏色", FontSize = 12, Margin = new Thickness(0, 2, 0, 4) });
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                for (int i = 0; i < DotColors.Hex.Length; i++)
                {
                    string hex = DotColors.Hex[i];
                    var sw = new Border
                    {
                        Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 4),
                        Background = DotColors.Get(hex), Cursor = Cursors.Hand, Tag = hex,
                        ToolTip = DotColors.Names[i]
                    };
                    sw.MouseLeftButtonUp += delegate { ResultColor = hex; UpdateSwatches(); };
                    swatches.Add(sw);
                    row.Children.Add(sw);
                }
                sp.Children.Add(row);
                UpdateSwatches();
            }

            cal = new Calendar
            {
                DisplayDate = (has && cur >= DateTime.Today) ? cur : DateTime.Today,
                HorizontalAlignment = HorizontalAlignment.Left,
                LayoutTransform = new ScaleTransform(1.25, 1.25)   // 放大一點比較好點
            };
            cal.BlackoutDates.AddDatesInPast();   // 過去的日期不能選（要先設，再設已選日期）
            if (has && cur >= DateTime.Today) cal.SelectedDate = cur;
            // 點日期按鈕就直接確定（包括再點一次已選的日期）
            cal.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (!IsInDayButton(e.OriginalSource as DependencyObject)) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (cal.SelectedDate.HasValue) Finish(cal.SelectedDate.Value);
                }), DispatcherPriority.Background);
            };
            sp.Children.Add(cal);

            var quick = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            quick.Children.Add(Btn("今天", delegate { Finish(DateTime.Today); }));
            quick.Children.Add(Btn("明天", delegate { Finish(DateTime.Today.AddDays(1)); }));
            quick.Children.Add(Btn("後天", delegate { Finish(DateTime.Today.AddDays(2)); }));
            int toMon = ((int)DayOfWeek.Monday - (int)DateTime.Today.DayOfWeek + 7) % 7;
            if (toMon == 0) toMon = 7;
            quick.Children.Add(Btn("下週一", delegate { Finish(DateTime.Today.AddDays(toMon)); }));
            sp.Children.Add(quick);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            if (allowNone)
            {
                var none = Btn(has ? "清除日期" : "不設期限", delegate { Result = null; DialogResult = true; });
                DockPanel.SetDock(none, Dock.Left);
                bottom.Children.Add(none);
            }
            var cancel = Btn("取消", delegate { DialogResult = false; });
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right);
            bottom.Children.Add(cancel);
            sp.Children.Add(bottom);
            Content = sp;

            Loaded += delegate
            {
                Rect wa = SystemParameters.WorkArea;
                if (Left + ActualWidth > wa.Right) Left = wa.Right - ActualWidth - 8;
                if (Top + ActualHeight > wa.Bottom) Top = wa.Bottom - ActualHeight - 8;
                if (Left < wa.Left) Left = wa.Left + 8;
                if (Top < wa.Top) Top = wa.Top + 8;
                Activate();
            };
        }

        bool finished;

        void UpdateSwatches()
        {
            foreach (var sw in swatches)
            {
                bool sel = (string)sw.Tag == ResultColor;
                sw.BorderBrush = sel ? Brushes.Black : new SolidColorBrush(Color.FromArgb(60, 0, 0, 0));
                sw.BorderThickness = new Thickness(sel ? 3 : 1);
                sw.Child = sel ? new TextBlock { Text = "✓", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null;
            }
        }

        void Finish(DateTime d)
        {
            if (finished) return;
            finished = true;
            Result = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            DialogResult = true;
        }

        static bool IsInDayButton(DependencyObject o)
        {
            while (o != null)
            {
                if (o is CalendarDayButton) return true;
                o = (o is Visual || o is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
            }
            return false;
        }

        static Button Btn(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 6, 0), MinWidth = 56 };
            b.Click += click;
            return b;
        }
    }

    // ───────────────────────── 安排每日進度 ─────────────────────────

    public class PlanDialog : Window
    {
        public Dictionary<string, string> Result;
        readonly List<KeyValuePair<string, TextBox>> boxes = new List<KeyValuePair<string, TextBox>>();

        public PlanDialog(TodoItem goal, DateTime due, List<PlanItem> existing)
        {
            Title = "安排每日進度";
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
            FontSize = 13;

            DateTime today = DateTime.Today;
            int span = Math.Min((due - today).Days, 120);
            var sp = new StackPanel { Margin = new Thickness(18, 14, 18, 14), Width = 470 };
            sp.Children.Add(new TextBlock { Text = "為「" + goal.Text + "」安排每日進度", FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(new TextBlock
            {
                Text = string.Format("截止：{0:M/d} 週{1}（還有 {2} 天）", due, "日一二三四五六"[(int)due.DayOfWeek], (due - today).Days),
                Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 2)
            });
            sp.Children.Add(new TextBlock
            {
                Text = "每天寫下要完成的進度，例如「複習第 1 章」。空白的日子不會建立計畫。按 Enter 跳到下一天。",
                Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            });

            var rows = new StackPanel();
            for (int i = 0; i < span; i++)
            {
                DateTime d = today.AddDays(i);
                string key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var g = new Grid { Margin = new Thickness(0, 0, 0, 5) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                string label = (i == 0 ? "今天 " : i == 1 ? "明天 " : "") + d.ToString("M/d") + " 週" + "日一二三四五六"[(int)d.DayOfWeek];
                bool weekend = d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday;
                g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = weekend ? Brushes.IndianRed : Brushes.Black });
                var old = existing.FirstOrDefault(p => p.Date == key);
                var tb = new TextBox { Text = old != null ? old.Text : "", Padding = new Thickness(4, 3, 4, 3) };
                if (old != null && old.Done) { tb.ToolTip = "這天的進度已完成"; tb.Foreground = Brushes.Gray; }
                tb.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter) { e.Handled = true; tb.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); }
                };
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);
                rows.Children.Add(g);
                boxes.Add(new KeyValuePair<string, TextBox>(key, tb));
            }
            sp.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) });

            var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            var save = new Button { Content = "儲存", Padding = new Thickness(20, 4, 20, 4), Margin = new Thickness(8, 0, 0, 0) };
            save.Click += delegate
            {
                Result = new Dictionary<string, string>();
                foreach (var kv in boxes) Result[kv.Key] = kv.Value.Text.Trim();
                DialogResult = true;
            };
            var cancel = new Button { Content = "取消", Padding = new Thickness(16, 4, 16, 4), IsCancel = true };
            DockPanel.SetDock(save, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            bottom.Children.Add(save);
            bottom.Children.Add(cancel);
            sp.Children.Add(bottom);
            Content = sp;

            Loaded += delegate
            {
                Activate();
                var first = boxes.FirstOrDefault(kv => kv.Value.Text.Length == 0);
                Keyboard.Focus(first.Value ?? (boxes.Count > 0 ? boxes[0].Value : null));
            };
        }
    }

    // ───────────────────────── 從備份還原 ─────────────────────────

    public class RestoreWindow : Window
    {
        public RestoreWindow(MemoWindow m)
        {
            Title = "從備份還原";
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
            FontSize = 13;

            var sp = new StackPanel { Margin = new Thickness(20, 14, 20, 16), Width = 420 };
            sp.Children.Add(new TextBlock { Text = "從備份還原", FontSize = 16, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock
            {
                Text = "掛件每天會自動備份一次，保留最近 7 天。還原時，目前的內容會先另外存一份，不會直接消失。",
                Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12)
            });

            var files = new List<string>();
            if (Directory.Exists(m.BackupDir))
            {
                files.AddRange(Directory.GetFiles(m.BackupDir, "data-????-??-??.json").OrderByDescending(x => x, StringComparer.Ordinal));
                files.AddRange(Directory.GetFiles(m.BackupDir, "before-restore-*.json").OrderByDescending(x => x, StringComparer.Ordinal));
            }
            if (files.Count == 0)
                sp.Children.Add(new TextBlock { Text = "目前還沒有備份。明天開始就會有第一份。", Margin = new Thickness(0, 0, 0, 8) });

            foreach (var f in files)
            {
                string name = Path.GetFileNameWithoutExtension(f);
                string label;
                DateTime d;
                if (name.StartsWith("data-") && DateTime.TryParseExact(name.Substring(5), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    label = d.ToString("M/d") + " 週" + "日一二三四五六"[(int)d.DayOfWeek] + (d == DateTime.Today ? "（今天開始時）" : "");
                else if (name.StartsWith("before-restore-") && DateTime.TryParseExact(name.Substring(15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    label = "還原前的內容 " + d.ToString("M/d HH:mm");
                else label = name;

                var data = Storage.Load<TodoData>(f);
                string detail = data == null ? "檔案無法讀取"
                    : (data.Items == null ? 0 : data.Items.Count(i => !i.Done)) + " 項待辦・" + (data.Plans == null ? 0 : data.Plans.Count) + " 項進度";

                var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var info = new StackPanel();
                info.Children.Add(new TextBlock { Text = label });
                info.Children.Add(new TextBlock { Text = detail, Foreground = Brushes.Gray, FontSize = 12 });
                row.Children.Add(info);
                var btn = new Button { Content = "還原", Padding = new Thickness(14, 3, 14, 3), VerticalAlignment = VerticalAlignment.Center, IsEnabled = data != null };
                string path = f, lbl = label;
                btn.Click += delegate
                {
                    if (MessageBox.Show(this, "要把掛件內容換成「" + lbl + "」的備份嗎？\n目前的內容會先另外存一份。", "從備份還原",
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    if (m.RestoreBackup(path)) Close();
                    else MessageBox.Show(this, "這份備份無法讀取。", "從備份還原");
                };
                Grid.SetColumn(btn, 1);
                row.Children.Add(btn);
                sp.Children.Add(new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 2, 0, 6), Child = row });
            }

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            var folder = new Button { Content = "開啟備份資料夾", Padding = new Thickness(12, 3, 12, 3) };
            folder.Click += delegate
            {
                try { Directory.CreateDirectory(m.BackupDir); Process.Start("explorer.exe", "\"" + m.BackupDir + "\""); } catch { }
            };
            DockPanel.SetDock(folder, Dock.Left);
            var close = new Button { Content = "關閉", Padding = new Thickness(18, 3, 18, 3), IsCancel = true };
            close.Click += delegate { Close(); };
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(folder);
            bottom.Children.Add(close);
            sp.Children.Add(bottom);

            Content = new ScrollViewer { Content = sp, MaxHeight = 600, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Loaded += delegate { Activate(); };
        }
    }

    // ───────────────────────── 設定視窗 ─────────────────────────

    public class SettingsWindow : Window
    {
        readonly MemoWindow m;
        readonly TextBox wBox, hBox;
        readonly Slider opSlider, fsSlider;
        readonly TextBlock opLabel, fsLabel, sizeErr;
        bool syncing;

        public SettingsWindow(MemoWindow main)
        {
            m = main;
            Title = "桌面常駐備忘錄 — 設定";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
            FontSize = 13;

            var sp = new StackPanel { Margin = new Thickness(20, 14, 20, 16), Width = 320 };

            // 大小
            sp.Children.Add(Section("掛件大小"));
            var sizeRow = new StackPanel { Orientation = Orientation.Horizontal };
            sizeRow.Children.Add(new TextBlock { Text = "寬", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            wBox = new TextBox { Width = 64, Padding = new Thickness(3) };
            sizeRow.Children.Add(wBox);
            sizeRow.Children.Add(new TextBlock { Text = "高", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 6, 0) });
            hBox = new TextBox { Width = 64, Padding = new Thickness(3) };
            sizeRow.Children.Add(hBox);
            var apply = new Button { Content = "套用", Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(12, 0, 0, 0) };
            apply.Click += delegate { ApplySize(); };
            sizeRow.Children.Add(apply);
            sp.Children.Add(sizeRow);
            KeyEventHandler enter = (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplySize(); } };
            wBox.KeyDown += enter;
            hBox.KeyDown += enter;
            sizeErr = new TextBlock { Foreground = Brushes.Firebrick, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(sizeErr);
            sp.Children.Add(Hint("也可以直接拖曳掛件的邊緣或角落來調整大小。"));

            // 外觀
            sp.Children.Add(Section("外觀"));
            opLabel = new TextBlock();
            sp.Children.Add(opLabel);
            opSlider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 2, 0, 8) };
            opSlider.ValueChanged += delegate
            {
                if (syncing) return;
                m.St.BgOpacity = (int)opSlider.Value;
                UpdateLabels();
                m.ApplyStyle();
                m.SaveSettings();
            };
            sp.Children.Add(opSlider);

            fsLabel = new TextBlock();
            sp.Children.Add(fsLabel);
            fsSlider = new Slider { Minimum = 10, Maximum = 28, SmallChange = 1, LargeChange = 2, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 2, 0, 4) };
            fsSlider.ValueChanged += delegate
            {
                if (syncing) return;
                m.St.FontSize = fsSlider.Value;
                UpdateLabels();
                m.ApplyStyle();
                m.Render();
                m.SaveSettings();
            };
            sp.Children.Add(fsSlider);
            sp.Children.Add(Hint("在掛件上按住 Ctrl 滾動滑鼠滾輪也能調整字體大小。"));

            var shadow = new CheckBox { Content = "文字陰影（在亮色桌布上比較清楚）", IsChecked = m.St.TextShadow, Margin = new Thickness(0, 8, 0, 0) };
            shadow.Click += delegate
            {
                m.St.TextShadow = shadow.IsChecked == true;
                m.ApplyStyle();
                m.SaveSettings();
            };
            sp.Children.Add(shadow);

            var calChk = new CheckBox { Content = "在右側顯示月曆", IsChecked = m.St.ShowCalendar, Margin = new Thickness(0, 8, 0, 0) };
            calChk.Click += delegate
            {
                m.St.ShowCalendar = calChk.IsChecked == true;
                m.ApplyStyle();
                m.Render();
                m.SaveSettings();
                SyncFromMain();
            };
            sp.Children.Add(calChk);

            var planChk = new CheckBox { Content = "在待辦下方顯示進度規劃", IsChecked = m.St.ShowPlans, Margin = new Thickness(0, 8, 0, 0) };
            planChk.Click += delegate
            {
                m.St.ShowPlans = planChk.IsChecked == true;
                m.ApplyStyle();
                m.Render();
                m.SaveSettings();
                SyncFromMain();
            };
            sp.Children.Add(planChk);

            // 提醒
            sp.Children.Add(Section("提醒"));
            var remind = new CheckBox { Content = "開機時用 Windows 通知提醒今天的待辦", IsChecked = m.St.StartupReminder };
            remind.Click += delegate
            {
                m.St.StartupReminder = remind.IsChecked == true;
                m.SaveSettings();
            };
            sp.Children.Add(remind);
            sp.Children.Add(Hint("列出已逾期、今天和明天截止的待辦，以及今天的進度。"));

            var eveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var evening = new CheckBox { Content = "截止前一天晚上提醒，時間：", IsChecked = m.St.EveningReminder, VerticalAlignment = VerticalAlignment.Center };
            var hourBox = new ComboBox { Width = 80, Margin = new Thickness(4, 0, 0, 0) };
            for (int hr = 18; hr <= 23; hr++) hourBox.Items.Add(hr + ":00");
            hourBox.SelectedIndex = m.St.EveningHour - 18;
            hourBox.IsEnabled = m.St.EveningReminder;
            evening.Click += delegate
            {
                m.St.EveningReminder = evening.IsChecked == true;
                hourBox.IsEnabled = m.St.EveningReminder;
                m.SaveSettings();
            };
            hourBox.SelectionChanged += delegate
            {
                if (hourBox.SelectedIndex < 0) return;
                int newHour = 18 + hourBox.SelectedIndex;
                // 改成比現在更晚的時間時，讓今晚可以在新時間再提醒一次
                if (newHour > DateTime.Now.Hour && newHour != m.St.EveningHour) m.St.LastEvening = null;
                m.St.EveningHour = newHour;
                m.SaveSettings();
            };
            eveRow.Children.Add(evening);
            eveRow.Children.Add(hourBox);
            sp.Children.Add(eveRow);
            sp.Children.Add(Hint("只有明天有截止的待辦時才會跳出。"));

            var testRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var testBtn = new Button { Content = "測試開機提醒", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
            testBtn.Click += delegate { m.ShowReminder(true); };
            var testEve = new Button { Content = "測試晚上提醒", Padding = new Thickness(12, 3, 12, 3) };
            testEve.Click += delegate { m.ShowEveningReminder(true); };
            testRow.Children.Add(testBtn);
            testRow.Children.Add(testEve);
            sp.Children.Add(testRow);
            sp.Children.Add(Hint("沒有需要提醒的事就不會跳出通知。點通知可以把掛件叫到最前面。"));

            // 啟動
            sp.Children.Add(Section("啟動與捷徑"));
            var auto = new CheckBox { Content = "開機時自動啟動", IsChecked = File.Exists(Shortcuts.StartupLnk) };
            auto.Click += delegate
            {
                if (auto.IsChecked == true) { if (!Shortcuts.Create(Shortcuts.StartupLnk)) auto.IsChecked = false; }
                else Shortcuts.Delete(Shortcuts.StartupLnk);
            };
            sp.Children.Add(auto);
            var deskBtn = new Button { Content = File.Exists(Shortcuts.DesktopLnk) ? "重新建立桌面捷徑" : "建立桌面捷徑", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            deskBtn.Click += delegate
            {
                if (Shortcuts.Create(Shortcuts.DesktopLnk)) deskBtn.Content = "桌面捷徑已建立";
            };
            sp.Children.Add(deskBtn);

            // 資料
            sp.Children.Add(Section("資料"));
            var dataRow = new StackPanel { Orientation = Orientation.Horizontal };
            var clearBtn = new Button { Content = "清除已完成項目", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
            clearBtn.Click += delegate { m.ClearDone(); };
            var folderBtn = new Button { Content = "開啟資料夾", Padding = new Thickness(12, 3, 12, 3) };
            folderBtn.Click += delegate { m.OpenFolder(); };
            dataRow.Children.Add(clearBtn);
            dataRow.Children.Add(folderBtn);
            sp.Children.Add(dataRow);
            var restoreBtn = new Button { Content = "從備份還原…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            restoreBtn.Click += delegate { new RestoreWindow(m).ShowDialog(); };
            sp.Children.Add(restoreBtn);
            sp.Children.Add(Hint("每天會自動備份到程式資料夾的 backups，保留最近 7 天。刪除項目後 8 秒內可以按「復原」或 Ctrl+Z 救回來。"));

            // 底部
            var bottom = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
            var exitBtn = new Button { Content = "結束掛件", Padding = new Thickness(12, 3, 12, 3) };
            exitBtn.Click += delegate { m.ExitApp(); };
            DockPanel.SetDock(exitBtn, Dock.Left);
            var closeBtn = new Button { Content = "關閉", Padding = new Thickness(18, 3, 18, 3), IsCancel = true };
            closeBtn.Click += delegate { Close(); };
            DockPanel.SetDock(closeBtn, Dock.Right);
            bottom.Children.Add(exitBtn);
            bottom.Children.Add(closeBtn);
            sp.Children.Add(bottom);

            Content = sp;
            SyncFromMain();
        }

        public void SyncFromMain()
        {
            syncing = true;
            wBox.Text = Math.Round(m.Width).ToString(CultureInfo.InvariantCulture);
            hBox.Text = Math.Round(m.Height).ToString(CultureInfo.InvariantCulture);
            opSlider.Value = m.St.BgOpacity;
            fsSlider.Value = m.St.FontSize;
            UpdateLabels();
            syncing = false;
        }

        void UpdateLabels()
        {
            opLabel.Text = "背景深度：" + (int)opSlider.Value + "%（0 = 幾乎全透明）";
            fsLabel.Text = "字體大小：" + (int)fsSlider.Value;
        }

        void ApplySize()
        {
            int w, h;
            if (!int.TryParse(wBox.Text.Trim(), out w) || !int.TryParse(hBox.Text.Trim(), out h))
            {
                ShowErr("請輸入整數。");
                return;
            }
            int minW = (int)Math.Ceiling(m.MinWidth);
            int minH = (int)Math.Ceiling(m.MinHeight);
            if (w < minW || h < minH || w > SystemParameters.VirtualScreenWidth || h > SystemParameters.VirtualScreenHeight)
            {
                ShowErr("寬度需介於 " + minW + " 到 " + (int)SystemParameters.VirtualScreenWidth + "，高度需介於 " + minH + " 到 " + (int)SystemParameters.VirtualScreenHeight + "。");
                return;
            }
            sizeErr.Visibility = Visibility.Collapsed;
            m.Width = w;
            m.Height = h;
            m.SaveSettings();
        }

        void ShowErr(string s)
        {
            sizeErr.Text = s;
            sizeErr.Visibility = Visibility.Visible;
        }

        static TextBlock Section(string t)
        {
            return new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 14, 0, 6) };
        }

        static TextBlock Hint(string t)
        {
            return new TextBlock { Text = t, Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        }
    }
}
