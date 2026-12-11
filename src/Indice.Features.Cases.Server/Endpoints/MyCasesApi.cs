using System.Net.Mime;
using Indice.AspNetCore.Configuration;
using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Endpoints;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Routing;

/// <summary>
/// my Cases API
/// </summary>
internal static class MyCasesApi
{
    /// <summary>Case types from the customer's perspective.</summary>
    /// <param name="routes">Defines a contract for a route builder in an application. A route builder specifies the routes for an application.</param>
    public static IEndpointRouteBuilder MapMyCases(this IEndpointRouteBuilder routes) {
        var options = routes.ServiceProvider.GetRequiredService<IOptions<CaseServerOptions>>().Value;
        var uploadlimit = routes.ServiceProvider.GetRequiredService<IOptions<LimitUploadOptions>>().Value;
        var group = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/my/cases");

        group.WithTags("MyCases");
        group.WithGroupName("my");

        var allowedScopes = new[] { options.RequiredScope }.FilterOutNulls().ToArray();

        // Add security requirements, all incoming requests to this API *must* be authenticated with a valid user.
        group.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Subject)
        ).WithHandledException<BusinessException>()
         .WithHandledException<AttachmentNotSafeException>(StatusCodes.Status409Conflict);

        group.WithOpenApiSecurityRequirement("oauth2", allowedScopes);
        group.ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet(string.Empty, MyCasesHandlers.GetMyCases)
            .WithName(nameof(MyCasesHandlers.GetMyCases))
            .WithSummary("Get the list of the customer's cases: the ones the customer owns, co-owns or created.");

        group.MapPost(string.Empty, MyCasesHandlers.CreateDraftCase)
            .WithName(nameof(MyCasesHandlers.CreateDraftCase))
            .WithSummary("Create a new draft case.")
            .WithParameterValidation<CreateMyDraftCaseRequest>();

        group.MapGet("{caseId}", MyCasesHandlers.GetMyCaseById)
            .WithName(nameof(MyCasesHandlers.GetMyCaseById))
            .WithSummary("Get case details. Checkpoint text is translated; set includeAttachmentData=false to omit attachment content.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapGet("{caseId}/attachments", MyCasesHandlers.GetMyCaseAttachments)
            .WithName(nameof(MyCasesHandlers.GetMyCaseAttachments))
            .WithSummary("Get the attachments of the case, without their content. All uploaded files are listed, whatever their scan status.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapGet("{caseId}/attachments/{attachmentId:guid}", MyCasesHandlers.GetMyCaseAttachment)
            .WithName(nameof(MyCasesHandlers.GetMyCaseAttachment))
            .WithSummary("Download an attachment belonging to the case.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapGet("{caseId}/timeline", MyCasesHandlers.GetMyCaseTimeline)
            .WithName(nameof(MyCasesHandlers.GetMyCaseTimeline))
            .WithSummary("Get the public timeline, newest first. Draft cases return an empty timeline.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapPost("{caseId}/comments", MyCasesHandlers.AddMyCaseComment)
            .WithName(nameof(MyCasesHandlers.AddMyCaseComment))
            .WithSummary("Add a comment or a reply to the case. A customer comment is always public.")
            .WithParameterValidation<CustomerCommentRequest>()
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapPost("{caseId}/attachments", MyCasesHandlers.UploadCaseAttachment)
            .WithName(nameof(MyCasesHandlers.UploadCaseAttachment))
            .DisableAntiforgery()
            .WithSummary("Upload an attachment to a draft case, or to a submitted case while the workflow gives the edit to the owner of the case.")
            .LimitUpload(uploadlimit.DefaultMaxFileSizeBytes, string.Join(',', uploadlimit.DefaultAllowedFileExtensions))
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapDelete("{caseId}/attachments/{attachmentId:guid}", MyCasesHandlers.DeleteMyCaseAttachment)
            .WithName(nameof(MyCasesHandlers.DeleteMyCaseAttachment))
            .WithSummary("Remove an attachment that a customer uploaded and the published data do not use, from a draft case or from a submitted case while the workflow gives the edit to the owner of the case.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapPut("{caseId}", MyCasesHandlers.UpdateCase)
            .WithName(nameof(MyCasesHandlers.UpdateCase))
            .WithSummary("Update a draft case with the business data as defined at the specific case type. A submitted case is edited through the workflow.")
            .WithParameterValidation<UpdateCaseRequest>()
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapPost("{caseId}/submit", MyCasesHandlers.SubmitMyCase)
            .WithName(nameof(MyCasesHandlers.SubmitMyCase))
            .WithSummary("Submit the case by removing the draft mode.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapDelete("{caseId}", MyCasesHandlers.DeleteMyDraftCase)
            .WithName(nameof(MyCasesHandlers.DeleteMyDraftCase))
            .WithSummary("Discard an owned draft case. Submitted cases cannot be deleted.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Owner));

        group.MapGet("{caseId}/download", MyCasesHandlers.DownloadMyCasePdf)
            .WithName(nameof(MyCasesHandlers.DownloadMyCasePdf))
            .WithSummary("Download case in a PDF format.")
            .Produces(StatusCodes.Status200OK, typeof(IFormFile), MediaTypeNames.Application.Pdf)
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapGet("{caseId}/co-owners", MyCasesHandlers.GetMyCaseCoOwners)
            .WithName(nameof(MyCasesHandlers.GetMyCaseCoOwners))
            .WithSummary("Get the co-owners of the case with their names and permission. Co-owners are managed by the back-office.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess());

        group.MapGet("{caseId}/actions", MyCasesHandlers.GetMyCaseActions)
            .WithName(nameof(MyCasesHandlers.GetMyCaseActions))
            .WithSummary("Get what the workflow gives to the owner of the case at this point: the edit and the actions to trigger.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        return routes;
    }
}
