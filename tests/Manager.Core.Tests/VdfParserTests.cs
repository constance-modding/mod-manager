namespace Manager.Core.Tests;

public class VdfParserTests
{
    [Fact]
    public void ParsesNestedObjectsAndQuotedValues()
    {
        const string text = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"B:\\\\SteamLibrary\"\n\t}\n}";

        VdfNode root = VdfParser.Parse(text);

        VdfNode? folders = root["libraryfolders"];
        Assert.NotNull(folders);
        Assert.Equal("B:\\SteamLibrary", folders!["0"]?["path"]?.Value);
    }

    [Fact]
    public void ParsesBareValues()
    {
        const string text = "\"AppState\"\n{\n\t\"appid\" 2313700\n\t\"installdir\"\t\t\"Constance\"\n}";

        VdfNode root = VdfParser.Parse(text);

        VdfNode? status = root["AppState"];
        Assert.Equal("2313700", status?["appid"]?.Value);
        Assert.Equal("Constance", status?["installdir"]?.Value);
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        VdfNode root = VdfParser.Parse("\"AppState\"\n{\n\t\"InstallDir\"\t\t\"Constance\"\n}");

        Assert.Equal("Constance", root["appstate"]?["installdir"]?.Value);
    }

    [Fact]
    public void DuplicateKeysKeepFirstValue()
    {
        VdfNode root = VdfParser.Parse("\"key\" \"first\" \"key\" \"second\"");

        Assert.Equal("first", root["key"]?.Value);
    }

    [Fact]
    public void UnescapesSequences()
    {
        VdfNode root = VdfParser.Parse("\"key\" \"line1\\nline2\\tquoted\\\"end\\\\slash\"");

        Assert.Equal("line1\nline2\tquoted\"end\\slash", root["key"]?.Value);
    }

    [Fact]
    public void UnterminatedQuoteThrows()
    {
        Assert.Throws<FormatException>(() => VdfParser.Parse("\"key\" \"unterminated"));
    }

    [Fact]
    public void MissingClosingBraceThrows()
    {
        Assert.Throws<FormatException>(() => VdfParser.Parse("\"obj\"\n{\n\"key\" \"value\""));
    }

    [Fact]
    public void StrayClosingBraceThrows()
    {
        Assert.Throws<FormatException>(() => VdfParser.Parse("}"));
    }

    [Fact]
    public void EmptyDocumentParsesToEmptyRoot()
    {
        VdfNode root = VdfParser.Parse(string.Empty);

        Assert.Empty(root.Children);
    }
}
