using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>The quality a JPEG was saved with, from the tables in the file itself (#139).</summary>
public class JpegTablesTests
{
    // The luminance table of the JPEG standard (its annex K), in the file's zigzag order.
    private static readonly int[] Standard =
    [
        16, 11, 12, 14, 12, 10, 16, 14, 13, 14, 18, 17, 16, 19, 24, 40, 26, 24, 22, 22, 24, 49, 35, 37, 29, 40, 58, 51, 61, 60, 57, 51,
        56, 55, 64, 72, 92, 78, 64, 68, 87, 69, 55, 56, 80, 109, 81, 87, 95, 98, 103, 104, 103, 62, 77, 113, 121, 112, 100, 120, 92, 101, 103, 99
    ];

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(75)]
    [InlineData(90)]
    public void TheTables_SayTheQuality(int quality) => JpegTables.QualityOf(File(quality)).Should().BeInRange(quality - 2, quality + 2);

    [Fact]
    public void WhatIsNoJpeg_OrIsCutOff_HasNone()
    {
        JpegTables.QualityOf([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]).Should().BeNull();
        JpegTables.QualityOf([]).Should().BeNull();

        var whole = File(50);
        for (var length = 0; length < 70; length++) JpegTables.QualityOf(whole.AsSpan(0, length)).Should().BeNull();
    }

    private static byte[] File(int quality)
    {
        var scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        return
        [
            0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xDB, 0, 67, 0,
            .. Standard.Select(v => (byte)Math.Clamp((v * scale + 50) / 100, 1, 255)),
            0xFF, 0xDA, 0, 2
        ];
    }
}
