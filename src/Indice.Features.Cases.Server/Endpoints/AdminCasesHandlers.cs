using System.Net.Mime;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Models.Requests;
using Indice.Features.Cases.Core.Models.Responses;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Server.Authorization;
using Indice.Features.Cases.Server.Endpoints.Validators;
using Indice.Features.Cases.Server.Integration;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

///<summary>Cases from the administrative perspective.</summary>
internal static class AdminCasesHandlers
{
    public static async Task<Ok<CreateCaseResponse>> CreateDraftAdminCase(
        CreateDraftCaseRequest request,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions,
        IAdminCaseService adminCaseService) =>
        TypedResults.Ok(await adminCaseService.CreateDraft(currentUser.UserToActor(casesOptions.Value), request.CaseTypeCode, request.GroupId, request.Owner, request.Metadata, request.ReferenceNumber, request.Channel, request.RelationKey));

    public static async Task<Ok<ResultSet<CaseAttachment>>> GetCaseAttachments(Guid caseId, IAdminCaseService adminCaseService) =>
        TypedResults.Ok(await adminCaseService.GetAttachments(caseId));

    public static async Task<Results<Ok<CasesAttachmentLink>, ValidationProblem>> UploadAdminCaseAttachment(
        Guid caseId,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions,
        IFormFile file,
        IAdminCaseMessageService adminCaseMessageService,
        IOptions<CasesOptions> options) {
        if (file.Length is 0) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(file), "File is empty."));
        }

        var attachmentId = await adminCaseMessageService.Send(caseId, currentUser.UserToActor(casesOptions.Value), new Message {
            FileName = file.FileName,
            FileStreamAccessor = () => file.OpenReadStream()
        });
        return TypedResults.Ok(new CasesAttachmentLink {
            Id = attachmentId.GetValueOrDefault()
        });
    }

    public static async Task<Results<FileContentHttpResult, NotFound>> GetCaseAttachment(Guid caseId, Guid attachmentId, IAdminCaseService adminCaseService) {
        var attachment = await adminCaseService.GetAttachment(caseId, attachmentId);
        if (attachment is null) {
            return TypedResults.NotFound();
        }
        return TypedResults.File(attachment.Data!, attachment.ContentType, attachment.FileName);
    }

    public static async Task<Results<FileContentHttpResult, NotFound>> GetAttachmentByField(Guid caseId, string fieldName,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions,
        IAdminCaseService adminCaseService) {
        var attachment = await adminCaseService.GetAttachmentByField(currentUser.UserToActor(casesOptions.Value), caseId, fieldName);
        if (attachment is null) {
            return TypedResults.NotFound();
        }
        return TypedResults.File(attachment.Data!, attachment.ContentType, attachment.FileName);
    }

    public static async Task<Results<NoContent, NotFound>> UpdateAdminCase(Guid caseId, UpdateCaseRequest request,
        IAdminCaseService adminCaseService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) {
        await adminCaseService.UpdateData(currentUser.UserToActor(casesOptions.Value), caseId, request.Data);
        return TypedResults.NoContent();
    }

    public static async Task<Results<NoContent, NotFound>> SubmitAdminCase(Guid caseId, JsonNode data, IAdminCaseService adminCaseService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) {
        await adminCaseService.UpdateData(currentUser.UserToActor(casesOptions.Value), caseId, data);
        await adminCaseService.PublishData(caseId); // todo: replace with the above (saveData with publish flag and SaveAndPublish expressive interface method)
        await adminCaseService.Submit(currentUser.UserToActor(casesOptions.Value), caseId);
        return TypedResults.NoContent();
    }

    public static async Task<Results<NoContent, NotFound, ValidationProblem>> PatchCaseMetadata(Guid caseId,
        Dictionary<string, string> metadata,
        IAdminCaseService adminCaseService
        ) {
        if (new CaseMetadataValidator().Validate(metadata) is { IsValid: false } errors) { 
            return TypedResults.ValidationProblem(errors.ToDictionary());
        }
        var result = await adminCaseService.PatchCaseMetadata(caseId, metadata);
        if (!result) {
            return TypedResults.NotFound();
        }
        return TypedResults.NoContent();
    }

    public static async Task<NoContent> AdminAddComment(Guid caseId, SendCommentRequest request,
        IAdminCaseMessageService adminCaseMessageService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) {
        _ = await adminCaseMessageService.Send(caseId, currentUser.UserToActor(casesOptions.Value), new Message {
            Comment = request.Comment,
            PrivateComment = request.PrivateComment,
            ReplyToCommentId = request.ReplyToCommentId
        });
        return TypedResults.NoContent();
    }

    public static async Task<Ok<ResultSet<CasePartial>>> GetCases([AsParameters] ListOptions options, [AsParameters] GetCasesListFilter filter,
        IAdminCaseService adminCaseService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) =>
        TypedResults.Ok(await adminCaseService.GetCases(currentUser.UserToActor(casesOptions.Value), ListOptions.Create(options, filter)));

    public static async Task<Results<Ok<Case>, NotFound>> GetCaseById(Guid caseId, IAdminCaseService adminCareService, bool fetchPublicData = false) {
        var @case = await adminCareService.GetCaseById(caseId, fetchPublicData, false);
        if (@case is null) {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(@case);
    }

    public static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteDraftCase(Guid caseId, IAdminCaseService adminCaseService, ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) {
        try {
            await adminCaseService.DeleteDraft(currentUser.UserToActor(casesOptions.Value), caseId);
            return TypedResults.NoContent();
        } catch (CaseNotFoundException) {
            return TypedResults.NotFound();
        } catch (ResourceUnauthorizedException) {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: "Only the user that created the draft can delete it.");
        }
    }

    public static async Task<Ok<List<TimelineEntry>>> GetCaseTimeline(Guid caseId, IAdminCaseService adminCaseService) {
        var timeline = await adminCaseService.GetTimeline(caseId);
        return TypedResults.Ok(timeline);
    }

    public static async Task<Ok<ResultSet<CaseDataVersion>>> GetCaseDataVersions(Guid caseId, [AsParameters] ListOptions options, IAdminCaseService adminCaseService) =>
        TypedResults.Ok(await adminCaseService.GetDataVersions(caseId, options));

    public static async Task<Ok<List<CasePartial>>> GetRelatedCases(Guid caseId, IAdminCaseService adminCaseService, ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) {
        var cases = await adminCaseService.GetRelatedCases(currentUser.UserToActor(casesOptions.Value), caseId);
        return TypedResults.Ok(cases);
    }

    public static async Task<Results<NoContent, NotFound>> UpdateCaseRelationKey(Guid caseId, UpdateCaseRelationKeyRequest request, IAdminCaseService adminCaseService) =>
        await adminCaseService.UpdateRelationKey(caseId, request.RelationKey) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<NoContent, NotFound>> AddRelatedCases(Guid caseId, AddRelatedCasesRequest request, IAdminCaseService adminCaseService) =>
        await adminCaseService.AddRelatedCases(caseId, request.CaseIds) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<NoContent, NotFound>> RemoveRelatedCase(Guid caseId, Guid relatedCaseId, IAdminCaseService adminCaseService) =>
        await adminCaseService.RemoveRelatedCase(caseId, relatedCaseId) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<NoContent, NotFound>> UpdateCaseGroup(Guid caseId, UpdateCaseGroupRequest request, IAdminCaseService adminCaseService) =>
        await adminCaseService.UpdateGroup(caseId, request.GroupId) ? TypedResults.NoContent() : TypedResults.NotFound();

    public static async Task<Results<Ok<CaseActions>, NotFound>> GetCaseActions(
        Guid caseId,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions,
        ICasesWorkflowManager workflowManager,
        ICaseActionsService caseBookmarkService,
        IAdminCaseService adminCaseService,
        ICaseApprovalService caseApprovalService,
        IAuthorizationService authorizationService,
        CasesDbContext dbContext
    ) {
        // If user has no role, do not allow any actions
        if (!currentUser.FindAll(c => c.Type == BasicClaimTypes.Role).Any() && !currentUser.IsSystemClient()) {
            return TypedResults.Ok(new CaseActions());
        }

        var @case = await dbContext.Cases.Where(x => x.Id == caseId)
            .Select(x => new {
                x.Id,
                AssignedToId = x.AssignedTo == null ? null : x.AssignedTo.Id
            })
            .FirstOrDefaultAsync();

        if (@case == null) {
            return TypedResults.NotFound();
        }

        // Get List of Available Actions from Workflow
        var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
        if (actions is null) {
            return TypedResults.Ok(new CaseActions());
        }

        var assignedToId = @case!.AssignedToId;
        var caseIsAssigned = !string.IsNullOrWhiteSpace(assignedToId);
        // The custom actions that the workflow gives to the owner of the case are not for the back-office, also for an admin.
        var customActions = actions.CustomActions?.Where(x => x.AllowOwner != true).ToList();
        // The same goes for the edit that the workflow gives to the owner of the case.
        var editBookmarks = actions.EditBookmarks?.Where(x => x.AllowOwner != true).ToList();
        // And for the approval that the workflow gives to the owner of the case.
        var approvalBookmarks = actions.ApprovalBookmarks?.Where(x => x.AllowOwner != true).ToList();

        // If user is Admin, they can do everything except assign an already assigned case
        if (currentUser.IsAdmin() || currentUser.IsSystemClient()) {
            return TypedResults.Ok(new CaseActions {
                HasAssignment = (actions.AssignmentBookmarks?.Count > 0) && !caseIsAssigned,
                HasApproval = approvalBookmarks?.Count > 0,
                HasUnassignment = caseIsAssigned,
                HasEdit = editBookmarks?.Count > 0,
                CustomActions = customActions?.Select(x => x.CreateFromWorkflowAction()).ToList()!
            });
        }

        var hasApproval = false;
        var hasAssignment = false;
        var hasEdit = false;
        var hasCustom = false;
        var isAssignedToCurrentUser = caseIsAssigned && assignedToId == currentUser.FindSubjectId();

        // For Assignment Action:
        // 1. User must have the specified role
        // 2. Case must not be already assigned
        if (actions.AssignmentBookmarks is { Count: > 0 }) {
            var authorizationResult = await authorizationService.AuthorizeAsync(currentUser, caseId, new CasesRolesRequirement([actions.AssignmentBookmarks.FirstOrDefault()?.Role]));
            if (authorizationResult.Succeeded && !caseIsAssigned) {
                hasAssignment = true;
            }
        }

        // For Approval Action:
        if (approvalBookmarks is { Count: > 0 }) {
            var authorizationResult = await authorizationService.AuthorizeAsync(currentUser, caseId, new CasesRolesRequirement([approvalBookmarks.FirstOrDefault()?.Role]));
            // 1. User must have the specified role
            if (authorizationResult.Succeeded) {
                hasApproval = true;
            }

            // 2. Case must be assigned to them if already assigned
            if (caseIsAssigned && !isAssignedToCurrentUser) {
                hasApproval = false;
            }

            // 3. If BlockPreviousApprover is set, they must not be the previous approver
            if (approvalBookmarks.First().BlockPreviousApprover) {
                var lastApproval = await caseApprovalService.GetLastApproval(caseId);
                if (currentUser.FindSubjectId() == lastApproval?.CreatedBy.Id) {
                    hasApproval = false;
                }
            }
        }

        // For Edit Action:
        // 1. User must have the specified role
        // 2. Case must be assigned to them
        if (editBookmarks is { Count: > 0 }) {
            var authorizationResult = await authorizationService.AuthorizeAsync(currentUser, caseId, new CasesRolesRequirement([editBookmarks.FirstOrDefault()?.Role]));
            if (authorizationResult.Succeeded && isAssignedToCurrentUser) {
                hasEdit = true;
            }
        }


        // For Custom Action:
        // User must have the specified role
        if (customActions is { Count: > 0 }) {
            var authorizationResult = await authorizationService.AuthorizeAsync(currentUser, caseId, new CasesRolesRequirement([customActions.FirstOrDefault()?.AllowedRole]));
            if (authorizationResult.Succeeded) {
                hasCustom = true;
            }
        }

        return TypedResults.Ok(new CaseActions {
            HasApproval = hasApproval,
            HasAssignment = hasAssignment,
            HasEdit = hasEdit,
            CustomActions = hasCustom ? customActions!.Select(x => x.CreateFromWorkflowAction()).ToList() : []
        });
    }

    public static async Task<Ok<List<RejectReason>>> GetCaseRejectReasons(Guid caseId, ICaseApprovalService caseApprovalService,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions) =>
        TypedResults.Ok(await caseApprovalService.GetRejectReasons(currentUser.UserToActor(casesOptions.Value), caseId));

    public static async Task<Results<FileContentHttpResult, NotFound>> DownloadCasePdf(Guid caseId,
        ClaimsPrincipal currentUser,
        IOptions<CasesOptions> casesOptions,
        IAdminCaseService adminCaseService,
        IPlatformEventService platformEventService,
        ICaseTemplateService caseTemplateService,
        ICasePdfService casePdfService) {
        var @case = await adminCaseService.GetCaseById(caseId, false, true);
        if (@case is null) {
            return TypedResults.NotFound();
        }
        var file = await CreatePdf(@case, caseTemplateService, casePdfService);
        var fileName = $"{@case.CaseType.Code}-{DateTimeOffset.UtcNow.Date:dd-MM-yyyy}.pdf";
        await platformEventService.Publish(new CaseDownloadedEvent(@case, CasesCoreConstants.Channels.Managed));
        return TypedResults.File(file, MediaTypeNames.Application.Pdf, fileName);
    }

    private static async Task<byte[]> CreatePdf(Case @case, ICaseTemplateService caseTemplateService, ICasePdfService casePdfService) {
        var template = await caseTemplateService.RenderTemplateAsync(@case);
        var pdfOptions = new PdfOptions(@case.CaseType.Config);
        return await casePdfService.HtmlToPdfAsync(template, pdfOptions, @case);
    }

    /// <summary>Publish the latest version of Data.</summary>
    /// <param name="caseId"></param>
    /// <param name="adminCaseService"></param>
    public static async Task PublishCasePrivateData(Guid caseId, IAdminCaseService adminCaseService)
        => await adminCaseService.PublishData(caseId);

    public static async Task<Results<Ok<JsonNode>, NotFound>> InitializeCaseData(
        Guid caseId, IAdminCaseService adminCaseService, ICaseDataInitializer caseDataInitializer, IOptions<CasesOptions> casesOptions, ClaimsPrincipal currentUser) {
        var @case = await adminCaseService.GetCaseById(caseId, fetchPublicData: false, includeAttachmentData: false);
        if (@case is null) {
            return TypedResults.NotFound();
        }

        var owner = new Contact() {
            UserId = @case.UserId,
            Reference = @case.OwnerId,
            Tin = @case.OwnerTin,
            GroupId = @case.GroupId,
            FirstName = @case.OwnerName?.Trim().Split(" ", StringSplitOptions.RemoveEmptyEntries)?.FirstOrDefault(),
            LastName = @case.OwnerName is not null
                ? string.Join(' ', @case.OwnerName.Trim().Split(" ", StringSplitOptions.RemoveEmptyEntries).Skip(1))
                : null
        };

        var data = await caseDataInitializer.InitializeAsync(owner, @case.CaseType.Code.ToString());
        return data is null
            ? TypedResults.Ok(JsonNode.Parse("{}"))
            : TypedResults.Ok(data);
    }

    /// <summary>Adds a co-owner to the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The co-owner and the permission to give.</param>
    /// <param name="currentUser"></param>
    /// <param name="casesOptions"></param>
    /// <param name="adminCaseService"></param>
    public static async Task<Results<NoContent, NotFound>> AddCoOwner(Guid caseId, AddCoOwnerRequest request, ClaimsPrincipal currentUser, IOptions<CasesOptions> casesOptions, IAdminCaseService adminCaseService) =>
        await adminCaseService.AddCoOwner(currentUser.UserToActor(casesOptions.Value), caseId, request.CoOwner, request.Permission) ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Changes the permission of a co-owner of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The user id of the co-owner and the permission to give.</param>
    /// <param name="currentUser"></param>
    /// <param name="casesOptions"></param>
    /// <param name="adminCaseService"></param>
    public static async Task<Results<NoContent, NotFound>> UpdateCoOwner(Guid caseId, UpdateCoOwnerRequest request, ClaimsPrincipal currentUser, IOptions<CasesOptions> casesOptions, IAdminCaseService adminCaseService) =>
        await adminCaseService.UpdateCoOwner(currentUser.UserToActor(casesOptions.Value), caseId, request.UserId, request.Permission) ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Removes a co-owner from the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="userId">The user id of the co-owner.</param>
    /// <param name="currentUser"></param>
    /// <param name="casesOptions"></param>
    /// <param name="adminCaseService"></param>
    public static async Task<Results<NoContent, NotFound>> RemoveCoOwnerFromCase(Guid caseId, string userId, ClaimsPrincipal currentUser, IOptions<CasesOptions> casesOptions, IAdminCaseService adminCaseService) =>
        await adminCaseService.RemoveCoOwner(currentUser.UserToActor(casesOptions.Value), caseId, userId) ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Gets the co-owners of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="adminCaseService"></param>
    public static async Task<Ok<ResultSet<CaseCoOwner>>> GetCaseCoOwners(Guid caseId, IAdminCaseService adminCaseService) =>
        TypedResults.Ok(await adminCaseService.GetCoOwners(caseId));
}
