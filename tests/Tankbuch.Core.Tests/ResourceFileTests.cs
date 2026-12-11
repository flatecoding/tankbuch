using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Tankbuch.Core.Tests;

/// <summary>
/// Prüft die Sprachdateien (.resx) von Core und App: Jede Übersetzung muss dieselben Texte und
/// dieselben Platzhalter ({0}, {1} …) wie die englische Standarddatei haben – ein fehlender Platzhalter
/// würde sonst erst zur Laufzeit beim Formatieren auffallen.
/// </summary>
public sealed partial class ResourceFileTests
{
    public static TheoryData<string> Translations()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.*.resx", SearchOption.AllDirectories))
        {
            if (!file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            {
                data.Add(Path.GetRelativePath(RepositoryRoot(), file));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Translation_matches_default_texts(string relativePath)
    {
        var translated = Read(Path.Combine(RepositoryRoot(), relativePath));
        var neutralPath = Regex.Replace(relativePath, @"\.[a-z]{2}(-[A-Z]{2})?\.resx$", ".resx");
        var english = Read(Path.Combine(RepositoryRoot(), neutralPath));

        Assert.Empty(english.Keys.Except(translated.Keys));
        Assert.Empty(translated.Keys.Except(english.Keys));
        foreach (var (key, text) in english)
        {
            Assert.True(Placeholders(text).SetEquals(Placeholders(translated[key])), $"Platzhalter in {key} unterschiedlich");
            Assert.False(string.IsNullOrWhiteSpace(translated[key]), $"{key} ist leer");
        }

        // Monatskürzel werden per Index gelesen – es müssen genau zwölf sein
        if (english.TryGetValue("MonthAbbreviations", out var months))
        {
            Assert.Equal(12, months.Split('|').Length);
            Assert.Equal(12, translated["MonthAbbreviations"].Split('|').Length);
        }
    }

    [Fact]
    public void Translations_exist()
    {
        Assert.True(Translations().Count >= 2, "Erwartet mindestens Core und App auf Deutsch");
    }

    private static Dictionary<string, string> Read(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty);

    private static HashSet<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Value).ToHashSet();

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tankbuch.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Tankbuch.slnx nicht gefunden");
    }

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex PlaceholderPattern();
}
