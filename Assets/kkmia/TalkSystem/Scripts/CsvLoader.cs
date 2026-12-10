using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace kkmia.TalkSystem
{
    public static class CsvLoader
    {
        public static Dictionary<int, T> Parse<T>(TextAsset csv) where T : DialogueData, new()
        {
            if (csv == null)
            {
                Debug.LogError("CsvLoader: csvファイルが null です。");
                return new Dictionary<int, T>();
            }

            return ParseText<T>(csv.text);
        }

        public static Dictionary<int, T> ParseText<T>(string csvText) where T : DialogueData, new()
        {
            using (var reader = new StringReader(csvText ?? string.Empty))
                return ParseReader<T>(reader);
        }

        /// <summary>Reads records incrementally. The caller retains ownership of the reader.</summary>
        public static Dictionary<int, T> ParseReader<T>(TextReader reader) where T : DialogueData, new()
        {
            var report = new DialogueValidationReport();
            var dict = new Dictionary<int, T>();
            foreach (var row in ReadSteps<T>(reader, report))
            {
                if (row != null) AddRow(dict, row);
            }
            foreach (var message in report.Messages) LogMessage(message);
            return dict;
        }

        internal static bool AddRow<T>(Dictionary<int, T> dict, T row) where T : DialogueData
        {
            if (dict.ContainsKey(row.Id))
            {
                Debug.LogWarning($"CsvLoader: 重複するIDが見つかりました ({row.Id})。最初の行を維持します。");
                return false;
            }
            dict.Add(row.Id, row);
            return true;
        }

        internal static void LogMessage(DialogueValidationMessage message)
        {
            if (message.Severity == DialogueValidationSeverity.Error)
                Debug.LogError("CsvLoader: " + message);
            else if (message.Severity == DialogueValidationSeverity.Warning)
                Debug.LogWarning("CsvLoader: " + message);
        }

        internal static IEnumerable<T> ReadSteps<T>(TextReader reader, DialogueValidationReport report)
            where T : DialogueData, new()
        {
            Dictionary<string, int> map = null;
            List<KeyValuePair<string, int>> extraColumns = null;
            foreach (var row in DialogueCsvCodec.ReadSteps(reader, report))
            {
                if (row == null)
                    yield return null;
                else if (map == null)
                {
                    map = DialogueSchema.BuildHeaderMap(row.Values);
                    extraColumns = FindExtraColumns(map);
                    yield return null;
                }
                else
                    yield return ParseRow<T>(row, map, extraColumns, report);
            }
            if (map == null)
                report.Add(DialogueValidationSeverity.Error, 1, string.Empty, "CSV header row is missing.");
        }

        internal static List<T> ParseRows<T>(DialogueCsvDocument document, DialogueValidationReport report) where T : DialogueData, new()
        {
            var result = new List<T>();
            if (document == null || document.Headers == null || document.Headers.Count == 0)
            {
                report?.Add(DialogueValidationSeverity.Error, 1, string.Empty, "CSV header row is missing.");
                return result;
            }

            var map = DialogueSchema.BuildHeaderMap(document.Headers);
            var extraColumns = FindExtraColumns(map);

            foreach (var row in document.Rows)
            {
                var data = ParseRow<T>(row, map, extraColumns, report);
                if (data != null) result.Add(data);
            }
            return result;
        }

        private static T ParseRow<T>(DialogueCsvRow row, Dictionary<string, int> map,
            List<KeyValuePair<string, int>> extraColumns, DialogueValidationReport report)
            where T : DialogueData, new()
        {
            var values = row.Values;
            if (IsCommentOrBlank(values)) return null;
            try
            {
                var data = new T
                {
                    RowNumber = row.RowNumber,
                    Id = ParseInt(values, map, DialogueSchema.Id, 0, -1),
                    Speaker = Get(values, map, DialogueSchema.Speaker, 1),
                    Text = Get(values, map, DialogueSchema.Text, 2),
                    NextId = ParseInt(values, map, DialogueSchema.NextId, 3, -1),
                    EmotionKey = Get(values, map, DialogueSchema.EmotionKey, 4),
                    TriggerKey = Get(values, map, DialogueSchema.TriggerKey, 5),
                    ConditionKey = Get(values, map, DialogueSchema.ConditionKey, 6),
                    EventKey = Get(values, map, DialogueSchema.EventKey, -1),
                    ChoicesRaw = Get(values, map, DialogueSchema.Choices, -1),
                    AutoNextSeconds = ParseFloat(values, map, DialogueSchema.AutoNextSeconds, -1, -1f),
                    Background = Get(values, map, DialogueSchema.Background, -1),
                    Bgm = Get(values, map, DialogueSchema.Bgm, -1),
                    Se = Get(values, map, DialogueSchema.Se, -1),
                    Voice = Get(values, map, DialogueSchema.Voice, -1),
                    CharactersRaw = Get(values, map, DialogueSchema.Characters, -1),
                    ChapterKey = Get(values, map, DialogueSchema.ChapterKey, -1),
                    RouteKey = Get(values, map, DialogueSchema.RouteKey, -1),
                    EndingKey = Get(values, map, DialogueSchema.EndingKey, -1)
                };
                if (extraColumns != null) data.SetExtraColumns(ReadExtraColumns(values, extraColumns));
                return data;
            }
            catch (Exception e)
            {
                report?.Add(DialogueValidationSeverity.Error, row.RowNumber, string.Empty, e.Message);
                return null;
            }
        }

        private static List<KeyValuePair<string, int>> FindExtraColumns(Dictionary<string, int> map)
        {
            List<KeyValuePair<string, int>> columns = null;
            foreach (var entry in map)
            {
                if (DialogueSchema.IsKnownHeader(entry.Key)) continue;
                if (columns == null) columns = new List<KeyValuePair<string, int>>();
                columns.Add(entry);
            }
            return columns;
        }

        private static Dictionary<string, string> ReadExtraColumns(
            IReadOnlyList<string> values,
            List<KeyValuePair<string, int>> extraColumns)
        {
            // 空セルは取り込まない。全セルが空なら辞書自体を作らない。
            Dictionary<string, string> result = null;
            for (var i = 0; i < extraColumns.Count; i++)
            {
                var column = extraColumns[i];
                if (column.Value < 0 || column.Value >= values.Count)
                    continue;

                var value = values[column.Value];
                if (string.IsNullOrEmpty(value))
                    continue;

                if (result == null)
                    result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                result[column.Key] = value;
            }

            return result;
        }

        private static bool IsCommentOrBlank(IReadOnlyList<string> values)
        {
            if (values == null || values.Count == 0) return true;
            if (values.Count == 1 && string.IsNullOrWhiteSpace(values[0])) return true;
            return values[0] != null && values[0].TrimStart().StartsWith("#");
        }

        private static string Get(IReadOnlyList<string> values, Dictionary<string, int> map, string name, int fallbackIndex)
        {
            int index;
            if (!map.TryGetValue(name, out index))
                index = fallbackIndex;

            if (index < 0 || index >= values.Count)
                return string.Empty;

            return values[index] ?? string.Empty;
        }

        private static int ParseInt(IReadOnlyList<string> values, Dictionary<string, int> map, string name, int fallbackIndex, int defaultValue)
        {
            var raw = Get(values, map, name, fallbackIndex);
            if (string.IsNullOrWhiteSpace(raw))
                return defaultValue;

            int result;
            if (int.TryParse(raw, out result))
                return result;

            throw new FormatException(name + " の数値変換に失敗しました: " + raw);
        }

        private static float ParseFloat(IReadOnlyList<string> values, Dictionary<string, int> map, string name, int fallbackIndex, float defaultValue)
        {
            var raw = Get(values, map, name, fallbackIndex);
            if (string.IsNullOrWhiteSpace(raw))
                return defaultValue;

            float result;
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                return result;

            throw new FormatException(name + " の数値変換に失敗しました: " + raw);
        }
    }
}
