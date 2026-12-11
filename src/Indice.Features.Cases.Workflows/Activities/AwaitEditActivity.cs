using Elsa;
using Elsa.ActivityResults;
using Elsa.Attributes;
using Elsa.Design;
using Elsa.Expressions;
using Elsa.Services.Models;
using Indice.Features.Cases.Workflows.Extensions;
using Indice.Features.Cases.Workflows.Integrations;
using Indice.Features.Cases.Workflows.Models;
using CustomOutcomeNames = Indice.Features.Cases.Workflows.CasesWorkflowConstants.WorkflowVariables.OutcomeNames;

namespace Indice.Features.Cases.Workflows.Activities;

/// <summary>
/// A blocking activity that awaits signal from client.
/// <remarks>See: <a href="https://elsa-workflows.github.io/elsa-core/docs/next/guides/guides-blocking-activities">Elsa Blocking Activities</a></remarks>
/// </summary>
[Trigger(
    Category = "Cases",
    DisplayName = "Await Edit",
    Description = "Handles the edit of the data for case.",
    Outcomes = new[] { OutcomeNames.Done, CustomOutcomeNames.Save }
)]
public class AwaitEditActivity(ICasesManager casesManager) : BaseBlockingActivity(casesManager)
{
    /// <summary>Admin user role that can provide approval. If left blank, all authenticated users can approve/reject.</summary>
    [ActivityInput(
        Label = "Role",
        Hint = "Admin user role that can provide approval. If left blank, all authenticated users can approve/reject.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? AllowedRole { get; set; }

    /// <summary>Determines whether this edit is for the owner of the case, who edits through the My Cases API. The back-office does not see or do such an edit.</summary>
    [ActivityInput(
        Label = "Allow Owner",
        Hint = "Give this edit to the owner of the case (and co-owners that can contribute), who edit through the My Cases API. The Back-office does not see or do it, so the Role is not used. Do not put a second Await Edit next to it: the workflow cannot tell the two apart."
    )]
    public bool AllowOwner { get; set; }

    /// <summary>Case Data after Editing.</summary>
    [ActivityOutput]
    public object? Output { get; set; }

    /// <inheritdoc />
    protected override async Task<IActivityExecutionResult> OnExecuteInternalAsync(ActivityExecutionContext context) {
        CaseId ??= Guid.Parse(context.CorrelationId);
        var editRequest = context.Input as InvokeEditRequest 
            ?? throw new InvalidOperationException("Invalid input: expected InvokeEditRequest.");
        // Only the side that the edit is given to resumes it: the owner does not do the edit of the back-office, nor the back-office the edit of the owner.
        if (editRequest.AsOwner != AllowOwner) {
            return Suspend();
        }

        var caseData = editRequest!.Data;
        // The one who edits is the actor from here on, so the data and the comment are saved under that name.
        context.SetVariable(CasesWorkflowConstants.WorkflowVariables.Actor.Current, editRequest.Actor);
        await CasesManager.Send(CaseId.Value, context.TryGetLastActor(), new Message {
            Data = caseData,
            Comment = editRequest.Comment,
            PrivateComment = true
        });

        Output = caseData;
        context.LogOutputProperty(this, "Output", caseData);
        return Outcome("Save", caseData);
    }
}
