using EmailAutomationStudio.Core.Models;
using MimeKit;

namespace EmailAutomationStudio.Infrastructure.Providers;

public static class MimeMessageBuilder
{
    public static MimeMessage Build(EmailMessageSpec spec)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(spec.SenderName ?? string.Empty, spec.SenderEmail));
        message.To.Add(new MailboxAddress(spec.RecipientName ?? string.Empty, spec.RecipientEmail));

        if (!string.IsNullOrWhiteSpace(spec.ReplyTo))
        {
            message.ReplyTo.Add(MailboxAddress.Parse(spec.ReplyTo));
        }

        message.Subject = spec.Subject ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(spec.CampaignId))
        {
            message.Headers.Add("X-EmailStudio-CampaignId", spec.CampaignId);
        }

        if (!string.IsNullOrWhiteSpace(spec.RecipientId))
        {
            message.Headers.Add("X-EmailStudio-RecipientId", spec.RecipientId);
        }

        var builder = new BodyBuilder
        {
            TextBody = spec.BodyText ?? string.Empty
        };

        if (spec.IsHtml && !string.IsNullOrWhiteSpace(spec.BodyHtml))
        {
            builder.HtmlBody = spec.BodyHtml;
        }

        foreach (var path in spec.AttachmentPaths)
        {
            if (File.Exists(path))
            {
                builder.Attachments.Add(path);
            }
        }

        message.Body = builder.ToMessageBody();
        return message;
    }
}
