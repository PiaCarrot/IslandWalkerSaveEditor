using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PKHeX.WinForms;

internal sealed partial class IslandWalkerEditor
{
    private int SelectedSpecies()
    {
        if (view == View.Party && slot < save.PartyCount) return save.GetPartyIndex(slot, 0);
        if (view != View.Box || boxes.SelectedIndex < 0) return 0;
        var r = save.GetRecord(boxes.SelectedIndex, slot);
        return r.Length == 0 ? 0 : r[0] | r[33] << 8;
    }

    public bool HasMember => view switch
    {
        View.Party => slot >= 0 && slot < save.PartyCount,
        View.Box when boxes.SelectedIndex >= 0 => save.Read(PKHeX.Core.IslandWalkerSave.Boxes + boxes.SelectedIndex * 50 + slot, 1)[0] != 0,
        _ => false,
    };

    public bool CanImport => view == View.Box || (view == View.Party && slot <= save.PartyCount && slot < 6);

    public void ImportSelected()
    {
        if (!CanImport || !ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible)) return;
        bool party = view == View.Party;
        using var dialog = new OpenFileDialog
        {
            Title = "Import Pokémon",
            Filter = party ? "IslandWalker party Pokémon (*.pkm)|*.pkm" : "IslandWalker boxed record (*.iwmon)|*.iwmon",
            InitialDirectory = Path.GetDirectoryName(path),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            int expected = party ? 81 : PKHeX.Core.IslandWalkerSave.RecordLength;
            if (new FileInfo(dialog.FileName).Length != expected)
                throw new InvalidDataException(party ? "Select an IslandWalker IWPK v2 .pkm file." : "Select a 52-byte IslandWalker .iwmon file.");
            var file = File.ReadAllBytes(dialog.FileName);
            PKHeX.Core.IslandWalkerSave? source = null;
            if (party && file.AsSpan(11, 5).IndexOfAnyExcept((byte)0) >= 0)
            {
                var choice = MessageBox.Show(this,
                    "Use this save’s move and held-item IDs? Choose No to select the original .sav if the Pokémon came from a different save.",
                    "Source of party Pokémon", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (choice == DialogResult.Cancel) return;
                if (choice == DialogResult.No)
                {
                    using var original = new OpenFileDialog { Title = "Select the original IslandWalker save", Filter = "IslandWalker save (*.sav)|*.sav" };
                    if (original.ShowDialog(this) != DialogResult.OK) return;
                    if (new FileInfo(original.FileName).Length != 0x10000) throw new InvalidDataException("Expected a 64 KiB IslandWalker save.");
                    source = new PKHeX.Core.IslandWalkerSave(File.ReadAllBytes(original.FileName));
                }
            }
            if (HasMember && MessageBox.Show(this, "Replace the Pokémon in the selected slot?", "Import Pokémon",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (party) save.ImportPartyMember(slot, file, source);
            else save.ImportBoxMember(boxes.SelectedIndex, slot, file);
            Dirty = true;
            ShowFields(true);
            RefreshSprites();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, "Import Pokémon"); }
    }

    public void ExportSelected()
    {
        if (!HasMember || !ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible)) return;
        try
        {
            bool party = view == View.Party;
            string name = Catalog["Species"].GetValueOrDefault(SelectedSpecies(), "Pokémon");
            using var dialog = new SaveFileDialog
            {
                Title = "Export Pokémon",
                Filter = party ? "IslandWalker party Pokémon (*.pkm)|*.pkm|IslandWalker boxed record (*.iwmon)|*.iwmon" :
                    "IslandWalker boxed record (*.iwmon)|*.iwmon",
                FileName = name, InitialDirectory = Path.GetDirectoryName(path),
                AddExtension = true, OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            byte[] data = party ? (dialog.FilterIndex == 1 ? save.ExportPartyMember(slot) : save.ExportPartyAsBoxMember(slot)) :
                save.ExportBoxMember(boxes.SelectedIndex, slot);
            File.WriteAllBytes(dialog.FileName, data);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, "Export Pokémon"); }
    }

    private void DeleteSelected()
    {
        if (!HasMember || !ValidateChildren(ValidationConstraints.Enabled | ValidationConstraints.Visible)) return;
        string location = view == View.Party ? $"party slot {slot + 1}" : $"box {boxes.SelectedIndex + 1}, slot {slot + 1}";
        if (MessageBox.Show(this, $"Delete the Pokémon in {location}?", "Delete Pokémon", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (view == View.Party)
        {
            save.RemovePartyMember(slot);
            lastPartySlot = slot = Math.Min(slot, Math.Max(save.PartyCount - 1, 0));
        }
        else save.SetRecord(boxes.SelectedIndex, slot, []);
        Dirty = true;
        ShowFields(true);
        RefreshSprites();
    }

    private sealed class MoveFilters(CheckBox toggle)
    {
        public CheckBox Toggle { get; } = toggle;
        public List<Action<int, bool>> Refresh { get; } = [];
    }

    private void UpdateMoveFilter()
    {
        if (editor.Tag is not MoveFilters filters) return;
        filters.Toggle.Checked = legalMovesOnly;
        int species = SelectedSpecies();
        foreach (var update in filters.Refresh) update(species, legalMovesOnly);
    }

    private void MoveChoice(string label, int current, Action<ushort> set)
    {
        if (editor.Tag is not MoveFilters filters)
        {
            var toggle = new CheckBox { Text = "Legal Moves Only", Checked = legalMovesOnly, AutoSize = true };
            Add("", toggle);
            toggle.AccessibleName = toggle.Text;
            editor.Tag = filters = new MoveFilters(toggle);
            toggle.CheckedChanged += (_, _) =>
            {
                if (legalMovesOnly == toggle.Checked) return;
                legalMovesOnly = toggle.Checked;
                UpdateMoveFilter();
            };
        }
        var names = Catalog["Move"];
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, MaxDropDownItems = 16 };
        Add(label, combo);
        int[] ids = [];
        bool loading = false;
        (int Species, bool Legal) last = (-1, false);
        void Load(int species, bool legal)
        {
            if (last == (species, legal)) return;
            last = (species, legal);
            ids = names.Keys.Where(m => !legal || IslandWalkerLearnsets.Contains(species, m)).Order().ToArray();
            loading = true;
            combo.BeginUpdate();
            try
            {
                combo.Items.Clear();
                combo.Items.AddRange(ids.Select(m => names[m]).ToArray());
                combo.SelectedIndex = Array.IndexOf(ids, current);
                combo.Invalidate();
            }
            finally { combo.EndUpdate(); loading = false; }
        }
        filters.Refresh.Add(Load);
        Load(SelectedSpecies(), legalMovesOnly);
        // Display an existing out-of-learnset move without offering it as a choice.
        combo.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            string name = e.Index >= 0 ? combo.Items[e.Index]!.ToString()! :
                names.GetValueOrDefault(current, $"Unknown ({current})") + " (current)";
            TextRenderer.DrawText(e.Graphics, name, combo.Font, e.Bounds, e.ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        };
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (loading || combo.SelectedIndex < 0) return;
            int move = ids[combo.SelectedIndex];
            if (Apply(combo, () => set((ushort)move))) current = move;
        };
    }
}
