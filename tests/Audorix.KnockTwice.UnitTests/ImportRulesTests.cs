using System.IO.Compression;
using System.Text;
using Audorix.KnockTwice.Application.Importing;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Reading a Slack export (Phase 80).</summary>
public sealed class ImportRulesTests
{
    private const string Users = """[{"id":"U1","name":"ana","profile":{"display_name":"Ana","email":"ana@example.org"}},{"id":"U2","name":"bob","profile":{"real_name":"Bob Old"}}]""";
    private const string Channels = """[{"id":"C1","name":"general","created":1600000000,"members":["U1","U2"],"purpose":{"value":"All of us"}}]""";

    [Theory]
    [InlineData("Hi <@U1>, see <https://example.org/a?b=1&amp;c=2|the *plan*>", "Hi @Ana, see [the *plan*](https://example.org/a?b=1&c=2)")]
    [InlineData("*bold* and ~gone~ and _soft_", "**bold** and ~~gone~~ and _soft_")]
    [InlineData("2*3*4 = 24", "2*3*4 = 24")]
    [InlineData("`*not bold*` &lt;b&gt;", "`*not bold*` <b>")]
    [InlineData("<#C1|general> <!here> <!subteam^S1|@crew>", "#general @here @crew")]
    [InlineData("<@U9> <https://example.org>", "@U9 https://example.org")]
    [InlineData("<javascript:alert(1)|click>", "click (javascript:alert(1))")]
    [InlineData("<mailto:a@example.org|a@example.org>", "a@example.org")]
    public void Markup_becomes_the_markup_used_here(string slack, string expected) =>
        Assert.Equal(expected, SlackText.ToMarkdown(slack, id => id == "U1" ? "Ana" : null));

    [Fact]
    public async Task Every_record_is_either_a_message_or_has_a_reason()
    {
        using var export = await OpenAsync(
            ("users.json", Users), ("channels.json", Channels), ("dms.json", """[{"id":"D1"}]"""), ("mpims.json", """[{"id":"G1"}]"""),
            ("general/2020-09-14.json", """
            [{"type":"message","user":"U2","text":"second","ts":"1600000002.000100"},
             {"type":"message","user":"U1","text":"first","ts":"1600000001.000100","reactions":[{"name":"wave"}]},
             {"type":"message","subtype":"channel_join","user":"U2","text":"joined","ts":"1600000003.000100"},
             {"type":"message","subtype":"tombstone","text":"This message was deleted.","ts":"1600000004.000100"},
             {"type":"message","user":"U1","text":" ","ts":"1600000005.000100"},
             {"type":"message","text":"who","ts":"1600000006.000100"},
             {"type":"message","user":"U1","text":"no time"},
             {"type":"message","user":"U1","text":"future","ts":"99999999999.000100"},
             {"type":"message","user":"U1","text":"again","ts":"1600000006.000100"}]
            """),
            ("general/2020-09-15.json", "not json"),
            ("general/2020-09-16.json", """
            [{"type":"message","user":"U1","text":"the plan","ts":"1600100000.000100","files":[{"name":"plan.pdf"}],"edited":{"ts":"1600100009.000000"}},
             {"type":"message","subtype":"bot_message","bot_id":"B1","username":"Builds","text":"","attachments":[{"fallback":"Build ok"}],"ts":"1600100001.000100","thread_ts":"1600100000.000100"}]
            """));
        var records = new List<SlackRecord>();
        await foreach (var record in export.ReadChannelAsync(export.Channels[0], TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        var messages = records.Select(r => r.Message).OfType<SlackMessage>().ToList();
        Assert.Equal(["first", "second", "the plan\n📎 plan.pdf", "Build ok"], messages.Select(m => m.Text));
        Assert.Equal(("bot:B1", "Builds", messages[2].Position), (messages[3].AuthorKey, messages[3].AuthorName, messages[3].ThreadPosition));
        Assert.Equal(1, messages[0].Reactions);
        Assert.Equal(["deleted", "duplicate", "empty", "file", "invalid", "invalid", "no_author", "system", "unreadable"],
            records.Select(r => r.Skipped?.Reason).OfType<string>().Order(StringComparer.Ordinal));
        Assert.Equal((2, "All of us"), (export.DirectConversations, export.Channels[0].Description));
    }

    [Fact]
    public async Task Other_files_are_refused()
    {
        Assert.Equal("import_not_slack_export", (await Assert.ThrowsAsync<ImportFileException>(() => OpenAsync(("notes.txt", "hello")))).Code);
        Assert.Equal("import_file_unreadable", (await Assert.ThrowsAsync<ImportFileException>(() => OpenAsync(("users.json", "{}"), ("channels.json", "[]")))).Code);
        using var text = new MemoryStream(Encoding.UTF8.GetBytes("not a zip"));
        Assert.Equal("import_not_slack_export",
            (await Assert.ThrowsAsync<ImportFileException>(() => SlackExport.OpenAsync(text, TestContext.Current.CancellationToken))).Code);
    }

    private static async Task<SlackExport> OpenAsync(params (string Name, string Content)[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                await writer.WriteAsync(content);
            }
        }

        stream.Position = 0;
        return await SlackExport.OpenAsync(stream, TestContext.Current.CancellationToken);
    }
}
