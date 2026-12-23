using System.Text;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The bytes of a copied file list (#79), against bytes written down by hand from Windows' documentation of <c>DROPFILES</c> and
/// <c>CF_HDROP</c>. <b>Nothing here touches the clipboard:</b> it belongs to whoever sits at this PC.
/// </summary>
public class WindowsFileClipboardTests
{
    /// <summary>The offset of the paths (20), the point (0, 0), "not in the window's frame", "the paths are UTF-16".</summary>
    private static readonly byte[] Header = [20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0];

    [Fact]
    public void OnePath_IsTheHeader_ThePath_AndTwoZeros() =>
        WindowsFileClipboard.DropFiles([@"C:\a b.png"]).Should().Equal(
        [
            .. Header,
            0x43, 0, 0x3A, 0, 0x5C, 0, // C : \
            0x61, 0, 0x20, 0, 0x62, 0, // a, a space, b
            0x2E, 0, 0x70, 0, 0x6E, 0, 0x67, 0, // .png
            0, 0, 0, 0
        ]);

    [Fact]
    public void SeveralPaths_KeepTheirOrder_AndEveryLetter() =>
        WindowsFileClipboard.DropFiles([@"D:\Bär.png", @"C:\é\日 🐱.jpg"]).Should().Equal(
        [
            .. Header,
            0x44, 0, 0x3A, 0, 0x5C, 0, 0x42, 0, 0xE4, 0, 0x72, 0, 0x2E, 0, 0x70, 0, 0x6E, 0, 0x67, 0, 0, 0, // ä is U+00E4
            0x43, 0, 0x3A, 0, 0x5C, 0, 0xE9, 0, 0x5C, 0, // é is U+00E9
            0xE5, 0x65, 0x20, 0, 0x3D, 0xD8, 0x31, 0xDC, // 日 is U+65E5; the cat is U+1F431, two code units
            0x2E, 0, 0x6A, 0, 0x70, 0, 0x67, 0, 0, 0,
            0, 0
        ]);

    // Explorer finds nothing behind a forward slash.
    [Fact]
    public void AForwardSlash_IsWrittenAsWindowsDoes() =>
        WindowsFileClipboard.DropFiles(["C:/g/a.png"]).Should().Equal(WindowsFileClipboard.DropFiles([@"C:\g\a.png"]));

    [Fact]
    public void ManyPaths_ReadBackAsTheyWere()
    {
        string[] paths = [.. Enumerable.Range(0, 3000).Select(i => $@"E:\a folder\pic {i}.png")];

        var block = WindowsFileClipboard.DropFiles(paths);

        Encoding.Unicode.GetString(block, 20, block.Length - 20).Should().Be(string.Join('\0', paths) + "\0\0");
    }

    // DROPEFFECT_COPY is 1; 2 would move the files.
    [Fact]
    public void TheEffect_IsACopy() => BitConverter.ToInt32(WindowsFileClipboard.CopyEffect()).Should().Be(1);

    // A build for Electron that runs without it (a check in a headless browser) must leave the clipboard of whoever sits at the PC alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FilesAreOnlyCopied_WhileStudioHasAWindow(bool hasWindow)
    {
        var calls = new List<IReadOnlyList<string>>();
        var clipboard = new ElectronClipboard(() => hasWindow, paths =>
        {
            calls.Add(paths);
            return Task.FromResult(true);
        });
        string[] files = [@"C:\a.png", @"C:\b.png"];

        (await clipboard.SetFilesAsync(files)).Should().Be(hasWindow);

        calls.Should().HaveCount(hasWindow ? 1 : 0);
        if (hasWindow) calls[0].Should().Equal(files);
    }

    [Fact]
    public async Task OutsideElectron_NothingIsCopied() => (await new NullClipboard().SetFilesAsync([@"C:\a.png"])).Should().BeFalse();
}
