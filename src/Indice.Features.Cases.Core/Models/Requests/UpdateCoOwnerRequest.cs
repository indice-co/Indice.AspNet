namespace Indice.Features.Cases.Core.Models.Requests;

/// <summary>The request to change the permission of a co-owner of a case.</summary>
public class UpdateCoOwnerRequest
{
    /// <summary>The user id of the co-owner to update.</summary>
    public string UserId { get; set; } = null!;

    /// <summary>The permission to give to the co-owner.</summary>
    public ContactPermission Permission { get; set; }
}
