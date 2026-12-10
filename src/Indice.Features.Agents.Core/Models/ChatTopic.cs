namespace Indice.Features.Agents.Core.Models;

/// <summary>Represents the topic of a conversation.</summary>
/// <remarks>
/// Only honoured when the conversation is created; it is persisted with the conversation and applies to every turn.
/// <list type="bullet">
/// <item><see cref="ReferenceId"/> (the <c>refid</c> query string parameter) grounds the workflow on a record of an external
/// system (e.g. a case number), so it can skip discovering the purpose of the visit.</item>
/// <item><see cref="Category"/> (the <c>category</c> query string parameter) scopes knowledge base retrieval.</item>
/// </list>
/// </remarks>
public class ChatTopic
{
    /// <summary>The identifier of a record in an external system.</summary>
    public string? ReferenceId { get; set; }
    /// <summary>The kind of record <see cref="ReferenceId"/> points at (the <c>reftype</c> query string parameter), e.g. <c>ServicePickup</c>.</summary>
    public string? ReferenceType { get; set; }
    /// <summary>
    /// The knowledge base category the conversation is grounded on (the <c>category</c> query string parameter), e.g. <c>Acme/Faq</c>.
    /// Categories are paths: knowledge retrieval only considers documents whose category is this path or is nested under it,
    /// so <c>Acme</c> broadens to everything under <c>Acme/</c> while never matching <c>AcmeCorp</c>.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>Returns an empty <see cref="ChatTopic"/> instance.</summary>
    public static ChatTopic Empty => new();
}