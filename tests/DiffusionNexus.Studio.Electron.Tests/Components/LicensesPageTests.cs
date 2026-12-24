using Bunit;
using DiffusionNexus.Studio.Electron.Components.Pages;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>
/// The third-party notices ship inside the app so the Licences page works offline. The text is the
/// generated THIRD-PARTY-NOTICES.txt at the repo root, embedded at build time.
/// </summary>
public class LicensesPageTests : BunitContext
{
    [Fact]
    public void The_embedded_notices_are_the_generated_file()
    {
        var text = ThirdPartyNotices.Load();

        text.Should().StartWith("=".PadRight(80, '='));
        text.Should().Contain("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION");
        text.Should().Contain("DiffusionNexus Studio by Into the Latent");
        text.Should().Contain("5. NODE.JS PACKAGES BUNDLED INTO THE APPLICATION");
        text.Should().EndWith("END OF THIRD-PARTY NOTICES");
    }

    [Fact]
    public void The_notices_name_the_setup_programs_components()
    {
        var text = ThirdPartyNotices.Load();

        text.Should().Contain("### NSIS - Zlib");
        text.Should().Contain("### 7-Zip nsis7z plugin - LGPL-2.1-only");
    }

    /// <summary>
    /// As the old app's test (#82): Microsoft spells the file ThirdPartyNotices.txt, and what is compiled into onnxruntime.dll is only named
    /// there. The package's own licence is a file too.
    /// </summary>
    [Fact]
    public void ONNX_Runtimes_licence_and_its_bundled_notice_travel_with_the_app()
    {
        var text = ThirdPartyNotices.Load();
        var runtime = Section(text, "### ONNX Runtime\n");
        var bundled = Section(text, "### Components named in ONNX Runtime's own notices");

        runtime.Should().Contain("Source: Microsoft.ML.OnnxRuntime ").And.Contain("Copyright (c) Microsoft Corporation").And.Contain("MIT License");
        Section(text, "### ONNX Runtime for .NET\n").Should().Contain("Source: Microsoft.ML.OnnxRuntime.Managed ").And.Contain("MIT License");
        bundled.Should().Contain("Mozilla Public License Version 2.0").And.Contain("protobuf").And.Contain("abseil-cpp");
        Section(text, "### Eigen, named in the notices of Microsoft.ML.OnnxRuntime - MPL-2.0\n").Should().Contain("Mozilla Public License Version 2.0");
    }

    private static string Section(string text, string heading)
    {
        text = text.Replace("\r\n", "\n");
        var start = text.IndexOf(heading, StringComparison.Ordinal);
        start.Should().BePositive(heading);
        var end = text.IndexOf("\n### ", start + heading.Length, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public void The_notices_are_read_once_not_on_every_render()
    {
        ReferenceEquals(ThirdPartyNotices.Load(), ThirdPartyNotices.Load()).Should().BeTrue();
    }

    [Fact]
    public void The_page_shows_the_notices()
    {
        var cut = Render<Licenses>();

        cut.Find("h1").TextContent.Should().Be("Third-party licences");
        cut.Find("pre.notices").TextContent.Should().Contain("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION");
    }
}
