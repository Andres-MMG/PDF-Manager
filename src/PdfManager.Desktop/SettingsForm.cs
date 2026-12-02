namespace PdfManager.Desktop;

internal sealed class SettingsForm : Form
{
    private readonly TextBox _folder = new() { Dock = DockStyle.Fill, AccessibleName = "Carpeta vigilada" };
    private readonly TrackBar _size = new()
    {
        Minimum = ThumbnailPreferences.Minimum, Maximum = ThumbnailPreferences.Maximum,
        TickFrequency = 10, LargeChange = 10, SmallChange = 5,
        Dock = DockStyle.Fill, AccessibleName = "Tamaño de las miniaturas"
    };
    private readonly Label _percent = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label _error = new() { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(550, 0) };
    private readonly Button _save = new() { Text = "Guardar", AutoSize = true };
    private readonly Button _cancel = new() { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly Func<IWin32Window, string, int, Task<bool>> _apply;
    private bool _saving;

    public SettingsForm(string folder, int thumbnailSize, bool machineWide, Func<IWin32Window, string, int, Task<bool>> apply)
    {
        _apply = apply;
        Text = "Configuración";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var grid = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            ColumnCount = 2, RowCount = 7, Padding = new Padding(16), BackColor = SystemColors.Window
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 450));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var row = 0; row < grid.RowCount; row++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var browse = new Button { Text = "Examinar…", AutoSize = true, Anchor = AnchorStyles.Right };
        CommandIcons.Style(browse, CommandIcons.Folder);
        CommandIcons.Style(_save, CommandIcons.Save, primary: true);
        browse.Click += (_, _) => Browse();
        _folder.Text = folder;
        var caption = new Label { Text = "Carpeta vigilada", AutoSize = true };
        grid.Controls.Add(caption, 0, 0);
        grid.Controls.Add(_folder, 0, 1);
        grid.Controls.Add(browse, 1, 1);
        var hint = new Label
        {
            AutoSize = true, MaximumSize = new Size(530, 0), Margin = new Padding(3, 2, 3, 16),
            Text = machineWide
                ? "Configure el escáner para guardar los PDF en esta carpeta. El servicio de Windows vigila la misma ubicación."
                : "Copie aquí los PDF de esta prueba. Al cambiar de carpeta, los escaneos anteriores permanecen en su ubicación."
        };
        grid.Controls.Add(hint, 0, 2);
        grid.SetColumnSpan(hint, 2);
        grid.Controls.Add(new Label { Text = "Tamaño de las miniaturas", AutoSize = true }, 0, 3);
        _size.Value = thumbnailSize;
        _percent.Text = $"{thumbnailSize} %";
        _size.ValueChanged += (_, _) => _percent.Text = $"{_size.Value} %";
        grid.Controls.Add(_size, 0, 4);
        grid.Controls.Add(_percent, 1, 4);
        grid.Controls.Add(_error, 0, 5);
        grid.SetColumnSpan(_error, 2);
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, Anchor = AnchorStyles.Right, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Margin = new Padding(0, 12, 0, 0)
        };
        buttons.Controls.AddRange([_save, _cancel]);
        grid.Controls.Add(buttons, 0, 6);
        grid.SetColumnSpan(buttons, 2);
        Controls.Add(grid);
        AcceptButton = _save;
        CancelButton = _cancel;
        _save.Click += async (_, _) => await SaveAsync();
        FormClosing += (_, e) => { if (_saving) e.Cancel = true; };
    }

    private void Browse()
    {
        using var picker = new FolderBrowserDialog
        {
            Description = "Seleccione la carpeta donde el escáner guarda los PDF",
            UseDescriptionForTitle = true, ShowNewFolderButton = true,
            InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : ""
        };
        if (picker.ShowDialog(this) == DialogResult.OK) _folder.Text = picker.SelectedPath;
    }

    private async Task SaveAsync()
    {
        if (_saving) return;
        _error.Text = "";
        _saving = true;
        Enabled = false;
        bool saved = false;
        try
        {
            saved = await _apply(this, _folder.Text.Trim(), _size.Value);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _error.Text = error is InvalidOperationException or ArgumentException
                ? error.Message
                : "No se pudo guardar la configuración. Compruebe los permisos de la carpeta.";
        }
        finally
        {
            Enabled = true;
            _saving = false;
        }
        if (saved) DialogResult = DialogResult.OK;
    }
}
