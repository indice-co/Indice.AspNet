using System.Net.Mime;
using System.Security.Claims;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Models.Responses;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Server.Integration;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Cases from the customer's perspective.</summary>
internal static class MyCasesHandlers
{

    /// <summary>Get the list of the customer's cases.</summary>
    /// <param name="options">The ListOptions for filtering MyCases.</param>
    /// <param name="filter"></param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="myCaseService"></param>
    /// <returns></returns>
    public static async Task<Ok<ResultSet<MyCasePartial>>> GetMyCases([AsParameters] ListOptions options, [AsParameters] GetMyCasesListFilter filter, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions,
        IMyCaseService myCaseService) =>
        TypedResults.Ok(await myCaseService.GetCases(user.UserToActor(casesOptions.Value), ListOptions.Create(options, filter)));

    /// <summary>Get case details by Id.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="myCaseService"></param>
    /// <param name="includeAttachmentData">Whether to include attachment content. Defaults to true.</param>
    public static async Task<Results<Ok<Case>, NotFound>> GetMyCaseById(Guid caseId, IMyCaseService myCaseService, bool includeAttachmentData = true) {
        var @case = await myCaseService.GetCaseById(caseId, includeAttachmentData);
        return @case is null ? TypedResults.NotFound() : TypedResults.Ok(@case);
    }

    /// <summary>Get the attachments of the case, without their content.</summary>
    public static async Task<Ok<ResultSet<CaseAttachment>>> GetMyCaseAttachments(Guid caseId, IMyCaseService myCaseService) =>
        TypedResults.Ok(await myCaseService.GetAttachments(caseId));

    /// <summary>Download an attachment belonging to the case.</summary>
    public static async Task<Results<FileContentHttpResult, NotFound>> GetMyCaseAttachment(Guid caseId, Guid attachmentId, IMyCaseService myCaseService) {
        var attachment = await myCaseService.GetAttachment(caseId, attachmentId);
        return attachment is null ? TypedResults.NotFound() : TypedResults.File(attachment.Data!, attachment.ContentType, attachment.FileName);
    }

    /// <summary>Get the public timeline of a case owned by the customer.</summary>
    public static async Task<Results<Ok<List<MyTimelineEntry>>, NotFound, ProblemHttpResult>> GetMyCaseTimeline(Guid caseId, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseService myCaseService, TimelineFilter filter = TimelineFilter.All) {
        if (!Enum.IsDefined(filter)) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Invalid timeline filter.");
        }
        var timeline = await myCaseService.GetTimeline(caseId, user.UserToActor(casesOptions.Value), filter);
        return timeline is null ? TypedResults.NotFound() : TypedResults.Ok(timeline);
    }

    /// <summary>Add a public customer comment or reply.</summary>
    public static async Task<NoContent> AddMyCaseComment(Guid caseId, CustomerCommentRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseMessageService myCaseMessageService) {
        _ = await myCaseMessageService.Send(caseId, user.UserToActor(casesOptions.Value), new Message {
            Comment = request.Comment,
            ReplyToCommentId = request.ReplyToCommentId
        });
        return TypedResults.NoContent();
    }

    /// <summary>Create a new case in draft mode. That means no one will be able to edit it besides the creator of the case.</summary>
    /// <param name="request">The draft.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="myCaseService"></param>
    /// <returns></returns>
    public static async Task<Ok<CreateCaseResponse>> CreateDraftCase(CreateMyDraftCaseRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseService myCaseService) =>
        TypedResults.Ok(await myCaseService.CreateDraft(user.UserToActor(casesOptions.Value), request.CaseTypeCode, request.GroupId, request.Owner ?? user.UserToContactMeta(casesOptions.Value), request.Metadata, request.Channel, request.ReferenceNumber, request.RelationKey));

    /// <summary>Add an attachment to a draft case, or to a submitted case while the workflow gives the edit to the owner of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="file">The file to attach.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="myCaseMessageService"></param>
    /// <param name="dbContext"></param>
    /// <param name="workflowManager"></param>
    /// <returns></returns>
    public static async Task<Results<Ok<CasesAttachmentLink>, BadRequest, ProblemHttpResult>> UploadCaseAttachment(Guid caseId, IFormFile file, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseMessageService myCaseMessageService, CasesDbContext dbContext, ICasesWorkflowManager workflowManager) {
        var draft = await dbContext.Cases.Where(x => x.Id == caseId).Select(x => (bool?)x.Draft).FirstOrDefaultAsync();
        if (draft == false) {
            var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
            if (actions?.EditBookmarks?.Any(x => x.AllowOwner) != true) {   
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case cannot be edited at this point.");
            }
        }
        var attachmentId = await myCaseMessageService.Send(caseId, user.UserToActor(casesOptions.Value), new Message { FileName = file.FileName, FileStreamAccessor = file.OpenReadStream });
        return attachmentId is null ? TypedResults.BadRequest() : TypedResults.Ok(new CasesAttachmentLink { Id = attachmentId.GetValueOrDefault() });
    }

    /// <summary>Remove an attachment that a customer uploaded, from a draft case or from a submitted case while the workflow gives the edit to the owner of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="attachmentId">The Id of the attachment.</param>
    /// <param name="myCaseService"></param>
    /// <param name="dbContext"></param>
    /// <param name="workflowManager"></param>
    public static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteMyCaseAttachment(Guid caseId, Guid attachmentId,
        IMyCaseService myCaseService, CasesDbContext dbContext, ICasesWorkflowManager workflowManager) {
        var draft = await dbContext.Cases.Where(x => x.Id == caseId).Select(x => (bool?)x.Draft).FirstOrDefaultAsync();
        if (draft == false) {
            var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
            if (actions?.EditBookmarks?.Any(x => x.AllowOwner == true) != true) {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case cannot be edited at this point.");
            }
        }
        return await myCaseService.DeleteAttachment(caseId, attachmentId) ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    /// <summary>Update a draft case with the business data as defined at the specific case type. A submitted case is edited through the workflow.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The update request.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="myCaseService"></param>
    /// <param name="dbContext"></param>
    /// <returns></returns>
    public static async Task<Results<NoContent, ProblemHttpResult>> UpdateCase(Guid caseId, UpdateCaseRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseService myCaseService, CasesDbContext dbContext) {
        var draft = await dbContext.Cases.Where(x => x.Id == caseId).Select(x => (bool?)x.Draft).FirstOrDefaultAsync();
        if (draft == false) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case is submitted. Its data change through the edit that the workflow gives to the owner.");
        }
        await myCaseService.UpdateData(user.UserToActor(casesOptions.Value), caseId, request.Data);
        return TypedResults.NoContent();
    }

    /// <summary>Submit the case by removing the draft mode.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="myCaseService"></param>
    /// <returns></returns>
    public static async Task<NoContent> SubmitMyCase(Guid caseId, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseService myCaseService) {
        await myCaseService.Submit(user.UserToActor(casesOptions.Value), caseId);
        return TypedResults.NoContent();
    }

    /// <summary>Discards an owned draft case.</summary>
    public static async Task<Results<NoContent, NotFound>> DeleteMyDraftCase(Guid caseId, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, IMyCaseService myCaseService) =>
        await myCaseService.DeleteDraft(user.UserToActor(casesOptions.Value), caseId)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();

    /// <summary>Download case in a PDF format</summary>
    /// <param name="caseId"></param>
    /// <param name="myCaseService"></param>
    /// <param name="caseTemplateService"></param>
    /// <param name="casePdfService"></param>
    /// <param name="platformEventService"></param>
    public static async Task<Results<FileContentHttpResult, NotFound>> DownloadMyCasePdf(Guid caseId, IMyCaseService myCaseService, ICaseTemplateService caseTemplateService, ICasePdfService casePdfService, IPlatformEventService platformEventService) {
        var @case = await myCaseService.GetCaseById(caseId);
        if (@case is null) {
            return TypedResults.NotFound();
        }
        var file = await CreatePdf(@case, caseTemplateService, casePdfService);
        var fileName = $"{@case.CaseType.Code}-{DateTimeOffset.UtcNow.Date:dd-MM-yyyy}.pdf";
        await platformEventService.Publish(new CaseDownloadedEvent(@case, CasesCoreConstants.Channels.External));
        return TypedResults.File(file, MediaTypeNames.Application.Pdf, fileName);
    }

    /// <summary>
    /// Gets the co-owners of a case, without their Tax identification number or reference.
    /// </summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="myCaseService"></param>
    public static async Task<Ok<ResultSet<CaseCoOwnerBase>>> GetMyCaseCoOwners(Guid caseId, IMyCaseService myCaseService) =>
        TypedResults.Ok(await myCaseService.GetCoOwners(caseId));

    /// <summary>Get the workflow actions that the owner of the case can trigger at this point.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="workflowManager"></param>
    public static async Task<Ok<CaseActions>> GetMyCaseActions(Guid caseId, ICasesWorkflowManager workflowManager) {
        var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
        // The owner has the approval, the edit and the custom actions that the workflow gives to the owner: the assignment, approval, edit and actions of the back-office are not for the owner.
        return TypedResults.Ok(new CaseActions {
            HasApproval = actions?.ApprovalBookmarks?.Any(x => x.AllowOwner) == true,
            HasEdit = actions?.EditBookmarks?.Any(x => x.AllowOwner) == true,
            CustomActions = actions?.CustomActions?.Where(x => x.AllowOwner).Select(x => x.CreateFromWorkflowAction()).ToList() ?? []
        });
    }

    /// <summary>
    /// Helper method to create a PDF from a case.
    /// </summary>
    /// <param name="case"></param>
    /// <param name="caseTemplateService"></param>
    /// <param name="casePdfService"></param>
    /// <returns></returns>
    private static async Task<byte[]> CreatePdf(Case @case, ICaseTemplateService caseTemplateService, ICasePdfService casePdfService) {
        var template = await caseTemplateService.RenderTemplateAsync(@case);
        var pdfOptions = new PdfOptions(@case.CaseType.Config);
        return await casePdfService.HtmlToPdfAsync(template, pdfOptions, @case);
    }
}
