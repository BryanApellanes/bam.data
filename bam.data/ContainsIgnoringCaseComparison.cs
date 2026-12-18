/*
	Copyright © Bryan Apellanes 2015
*/

namespace Bam.Data
{
    /// <summary>
    /// A comparison that matches values containing the specified text, ignoring case, the same way on every provider:
    /// <c>LOWER(column) LIKE LOWER(@value) ESCAPE '!'</c> (bam.data#100).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text is matched literally: <c>%</c>, <c>_</c> and the escape character <c>!</c> in it are escaped, so a search
    /// for <c>50%</c> finds only "50%".  (Plain <see cref="ContainsComparison"/> doesn't escape them.)  On MS SQL, <c>[</c>
    /// still opens a character class.
    /// </para>
    /// <para>
    /// Case folding is the provider's <c>LOWER</c>: Postgres, MS SQL, MySQL and Oracle fold by the database's collation,
    /// while SQLite folds ASCII letters only, so "É" and "é" match each other everywhere except SQLite.
    /// </para>
    /// <para>
    /// Neither <c>LOWER(column)</c> nor a leading <c>%</c> can use an ordinary index, so this scans the table (or whatever
    /// the rest of the filter narrows it to).  Fine for modest tables; a large one wants a trigram or full-text index.
    /// </para>
    /// </remarks>
    public class ContainsIgnoringCaseComparison : Comparison
    {
        /// <summary>The character that escapes <c>%</c>, <c>_</c> and itself in the bound value.</summary>
        public const char EscapeCharacter = '!';

        /// <summary>
        /// Initializes a new instance of the <see cref="ContainsIgnoringCaseComparison"/> class.
        /// </summary>
        /// <param name="columnName">The column name to filter on.</param>
        /// <param name="value">The text to find; <c>null</c> finds every non-null value.</param>
        /// <param name="number">An optional parameter number for parameterized queries.</param>
        public ContainsIgnoringCaseComparison(string columnName, object? value, int? number = null)
            : base(columnName, "LIKE", "%" + Escape(value?.ToString() ?? string.Empty) + "%", number)
        { }

        /// <summary>Escapes the <c>LIKE</c> wildcards and the escape character in <paramref name="text"/>.</summary>
        /// <param name="text">The text to escape.</param>
        /// <returns>The text, matched literally under <c>ESCAPE '!'</c>.</returns>
        public static string Escape(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            System.Text.StringBuilder escaped = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == EscapeCharacter || c == '%' || c == '_')
                {
                    escaped.Append(EscapeCharacter);
                }
                escaped.Append(c);
            }
            return escaped.ToString();
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"LOWER({ColumnNameFormatter(ColumnName)}) {Operator} LOWER({ParameterPrefix}{ColumnName}{Number}) ESCAPE '{EscapeCharacter}'";
        }
    }
}
