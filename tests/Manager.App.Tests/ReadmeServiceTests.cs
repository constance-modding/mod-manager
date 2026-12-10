using Manager.App.Services;

namespace Manager.App.Tests;

public class ReadmeServiceTests
{
    [Fact]
    public void StripMarkdown_KeepsBoldTextAndSnakeCase()
    {
        string result = ReadmeService.StripMarkdown("**bold** and snake_case_word");

        Assert.Equal("bold and snake_case_word", result);
    }

    [Fact]
    public void StripMarkdown_ReplacesLinksWithAnchorText()
    {
        string result = ReadmeService.StripMarkdown("See [the docs](https://example.com/docs) now.");

        Assert.Equal("See the docs now.", result);
    }

    [Fact]
    public void StripMarkdown_RemovesFencesHeadingsAndListMarkers()
    {
        const string markdown = """
            # Title

            - first item
            * second item

            ```csharp
            var x = 1;
            ```

            ---

            | a | b |
            |---|---|
            """;

        string result = ReadmeService.StripMarkdown(markdown);

        Assert.DoesNotContain("```", result);
        Assert.DoesNotContain("var x = 1;", result);
        Assert.DoesNotContain("| a | b |", result);
        Assert.Contains("Title", result);
        Assert.Contains("- first item", result);
        Assert.Contains("- second item", result);
    }
}
