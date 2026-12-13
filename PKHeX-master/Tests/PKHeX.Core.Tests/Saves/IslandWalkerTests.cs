using System;
using System.IO;
using Xunit;
using static System.Buffers.Binary.BinaryPrimitives;

namespace PKHeX.Core.Tests.Saves;

public static class IslandWalkerTests
{
    private static byte[] EmptySave()
    {
        var data = new byte[0x10000];
        data[0x1308] = data[0x2008] = 101;
        data[0x1EAC] = data[0x2BAC] = 129;
        return data;
    }

    [Fact]
    public static void SaveRoundTripPreservesUnrelatedBytesAndSealsBothCopies()
    {
        var input = EmptySave();
        input[0xFFFF] = 0xA5;
        var save = Assert.IsType<IslandWalkerSave>(FileUtil.GetSupportedFile(input, ".sav"));
        Assert.Equal(input, save.Export());
        save.SetGame(IslandWalkerSave.Game, [0x12, 0x34]);
        save.SetInventory(0, [1, 0, 2, 9, 255]);
        var output = save.Export();
        Assert.Equal(0xA5, output[0xFFFF]);
        Assert.Equal(0, input[IslandWalkerSave.Game]);
        foreach (int offset in new[] { 0xAFB8, 0xB696 })
            Assert.Equal(267, ReadUInt16LittleEndian(output.AsSpan(offset)));
        foreach (int offset in new[] { 0x2BAA, 0x1EAA })
            Assert.Equal(337, ReadUInt16LittleEndian(output.AsSpan(offset)));
        output[0xA8DF] ^= 1;
        Assert.Throws<InvalidDataException>(() => new IslandWalkerSave(output));
    }

    [Fact]
    public static void PartyIndexesSurviveReloadAndEggSpeciesStaysSynchronized()
    {
        var save = new IslandWalkerSave(EmptySave());
        save.AppendPartyMember(345, new byte[11]);
        save.AppendPartyMember(346, new byte[11]);
        save.SetPartyIndex(0, 1, 512);
        save.SetPartyIndex(0, 2, 400);
        save.SetPartyEgg(0, true);
        save.SetPartyIndex(0, 0, 347);
        save.RemoveLastPartyMember();
        var output = save.Export();
        Assert.Equal(0xFD, output[IslandWalkerSave.Party + 1]);
        Assert.Equal(0xFF, output[IslandWalkerSave.Party + 2]);
        var loaded = new IslandWalkerSave(output);
        Assert.Equal(1, loaded.PartyCount);
        Assert.Equal(347, loaded.GetPartyIndex(0, 0));
        Assert.Equal(512, loaded.GetPartyIndex(0, 1));
        Assert.Equal(400, loaded.GetPartyIndex(0, 2));
    }

    [Fact]
    public static void DeleteMiddlePartyMemberShiftsNamesIndexesAndBothMailCopies()
    {
        var original = EmptySave();
        var save = new IslandWalkerSave(original);
        for (ushort i = 1; i <= 3; i++)
        {
            var name = new byte[11];
            name[0] = (byte)(0x80 + i);
            save.AppendPartyMember(i, name);
        }
        var bytes = save.Export();
        bytes[0x600 + 2 * 47] = bytes[0x71A + 2 * 47] = 123;
        save = new IslandWalkerSave(bytes);
        var before = save.ExportPartyMember(2);
        save.RemovePartyMember(1);
        var loaded = new IslandWalkerSave(save.Export());
        Assert.Equal(before, loaded.ExportPartyMember(1));
        Assert.Equal(3, loaded.GetPartyIndex(1, 0));
        Assert.Equal(2, loaded.PartyCount);
        Assert.Equal(123, loaded.Read(0x600 + 47, 1)[0]);
        Assert.Equal(123, loaded.Read(0x71A + 47, 1)[0]);
        Assert.Equal(0xFF, loaded.Read(IslandWalkerSave.Party + 3, 1)[0]);
        loaded.RemovePartyMember(0);
        loaded.RemovePartyMember(0);
        Assert.Equal(0, new IslandWalkerSave(loaded.Export()).PartyCount);
    }

    [Fact]
    public static void IndividualExportsPreserveStableIndicesAndPartyData()
    {
        var save = new IslandWalkerSave(EmptySave());
        save.AppendPartyMember(481, [0x80,0x7F,0x81,0x50,0x50,0x50,0x50,0x50,0x50,0x50,0x50]);
        save.SetPartyIndex(0, 1, 512);
        save.SetPartyIndex(0, 2, 400);
        save.SetPartyEgg(0, true);
        var pkm = save.ExportPartyMember(0);
        Assert.Equal("IWPK"u8.ToArray(), pkm[..4]);
        Assert.Equal(481, ReadUInt16LittleEndian(pkm.AsSpan(8)));
        Assert.Equal(81, pkm.Length);
        var record = save.ExportPartyAsBoxMember(0);
        save.SetRecord(29, 19, record);
        Assert.Equal(record, save.ExportBoxMember(29, 19));
        var raw = save.GetRecord(29, 19);
        Assert.Equal(481, raw[0] | raw[33] << 8);
        Assert.Equal(512, raw[1] | raw[34] << 8);
        Assert.Equal(400, raw[2] | (raw[23] & 63) << 8);
        Assert.Equal(0x46, raw[36]);
        Assert.NotEqual(0, raw[22] & 64);
    }

    [Fact]
    public static void IndividualImportsRestorePartyAndBoxAcrossSaves()
    {
        var source = new IslandWalkerSave(EmptySave());
        source.AppendPartyMember(481, new byte[11]);
        source.SetPartyIndex(0, 1, 512);
        source.SetPartyIndex(0, 2, 400);
        source.SetPartyEgg(0, true);
        var target = new IslandWalkerSave(EmptySave());
        target.AppendPartyMember(25, new byte[11]);
        target.SetPartyIndex(0, 2, 42);
        var party = source.ExportPartyMember(0);
        var box = source.ExportPartyAsBoxMember(0);
        target.ImportPartyMember(1, party, source);
        target.ImportBoxMember(2, 3, box);
        var loaded = new IslandWalkerSave(target.Export());
        Assert.Equal(2, loaded.PartyCount);
        Assert.Equal(box, loaded.ExportPartyAsBoxMember(1));
        Assert.Equal(box, loaded.ExportBoxMember(2, 3));
        Assert.Equal(42, loaded.GetPartyIndex(0, 2));
        loaded.ImportPartyMember(0, party, source);
        Assert.Equal(box, loaded.ExportPartyAsBoxMember(0));
        box[5] ^= 1;
        Assert.Throws<InvalidDataException>(() => loaded.ImportBoxMember(2, 3, box));
        Assert.Equal(target.ExportBoxMember(2, 3), loaded.ExportBoxMember(2, 3));
    }

    [Fact]
    public static void BoxPointersAndEmbeddedChecksumSurviveReload()
    {
        var save = new IslandWalkerSave(EmptySave());
        var mon = new byte[52];
        mon[0] = 17;
        mon[33] = 1;
        mon[32] = 50;
        mon.AsSpan(35).Fill(0x47);
        save.SetRecord(29, 19, mon);
        var output = save.Export();
        const int slot = 29 * 50 + 19;
        Assert.Equal(1, output[0x8000 + slot]);
        Assert.Equal(1, output[0x85DC + slot + 20]);
        Assert.Equal(mon, new IslandWalkerSave(output).GetRecord(29, 19));
        output[0x4000] ^= 1;
        Assert.Throws<InvalidDataException>(() => new IslandWalkerSave(output).GetRecord(29, 19));
        save.SetRecord(29, 19, []);
        Assert.Empty(new IslandWalkerSave(save.Export()).GetRecord(29, 19));
    }
}
