using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Server.Integration;
using Indice.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Invoking workflow activities for suspended instances, from the customer's perspective.</summary>
internal static class MyWorkflowInvokerHandlers
{
    /// <summary>Trigger a workflow action that the workflow allows the owner of the case to trigger.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The action request.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="workflowManager"></param>
    /// <param name="adminCaseService"></param>
    public static async Task<Results<NoContent, ProblemHttpResult>> TriggerMyCaseAction(Guid caseId, ActionRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, ICasesWorkflowManager workflowManager, IAdminCaseService adminCaseService) {
        var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
        var allowed = actions?.CustomActions?.Any(x => x.AllowOwner && Guid.TryParse(x.Id, out var id) && id == request.Id) == true;
        if (!allowed) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "This action is not available for the case.");
        }
        var result = await workflowManager.TriggerActionAsync(user.UserToActor(casesOptions.Value), caseId, request);
        if (!result.Success) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The action could not be triggered.");
        }
        // The owner reads the public data: publish the latest version, so that the owner sees what was resubmitted.
        await adminCaseService.PublishData(caseId);
        return TypedResults.NoContent();
    }

    /// <summary>Approve or reject a case, when the workflow gives the approval to the owner of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The approval request.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="workflowManager"></param>
    /// <param name="adminCaseService"></param>
    public static async Task<Results<NoContent, ProblemHttpResult>> SubmitMyCaseApproval(Guid caseId, ApprovalRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, ICasesWorkflowManager workflowManager, IAdminCaseService adminCaseService) {
        var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
        // The owner and the co-owners that can contribute decide: the role and "Block previous approver" of the activity are for the back-office.
        var allowed = actions?.ApprovalBookmarks?.Any(x => x.AllowOwner) == true;
        if (!allowed) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case cannot be approved or rejected at this point.");
        }
        // The check above and the approval are not one step: the workflow host resumes only an approval that is still given to the owner.
        var result = await workflowManager.InvokeApprovalAsync(user.UserToActor(casesOptions.Value), caseId, request, asOwner: true);
        if (!result.Success) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The approval could not be submitted.");
        }
        // The owner reads the public data: publish the latest version, so that the owner sees what was approved or rejected.
        await adminCaseService.PublishData(caseId);
        return TypedResults.NoContent();
    }

    /// <summary>Edit the data of a submitted case, when the workflow gives the edit to the owner of the case.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="request">The edit request.</param>
    /// <param name="user"></param>
    /// <param name="casesOptions">CasesOptions settings</param>
    /// <param name="workflowManager"></param>
    /// <param name="adminCaseService"></param>
    /// <param name="casesMessageDescriber"></param>
    /// <param name="dbContext"></param>
    public static async Task<Results<NoContent, ProblemHttpResult>> EditMyCase(Guid caseId, EditCaseRequest request, ClaimsPrincipal user,
        IOptions<CasesOptions> casesOptions, ICasesWorkflowManager workflowManager, IAdminCaseService adminCaseService, CasesMessageDescriber casesMessageDescriber,
        CasesDbContext dbContext) {
        request.Data = JsonSerializer.SerializeToNode(request.Data);

        var actions = await workflowManager.GetActionsByCaseId(caseId) as AvailableActions;
        var allowed = actions?.EditBookmarks?.Any(x => x.AllowOwner) == true;
        if (!allowed) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case cannot be edited at this point.");
        }

        // The owner edits the fields of the owner's ("frontend") schema. What else the case holds stays as it is, and is not taken from the request.
        // A schema that names no properties cannot tell the fields apart: the request replaces the data, as the edit of the back-office does.
        var saved = await dbContext.Cases.Where(x => x.Id == caseId).Select(x => new { Schema = x.CaseType.DataSchema, x.Data.Data }).FirstOrDefaultAsync();
        var schema = (saved?.Schema as JsonObject)?["frontend"] ?? saved?.Schema;
        if ((schema as JsonObject)?["properties"] is JsonObject properties) {
            // Data that is not an object has none of the owner's fields, and would replace the fields of the back-office.
            if (request.Data is not JsonObject edited) {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The data of the case must be an object.");
            }
            object? savedData = saved!.Data;
            var data = JsonSerializer.SerializeToNode(savedData) as JsonObject ?? [];
            foreach (var name in properties.Select(x => x.Key)) {
                data.Remove(name);
                if (edited.TryGetPropertyValue(name, out var value)) {
                    data[name] = value?.DeepClone();
                }
            }
            request.Data = data;
        }

        var result = await workflowManager.InvokeEditAsync(
            user.UserToActor(casesOptions.Value),
            caseId,
            casesMessageDescriber.EditCaseComment(user.FindDisplayName(), user.FindFirstValue(BasicClaimTypes.Email)),
            request,
            // The check above and the edit are not one step: the workflow host resumes only an edit that is still given to the owner.
            asOwner: true);
        if (!result.Success) {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The case could not be edited.");
        }
        // The owner reads the public data: publish the latest version, so that the owner sees what was saved.
        await adminCaseService.PublishData(caseId);
        return TypedResults.NoContent();
    }
}
