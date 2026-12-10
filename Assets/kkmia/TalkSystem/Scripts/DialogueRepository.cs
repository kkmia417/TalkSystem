using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace kkmia.TalkSystem
{
    public class DialogueRepository : IDialogueRepository
    {
        private readonly Dictionary<int, DialogueData> _cache;
        // 挿入順（= CSV 行順）を保持する。Dictionary.Values の列挙順は不定のため、
        // GetAll / GetByTriggerKey はこのリスト順で走査して結果を決定的にする。
        private readonly List<DialogueData> _ordered = new List<DialogueData>();

        public DialogueRepository(TextAsset csv)
        {
            if (csv == null)
            {
                Debug.LogError("[DialogueRepository] CSVファイルが設定されていません。空のリポジトリとして初期化されます。");
                _cache = new Dictionary<int, DialogueData>();
                ValidationReport = new DialogueValidationReport();
                ValidationReport.Add(DialogueValidationSeverity.Error, 0, string.Empty, "CSV file is not assigned.");
                return;
            }

            _cache = new Dictionary<int, DialogueData>();
            var parseReport = new DialogueValidationReport();
            using (var reader = new StringReader(csv.text))
            {
                foreach (var row in CsvLoader.ReadSteps<DialogueData>(reader, parseReport))
                {
                    if (row != null && CsvLoader.AddRow(_cache, row)) _ordered.Add(row);
                }
            }
            foreach (var message in parseReport.Messages) CsvLoader.LogMessage(message);
            ValidationReport = DialogueValidator.ValidateData(_ordered);
        }

        // The loader transfers ownership after completing validation. No bulk copy or sort.
        internal DialogueRepository(Dictionary<int, DialogueData> cache, List<DialogueData> ordered,
            DialogueValidationReport report)
        {
            _cache = cache;
            _ordered = ordered;
            ValidationReport = report;
        }

        public DialogueRepository(IEnumerable<DialogueData> data)
        {
            _cache = new Dictionary<int, DialogueData>();
            if (data != null)
            {
                foreach (var item in data)
                {
                    if (item != null && !_cache.ContainsKey(item.Id))
                    {
                        _cache.Add(item.Id, item);
                        _ordered.Add(item);
                    }
                }
            }

            ValidationReport = DialogueValidator.ValidateData(_ordered);
        }

        public DialogueValidationReport ValidationReport { get; private set; }

        public DialogueData Get(int id)
        {
            DialogueData data;
            return _cache.TryGetValue(id, out data) ? data : null;
        }

        public IEnumerable<DialogueData> GetAll()
        {
            return _ordered;
        }

        public DialogueData GetByTriggerKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return _ordered.FirstOrDefault(d => d.TriggerKey == key);
        }
    }
}
