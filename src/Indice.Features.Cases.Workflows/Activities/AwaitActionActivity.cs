using Elsa;
using Elsa.ActivityResults;
using Elsa.Attributes;
using Elsa.Design;
using Elsa.Expressions;
using Elsa.Services.Models;
using Indice.Features.Cases.Workflows.Extensions;
using Indice.Features.Cases.Workflows.Integrations;
using Indice.Features.Cases.Workflows.Models;

namespace Indice.Features.Cases.Workflows.Activities;

/// <summary>
/// A blocking activity that awaits signal from client.
/// <remarks>See: <a href="https://elsa-workflows.github.io/elsa-core/docs/next/guides/guides-blocking-activities">Elsa Blocking Activities</a></remarks>
/// </summary>
[Trigger(
    Category = "Cases",
    DisplayName = "Await Action",
    Description = "A blocking activity that handles a custom action.",
    Outcomes = new[] { OutcomeNames.Done }
)]
public class AwaitActionActivity(ICasesManager casesManager) : BaseBlockingActivity(casesManager)
{
    /// <summary>The Id of the action that will trigger the activity. It's hidden from the elsa dashboard and gets a unique value automatically.</summary>
    [ActivityInput(IsBrowsable = false)]
    public string ActionId { get; set; } = Guid.NewGuid().ToString();

    /// <summary>The name of the action button to show at Cases Back-office UI.</summary>
    [ActivityInput(
        Label = "Action Name",
        Hint = "The name of the action button to show at Cases Back-office UI.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? ActionName { get; set; }

    /// <summary>The label of the action button to show at Cases Back-office UI.</summary>
    [ActivityInput(
        Label = "Action Label",
        Hint = "The label of the action button to show at Cases Back-office UI.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? ActionLabel { get; set; }

    /// <summary>The Default Value of the action input to show at Cases Back-office UI.</summary>
    [ActivityInput(
        Label = "Action Input Default Value",
        Hint = "The Default Value of the action input to show at Cases Back-office UI.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal, SyntaxNames.JavaScript]
    )]
    public string? ActionInputDefaultValue { get; set; }

    /// <summary>The description of the action to show at Cases Back-office UI.</summary>
    [ActivityInput(
        Label = "Action Description",
        Hint = "The description of the action to show at Cases Back-office UI.",
        UIHint = ActivityInputUIHints.MultiLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? ActionDescription { get; set; }

    /// <summary>The class of the action button to show at Cases Back-office UI.</summary>
    [ActivityInput(
        Label = "Action Class",
        Hint = "The class of the action button to show at Cases Back-office UI.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? ActionClass { get; set; }

    /// <summary>Determines whether at the end of the action the user will be redirected to Cases list of Back-office UI.</summary>
    [ActivityInput(
        Label = "Redirect to List",
        Hint = "Determines whether at the end of the action the user will be redirected to Cases list of Back-office UI."
    )]
    public bool RedirectToList { get; set; }

    /// <summary>A response message that is returned if the action is completed with success.</summary>
    [ActivityInput(
        Label = "Success Message",
        Hint = "A response message that is returned if the action is completed with success.",
        UIHint = ActivityInputUIHints.MultiLine,
        DefaultSyntax = SyntaxNames.JavaScript,
        SupportedSyntaxes = [SyntaxNames.JavaScript, SyntaxNames.Liquid]
    )]
    public SuccessMessage? SuccessMessage { get; set; }

    /// <summary>User role that can proceed to this action. If left blank, all authenticated users can proceed to this action.</summary>
    [ActivityInput(
        Label = "Role",
        Hint = "User role that can proceed to this action. If left blank, all authenticated users can proceed to this action.",
        UIHint = ActivityInputUIHints.SingleLine,
        DefaultSyntax = SyntaxNames.Literal,
        SupportedSyntaxes = [SyntaxNames.Literal]
    )]
    public string? AllowedRole { get; set; } = string.Empty;

    /// <summary>Determines whether this action is for the owner of the case, who triggers it through the My Cases API. The back-office does not see or trigger such an action.</summary>
    [ActivityInput(
        Label = "Allow Owner",
        Hint = "Give this action to the owner of the case (and co-owners that can contribute), who trigger it through the My Cases API. The Back-office does not see or trigger it, so the Role is not used."
    )]
    public bool AllowOwner { get; set; }

    /// <summary>Determines whether the Back-Office UI will have an input element.</summary>
    [ActivityInput(
        Label = "Show Input to Back-Office UI",
        Hint = "Show an Input field to Back-Office UI and send the value to the output of this activity."
    )]
    public bool ShowInput { get; set; }

    /// <summary>The output probably</summary>
    [ActivityOutput]
    public object? Output { get; set; }

    /// <inheritdoc />
    protected override async Task<IActivityExecutionResult> OnExecuteInternalAsync(ActivityExecutionContext context) {
        CaseId ??= Guid.Parse(context.CorrelationId);
        var input = context.Input as InvokeActionRequest;

        Output = input?.Value ?? string.Empty;
        context.LogOutputProperty(this, nameof(Output), Output);
        
        // The one who triggers the action is the actor from here on, so the comment is saved under that name.
        context.SetVariable(CasesWorkflowConstants.WorkflowVariables.Actor.Current, input!.Actor);
        var comment = $"Action \"{ActionName}\" executed successfully";
        await CasesManager.Send(CaseId.Value, context.TryGetLastActor(), new Message {
            Comment = string.IsNullOrEmpty(input?.Value) ? $"{comment}." : $"{comment} with value \"{Output}\".",
            PrivateComment = true
        });

        return Done(Output);
    }
}