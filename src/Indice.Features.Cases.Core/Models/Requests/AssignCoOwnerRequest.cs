
namespace Indice.Features.Cases.Core.Models.Requests;

/// <summary>
/// The request to assign a co-owner to a case.
/// </summary>
public class AssignCoOwnerRequest
{
    /// <summary>
    /// The co-owner to assign to the case.
    /// </summary>
    public ContactMeta CoOwner { get; set; } = null!;

    /// <summary>
    /// The permission to give to the co-owner. Defaults to <see cref="ContactPermission.Reader"/>.
    /// </summary>
    public ContactPermission Permission { get; set; } = ContactPermission.Reader;
}
