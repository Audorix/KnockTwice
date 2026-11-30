using System.Text.RegularExpressions;
using Audorix.KnockTwice.Application.SupportEmail;
using MimeKit;

namespace Audorix.KnockTwice.Infrastructure.Email;

/// <summary>
/// Phase 61: reads a raw email (RFC 5322) with MimeKit. Recipients come from To, Cc, Delivered-To and
/// X-Original-To (providers put the routed address in one of them). The text part is preferred; an
/// HTML-only email is reduced to text. Attachments are not imported in the pilot.
/// </summary>
internal sealed partial class MimeInboundEmailParser : IInboundEmailParser
{
    public InboundEmail? Parse(Stream raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        MimeMessage message;
        try
        {
            message = MimeMessage.Load(raw);
        }
        catch (FormatException)
        {
            return null;
        }

        using (message)
        {
            var from = message.From.Mailboxes.FirstOrDefault();
            if (from?.Address is not { Length: > 0 } fromAddress)
            {
                return null;
            }

            var recipients = message.To.Mailboxes.Concat(message.Cc.Mailboxes).Select(m => m.Address)
                .Concat(message.Headers.Where(h => h.Field is "Delivered-To" or "X-Original-To" or "Envelope-To").Select(h => h.Value.Trim().Trim('<', '>')))
                .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
            var threadIds = message.References.Select(Bracket).ToList();
            if (message.InReplyTo is { Length: > 0 } inReplyTo)
            {
                threadIds.Insert(0, Bracket(inReplyTo));
            }

            var text = message.TextBody;
            if (string.IsNullOrWhiteSpace(text) && message.HtmlBody is { } html)
            {
                text = System.Net.WebUtility.HtmlDecode(Tags().Replace(LineBreaks().Replace(html, "\n"), string.Empty));
            }

            // RFC 3834 and common bulk markers: never answer or import auto-replies.
            var auto = message.Headers["Auto-Submitted"] is { } submitted && !submitted.Trim().Equals("no", StringComparison.OrdinalIgnoreCase)
                || message.Headers.Contains("X-Autoreply") || message.Headers.Contains("X-Autorespond")
                || (message.Headers["Precedence"]?.Trim().ToLowerInvariant() is "bulk" or "junk" or "auto_reply");

            return new InboundEmail(fromAddress.Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(from.Name) ? null : from.Name.Trim(), recipients,
                message.Subject, message.MessageId is { Length: > 0 } id ? Bracket(id) : null, threadIds.Distinct(StringComparer.Ordinal).ToList(), text, auto);
        }
    }

    private static string Bracket(string id) => id.StartsWith('<') ? id : $"<{id}>";

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Tags();

    [GeneratedRegex(@"<\s*(br|/p|/div|/li)\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();
}
