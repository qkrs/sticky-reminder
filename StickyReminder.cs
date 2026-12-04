// Sticky Reminder - desktop sticky notes with reminders.
// Plain WPF, written for the C# 5 compiler that ships with Windows (see build.ps1).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("Sticky Reminder")]
[assembly: AssemblyProduct("Sticky Reminder")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace StickyReminder
{
    public class Note
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public int Color { get; set; }
        public bool OnTop { get; set; }
        public string RemindAt { get; set; }   // local time, empty = no reminder
        public string Repeat { get; set; }     // "", "daily", "weekly"

        public Note()
        {
            Id = Guid.NewGuid().ToString("N");
            Text = "";
            W = 260; H = 240;
            OnTop = true;
            RemindAt = "";
            Repeat = "";
        }

        const string Format = "yyyy-MM-dd'T'HH:mm:ss";

        public DateTime? GetReminder()
        {
            DateTime t;
            if (DateTime.TryParseExact(RemindAt, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return null;
        }

        public void SetReminder(DateTime? t)
        {
            RemindAt = t.HasValue ? t.Value.ToString(Format, CultureInfo.InvariantCulture) : "";
            if (!t.HasValue) Repeat = "";
        }

        public bool IsDue(DateTime now)
        {
            DateTime? t = GetReminder();
            return t.HasValue && t.Value <= now;
        }

        // Called when the user presses Done: repeating reminders jump to the next future time.
        public void Complete(DateTime now)
        {
            DateTime? t = GetReminder();
            int step = Repeat == "daily" ? 1 : Repeat == "weekly" ? 7 : 0;
            if (!t.HasValue || step == 0) { SetReminder(null); return; }
            DateTime next = t.Value;
            while (next <= now) next = next.AddDays(step);
            SetReminder(next);
        }
    }

    public class Store
    {
        readonly string file;
        public Store(string dir)
        {
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, "notes.json");
        }

        public bool Exists { get { return File.Exists(file); } }

        public List<Note> Load()
        {
            if (!File.Exists(file)) return new List<Note>();
            try
            {
                var list = new JavaScriptSerializer().Deserialize<List<Note>>(File.ReadAllText(file, Encoding.UTF8));
                return list ?? new List<Note>();
            }
            catch (Exception)
            {
                // Keep the unreadable file so nothing is lost.
                File.Copy(file, file + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
                return new List<Note>();
            }
        }

        public void Save(IEnumerable<Note> notes)
        {
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(notes.ToList()), Encoding.UTF8);
            if (File.Exists(file)) File.Replace(tmp, file, file + ".bak");
            else File.Move(tmp, file);
        }
    }

    static class Native
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        public const int GWLP_HWNDPARENT = -8;
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TOOLWINDOW = 0x80;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
    }

    public class NoteWindow : Window
    {
        static readonly string[] Names = { "Yellow", "Pink", "Green", "Blue", "Purple", "Orange" };
        static readonly string[] Body = { "#FFF7A8", "#FFD1DC", "#CFF5C8", "#CBE6FF", "#E4D4FF", "#FFDDB0" };
        static readonly string[] Head = { "#F6E772", "#F7AFC2", "#ABE3A0", "#A5D0F7", "#CBB2F5", "#F8C27D" };

        public readonly Note Note;
        readonly App app;
        readonly Border card, header, banner;
        readonly TextBox text;
        readonly TextBlock reminderLabel, bannerText;
        readonly Button pinButton;
        IntPtr handle, originalOwner;
        public bool Ringing { get; private set; }
        int ticksSinceSound, soundsPlayed;

        public NoteWindow(App app, Note note)
        {
            this.app = app;
            Note = note;
            Title = "Sticky note";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;          // resized with our own corner grip
            ShowInTaskbar = false;
            ShowActivated = false;
            MinWidth = 220; MinHeight = 160;
            Left = note.X; Top = note.Y; Width = note.W; Height = note.H;
            FontFamily = new FontFamily("Segoe UI");

            var dock = new DockPanel();

            var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(4, 2, 4, 2) };
            var add = IconButton("", "New note", delegate { app.NewNote(this); });
            var color = IconButton("", "Color", null);
            color.Click += delegate { ShowColorMenu(color); };
            var bell = IconButton("", "Set a reminder", null);
            bell.Click += delegate { ShowReminderMenu(bell); };
            pinButton = IconButton("", "", delegate { Note.OnTop = !Note.OnTop; ApplyPlacement(); app.QueueSave(); });
            var close = IconButton("", "Delete note", delegate { ConfirmDelete(); });
            foreach (var b in new[] { add, color, bell }) { DockPanel.SetDock(b, Dock.Left); bar.Children.Add(b); }
            foreach (var b in new[] { close, pinButton }) { DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }

            header = new Border { Child = bar, CornerRadius = new CornerRadius(8, 8, 0, 0), Cursor = Cursors.SizeAll };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);

            reminderLabel = new TextBlock { FontSize = 11, Margin = new Thickness(10, 2, 22, 7), Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(reminderLabel, Dock.Bottom);
            dock.Children.Add(reminderLabel);

            var alarm = new StackPanel();
            bannerText = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
            var actions = new WrapPanel();
            actions.Children.Add(TextButton("Done", delegate { Dismiss(); }));
            actions.Children.Add(TextButton("Snooze 10 min", delegate { Snooze(10); }));
            actions.Children.Add(TextButton("1 hour", delegate { Snooze(60); }));
            alarm.Children.Add(bannerText);
            alarm.Children.Add(actions);
            banner = new Border { Child = alarm, Background = Hex("#D93B30"), Padding = new Thickness(10, 8, 6, 4), Visibility = Visibility.Collapsed };
            DockPanel.SetDock(banner, Dock.Top);
            dock.Children.Add(banner);

            text = new TextBox
            {
                Text = note.Text, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 15,
                Foreground = Hex("#222222"), Padding = new Thickness(6), Margin = new Thickness(3, 3, 3, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            SpellCheck.SetIsEnabled(text, true);
            text.TextChanged += delegate { Note.Text = text.Text; app.QueueSave(); };
            dock.Children.Add(text);

            // Corner grip, drawn inside the note.
            var grip = new Thumb
            {
                Width = 16, Height = 16, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize",
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Template = (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'>" +
                    "<Grid Background='Transparent'><Path Data='M4,13 L13,4 M8,13 L13,8 M12,13 L13,12' Stroke='#77000000' StrokeThickness='1'/></Grid></ControlTemplate>")
            };
            grip.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                Width = Math.Max(MinWidth, ActualWidth + e.HorizontalChange);
                Height = Math.Max(MinHeight, ActualHeight + e.VerticalChange);
            };
            var layers = new Grid();
            layers.Children.Add(dock);
            layers.Children.Add(grip);

            card = new Border
            {
                Child = layers, CornerRadius = new CornerRadius(8), Margin = new Thickness(8),
                BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35 }
            };
            Content = card;

            ApplyColor();
            RefreshReminderLabel();

            SourceInitialized += delegate
            {
                handle = new WindowInteropHelper(this).Handle;
                originalOwner = Native.GetWindowLongPtr(handle, Native.GWLP_HWNDPARENT);
                long ex = Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE).ToInt64();
                Native.SetWindowLongPtr(handle, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));
                ApplyPlacement();
            };
            LocationChanged += delegate { Remember(); };
            SizeChanged += delegate { Remember(); };
            StateChanged += delegate { if (WindowState != WindowState.Normal) WindowState = WindowState.Normal; };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // Alt+F4 must not make a note vanish; only Delete or Exit closes it.
                if (!app.Closing_(this)) e.Cancel = true;
            };
        }

        public void FocusText()
        {
            Activate();
            text.Focus();
        }

        void Remember()
        {
            if (WindowState != WindowState.Normal || !IsLoaded) return;
            Note.X = Left; Note.Y = Top; Note.W = ActualWidth; Note.H = ActualHeight;
            app.QueueSave();
        }

        // On top: floats above every window. Otherwise: lives on the desktop, behind your apps,
        // and stays there when you press Win+D.
        public void ApplyPlacement()
        {
            bool top = Note.OnTop || Ringing;
            pinButton.Content = Note.OnTop ? "" : "";
            pinButton.ToolTip = Note.OnTop ? "Always on top (click to keep on desktop only)" : "On desktop (click to keep always on top)";
            if (handle == IntPtr.Zero) return;
            IntPtr desktop = Native.FindWindow("Progman", null);
            Native.SetWindowLongPtr(handle, Native.GWLP_HWNDPARENT, top || desktop == IntPtr.Zero ? originalOwner : desktop);
            Topmost = top;
            Native.SetWindowPos(handle, new IntPtr(top ? -1 : -2), 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void BringForward()
        {
            Show();
            if (handle == IntPtr.Zero) return;
            uint flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE;
            Native.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, flags);
            if (!Note.OnTop && !Ringing) Native.SetWindowPos(handle, new IntPtr(-2), 0, 0, 0, 0, flags);
        }

        public void Tick(DateTime now)
        {
            if (!Ringing)
            {
                if (Note.IsDue(now)) Ring();
                else RefreshReminderLabel();
                return;
            }
            // Chime again every 20 seconds, five times at most.
            if (++ticksSinceSound >= 20 && soundsPlayed < 5) Chime();
        }

        void Chime()
        {
            ticksSinceSound = 0;
            soundsPlayed++;
            if (!app.Muted) System.Media.SystemSounds.Exclamation.Play();
        }

        void Ring()
        {
            Ringing = true;
            soundsPlayed = 0;
            DateTime due = Note.GetReminder().Value;
            bannerText.Text = "⏰ Reminder - " + Describe(due);
            banner.Visibility = Visibility.Visible;
            var brush = new SolidColorBrush(Colors.Transparent);
            card.BorderBrush = brush;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromRgb(217, 59, 48), TimeSpan.FromSeconds(0.5))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
            });
            ApplyPlacement();
            BringForward();
            RefreshReminderLabel();
            Chime();
            app.Notify(Note);
        }

        void StopRinging()
        {
            Ringing = false;
            banner.Visibility = Visibility.Collapsed;
            card.BorderBrush = Brushes.Transparent;
            ApplyPlacement();
            RefreshReminderLabel();
            app.QueueSave();
        }

        void Dismiss() { Note.Complete(DateTime.Now); StopRinging(); }

        void Snooze(int minutes) { Note.SetReminder(DateTime.Now.AddMinutes(minutes)); StopRinging(); }

        void SetReminder(DateTime? when, string repeat)
        {
            Note.SetReminder(when);
            if (when.HasValue) Note.Repeat = repeat;
            StopRinging();
        }

        static string Describe(DateTime t)
        {
            string day = t.Date == DateTime.Today ? "Today"
                : t.Date == DateTime.Today.AddDays(1) ? "Tomorrow"
                : t.ToString("ddd, MMM d");
            return day + " at " + t.ToString("t");
        }

        void RefreshReminderLabel()
        {
            DateTime? t = Note.GetReminder();
            string s = !t.HasValue ? "No reminder" : "⏰ " + Describe(t.Value);
            if (t.HasValue && Note.Repeat != "") s += "  ·  " + Note.Repeat;
            if (reminderLabel.Text != s) reminderLabel.Text = s;
        }

        void ShowReminderMenu(UIElement anchor)
        {
            var menu = new ContextMenu();
            Action<string, int> inMinutes = delegate(string label, int m)
            {
                menu.Items.Add(Item(label, delegate { SetReminder(DateTime.Now.AddMinutes(m), ""); }));
            };
            inMinutes("In 5 minutes", 5);
            inMinutes("In 30 minutes", 30);
            inMinutes("In 1 hour", 60);
            inMinutes("In 3 hours", 180);
            menu.Items.Add(Item("Tomorrow at 9:00", delegate { SetReminder(DateTime.Today.AddDays(1).AddHours(9), ""); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Pick date and time...", delegate
            {
                var dialog = new ReminderDialog(Note.GetReminder(), Note.Repeat) { Owner = this };
                if (dialog.ShowDialog() == true) SetReminder(dialog.When, dialog.Repeat);
            }));
            if (Note.GetReminder().HasValue) menu.Items.Add(Item("Remove reminder", delegate { SetReminder(null, ""); }));
            Open(menu, anchor);
        }

        void ShowColorMenu(UIElement anchor)
        {
            var menu = new ContextMenu();
            for (int i = 0; i < Names.Length; i++)
            {
                int index = i;
                var item = Item(Names[i], delegate { Note.Color = index; ApplyColor(); app.QueueSave(); });
                item.Icon = new Border { Width = 14, Height = 14, Background = Hex(Body[i]), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
                menu.Items.Add(item);
            }
            Open(menu, anchor);
        }

        static void Open(ContextMenu menu, UIElement anchor)
        {
            menu.PlacementTarget = anchor;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        static MenuItem Item(string header, RoutedEventHandler click)
        {
            var item = new MenuItem { Header = header };
            item.Click += click;
            return item;
        }

        void ApplyColor()
        {
            int i = Math.Abs(Note.Color) % Body.Length;
            card.Background = Hex(Body[i]);
            header.Background = Hex(Head[i]);
        }

        void ConfirmDelete()
        {
            if (Note.Text.Trim().Length > 0 || Note.GetReminder().HasValue)
            {
                var answer = MessageBox.Show(this, "Delete this note? This can't be undone.", "Delete note",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
            app.Delete(this);
        }

        public static SolidColorBrush Hex(string value)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }

        static Button IconButton(string glyph, string tip, RoutedEventHandler click)
        {
            var template = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Border x:Name='b' Background='Transparent' CornerRadius='4'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#28000000'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate>");
            var button = new Button
            {
                Content = glyph, ToolTip = tip, Template = template, Width = 28, Height = 26,
                FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13,
                Foreground = Hex("#333333"), Cursor = Cursors.Hand, Focusable = false
            };
            if (click != null) button.Click += click;
            return button;
        }

        static Button TextButton(string label, RoutedEventHandler click)
        {
            var button = new Button { Content = label, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 4), Cursor = Cursors.Hand };
            button.Click += click;
            return button;
        }
    }

    public class ReminderDialog : Window
    {
        public DateTime When { get; private set; }
        public string Repeat { get; private set; }

        public ReminderDialog(DateTime? current, string repeat)
        {
            Title = "Set reminder";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;

            DateTime start = current.HasValue ? current.Value : DateTime.Now.AddHours(1);
            var date = new DatePicker { SelectedDate = start.Date };
            var time = new TextBox { Text = start.ToString("t"), Padding = new Thickness(3) };
            var every = new ComboBox();
            every.Items.Add("Once");
            every.Items.Add("Every day");
            every.Items.Add("Every week");
            every.SelectedIndex = repeat == "daily" ? 1 : repeat == "weekly" ? 2 : 0;

            var panel = new StackPanel { Margin = new Thickness(16), Width = 220 };
            Action<string, UIElement> field = delegate(string label, UIElement control)
            {
                panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 3) });
                panel.Children.Add(control);
                panel.Children.Add(new Border { Height = 10 });
            };
            field("Date", date);
            field("Time (for example " + new DateTime(2000, 1, 1, 15, 30, 0).ToString("t") + ")", time);
            field("Repeat", every);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = new Button { Content = "Set", Width = 70, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 70, IsCancel = true };
            ok.Click += delegate
            {
                DateTime t;
                if (!date.SelectedDate.HasValue || !DateTime.TryParse(time.Text, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out t))
                {
                    MessageBox.Show(this, "Enter a valid date and time.", Title);
                    return;
                }
                DateTime when = date.SelectedDate.Value.Date + t.TimeOfDay;
                if (when <= DateTime.Now)
                {
                    MessageBox.Show(this, "That time has already passed.", Title);
                    return;
                }
                When = when;
                Repeat = every.SelectedIndex == 1 ? "daily" : every.SelectedIndex == 2 ? "weekly" : "";
                DialogResult = true;
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            Content = panel;
        }
    }

    public class App : Application
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "StickyReminder";

        readonly Store store;
        readonly List<NoteWindow> windows = new List<NoteWindow>();
        readonly EventWaitHandle showSignal;
        Forms.NotifyIcon tray;
        DispatcherTimer clock, saveTimer;
        bool exiting;
        NoteWindow removing;
        public bool Muted { get; private set; }

        readonly EventWaitHandle quitSignal;

        App(Store store, EventWaitHandle showSignal, EventWaitHandle quitSignal)
        {
            this.quitSignal = quitSignal;
            this.store = store;
            this.showSignal = showSignal;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool firstRun = !store.Exists;

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            saveTimer.Tick += delegate { Save(); };

            CreateTray();

            foreach (var note in store.Load()) Open(note);
            if (firstRun)
            {
                var welcome = new Note
                {
                    Text = "Welcome! Type your reminder here.\n\n+  new note\nBell  set a reminder\nPin  on top / on desktop\nDrag the top bar to move me.",
                    X = SystemParameters.WorkArea.Right - 300, Y = SystemParameters.WorkArea.Top + 30, H = 260
                };
                Open(welcome);
                QueueSave();
                if (!StartsWithWindows && e.Args.Length == 0)
                {
                    var answer = MessageBox.Show("Start Sticky Reminder automatically when you sign in to Windows?",
                        "Sticky Reminder", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.Yes) StartsWithWindows = true;
                }
            }

            clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += delegate
            {
                DateTime now = DateTime.Now;
                foreach (var w in windows.ToList()) w.Tick(now);
            };
            clock.Start();

            // A second launch just brings the notes forward.
            ThreadPool.RegisterWaitForSingleObject(showSignal,
                delegate { Dispatcher.BeginInvoke(new Action(ShowAll)); }, null, -1, false);
            // The installer uses this to close the app cleanly before updating or removing it.
            ThreadPool.RegisterWaitForSingleObject(quitSignal,
                delegate { Dispatcher.BeginInvoke(new Action(Exit_)); }, null, -1, true);
        }

        void CreateTray()
        {
            tray = new Forms.NotifyIcon { Icon = Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Text = "Sticky Reminder", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("New note", null, delegate { NewNote(null); });
            menu.Items.Add("Show all notes", null, delegate { ShowAll(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            var auto = new Forms.ToolStripMenuItem("Start with Windows") { Checked = StartsWithWindows };
            auto.Click += delegate { StartsWithWindows = !StartsWithWindows; auto.Checked = StartsWithWindows; };
            menu.Items.Add(auto);
            var mute = new Forms.ToolStripMenuItem("Mute sounds") { CheckOnClick = true };
            mute.CheckedChanged += delegate { Muted = mute.Checked; };
            menu.Items.Add(mute);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Exit_(); });
            menu.Opening += delegate { auto.Checked = StartsWithWindows; };
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowAll(); };
            tray.BalloonTipClicked += delegate { ShowAll(); };
        }

        bool StartsWithWindows
        {
            get
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(RunName) != null;
            }
            set
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(RunName, "\"" + Assembly.GetExecutingAssembly().Location + "\"");
                    else key.DeleteValue(RunName, false);
                }
            }
        }

        NoteWindow Open(Note note)
        {
            // Pull notes back if a monitor was unplugged.
            double left = SystemParameters.VirtualScreenLeft, top = SystemParameters.VirtualScreenTop;
            double right = left + SystemParameters.VirtualScreenWidth, bottom = top + SystemParameters.VirtualScreenHeight;
            note.X = Math.Max(left, Math.Min(note.X, right - 100));
            note.Y = Math.Max(top, Math.Min(note.Y, bottom - 80));
            var w = new NoteWindow(this, note);
            windows.Add(w);
            w.Show();
            return w;
        }

        public void NewNote(NoteWindow from)
        {
            var area = SystemParameters.WorkArea;
            var note = new Note();
            if (from != null)
            {
                note.X = from.Left + 30; note.Y = from.Top + 30;
                note.Color = (from.Note.Color + 1) % 6;
                note.OnTop = from.Note.OnTop;
            }
            else
            {
                int offset = (windows.Count % 8) * 30;
                note.X = area.Left + area.Width / 2 - 130 + offset;
                note.Y = area.Top + area.Height / 2 - 120 + offset;
            }
            var w = Open(note);
            w.BringForward();
            w.FocusText();
            QueueSave();
        }

        void ShowAll()
        {
            if (windows.Count == 0) { NewNote(null); return; }
            foreach (var w in windows) w.BringForward();
        }

        public void Delete(NoteWindow w)
        {
            windows.Remove(w);
            removing = w;
            w.Close();
            removing = null;
            Save();
            if (windows.Count == 0)
                tray.ShowBalloonTip(3000, "Sticky Reminder", "Still running here. Double-click the icon for a new note.", Forms.ToolTipIcon.Info);
        }

        public bool Closing_(NoteWindow w) { return exiting || removing == w; }

        public void Notify(Note note)
        {
            string body = note.Text.Trim();
            if (body.Length == 0) body = "You have a reminder.";
            if (body.Length > 200) body = body.Substring(0, 200) + "...";
            tray.ShowBalloonTip(10000, "Reminder", body, Forms.ToolTipIcon.Info);
        }

        public void QueueSave()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        void Save()
        {
            saveTimer.Stop();
            try { store.Save(windows.Select(w => w.Note)); }
            catch (IOException) { saveTimer.Start(); }                 // file briefly locked: retry
            catch (UnauthorizedAccessException) { saveTimer.Start(); }
        }

        void Exit_()
        {
            Save();
            exiting = true;
            tray.Visible = false;
            tray.Dispose();
            Shutdown();
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            Save();
            exiting = true;
            base.OnSessionEnding(e);
        }

        // Usage: StickyReminder.exe [--data <folder>]
        [STAThread]
        public static void Main(string[] args)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StickyReminder");
            string suffix = "";
            if (args.Length == 2 && args[0] == "--data")
            {
                dir = Path.GetFullPath(args[1]);
                suffix = "-" + dir.ToLowerInvariant().GetHashCode().ToString("x");
            }
            bool isNew;
            using (var mutex = new Mutex(true, "Local\\StickyReminder" + suffix, out isNew))
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\StickyReminderShow" + suffix))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\StickyReminderQuit" + suffix))
            {
                if (!isNew) { signal.Set(); return; }
                Forms.Application.EnableVisualStyles();
                new App(new Store(dir), signal, quit).Run();
            }
        }
    }
}
