using System.Text.Json.Serialization;
using Indice.Features.Cases.Core.Models;

namespace Indice.Features.Cases.Core.Data.Models;

/// <summary>
/// Represents a co-ownership association between a case and a co-owner contact.
/// </summary>
/// <remarks>Stores the identifiers and navigation data needed to link a case to a co-owner in the data
/// model.</remarks>
public class DbCaseCoOwner
{
    /// <summary>
    /// The id of the case
    /// </summary>
    public Guid CaseId { get; set; }
    /// <summary>The related user id</summary>
    public string UserId { get; set; } = null!;
    /// <summary>Can be the customer id or something related to an external system correlation id</summary>
    /// <remarks>In case of non external system this should be the same as the userid</remarks>
    public string? Reference { get; set; }
    /// <summary>The first name</summary>
    public string? FirstName { get; set; }
    /// <summary>The last name</summary>
    public string? LastName { get; set; }
    /// <summary>The Tax identification number</summary>
    public string? Tin { get; set; }
    /// <summary>The permission level of the contact</summary>
    public ContactPermission Permission { get; set; } = ContactPermission.Reader;
    /// <summary>full name</summary>
    public string FullName => $"{FirstName} {LastName}"; // this is an unmapped EFCore property, do not use for querying
    /// <summary>
    /// The back-office user that added the co-owner, and when
    /// </summary>
    public AuditMeta AddedBy { get; set; } = null!;
}
