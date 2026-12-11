using Elsa.ActivityResults;
using Elsa.Attributes;
using Elsa.Design;
using Elsa.Expressions;
using Elsa.Services.Models;
using Indice.Features.Cases.Workflows.Integrations;
using Indice.Features.Cases.Workflows.Localization;
using Indice.Features.Cases.Workflows.Models;
using CustomOutcomeNames = Indice.Features.Cases.Workflows.CasesWorkflowConstants.WorkflowVariables.OutcomeNames;
using Approval = Indice.Features.Cases.Workflows.Integrations.Approval;

namespace Indice.Features.Cases.Workflows.Activities;

/// <summary>
/// A blocking activity that awaits signal from client.
/// <remarks>See: <a href="https://elsa-workflows.github.io/elsa-core/docs/next/guides/guides-blocking-activities">Elsa Blocking Activities</a></remarks>
/// </summary>
[Trigger(
    Category = "Cases - Approvals",
    DisplayName = "Await Approval",
    Description = "Handles the approval or rejection of a case.",
    Outcomes = new[] { nameof(Approval.Approve), nameof(Approval.Reject) }
)]
public class AwaitApprovalActivity(ICasesManager casesManager, WorkflowSharedResourceService sharedResourceService) : BaseBlockingActivity(casesManager)
{
    /// <summary>Admin user role that can provide approval. If left blank, all authenticated users can approve/reject.</summary>
    [ActivityInput(
        Label = "Role",
        Hint = "Admin user role that can provide approval. If left blank, all authenticated users can approve/reject.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? AllowedRole { get; set; } = string.Empty;

    /// <summary>Whether we should Block previous approver.</summary>
    [ActivityInput(
        Label = "Block previous approver",
        Hint = "Check this to block approvals from the same user."
    )]
    public bool BlockPreviousApprover { get; set; }

    /// <summary>Determines whether this approval is for the owner of the case, who approves or rejects through the My Cases API. The back-office does not see or do such an approval.</summary>
    [ActivityInput(
        Label = "Allow Owner",
        Hint = "Give this approval to the owner of the case (and co-owners that can contribute), who approve or reject through the My Cases API. The Back-office does not see or do it, so the Role and Block previous approver are not used. Do not put a second Await Approval next to it: the workflow cannot tell the two apart."
    )]
    public bool AllowOwner { get; set; }

    /// <summary>Send approval comment to customer (if any)</summary>
    [ActivityInput(
        Label = "Send approval comment to customer (if any)",
        Hint = "Show the approval comment of the selected actions to the customer or front-end of the application.",
        Options = new[] { nameof(Approval.Approve), nameof(Approval.Reject) },
        UIHint = ActivityInputUIHints.CheckList,
        DefaultSyntax = SyntaxNames.Json,
        SupportedSyntaxes = [SyntaxNames.Json, SyntaxNames.JavaScript]
    )]
    public IEnumerable<string> PublicActions { get; set; } = new List<string>();

    /// <summary>Action performed and user comment for the approval.</summary>
    [ActivityOutput]
    public ApprovalOutput? Output { get; set; }

    /// <summary>Approval Action performed.</summary>
    [ActivityOutput]
    public string? Action { get; set; }

    /// <inheritdoc />
    protected override async Task<IActivityExecutionResult> OnExecuteInternalAsync(ActivityExecutionContext context) {
        CaseId ??= Guid.Parse(context.CorrelationId);
        var approval = context.Input as InvokeApprovalRequest;
        if (approval is null) {
            return Outcome(CustomOutcomeNames.Failed);
        }
        // Only the side that the approval is given to resumes it: the owner does not decide for the back-office, nor the back-office for the owner.
        if (approval.AsOwner != AllowOwner) {
            return Suspend();
        }

        // Set activity's output properties 
        Output = new ApprovalOutput {
            Action = approval.Action,
            Comment = approval.Comment
        };
        Action = approval.Action.ToString();
        context.LogOutputProperty(this, "Output", Output);

        await CasesManager.AddApprovalWithComment(
            caseId: CaseId.Value,
            action: Enum.Parse<Approval>(approval.Action.ToString()),
            reason: sharedResourceService.GetLocalizedHtmlStringWithCulture(
                key: approval.Comment ?? string.Empty,
                culture: approval.Actor.CurrentCulture ?? CasesWorkflowConstants.DefaultTranslationLanguage
            ),
            isPrivate: !PublicActions.Contains(approval.Action.ToString()),
            actor: approval.Actor
        );
        
        context.SetVariable(CasesWorkflowConstants.WorkflowVariables.Actor.Current, approval.Actor);
        
        return Outcome(approval.Action.ToString(), approval);
    }
}

/// <summary>The Output of the Activity.</summary>
public class ApprovalOutput
{
    /// <summary>Action for approval.</summary>
    public WorkflowApproval Action { get; set; }
    
    /// <summary>Comment related to the action.</summary>
    public string? Comment { get; set; }
}