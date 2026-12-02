using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

internal sealed class SetupForm : Form
{
    private const string ProductTitle = "PDF Manager";
    private const string FrontSampleName = "Muestra-Nombre.pdf";
    private const string BackSampleName = "Muestra-Nombre (1).pdf";

    private readonly string _packageRoot;
    private readonly string _operatorName;
    private readonly string _defaultInbox;
    private readonly Button _tryButton;
    private readonly Button _installButton;
    private readonly Button _closeButton;
    private Process _trialService;
    private Process _trialDesktop;
    private bool _trialActive;
    private bool _installActive;

    public SetupForm()
    {
        _packageRoot = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _operatorName = WindowsIdentity.GetCurrent().Name;
        _defaultInbox = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "EscanerPDF");

        Text = "PDF Manager Setup";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 260);
        Font = new Font("Segoe UI", 9F);

        Label heading = new Label();
        heading.AutoSize = true;
        heading.Font = new Font("Segoe UI Semibold", 16F);
        heading.Location = new Point(22, 20);
        heading.Text = "Set up PDF Manager";

        Label description = new Label();
        description.Location = new Point(25, 61);
        description.Size = new Size(465, 74);
        description.Text = "Try the two included sample scans first. The trial uses a private folder under your local app data and does not install a Windows service.\r\n\r\nA full installation creates the scanner inbox at:";

        Label inbox = new Label();
        inbox.AutoSize = true;
        inbox.Font = new Font("Segoe UI Semibold", 9F);
        inbox.Location = new Point(25, 140);
        inbox.Text = _defaultInbox;

        _tryButton = new Button();
        _tryButton.Location = new Point(25, 188);
        _tryButton.Size = new Size(145, 32);
        _tryButton.Text = "Try with samples";
        _tryButton.Click += TrySamples;

        _installButton = new Button();
        _installButton.Location = new Point(178, 188);
        _installButton.Size = new Size(145, 32);
        _installButton.Text = "Install";
        _installButton.Click += Install;

        _closeButton = new Button();
        _closeButton.DialogResult = DialogResult.Cancel;
        _closeButton.Location = new Point(345, 188);
        _closeButton.Size = new Size(145, 32);
        _closeButton.Text = "Close";
        _closeButton.Click += delegate { Close(); };

        Controls.Add(heading);
        Controls.Add(description);
        Controls.Add(inbox);
        Controls.Add(_tryButton);
        Controls.Add(_installButton);
        Controls.Add(_closeButton);
        FormClosing += OnFormClosing;
    }

    private void TrySamples(object sender, EventArgs eventArgs)
    {
        if (_trialActive || _installActive) return;

        string servicePath = Path.Combine(_packageRoot, "service", "PdfManager.Service.exe");
        string desktopPath = Path.Combine(_packageRoot, "desktop", "PdfManager.Desktop.exe");
        string samplesPath = Path.Combine(_packageRoot, "samples");
        string frontPath = Path.Combine(samplesPath, FrontSampleName);
        string backPath = Path.Combine(samplesPath, BackSampleName);

        if (!File.Exists(servicePath) || !File.Exists(desktopPath) || !File.Exists(frontPath) || !File.Exists(backPath))
        {
            ShowError("The package is incomplete. Setup.exe must be beside the service, desktop, and the two sample PDFs.");
            return;
        }

        string trialInbox;
        try
        {
            trialInbox = CreateTrialInbox(frontPath, backPath);
            _trialService = StartHidden(servicePath, "--inbox " + QuoteArgument(trialInbox));
            _trialDesktop = StartDesktop(desktopPath, "--inbox " + QuoteArgument(trialInbox));
            _trialActive = true;
            SetBusy(true);
            WatchTrialDesktop();
            OpenTrialFolder(trialInbox);
            Hide();
        }
        catch (Exception exception)
        {
            StopTrialService();
            ShowError("The sample trial could not start. " + exception.Message);
        }
    }

    private string CreateTrialInbox(string frontPath, string backPath)
    {
        string trialsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PdfManager", "Trials");
        string trialInbox = Path.Combine(trialsRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(trialInbox);

        // Only the two packaged PDFs are copied, in their intended front/back order.
        string trialFrontPath = Path.Combine(trialInbox, FrontSampleName);
        string trialBackPath = Path.Combine(trialInbox, BackSampleName);
        File.Copy(frontPath, trialFrontPath, false);
        File.Copy(backPath, trialBackPath, false);
        DateTime frontCreated = DateTime.UtcNow.AddMinutes(-1);
        File.SetCreationTimeUtc(trialFrontPath, frontCreated);
        File.SetCreationTimeUtc(trialBackPath, frontCreated.AddSeconds(1));
        return trialInbox;
    }

    private void WatchTrialDesktop()
    {
        _trialDesktop.Exited += delegate
        {
            StopTrialService();
            if (!IsDisposed)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    _trialActive = false;
                    SetBusy(false);
                    Show();
                    Activate();
                    MessageBox.Show(this,
                        "The sample trial has ended. Its files were left in the trial folder for review.",
                        ProductTitle,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                });
            }
        };
        _trialDesktop.EnableRaisingEvents = true;
    }

    private void Install(object sender, EventArgs eventArgs)
    {
        if (_trialActive || _installActive) return;

        string scriptPath = Path.Combine(_packageRoot, "Install.ps1");
        string powerShellPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(scriptPath) || !File.Exists(powerShellPath))
        {
            ShowError("The installer is unavailable. Setup.exe requires its sibling Install.ps1 and the built-in Windows PowerShell executable.");
            return;
        }

        try
        {
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = powerShellPath;
            startInfo.Arguments = "-NoProfile -ExecutionPolicy RemoteSigned -File " + QuoteArgument(scriptPath) +
                " -Inbox " + QuoteArgument(_defaultInbox) +
                " -Operator " + QuoteArgument(_operatorName) +
                " -PackageRoot " + QuoteArgument(_packageRoot);
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WorkingDirectory = _packageRoot;

            Process installer = Process.Start(startInfo);
            if (installer == null) throw new InvalidOperationException("Windows could not start the installer.");
            _installActive = true;
            SetBusy(true);
            WatchInstaller(installer);
        }
        catch (Win32Exception exception)
        {
            if (exception.NativeErrorCode == 1223)
                ShowError("Installation was cancelled at the Windows permission prompt. No successful installation was confirmed.");
            else
                ShowError("Windows could not start the elevated installer. " + exception.Message);
        }
        catch (Exception exception)
        {
            ShowError("The installer could not be started. " + exception.Message);
        }
    }

    private void WatchInstaller(Process installer)
    {
        Thread watcher = new Thread(delegate()
        {
            installer.WaitForExit();
            int exitCode = installer.ExitCode;
            installer.Dispose();
            if (!IsDisposed)
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    _installActive = false;
                    SetBusy(false);
                    if (exitCode == 0)
                    {
                        MessageBox.Show(this,
                            "PDF Manager was installed successfully. The scanner inbox is " + _defaultInbox + ".",
                            ProductTitle,
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    else
                    {
                        ShowError("Installation did not complete (exit code " + exitCode +
                            "). No successful installation was confirmed. Review the PowerShell error, then run Setup again.");
                    }
                });
            }
        });
        watcher.IsBackground = true;
        watcher.Start();
    }

    private static Process StartHidden(string fileName, string arguments)
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = fileName;
        startInfo.Arguments = arguments;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.WindowStyle = ProcessWindowStyle.Hidden;
        Process process = Process.Start(startInfo);
        if (process == null) throw new InvalidOperationException("Windows could not start the sample watcher.");
        return process;
    }

    private static Process StartDesktop(string fileName, string arguments)
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.FileName = fileName;
        startInfo.Arguments = arguments;
        startInfo.UseShellExecute = false;
        Process process = Process.Start(startInfo);
        if (process == null) throw new InvalidOperationException("Windows could not start the sample editor.");
        return process;
    }

    private static void OpenTrialFolder(string trialInbox)
    {
        try
        {
            ProcessStartInfo startInfo = new ProcessStartInfo();
            startInfo.FileName = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
            startInfo.Arguments = QuoteArgument(trialInbox);
            startInfo.UseShellExecute = true;
            Process.Start(startInfo);
        }
        catch
        {
            // The trial remains usable if Explorer is unavailable.
        }
    }

    private void StopTrialService()
    {
        Process service = _trialService;
        _trialService = null;
        if (service == null) return;
        try
        {
            if (!service.HasExited) service.Kill();
        }
        catch (InvalidOperationException)
        {
            // The watcher exited on its own.
        }
        finally
        {
            service.Dispose();
        }
    }

    private void OnFormClosing(object sender, FormClosingEventArgs eventArgs)
    {
        if (_trialActive)
        {
            eventArgs.Cancel = true;
            Hide();
            MessageBox.Show(this,
                "The sample watcher stays active until you choose Exit from the PDF Manager tray menu.",
                ProductTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        else if (_installActive)
        {
            eventArgs.Cancel = true;
            MessageBox.Show(this,
                "Installation is still running. Wait for its result before closing Setup.",
                ProductTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }

    private void SetBusy(bool busy)
    {
        _tryButton.Enabled = !busy;
        _installButton.Enabled = !busy;
        _closeButton.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void ShowError(string message)
    {
        MessageBox.Show(this, message, ProductTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static string QuoteArgument(string value)
    {
        if (value == null) return "\"\"";
        System.Text.StringBuilder quoted = new System.Text.StringBuilder();
        quoted.Append('"');
        int slashCount = 0;
        foreach (char character in value)
        {
            if (character == '\\')
            {
                slashCount++;
                continue;
            }
            if (character == '"')
            {
                quoted.Append('\\', slashCount * 2 + 1);
                quoted.Append(character);
                slashCount = 0;
                continue;
            }
            if (slashCount > 0)
            {
                quoted.Append('\\', slashCount);
                slashCount = 0;
            }
            quoted.Append(character);
        }
        if (slashCount > 0) quoted.Append('\\', slashCount * 2);
        quoted.Append('"');
        return quoted.ToString();
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm());
    }
}
