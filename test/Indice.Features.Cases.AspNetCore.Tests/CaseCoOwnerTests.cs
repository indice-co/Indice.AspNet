using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Core.Services.CaseMessageService;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Authorization;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Indice.Features.Cases.Tests;

public class CaseCoOwnerTests : IAsyncDisposable
{
    private const string Owner = "owner";
    private const string Reader = "reader";
    private const string Contributor = "contributor";
    private const string FullCoOwner = "full";
    private const string Stranger = "stranger";
    private const string Administrator = "administrator";
    private const string Manager = "manager";
    private readonly UserActor BackOfficeUser = new() { Id = Administrator, Name = "Back Office", Email = "back-office@example.test" };
    private readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Guid _draftId = Guid.NewGuid();
    private readonly Guid _secondDraftId = Guid.NewGuid();
    private readonly Guid _submittedId = Guid.NewGuid();
    private readonly Guid _completedId = Guid.NewGuid();
    private DbContextOptions<CasesDbContext>? _sqlServerOptions;

    [Fact]
    public void Model_maps_the_co_owners_to_their_own_table_with_one_cascading_relationship() {
        using var db = new CasesDbContext(new DbContextOptionsBuilder<CasesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var entity = db.Model.FindEntityType(typeof(DbCaseCoOwner))!;
        Assert.Equal("CaseCoOwner", entity.GetTableName());
        // a user co-owns a case once: the user and the case are the key
        Assert.Equal([nameof(DbCaseCoOwner.UserId), nameof(DbCaseCoOwner.CaseId)], entity.FindPrimaryKey()!.Properties.Select(x => x.Name));
        var foreignKey = Assert.Single(entity.GetForeignKeys());
        Assert.Equal(typeof(DbCase), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(nameof(DbCase.CoOwners), foreignKey.PrincipalToDependent!.Name);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
    }

    [Fact]
    public async Task Add_adds_a_co_owner_once_and_update_changes_the_permission() {
        await using var db = await CreateSqlServerContext();
        await Seed(db);
        var events = Substitute.For<IPlatformEventService>();
        var service = CreateAdminService(db, events);

        var added = await service.AddCoOwner(BackOfficeUser, _submittedId, new ContactMeta {
            UserId = "co-1", Reference = "REF-1", FirstName = "Maria", LastName = "Doe", Tin = "123456789"
        }, ContactPermission.Reader);

        Assert.True(added);
        var row = await db.CaseCoOwners.AsNoTracking().SingleAsync(x => x.CaseId == _submittedId, TestContext.Current.CancellationToken);
        Assert.Equal("co-1", row.UserId);
        Assert.Equal("REF-1", row.Reference);
        Assert.Equal("123456789", row.Tin);
        Assert.Equal(ContactPermission.Reader, row.Permission);
        Assert.Equal(Administrator, row.AddedBy.Id);
        Assert.NotNull(row.AddedBy.When);
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => IsAddedEvent(e, _submittedId, "co-1", ContactPermission.Reader)));

        // the same user cannot be added again: nothing changes and no second addition is published
        await Assert.ThrowsAsync<BusinessException>(() => service.AddCoOwner(BackOfficeUser, _submittedId, new ContactMeta { UserId = "co-1", FirstName = "Maria", LastName = "Smith" }, ContactPermission.Contributor));
        row = await db.CaseCoOwners.AsNoTracking().SingleAsync(x => x.CaseId == _submittedId, TestContext.Current.CancellationToken);
        Assert.Equal(ContactPermission.Reader, row.Permission);
        Assert.Equal("Doe", row.LastName);
        await events.Received(1).Publish(Arg.Any<CaseCoOwnerAddedEvent>());

        // an update changes the permission only, and publishes it
        Assert.True(await service.UpdateCoOwner(BackOfficeUser, _submittedId, "co-1", ContactPermission.Contributor));
        row = await db.CaseCoOwners.AsNoTracking().SingleAsync(x => x.CaseId == _submittedId, TestContext.Current.CancellationToken);
        Assert.Equal(ContactPermission.Contributor, row.Permission);
        Assert.Equal("Doe", row.LastName);
        Assert.Equal("REF-1", row.Reference);
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => IsPermissionChangedEvent(e, _submittedId, "co-1", ContactPermission.Contributor)));

        // a user that is not a co-owner of the case, or a case that does not exist, has nothing to update
        Assert.False(await service.UpdateCoOwner(BackOfficeUser, _submittedId, "someone-else", ContactPermission.Contributor));
        Assert.False(await service.UpdateCoOwner(BackOfficeUser, Guid.NewGuid(), "co-1", ContactPermission.Contributor));
        await events.Received(1).Publish(Arg.Any<CaseCoOwnerPermissionChangedEvent>());
    }

    [Fact]
    public async Task Add_that_loses_to_a_simultaneous_add_of_the_same_user_is_refused() {
        var rival = new RivalSave();
        _sqlServerOptions = new DbContextOptionsBuilder<CasesDbContext>().UseSqlServer(SqlServerConnectionString(Guid.NewGuid().ToString())).Options;
        await using var db = new CasesDbContext(new DbContextOptionsBuilder<CasesDbContext>(_sqlServerOptions).AddInterceptors(rival).Options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        await Seed(db);
        var events = Substitute.For<IPlatformEventService>();
        var service = CreateAdminService(db, events);

        // another request adds the same user after this one has read that the user is not a co-owner yet, and the primary key refuses this one
        rival.BeforeSave = async () => {
            await using var other = new CasesDbContext(_sqlServerOptions);
            other.CaseCoOwners.Add(CoOwner(_submittedId, "co-1", ContactPermission.Reader));
            await other.SaveChangesAsync();
        };
        await Assert.ThrowsAsync<BusinessException>(() => service.AddCoOwner(BackOfficeUser, _submittedId, new ContactMeta { UserId = "co-1" }, ContactPermission.Reader));

        Assert.Single(await db.CaseCoOwners.AsNoTracking().Where(x => x.CaseId == _submittedId).ToListAsync(TestContext.Current.CancellationToken));
        await events.DidNotReceive().Publish(Arg.Any<CaseCoOwnerAddedEvent>());
        // the refused row is not left behind for a later save to try again
        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State == EntityState.Added);

        // an insert that fails for any other reason is still an error
        rival.BeforeSave = async () => {
            await using var other = new CasesDbContext(_sqlServerOptions);
            await other.Cases.Where(c => c.Id == _draftId).ExecuteDeleteAsync();
        };
        await Assert.ThrowsAsync<DbUpdateException>(() => service.AddCoOwner(BackOfficeUser, _draftId, new ContactMeta { UserId = "co-1" }, ContactPermission.Reader));
    }

    [Fact]
    public async Task Add_rejects_the_owner_and_an_unknown_case() {
        await using var db = CreateInMemoryContext();
        await Seed(db);
        var events = Substitute.For<IPlatformEventService>();
        var service = CreateAdminService(db, events);

        await Assert.ThrowsAsync<BusinessException>(() => service.AddCoOwner(BackOfficeUser, _submittedId, new ContactMeta { UserId = Owner }, ContactPermission.Reader));
        Assert.False(await service.AddCoOwner(BackOfficeUser, Guid.NewGuid(), new ContactMeta { UserId = "co-1" }, ContactPermission.Reader));
        // a draft and a finished case take co-owners like any other case
        Assert.True(await service.AddCoOwner(BackOfficeUser, _draftId, new ContactMeta { UserId = "co-1" }, ContactPermission.Reader));
        Assert.True(await service.AddCoOwner(BackOfficeUser, _completedId, new ContactMeta { UserId = "co-1" }, ContactPermission.Reader));

        Assert.Empty(await db.CaseCoOwners.Where(x => x.CaseId == _submittedId).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Remove_deletes_the_co_owner_and_publishes_the_event() {
        await using var db = await CreateSqlServerContext();
        await Seed(db);
        db.CaseCoOwners.Add(CoOwner(_completedId, "co-1", ContactPermission.Contributor));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var events = Substitute.For<IPlatformEventService>();
        var service = CreateAdminService(db, events);

        Assert.False(await service.RemoveCoOwner(BackOfficeUser, _completedId, "someone-else"));
        Assert.True(await service.RemoveCoOwner(BackOfficeUser, _completedId, "co-1"));
        Assert.False(await service.RemoveCoOwner(BackOfficeUser, _completedId, "co-1"));

        Assert.False(await db.CaseCoOwners.AnyAsync(x => x.CaseId == _completedId, TestContext.Current.CancellationToken));
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => IsRemovedEvent(e, _completedId, "co-1")));
    }

    [Fact]
    public async Task New_cases_belong_to_the_customer_that_creates_them_whatever_the_request_carries() {
        await using var db = CreateInMemoryContext();
        await Seed(db);
        var service = new MyCaseService(
            db,
            Options.Create(new CasesOptions { ReferenceNumberEnabled = false }),
            Substitute.For<IPlatformEventService>(),
            Substitute.For<IMyCaseMessageService>(),
            Substitute.For<IJsonTranslationService>(),
            new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));

        var created = await service.CreateDraft(new UserActor { Id = Owner, Name = "Owner", Email = "owner@example.test" }, "T", null,
            new ContactMeta { UserId = Stranger, FirstName = "Olivia" }, [], null, null);

        // the request describes the owner, it does not choose who it is
        var @case = await db.Cases.AsNoTracking().SingleAsync(c => c.Id == created.Id, TestContext.Current.CancellationToken);
        Assert.Equal(Owner, @case.Owner.UserId);
        Assert.Equal("Olivia", @case.Owner.FirstName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Permissions_decide_what_each_participant_can_do(bool useSqlServer) {
        using var host = await CreateHost(useSqlServer);
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            await Seed(db);
            db.CaseCoOwners.AddRange(
                CoOwner(_submittedId, Reader, ContactPermission.Reader, tin: "111111111", reference: "REF-READER"),
                CoOwner(_submittedId, Contributor, ContactPermission.Contributor),
                CoOwner(_draftId, Reader, ContactPermission.Reader),
                CoOwner(_draftId, Contributor, ContactPermission.Contributor),
                CoOwner(_draftId, FullCoOwner, ContactPermission.Owner),
                CoOwner(_secondDraftId, Contributor, ContactPermission.Contributor));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using var client = host.GetTestClient();

        // a reader can look, and a successful read does not open the door to a write
        Assert.Equal(HttpStatusCode.OK, (await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_submittedId}?includeAttachmentData=false")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_submittedId}/timeline")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Post, $"/my/cases/{_submittedId}/comments", new { comment = "Hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Put, $"/my/cases/{_draftId}", new { data = new { name = "reader" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(client, Reader, _draftId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Post, $"/my/cases/{_draftId}/submit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Reader, HttpMethod.Delete, $"/my/cases/{_draftId}")).StatusCode);

        // the co-owners of a case are visible to its participants, without the tax number or the reference of each other
        var coOwnersResponse = await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_submittedId}/co-owners");
        Assert.Equal(HttpStatusCode.OK, coOwnersResponse.StatusCode);
        var coOwners = (await coOwnersResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("items");
        Assert.Equal(2, coOwners.GetArrayLength());
        var reader = Assert.Single(coOwners.EnumerateArray(), x => x.GetProperty("userId").GetString() == Reader);
        Assert.Equal("Reader", reader.GetProperty("permission").GetString());
        Assert.Equal(Reader, reader.GetProperty("firstName").GetString());
        Assert.False(reader.TryGetProperty("tin", out _));
        Assert.False(reader.TryGetProperty("reference", out _));
        Assert.False(reader.TryGetProperty("addedBy", out _));

        // the case details list the co-owners the same way, without the back-office fields
        var detailsResponse = await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_submittedId}?includeAttachmentData=false");
        var detailsCoOwners = (await detailsResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("coOwners");
        Assert.Equal(2, detailsCoOwners.GetArrayLength());
        var detailsReader = Assert.Single(detailsCoOwners.EnumerateArray(), x => x.GetProperty("userId").GetString() == Reader);
        Assert.Equal("Reader", detailsReader.GetProperty("permission").GetString());
        Assert.Equal(Reader, detailsReader.GetProperty("firstName").GetString());
        Assert.True(!detailsReader.TryGetProperty("tin", out var detailsTin) || detailsTin.ValueKind == JsonValueKind.Null);
        Assert.True(!detailsReader.TryGetProperty("reference", out var detailsReference) || detailsReference.ValueKind == JsonValueKind.Null);
        Assert.True(!detailsReader.TryGetProperty("addedBy", out var detailsAddedBy) || detailsAddedBy.ValueKind == JsonValueKind.Null);

        // a contributor can do everything except discard the case
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Contributor, HttpMethod.Post, $"/my/cases/{_submittedId}/comments", new { comment = "Hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Contributor, HttpMethod.Put, $"/my/cases/{_draftId}", new { data = new { name = "contributor" } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, Contributor, _draftId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Contributor, HttpMethod.Delete, $"/my/cases/{_draftId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Contributor, HttpMethod.Post, $"/my/cases/{_secondDraftId}/submit")).StatusCode);

        // what a customer writes or uploads is public and keeps the customer's own name, also for the other participants
        Assert.Equal(HttpStatusCode.OK, (await Upload(client, Contributor, _submittedId)).StatusCode);
        var timelineResponse = await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_submittedId}/timeline");
        Assert.Equal(HttpStatusCode.OK, timelineResponse.StatusCode);
        var timeline = await timelineResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var written = timeline.EnumerateArray().Where(x => !x.GetProperty("isCheckpoint").GetBoolean()).ToList();
        Assert.Equal(2, written.Count);
        Assert.All(written, entry => {
            Assert.Equal(Contributor, entry.GetProperty("createdBy").GetProperty("id").GetString());
            Assert.True(entry.GetProperty("comment").GetProperty("isCustomer").GetBoolean());
        });
        Assert.Single(written, entry => entry.GetProperty("comment").GetProperty("text").GetString() == "Hello");
        Assert.Single(written, entry => entry.GetProperty("comment").TryGetProperty("attachment", out var file) && file.ValueKind == JsonValueKind.Object);

        // the file a participant uploaded is listed for the others, without its content
        var attachmentsResponse = await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_draftId}/attachments");
        Assert.Equal(HttpStatusCode.OK, attachmentsResponse.StatusCode);
        var attachments = (await attachmentsResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("items");
        var uploaded = Assert.Single(attachments.EnumerateArray());
        Assert.True(!uploaded.TryGetProperty("data", out var uploadedData) || uploadedData.ValueKind == JsonValueKind.Null);

        // someone that takes no part in the case sees nothing of it
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, $"/my/cases/{_submittedId}?includeAttachmentData=false")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, $"/my/cases/{_draftId}/attachments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, $"/my/cases/{_submittedId}/co-owners")).StatusCode);
        // a case that does not exist answers the same, so the answer does not tell whether a case exists
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, $"/my/cases/{Guid.NewGuid()}?includeAttachmentData=false")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Put, $"/my/cases/{Guid.NewGuid()}", new { data = new { name = "stranger" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(client, Stranger, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, $"/my/cases/{Guid.NewGuid()}/download")).StatusCode);

        // the list holds the cases one owns and the ones one co-owns, at any permission (drafts are left out by default)
        // Checked on SQL Server only: the in-memory provider cannot run the rejection reason part of the list projection.
        if (useSqlServer) {
            Assert.Equal([_submittedId], await ListCases(client, Reader));
            Assert.Equal(new[] { _submittedId, _secondDraftId }.Order(), (await ListCases(client, Contributor)).Order());
            Assert.Equal(new[] { _submittedId, _secondDraftId, _completedId }.Order(), (await ListCases(client, Owner)).Order());
            Assert.Empty(await ListCases(client, Stranger));
        }

        // Draft deletion uses a transaction and ExecuteDelete, so exercise it with the relational provider.
        if (useSqlServer) {
            // A co-owner that was given the owner permission can discard the draft.
            Assert.Equal(HttpStatusCode.NoContent, (await Send(client, FullCoOwner, HttpMethod.Delete, $"/my/cases/{_draftId}")).StatusCode);
            using var scope = host.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            Assert.False(await db.Cases.AnyAsync(c => c.Id == _draftId, TestContext.Current.CancellationToken));
            Assert.False(await db.CaseCoOwners.AnyAsync(c => c.CaseId == _draftId, TestContext.Current.CancellationToken));

            // The access of the other participants is remembered for a few minutes, so their requests still reach the discarded case.
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Contributor, HttpMethod.Put, $"/my/cases/{_draftId}", new { data = new { name = "contributor" } })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload(client, Contributor, _draftId)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Send(client, Reader, HttpMethod.Get, $"/my/cases/{_draftId}/download")).StatusCode);
        }
    }

    [Fact]
    public async Task Back_office_delete_answers_differently_for_each_failure() {
        using var host = await CreateHost(useSqlServer: true);
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            await Seed(db);
        }
        using var client = host.GetTestClient();
        Task<HttpResponseMessage> Delete(string user, Guid caseId) => Send(client, user, HttpMethod.Delete, $"/manage/cases/{caseId}", role: BasicRoleNames.CasesAdministrator);

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(Owner, Guid.NewGuid())).StatusCode);
        // only the user that created the draft deletes it
        Assert.Equal(HttpStatusCode.Forbidden, (await Delete(Administrator, _draftId)).StatusCode);
        // a submitted case is refused the same way, also for the user that created it
        Assert.Equal(HttpStatusCode.Forbidden, (await Delete(Administrator, _submittedId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Delete(Owner, _submittedId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(Owner, _draftId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Delete(Owner, _draftId)).StatusCode);
    }

    [Fact]
    public async Task Back_office_changes_take_effect_on_the_next_request() {
        using var host = await CreateHost(useSqlServer: true);
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            await Seed(db);
        }
        // the events are published for real, so that their handlers remove what the owner handler cached
        var events = host.Services.GetRequiredService<RecordingEventService>();
        using var client = host.GetTestClient();
        var comments = $"/my/cases/{_submittedId}/comments";
        var details = $"/my/cases/{_submittedId}?includeAttachmentData=false";
        var manage = $"/manage/cases/{_submittedId}";

        // only an administrator manages co-owners and permissions. The permission travels next to the contact, not inside it.
        var coOwner = new { coOwner = new { userId = Stranger, firstName = "New", lastName = "Comer", tin = "222222222", reference = "REF-NEW" }, permission = "Contributor" };
        var asReader = new { userId = Stranger, permission = "Reader" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Manager, HttpMethod.Post, $"{manage}/co-owners", coOwner, BasicRoleNames.CasesManager)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Manager, HttpMethod.Put, $"{manage}/co-owners", asReader, BasicRoleNames.CasesManager)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Manager, HttpMethod.Delete, $"{manage}/co-owners/{Stranger}", role: BasicRoleNames.CasesManager)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Owner, HttpMethod.Post, $"{manage}/co-owners", coOwner)).StatusCode);

        // the owner has no permission to set: the owner can always do everything on the case
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Owner, HttpMethod.Post, comments, new { comment = "As owner" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, Owner, HttpMethod.Get, details)).StatusCode);

        // a user that was refused is let in right after being added
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, details)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Administrator, HttpMethod.Post, $"{manage}/co-owners", coOwner, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(client, Stranger, HttpMethod.Get, details)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Stranger, HttpMethod.Post, comments, new { comment = "As contributor" })).StatusCode);
        Assert.Single(events.Published, e => IsAddedEvent(e, _submittedId, Stranger, ContactPermission.Contributor));

        // the back-office sees the co-owners on the case, with their contact details and who added them
        var caseResponse = await Send(client, Administrator, HttpMethod.Get, manage, role: BasicRoleNames.CasesAdministrator);
        Assert.Equal(HttpStatusCode.OK, caseResponse.StatusCode);
        var @case = await caseResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var listed = Assert.Single(@case.GetProperty("coOwners").EnumerateArray());
        Assert.Equal(Stranger, listed.GetProperty("userId").GetString());
        Assert.Equal("222222222", listed.GetProperty("tin").GetString());
        Assert.Equal("REF-NEW", listed.GetProperty("reference").GetString());
        Assert.Equal("Contributor", listed.GetProperty("permission").GetString());
        Assert.Equal(Administrator, listed.GetProperty("addedBy").GetProperty("id").GetString());
        var listResponse = await Send(client, Administrator, HttpMethod.Get, $"{manage}/co-owners", role: BasicRoleNames.CasesAdministrator);
        Assert.Equal(1, (await listResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("count").GetInt32());

        // changing the permission of a co-owner is enforced at once too
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Administrator, HttpMethod.Put, $"{manage}/co-owners", asReader, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Post, comments, new { comment = "As reader" })).StatusCode);

        // requests that break the rules are refused
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Post, $"{manage}/co-owners", new { coOwner = new { userId = Owner } }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Post, $"{manage}/co-owners", new { coOwner = new { firstName = "No id" } }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Post, $"{manage}/co-owners", new { coOwner = new { userId = "someone-new" }, permission = 7 }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, Administrator, HttpMethod.Post, $"/manage/cases/{Guid.NewGuid()}/co-owners", coOwner, BasicRoleNames.CasesAdministrator)).StatusCode);
        // a user that already is a co-owner cannot be added again, and only a co-owner of the case can be updated
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Post, $"{manage}/co-owners", coOwner, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Put, $"{manage}/co-owners", new { userId = Stranger, permission = 7 }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, Administrator, HttpMethod.Put, $"{manage}/co-owners", new { permission = "Reader" }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, Administrator, HttpMethod.Put, $"{manage}/co-owners", new { userId = "someone-else", permission = "Reader" }, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, Administrator, HttpMethod.Put, $"/manage/cases/{Guid.NewGuid()}/co-owners", asReader, BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Single(events.Published, e => IsAddedEvent(e, _submittedId, Stranger, ContactPermission.Contributor));

        // a removed co-owner is refused on the very next request
        Assert.Equal(HttpStatusCode.NoContent, (await Send(client, Administrator, HttpMethod.Delete, $"{manage}/co-owners/{Stranger}", role: BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(client, Stranger, HttpMethod.Get, details)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, Administrator, HttpMethod.Delete, $"{manage}/co-owners/{Stranger}", role: BasicRoleNames.CasesAdministrator)).StatusCode);
        Assert.Single(events.Published, e => IsRemovedEvent(e, _submittedId, Stranger));
        Assert.Single(events.Published, e => IsPermissionChangedEvent(e, _submittedId, Stranger, ContactPermission.Reader));
    }

    public async ValueTask DisposeAsync() {
        if (_sqlServerOptions is not null) {
            await using var db = new CasesDbContext(_sqlServerOptions);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private bool IsPermissionChangedEvent(IPlatformEvent @event, Guid caseId, string userId, ContactPermission permission) =>
        @event is CaseCoOwnerPermissionChangedEvent changed &&
        changed.CaseId == caseId && changed.UserId == userId && changed.Permission == permission &&
        changed.ChangedBy.Id == Administrator && changed.ChangedBy.When is not null;

    private bool IsAddedEvent(IPlatformEvent @event, Guid caseId, string userId, ContactPermission permission) =>
        @event is CaseCoOwnerAddedEvent added &&
        added.CaseId == caseId && added.UserId == userId && added.Permission == permission &&
        added.AddedBy.Id == Administrator && added.AddedBy.When is not null;

    private bool IsRemovedEvent(IPlatformEvent @event, Guid caseId, string userId) =>
        @event is CaseCoOwnerRemovedEvent removed &&
        removed.CaseId == caseId && removed.UserId == userId &&
        removed.RemovedBy.Id == Administrator && removed.RemovedBy.When is not null;

    private CasesDbContext CreateInMemoryContext() =>
        new(new DbContextOptionsBuilder<CasesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    /// <summary>The back-office changes run as ExecuteUpdate and ExecuteDelete, which the in-memory provider does not support.</summary>
    private async Task<CasesDbContext> CreateSqlServerContext() {
        _sqlServerOptions = new DbContextOptionsBuilder<CasesDbContext>().UseSqlServer(SqlServerConnectionString(Guid.NewGuid().ToString())).Options;
        var db = new CasesDbContext(_sqlServerOptions);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return db;
    }

    private string SqlServerConnectionString(string database) =>
        $"Server=(localdb)\\MSSQLLocalDB;Database=Indice.Features.Cases.CoOwners_{database};Trusted_Connection=True;MultipleActiveResultSets=true";

    private AdminCaseService CreateAdminService(CasesDbContext db, IPlatformEventService events) => new(
        db,
        Options.Create(new CasesOptions()),
        Substitute.For<ICaseAuthorizationProvider>(),
        Substitute.For<IAdminCaseMessageService>(),
        events);

    private AuditMeta Audit(string id) => new() { Id = id, Name = id, Email = $"{id}@example.test", When = DateTimeOffset.UtcNow };

    private DbCaseCoOwner CoOwner(Guid caseId, string userId, ContactPermission permission, string? tin = null, string? reference = null) => new() {
        CaseId = caseId,
        UserId = userId,
        FirstName = userId,
        LastName = "Doe",
        Tin = tin,
        Reference = reference,
        Permission = permission,
        AddedBy = Audit(Administrator)
    };

    /// <summary>Two drafts, a submitted case and a completed one. All of them belong to the same owner, who also created them.</summary>
    private async Task Seed(CasesDbContext db) {
        var caseType = new DbCaseType { Id = Guid.NewGuid(), Code = "T", Title = "Test", DataSchema = JsonNode.Parse("{}")! };
        var open = new DbCheckpointType { Id = Guid.NewGuid(), CaseTypeId = caseType.Id, Code = "Open", Status = CaseStatus.InProgress };
        var completed = new DbCheckpointType { Id = Guid.NewGuid(), CaseTypeId = caseType.Id, Code = "Completed", Status = CaseStatus.Completed };
        db.CaseTypes.Add(caseType);
        db.CheckpointTypes.AddRange(open, completed);
        (Guid Id, bool Draft, DbCheckpointType CheckpointType)[] cases = [
            (_draftId, true, open),
            (_secondDraftId, true, open),
            (_submittedId, false, open),
            (_completedId, false, completed)
        ];
        var entities = cases.Select(x => new DbCase {
            Id = x.Id,
            CaseTypeId = caseType.Id,
            Channel = "web",
            Draft = x.Draft,
            CreatedBy = Audit(Owner),
            Owner = new ContactMeta { UserId = Owner, FirstName = "Olivia", LastName = "Owner", Tin = "999999999" }
        }).ToList();
        db.Cases.AddRange(entities);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // The case and its current checkpoint and data point at each other, so they are linked in a second step.
        foreach (var (entity, checkpointType) in entities.Zip(cases.Select(x => x.CheckpointType))) {
            var checkpoint = new DbCheckpoint { Id = Guid.NewGuid(), CaseId = entity.Id, CheckpointTypeId = checkpointType.Id, CreatedBy = Audit(Owner) };
            var data = new DbCaseData { Id = Guid.NewGuid(), CaseId = entity.Id, CreatedBy = Audit(Owner), Data = JsonNode.Parse("{}") };
            db.Checkpoints.Add(checkpoint);
            db.CaseData.Add(data);
            entity.CheckpointId = checkpoint.Id;
            entity.PublicCheckpointId = checkpoint.Id;
            entity.DataId = data.Id;
            entity.PublicDataId = data.Id;
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<IHost> CreateHost(bool useSqlServer) {
        var database = Guid.NewGuid().ToString();
        var connectionString = SqlServerConnectionString(database);
        if (useSqlServer) {
            _sqlServerOptions = new DbContextOptionsBuilder<CasesDbContext>().UseSqlServer(connectionString).Options;
        }
        return await new HostBuilder().ConfigureWebHost(builder => {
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
                services.AddLimitUpload();
                services.AddEndpointParameterFluentValidation();
                services.AddValidatorsFromAssemblyContaining<AddCoOwnerRequestValidators>();
                services.AddDbContext<CasesDbContext>(o => {
                    if (useSqlServer) {
                        o.UseSqlServer(connectionString);
                    } else {
                        o.UseInMemoryDatabase(database);
                    }
                });
                services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Bearer", _ => { });
                services.AddAuthorization();
                services.AddTransient<IAuthorizationHandler, CasesAccessOwnerHandler>();
                services.AddTransient<IAuthorizationHandler, CasesAccessRoleBasedHandler>();
                services.AddTransient<IAuthorizationHandler, CasesAccessMemberHandler>();
                services.AddSingleton<RecordingEventService>();
                services.AddSingleton<IPlatformEventService>(serviceProvider => serviceProvider.GetRequiredService<RecordingEventService>());
                services.AddCaseEventHandler<CaseCoOwnerAddedEvent, CasesAccessOwnerCacheInvalidationHandler>();
                services.AddCaseEventHandler<CaseCoOwnerRemovedEvent, CasesAccessOwnerCacheInvalidationHandler>();
                services.AddCaseEventHandler<CaseCoOwnerPermissionChangedEvent, CasesAccessOwnerCacheInvalidationHandler>();
                services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
                services.AddSingleton(Substitute.For<IAdminCaseMessageService>());
                services.AddSingleton(Substitute.For<IJsonTranslationService>());
                services.AddSingleton(Substitute.For<ICaseTemplateService>());
                services.AddSingleton(Substitute.For<ICasePdfService>());
                // the workflow gives the edit to the owner: a submitted case takes the files of the customer only then
                var workflowManager = Substitute.For<ICasesWorkflowManager>();
                workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions { EditBookmarks = [new AwaitEditBookmark { AllowOwner = true }] });
                services.AddSingleton(workflowManager);
                services.AddSingleton(Substitute.For<ICaseActionsService>());
                services.AddSingleton(Substitute.For<ICaseApprovalService>());
                services.AddSingleton(Substitute.For<ICaseDataInitializer>());
                services.AddSingleton(new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));
                services.AddTransient<ISchemaValidator, CasesJsonSchemaValidator>();
                services.AddTransient<IMyCaseService, MyCaseService>();
                services.AddSingleton(Substitute.For<ICaseAttachmentScanService>());
                services.AddTransient<IMyCaseMessageService, MyCaseMessageService>();
                services.AddTransient<IAdminCaseService, AdminCaseService>();
            });
            builder.Configure(app => {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => {
                    endpoints.MapMyCases();
                    endpoints.MapAdminCases();
                });
            });
        }).StartAsync(TestContext.Current.CancellationToken);
    }

    private async Task<HttpResponseMessage> Send(HttpClient client, string user, HttpMethod method, string url, object? body = null, string? role = null) {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Test-User", user);
        if (role is not null) {
            request.Headers.Add("X-Test-Role", role);
        }
        if (body is not null) {
            request.Content = body as HttpContent ?? JsonContent.Create(body, options: Json);
        }
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<HttpResponseMessage> Upload(HttpClient client, string user, Guid caseId) {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/my/cases/{caseId}/attachments");
        request.Headers.Add("X-Test-User", user);
        var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } }, "file", "note.png");
        request.Content = content;
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<Guid[]> ListCases(HttpClient client, string user) {
        var response = await Send(client, user, HttpMethod.Get, "/my/cases");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return [.. result.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())];
    }

    /// <summary>Publishes through the default event service, which runs the handlers before it returns, and keeps what was published.</summary>
    private sealed class RecordingEventService(IServiceProvider serviceProvider, ILogger<DefaultPlatformEventService> logger) : IPlatformEventService
    {
        private readonly DefaultPlatformEventService _inner = new(serviceProvider, logger);

        public List<IPlatformEvent> Published { get; } = [];

        public async Task Publish(IPlatformEvent @event) {
            Published.Add(@event);
            await _inner.Publish(@event);
        }
    }

    /// <summary>Runs <see cref="BeforeSave"/> once, right before the next save, the way a request that got there first would.</summary>
    private sealed class RivalSave : SaveChangesInterceptor
    {
        public Func<Task>? BeforeSave { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) {
            var beforeSave = BeforeSave;
            BeforeSave = null;
            if (beforeSave is not null) {
                await beforeSave();
            }
            return result;
        }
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
            var role = Request.Headers["X-Test-Role"].ToString();
            if (!string.IsNullOrEmpty(role)) {
                claims.Add(new(BasicClaimTypes.Role, role));
            }
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
