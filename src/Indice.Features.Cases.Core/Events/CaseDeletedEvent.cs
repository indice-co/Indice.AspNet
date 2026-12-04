using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Events;

/// <summary>Published after a draft case is discarded. The case no longer exists when the event is handled.</summary>
public class CaseDeletedEvent : ICaseEvent
{
    /// <summary>The case identifier.</summary>
    public Guid CaseId { get; set; }
    /// <summary>The user that discarded the case, and when.</summary>
    public AuditMeta DeletedBy { get; set; } = null!;
}
