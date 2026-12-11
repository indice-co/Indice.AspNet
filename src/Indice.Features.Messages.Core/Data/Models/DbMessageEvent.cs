using Indice.Services;

namespace Indice.Features.Messages.Core.Data.Models;

/// <summary>Campaign Event entity.</summary>
public class DbMessageEvent
{
    /// <summary>The unique identifier of the campaign event.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The unique identifier of the associated campaign.</summary>
    public Guid CampaignId { get; set; }
    /// <summary>The title of the message.</summary>
    public string Title { get; set; } = string.Empty;
    /// <summary>The unique identifier of the associated contact.</summary>
    public Guid ContactId { get; set; }
    /// <summary>The unique identifier of the message.</summary>
    public Guid? MessageId { get; set; }
    /// <summary>The type of the event.</summary>
    public string Type { get; set; } = string.Empty;
    /// <summary>The provider-independent kind of the event.</summary>
    public WebhookEventKind? Category { get; set; } = WebhookEventKind.Unknown;
    /// <summary>The communication channel.</summary>
    public string Channel { get; set; } = string.Empty;
    /// <summary>The recipient depending on the channel.</summary>
    /// <remarks>Phone number for sms, email for email or recipient Id for other channels.</remarks>
    public string Recipient { get; set; } = string.Empty;
    /// <summary>Indicates whether the event was successful.</summary>
    public bool Success { get; set; } = false;
    /// <summary>The unique identifier given from the send provider for successful events.</summary>
    public string? ReceiptId { get; set; }
    /// <summary>
    /// Indicates a provider (webhook) event that could not be matched to a sent campaign message, so its <see cref="CampaignId"/> and <see cref="ContactId"/> are <see cref="Guid.Empty"/>.
    /// Orphan events are excluded from the dashboard and the analytics.
    /// </summary>
    public bool Orphan { get; set; }

    /// <summary>The date and time when the event occurred.</summary>   
    public DateTimeOffset CreatedOn { get; set; } = DateTimeOffset.UtcNow;
}
