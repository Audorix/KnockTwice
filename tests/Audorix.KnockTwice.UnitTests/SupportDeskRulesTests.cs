using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Domain.Widgets;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Phase 56: business hours, case numbers and reply addresses.</summary>
public sealed class SupportDeskRulesTests
{
    private static readonly TimeZoneInfo Madrid = TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private static WeeklyHours Weekdays() => WeeklyHours.Create(
        new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }.Select(d => (d, "09:00", "17:00")));

    [Fact]
    public void Business_hours_are_read_in_the_widget_time_zone()
    {
        Assert.Equal(DayOfWeek.Monday, Monday.DayOfWeek);
        var hours = Weekdays();
        Assert.True(hours.IsOpen(Monday, Madrid)); // 13:00 in Madrid
        Assert.Null(hours.NextOpening(Monday, Madrid));

        var evening = Monday.AddHours(4).AddMinutes(30); // 17:30 in Madrid
        Assert.False(hours.IsOpen(evening, Madrid));
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 8, 0, 0, TimeSpan.Zero), hours.NextOpening(evening, Madrid));

        var friday = new DateTimeOffset(2026, 11, 27, 17, 0, 0, TimeSpan.Zero); // 18:00 Friday: closed until Monday
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero), hours.NextOpening(friday, Madrid));
        Assert.False(hours.IsOpen(friday.AddDays(1), Madrid));
    }

    [Fact]
    public void An_opening_inside_a_daylight_saving_gap_moves_to_the_first_valid_time()
    {
        // Madrid skips 02:00-03:00 on 28 March 2027; Sunday hours from 02:30 open at 03:00 (01:00 UTC).
        var hours = WeeklyHours.Create([(DayOfWeek.Sunday, "02:30", "05:00")]);
        var saturday = new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.Zero), hours.NextOpening(saturday, Madrid));
    }

    [Fact]
    public void Business_hours_round_trip_and_reject_unclear_input()
    {
        var hours = WeeklyHours.Create([(DayOfWeek.Sunday, "10:00", "14:00"), (DayOfWeek.Monday, "00:00", "24:00")]);
        Assert.Equal("mon=00:00-24:00,sun=10:00-14:00", hours.Serialize());
        Assert.Equal(hours.Serialize(), WeeklyHours.Parse(hours.Serialize()).Serialize());

        foreach (var (opens, closes) in new[] { ("9:00", "17:00"), ("17:00", "09:00"), ("09:00", "09:00"), ("09:00", "24:30"), ("24:00", "24:00"), ("09:60", "10:00") })
        {
            Assert.Equal("widget_business_hours_invalid", Assert.Throws<DomainRuleException>(() => WeeklyHours.Create([(DayOfWeek.Monday, opens, closes)])).Code);
        }

        Assert.Equal("widget_business_hours_invalid", Assert.Throws<DomainRuleException>(() =>
            WeeklyHours.Create([(DayOfWeek.Monday, "09:00", "12:00"), (DayOfWeek.Monday, "13:00", "17:00")])).Code);
        Assert.Equal("widget_business_hours_empty", Assert.Throws<DomainRuleException>(() => WeeklyHours.Create([])).Code);
    }

    [Fact]
    public void A_widget_without_hours_is_always_open_and_needs_a_known_time_zone()
    {
        var widget = Widget.Create(Guid.NewGuid(), Guid.NewGuid(), "Shop", Guid.NewGuid(), "protected", Monday);
        Assert.True(widget.IsOpenAt(Monday.AddHours(10)));
        Assert.Null(widget.NextOpeningAfter(Monday.AddHours(10)));

        widget.SetBusinessHours(Weekdays(), "Europe/Madrid", Monday);
        Assert.Equal("Europe/Madrid", widget.TimeZone);
        Assert.False(widget.IsOpenAt(Monday.AddHours(10)));
        Assert.NotNull(widget.NextOpeningAfter(Monday.AddHours(10)));

        Assert.Equal("widget_time_zone_invalid", Assert.Throws<DomainRuleException>(() => widget.SetBusinessHours(null, "Mars/Olympus", Monday)).Code);
        widget.SetBusinessHours(null, null, Monday); // keeps the zone
        Assert.Equal(("Europe/Madrid", (string?)null), (widget.TimeZone, widget.BusinessHours));
    }

    [Fact]
    public void Website_conversations_keep_their_first_case_number_and_a_valid_reply_address()
    {
        var conversation = Conversation.CreateWebsite(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Visitor", Guid.NewGuid(), Monday);
        conversation.AssignCaseNumber(41);
        conversation.AssignCaseNumber(42);
        Assert.Equal(41, conversation.CaseNumber);

        Assert.True(conversation.SetReplyEmail(" dora@example.org "));
        Assert.Equal("dora@example.org", conversation.ReplyEmail);
        Assert.False(conversation.SetReplyEmail("dora@example.org"));
        foreach (var invalid in new[] { "dora", "dora@", "dora@example", "Dora <dora@example.org>", "do ra@example.org", new string('a', 250) + "@x.org" })
        {
            Assert.Equal("reply_email_invalid", Assert.Throws<DomainRuleException>(() => conversation.SetReplyEmail(invalid)).Code);
        }

        Assert.True(conversation.SetReplyEmail(" "));
        Assert.Null(conversation.ReplyEmail);
    }

    [Fact]
    public void Cases_start_normal_and_only_website_cases_take_a_priority()
    {
        var conversation = Conversation.CreateWebsite(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Visitor", Guid.NewGuid(), Monday);
        Assert.Equal(SupportPriority.Normal, conversation.SupportPriority);
        Assert.True(conversation.SetSupportPriority(SupportPriority.Urgent));
        Assert.False(conversation.SetSupportPriority(SupportPriority.Urgent));
        Assert.Equal("support_priority_invalid", Assert.Throws<DomainRuleException>(() => conversation.SetSupportPriority((SupportPriority)9)).Code);
        var group = Conversation.CreateGroup(Guid.NewGuid(), ConversationScope.Organization, Guid.NewGuid(), "Team", Guid.NewGuid(), Monday);
        Assert.Throws<DomainRuleException>(() => group.SetSupportPriority(SupportPriority.High));
    }

    [Fact]
    public void Tags_are_kept_trimmed_in_lower_case_without_duplicates()
    {
        var conversation = Conversation.CreateWebsite(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Visitor", Guid.NewGuid(), Monday);
        Assert.True(conversation.SetSupportTags(["  Late   Delivery ", "billing", "BILLING", "", null]));
        Assert.Equal(["late delivery", "billing"], conversation.Tags);
        Assert.False(conversation.SetSupportTags(["late delivery", "Billing"]));
        Assert.Equal("support_tag_invalid", Assert.Throws<DomainRuleException>(() => conversation.SetSupportTags([new string('x', 33)])).Code);
        Assert.Equal("support_tag_invalid", Assert.Throws<DomainRuleException>(() => conversation.SetSupportTags(["#12"])).Code);
        Assert.Equal("support_tags_too_many", Assert.Throws<DomainRuleException>(() => conversation.SetSupportTags(Enumerable.Range(1, 11).Select(i => $"t{i}"))).Code);
        Assert.Equal(["late delivery", "billing"], conversation.Tags);
        Assert.True(conversation.SetSupportTags([]));
        Assert.Empty(conversation.Tags);
    }

    [Fact]
    public void Saved_replies_need_a_title_and_text()
    {
        var reply = SavedReply.Create(Guid.NewGuid(), Guid.NewGuid(), "  Password   reset ", "Hi {{customer}},\r\nuse the link.\n", Guid.NewGuid(), Monday);
        Assert.Equal(("Password reset", "Hi {{customer}},\nuse the link."), (reply.Title, reply.Body));
        var editor = Guid.NewGuid();
        reply.Update("Reset", "New text", editor, Monday.AddHours(1));
        Assert.Equal((editor, Monday.AddHours(1)), (reply.UpdatedByUserId, reply.UpdatedAtUtc));
        Assert.Equal("saved_reply_title_required", Assert.Throws<DomainRuleException>(() => reply.Update(" ", "x", editor, Monday)).Code);
        Assert.Equal("saved_reply_title_too_long", Assert.Throws<DomainRuleException>(() => reply.Update(new string('t', 81), "x", editor, Monday)).Code);
        Assert.Equal("saved_reply_body_required", Assert.Throws<DomainRuleException>(() => reply.Update("t", "  ", editor, Monday)).Code);
        Assert.Equal("saved_reply_body_invalid", Assert.Throws<DomainRuleException>(() => reply.Update("t", new string('b', 4001), editor, Monday)).Code);
    }

    [Fact]
    public void First_reply_targets_default_per_priority_and_stay_within_a_week()
    {
        var organization = Organization.Create(Guid.NewGuid(), "Shop", Guid.NewGuid(), Monday);
        Assert.Equal(
            (TimeSpan.FromDays(1), TimeSpan.FromHours(4), TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)),
            (organization.SupportTargetFor(SupportPriority.Low), organization.SupportTargetFor(SupportPriority.Normal),
                organization.SupportTargetFor(SupportPriority.High), organization.SupportTargetFor(SupportPriority.Urgent)));
        organization.SetSupportTargets(600, 120, 30, 5);
        Assert.Equal(TimeSpan.FromMinutes(5), organization.SupportTargetFor(SupportPriority.Urgent));
        Assert.Equal("support_target_invalid", Assert.Throws<DomainRuleException>(() => organization.SetSupportTargets(0, 120, 30, 5)).Code);
        Assert.Equal("support_target_invalid", Assert.Throws<DomainRuleException>(() => organization.SetSupportTargets(10081, 120, 30, 5)).Code);
        Assert.Equal(TimeSpan.FromMinutes(600), organization.SupportTargetFor(SupportPriority.Low));
    }

    [Fact]
    public void The_first_reply_is_recorded_once_and_only_for_website_cases()
    {
        var conversation = Conversation.CreateWebsite(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Visitor", Guid.NewGuid(), Monday);
        Assert.Null(conversation.FirstResponseAtUtc);
        Assert.True(conversation.RecordFirstResponse(Monday.AddMinutes(3)));
        Assert.False(conversation.RecordFirstResponse(Monday.AddMinutes(9)));
        Assert.Equal(Monday.AddMinutes(3), conversation.FirstResponseAtUtc);
        var group = Conversation.CreateGroup(Guid.NewGuid(), ConversationScope.Organization, Guid.NewGuid(), "Team", Guid.NewGuid(), Monday);
        Assert.False(group.RecordFirstResponse(Monday));
        Assert.Null(group.FirstResponseAtUtc);
    }
}
