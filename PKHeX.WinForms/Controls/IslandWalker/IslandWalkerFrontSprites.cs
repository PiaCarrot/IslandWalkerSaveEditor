using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;

namespace PKHeX.WinForms;

internal static class IslandWalkerFrontSprites
{
    private sealed record Frame(int Width, ushort[] Colors, byte[] Pixels);
    private static readonly Dictionary<(int Species, int Form, bool Egg), Frame> Frames = [];
    private static readonly Dictionary<(Frame Frame, bool Shiny, bool Pink), Bitmap> Cache = [];
    private static readonly ushort[] PinkColors;

    static IslandWalkerFrontSprites()
    {
        using var resource = typeof(IslandWalkerFrontSprites).Assembly.GetManifestResourceStream("IslandWalkerFrontSprites.gz")!;
        using var zip = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new BinaryReader(zip);
        PinkColors = ReadColors(reader);
        int count = reader.ReadUInt16();
        for (int i = 0; i < count; i++)
        {
            int species = reader.ReadUInt16(), form = reader.ReadByte();
            bool egg = reader.ReadBoolean();
            int width = reader.ReadByte();
            var colors = ReadColors(reader);
            var pixels = reader.ReadBytes(width * width);
            if (pixels.Length != width * width) throw new EndOfStreamException();
            Frames.Add((species, form, egg), new Frame(width, colors, pixels));
        }
    }

    private static ushort[] ReadColors(BinaryReader reader) =>
        [reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16()];

    public static Bitmap? Get(int species, byte personality, byte flags)
    {
        int form = flags & 31;
        bool egg = (flags & 64) != 0, pink = (flags & 32) != 0, shiny = (personality & 128) != 0;
        if (!Frames.TryGetValue((species, form, egg), out var frame) &&
            !Frames.TryGetValue((species, 0, egg), out frame))
        {
            if (!egg) return null;
            frame = Frames[(0, 0, true)];
        }
        var key = (frame, shiny, pink);
        if (Cache.TryGetValue(key, out var image)) return image;
        var colors = pink ? PinkColors : frame.Colors;
        int start = shiny ? 2 : 0;
        Color[] palette = [Color.White, Decode(colors[start]), Decode(colors[start + 1]), Color.Black, Color.Transparent];
        image = new Bitmap(frame.Width, frame.Width);
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                image.SetPixel(x, y, palette[frame.Pixels[y * frame.Width + x]]);
        return Cache[key] = image;
    }

    private static Color Decode(ushort value)
    {
        static int Channel(int v) => (v & 31) * 255 / 31;
        return Color.FromArgb(Channel(value), Channel(value >> 5), Channel(value >> 10));
    }
}
