using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace kkmia.TalkSystem
{
    public static class DialogueCsvCodec
    {
        public static DialogueCsvDocument Parse(string text)
        {
            var diagnostics = new DialogueValidationReport();
            IReadOnlyList<string> headers = null;
            var rows = new List<DialogueCsvRow>();
            using (var reader = new StringReader(text ?? string.Empty))
            {
                foreach (var row in ReadSteps(reader, diagnostics))
                {
                    if (row == null) continue;
                    if (headers == null) headers = row.Values;
                    else rows.Add(row);
                }
            }

            return new DialogueCsvDocument(headers ?? new List<string>(), rows, diagnostics);
        }

        // Null steps are checkpoints, including inside long quoted fields and blank lines.
        // The caller owns the reader. Only the current record is retained by this iterator.
        internal static IEnumerable<DialogueCsvRow> ReadSteps(TextReader reader, DialogueValidationReport diagnostics)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            var current = new List<string>();
            var field = new StringBuilder();
            var inQuotes = false;
            var lineNumber = 1;
            var recordStartLine = 1;
            var characters = 0;
            var firstCharacter = true;

            while (true)
            {
                if (++characters >= 4096)
                {
                    characters = 0;
                    yield return null;
                }

                var next = reader.Read();
                if (next < 0) break;
                var c = (char)next;
                if (firstCharacter)
                {
                    firstCharacter = false;
                    if (c == '\uFEFF') continue;
                }

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            field.Append('"');
                            reader.Read();
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        if (c == '\n') lineNumber++;
                        field.Append(c);
                    }

                    continue;
                }

                if (c == '"')
                {
                    if (field.Length == 0)
                    {
                        inQuotes = true;
                    }
                    else
                    {
                        diagnostics.Add(DialogueValidationSeverity.Error, lineNumber, string.Empty, "Unexpected quote in unquoted CSV field.");
                        field.Append(c);
                    }
                }
                else if (c == ',')
                {
                    current.Add(field.ToString());
                    field.Length = 0;
                }
                else if (c == '\r' || c == '\n')
                {
                    current.Add(field.ToString());
                    field.Length = 0;
                    if (current.Count != 1 || !string.IsNullOrEmpty(current[0]))
                        yield return new DialogueCsvRow(recordStartLine, current);
                    current = new List<string>();

                    if (c == '\r' && reader.Peek() == '\n')
                        reader.Read();

                    lineNumber++;
                    recordStartLine = lineNumber;
                }
                else
                {
                    field.Append(c);
                }
            }

            if (inQuotes)
                diagnostics.Add(DialogueValidationSeverity.Error, recordStartLine, string.Empty, "CSV quoted field is not closed.");

            current.Add(field.ToString());
            if (current.Count != 1 || !string.IsNullOrEmpty(current[0]))
                yield return new DialogueCsvRow(recordStartLine, current);
        }

        public static string Write(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
        {
            var builder = new StringBuilder();
            AppendRecord(builder, headers);

            if (rows != null)
            {
                foreach (var row in rows)
                    AppendRecord(builder, row);
            }

            return builder.ToString();
        }

        private static void AppendRecord(StringBuilder builder, IReadOnlyList<string> values)
        {
            if (values != null)
            {
                for (var i = 0; i < values.Count; i++)
                {
                    if (i > 0) builder.Append(',');
                    builder.Append(Escape(values[i]));
                }
            }

            builder.AppendLine();
        }

        private static string Escape(string value)
        {
            if (value == null) return string.Empty;

            var mustQuote = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ||
                            value.StartsWith(" ") ||
                            value.EndsWith(" ");

            if (!mustQuote) return value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
