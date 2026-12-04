using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Models;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Invoking workflow activities for suspended instances.</summary>
internal static class AdminWorkflowInvokerApi
{
    /// <summary>Maps admin workflow invoker endpoint.</summary>
    public static IEndpointRouteBuilder MapAdminWorkflowInvoker(this IEndpointRouteBuilder routes) {
        var options = routes.ServiceProvider.GetRequiredService<IOptions<CaseServerOptions>>().Value;

        var group = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/manage");
        group.WithTags("AdminWorkflowInvoker");
        group.WithGroupName(options.GroupName);

        var allowedScopes = new[] { options.RequiredScope }.FilterOutNulls().ToArray();

        group.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Scope, allowedScopes)
            .RequireCasesAccess(Authorization.CasesAccessLevel.Manage)
            //TODO: review with Nikos
        ).WithHandledException<BusinessException>()
         .WithHandledException<AttachmentNotSafeException>(StatusCodes.Status409Conflict);

        group.WithOpenApiSecurityRequirement("oauth2", allowedScopes);

        group.ProducesProblem(StatusCodes.Status500InternalServerError)
             .ProducesProblem(StatusCodes.Status401Unauthorized)
             .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("cases/{caseId}/approve", AdminWorkflowInvokerHandlers.SubmitApproval)
            .WithName(nameof(AdminWorkflowInvokerHandlers.SubmitApproval))
            .WithSummary("Invoke the approval activity to approve or reject the case.");

        group.MapPost("cases/{caseId}/assign", AdminWorkflowInvokerHandlers.AssignCase)
             .WithName(nameof(AdminWorkflowInvokerHandlers.AssignCase))
             .WithSummary("Invoke the assign activity to assign the case to the caller user.");

        group.MapPost("cases/{caseId}/edit", AdminWorkflowInvokerHandlers.EditCase)
            .WithName(nameof(AdminWorkflowInvokerHandlers.EditCase))
            .WithSummary("Invoke the edit activity to edit the data of the case.")
            .WithParameterValidation<EditCaseRequest>();

        group.MapPost("cases/{caseId}/trigger-action", AdminWorkflowInvokerHandlers.TriggerAction)
            .WithName(nameof(AdminWorkflowInvokerHandlers.TriggerAction))
            .WithSummary("Invoke the action activity to trigger a business action for the case.")
            .WithParameterValidation<ActionRequest>(); 
        
        return group;
    }
}
