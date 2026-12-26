using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PlasmaBar.Setup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Version.Build < 19041)
            {
                MessageBox.Show("PlasmaBar needs 64-bit Windows 10 (version 2004) or newer.", "PlasmaBar Setup");
                return 1;
            }

            if (args.Contains("--quiet", StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    Payload.Install(asShell: false, _ => { });
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.Run(new SetupWindow());
            return 0;
        }
    }

    /// <summary>Unpacks the two programs and lets the guard do the installing.</summary>
    internal static class Payload
    {
        public static string InstalledProgram => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\PlasmaBar\PlasmaBar.exe");

        /// <param name="asShell">Also replace the Windows desktop from the next sign-in.</param>
        /// <param name="progress">Gets the percentage unpacked.</param>
        public static void Install(bool asShell, Action<int> progress)
        {
            string folder = Path.Combine(Path.GetTempPath(), "PlasmaBar-Setup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Unpack(folder, progress);
                var start = new ProcessStartInfo(
                    Path.Combine(folder, "PlasmaBar.Guard.exe"),
                    "--install --quiet" + (asShell ? " --register-shell" : string.Empty))
                {
                    UseShellExecute = false,
                    RedirectStandardError = true
                };

                using (Process guard = Process.Start(start))
                {
                    string error = guard.StandardError.ReadToEnd().Trim();
                    guard.WaitForExit();
                    if (guard.ExitCode != 0)
                    {
                        throw new InvalidOperationException(error.Length > 0 ? error : "The installation failed.");
                    }
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // A virus scanner can still be reading the files. Windows cleans this folder up.
                }
            }
        }

        private static void Unpack(string folder, Action<int> progress)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("This setup contains no programs. Build it with publish.ps1.");
                }

                using (var zip = new ZipArchive(stream))
                {
                    long total = zip.Entries.Sum(e => e.Length);
                    long done = 0;
                    var buffer = new byte[1 << 20];
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        using (Stream from = entry.Open())
                        using (FileStream to = File.Create(Path.Combine(folder, entry.Name)))
                        {
                            int count;
                            while ((count = from.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                to.Write(buffer, 0, count);
                                done += count;
                                progress((int)(done * 100 / total));
                            }
                        }
                    }
                }
            }
        }
    }

    internal sealed class SetupWindow : Form
    {
        private readonly Label _text = new Label { AutoSize = false, Dock = DockStyle.Fill };
        private readonly CheckBox _shell = new CheckBox { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Also replace the Windows desktop and taskbar from the next sign-in (experimental)" };
        private readonly ProgressBar _progress = new ProgressBar { Dock = DockStyle.Fill, Visible = false };
        private readonly Button _main = new Button { Text = "&Install", AutoSize = true };
        private readonly Button _close = new Button { Text = "Cancel", AutoSize = true };
        private bool _busy;
        private bool _installed;

        public SetupWindow()
        {
            Text = "PlasmaBar Setup";
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.None;
            float dpi;
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
            {
                // Not DeviceDpi: that is always 96 here.
                dpi = graphics.DpiX;
            }

            int Scaled(int size) => (int)(size * dpi / 96);
            ClientSize = new Size(Scaled(600), Scaled(250));
            _main.MinimumSize = _close.MinimumSize = new Size(Scaled(110), Scaled(32));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            _text.Text =
                "This installs PlasmaBar for your Windows account. No administrator rights are needed.\n\n" +
                "While PlasmaBar runs, it takes the place of the Windows taskbar. " +
                "You can remove it in Settings > Apps.";

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
            buttons.Controls.Add(_close);
            buttons.Controls.Add(_main);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(Scaled(18)), ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Scaled(44)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Scaled(28)));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            // Fixed rows: otherwise the buttons take the row of the hidden progress bar.
            layout.Controls.Add(_text, 0, 0);
            layout.Controls.Add(_shell, 0, 1);
            layout.Controls.Add(_progress, 0, 2);
            layout.Controls.Add(buttons, 0, 3);
            Controls.Add(layout);

            AcceptButton = _main;
            CancelButton = _close;
            _main.Click += OnMainClick;
            _close.Click += (s, e) => Close();
            FormClosing += (s, e) => e.Cancel = _busy;
        }

        private async void OnMainClick(object sender, EventArgs e)
        {
            if (_installed)
            {
                Process.Start(Payload.InstalledProgram);
                Close();
                return;
            }

            bool asShell = _shell.Checked;
            SetBusy(true);
            _text.Text = "Installing…";
            var progress = new Progress<int>(p => _progress.Value = Math.Min(p, 100));
            try
            {
                await Task.Run(() => Payload.Install(asShell, ((IProgress<int>)progress).Report));
                _installed = true;
                _shell.Visible = false;
                _main.Text = "&Start PlasmaBar";
                _close.Text = "Close";
                _text.Text = "PlasmaBar is installed. You can also start it from the Start menu." + (asShell
                    ? "\n\nIt replaces the Windows desktop from the next sign-in. If you ever get stuck: press Ctrl+Shift+Esc, " +
                      "choose Run new task and enter\n\"%LocalAppData%\\Programs\\PlasmaBar\\PlasmaBar.Guard.exe\" --unregister-shell"
                    : string.Empty);
            }
            catch (Exception ex)
            {
                _text.Text = "PlasmaBar was not installed.\n\n" + ex.Message;
                _main.Text = "&Try again";
            }

            SetBusy(false);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _main.Enabled = _close.Enabled = _shell.Enabled = !busy;
            _progress.Visible = busy;
        }
    }
}
