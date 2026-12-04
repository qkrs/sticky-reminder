// Sticky Reminder installer and uninstaller. Per user, no administrator rights needed.
//   StickyReminderSetup.exe [/silent] [/testroot <folder>]
//   uninstall.exe /uninstall [/silent] [/testroot <folder>]
// /testroot redirects every file and registry change into a sandbox (used by test\installer.ps1).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Sticky Reminder Setup")]
[assembly: AssemblyProduct("Sticky Reminder")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace StickyReminderSetup
{
    class Paths
    {
        public readonly bool Test;
        public readonly string InstallDir, StartMenuLink, DesktopLink, NotesDir, RunKey, UninstallKey;

        public Paths(string testRoot)
        {
            Test = testRoot != null;
            if (Test)
            {
                testRoot = Path.GetFullPath(testRoot);
                InstallDir = Path.Combine(testRoot, "app");
                StartMenuLink = Path.Combine(testRoot, "startmenu.lnk");
                DesktopLink = Path.Combine(testRoot, "desktop.lnk");
                NotesDir = Path.Combine(testRoot, "notes");
                RunKey = @"Software\StickyReminderSetupTest\Run";
                UninstallKey = @"Software\StickyReminderSetupTest\Uninstall";
                return;
            }
            Func<Environment.SpecialFolder, string> f = Environment.GetFolderPath;
            InstallDir = Path.Combine(f(Environment.SpecialFolder.LocalApplicationData), @"Programs\StickyReminder");
            StartMenuLink = Path.Combine(f(Environment.SpecialFolder.Programs), "Sticky Reminder.lnk");
            DesktopLink = Path.Combine(f(Environment.SpecialFolder.DesktopDirectory), "Sticky Reminder.lnk");
            NotesDir = Path.Combine(f(Environment.SpecialFolder.ApplicationData), "StickyReminder");
            RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\StickyReminder";
        }

        public string App { get { return Path.Combine(InstallDir, "StickyReminder.exe"); } }
        public string Uninstaller { get { return Path.Combine(InstallDir, "uninstall.exe"); } }
    }

    static class Work
    {
        const string Name = "StickyReminder";

        public static void Install(Paths p, bool desktop, bool autoStart)
        {
            Directory.CreateDirectory(p.InstallDir);
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("app"))
            using (var target = File.Create(p.App))
                source.CopyTo(target);
            File.Copy(Assembly.GetExecutingAssembly().Location, p.Uninstaller, true);

            Shortcut(p.StartMenuLink, p.App);
            if (desktop) Shortcut(p.DesktopLink, p.App);

            using (var run = Registry.CurrentUser.CreateSubKey(p.RunKey))
            {
                if (autoStart) run.SetValue(Name, "\"" + p.App + "\"");
                else run.DeleteValue(Name, false);
            }

            // Listed under Settings > Apps > Installed apps.
            using (var key = Registry.CurrentUser.CreateSubKey(p.UninstallKey))
            {
                string command = "\"" + p.Uninstaller + "\" /uninstall";
                key.SetValue("DisplayName", "Sticky Reminder");
                key.SetValue("DisplayVersion", "1.0.0");
                key.SetValue("DisplayIcon", p.App);
                key.SetValue("InstallLocation", p.InstallDir);
                key.SetValue("UninstallString", command);
                key.SetValue("QuietUninstallString", command + " /silent");
                key.SetValue("EstimatedSize", (int)((new FileInfo(p.App).Length + new FileInfo(p.Uninstaller).Length) / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        public static void Uninstall(Paths p, bool deleteNotes)
        {
            File.Delete(p.App);
            File.Delete(p.StartMenuLink);
            File.Delete(p.DesktopLink);
            using (var run = Registry.CurrentUser.OpenSubKey(p.RunKey, true))
                if (run != null) run.DeleteValue(Name, false);
            Registry.CurrentUser.DeleteSubKeyTree(p.UninstallKey, false);
            if (deleteNotes && Directory.Exists(p.NotesDir))
            {
                foreach (var file in Directory.GetFiles(p.NotesDir, "notes.json*")) File.Delete(file);
                if (Directory.GetFileSystemEntries(p.NotesDir).Length == 0) Directory.Delete(p.NotesDir);
            }
            RemoveSelf(p);
        }

        // A running program can't delete itself, so a hidden command does it a moment after we exit.
        // rmdir without /s only removes the folder if it is empty.
        static void RemoveSelf(Paths p)
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/d /c ping 127.0.0.1 -n 4 >nul & del /f /q \"" + p.Uninstaller + "\" & rmdir \"" + p.InstallDir + "\"")
            {
                CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
            });
        }

        static void Shortcut(string link, string target)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic s = shell.CreateShortcut(link);
            s.TargetPath = target;
            s.WorkingDirectory = Path.GetDirectoryName(target);
            s.Description = "Sticky notes with reminders";
            s.Save();
        }

        static bool AppRunning()
        {
            Mutex m;
            if (!Mutex.TryOpenExisting(@"Local\StickyReminder", out m)) return false;
            m.Dispose();
            return true;
        }

        // Asks a running copy to save and exit. Returns false if it is still running.
        public static bool CloseApp()
        {
            if (!AppRunning()) return true;
            EventWaitHandle quit;
            if (EventWaitHandle.TryOpenExisting(@"Local\StickyReminderQuit", out quit))
                using (quit) quit.Set();
            for (int i = 0; i < 50 && AppRunning(); i++) Thread.Sleep(100);
            Thread.Sleep(300);
            return !AppRunning();
        }
    }

    class SetupForm : Form
    {
        public SetupForm(Paths p)
        {
            Text = "Sticky Reminder Setup";
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(440, 250);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var title = new Label { Text = "Install Sticky Reminder", Font = new Font("Segoe UI", 14f), AutoSize = true, Location = new Point(20, 16) };
            var where = new Label { Text = "Installs for your account only, to:\n" + p.InstallDir, Location = new Point(22, 56), Size = new Size(400, 52) };
            var desktop = new CheckBox { Text = "Create a desktop shortcut", Checked = true, AutoSize = true, Location = new Point(24, 112) };
            var auto = new CheckBox { Text = "Start with Windows", Checked = true, AutoSize = true, Location = new Point(24, 138) };
            var launch = new CheckBox { Text = "Open Sticky Reminder when finished", Checked = true, AutoSize = true, Location = new Point(24, 164) };
            var install = new Button { Text = "Install", Size = new Size(90, 30), Location = new Point(234, 204) };
            var cancel = new Button { Text = "Cancel", Size = new Size(90, 30), Location = new Point(332, 204), DialogResult = DialogResult.Cancel };
            install.Click += delegate
            {
                if (!Program.EnsureClosed(p, false)) return;
                try
                {
                    Work.Install(p, desktop.Checked, auto.Checked);
                    if (launch.Checked) Process.Start(p.App);
                    else MessageBox.Show(this, "Sticky Reminder is installed. You'll find it in the Start menu.", Text);
                    Close();
                }
                catch (Exception e)
                {
                    MessageBox.Show(this, "Installation failed:\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            Controls.AddRange(new Control[] { title, where, desktop, auto, launch, install, cancel });
            AcceptButton = install;
            CancelButton = cancel;
        }
    }

    static class Program
    {
        public static bool EnsureClosed(Paths p, bool silent)
        {
            if (p.Test) return true;
            while (!Work.CloseApp())
            {
                if (silent) return false;
                var answer = MessageBox.Show("Sticky Reminder is still running.\n\nRight-click its yellow icon near the clock, choose Exit, then press Retry.",
                    "Sticky Reminder Setup", MessageBoxButtons.RetryCancel, MessageBoxIcon.Information);
                if (answer != DialogResult.Retry) return false;
            }
            return true;
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false, uninstall = false;
            string testRoot = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "/silent") silent = true;
                else if (a == "/uninstall") uninstall = true;
                else if (a == "/testroot" && i + 1 < args.Length) testRoot = args[++i];
                else return 2;   // never guess at an unknown option
            }
            Application.EnableVisualStyles();
            var p = new Paths(testRoot);
            try
            {
                if (uninstall)
                {
                    bool deleteNotes = false;
                    if (!silent)
                    {
                        if (MessageBox.Show("Uninstall Sticky Reminder?", "Sticky Reminder", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question) != DialogResult.Yes) return 1;
                        deleteNotes = MessageBox.Show("Also delete your notes and reminders?\n\nChoose No to keep them for a future install.",
                            "Sticky Reminder", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    }
                    if (!EnsureClosed(p, silent)) return 1;
                    Work.Uninstall(p, deleteNotes);
                    if (!silent) MessageBox.Show("Sticky Reminder was uninstalled.", "Sticky Reminder");
                    return 0;
                }
                if (silent)
                {
                    if (!EnsureClosed(p, true)) return 1;
                    Work.Install(p, true, true);
                    return 0;
                }
                Application.Run(new SetupForm(p));
                return 0;
            }
            catch (Exception e)
            {
                if (!silent) MessageBox.Show(e.Message, "Sticky Reminder Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
