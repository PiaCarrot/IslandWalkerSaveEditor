using System;
using System.Text;

namespace PKHeX.WinForms;

internal static class IslandWalkerText
{
    // Single-character entries in the IslandWalker English name character map.
    private const string Characters =
        "\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0" +
        "\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0⁂" +
        "\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0#\0\0\0\0\0\0\0\0\0\0\0" +
        "\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0◀\0\0\0\0_\0\0\0\0\0\0\0\0 " +
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ():;[]" +
        "abcdefghijklmnopqrstuvwxyz┌─┐│└┘" +
        "↑↓№\0\0☆★\0\0\0\0\0\0\0′″\0\0\0\0\0\0\0■▲☎\0\0\0“”←" +
        "'\0\0-\0\0?!.&é→▷▶▼♂¥×…/,♀0123456789";

    public static string Decode(ReadOnlySpan<byte> data)
    {
        var result = new StringBuilder(data.Length);
        foreach (byte b in data)
        {
            if (b is 0 or 0x50) break;
            char c = Characters[b];
            result.Append(c == '\0' ? '�' : c);
        }
        return result.ToString();
    }

    public static void Encode(Span<byte> data, string text, int maximum)
    {
        if (text.Length > maximum) throw new FormatException($"Enter at most {maximum} characters.");
        data.Fill(0x50);
        for (int i = 0; i < text.Length; i++)
        {
            int code = Characters.IndexOf(text[i]);
            if (code <= 0) throw new FormatException($"IslandWalker cannot encode {text[i]}.");
            data[i] = (byte)code;
        }
    }
}
