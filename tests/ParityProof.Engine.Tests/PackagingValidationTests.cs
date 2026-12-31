using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class PackagingValidationTests
{
    private const string FLATPAK_APP_ID = "io.github.jav76.ParityProof";

    [Fact]
    public void WindowsWixPackagingFile_IsValidXmlAndContainsRequiredComponents()
    {
        string? repoRoot = FindRepositoryRoot();
        Assert.NotNull(repoRoot);

        string wixFilePath = Path.Combine(repoRoot, "packaging", "windows", "ParityProof.wxs");
        Assert.True(File.Exists(wixFilePath), $"WiX source file not found at: {wixFilePath}");

        XDocument doc = XDocument.Load(wixFilePath);
        Assert.NotNull(doc.Root);

        XNamespace ns = "http://wixtoolset.org/schemas/v4/wxs";
        XElement? package = doc.Root.Element(ns + "Package");
        Assert.NotNull(package);

        XElement? feature = package.Element(ns + "Feature");
        Assert.NotNull(feature);

        List<XElement> components = new(feature.Elements(ns + "Component"));
        Assert.True(components.Count >= 2, "Expected at least 2 Component declarations in MainFeature.");
    }

    [Fact]
    public void FlatpakMetainfo_NamesTheAppAndHasAReleaseToFillIn()
    {
        string? repoRoot = FindRepositoryRoot();
        Assert.NotNull(repoRoot);

        XElement? component = XDocument
            .Load(Path.Combine(repoRoot, "packaging", "linux", $"{FLATPAK_APP_ID}.metainfo.xml"))
            .Root;

        Assert.Equal(FLATPAK_APP_ID, component?.Element("id")?.Value);
        Assert.Equal($"{FLATPAK_APP_ID}.desktop", component?.Element("launchable")?.Value);
        Assert.Equal("@VERSION@", component?.Element("releases")?.Element("release")?.Attribute("version")?.Value);
    }

    [Fact]
    public void FlatpakRuntimeVersion_IsTheSameForSetupAndPackaging()
    {
        string? repoRoot = FindRepositoryRoot();
        Assert.NotNull(repoRoot);

        string setup = File.ReadAllText(Path.Combine(repoRoot, ".github", "scripts", "setup-flatpak.sh"));
        string packaging = File.ReadAllText(Path.Combine(repoRoot, "packaging", "linux", "build-flatpak.sh"));
        Match version = Regex.Match(packaging, "RUNTIME_VERSION=\"([0-9.]+)\"");

        Assert.True(version.Success);
        Assert.Contains($"RUNTIME=\"org.freedesktop.Platform//{version.Groups[1].Value}\"", setup);
    }

    private static string? FindRepositoryRoot()
    {
        string? current = AppContext.BaseDirectory;
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current, "ParityProof.slnx")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName;
        }

        return null;
    }
}
