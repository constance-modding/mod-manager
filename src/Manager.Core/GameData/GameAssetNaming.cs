using System.Text;

namespace Manager.Core.GameData;

public static class GameAssetNaming
{
    public static string DetectFontExtension(byte[] data)
    {
        if (data.Length >= 4)
        {
            if (data[0] == 0x00 && data[1] == 0x01 && data[2] == 0x00 && data[3] == 0x00)
            {
                return ".ttf";
            }

            if (data[0] == (byte)'O' && data[1] == (byte)'T' && data[2] == (byte)'T' && data[3] == (byte)'O')
            {
                return ".otf";
            }

            if (data[0] == (byte)'t' && data[1] == (byte)'t' && data[2] == (byte)'c' && data[3] == (byte)'f')
            {
                return ".ttc";
            }
        }

        return ".bin";
    }

    public static string SanitizeFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or '(' or ')'
                ? c
                : (c == ' ' ? "_" : string.Empty));
        }

        string result = sb.ToString().Trim('_', '.', '(', ')');
        return result.Length == 0 ? "asset" : result;
    }
}