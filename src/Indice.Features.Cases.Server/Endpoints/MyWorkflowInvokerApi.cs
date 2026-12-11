using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Models.Responses;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Cases.Server.Endpoints;

/// <summary>Invoking workflow activities for suspended instances, from the customer's perspective.</summary>
internal static class MyWorkflowInvokerApi
{
    /// <summary>Maps my workflow invoker endpoint.</summary>
    /// <param name="routes">Defines a contract for a route builder in an application. A route builder specifies the routes for an application.</param>
    public static IEndpointRouteBuilder MapMyWorkflowInvoker(this IEndpointRouteBuilder routes) {
        var options = routes.ServiceProvider.GetRequiredService<IOptions<CaseServerOptions>>().Value;

        var group = routes.MapGroup($"{options.PathPrefix.Value!.Trim('/')}/my");
        group.WithTags("MyWorkflowInvoker");
        group.WithGroupName("my");

        var allowedScopes = new[] { options.RequiredScope }.FilterOutNulls().ToArray();

        // Add security requirements, all incoming requests to this API *must* be authenticated with a valid user.
        group.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .AddAuthenticationSchemes("Bearer")
            .RequireClaim(BasicClaimTypes.Subject)
        ).WithHandledException<BusinessException>();

        group.WithOpenApiSecurityRequirement("oauth2", allowedScopes);

        group.ProducesProblem(StatusCodes.Status500InternalServerError)
             .ProducesProblem(StatusCodes.Status401Unauthorized)
             .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("cases/{caseId}/trigger-action", MyWorkflowInvokerHandlers.TriggerMyCaseAction)
            .WithName(nameof(MyWorkflowInvokerHandlers.TriggerMyCaseAction))
            .WithSummary("Trigger a workflow action that the workflow allows the owner of the case to trigger. Publishes the latest data of the case.")
            .WithParameterValidation<ActionRequest>()
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapPost("cases/{caseId}/approve", MyWorkflowInvokerHandlers.SubmitMyCaseApproval)
            .WithName(nameof(MyWorkflowInvokerHandlers.SubmitMyCaseApproval))
            .WithSummary("Approve or reject a case, when the workflow gives the approval to the owner of the case. Publishes the latest data of the case.")
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        group.MapPost("cases/{caseId}/edit", MyWorkflowInvokerHandlers.EditMyCase)
            .WithName(nameof(MyWorkflowInvokerHandlers.EditMyCase))
            .WithSummary("Edit the data of a submitted case, when the workflow gives the edit to the owner of the case. Publishes the latest data of the case.")
            .WithParameterValidation<EditCaseRequest>()
            .RequireAuthorization(policy => policy.RequireCasesOwnershipAccess(ContactPermission.Contributor));

        return routes;
    }
}
