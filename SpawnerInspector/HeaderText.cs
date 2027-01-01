using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpawnerInspector
{
    // The summary lines are templates the player edits in the config: `{name}` is replaced by
    // the value it names and `{name:format}` formats that value with the format (invariant
    // culture, so the decimal separator stays '.'). A name the line does not provide is kept as
    // written, so a typo shows in the HUD instead of taking the rest of the line down.
    // A setting is stored on one line, so `\n` is how a template asks for a break, and `\\` how
    // it asks for the backslash itself.
    internal static class HeaderText
    {
        internal static string Format(string template, Dictionary<string, object> values)
        {
            if (string.IsNullOrEmpty(template))
                return "";

            var text = new StringBuilder(template.Length + 32);

            for (int i = 0; i < template.Length; i++)
            {
                char current = template[i];

                // The setting is a single line in the config file, so a break is written `\n`.
                if (current == '\\' && i + 1 < template.Length)
                {
                    char escaped = template[i + 1];

                    if (escaped == 'n' || escaped == '\\')
                    {
                        text.Append(escaped == 'n' ? '\n' : '\\');
                        i++;

                        continue;
                    }
                }

                if (current != '{')
                {
                    text.Append(current);

                    continue;
                }

                int end = template.IndexOf('}', i + 1);

                // A brace with no partner is text, not a placeholder.
                if (end < 0)
                {
                    text.Append(template, i, template.Length - i);

                    break;
                }

                text.Append(Replace(template.Substring(i + 1, end - i - 1), values));
                i = end;
            }

            return text.ToString();
        }

        // Every name a template uses, so a default line can be checked against the values its
        // own line provides before it is ever drawn.
        internal static IEnumerable<string> Placeholders(string template)
        {
            var names = new List<string>();

            if (string.IsNullOrEmpty(template))
                return names;

            for (int i = 0; i < template.Length; i++)
            {
                if (template[i] != '{')
                    continue;

                int end = template.IndexOf('}', i + 1);

                if (end < 0)
                    break;

                string token = template.Substring(i + 1, end - i - 1);
                int colon = token.IndexOf(':');
                names.Add(colon < 0 ? token : token.Substring(0, colon));
                i = end;
            }

            return names;
        }

        private static string Replace(string token, Dictionary<string, object> values)
        {
            int colon = token.IndexOf(':');
            string name = colon < 0 ? token : token.Substring(0, colon);

            if (!values.TryGetValue(name, out object value))
                return "{" + token + "}";

            string format = colon < 0 ? null : token.Substring(colon + 1);

            if (value is IFormattable formattable)
                return formattable.ToString(format, CultureInfo.InvariantCulture);

            return value == null ? "" : value.ToString();
        }
    }
}
