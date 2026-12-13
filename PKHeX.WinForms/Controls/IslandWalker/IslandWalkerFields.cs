using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PKHeX.Core;

namespace PKHeX.WinForms;

internal sealed partial class IslandWalkerEditor
{
    private const int Party = IslandWalkerSave.Party;
    private enum NatureName { Hardy, Lonely, Brave, Adamant, Naughty, Bold, Docile, Relaxed, Impish, Lax, Timid, Hasty, Serious, Jolly, Naive, Modest, Mild, Quiet, Bashful, Rash, Calm, Gentle, Sassy, Careful, Quirky }
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);
    private static byte[] ParseHex(string text, int length)
    {
        var bytes = Convert.FromHexString(text.Replace(" ", ""));
        if (bytes.Length != length) throw new FormatException($"Enter {length} bytes.");
        return bytes;
    }

    private void NameField(string label, byte[] bytes, Action<byte[]> set, bool packed = false)
    {
        if (packed)
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = bytes[i] switch { 0x46 => 0x7F, 0x47 => 0x50, 0x48 => 0, var b => (byte)(b | 128) };
        Field(label, IslandWalkerText.Decode(bytes), text =>
        {
            var edited = new byte[bytes.Length + (packed ? 1 : 0)];
            IslandWalkerText.Encode(edited, text, edited.Length - 1);
            if (IslandWalkerText.Decode(edited) != text) throw new FormatException("Name is too long or contains an unsupported character.");
            if (packed)
            {
                Array.Resize(ref edited, bytes.Length);
                for (int i = 0; i < edited.Length; i++)
                    edited[i] = edited[i] switch { 0x7F => 0x46, 0x50 => 0x47, 0 => 0x48, var b => (byte)(b & 127) };
            }
            set(edited);
        });
    }

    private void Trainer()
    {
        const int start = IslandWalkerSave.Game;
        void Num(string label, int rel, int size, int max) =>
            Number(label, save.Read(start + rel, size).ToArray(), max, b => save.SetGame(start + rel, b));
        NameField("Trainer name", save.Read(start + 2, 8).ToArray(), b => save.SetGame(start + 2, b));
        Num("Trainer ID", 0, 2, 65535);
        Num("Money", 0x3A7, 3, 999999);
        Num("Mom’s money", 0x3AA, 3, 999999);
        Num("Coins", 0x3AE, 2, 9999);
        Num("Gimmighoul coins", 0x3B0, 2, 65535);
        GameHex("Event flags", start + 0x669, 58);
        GameHex("Extended event flags", start + 0x41D, 16);
        GameHex("Badge flags", start + 0x3B2, 2);
        GameHex("Pokédex caught flags", Party + 0x1B2, 63);
        GameHex("Pokédex seen flags", Party + 0x1F1, 63);
    }

    private void GameHex(string label, int offset, int length) =>
        Field(label + " (hex)", Hex(save.Read(offset, length).ToArray()), t => save.SetGame(offset, ParseHex(t, length)));

    private void Inventory()
    {
        string[] names = ["Items", "Held items", "Key items", "Balls", "Berries", "Medicine", "Valuables", "PC items"];
        int[] starts = [0, 0xF2, 0x334, 0x376, 0x3C8, 0x48A, 0x52C, 0x5AE, IslandWalkerSave.InventoryLength];
        int[] widths = [3, 3, 1, 2, 2, 2, 2, 3];
        for (int i = 0; i < names.Length; i++)
        {
            int page = i is >= 2 and <= 6 ? (i - 1) << 8 : 0;
            int offset = starts[i], width = widths[i], capacity = (starts[i + 1] - offset - 2) / width;
            var pocket = save.Read(IslandWalkerSave.Inventory + offset, starts[i + 1] - offset).ToArray();
            if (pocket[0] > capacity || pocket[1 + pocket[0] * width] != 255) throw new InvalidDataException("Invalid " + names[i] + " pocket.");
            var entries = new string[pocket[0]];
            for (int j = 0; j < entries.Length; j++)
            {
                int p = 1 + j * width;
                int id = width == 3 ? pocket[p] * 256 + pocket[p + 1] : pocket[p];
                int index = page + id;
                string name = Catalog["Item"].GetValueOrDefault(index, index.ToString());
                entries[j] = width == 1 ? name : $"{name} * {pocket[p + width - 1]}";
            }
            Field(names[i] + (width == 1 ? " (names or IDs)" : " (item * quantity)"), string.Join(", ", entries), text =>
            {
                var tokens = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length > capacity) throw new FormatException("Pocket capacity exceeded.");
                var edited = (byte[])pocket.Clone();
                edited[0] = (byte)tokens.Length;
                int p = 1;
                foreach (var token in tokens)
                {
                    var parts = token.Split('*', StringSplitOptions.TrimEntries);
                    if (parts.Length != (width == 1 ? 1 : 2)) throw new FormatException("Enter comma-separated pocket entries.");
                    if (!int.TryParse(parts[0], out int index))
                    {
                        var match = Catalog["Item"].FirstOrDefault(entry => entry.Value.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
                        if (match.Value is null) throw new FormatException("Unknown IslandWalker item.");
                        index = match.Key;
                    }
                    int id = index - page;
                    if (id < (width == 3 ? 1 : 0) || id >= (width == 3 ? 0xFF00 : 255) || !Catalog["Item"].ContainsKey(index)) throw new FormatException("Invalid pocket item ID.");
                    if (width == 3) edited[p++] = (byte)(id >> 8);
                    edited[p++] = (byte)id;
                    if (width == 1) continue;
                    byte qty = byte.Parse(parts[1]);
                    if (qty is 0 or > 99) throw new FormatException("Enter a quantity from 1 to 99.");
                    edited[p++] = qty;
                }
                edited[p] = 255;
                save.SetInventory(offset, edited);
            });
        }
        for (int i = 0; i < 101; i++)
        {
            int offset = IslandWalkerSave.Game + 0x3B4 + i;
            string name = Catalog["Item"].GetValueOrDefault(0x600 + i, $"TM/HM {i + 1}");
            Number(name, save.Read(offset, 1).ToArray(), 99, bytes => save.SetGame(offset, bytes));
        }
    }

    private void PartyFields(int slot)
    {
        int offset = Party + 8 + slot * 49;
        string[] fields = ["Species", "Held item", "Move 1", "Move 2", "Move 3", "Move 4"];
        for (int i = 0; i < fields.Length; i++)
        {
            int field = i;
            string kind = field switch { 0 => "Species", 1 => "Item", _ => "Move" };
            Section(i < 2 ? "Main" : "Attacks");
            Choice(fields[i], kind, save.GetPartyIndex(slot, field), index => save.SetPartyIndex(slot, field, index), field != 0);
        }
        PokemonFields(save.Read(offset, 49).ToArray(), (rel, bytes) =>
        {
            save.SetGame(offset + rel, bytes);
            if (rel == 22)
                save.SetPartyEgg(slot, (bytes[0] & 64) != 0);
        }, false);
        int ot = Party + 0x12E + slot * 11, nick = Party + 0x170 + slot * 11;
        Section("Main");
        NameField("Nickname", save.Read(nick, 11).ToArray(), b => save.SetGame(nick, b));
        Section("OT/Misc");
        NameField("Original trainer", save.Read(ot, 8).ToArray(), b => save.SetGame(ot, b));
    }

    private void BoxFields(int box)
    {
        int offset = box * IslandWalkerSave.BoxLength + 40;
        NameField("Box name", save.Read(IslandWalkerSave.Boxes + offset, 9).ToArray(), b =>
        {
            save.SetBoxMetadata(offset, b);
            switching = true;
            try { boxes.Items[box] = BoxName(box); }
            finally { switching = false; }
        });
        Number("Theme", save.Read(IslandWalkerSave.Boxes + offset + 9, 1).ToArray(), 255, b => save.SetBoxMetadata(offset + 9, b));
    }

    private void StoredFields(int box, int slot)
    {
        var record = save.GetRecord(box, slot);
        Section("Extra");
        Field("Record (52 bytes, hex)", Hex(record), text =>
        {
            save.SetRecord(box, slot, text.Length == 0 ? [] : ParseHex(text, IslandWalkerSave.RecordLength));
            QueueSelectionRefresh();
        });
        if (record.Length == 0)
        {
            Section("Main");
            Choice("Create Pokémon", "Species", 0, index =>
            {
                if (index == 0) return;
                var created = new byte[IslandWalkerSave.RecordLength];
                created[0] = (byte)index;
                created[33] = (byte)(index >> 8);
                created[32] = 1;
                created.AsSpan(35).Fill(0x47);
                save.SetRecord(box, slot, created);
                QueueSelectionRefresh();
            });
            return;
        }
        void Write(int offset, byte[] bytes)
        {
            var current = save.GetRecord(box, slot);
            if (current.Length == 0) throw new FormatException("Select the slot again after clearing it.");
            bytes.CopyTo(current, offset);
            save.SetRecord(box, slot, current);
            if (recordText is not null) recordText.Text = Hex(current);
        }
        PokemonFields(record, Write, true);
        Section("Main");
        NameField("Nickname", record[35..45], b => Write(35, b), true);
        Section("OT/Misc");
        NameField("Original trainer", record[45..52], b => Write(45, b), true);
    }

    private void PokemonFields(byte[] record, Action<int, byte[]> write, bool stored)
    {
        void Num(string label, int offset, int size, int max) =>
            Number(label, record[offset..(offset + size)], max, b => write(offset, b));
        void Bytes(string label, int offset, int size) =>
            Field(label + " (hex)", Hex(record[offset..(offset + size)]), t => write(offset, ParseHex(t, size)));
        if (stored)
        {
            void Index(string label, int low, int high, int mask)
            {
                int index = record[low] + ((record[high] & mask) << 8);
                string kind = low switch { 0 => "Species", 1 => "Item", _ => "Move" };
                Section(low < 2 ? "Main" : "Attacks");
                Choice(label, kind, index, value =>
                {
                    write(low, [(byte)value]);
                    record[high] = (byte)((record[high] & ~mask) | (value >> 8));
                    write(high, [record[high]]);
                }, low != 0);
            }
            Index("Species", 0, 33, 255);
            Index("Held item", 1, 34, 255);
            for (int i = 0; i < 4; i++)
                Index($"Move {i + 1}", 2 + i, 23 + i, 63);
        }
        Section("OT/Misc");
        Num("Original trainer ID", 6, 2, 65535);
        Section("Main");
        Num("Experience", 8, 3, 0xFFFFFF);
        Section("Stats");
        string[] statNames = ["HP", "Atk", "Def", "Spe", "SpA", "SpD"];
        for (int i = 0; i < statNames.Length; i++)
            Num(statNames[i] + " EV", 11 + i, 1, 255);
        var iv = record[17..21];
        int[] ivs = [((iv[2] & 96) >> 2) | (iv[3] >> 5), iv[0] & 31, iv[1] & 31,
            ((iv[0] & 96) >> 2) | (iv[1] >> 5), iv[2] & 31, iv[3] & 31];
        for (int i = 0; i < ivs.Length; i++)
        {
            int stat = i;
            Number(statNames[i] + " IV", [(byte)ivs[i]], 31, b =>
            {
                ivs[stat] = b[0];
                write(17, [(byte)((iv[0] & 128) | ivs[1] | ((ivs[3] << 2) & 96)), (byte)(ivs[2] | (ivs[3] << 5)),
                    (byte)((iv[2] & 128) | ivs[4] | ((ivs[0] << 2) & 96)), (byte)(ivs[5] | (ivs[0] << 5))]);
            });
        }
        void Bits(string label, int offset, int shift, int mask, int max)
        {
            int current = (record[offset] >> shift) & mask;
            Number(label, [(byte)current], max, bytes =>
            {
                byte value = (byte)((record[offset] & ~(mask << shift)) | (bytes[0] << shift));
                write(offset, [value]);
                record[offset] = value;
            });
        }
        Section("Main");
        Pick("Nature", Enum.GetNames<NatureName>(), record[21] & 31, i =>
        {
            record[21] = (byte)((record[21] & 224) | i);
            write(21, [record[21]]);
        });
        Pick("Ability slot", ["First", "Second", "Hidden", "Second (legacy)"], (record[21] >> 5) & 3, i =>
        {
            record[21] = (byte)((record[21] & ~96) | (i << 5));
            write(21, [record[21]]);
        });
        Bits("Shiny", 21, 7, 1, 1);
        Bits("Form", 22, 0, 31, 31);
        Bits("Pink", 22, 5, 1, 1);
        Bits("Egg", 22, 6, 1, 1);
        Bits("Female", 22, 7, 1, 1);
        Section("Attacks");
        if (stored)
            for (int i = 0; i < 4; i++)
                Bits($"Move {i + 1} PP Ups", 23 + i, 6, 3, 3);
        if (!stored) Bytes("PP and PP Ups", 23, 4);
        Section("Main");
        Num("Happiness", 27, 1, 255);
        Section("OT/Misc");
        Bytes("Pokérus", 28, 1);
        Bytes("Caught data", 29, 3);
        Section("Main");
        Num("Level", 32, 1, 100);
        if (stored) return;
        Section("Stats");
        Bytes("Status", 33, 1);
        string[] stats = ["Current HP", "Maximum HP", "Attack", "Defense", "Speed", "Special attack", "Special defense"];
        for (int i = 0; i < stats.Length; i++)
            Num(stats[i], 35 + 2 * i, 2, 65535);
    }
}
