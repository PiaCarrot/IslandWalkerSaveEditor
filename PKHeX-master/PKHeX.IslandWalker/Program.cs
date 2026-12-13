using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using PKHeX.Core;
using PKHeX.WinForms;

namespace PKHeX.IslandWalker;

internal sealed class MainWindow : Form
{
    private IslandWalkerEditor? editor;
    private readonly ToolStripMenuItem export = new("Export SAV…") { ShortcutKeys = Keys.Control | Keys.S, Enabled = false };
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Button open = new() { Text = "Open IslandWalker save…", AutoSize = true, Anchor = AnchorStyles.None };

    private MainWindow()
    {
        Text = "PKHeX — IslandWalker";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize = new Size(864, 470);
        MinimumSize = new Size(700, 450);
        AutoScaleMode = AutoScaleMode.Dpi;
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("File");
        file.DropDownItems.Add(new ToolStripMenuItem("Open…", null, (_, _) => Browse()) { ShortcutKeys = Keys.Control | Keys.O });
        export.Click += (_, _) => editor?.Export();
        file.DropDownItems.Add(export);
        var member = new ToolStripMenuItem("Export Pokémon…", null, (_, _) => editor?.ExportSelected())
            { ShortcutKeys = Keys.Control | Keys.Shift | Keys.S };
        var import = new ToolStripMenuItem("Import Pokémon…", null, (_, _) => editor?.ImportSelected())
            { ShortcutKeys = Keys.Control | Keys.I };
        file.DropDownItems.Add(import);
        file.DropDownItems.Add(member);
        file.DropDownOpening += (_, _) => { import.Enabled = editor?.CanImport == true; member.Enabled = editor?.HasMember == true; };
        file.DropDownItems.Add("Exit", null, (_, _) => Close());
        menu.Items.Add(file);
        MainMenuStrip = menu;
        var start = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 1 };
        start.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        start.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        start.Controls.Add(open);
        open.Click += (_, _) => Browse();
        body.Controls.Add(start);
        Controls.Add(body);
        Controls.Add(menu);
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Open(files[0]);
        };
        FormClosing += (_, e) => { if (editor is not null && !editor.ConfirmClose()) e.Cancel = true; };
    }

    private void Browse()
    {
        using var dialog = new OpenFileDialog { Filter = "IslandWalker save (*.sav)|*.sav|All files|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK) Open(dialog.FileName);
    }

    internal void Open(string path)
    {
        try
        {
            if (new FileInfo(path).Length != 0x10000)
                throw new InvalidDataException("Open a 64 KiB IslandWalker battery save.");
            var save = new IslandWalkerSave(File.ReadAllBytes(path));
            if (editor is not null && !editor.ConfirmClose()) return;
            var next = new IslandWalkerEditor(save, path);
            while (body.Controls.Count != 0) body.Controls[0].Dispose();
            body.Controls.Add(next);
            editor = next;
            export.Enabled = true;
            Text = $"PKHeX — IslandWalker — {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { MessageBox.Show(this, ex.Message, "Open save", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var main = new MainWindow();
        if (args.Length > 0) main.Shown += (_, _) => main.Open(args[0]);
        Application.Run(main);
    }
}
