using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace kkmia.TalkSystem.Tests
{
    public sealed class CsvCodecTests
    {
        [Test]
        public void ParseReader_PreservesBomMultilineLineNumbersBlankCellsAndFirstDuplicate()
        {
            var csv = "\uFEFFId,Speaker,Text,NextId\r\n\r\n#comment\r\n" +
                "9,,\"Hello, \"\"world\"\"\r\nnext\",2\r\n2,B,End,-1\r\n9,C,Duplicate,-1";
            using (var reader = new StreamingOnlyReader(csv))
            {
                var rows = CsvLoader.ParseReader<DialogueData>(reader);
                Assert.AreEqual(2, rows.Count);
                Assert.AreEqual(string.Empty, rows[9].Speaker);
                Assert.AreEqual("Hello, \"world\"\r\nnext", rows[9].Text);
                Assert.AreEqual(4, rows[9].RowNumber);
                Assert.AreEqual(6, rows[2].RowNumber);
                Assert.AreEqual(-1, reader.Peek(), "The caller still owns the open reader.");
            }
        }

        [Test]
        public void ParseReader_MalformedNumber_LogsAndContinuesWithNextRecord()
        {
            LogAssert.Expect(LogType.Error, new Regex("CsvLoader:.*"));
            using (var reader = new StringReader("Id,Speaker,Text,NextId\ninvalid,A,Bad,-1\n2,B,Good,-1\n"))
            {
                var rows = CsvLoader.ParseReader<DialogueData>(reader);
                Assert.AreEqual(1, rows.Count);
                Assert.AreEqual("Good", rows[2].Text);
            }
        }

        [Test]
        public void Parse_UnclosedQuote_ReportsPhysicalStartLine()
        {
            var document = DialogueCsvCodec.Parse("Id,Speaker,Text,NextId\n\n1,A,\"unterminated\ntext");
            Assert.AreEqual(3, document.Rows.Single().RowNumber);
            Assert.AreEqual(3, document.Diagnostics.Messages.Single().RowNumber);
            Assert.IsTrue(document.Diagnostics.HasErrors);
        }

        [Test]
        public void ParseReader_NullReader_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => CsvLoader.ParseReader<DialogueData>(null));
        }

        private sealed class StreamingOnlyReader : StringReader
        {
            public StreamingOnlyReader(string value) : base(value) { }
            public override string ReadToEnd() { throw new InvalidOperationException("Must stream records."); }
            public override string ReadLine() { throw new InvalidOperationException("Quoted records may span lines."); }
        }

        [Test]
        public void Parse_QuotedComma_LoadsAsSingleField()
        {
            var csv = "Id,Speaker,Text,NextId\n1,A,\"Hello, world\",-1\n";
            var result = CsvLoader.ParseText<DialogueData>(csv);

            Assert.AreEqual("Hello, world", result[1].Text);
        }

        [Test]
        public void Write_ThenParse_RoundTripsEscapedQuotesAndMultilineText()
        {
            var headers = new[] { "Id", "Speaker", "Text", "NextId" };
            var rows = new[]
            {
                new[] { "1", "A", "He said \"Hi\"\nNext line", "-1" }
            };

            var csv = DialogueCsvCodec.Write(headers, rows);
            var result = CsvLoader.ParseText<DialogueData>(csv);

            Assert.AreEqual("He said \"Hi\"\nNext line", result[1].Text);
        }

        [Test]
        public void Parse_OptionalExtendedColumns_LoadsChoicesAndEventKey()
        {
            var csv = "Id,Speaker,Text,NextId,EmotionKey,TriggerKey,ConditionKey,EventKey,Choices,AutoNextSeconds\n" +
                      "1,A,Choose,-1,,,,open_shop,\"Buy->2|Leave->3\",0.5\n" +
                      "2,A,Buy,-1,,,,,,\n" +
                      "3,A,Leave,-1,,,,,,\n";

            var data = CsvLoader.ParseText<DialogueData>(csv)[1];

            Assert.AreEqual("open_shop", data.EventKey);
            Assert.AreEqual(2, data.GetChoices().Count);
            Assert.AreEqual(0.5f, data.AutoNextSeconds);
        }

        [Test]
        public void Parse_ProgressColumns_LoadsMarkers()
        {
            var csv = DialogueCsvCodec.Write(DialogueSchema.FullHeaders, new[]
            {
                new[]
                {
                    "1", "A", "Progress", "-1", string.Empty, string.Empty, string.Empty,
                    string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                    string.Empty, string.Empty, string.Empty, "chapter_1", "route_a", "ending_good"
                }
            });

            var data = CsvLoader.ParseText<DialogueData>(csv)[1];

            Assert.AreEqual("chapter_1", data.ChapterKey);
            Assert.AreEqual("route_a", data.RouteKey);
            Assert.AreEqual("ending_good", data.EndingKey);
        }
    }
}
