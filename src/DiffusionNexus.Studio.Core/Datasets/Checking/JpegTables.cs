namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>The quality a JPEG was saved with, worked out from the table in the file: what most programs use is the standard's table, multiplied (#139).</summary>
public static class JpegTables
{
    // Annex K of the standard, in the order of the file.
    private static readonly byte[] Standard =
    [
        16, 11, 12, 14, 12, 10, 16, 14, 13, 14, 18, 17, 16, 19, 24, 40, 26, 24, 22, 22, 24, 49, 35, 37, 29, 40, 58, 51, 61, 60, 57, 51,
        56, 55, 64, 72, 92, 78, 64, 68, 87, 69, 55, 56, 80, 109, 81, 87, 95, 98, 103, 104, 103, 62, 77, 113, 121, 112, 100, 120, 92, 101, 103, 99
    ];

    /// <returns>1 to 100, or null: no JPEG, or nothing to be read from it.</returns>
    public static int? QualityOf(ReadOnlySpan<byte> file)
    {
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8) return null;

        // Each part of the head: FF, its kind, its length.
        for (var at = 2; at + 4 <= file.Length && file[at] == 0xFF;)
        {
            var kind = file[at + 1];
            if (kind == 0xFF)
            {
                at++;
                continue;
            }

            // The picture itself begins, or it ends.
            if (kind is 0xDA or 0xD9) return null;

            var end = at + 2 + (file[at + 2] << 8 | file[at + 3]);
            if (end <= at + 3 || end > file.Length) return null;
            if (kind == 0xDB && Of(file[(at + 4)..end]) is { } quality) return quality;
            at = end;
        }

        return null;
    }

    // Several tables may be in one part. Number 0 is the one for the light and dark.
    private static int? Of(ReadOnlySpan<byte> tables)
    {
        while (tables.Length > 0)
        {
            var isWide = tables[0] >> 4 != 0;
            var length = 1 + (isWide ? 128 : 64);
            if (tables.Length < length) return null;
            if ((tables[0] & 15) == 0) return Quality(tables[1..length], isWide);
            tables = tables[length..];
        }

        return null;
    }

    private static int Quality(ReadOnlySpan<byte> table, bool isWide)
    {
        double sum = 0, standard = 0;
        for (var i = 0; i < 64; i++)
        {
            var value = isWide ? table[2 * i] << 8 | table[2 * i + 1] : table[i];

            // What was cut to the least or the most says nothing about the factor.
            if (value is <= 1 or >= 255) continue;
            sum += value;
            standard += Standard[i];
        }

        if (standard == 0) return table[^1] <= 1 ? 100 : 1;

        var factor = 100 * sum / standard;
        return (int)Math.Clamp(Math.Round(factor <= 100 ? (200 - factor) / 2 : 5000 / factor), 1, 100);
    }
}
