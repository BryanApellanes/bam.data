using System.Text;

namespace Bam.Data
{
    /// <summary>
    /// Splits a schema script into its statements on the builder's statement separator (<see cref="ISqlStringBuilder.GoText"/>),
    /// so <see cref="Database.ExecuteSchemaScript(ISqlStringBuilder, IParameterBuilder)"/> can run each one as its own
    /// command (bam.data#35). A separator inside a quoted literal (<c>'...'</c>), a quoted identifier (<c>"..."</c> or
    /// <c>[...]</c>) or a comment (<c>-- ...</c>, <c>/* ... */</c>) doesn't end a statement, so a default value such as
    /// <c>DEFAULT 'a;b'</c> is never cut. It understands standard SQL quoting only: <c>''</c> inside a literal, <c>""</c>
    /// inside a quoted name, and T-SQL brackets. MySQL backticks, backslash escapes and <c>#</c> comments, and Postgres
    /// <c>E''</c> and <c>$$</c> quoting, are not recognised; no schema writer emits them, and one that starts to must not
    /// put the separator inside them.
    /// </summary>
    public static class SchemaScriptStatements
    {
        /// <summary>
        /// The statements of a script, in order, each trimmed of surrounding white space, with empty ones left out.
        /// </summary>
        /// <param name="script">The script.</param>
        /// <param name="separator">The statement separator, such as <c>";\r\n"</c>.</param>
        /// <returns>The statements.</returns>
        public static IReadOnlyList<string> Split(string script, string separator)
        {
            List<string> statements = new List<string>();
            if (string.IsNullOrEmpty(script))
            {
                return statements;
            }

            if (string.IsNullOrEmpty(separator))
            {
                Add(statements, script);
                return statements;
            }

            StringBuilder current = new StringBuilder();
            int index = 0;
            while (index < script.Length)
            {
                char c = script[index];
                if (c == '\'' || c == '"' || c == '[')
                {
                    int end = EndOfQuoted(script, index, c == '[' ? ']' : c);
                    current.Append(script, index, end - index);
                    index = end;
                }
                else if (c == '-' && At(script, index, "--"))
                {
                    int end = script.IndexOf('\n', index);
                    end = end < 0 ? script.Length : end;
                    current.Append(script, index, end - index);
                    index = end;
                }
                else if (c == '/' && At(script, index, "/*"))
                {
                    int end = script.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    end = end < 0 ? script.Length : end + 2;
                    current.Append(script, index, end - index);
                    index = end;
                }
                else if (At(script, index, separator))
                {
                    Add(statements, current.ToString());
                    current.Clear();
                    index += separator.Length;
                }
                else
                {
                    current.Append(c);
                    index++;
                }
            }

            Add(statements, current.ToString());
            return statements;
        }

        /// <summary>The index just past the closing quote; a doubled quote inside is an escaped one.</summary>
        private static int EndOfQuoted(string script, int start, char close)
        {
            int index = start + 1;
            while (index < script.Length)
            {
                if (script[index] == close)
                {
                    if (index + 1 < script.Length && script[index + 1] == close)
                    {
                        index += 2;
                        continue;
                    }

                    return index + 1;
                }

                index++;
            }

            return script.Length;
        }

        private static bool At(string script, int index, string text) => string.CompareOrdinal(script, index, text, 0, text.Length) == 0;

        private static void Add(List<string> statements, string statement)
        {
            string trimmed = statement.Trim();
            if (trimmed.Length > 0 && !IsOnlyComments(trimmed))
            {
                statements.Add(trimmed);
            }
        }

        private static bool IsOnlyComments(string statement)
        {
            int index = 0;
            while (index < statement.Length)
            {
                if (char.IsWhiteSpace(statement[index]))
                {
                    index++;
                }
                else if (At(statement, index, "--"))
                {
                    int end = statement.IndexOf('\n', index);
                    index = end < 0 ? statement.Length : end;
                }
                else if (At(statement, index, "/*"))
                {
                    int end = statement.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = end < 0 ? statement.Length : end + 2;
                }
                else
                {
                    return false;
                }
            }

            return true;
        }
    }
}
