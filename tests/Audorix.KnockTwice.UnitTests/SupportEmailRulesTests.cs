using Audorix.KnockTwice.Application.SupportEmail;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Widgets;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Phase 61, email pilot: support addresses, email details on a case, quoted text.</summary>
public sealed class SupportEmailRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_widget_keeps_its_support_address_in_lower_case()
    {
        var widget = Widget.Create(Guid.NewGuid(), Guid.NewGuid(), "Shop", Guid.NewGuid(), "protected", Now);
        Assert.True(widget.SetInboundEmail(" Support@Shop.Example ", Now));
        Assert.Equal("support@shop.example", widget.InboundEmail);
        Assert.False(widget.SetInboundEmail("support@shop.example", Now));
        foreach (var invalid in new[] { "support@", "support@shop", "Shop <support@shop.example>", "a b@shop.example" })
        {
            Assert.Equal("widget_inbound_email_invalid", Assert.Throws<DomainRuleException>(() => widget.SetInboundEmail(invalid, Now)).Code);
        }

        Assert.True(widget.SetInboundEmail("", Now));
        Assert.Null(widget.InboundEmail);
    }

    [Fact]
    public void A_case_remembers_the_first_subject_and_the_latest_email()
    {
        var conversation = Conversation.CreateWebsite(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Dora", Guid.NewGuid(), Now);
        conversation.RecordInboundEmail("  Order   42 ", "<m1@example.org>", startsCase: true);
        conversation.RecordInboundEmail("Re: something else", "<m2@example.org>", startsCase: false);
        Assert.Equal((true, "Order 42", "<m2@example.org>"), (conversation.StartedByEmail, conversation.EmailSubject, conversation.LastEmailMessageId));

        var visitor = Visitor.CreateEmail(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Dora", "dora@example.org", Now);
        Assert.Equal((true, false, "dora@example.org"), (visitor.ViaEmail, visitor.IsIdentified, visitor.Email));
    }

    [Theory]
    [InlineData("Thanks!\n\nOn Mon, 30 Nov 2026 at 10:00, Ana <ana@shop.example> wrote:\n> It ships today.", "Thanks!")]
    [InlineData("Gracias\nEl lun, 30 nov 2026, Ana escribió:\n> Hoy", "Gracias")]
    [InlineData("Line one\nLine two\n> quoted\nafter", "Line one\nLine two")]
    [InlineData("Hello\n-- \nDora Diaz\nCEO", "Hello")]
    [InlineData("See below\n-----Original Message-----\nFrom: x", "See below")]
    [InlineData("  Only text  ", "Only text")]
    public void Quoted_earlier_mail_and_signatures_are_cut(string text, string expected) =>
        Assert.Equal(expected, SupportEmailService.StripQuoted(text));
}
