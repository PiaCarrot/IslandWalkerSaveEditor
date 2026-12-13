using System.IO;

namespace PKHeX.WinForms;

internal static class IslandWalkerLearnsets
{
    private static readonly int Count, Stride;
    private static readonly byte[] Data;
    static IslandWalkerLearnsets()
    {
        using var stream = typeof(IslandWalkerLearnsets).Assembly.GetManifestResourceStream("IslandWalkerLearnsets.bin")!;
        using var reader = new BinaryReader(stream);
        Count = reader.ReadUInt16();
        Stride = reader.ReadUInt16();
        Data = reader.ReadBytes(Count * Stride);
        if (Data.Length != Count * Stride) throw new EndOfStreamException();
    }

    public static bool Contains(int species, int move) => move == 0 ||
        ((uint)species < Count && (uint)move < Stride * 8 && (Data[species * Stride + move / 8] & (1 << (move % 8))) != 0);
}
