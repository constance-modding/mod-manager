using System.Text;

namespace Manager.Core;

public sealed class VdfNode
{
    // Steam keys are case-insensitive in the wild ("installdir" vs "InstallDir").
    private readonly Dictionary<string, VdfNode> _children = new(StringComparer.OrdinalIgnoreCase);

    internal VdfNode(string? value) => Value = value;

    public string? Value { get; }

    public IReadOnlyDictionary<string, VdfNode> Children => _children;

    public VdfNode? this[string key] => _children.TryGetValue(key, out VdfNode? node) ? node : null;

    public string? GetString(string key) => this[key]?.Value;

    internal void Add(string key, VdfNode node)
    {
        if (!_children.ContainsKey(key))
        {
            _children.Add(key, node);
        }
    }
}

public static class VdfParser
{
    public static VdfNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Parser(text).ParseDocument();
    }

    private sealed class Parser
    {
        private readonly string _text;
        private int _position;

        internal Parser(string text) => _text = text;

        internal VdfNode ParseDocument()
        {
            VdfNode root = new(null);
            while (true)
            {
                SkipWhitespace();
                if (_position >= _text.Length)
                {
                    return root;
                }

                if (_text[_position] == '}')
                {
                    throw Fail("Unexpected '}'.");
                }

                ParsePair(root);
            }
        }

        private void ParsePair(VdfNode parent)
        {
            string key = ReadToken();
            SkipWhitespace();
            if (_position >= _text.Length)
            {
                throw Fail($"Missing value for key '{key}'.");
            }

            if (_text[_position] == '{')
            {
                _position++;
                VdfNode child = new(null);
                while (true)
                {
                    SkipWhitespace();
                    if (_position >= _text.Length)
                    {
                        throw Fail($"Missing '}}' closing the object of key '{key}'.");
                    }

                    if (_text[_position] == '}')
                    {
                        _position++;
                        break;
                    }

                    ParsePair(child);
                }

                AddChild(parent, key, child);
                return;
            }

            string value = ReadToken();
            AddChild(parent, key, new VdfNode(value));
        }

        private void AddChild(VdfNode parent, string key, VdfNode node) => parent.Add(key, node);

        private string ReadToken()
        {
            if (_position >= _text.Length)
            {
                throw Fail("Unexpected end of input.");
            }

            if (_text[_position] == '"')
            {
                return ReadQuotedString();
            }

            int start = _position;
            while (_position < _text.Length && !IsBareTokenDelimiter(_text[_position]))
            {
                _position++;
            }

            if (_position == start)
            {
                throw Fail($"Unexpected character '{_text[_position]}' at position {_position}.");
            }

            return _text[start.._position];
        }

        private string ReadQuotedString()
        {
            _position++;
            var builder = new StringBuilder();
            while (true)
            {
                if (_position >= _text.Length)
                {
                    throw Fail("Unterminated quoted string.");
                }

                char character = _text[_position];
                if (character == '"')
                {
                    _position++;
                    return builder.ToString();
                }

                if (character == '\\')
                {
                    _position++;
                    if (_position >= _text.Length)
                    {
                        throw Fail("Unterminated escape sequence.");
                    }

                    char escaped = _text[_position];
                    builder.Append(escaped switch
                    {
                        '\\' => '\\',
                        '"' => '"',
                        'n' => '\n',
                        't' => '\t',
                        _ => escaped,
                    });
                    _position++;
                    continue;
                }

                builder.Append(character);
                _position++;
            }
        }

        private static bool IsBareTokenDelimiter(char character) =>
            char.IsWhiteSpace(character) || character is '{' or '}' or '"';

        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
            {
                _position++;
            }
        }

        private FormatException Fail(string message) =>
            new($"Invalid VDF at position {_position}: {message}");
    }
}