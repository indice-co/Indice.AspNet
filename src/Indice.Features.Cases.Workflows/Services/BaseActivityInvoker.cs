using Elsa;
using Elsa.Models;
using Elsa.Persistence;
using Elsa.Services;
using Elsa.Services.Models;

namespace Indice.Features.Cases.Workflows.Services;

internal abstract class BaseActivityInvoker(
    IWorkflowLaunchpad workflowLaunchpad,
    IWorkflowInstanceStore workflowInstanceStore)
{
    private readonly IWorkflowLaunchpad _workflowLaunchpad = workflowLaunchpad ?? throw new ArgumentNullException(nameof(workflowLaunchpad));
    private readonly IWorkflowInstanceStore _workflowInstanceStore = workflowInstanceStore ?? throw new ArgumentNullException(nameof(workflowInstanceStore));

    /// <summary>
    /// Dispatching a workflow will not execute the workflow directly, but instead send an instruction to a message queue.
    /// A background worker will process this queue, and therefore, execute the workflow in the background.
    /// </summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="input">The input data for the activity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected async Task<IEnumerable<CollectedWorkflow>> DispatchWorkflowsAsync<TWorkflowInput>(Guid caseId, TWorkflowInput input, CancellationToken cancellationToken = default) {
        var queries = (await CreateWorkflowsQueries(caseId, cancellationToken))
            .Concat(await CreateWorkflowsQueries(caseId, input, cancellationToken)).ToList();

        // Loop until a workflow has been dispatched. Then break the loop (Avoid multiple dispatches)
        var collectedWorkflows = new List<CollectedWorkflow>();
        foreach (var query in queries.TakeWhile(_ => !collectedWorkflows.Any())) {
            collectedWorkflows.AddRange(await _workflowLaunchpad.CollectAndDispatchWorkflowsAsync(query, new WorkflowInput(input), cancellationToken));
        }
        return collectedWorkflows;
    }

    /// <summary>Executing a workflow will execute the workflow directly before returning.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="input">The input data for the activity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected async Task<IEnumerable<CollectedWorkflow>> ExecuteWorkflowsAsync<TWorkflowInput>(Guid caseId, TWorkflowInput input, CancellationToken cancellationToken = default) {
        var queries = (await CreateWorkflowsQueries(caseId, cancellationToken))
            .Concat(await CreateWorkflowsQueries(caseId, input, cancellationToken)).ToList();

        // Loop until a workflow has been executed. Then break the loop (Avoid multiple executions)
        var collectedWorkflows = new List<CollectedWorkflow>();
        foreach (var query in queries.TakeWhile(_ => !collectedWorkflows.Any())) {
            var collectedWorkflowsList = await _workflowLaunchpad.CollectAndExecuteWorkflowsAsync(query, new WorkflowInput(input));
            collectedWorkflows.AddRange(collectedWorkflowsList);
        }
        return collectedWorkflows;
    }

    /// <summary>
    /// Executes the activity of the first of the <paramref name="bookmarks"/> that the workflow still waits on. The workflow instance is locked, and runs only while it
    /// waits on that very activity: a request that found the bookmark does not resume another activity that the workflow moved to in the meantime.
    /// </summary>
    /// <param name="bookmarks">The bookmarks of the activities to resume.</param>
    /// <param name="input">The input data for the activity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected async Task<IEnumerable<CollectedWorkflow>> ExecuteBookmarksAsync<TWorkflowInput>(IEnumerable<BookmarkFinderResult> bookmarks, TWorkflowInput input, CancellationToken cancellationToken = default) {
        foreach (var bookmark in bookmarks) {
            var result = await _workflowLaunchpad.ExecutePendingWorkflowAsync(bookmark.WorkflowInstanceId, bookmark.ActivityId, new WorkflowInput(input), cancellationToken);
            if (result.Executed) {
                return [new CollectedWorkflow(bookmark.WorkflowInstanceId, result.WorkflowInstance, bookmark.ActivityId)];
            }
        }
        return [];
    }

    /// <summary>Create the Workflow Query based on each bookmark's logic.</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns></returns>
    protected abstract Task<IEnumerable<WorkflowsQuery>> CreateWorkflowsQueries(Guid caseId, CancellationToken cancellationToken = default);

    /// <summary>Create the Workflow Query based on each bookmark's logic with the invokers' input as parameter. Default implementation is an empty list.</summary>
    /// <typeparam name="TWorkflowInput"></typeparam>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="input">The input that passed to the Invoker.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns></returns>
    protected virtual Task<IEnumerable<WorkflowsQuery>> CreateWorkflowsQueries<TWorkflowInput>(Guid caseId,
        TWorkflowInput input, CancellationToken cancellationToken = default) => Task.FromResult(Enumerable.Empty<WorkflowsQuery>());

    /// <summary>Get the Workflow instance where CorrelationId is the CaseId</summary>
    /// <param name="caseId">The Id of the case.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    protected async Task<WorkflowInstance> GetWorkflowInstanceByCaseId(Guid caseId, CancellationToken cancellationToken = default)
        => await _workflowInstanceStore.FindByCorrelationIdAsync(caseId.ToString(), cancellationToken)
           ?? throw new Exception($"No workflow instances found for CaseId {caseId}.");
}