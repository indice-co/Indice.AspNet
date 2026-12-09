namespace Indice.Features.Cases.Core.Models;

/// <summary>The request payload for creating a new draft case through the my API.</summary>
/// <remarks>Same payload as <see cref="CreateDraftCaseRequest"/>. The <strong>Managed</strong> channel, and its legacy name <strong>Agent</strong>, cannot be set.</remarks>
public class CreateMyDraftCaseRequest : CreateDraftCaseRequest
{
}
