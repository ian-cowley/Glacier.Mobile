namespace Glacier.Mobile.Tests;

using System;
using System.IO;
using System.Text;
using Glacier.Mobile.Core;
using Glacier.Mobile.Interop;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Xunit;

public sealed class UiChromeAndResourceAuditTests
{
    private static readonly string[] ForbiddenPlaceholders =
    [
        "TO" + "DO",
        "TB" + "D",
        "Place" + "holder",
        "???"
    ];

    private static readonly string[] MojibakeMarkers =
    [
        "\uFFFD",
        "\u00C3\u00A9",
        "\u00C3\u00A2",
        "\u00E2\u20AC\u201D",
        "\u00E2\u20AC\u201C",
        "\u00E2\u20AC\u0153",
        "\u00C2\u00A0"
    ];

    [Fact]
    public void MobileSourceAndSampleFiles_ContainZeroPlaceholdersAndZeroMojibake()
    {
        string repoRoot = FindRepoRoot();
        string mobileRoot = Path.Combine(repoRoot, "Glacier.Mobile");

        int filesScanned = 0;
        foreach (string subDir in new[] { "src", "samples" })
        {
            string fullDir = Path.Combine(mobileRoot, subDir);
            if (!Directory.Exists(fullDir)) continue;

            foreach (string file in Directory.EnumerateFiles(fullDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                filesScanned++;
                string content = File.ReadAllText(file, Encoding.UTF8);

                foreach (string marker in ForbiddenPlaceholders)
                {
                    Assert.DoesNotContain(marker, content, StringComparison.Ordinal);
                }

                foreach (string mojibake in MojibakeMarkers)
                {
                    Assert.DoesNotContain(mojibake, content, StringComparison.Ordinal);
                }
            }
        }

        Assert.True(filesScanned > 10, $"Expected >10 Mobile source files, scanned {filesScanned}.");
    }

    [Fact]
    public void MobileDefaultChromeControls_HaveCleanStringsAndRenderWithoutEmptyFrame()
    {
        var header = new Header("Glacier Mobile");
        var label = new Label("120Hz Touch Pipeline");
        var button = new Button("Run Edge Model");
        using var telemetry = new TelemetryView();
        var screen = new Screen("Home")
        {
            Content = new Column(8f) { header, label, button, telemetry }
        };

        AssertCleanText(screen.Title);
        AssertCleanText(header.Text);
        AssertCleanText(label.Text);
        AssertCleanText(button.Text);

        using var compositor = new HeadlessCompositor((int)DisplayMetrics.DefaultPhone.Width, (int)DisplayMetrics.DefaultPhone.Height);
        compositor.BeginFrame();
        compositor.RenderTree(screen, DisplayMetrics.DefaultPhone.Width, DisplayMetrics.DefaultPhone.Height);
        compositor.EndFrame();

        byte[] png = compositor.EncodeToPng();
        Assert.True(png.Length > 100);
    }

    private static void AssertCleanText(string value)
    {
        Assert.False(string.IsNullOrWhiteSpace(value));
        foreach (string marker in ForbiddenPlaceholders)
        {
            Assert.DoesNotContain(marker, value, StringComparison.Ordinal);
        }
        foreach (string mojibake in MojibakeMarkers)
        {
            Assert.DoesNotContain(mojibake, value, StringComparison.Ordinal);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Glacier.Mobile")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing Glacier.Mobile.");
    }
}
