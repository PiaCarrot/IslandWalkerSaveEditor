using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PKHeX.Core;
using PKHeX.WinForms.Controls;

namespace PKHeX.WinForms;

internal sealed partial class IslandWalkerEditor : UserControl
{
    private readonly IslandWalkerSave save;
    private string path;
    private readonly PokeGrid partyGrid = new(), boxGrid = new();
    private TabControl editor = null!;
    private readonly Panel left = new() { Dock = DockStyle.Fill };
    private sealed record Page(int Key, TabControl Tabs, TextBox? Record);
    private readonly Dictionary<View, Page> pages = [];
    private readonly Button createMember = new() { Text = "Create Pokémon…", AutoSize = true };
    private readonly Button delete = new() { Text = "Delete", AutoSize = true };
    private readonly Button importMember = new() { Text = "Import…", AccessibleName = "Import Pokémon", AutoSize = true };
    private readonly Button exportMember = new() { Text = "Export Pokémon…", AutoSize = true };
    private readonly ContextMenuStrip slotMenu = new();
    private bool legalMovesOnly = true;
    private readonly TabControl storage = new() { Dock = DockStyle.Fill };
    private readonly ComboBox boxes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly Label title = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly PictureBox preview = new() { Dock = DockStyle.Left, Width = 72, SizeMode = PictureBoxSizeMode.CenterImage };
    private readonly ToolTip tip = new();
    private readonly ErrorProvider errors = new();
    private readonly Dictionary<string, TableLayoutPanel> sections = [];
    private TableLayoutPanel fields = null!;
    private TextBox? recordText;
    private enum View { Party, Box, Trainer, Inventory, BoxSettings }
    private View view;
    private int slot, lastPartySlot, lastBoxSlot;
    private View lastSaveView = View.Trainer;
    private bool switching;
    public bool Dirty { get; private set; }
    private static readonly Dictionary<string, Dictionary<int, string>> Catalog = LoadCatalog();
    private static Dictionary<string, Dictionary<int, string>> LoadCatalog()
    {
        using var reader = new StreamReader(typeof(IslandWalkerEditor).Assembly.GetManifestResourceStream("IslandWalker.tsv")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd().Split('\t')).GroupBy(row => row[0])
            .ToDictionary(g => g.Key, g => g.ToDictionary(r => int.Parse(r[1], CultureInfo.InvariantCulture), r => r[2]));
    }

    public IslandWalkerEditor(IslandWalkerSave save, string path)
    {
        this.save = save;
        this.path = path;
        Dock = DockStyle.Fill;
        errors.ContainerControl = this;
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Top, Height = 56 };
        header.Controls.Add(title);
        header.Controls.Add(preview);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        actions.Controls.Add(createMember);
        actions.Controls.Add(importMember);
        actions.Controls.Add(exportMember);
        actions.Controls.Add(delete);
        header.Controls.Add(actions);
        createMember.Click += (_, _) => OpenSpeciesPicker();
        importMember.Click += (_, _) => ImportSelected();
        exportMember.Click += (_, _) => ExportSelected();
        delete.Click += (_, _) => DeleteSelected();
        slotMenu.Items.Add("Import Pokémon…", null, (_, _) => ImportSelected());
        slotMenu.Items.Add("Export Pokémon…", null, (_, _) => ExportSelected());
        slotMenu.Items.Add("Delete", null, (_, _) => DeleteSelected());
        slotMenu.Opening += (_, _) => slotMenu.Items[1].Enabled = slotMenu.Items[2].Enabled = HasMember;
        var createItem = slotMenu.Items.Add("Create Pokémon…", null, (_, _) => OpenSpeciesPicker());
        slotMenu.Opening += (_, _) => createItem.Visible = CanImport && !HasMember;
        left.Controls.Add(header);
        split.Controls.Add(left, 0, 0);
        split.Controls.Add(storage, 1, 0);
        Controls.Add(split);

        var boxPage = new TabPage("Box");
        var partyPage = new TabPage("Party");
        var savPage = new TabPage("SAV");
        storage.TabPages.AddRange([boxPage, partyPage, savPage]);
        foreach (var page in new[] { boxPage, partyPage, savPage }) page.AutoScroll = true;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 35, WrapContents = false };
        Button ActionButton(string label, Action action)
        {
            var b = new Button { Text = label, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            b.Click += (_, _) => action();
            return b;
        }
        bar.Controls.Add(ActionButton("◀", () => boxes.SelectedIndex = (boxes.SelectedIndex + 29) % 30));
        bar.Controls.Add(boxes);
        bar.Controls.Add(ActionButton("▶", () => boxes.SelectedIndex = (boxes.SelectedIndex + 1) % 30));
        boxPage.Controls.Add(boxGrid);
        boxPage.Controls.Add(bar);
        boxGrid.Location = new Point(8, 42);
        partyPage.Controls.Add(partyGrid);
        partyGrid.Location = new Point(8, 12);
        SetupGrid(boxGrid, 4, 5, View.Box);
        SetupGrid(partyGrid, 2, 3, View.Party);
        for (int i = 0; i < 30; i++) boxes.Items.Add(BoxName(i));
        boxes.SelectedIndex = 0;
        boxes.SelectedIndexChanged += (_, _) => { if (!switching) SelectSlot(View.Box, lastBoxSlot); };
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        tools.Controls.Add(ActionButton("Trainer and Pokédex", () => SelectSlot(View.Trainer, 0)));
        tools.Controls.Add(ActionButton("Items", () => SelectSlot(View.Inventory, 0)));
        tools.Controls.Add(ActionButton("Box settings", () => SelectSlot(View.BoxSettings, 0)));
        savPage.Controls.Add(tools);
        storage.SelectedIndex = 1;
        storage.SelectedIndexChanged += (_, _) =>
        {
            if (switching) return;
            var (kind, index) = storage.SelectedIndex switch
            {
                0 => (View.Box, lastBoxSlot),
                1 => (View.Party, Math.Min(lastPartySlot, Math.Min(5, save.PartyCount))),
                _ => (lastSaveView, 0),
            };
            SelectSlot(kind, index);
        };
        SelectSlot(View.Party, 0);
    }

    private void SetupGrid(PokeGrid grid, int width, int height, View kind)
    {
        grid.InitializeGrid(width, height, 68, 56);
        for (int i = 0; i < grid.Entries.Count; i++)
        {
            int index = i;
            var pb = grid.Entries[i];
            pb.Cursor = Cursors.Hand;
            pb.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                SelectSlot(kind, index);
                if (kind == view && slot == index && CanImport) slotMenu.Show(pb, e.Location);
            };
            pb.Click += (_, _) => SelectSlot(kind, index);
            pb.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Delete) { e.Handled = true; SelectSlot(kind, index); DeleteSelected(); }
                if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; SelectSlot(kind, index); }
            };
        }
    }

    private string BoxName(int box)
    {
        string name = IslandWalkerText.Decode(save.Read(IslandWalkerSave.Boxes + box * 50 + 40, 9));
        return string.IsNullOrWhiteSpace(name) ? $"Box {box + 1}" : $"{box + 1} · {name}";
    }

    private void SelectSlot(View kind, int index)
    {
        if (switching || !ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible)) return;
        view = kind;
        slot = index;
        if (kind == View.Party) lastPartySlot = slot;
        else if (kind == View.Box) lastBoxSlot = slot;
        else lastSaveView = kind;
        ShowFields();
        RefreshSprites();
    }

    private void ShowFields(bool rebuild = false)
    {
        int key = view switch { View.Box => boxes.SelectedIndex * 20 + slot, View.BoxSettings => boxes.SelectedIndex, _ => slot };
        if (pages.TryGetValue(view, out var page) && page.Key == key && !rebuild)
        {
            if (editor != page.Tabs)
            {
                editor.Hide();
                editor = page.Tabs;
                recordText = page.Record;
                editor.Show();
                UpdateMoveFilter();
            }
            return;
        }
        editor?.Hide();
        page?.Tabs.Dispose();
        editor = new TabControl { Dock = DockStyle.Fill };
        BuildFields();
        pages[view] = new(key, editor, recordText);
        left.Controls.Add(editor);
        editor.BringToFront();
    }

    private void OpenSpeciesPicker()
    {
        if (!CanImport || HasMember) return;
        editor.SelectedIndex = 0;
        var picker = editor.SelectedTab!.Controls.OfType<TableLayoutPanel>()
            .SelectMany(table => table.Controls.OfType<ComboBox>()).First();
        picker.Focus();
        picker.DroppedDown = true;
    }

    private void BuildFields()
    {
        switching = true;
        editor.SuspendLayout();
        try
        {
            recordText = null;
            while (editor.TabCount > 0) editor.TabPages[0].Dispose();
            sections.Clear();
            if (view is View.Box or View.Party)
            {
                Section("Main");
                if (view == View.Party && slot < save.PartyCount)
                {
                    PartyFields(slot);
                }
                else if (view == View.Box) StoredFields(boxes.SelectedIndex, slot);
                else if (slot == save.PartyCount)
                    Choice("Add Pokémon", "Species", 0, id =>
                    {
                        if (id == 0) return;
                        var name = new byte[11];
                        IslandWalkerText.Encode(name, Catalog["Species"][id].ToUpperInvariant()[..Math.Min(10, Catalog["Species"][id].Length)], 10);
                        save.AppendPartyMember(id, name);
                        QueueSelectionRefresh();
                    });
            }
            else if (view == View.Inventory) { Section("Items"); Inventory(); }
            else if (view == View.BoxSettings) { Section("Box"); BoxFields(boxes.SelectedIndex); }
            else { Section("Trainer"); Trainer(); }
            editor.SelectedIndex = 0;
        }
        catch (InvalidDataException ex) { Section("Save"); fields.Controls.Add(new Label { AutoSize = true, Text = ex.Message }); }
        finally { foreach (var table in sections.Values) table.ResumeLayout(false); editor.ResumeLayout(); switching = false; }
    }

    private void Section(string name)
    {
        if (!sections.TryGetValue(name, out var table))
        {
            var page = new TabPage(name);
            editor.TabPages.Add(page);
            page.AutoScroll = true;
            table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(5) };
            table.SuspendLayout();
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.Controls.Add(table);
            sections.Add(name, table);
        }
        fields = table;
    }

    private void Add(string label, Control control)
    {
        int row = fields.RowCount++;
        fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        fields.Controls.Add(new Label { AutoSize = true, Anchor = AnchorStyles.Right, Text = label }, 0, row);
        control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        control.AccessibleName = label;
        fields.Controls.Add(control, 1, row);
    }

    private bool Apply(Control control, Action write)
    {
        if (switching) return true;
        try
        {
            write();
            Dirty = true;
            errors.SetError(control, "");
            if (control.AccessibleName is "Species" or "Form") UpdateMoveFilter();
            if (control.AccessibleName is "Species" or "Form" or "Shiny" or "Egg" or "Pink" or "Add Pokémon" or "Create Pokémon")
                RefreshSprites();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or InvalidDataException)
        {
            errors.SetError(control, ex.Message);
            return false;
        }
    }

    private void Field(string label, string value, Action<string> set)
    {
        var text = new TextBox { Text = value };
        if (label.StartsWith("Record (", StringComparison.Ordinal)) recordText = text;
        Add(label, text);
        text.Validating += (_, e) =>
        {
            if (!text.Modified) return;
            e.Cancel = !Apply(text, () => set(text.Text.Trim()));
            if (!e.Cancel) { value = text.Text; text.Modified = false; }
        };
        text.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { text.Text = value; text.Modified = false; errors.SetError(text, ""); }
        };
    }

    private void Number(string label, byte[] bytes, int max, Action<byte[]> set)
    {
        int value = 0;
        foreach (byte b in bytes) value = (value << 8) | b;
        void Write(int n)
        {
            var result = new byte[bytes.Length];
            for (int i = result.Length - 1; i >= 0; i--, n >>= 8) result[i] = (byte)n;
            set(result);
        }
        if (max == 1)
        {
            var check = new CheckBox { Checked = value != 0, AutoSize = true };
            Add(label, check);
            check.CheckedChanged += (_, _) => Apply(check, () => Write(check.Checked ? 1 : 0));
            return;
        }
        var number = new NumericUpDown { Maximum = Math.Max(max, value), Value = value };
        Add(label, number);
        number.ValueChanged += (_, _) => Apply(number, () => Write((int)number.Value));
    }

    private void Choice(string label, string kind, int index, Action<ushort> set, bool allowEmpty = true)
    {
        if (kind == "Move")
        {
            MoveChoice(label, index, set);
            return;
        }
        var names = Catalog[kind];
        int[] ids = names.Keys.Where(i => allowEmpty || i != 0).Append(index).Distinct().Order().ToArray();
        Pick(label, ids.Select(i => names.GetValueOrDefault(i, i == 0 ? "Empty" : $"Unknown ({i})")).ToArray(),
            Array.IndexOf(ids, index), i => set((ushort)ids[i]));
    }

    private void Pick(string label, string[] names, int index, Action<int> set)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 16 };
        combo.Items.AddRange(names);
        combo.SelectedIndex = index < names.Length ? index : -1;
        Add(label, combo);
        combo.SelectedIndexChanged += (_, _) => { if (combo.SelectedIndex >= 0) Apply(combo, () => set(combo.SelectedIndex)); };
    }

    private void QueueSelectionRefresh()
    {
        if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) { ShowFields(true); RefreshSprites(); } }));
    }

    private void RefreshSprites()
    {
        void Draw(PictureBox pb, View kind, int index, int species, byte personality, byte flags)
        {
            string name = species == 0 ? "Empty" : Catalog["Species"].GetValueOrDefault(species, $"Unknown ({species})");
            pb.Image = species == 0 ? null : IslandWalkerFrontSprites.Get(species, personality, flags);
            bool selected = kind == view && index == slot;
            pb.BackColor = selected ? SystemColors.GradientActiveCaption : Color.Transparent;
            pb.AccessibleName = $"{kind} slot {index + 1}: {name}";
            tip.SetToolTip(pb, pb.AccessibleName);
            if (selected) { preview.Image = pb.Image; title.Text = pb.AccessibleName; }
        }
        createMember.Visible = CanImport && !HasMember;
        importMember.Visible = CanImport;
        delete.Visible = exportMember.Visible = HasMember;
        preview.Image = null;
        title.Text = view switch { View.Trainer => "Trainer and Pokédex", View.Inventory => "Inventory", View.BoxSettings => "Box settings", _ => "" };
        for (int i = 0; i < 6; i++)
        {
            bool present = i < save.PartyCount;
            byte flags = present ? save.Read(Party + 8 + i * 49 + 22, 1)[0] : (byte)0;
            partyGrid.Entries[i].Enabled = i <= save.PartyCount;
            Draw(partyGrid.Entries[i], View.Party, i, present ? save.GetPartyIndex(i, 0) : 0, present ? save.Read(Party + 8 + i * 49 + 21, 1)[0] : (byte)0, flags);
        }
        int box = boxes.SelectedIndex;
        if (box < 0) return;
        for (int i = 0; i < 20; i++)
        {
            try
            {
                var r = save.GetRecord(box, i);
                Draw(boxGrid.Entries[i], View.Box, i, r.Length == 0 ? 0 : r[0] | r[33] << 8,
                    r.Length == 0 ? (byte)0 : r[21], r.Length == 0 ? (byte)0 : r[22]);
            }
            catch (InvalidDataException) { Draw(boxGrid.Entries[i], View.Box, i, -1, 0, 0); }
        }
    }

    public bool ConfirmClose()
    {
        bool pending = !ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible);
        return (!Dirty && !pending) || MessageBox.Show(this, "Discard unsaved IslandWalker edits?", "PKHeX",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    public void Export()
    {
        if (!ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible)) return;
        using var dialog = new SaveFileDialog { Filter = "Game Boy save (*.sav)|*.sav|All files|*.*",
            FileName = Path.GetFileNameWithoutExtension(path) + " edited.sav", InitialDirectory = Path.GetDirectoryName(path) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string temporary = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, Path.GetRandomFileName());
        try
        {
            File.WriteAllBytes(temporary, save.Export());
            File.Move(temporary, dialog.FileName, true);
            path = dialog.FileName;
            Dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, "Export save"); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { slotMenu.Dispose(); tip.Dispose(); errors.Dispose(); }
        base.Dispose(disposing);
    }
}
