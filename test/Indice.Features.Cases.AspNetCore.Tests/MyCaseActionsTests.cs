using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentValidation;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Core.Services.CaseMessageService;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Authorization;
using Indice.Features.Cases.Server.Endpoints;
using Indice.Features.Cases.Server.Endpoints.Validators;
using Indice.Features.Cases.Server.Integration;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Indice.Features.Cases.Tests;

public class MyCaseActionsTests
{
    private const string Owner = "owner";
    private const string Reader = "reader";
    private const string Contributor = "contributor";
    private const string Stranger = "stranger";
    private readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Guid _caseId = Guid.NewGuid();
    private readonly Guid _managedCaseId = Guid.NewGuid();
    private readonly Guid _draftId = Guid.NewGuid();
    private readonly Guid _ownerActionId = Guid.NewGuid();
    private readonly Guid _backOfficeActionId = Guid.NewGuid();
    private readonly Dictionary<Guid, Guid> _publishedDataIds = [];
    private readonly Dictionary<Guid, Guid> _latestDataIds = [];
    private readonly ICasesWorkflowManager _workflowManager = Substitute.For<ICasesWorkflowManager>();
    private readonly ICaseApprovalService _approvalService = Substitute.For<ICaseApprovalService>();

    public MyCaseActionsTests() {
        // The workflow waits on two actions: one that the owner can trigger and one that is for the back-office only.
        _workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions {
            CustomActions = [
                new CustomAction { Id = _ownerActionId.ToString(), Name = "Resubmit", Label = "Resubmit", HasInput = true, AllowOwner = true },
                new CustomAction { Id = _backOfficeActionId.ToString(), Name = "Escalate", Label = "Escalate", AllowedRole = "Supervisor", AllowOwner = false }
            ]
        });
        _workflowManager.TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>())
            .Returns(new WorkflowInvocationResult(Success: true, []));
        _workflowManager.InvokeEditAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Any<bool>())
            .Returns(new WorkflowInvocationResult(Success: true, []));
        _workflowManager.InvokeApprovalAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ApprovalRequest>(), Arg.Any<bool>())
            .Returns(new WorkflowInvocationResult(Success: true, []));
    }

    [Fact]
    public async Task Actions_lists_only_what_the_workflow_allows_the_owner_to_trigger() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();

        var response = await Send(client, Owner, HttpMethod.Get, $"/my/cases/{_caseId}/actions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<CaseActions>(Json, TestContext.Current.CancellationToken);
        var action = Assert.Single(result!.CustomActions);
        Assert.Equal(_ownerActionId.ToString(), action.Id);
        Assert.Equal("Resubmit", action.Name);
        Assert.Equal("Resubmit", action.Label);
        Assert.True(action.HasInput);
        // the answer has the shape of the back-office one, and the actions of the back-office are not for the owner
        Assert.False(result.HasAssignment);
        Assert.False(result.HasUnassignment);
        Assert.False(result.HasEdit);
        Assert.False(result.HasApproval);

        // a workflow that waits on nothing, or no workflow at all, gives no actions
        _workflowManager.GetActionsByCaseId(_caseId).Returns(new AvailableActions());
        response = await Send(client, Owner, HttpMethod.Get, $"/my/cases/{_caseId}/actions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<CaseActions>(Json, TestContext.Current.CancellationToken))!.CustomActions);
        _workflowManager.GetActionsByCaseId(_caseId).Returns(new DefaultWorkflowActions());
        response = await Send(client, Owner, HttpMethod.Get, $"/my/cases/{_caseId}/actions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<CaseActions>(Json, TestContext.Current.CancellationToken))!.CustomActions);
    }

    [Fact]
    public async Task Trigger_runs_the_action_as_the_owner_and_publishes_the_latest_data() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        // the owner reads the published data: what was saved after it is not visible yet
        Assert.Equal("published", await ReadDataVersion(client, Owner, _caseId));

        var response = await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/trigger-action", new { id = _ownerActionId, value = "Corrected the address." });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _workflowManager.Received(1).TriggerActionAsync(
            Arg.Is<UserActor>(actor => actor.Id == Owner),
            _caseId,
            Arg.Is<ActionRequest>(request => request.Id == _ownerActionId && request.Value == "Corrected the address."));
        Assert.Equal(_latestDataIds[_caseId], await PublicDataId(host, _caseId));
        Assert.Equal("latest", await ReadDataVersion(client, Owner, _caseId));
    }

    [Fact]
    public async Task Trigger_refuses_an_action_that_the_workflow_does_not_allow_the_owner_to_trigger() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var url = $"/my/cases/{_caseId}/trigger-action";

        // an action of the back-office, an action that is not waiting and a request without an action
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { id = _backOfficeActionId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { id = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { value = "No action" })).StatusCode);
        // the allowed action stops being available when the workflow moves on
        _workflowManager.GetActionsByCaseId(_caseId).Returns(new AvailableActions());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { id = _ownerActionId })).StatusCode);

        await _workflowManager.DidNotReceive().TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>());
        Assert.Equal(_publishedDataIds[_caseId], await PublicDataId(host, _caseId));
    }

    [Fact]
    public async Task Trigger_that_the_workflow_refuses_publishes_nothing() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        _workflowManager.TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>())
            .Returns(new WorkflowInvocationResult(Success: false, [], "Status: 500 Response: internal details"));

        var response = await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/trigger-action", new { id = _ownerActionId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        // what the workflow host answered is not passed on to the customer
        Assert.DoesNotContain("internal details", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(_publishedDataIds[_caseId], await PublicDataId(host, _caseId));
    }

    [Fact]
    public async Task Only_the_owner_and_the_co_owners_that_can_contribute_reach_the_actions() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var actions = $"/my/cases/{_caseId}/actions";
        var trigger = $"/my/cases/{_caseId}/trigger-action";
        var request = new { id = _ownerActionId };

        // a reader looks at the case and does not act on it. Someone that takes no part in the case sees nothing of it.
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Get, actions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Post, trigger, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, actions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Post, trigger, request)).StatusCode);
        // a case that the back-office created for the customer is not handled through the My Cases API, also for its owner
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Owner, HttpMethod.Get, $"/my/cases/{_managedCaseId}/actions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_managedCaseId}/trigger-action", request)).StatusCode);
        // the same goes for the edit
        var edited = new { data = new { version = "edited" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Post, $"/my/cases/{_caseId}/edit", edited)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Post, $"/my/cases/{_caseId}/edit", edited)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_managedCaseId}/edit", edited)).StatusCode);
        // without a user there is no answer at all
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(actions, TestContext.Current.CancellationToken)).StatusCode);
        await _workflowManager.DidNotReceive().TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>());
        await _workflowManager.DidNotReceive().InvokeEditAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Any<bool>());
        Assert.Equal(_publishedDataIds[_caseId], await PublicDataId(host, _caseId));
        Assert.Equal(_publishedDataIds[_managedCaseId], await PublicDataId(host, _managedCaseId));

        // a contributor acts like the owner, under the contributor's own name
        Assert.Equal(HttpStatusCode.OK, (await Send(client, Contributor, HttpMethod.Get, actions)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Contributor, HttpMethod.Post, trigger, request)).StatusCode);
        await _workflowManager.Received(1).TriggerActionAsync(Arg.Is<UserActor>(actor => actor.Id == Contributor), _caseId, Arg.Any<ActionRequest>());
        Assert.Equal(_latestDataIds[_caseId], await PublicDataId(host, _caseId));
    }

    [Fact]
    public async Task The_back_office_does_not_see_or_trigger_the_actions_of_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var actions = $"/manage/cases/{_caseId}/actions";
        var trigger = $"/manage/cases/{_caseId}/trigger-action";
        const string Agent = "agent";
        const string Admin = "Administrator";
        const string Supervisor = $"{BasicRoleNames.CasesAdministrator},Supervisor";

        // an admin, and a user with the role of the back-office action, see that action and not the one of the owner
        foreach (var role in new[] { Admin, Supervisor }) {
            var action = Assert.Single(await BackOfficeActions(client, Agent, role));
            Assert.Equal(_backOfficeActionId.ToString(), action.Id);
        }
        // the action of the owner comes first and has no role: it is not the one that decides what the back-office user sees
        Assert.Empty(await BackOfficeActions(client, Agent, BasicRoleNames.CasesAdministrator));

        // the action of the owner is refused, also for an admin
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, trigger, new { id = _ownerActionId }, Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, trigger, new { id = _ownerActionId }, Supervisor)).StatusCode);
        // the back-office action still needs its role
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, trigger, new { id = _backOfficeActionId }, BasicRoleNames.CasesAdministrator)).StatusCode);
        await _workflowManager.DidNotReceive().TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>());
        // and goes through as before
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Agent, HttpMethod.Post, trigger, new { id = _backOfficeActionId }, Supervisor)).StatusCode);
        await _workflowManager.Received(1).TriggerActionAsync(Arg.Is<UserActor>(actor => actor.Id == Agent), _caseId, Arg.Is<ActionRequest>(request => request.Id == _backOfficeActionId));

        // a workflow that waits only on the owner gives the back-office nothing
        _workflowManager.GetActionsByCaseId(_caseId).Returns(new AvailableActions {
            CustomActions = [new CustomAction { Id = _ownerActionId.ToString(), Name = "Resubmit", Label = "Resubmit", AllowOwner = true }]
        });
        Assert.Empty(await BackOfficeActions(client, Agent, Admin));
        Assert.Empty(await BackOfficeActions(client, Agent, BasicRoleNames.CasesAdministrator));
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, trigger, new { id = _ownerActionId }, Admin)).StatusCode);
        await _workflowManager.Received(1).TriggerActionAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ActionRequest>());
        // the owner is not affected
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/trigger-action", new { id = _ownerActionId })).StatusCode);
    }

    [Fact]
    public async Task Edit_resumes_the_workflow_as_the_owner_and_publishes_the_latest_data() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        OwnerEditIsWaiting();
        UserActor? actor = null;
        string? comment = null;
        EditCaseRequest? sent = null;
        _workflowManager.InvokeEditAsync(default!, default, default, default!).ReturnsForAnyArgs(call => {
            actor = call.Arg<UserActor>();
            comment = call.Arg<string?>();
            sent = call.Arg<EditCaseRequest>();
            return new WorkflowInvocationResult(Success: true, []);
        });
        // the owner is told that the case can be edited, and reads the published data
        Assert.True((await Actions(client, Owner, $"/my/cases/{_caseId}/actions")).HasEdit);
        Assert.Equal("published", await ReadDataVersion(client, Owner, _caseId));

        var response = await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/edit", new { data = new { version = "edited" } });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _workflowManager.Received(1).InvokeEditAsync(Arg.Any<UserActor>(), _caseId, Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Is(true));
        Assert.Equal(Owner, actor!.Id);
        Assert.Contains($"{Owner}@example.test", comment);
        JsonNode data = sent!.Data;
        Assert.Equal("edited", data["version"]!.GetValue<string>());
        // the workflow saves the data: what is the latest after it, is what the owner reads
        Assert.Equal(_latestDataIds[_caseId], await PublicDataId(host, _caseId));
        Assert.Equal("latest", await ReadDataVersion(client, Owner, _caseId));
    }

    [Fact]
    public async Task Edit_keeps_the_fields_that_are_not_in_the_schema_of_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        OwnerEditIsWaiting();
        EditCaseRequest? sent = null;
        _workflowManager.InvokeEditAsync(default!, default, default, default!).ReturnsForAnyArgs(call => {
            sent = call.Arg<EditCaseRequest>();
            return new WorkflowInvocationResult(Success: true, []);
        });
        var url = $"/my/cases/{_caseId}/edit";
        // the case holds fields of the owner (iban, address) and fields of the back-office (riskScore, notes)
        const string Saved = """{"iban":"old","address":{"city":"Athens"},"riskScore":7,"notes":["checked"]}""";

        // a case type with a schema for the owner and one for the back-office
        await SetSchemaAndLatestData(host, """
            {
              "frontend": { "type": "object", "properties": { "iban": { "type": "string" }, "address": { "type": "object" } } },
              "backoffice": { "type": "object", "properties": { "iban": { "type": "string" }, "riskScore": { "type": "number" } } }
            }
            """, Saved);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, url, new { data = new { iban = "new", riskScore = 0, unknown = "x" } })).StatusCode);
        var data = sent!.Data.AsObject();
        // the fields of the owner are what the owner sent: a field that was not sent is removed
        Assert.Equal("new", data["iban"]!.GetValue<string>());
        Assert.False(data.ContainsKey("address"));
        // the rest stays as it was, and is not taken from the request
        Assert.Equal(7, data["riskScore"]!.GetValue<int>());
        Assert.Equal("checked", data["notes"]![0]!.GetValue<string>());
        Assert.False(data.ContainsKey("unknown"));

        // data that is not an object is refused: it would replace the fields of the back-office
        sent = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { data = Array.Empty<int>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { data = "x" })).StatusCode);
        Assert.Null(sent);

        // a case type with one schema for both: what the schema does not name stays as it was
        await SetSchemaAndLatestData(host, """{ "type": "object", "properties": { "iban": { "type": "string" } } }""", Saved);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, url, new { data = new { iban = "newer", riskScore = 0 } })).StatusCode);
        data = sent!.Data.AsObject();
        Assert.Equal("newer", data["iban"]!.GetValue<string>());
        Assert.Equal("Athens", data["address"]!["city"]!.GetValue<string>());
        Assert.Equal(7, data["riskScore"]!.GetValue<int>());

        // a schema that names no properties cannot tell the fields apart: the request replaces the data
        await SetSchemaAndLatestData(host, "{}", Saved);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, url, new { data = new { iban = "newest" } })).StatusCode);
        data = sent!.Data.AsObject();
        Assert.Equal("newest", data["iban"]!.GetValue<string>());
        Assert.False(data.ContainsKey("riskScore"));
    }

    private async Task SetSchemaAndLatestData(IHost host, string schema, string data) {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
        (await db.CaseTypes.SingleAsync(TestContext.Current.CancellationToken)).DataSchema = JsonNode.Parse(schema)!;
        (await db.CaseData.SingleAsync(x => x.Id == _latestDataIds[_caseId], TestContext.Current.CancellationToken)).Data = JsonNode.Parse(data);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Edit_is_refused_unless_the_workflow_gives_it_to_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var url = $"/my/cases/{_caseId}/edit";
        var edited = new { data = new { version = "edited" } };

        // the workflow waits on no edit
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, edited)).StatusCode);
        // an edit of the back-office is not for the owner
        BackOfficeEditIsWaiting();
        Assert.False((await Actions(client, Owner, $"/my/cases/{_caseId}/actions")).HasEdit);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, edited)).StatusCode);
        // a request without data
        OwnerEditIsWaiting();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { })).StatusCode);
        await _workflowManager.DidNotReceive().InvokeEditAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Any<bool>());

        // an edit that the workflow refuses publishes nothing, and what the workflow host answered is not passed on to the customer
        _workflowManager.InvokeEditAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Any<bool>())
            .Returns(new WorkflowInvocationResult(Success: false, [], "Status: 500 Response: internal details"));
        var response = await Send(client, Owner, HttpMethod.Post, url, edited);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("internal details", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(_publishedDataIds[_caseId], await PublicDataId(host, _caseId));
    }

    [Fact]
    public async Task A_submitted_case_takes_data_and_files_only_while_the_workflow_gives_the_edit_to_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var edited = new { data = new { version = "edited" } };

        // a draft is changed freely: it has no workflow to ask yet
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Put, $"/my/cases/{_draftId}", edited)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, Owner, _draftId)).StatusCode);
        await _workflowManager.DidNotReceive().GetActionsByCaseId(_draftId);

        // a submitted case does not take a file while the workflow waits on no edit, or on an edit of the back-office
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, Owner, _caseId)).StatusCode);
        BackOfficeEditIsWaiting();
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, Owner, _caseId)).StatusCode);
        // and it takes one while the edit is the owner's
        OwnerEditIsWaiting();
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, Owner, _caseId)).StatusCode);

        // the data of a submitted case are not replaced in place, also while the edit is the owner's: they go through the workflow
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Put, $"/my/cases/{_caseId}", edited)).StatusCode);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
        Assert.Equal(_latestDataIds[_caseId], (await db.Cases.AsNoTracking().SingleAsync(c => c.Id == _caseId, TestContext.Current.CancellationToken)).DataId);
        Assert.NotEqual(_latestDataIds[_draftId], (await db.Cases.AsNoTracking().SingleAsync(c => c.Id == _draftId, TestContext.Current.CancellationToken)).DataId);
        Assert.Equal(1, await db.Attachments.CountAsync(a => a.CaseId == _caseId, TestContext.Current.CancellationToken));
        Assert.Equal(1, await db.Attachments.CountAsync(a => a.CaseId == _draftId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_back_office_does_not_see_or_do_the_edit_of_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var actions = $"/manage/cases/{_caseId}/actions";
        var edit = $"/manage/cases/{_caseId}/edit";
        var edited = new { data = new { version = "edited" } };
        const string Agent = "agent";
        const string Admin = "Administrator";
        const string Supervisor = $"{BasicRoleNames.CasesAdministrator},Supervisor";

        // the edit of the owner is not shown to the back-office and is refused, also for an admin
        OwnerEditIsWaiting();
        Assert.False((await Actions(client, Agent, actions, Admin)).HasEdit);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, edit, edited, Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, edit, edited, Supervisor)).StatusCode);
        await _workflowManager.DidNotReceive().InvokeEditAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Any<bool>());
        // the owner is not affected
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/edit", edited)).StatusCode);
        await _workflowManager.Received(1).InvokeEditAsync(Arg.Is<UserActor>(actor => actor.Id == Owner), _caseId, Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Is(true));

        // an edit without the setting stays with the back-office, with its role, as before
        BackOfficeEditIsWaiting();
        Assert.True((await Actions(client, Agent, actions, Admin)).HasEdit);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, edit, edited, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Agent, HttpMethod.Post, edit, edited, Supervisor)).StatusCode);
        await _workflowManager.Received(1).InvokeEditAsync(Arg.Is<UserActor>(actor => actor.Id == Agent), _caseId, Arg.Any<string?>(), Arg.Any<EditCaseRequest>(), Arg.Is(false));
    }

    [Fact]
    public async Task Approval_resumes_the_workflow_as_the_owner_and_publishes_the_latest_data() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        OwnerApprovalIsWaiting();
        var url = $"/my/cases/{_caseId}/approve";
        // the owner is told that the case waits for a decision, and reads the published data
        Assert.True((await Actions(client, Owner, $"/my/cases/{_caseId}/actions")).HasApproval);
        Assert.Equal("published", await ReadDataVersion(client, Owner, _caseId));

        var response = await Send(client, Owner, HttpMethod.Post, url, new { action = "Reject", comment = "The amount is wrong." });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _workflowManager.Received(1).InvokeApprovalAsync(
            Arg.Is<UserActor>(actor => actor.Id == Owner),
            _caseId,
            Arg.Is<ApprovalRequest>(request => request.Action == Approval.Reject && request.Comment == "The amount is wrong."), Arg.Is(true));
        Assert.Equal(_latestDataIds[_caseId], await PublicDataId(host, _caseId));
        Assert.Equal("latest", await ReadDataVersion(client, Owner, _caseId));

        // a co-owner that can contribute decides too, under the co-owner's own name
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Contributor, HttpMethod.Post, url, new { action = "Approve" })).StatusCode);
        await _workflowManager.Received(1).InvokeApprovalAsync(
            Arg.Is<UserActor>(actor => actor.Id == Contributor),
            _caseId,
            Arg.Is<ApprovalRequest>(request => request.Action == Approval.Approve), Arg.Is(true));
        // "Block previous approver" is for the back-office: the one that decided last decides again
        _approvalService.GetLastApproval(_caseId).Returns(new CaseApproval { CreatedBy = Audit(Owner), Action = Approval.Reject, Committed = true });
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, url, new { action = "Approve" })).StatusCode);
        await _workflowManager.Received(2).InvokeApprovalAsync(Arg.Is<UserActor>(actor => actor.Id == Owner), _caseId, Arg.Any<ApprovalRequest>(), Arg.Is(true));
    }

    [Fact]
    public async Task Approval_is_refused_unless_the_workflow_gives_it_to_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var url = $"/my/cases/{_caseId}/approve";
        var approve = new { action = "Approve" };

        // the workflow waits on no approval
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, approve)).StatusCode);
        // an approval of the back-office is not for the owner
        BackOfficeApprovalIsWaiting();
        Assert.False((await Actions(client, Owner, $"/my/cases/{_caseId}/actions")).HasApproval);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, approve)).StatusCode);
        // a decision that is neither approve nor reject
        OwnerApprovalIsWaiting();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Owner, HttpMethod.Post, url, new { action = "Maybe" })).StatusCode);
        // a reader looks at the case and does not decide. Someone that takes no part in the case, and a case that the back-office created.
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Post, url, approve)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Post, url, approve)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_managedCaseId}/approve", approve)).StatusCode);
        await _workflowManager.DidNotReceive().InvokeApprovalAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ApprovalRequest>(), Arg.Any<bool>());

        // an approval that the workflow refuses publishes nothing, and what the workflow host answered is not passed on to the customer
        _workflowManager.InvokeApprovalAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ApprovalRequest>(), Arg.Any<bool>())
            .Returns(new WorkflowInvocationResult(Success: false, [], "Status: 500 Response: internal details"));
        var response = await Send(client, Owner, HttpMethod.Post, url, approve);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("internal details", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(_publishedDataIds[_caseId], await PublicDataId(host, _caseId));
    }

    [Fact]
    public async Task The_back_office_does_not_see_or_do_the_approval_of_the_owner() {
        using var host = await CreateHost();
        using var client = host.GetTestClient();
        var actions = $"/manage/cases/{_caseId}/actions";
        var url = $"/manage/cases/{_caseId}/approve";
        var approve = new { action = "Approve" };
        const string Agent = "agent";
        const string Admin = "Administrator";
        const string Supervisor = $"{BasicRoleNames.CasesAdministrator},Supervisor";

        // the approval of the owner is not shown to the back-office and is refused, also for an admin
        OwnerApprovalIsWaiting();
        Assert.False((await Actions(client, Agent, actions, Admin)).HasApproval);
        Assert.False((await Actions(client, Agent, actions, Supervisor)).HasApproval);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, url, approve, Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, url, approve, Supervisor)).StatusCode);
        await _workflowManager.DidNotReceive().InvokeApprovalAsync(Arg.Any<UserActor>(), Arg.Any<Guid>(), Arg.Any<ApprovalRequest>(), Arg.Any<bool>());
        // the owner is not affected
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, $"/my/cases/{_caseId}/approve", approve)).StatusCode);
        await _workflowManager.Received(1).InvokeApprovalAsync(Arg.Is<UserActor>(actor => actor.Id == Owner), _caseId, Arg.Any<ApprovalRequest>(), Arg.Is(true));

        // an approval without the setting stays with the back-office, with its role, as before
        BackOfficeApprovalIsWaiting();
        Assert.True((await Actions(client, Agent, actions, Admin)).HasApproval);
        Assert.True((await Actions(client, Agent, actions, Supervisor)).HasApproval);
        Assert.False((await Actions(client, Agent, actions, BasicRoleNames.CasesAdministrator)).HasApproval);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Send(client, Agent, HttpMethod.Post, url, approve, BasicRoleNames.CasesAdministrator)).StatusCode);
        await _workflowManager.DidNotReceive().InvokeApprovalAsync(Arg.Is<UserActor>(actor => actor.Id == Agent), Arg.Any<Guid>(), Arg.Any<ApprovalRequest>(), Arg.Any<bool>());
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Agent, HttpMethod.Post, url, new { action = "Reject", comment = "Not eligible." }, Supervisor)).StatusCode);
        await _workflowManager.Received(1).InvokeApprovalAsync(
            Arg.Is<UserActor>(actor => actor.Id == Agent),
            _caseId,
            Arg.Is<ApprovalRequest>(request => request.Action == Approval.Reject && request.Comment == "Not eligible."), Arg.Is(false));
    }

    private void OwnerApprovalIsWaiting() => _workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions {
        ApprovalBookmarks = [new AwaitApprovalBookmark { CaseId = _caseId.ToString(), AllowOwner = true, BlockPreviousApprover = true }]
    });

    private void BackOfficeApprovalIsWaiting() => _workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions {
        ApprovalBookmarks = [new AwaitApprovalBookmark { CaseId = _caseId.ToString(), Role = "Supervisor" }]
    });

    private void OwnerEditIsWaiting() => _workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions {
        EditBookmarks = [new AwaitEditBookmark { CaseId = _caseId.ToString(), AllowOwner = true }]
    });

    private void BackOfficeEditIsWaiting() => _workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions {
        EditBookmarks = [new AwaitEditBookmark { CaseId = _caseId.ToString(), Role = "Supervisor" }]
    });

    private async Task<CaseActions> Actions(HttpClient client, string user, string url, string? role = null) {
        var response = await Send(client, user, HttpMethod.Get, url, role: role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CaseActions>(Json, TestContext.Current.CancellationToken))!;
    }

    private async Task<List<CustomCaseAction>> BackOfficeActions(HttpClient client, string user, string role) =>
        (await Actions(client, user, $"/manage/cases/{_caseId}/actions", role)).CustomActions;

    private async Task<HttpResponseMessage> Upload(HttpClient client, string user, Guid caseId) {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/my/cases/{caseId}/attachments");
        request.Headers.Add("X-Test-User", user);
        request.Content = new MultipartFormDataContent {
            { new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } }, "file", "note.png" }
        };
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<Guid?> PublicDataId(IHost host, Guid caseId) {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
        return (await db.Cases.AsNoTracking().SingleAsync(c => c.Id == caseId, TestContext.Current.CancellationToken)).PublicDataId;
    }

    private async Task<string?> ReadDataVersion(HttpClient client, string user, Guid caseId) {
        var response = await Send(client, user, HttpMethod.Get, $"/my/cases/{caseId}?includeAttachmentData=false");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var @case = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return @case.GetProperty("data").GetProperty("version").GetString();
    }

    private AuditMeta Audit(string id) => new() { Id = id, Name = id, Email = $"{id}@example.test", When = DateTimeOffset.UtcNow };

    /// <summary>
    /// Two submitted cases of the same owner, one from the customer's channel and one that the back-office created, and a draft.
    /// Each has a published version of its data and a later one that is not published yet.
    /// </summary>
    private async Task Seed(CasesDbContext db) {
        var caseType = new DbCaseType { Id = Guid.NewGuid(), Code = "T", Title = "Test", DataSchema = JsonNode.Parse("{}")! };
        var checkpointType = new DbCheckpointType { Id = Guid.NewGuid(), CaseTypeId = caseType.Id, Code = "Returned", Status = CaseStatus.InProgress };
        db.CaseTypes.Add(caseType);
        db.CheckpointTypes.Add(checkpointType);
        (Guid Id, string Channel, bool Draft)[] cases = [
            (_caseId, "web", false),
            (_managedCaseId, CasesCoreConstants.Channels.Managed, false),
            (_draftId, "web", true)
        ];
        var entities = cases.Select(x => new DbCase {
            Id = x.Id,
            CaseTypeId = caseType.Id,
            Channel = x.Channel,
            Draft = x.Draft,
            CreatedBy = Audit(Owner),
            Owner = new ContactMeta { UserId = Owner, FirstName = "Olivia", LastName = "Owner" }
        }).ToList();
        db.Cases.AddRange(entities);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // The case and its current checkpoint and data point at each other, so they are linked in a second step.
        foreach (var entity in entities) {
            var checkpoint = new DbCheckpoint { Id = Guid.NewGuid(), CaseId = entity.Id, CheckpointTypeId = checkpointType.Id, CreatedBy = Audit(Owner) };
            var published = new DbCaseData { Id = Guid.NewGuid(), CaseId = entity.Id, CreatedBy = Audit(Owner), Data = JsonNode.Parse("{\"version\":\"published\"}") };
            var latest = new DbCaseData { Id = Guid.NewGuid(), CaseId = entity.Id, CreatedBy = Audit(Owner), Data = JsonNode.Parse("{\"version\":\"latest\"}") };
            db.Checkpoints.Add(checkpoint);
            db.CaseData.AddRange(published, latest);
            entity.CheckpointId = checkpoint.Id;
            entity.PublicCheckpointId = checkpoint.Id;
            entity.DataId = latest.Id;
            entity.PublicDataId = published.Id;
            _publishedDataIds[entity.Id] = published.Id;
            _latestDataIds[entity.Id] = latest.Id;
        }
        db.CaseCoOwners.AddRange(
            new DbCaseCoOwner { CaseId = _caseId, UserId = Reader, FirstName = Reader, LastName = "Doe", Permission = ContactPermission.Reader, AddedBy = Audit(Owner) },
            new DbCaseCoOwner { CaseId = _caseId, UserId = Contributor, FirstName = Contributor, LastName = "Doe", Permission = ContactPermission.Contributor, AddedBy = Audit(Owner) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<IHost> CreateHost() {
        var database = Guid.NewGuid().ToString();
        var host = await new HostBuilder().ConfigureWebHost(builder => {
            builder.UseTestServer();
            builder.ConfigureServices(services => {
                services.AddRouting();
                services.Configure<CaseServerOptions>(_ => { });
                services.Configure<CasesOptions>(options => {
                    options.ReferenceNumberEnabled = false;
                });
                services.AddLogging();
                services.AddHttpContextAccessor();
                services.AddDistributedMemoryCache();
                // as a host does (AddMinimalApiDefaults): an approval is sent as "Approve" or "Reject"
                services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
                services.AddLimitUpload();
                services.AddEndpointParameterFluentValidation();
                services.AddValidatorsFromAssemblyContaining<ActionRequestValidator>();
                services.AddDbContext<CasesDbContext>(o => o.UseInMemoryDatabase(database));
                services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Bearer", _ => { });
                services.AddAuthorization();
                services.AddTransient<IAuthorizationHandler, CasesAccessOwnerHandler>();
                services.AddTransient<IAuthorizationHandler, CasesAccessRoleBasedHandler>();
                services.AddTransient<IAuthorizationHandler, CasesAccessMemberHandler>();
                services.AddTransient<IAuthorizationHandler, DefaultCasesRolesHandler>();
                services.AddSingleton(_workflowManager);
                services.AddSingleton(Substitute.For<ICaseActionsService>());
                services.AddSingleton(_approvalService);
                services.AddSingleton(Substitute.For<ICaseDataInitializer>());
                services.AddSingleton(Substitute.For<ICaseAttachmentScanService>());
                services.AddTransient<ISchemaValidator, CasesJsonSchemaValidator>();
                services.AddSingleton<CasesMessageDescriber>();
                services.AddSingleton(Substitute.For<IPlatformEventService>());
                services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
                services.AddSingleton(Substitute.For<IAdminCaseMessageService>());
                services.AddTransient<IMyCaseMessageService, MyCaseMessageService>();
                services.AddSingleton(Substitute.For<IJsonTranslationService>());
                services.AddSingleton(Substitute.For<ICaseTemplateService>());
                services.AddSingleton(Substitute.For<ICasePdfService>());
                services.AddSingleton(new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));
                services.AddTransient<IMyCaseService, MyCaseService>();
                services.AddTransient<IAdminCaseService, AdminCaseService>();
            });
            builder.Configure(app => {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => {
                    endpoints.MapMyCases();
                    endpoints.MapMyWorkflowInvoker();
                    endpoints.MapAdminCases();
                    endpoints.MapAdminWorkflowInvoker();
                });
            });
        }).StartAsync(TestContext.Current.CancellationToken);
        using var scope = host.Services.CreateScope();
        await Seed(scope.ServiceProvider.GetRequiredService<CasesDbContext>());
        return host;
    }

    private async Task<HttpResponseMessage> Send(HttpClient client, string user, HttpMethod method, string url, object? body = null, string? role = null) {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Test-User", user);
        if (role is not null) {
            request.Headers.Add("X-Test-Role", role);
        }
        if (body is not null) {
            request.Content = JsonContent.Create(body, options: Json);
        }
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
            var user = Request.Headers["X-Test-User"].ToString();
            if (string.IsNullOrEmpty(user)) {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var claims = new List<Claim> {
                new(BasicClaimTypes.Subject, user),
                new(BasicClaimTypes.Scope, CasesCoreConstants.DefaultScopeName),
                new(BasicClaimTypes.Email, $"{user}@example.test"),
                new(BasicClaimTypes.GivenName, user),
                new(BasicClaimTypes.FamilyName, "Tester")
            };
            // a back-office user comes with roles, separated by a comma
            claims.AddRange(Request.Headers["X-Test-Role"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(role => new Claim(BasicClaimTypes.Role, role)));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, nameType: null, roleType: BasicClaimTypes.Role));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
