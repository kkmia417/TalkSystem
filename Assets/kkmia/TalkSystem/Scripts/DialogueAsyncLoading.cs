using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace kkmia.TalkSystem
{
    public interface IDialogueRepositoryLoader
    {
        IEnumerator Load(Action<IDialogueRepository> onCompleted, Action<string> onError);
    }

    public sealed class TextAssetDialogueRepositoryLoader : IDialogueRepositoryLoader
    {
        private readonly TextAsset _csv;
        private readonly double _millisecondsPerFrame;

        public TextAssetDialogueRepositoryLoader(TextAsset csv, double millisecondsPerFrame = 4)
        {
            _csv = csv;
            _millisecondsPerFrame = DialogueRepositoryLoading.ValidateBudget(millisecondsPerFrame);
        }

        public IEnumerator Load(Action<IDialogueRepository> onCompleted, Action<string> onError)
        {
            return DialogueRepositoryLoading.Load(() =>
            {
                if (_csv == null) throw new InvalidOperationException("CSV TextAsset is null.");
                return new StringReader(_csv.text);
            }, _millisecondsPerFrame, onCompleted, onError);
        }
    }

    /// <summary>Streams a local CSV file. Disposing the load enumerator closes the reader.</summary>
    public sealed class FileDialogueRepositoryLoader : IDialogueRepositoryLoader
    {
        private readonly string _path;
        private readonly double _millisecondsPerFrame;

        public FileDialogueRepositoryLoader(string path, double millisecondsPerFrame = 4)
        {
            _path = path;
            _millisecondsPerFrame = DialogueRepositoryLoading.ValidateBudget(millisecondsPerFrame);
        }

        public IEnumerator Load(Action<IDialogueRepository> onCompleted, Action<string> onError)
        {
            return DialogueRepositoryLoading.Load(() => new StreamReader(_path),
                _millisecondsPerFrame, onCompleted, onError);
        }
    }

    internal static class DialogueRepositoryLoading
    {
        internal static double ValidateBudget(double millisecondsPerFrame)
        {
            if (double.IsNaN(millisecondsPerFrame) || double.IsInfinity(millisecondsPerFrame) || millisecondsPerFrame <= 0)
                throw new ArgumentOutOfRangeException(nameof(millisecondsPerFrame));
            return millisecondsPerFrame;
        }

        internal static IEnumerator Load(Func<TextReader> openReader, double millisecondsPerFrame,
            Action<IDialogueRepository> onCompleted, Action<string> onError)
        {
            yield return null;
            TextReader reader = null;
            string error = null;
            try { reader = openReader(); }
            catch (Exception exception) { error = exception.Message; }
            if (error != null)
            {
                onError?.Invoke(error);
                yield break;
            }

            IDialogueRepository result = null;
            using (reader)
            using (var steps = Build(reader, repository => result = repository).GetEnumerator())
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var workItems = 0;
                while (true)
                {
                    bool more = false;
                    try { more = steps.MoveNext(); }
                    catch (Exception exception) { error = exception.Message; }
                    if (error != null || !more) break;

                    // Time is a soft budget; the work limit also bounds fast devices and tests.
                    if (++workItems >= 4096 || timer.Elapsed.TotalMilliseconds >= millisecondsPerFrame)
                    {
                        yield return null;
                        workItems = 0;
                        timer.Restart();
                    }
                }
            }

            if (error != null) onError?.Invoke(error);
            else onCompleted?.Invoke(result);
        }

        private static IEnumerable<object> Build(TextReader reader, Action<IDialogueRepository> onCompleted)
        {
            var cache = new Dictionary<int, DialogueData>();
            var ordered = new List<DialogueData>();
            var parseReport = new DialogueValidationReport();
            foreach (var row in CsvLoader.ReadSteps<DialogueData>(reader, parseReport))
            {
                if (row != null && CsvLoader.AddRow(cache, row)) ordered.Add(row);
                yield return null;
            }
            foreach (var message in parseReport.Messages)
            {
                CsvLoader.LogMessage(message);
                yield return null;
            }

            var report = new DialogueValidationReport();
            foreach (var step in DialogueValidator.ValidateDataSteps(ordered, report))
                yield return step;

            onCompleted(new DialogueRepository(cache, ordered, report));
        }
    }

    public sealed class CompositeDialogueRepository : IDialogueRepository
    {
        private readonly List<IDialogueRepository> _repositories = new List<IDialogueRepository>();

        public CompositeDialogueRepository(IEnumerable<IDialogueRepository> repositories)
        {
            if (repositories == null) return;

            foreach (var repository in repositories)
            {
                if (repository != null)
                    _repositories.Add(repository);
            }
        }

        public DialogueData Get(int id)
        {
            for (var i = 0; i < _repositories.Count; i++)
            {
                var data = _repositories[i].Get(id);
                if (data != null)
                    return data;
            }

            return null;
        }

        public IEnumerable<DialogueData> GetAll()
        {
            var seen = new HashSet<int>();
            for (var i = 0; i < _repositories.Count; i++)
            {
                foreach (var data in _repositories[i].GetAll())
                {
                    if (data != null && seen.Add(data.Id))
                        yield return data;
                }
            }
        }

        public DialogueData GetByTriggerKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;

            for (var i = 0; i < _repositories.Count; i++)
            {
                var data = _repositories[i].GetByTriggerKey(key);
                if (data != null)
                    return data;
            }

            return null;
        }
    }

    public sealed class CompositeDialogueRepositoryLoader : IDialogueRepositoryLoader
    {
        private readonly List<IDialogueRepositoryLoader> _loaders = new List<IDialogueRepositoryLoader>();

        public CompositeDialogueRepositoryLoader(IEnumerable<IDialogueRepositoryLoader> loaders)
        {
            if (loaders == null) return;

            foreach (var loader in loaders)
            {
                if (loader != null)
                    _loaders.Add(loader);
            }
        }

        public IEnumerator Load(Action<IDialogueRepository> onCompleted, Action<string> onError)
        {
            if (_loaders.Count == 0)
            {
                if (onError != null) onError("No dialogue repository loaders were provided.");
                yield break;
            }

            var repositories = new List<IDialogueRepository>();
            for (var i = 0; i < _loaders.Count; i++)
            {
                IDialogueRepository loadedRepository = null;
                string loadError = null;

                yield return _loaders[i].Load(repository => loadedRepository = repository, error => loadError = error);

                if (!string.IsNullOrEmpty(loadError))
                {
                    if (onError != null) onError(loadError);
                    yield break;
                }

                if (loadedRepository == null)
                {
                    if (onError != null) onError("Dialogue repository loader completed without a repository.");
                    yield break;
                }

                repositories.Add(loadedRepository);
            }

            if (onCompleted != null)
                onCompleted(new CompositeDialogueRepository(repositories));
        }
    }
}
