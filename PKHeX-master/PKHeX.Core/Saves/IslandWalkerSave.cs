using System;
using System.Buffers.Binary;
using System.IO;

namespace PKHeX.Core;

/// <summary>IslandWalker MBC30 SRAM, signature 101/129, 30-box layout.</summary>
public sealed class IslandWalkerSave
{
    public const int Game = 0x2009, GameEnd = 0x2BAA, Party = 0x2750;
    public const int Inventory = 0xA8DC, InventoryLength = 0x6DC;
    public const int Boxes = 0x85DC, BoxLength = 50, RecordLength = 52;
    private const int BackupGame = 0x1309, BackupInventory = 0xAFBA;
    private readonly byte[] data;
    public ReadOnlySpan<byte> Read(int offset, int length) => data.AsSpan(offset, length);

    public static bool IsRecognized(ReadOnlySpan<byte> data) => data.Length == 0x10000 &&
        ((data[Game - 1] == 101 && data[GameEnd + 2] == 129) ||
         (data[BackupGame - 1] == 101 && data[BackupGame + GameEnd - Game + 2] == 129));

    public IslandWalkerSave(ReadOnlySpan<byte> input)
    {
        if (!IsRecognized(input))
            throw new InvalidDataException("Unsupported IslandWalker save layout.");
        data = input.ToArray();
        if (data[0x8BB8] == 1 || !ValidCopy(Game, Inventory) || !ValidCopy(BackupGame, BackupInventory))
            throw new InvalidDataException("This save is interrupted or has a damaged copy. Load it in IslandWalker and save again before editing.");
    }

    private bool ValidCopy(int game, int inventory)
    {
        int end = game + GameEnd - Game;
        int bagSum = Sum(Read(inventory, InventoryLength));
        int moves = game == Game ? 0xD00 : 0xF00;
        int sprites = game == Game ? 0x3D60 : 0x1EB0;
        int tables = Sum(Read(moves, 512));
        if (data[game + 0x6E7] != 0) // wSpriteIndexVersion
            tables += Sum(Read(sprites, 256));
        return data[game - 1] == 101 && data[end + 2] == 129 && data[game + Party - Game] <= 6 &&
            (ushort)tables == BinaryPrimitives.ReadUInt16LittleEndian(Read(end - 2, 2)) &&
            bagSum == BinaryPrimitives.ReadUInt16LittleEndian(Read(inventory + InventoryLength, 2)) &&
            (ushort)(Sum(Read(game, end - game)) + bagSum) == BinaryPrimitives.ReadUInt16LittleEndian(Read(end, 2));
    }

    private static ushort Sum(ReadOnlySpan<byte> bytes)
    {
        int sum = 0;
        foreach (byte value in bytes)
            sum += value;
        return (ushort)sum;
    }

    public void SetGame(int offset, ReadOnlySpan<byte> value)
    {
        value.CopyTo(data.AsSpan(Game, GameEnd - Game).Slice(offset - Game, value.Length));
        value.CopyTo(data.AsSpan(BackupGame + offset - Game));
    }

    public int PartyCount => data[Party];

    public void SetPartyEgg(int slot, bool egg)
    {
        foreach (int party in new[] { Party, BackupGame + Party - Game })
        {
            int mon = party + 8 + slot * 49;
            data[mon + 22] = (byte)((data[mon + 22] & ~64) | (egg ? 64 : 0));
            data[party + 1 + slot] = egg ? (byte)0xFD : data[mon];
        }
    }

    public void AppendPartyMember(ushort species, ReadOnlySpan<byte> nickname)
    {
        int slot = PartyCount;
        if (slot >= 6 || species == 0 || nickname.Length != 11)
            throw new ArgumentException("Invalid party member.");
        // Resolve both tables before mutating the count or the new slot.
        SetPartyIndex(slot, 0, species);
        var mon = new byte[49];
        mon[32] = 1;
        for (int stat = 36; stat < mon.Length; stat += 2)
            mon[stat] = 1;
        int offset = Party + 8 + slot * mon.Length;
        SetGame(offset + 1, mon.AsSpan(1));
        SetGame(offset + 6, Read(Game, 2));
        SetGame(Party + 0x12E + slot * 11, Read(Game + 2, 11));
        SetGame(Party + 0x170 + slot * 11, nickname);
        data[Party + slot + 1] = data[offset];
        data[BackupGame + Party - Game + slot + 1] = data[BackupGame + offset - Game];
        SetGame(Party + slot + 2, [255]);
        SetGame(Party, [(byte)(slot + 1)]);
        ClearPartyMail(slot);
    }

    public void RemoveLastPartyMember() => RemovePartyMember(PartyCount - 1);

    public void RemovePartyMember(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)PartyCount);
        Remove(Party, 0x600);
        Remove(BackupGame + Party - Game, 0x71A);

        void Remove(int party, int mail)
        {
            int count = data[party];
            if (slot >= count) return;
            Shift(party + 1, 1, 0xFF);
            Shift(party + 8, 49, 0);
            Shift(party + 0x12E, 11, 0x50);
            Shift(party + 0x170, 11, 0x50);
            Shift(mail, 47, 0);
            data[party] = (byte)(count - 1);

            void Shift(int start, int length, byte padding)
            {
                int offset = start + slot * length;
                int remaining = (count - slot - 1) * length;
                data.AsSpan(offset + length, remaining).CopyTo(data.AsSpan(offset));
                data.AsSpan(offset + remaining, length).Fill(padding);
            }
        }
    }

    // IslandWalker's existing IWPK v2 exchange format includes the party-only battle stats.
    public byte[] ExportPartyMember(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)PartyCount);
        var result = new byte[81];
        "IWPK"u8.CopyTo(result);
        result[4] = 2;
        result[5] = 11;
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(6), 49);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(8), GetPartyIndex(slot, 0));
        Read(Party + 8 + slot * 49, 49).CopyTo(result.AsSpan(10));
        Read(Party + 0x170 + slot * 11, 11).CopyTo(result.AsSpan(59));
        Read(Party + 0x12E + slot * 11, 11).CopyTo(result.AsSpan(70));
        return result;
    }

    // The game's boxed record stores stable species, move, and item IDs in 52 bytes.
    public byte[] ExportBoxMember(int box, int slot)
    {
        var record = GetRecord(box, slot);
        if (record.Length == 0) throw new InvalidDataException("Select an occupied PC slot.");
        return SealRecord(record);
    }

    public byte[] ExportPartyAsBoxMember(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)PartyCount);
        var record = new byte[RecordLength];
        Read(Party + 8 + 49 * slot, 33).CopyTo(record);
        for (int field = 0; field < 6; field++)
        {
            ushort index = GetPartyIndex(slot, field);
            record[field] = (byte)index;
            if (field < 2) record[33 + field] = (byte)(index >> 8);
            else
            {
                int pp = 23 + field - 2;
                record[pp] = (byte)((record[pp] & 0xC0) | ((index >> 8) & 63));
            }
        }
        if (data[Party + 1 + slot] == 0xFD) record[22] |= 64;
        Read(Party + 0x170 + slot * 11, 10).CopyTo(record.AsSpan(35));
        Read(Party + 0x12E + slot * 11, 7).CopyTo(record.AsSpan(45));
        for (int i = 35; i < RecordLength; i++)
            record[i] = record[i] switch { 0x7F => 0x46, 0x50 => 0x47, 0 => 0x48, var b => (byte)(b & 127) };
        return SealRecord(record);
    }

    public void ImportBoxMember(int box, int slot, ReadOnlySpan<byte> file)
    {
        if (file.Length != RecordLength || !file.SequenceEqual(SealRecord(file)))
            throw new InvalidDataException("Invalid IslandWalker boxed record or Pokémon checksum.");
        ValidateImportedSpecies(file[0] | file[33] << 8);
        SetRecord(box, slot, file);
    }

    public void ImportPartyMember(int slot, ReadOnlySpan<byte> file, IslandWalkerSave? source = null)
    {
        if ((uint)slot >= 6 || slot > PartyCount)
            throw new ArgumentOutOfRangeException(nameof(slot));
        if (file.Length != 81 || !file[..4].SequenceEqual("IWPK"u8) || file[4] != 2 ||
            file[5] != 11 || BinaryPrimitives.ReadUInt16LittleEndian(file[6..]) != 49)
            throw new InvalidDataException("Expected an IslandWalker IWPK v2 party Pokémon.");
        ushort species = BinaryPrimitives.ReadUInt16LittleEndian(file[8..]);
        ValidateImportedSpecies(species);
        var mon = file.Slice(10, 49);
        source ??= this;
        // IWPK v2 stores move and held-item table slots local to the originating save.
        // Resolve every reference before touching the destination, including on replacement.
        Span<ushort> indexes = stackalloc ushort[6];
        indexes[0] = species;
        for (int i = 1; i < indexes.Length; i++)
        {
            indexes[i] = source.ResolvePartyId(i, mon[i]);
            if (mon[i] != 0 && indexes[i] == 0)
                throw new InvalidDataException("An item or move ID is missing from the source save. Choose the save that exported this Pokémon.");
        }

        var staged = new IslandWalkerSave(Export());
        if (slot == staged.PartyCount)
        {
            staged.SetGame(Party, [(byte)(slot + 1)]);
            staged.SetGame(Party + slot + 2, [255]);
        }
        staged.SetGame(Party + 8 + slot * 49 + 6, mon[6..]);
        for (int i = 0; i < indexes.Length; i++)
            staged.SetPartyIndex(slot, i, indexes[i]);
        staged.SetPartyEgg(slot, (mon[22] & 64) != 0);
        staged.SetGame(Party + 0x170 + slot * 11, file.Slice(59, 11));
        staged.SetGame(Party + 0x12E + slot * 11, file.Slice(70, 11));
        staged.ClearPartyMail(slot);
        staged.data.CopyTo(data, 0);
    }

    private static void ValidateImportedSpecies(int species)
    {
        if (species is < 1 or > 552) throw new InvalidDataException("Unknown IslandWalker species index.");
    }

    private void ClearPartyMail(int slot)
    {
        const int length = 47;
        data.AsSpan(0x600 + length * slot, length).Clear();
        data.AsSpan(0x71A + length * slot, length).Clear();
    }

    private static (int Table, int Backup, int Entries) PartyTable(int field) => field switch
    {
        0 => (0x2AA8, 0x1DA8, 100),
        1 => (0x1100, 0x1200, 100),
        >= 2 and <= 5 => (0xD00, 0xF00, 230),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    public ushort GetPartyIndex(int slot, int field)
        => ResolvePartyId(field, data[Party + 8 + slot * 49 + field]);

    private ushort ResolvePartyId(int field, byte id)
    {
        var (table, _, entries) = PartyTable(field);
        if (id == 0) return 0;
        if (id > entries) return (ushort)(0xFF00 | id);
        return BinaryPrimitives.ReadUInt16LittleEndian(Read(table + id * 2, 2));
    }

    public void SetPartyIndex(int slot, int field, ushort index)
    {
        var (table, backup, entries) = PartyTable(field);
        int primaryId = Find(table);
        int backupId = Find(backup);
        Apply(table, primaryId, Game);
        Apply(backup, backupId, BackupGame);

        int Find(int start)
        {
            if (index == 0) return 0;
            int free = 0;
            for (int id = 1; id <= entries; id++)
            {
                ushort current = BinaryPrimitives.ReadUInt16LittleEndian(Read(start + 2 * id, 2));
                if (current == index) return id;
                if (free == 0 && current == 0) free = id;
            }
            return free != 0 ? free : throw new InvalidDataException("The conversion table is full.");
        }

        void Apply(int start, int id, int game)
        {
            if (id != 0 && BinaryPrimitives.ReadUInt16LittleEndian(Read(start + 2 * id, 2)) == 0)
            {
                data[start]++;
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(start + 2 * id), index);
                // The conversion checksum includes move table bytes and the sprite checksum.
                // Item IDs live in a separate table. Species IDs are within the core save.
                if (field >= 2)
                {
                    var checksum = data.AsSpan(game + GameEnd - Game - 2, 2);
                    int delta = 1 + (index & 255) + (index >> 8);
                    BinaryPrimitives.WriteUInt16LittleEndian(checksum, (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(checksum) + delta));
                }
            }
            int party = game + Party - Game;
            data[party + 8 + slot * 49 + field] = (byte)id;
            if (field == 0 && data[party + 1 + slot] != 0xFD)
                data[party + 1 + slot] = (byte)id;
        }
    }

    public void SetInventory(int relative, ReadOnlySpan<byte> value)
    {
        value.CopyTo(data.AsSpan(Inventory, InventoryLength).Slice(relative, value.Length));
        value.CopyTo(data.AsSpan(BackupInventory + relative));
        value.CopyTo(data.AsSpan(0xA200 + relative));
    }

    public void SetBoxMetadata(int relative, ReadOnlySpan<byte> value)
    {
        value.CopyTo(data.AsSpan(Boxes, 30 * BoxLength).Slice(relative, value.Length));
        value.CopyTo(data.AsSpan(0x8000 + relative));
    }

    private static int Slot(int box, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)box, 30u);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, 20u);
        return box * BoxLength + slot;
    }
    private static int RecordOffset(int bank, int record) =>
        (bank switch { 1 => 0x4000, 2 => 0x6000, 3 => 0xC000, 4 => 0xE000, _ => throw new InvalidDataException("Invalid PC database number.") }) + (record - 1) * RecordLength;

    public byte[] GetRecord(int box, int slot)
    {
        int pointer = Boxes + Slot(box, slot);
        int record = data[pointer];
        if (record == 0)
            return [];
        if (record > 157)
            throw new InvalidDataException("Invalid PC record number.");
        var bytes = Read(RecordOffset(data[pointer + 20], record), RecordLength).ToArray();
        if (!bytes.AsSpan().SequenceEqual(SealRecord(bytes)))
            throw new InvalidDataException($"Box {box + 1}, slot {slot + 1} has an invalid Pokémon checksum.");
        for (int i = 35; i < bytes.Length; i++)
            bytes[i] &= 127;
        return bytes;
    }

    private static byte[] SealRecord(ReadOnlySpan<byte> record)
    {
        var result = record.ToArray();
        int sum = 127;
        for (int i = 0; i < result.Length; i++)
        {
            if (i >= 35)
                result[i] &= 127;
            sum += result[i] * (i + (i < 35 ? 1 : 2));
        }
        for (int i = 35; i < 51; i++)
            result[i] |= (byte)(((sum >> (50 - i)) & 1) << 7);
        return result;
    }

    public void SetRecord(int box, int slot, ReadOnlySpan<byte> record)
    {
        int pointer = Slot(box, slot);
        if (record.Length == 0)
        {
            SetBoxMetadata(pointer, [0]);
            SetBoxMetadata(pointer + 20, [0]);
            return;
        }
        if (record.Length != RecordLength)
            throw new ArgumentException("A stored Pokémon requires 52 bytes.");
        // Allocate from the records unreferenced by either metadata image.
        var used = new bool[5, 158];
        foreach (int image in new[] { 0x8000, Boxes })
        {
            for (int b = 0; b < 30; b++)
            {
                for (int s = 0; s < 20; s++)
                {
                    int p = image + Slot(b, s);
                    if (data[p] == 0) continue;
                    if (data[p] > 157 || data[p + 20] is < 1 or > 4)
                        throw new InvalidDataException("Invalid PC slot pointer.");
                    used[data[p + 20], data[p]] = true;
                }
            }
        }
        for (byte bank = 1; bank <= 4; bank++)
        {
            for (byte index = 1; index <= 157; index++)
            {
                if (used[bank, index]) continue;
                SealRecord(record).CopyTo(data, RecordOffset(bank, index));
                SetBoxMetadata(pointer, [index]);
                SetBoxMetadata(pointer + 20, [bank]);
                return;
            }
        }
        throw new InvalidDataException("PC storage is full.");
    }

    public byte[] Export()
    {
        var result = (byte[])data.Clone();
        Finish(Game, Inventory, 0x8D00);
        Finish(BackupGame, BackupInventory, 0x8D5A);
        return result;

        void Finish(int game, int inventory, int roamer)
        {
            ushort bag = Sum(result.AsSpan(inventory, InventoryLength));
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(inventory + InventoryLength), bag);
            ushort checksum = (ushort)(Sum(result.AsSpan(game, GameEnd - Game)) + bag);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(game + GameEnd - Game), checksum);
            if (result[roamer] == 'R' && result[roamer + 1] == 'M')
                BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(roamer + 3), checksum);
        }
    }
}
