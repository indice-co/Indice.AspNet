using Elsa.Persistence;
using Elsa.Services;
using Elsa.Services.Models;
using Indice.Features.Cases.Workflows.Activities;
using Indice.Features.Cases.Workflows.Bookmarks;
using Indice.Features.Cases.Workflows.Models;
using Indice.Features.Cases.Workflows.Services.Abstractions;

namespace Indice.Features.Cases.Workflows.Services;

internal class AwaitEditInvoker(IWorkflowLaunchpad workflowLaunchpad, IWorkflowInstanceStore workflowInstanceStore, IBookmarkFinder bookmarkFinder)
    : BaseActivityInvoker(workflowLaunchpad, workflowInstanceStore), IAwaitEditInvoker
{
    public Task<IEnumerable<CollectedWorkflow>> DispatchWorkflowsAsync(Guid caseId, InvokeEditRequest request, CancellationToken cancellationToken = default) =>
        base.DispatchWorkflowsAsync(caseId, request, cancellationToken);

    // The case ID alone does not tell the edit of the owner from the edit of the back-office: resume only an edit given to the side that sends it.
    public async Task<IEnumerable<CollectedWorkflow>> ExecuteWorkflowsAsync(Guid caseId, InvokeEditRequest request, CancellationToken cancellationToken = default) {
        var instance = await GetWorkflowInstanceByCaseId(caseId, cancellationToken);
        var bookmarks = await bookmarkFinder.FindBookmarksAsync(nameof(AwaitEditActivity), [new AwaitEditBookmark(caseId.ToString())], caseId.ToString(), cancellationToken: cancellationToken);
        return await ExecuteBookmarksAsync(
            bookmarks.Where(x => x.WorkflowInstanceId == instance.Id && (x.Bookmark as AwaitEditBookmark)?.AllowOwner == request.AsOwner),
            request,
            cancellationToken);
    }

    protected override async Task<IEnumerable<WorkflowsQuery>> CreateWorkflowsQueries(Guid caseId, CancellationToken cancellationToken = default) => [
        new WorkflowsQuery(
            ActivityType: nameof(AwaitEditActivity),
            Bookmark: new AwaitEditBookmark(caseId.ToString()),
            CorrelationId: caseId.ToString(),
            WorkflowInstanceId: (await GetWorkflowInstanceByCaseId(caseId, cancellationToken)).Id
        )
    ];
}