using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Services;
using Indice.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Indice.Features.Cases.Core;

/// <summary>Cases core Options and settings</summary>
public class CasesOptions
{
    /// <summary>creates default options</summary>
    public CasesOptions() { }


    /// <summary>creates default options with the ability to register custom services</summary>
    public CasesOptions(IServiceCollection services) { 
        Services = services ?? throw new ArgumentNullException(nameof(services));
    }

    internal IServiceCollection Services { get; set; } = null!;

    /// <summary>The default scope name to be used for Cases API. Defaults to <strong>cases</strong>.</summary>
    public string RequiredScope { get; set; } = CasesCoreConstants.DefaultScopeName;
    /// <summary>The default scope name to be used for Cases API. Defaults to <strong>cases</strong>.</summary>
    public bool ByPassAccessRulesForElevatedUsers { get; set; } = true;

    /// <summary>Enables the Case `ReferenceNumber` feature. Defaults to <see langword="true"/>.</summary>
    public bool ReferenceNumberEnabled { get; set; } = true;
    /// <summary>
    /// Display name used in customer timelines for back-office authors. Defaults to <c>Case team</c>.
    /// To translate it, add a resource with this value as its name to the <c>CaseSharedResource</c> resources of the host. Without one the value itself is shown.
    /// </summary>
    public string CustomerTimelineStaffDisplayName { get; set; } = "Case team";
    /// <summary>Maximum customer comment length in characters. Defaults to 4000.</summary>
    public int CustomerCommentMaxLength { get; set; } = 4000;
    /// <summary>Antivirus scanning of the case attachments. Disabled by default.</summary>
    public AttachmentScanningOptions AttachmentScanning { get; set; } = new();
    /// <summary>The claim type groupid name</summary>
    public string GroupIdClaimType { get; set; } = CasesCoreConstants.DefaultGroupIdClaimType;
    /// <summary>The claim type name for the Tax Identification number</summary>
    /// <remarks>Defaults to <strong>tin</strong></remarks>
    public string TinClaimType { get; set; } = BasicClaimTypes.Tin;
    /// <summary>The claim type contact correlation key. Usualy this is the claim for the customer code</summary>
    public string ReferenceIdClaimType { get; set; } = CasesCoreConstants.DefaultReferenceIdClaimType;

    /// <summary>The claim type used to identify the user. Defaults to <i>sub</i>.</summary>
    public string UserClaimType { get; set; } = BasicClaimTypes.Subject;

    /// <summary>Schema name used for tables. Defaults to <i>case</i>.</summary>
    public string DatabaseSchema { get; set; } = CasesCoreConstants.DatabaseSchema;

    /// <summary>
    /// Configuration <see cref="Action"/> for internal <see cref="DbContext"/>. 
    /// If not provided the underlying store defaults to SQL Server expecting the setting <i>ConnectionStrings:DefaultConnection</i> to be present.
    /// </summary>
    public Action<IServiceProvider, DbContextOptionsBuilder>? ConfigureDbContext { get; set; }


    /// <summary>
    /// Configuration <see cref="Action"/> for internal seed of the <see cref="CasesDbContext"/>. 
    /// </summary>
    public Action<CasesDbIntialDataOptions>? ConfigureDbSeed { get; set; }
}

/// <summary>Options for the antivirus scanning of the case attachments.</summary>
public class AttachmentScanningOptions
{
    /// <summary>When enabled, only attachments marked safe can be downloaded or inlined. Defaults to false.</summary>
    public bool Enabled { get; set; }
    /// <summary>The scope a scanner needs to set the scan status of an attachment. Defaults to <strong>cases:scan</strong>.</summary>
    public string RequiredScope { get; set; } = CasesCoreConstants.DefaultScanScopeName;
    /// <summary>When enabled, a draft cannot be submitted while its data reference an attachment that is not marked safe. Defaults to false.</summary>
    public bool BlockSubmission { get; set; }
    /// <summary>When enabled, a case cannot be approved, rejected or have a custom action triggered while its data reference an attachment that is not marked safe. Defaults to false.</summary>
    public bool BlockActions { get; set; }
}

/// <summary>Options for configuring <see cref="ContactProviderIdentityServer"/>.</summary>
public class ContactProviderIdentityOptions
{
    /// <summary>The base address of the identity system.</summary>
    public Uri? BaseAddress { get; set; }
    /// <summary>The client id used to communicate with Identity Server.</summary>
    public string? ClientId { get; set; }
    /// <summary>The client secret used to communicate with Identity Server.</summary>
    public string? ClientSecret { get; set; }
    /// <summary>The claim type used to identify the user. Defaults to <i>sub</i>.</summary>
    public string UserClaimType { get; set; } = BasicClaimTypes.Subject;
    /// <summary>Indicates that the recipient id is not based on the default claim type used to identify the contact.</summary>
    public bool HasCustomReference => UserClaimType != BasicClaimTypes.Subject;
}
