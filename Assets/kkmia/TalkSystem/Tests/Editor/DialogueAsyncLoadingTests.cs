using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace kkmia.TalkSystem.Tests
{
    public sealed class DialogueAsyncLoadingTests
    {
        [Test]
        public void TextAssetLoader_PreservesProgressAndCustomColumns()
        {
            var asset = new TextAsset("Id,Speaker,Text,NextId,ChapterKey,RouteKey,EndingKey,CameraShot,EmptyExtra\n" +
                "1,A,Hello,-1,chapter_1,route_a,ending_good,closeup,\n");
            try
            {
                IDialogueRepository repository = null;
                Exhaust(new TextAssetDialogueRepositoryLoader(asset).Load(value => repository = value, Assert.Fail));
                var row = repository.Get(1);
                Assert.AreEqual("chapter_1", row.ChapterKey);
                Assert.AreEqual("route_a", row.RouteKey);
                Assert.AreEqual("ending_good", row.EndingKey);
                string shot;
                Assert.IsTrue(row.TryGetExtra("CameraShot", out shot));
                Assert.AreEqual("closeup", shot);
                Assert.IsFalse(row.TryGetExtra("EmptyExtra", out shot));
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void TextAssetLoader_TenThousandRows_YieldsDuringParsingAndValidationAndMatchesSync()
        {
            var asset = new TextAsset(BuildCsv(10000));
            try
            {
                var expected = new DialogueRepository(asset);
                DialogueRepository actual = null;
                var completed = 0;
                var loader = new TextAssetDialogueRepositoryLoader(asset, double.MaxValue);
                var loading = loader.Load(result => { actual = (DialogueRepository)result; completed++; }, Assert.Fail);
                var frames = 0;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (loading.MoveNext())
                {
                    frames++;
                    Assert.IsNull(actual, "Do not expose an unvalidated partial repository.");
                    Assert.IsNull(loading.Current);
                }
                timer.Stop();
                // Parsing alone takes about 3 work batches; validation must also yield.
                Assert.Greater(frames, 10);
                Assert.AreEqual(1, completed);
                CollectionAssert.AreEqual(expected.GetAll().Select(Snapshot), actual.GetAll().Select(Snapshot));
                CollectionAssert.AreEqual(expected.ValidationReport.Messages.Select(m => m.ToString()),
                    actual.ValidationReport.Messages.Select(m => m.ToString()));
                Assert.AreEqual(10000, actual.GetAll().Count());
                TestContext.WriteLine("10,000 rows: " + frames + " yields, " + timer.Elapsed.TotalMilliseconds + " ms total CPU/test time.");
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void TextAssetLoader_LongQuotedField_YieldsBeforeFinishingSingleRow()
        {
            var text = new string('x', 2 * 1024 * 1024) + ",\"tail\"\nlast";
            var csv = DialogueCsvCodec.Write(new[] { "Id", "Speaker", "Text", "NextId" },
                new[] { new[] { "1", "A", text, "-1" } });
            var asset = new TextAsset(csv);
            try
            {
                IDialogueRepository result = null;
                var loading = new TextAssetDialogueRepositoryLoader(asset, 0.000001).Load(value => result = value, Assert.Fail);
                var yields = 0;
                while (loading.MoveNext()) { yields++; Assert.IsNull(result); }
                Assert.Greater(yields, 3);
                Assert.AreEqual(text, result.Get(1).Text);
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void TextAssetLoader_CommentsDuplicatesAndMultiline_MatchesSyncOrderAndDiagnostics()
        {
            var asset = new TextAsset("Id,Speaker,Text,NextId,TriggerKey\r\n#comment\r\n" +
                "9,A,\"quoted, \"\"text\"\"\r\nnext\",2,Intro\r\n2,B,End,99,\r\n9,C,Duplicate,-1,\r\n");
            try
            {
                var expected = new DialogueRepository(asset);
                DialogueRepository actual = null;
                Exhaust(new TextAssetDialogueRepositoryLoader(asset).Load(value => actual = (DialogueRepository)value, Assert.Fail));
                CollectionAssert.AreEqual(new[] { 9, 2 }, actual.GetAll().Select(row => row.Id));
                CollectionAssert.AreEqual(expected.GetAll().Select(Snapshot), actual.GetAll().Select(Snapshot));
                CollectionAssert.AreEqual(expected.ValidationReport.Messages.Select(m => m.ToString()),
                    actual.ValidationReport.Messages.Select(m => m.ToString()));
            }
            finally { UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void TextAssetLoader_NullAsset_ReportsOneErrorWithoutCompletion()
        {
            var errors = new List<string>();
            Exhaust(new TextAssetDialogueRepositoryLoader(null).Load(_ => Assert.Fail("Unexpected completion."), errors.Add));
            CollectionAssert.AreEqual(new[] { "CSV TextAsset is null." }, errors);
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void Loader_InvalidFrameBudget_IsRejected(double budget)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TextAssetDialogueRepositoryLoader(null, budget));
            Assert.Throws<ArgumentOutOfRangeException>(() => new FileDialogueRepositoryLoader("unused", budget));
        }

        [Test]
        public void FileLoader_StreamsAndReleasesFileOnCompletion()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, BuildCsv(10000), new UTF8Encoding(true));
                IDialogueRepository result = null;
                Exhaust(new FileDialogueRepositoryLoader(path).Load(value => result = value, Assert.Fail));
                Assert.AreEqual(10000, result.GetAll().Count());
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void FileLoader_DisposingMidLoad_ReleasesFileWithoutCompletion()
        {
            var path = Path.GetTempFileName();
            IEnumerator loading = null;
            try
            {
                File.WriteAllText(path, BuildCsv(10000));
                loading = new FileDialogueRepositoryLoader(path, double.MaxValue).Load(_ => Assert.Fail("Cancelled load completed."), Assert.Fail);
                Assert.IsTrue(loading.MoveNext());
                Assert.IsTrue(loading.MoveNext());
                ((IDisposable)loading).Dispose();
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            finally { (loading as IDisposable)?.Dispose(); File.Delete(path); }
        }

        [Test]
        public void FileLoader_MissingFile_ReportsErrorWithoutCompletion()
        {
            var errors = new List<string>();
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
            Exhaust(new FileDialogueRepositoryLoader(path).Load(_ => Assert.Fail("Unexpected completion."), errors.Add));
            Assert.AreEqual(1, errors.Count);
        }

        private static string BuildCsv(int count)
        {
            var builder = new StringBuilder("Id,Speaker,Text,NextId\n");
            for (var id = 1; id <= count; id++)
                builder.Append(id).Append(",A,Hello,").Append(id == count ? -1 : id + 1).Append('\n');
            return builder.ToString();
        }

        private static string Snapshot(DialogueData row)
        {
            return row.Id + ":" + row.RowNumber + ":" + row.Speaker + ":" + row.Text + ":" + row.NextId + ":" + row.TriggerKey;
        }

        [Test]
        public void CompositeRepository_FindsDataAcrossLoadedRepositories()
        {
            var first = new DialogueRepository(CsvLoader.ParseText<DialogueData>(
                "Id,Speaker,Text,NextId,TriggerKey\n1,A,First,-1,Intro\n").Values);
            var second = new DialogueRepository(CsvLoader.ParseText<DialogueData>(
                "Id,Speaker,Text,NextId,TriggerKey\n10,B,Second,-1,Boss\n").Values);
            var composite = new CompositeDialogueRepository(new[] { first, second });

            Assert.AreEqual("First", composite.Get(1).Text);
            Assert.AreEqual("Second", composite.Get(10).Text);
            Assert.AreEqual(10, composite.GetByTriggerKey("Boss").Id);
        }

        [Test]
        public void CompositeRepositoryLoader_CompletesWithMergedRepository()
        {
            var loader = new CompositeDialogueRepositoryLoader(new IDialogueRepositoryLoader[]
            {
                new FakeLoader(new DialogueRepository(CsvLoader.ParseText<DialogueData>(
                    "Id,Speaker,Text,NextId,TriggerKey\n1,A,First,-1,Intro\n").Values)),
                new FakeLoader(new DialogueRepository(CsvLoader.ParseText<DialogueData>(
                    "Id,Speaker,Text,NextId,TriggerKey\n2,B,Second,-1,Outro\n").Values))
            });

            IDialogueRepository repository = null;
            string error = null;
            Exhaust(loader.Load(result => repository = result, message => error = message));

            Assert.IsNull(error);
            Assert.IsNotNull(repository);
            Assert.AreEqual("Second", repository.GetByTriggerKey("Outro").Text);
        }

        [Test]
        public void CompositeRepositoryLoader_StopsOnLoaderError()
        {
            var loader = new CompositeDialogueRepositoryLoader(new IDialogueRepositoryLoader[]
            {
                new FakeLoader(null, "Missing addressable dialogue asset.")
            });

            IDialogueRepository repository = null;
            string error = null;
            Exhaust(loader.Load(result => repository = result, message => error = message));

            Assert.IsNull(repository);
            Assert.AreEqual("Missing addressable dialogue asset.", error);
        }

        private static void Exhaust(IEnumerator enumerator)
        {
            while (enumerator.MoveNext())
            {
                var nested = enumerator.Current as IEnumerator;
                if (nested != null)
                    Exhaust(nested);
            }
        }

        private sealed class FakeLoader : IDialogueRepositoryLoader
        {
            private readonly IDialogueRepository _repository;
            private readonly string _error;

            public FakeLoader(IDialogueRepository repository, string error = null)
            {
                _repository = repository;
                _error = error;
            }

            public IEnumerator Load(Action<IDialogueRepository> onCompleted, Action<string> onError)
            {
                yield return null;

                if (!string.IsNullOrEmpty(_error))
                {
                    onError(_error);
                    yield break;
                }

                onCompleted(_repository);
            }
        }
    }
}
