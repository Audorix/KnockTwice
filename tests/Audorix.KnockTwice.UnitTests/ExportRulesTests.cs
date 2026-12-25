using Audorix.KnockTwice.Application.Exports;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Exports (Phase 79).</summary>
public sealed class ExportRulesTests
{
    [Theory]
    [InlineData("plan.pdf", "plan.pdf")]
    [InlineData("../../etc/passwd", "_.._etc_passwd")]
    [InlineData("a\\b:c?.txt", "a_b_c_.txt")]
    [InlineData("...", "file")]
    public void File_names_stay_inside_the_folder(string name, string expected) => Assert.Equal(expected, ConversationExportBuilder.SafeName(name));

    [Fact]
    public void Long_names_keep_their_extension()
    {
        var name = ConversationExportBuilder.SafeName(new string('a', 200) + ".pdf");
        Assert.Equal((100, true), (name.Length, name.EndsWith(".pdf", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(90, true)]
    [InlineData(0, false)]
    [InlineData(91, false)]
    public void Exports_always_expire(int days, bool valid) => Assert.Equal(valid, new ExportSettings { AvailableDays = days }.Validate().Count == 0);
}
