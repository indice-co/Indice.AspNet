
using Indice.Services;

namespace Indice.Features.Messages.Core.Events;

/// <summary>The event model used when a new campaign action occurs.</summary>
public class MessageEvent
{
    /// <summary>Gets or sets the unique identifier for the entity.</summary>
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
    public WebhookEventKind Category { get; set; } = WebhookEventKind.Unknown;
    /// <summary>The communication channel.</summary>
    public string Channel { get; set; } = string.Empty;
    /// <summary>The Recipient of the message.</summary>
    public string Recipient { get; set; } = string.Empty;
    /// <summary>Indicates whether the event was successful.</summary>
    public bool Success { get; set; } = false;
    /// <summary>The unique identifier given from the send provider for successful events.</summary>
    public string? ReceiptId { get; set; }
    /// <summary>Indicates that a provider event could not be matched to a campaign message.</summary>
    public bool Orphan { get; set; }
    /// <summary>The date and time when the event occurred.</summary>   
    public DateTimeOffset CreatedOn { get; set; } = DateTimeOffset.UtcNow;
}
/// <summary>The event model used when a new campaign action occurs.</summary>
public enum MessageEventType
{
    /// <summary>The event type used when a new campaign message is created.</summary>
    Created,
    /// <summary>The event type used when a new contact is resolved.</summary>
    Sent,
    /// <summary>The event type used when a message is marked unread by the user.</summary>
    UnRead,
    /// <summary>The event type used when a message is marked as read by the user.</summary>
    Read,
    /// <summary>The event type used when a message is opened by the user.</summary>
    Opened,
    /// <summary>The event type used when a message is marked deleted by the user.</summary>
    Deleted,
    /// <summary>The event type used when a message is marked as delivered by an external provider.</summary>
    Delivered,
}