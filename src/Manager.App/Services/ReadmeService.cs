using System.Text;
using System.Text.RegularExpressions;

namespace Manager.App.Services;

public interface IReadmeService
{
    Task<string?> FetchAsync(string? repo, CancellationToken cancellationToken = default);
}

public sealed partial class ReadmeService : IReadmeService
{
    private const int MaxReadmeLength = 30_000;

    private readonly HttpClient _httpClient;

    public ReadmeService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<string?> FetchAsync(string? repo, CancellationToken cancellationToken = default)
    {
        string? normalized = NormalizeRepo(repo);
        if (normalized == null)
        {
            return null;
        }

        string url = $"https://raw.githubusercontent.com/{normalized}/HEAD/README.md";
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(TimeSpan.FromSeconds(15));
            string markdown = await _httpClient.GetStringAsync(url, linked.Token);
            string text = StripMarkdown(markdown);
            return text.Length > MaxReadmeLength ? text[..MaxReadmeLength] + "\n..." : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static string? NormalizeRepo(string? repo)
    {
        if (string.IsNullOrWhiteSpace(repo))
        {
            return null;
        }

        string value = repo.Trim().TrimEnd('/');
        const string githubPrefix = "https://github.com/";
        if (value.StartsWith(githubPrefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[githubPrefix.Length..];
        }
        else if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string[] parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? parts[0] + "/" + parts[1] : null;
    }

    internal static string StripMarkdown(string markdown)
    {
        string text = markdown.Replace("\r\n", "\n");
        text = CodeFenceRegex().Replace(text, string.Empty);
        text = ImageRegex().Replace(text, string.Empty);
        text = LinkRegex().Replace(text, "$1");
        text = InlineCodeRegex().Replace(text, "$1");
        text = HeadingRegex().Replace(text, "$1");
        text = BoldItalicRegex().Replace(text, "$2");
        text = HorizontalRuleRegex().Replace(text, string.Empty);
        text = ListItemRegex().Replace(text, "- $1");
        text = TableRegex().Replace(text, string.Empty);

        text = Regex.Replace(text, "\n{3,}", "\n\n");
        return text.Trim();
    }

    [GeneratedRegex(@"^#{1,6}\s+(.*)$", RegexOptions.Multiline)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"(\*\*|__|~~|\*)(?=\S)(.+?)(?<=\S)\1")]
    private static partial Regex BoldItalicRegex();

    [GeneratedRegex(@"`([^`]*)`")]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"^\s*([-*_]\s*){3,}\s*$", RegexOptions.Multiline)]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*[-*+]\s+(.*)$", RegexOptions.Multiline)]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^\|.*\|$", RegexOptions.Multiline)]
    private static partial Regex TableRegex();
}