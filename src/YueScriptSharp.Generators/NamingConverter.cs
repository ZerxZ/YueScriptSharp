using System;
using System.Text;

namespace YueScriptSharp.Generators
{
    /// <summary>
    /// Converts C# PascalCase / camelCase identifiers into idiomatic Lua <c>snake_case</c>,
    /// properly handling acronyms (e.g. <c>MaxHP -&gt; max_hp</c>, <c>GetHTTPResponse -&gt; get_http_response</c>).
    /// </summary>
    public static class NamingConverter
    {
        public static string ToSnakeCase(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return input;
            }

            var sb = new StringBuilder(input.Length + 8);

            for (int i = 0; i < input.Length; i++)
            {
                char current = input[i];

                if (current == '_')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '_')
                    {
                        sb.Append('_');
                    }

                    continue;
                }

                if (char.IsUpper(current))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '_')
                    {
                        char prev = input[i - 1];
                        bool prevIsLowerOrDigit = char.IsLower(prev) || char.IsDigit(prev);
                        bool nextIsLower = i + 1 < input.Length && char.IsLower(input[i + 1]);

                        if (prevIsLowerOrDigit || (char.IsUpper(prev) && nextIsLower))
                        {
                            sb.Append('_');
                        }
                    }

                    sb.Append(char.ToLowerInvariant(current));
                }
                else
                {
                    sb.Append(current);
                }
            }

            return sb.ToString();
        }
    }
}
