using System.Text.Json.Serialization;

namespace Indice.Features.Cases.Core.Models;

/// <summary>A co-owner of a case, as seen by the customers that take part in the case.</summary>
public class CaseCoOwnerBase
{
    /// <summary>The user id of the co-owner.</summary>
    public string UserId { get; set; } = null!;
    /// <summary>The first name.</summary>
    public string? FirstName { get; set; }
    /// <summary>The last name.</summary>
    public string? LastName { get; set; }
    /// <summary>The permission of the co-owner on the case.</summary>
    public ContactPermission Permission { get; set; }
}

/// <summary>A co-owner of a case, as seen by the back-office.</summary>
public class CaseCoOwner : CaseCoOwnerBase
{
    /// <summary>The customer id, or the correlation id of an external system.</summary>
    public string? Reference { get; set; }
    /// <summary>The Tax identification number.</summary>
    public string? Tin { get; set; }
    /// <summary>The user that added the co-owner, and when.</summary>
    public AuditMeta AddedBy { get; set; } = null!;
}

/// <summary>
/// The permission level of the contact regarding the case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactPermission
{
    /// <summary>
    /// Reader permission allows the contact to view the case and its details, but not make any modifications.
    /// </summary>
    Reader = 0,
    /// <summary>
    /// Represents a contributor. A contributor can view and make modifications to the case.
    /// </summary>
    Contributor = 1,
    /// <summary>
    /// Represents the owner role. An owner can do everything a contributor can, and can also discard the case while it is a draft.
    /// Co-owners and permissions are managed by the back-office only.
    /// </summary>
    Owner = 2
}
