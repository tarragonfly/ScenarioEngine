using System;
using System.Text;

namespace ScenarioEngine
{
    /// <summary>Reads trailing text IDs and escapes literal pipes in prose.</summary>
    public static class ScenarioTextIdMarker
    {
        public static bool CanWrite(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            foreach (char character in id)
                if (!IsIdCharacter(character)) return false;
            return true;
        }

        private static bool IsIdCharacter(char character)
        {
            if (character >= 'a' && character <= 'z') return true;
            if (character >= 'A' && character <= 'Z') return true;
            if (character >= '0' && character <= '9') return true;
            return character == '_' || character == '-' || character == '.';
        }

        public static string Write(string text, string id)
        {
            string escaped = ScenarioPlaceholderText.ChangeTextOutsideBraceSpans(text, plainText => plainText.Replace("|", "||"));
            return string.IsNullOrEmpty(id) ? escaped : escaped + "|#" + id + "|";
        }

        public static bool TryRead(string text, out string prose, out string id, out string error)
        {
            prose = text;
            id = null;
            error = null;
            if (text == null) return true;
            StringBuilder decoded = new StringBuilder();
            for (int index = 0; index < text.Length; index++)
            {
                int braceSpanEnd = ScenarioPlaceholderText.FindBraceSpanEnd(text, index);
                if (braceSpanEnd > index)
                {
                    decoded.Append(text, index, braceSpanEnd - index + 1);
                    index = braceSpanEnd;
                    continue;
                }

                if (text[index] != '|' || index + 1 == text.Length)
                {
                    decoded.Append(text[index]);
                    continue;
                }
                if (text[index + 1] == '|')
                {
                    decoded.Append('|');
                    index++;
                    continue;
                }
                if (text[index + 1] != '#')
                {
                    decoded.Append('|');
                    continue;
                }
                string candidate = text.EndsWith("|", StringComparison.Ordinal)
                    ? text.Substring(index + 2, text.Length - index - 3) : null;
                if (!CanWrite(candidate))
                {
                    error = "Use one trailing |#ID| marker with letters, digits, '.', '_' or '-'. Escape literal pipes as ||.";
                    return false;
                }
                id = candidate;
                break;
            }
            prose = decoded.ToString();
            return true;
        }
    }
}