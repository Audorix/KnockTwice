using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Domain.Attachments;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>The restore window (Phase 78).</summary>
public sealed class DeletedMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_ready_files_are_retained_and_restored()
    {
        var file = Attachment.Begin(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ab/key", "plan.pdf", Now);
        file.Retain(Now);
        Assert.Equal(AttachmentStatus.Deleted, file.Status);
        file.Restore();
        Assert.Equal(AttachmentStatus.Deleted, file.Status);

        file = Attachment.Begin(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "ab/key", "plan.pdf", Now);
        file.Stored(10, "application/pdf", "00");
        file.MarkReady(Now);
        file.Retain(Now.AddDays(1));
        Assert.Equal((AttachmentStatus.Retained, false, Now.AddDays(1)), (file.Status, file.IsReady, file.DeletedAtUtc!.Value));
        file.Restore();
        Assert.Equal((AttachmentStatus.Ready, (DateTimeOffset?)null), (file.Status, file.DeletedAtUtc));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(365, true)]
    [InlineData(-1, false)]
    [InlineData(366, false)]
    public void The_window_is_0_to_365_days(int days, bool valid) =>
        Assert.Equal(valid, new RetentionSettings { DeletedMessageDays = days }.Validate().Count == 0);
}
