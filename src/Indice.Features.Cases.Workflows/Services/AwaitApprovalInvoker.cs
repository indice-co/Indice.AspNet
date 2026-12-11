using Elsa.Persistence;
using Elsa.Services;
using Elsa.Services.Models;
using Indice.Features.Cases.Workflows.Activities;
using Indice.Features.Cases.Workflows.Bookmarks;
using Indice.Features.Cases.Workflows.Models;
using Indice.Features.Cases.Workflows.Services.Abstractions;

namespace Indice.Features.Cases.Workflows.Services;

internal class AwaitApprovalInvoker(
    IWorkflowLaunchpad workflowLaunchpad,
    IWorkflowInstanceStore workflowInstanceStore,
    IBookmarkFinder bookmarkFinder)
    : BaseActivityInvoker(workflowLaunchpad, workflowInstanceStore), IAwaitApprovalInvoker
{
    public Task<IEnumerable<CollectedWorkflow>> DispatchWorkflowsAsync(Guid caseId, InvokeApprovalRequest approvalRequest, CancellationToken cancellationToken = default) =>
        base.DispatchWorkflowsAsync(caseId, approvalRequest, cancellationToken);

    // The case ID alone does not tell the approval of the owner from the approval of the back-office: resume only an approval given to the side that sends it.
    public async Task<IEnumerable<CollectedWorkflow>> ExecuteWorkflowsAsync(Guid caseId, InvokeApprovalRequest approvalRequest, CancellationToken cancellationToken = default) {
        var instance = await GetWorkflowInstanceByCaseId(caseId, cancellationToken);
        var bookmarks = await bookmarkFinder.FindBookmarksAsync(nameof(AwaitApprovalActivity), [new AwaitApprovalBookmark(caseId.ToString())], caseId.ToString(), cancellationToken: cancellationToken);
        return await ExecuteBookmarksAsync(
            bookmarks.Where(x => x.WorkflowInstanceId == instance.Id && (x.Bookmark as AwaitApprovalBookmark)?.AllowOwner == approvalRequest.AsOwner),
            approvalRequest,
            cancellationToken);
    }
    
    protected override async Task<IEnumerable<WorkflowsQuery>> CreateWorkflowsQueries(Guid caseId, CancellationToken cancellationToken = default) => [
        new WorkflowsQuery(
            ActivityType: nameof(AwaitApprovalActivity),
            Bookmark: new AwaitApprovalBookmark(caseId.ToString()),
            CorrelationId: caseId.ToString(),
            WorkflowInstanceId: (await GetWorkflowInstanceByCaseId(caseId, cancellationToken)).Id
        )
    ];
}