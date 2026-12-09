using Azure;
using Azure.Communication.Email;
using FqOfficeReservation.Application;
using Microsoft.Extensions.Options;
using AppEmail = FqOfficeReservation.Application.EmailMessage;

namespace FqOfficeReservation.Infrastructure;

/// <summary>Configuration section "Email".</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    /// <summary>Connection string of the Azure Communication Services resource (alternative: AcsEndpoint + managed identity).</summary>
    public string? AcsConnectionString { get; set; }
    /// <summary>e.g. https://my-acs.switzerland.communication.azure.com – used with the app's managed identity.</summary>
    public string? AcsEndpoint { get; set; }
    /// <summary>Verified sender, e.g. DoNotReply@xxxx.azurecomm.net or buero@firma.ch (custom domain).</summary>
    public string SenderAddress { get; set; } = "";
    public string? ReplyTo { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AcsConnectionString) || !string.IsNullOrWhiteSpace(AcsEndpoint);
}

public sealed class AcsEmailSender(EmailClient client, IOptions<EmailOptions> options, ILogger<AcsEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(AppEmail message, CancellationToken ct = default)
    {
        var o = options.Value;
        var content = new EmailContent(message.Subject) { Html = message.Html, PlainText = message.Text };
        var recipients = new EmailRecipients(
            message.To.Select(a => new EmailAddress(a)),
            message.Cc.Select(a => new EmailAddress(a)));
        var mail = new Azure.Communication.Email.EmailMessage(o.SenderAddress, recipients, content);
        if (!string.IsNullOrWhiteSpace(o.ReplyTo)) mail.ReplyTo.Add(new EmailAddress(o.ReplyTo));

        // Started = accepted by ACS; delivery continues asynchronously so the user does not wait.
        var operation = await client.SendAsync(WaitUntil.Started, mail, ct);
        logger.LogInformation("E-Mail '{Subject}' an {To} übergeben (Operation {Id}).", message.Subject, string.Join(", ", message.To), operation.Id);
    }
}
