using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Authorization;
using Indice.Features.Cases.Server.Integration;
using Indice.Services;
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

public class MyCaseAttachmentDeletionTests : IAsyncDisposable
{
    private DbContextOptions<CasesDbContext>? _sqlServerOptions;

    [Fact]
    public async Task Delete_removes_a_customer_upload_that_the_published_data_do_not_use() {
        var connectionString = $"Server=(localdb)\\MSSQLLocalDB;Database=Indice.Features.Cases.AttachmentDeletion_{Guid.NewGuid()};Trusted_Connection=True;MultipleActiveResultSets=true";
        _sqlServerOptions = new DbContextOptionsBuilder<CasesDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        var draftId = Guid.NewGuid();
        var submittedId = Guid.NewGuid();
        var workflowManager = Substitute.For<ICasesWorkflowManager>();
        using var host = await new HostBuilder().ConfigureWebHost(builder => {
            builder.UseTestServer();
            builder.ConfigureServices(services => {
                services.AddRouting();
                services.Configure<CaseServerOptions>(_ => { });
                services.Configure<CasesOptions>(_ => { });
                services.AddLogging();
                services.AddHttpContextAccessor();
                services.AddDistributedMemoryCache();
                services.AddDbContext<CasesDbContext>(o => o.UseSqlServer(connectionString));
                services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Bearer", _ => { });
                services.AddAuthorization();
                services.AddTransient<IAuthorizationHandler, CasesAccessOwnerHandler>();
                services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
                services.AddSingleton(Substitute.For<IPlatformEventService>());
                services.AddSingleton(Substitute.For<IMyCaseMessageService>());
                services.AddSingleton(Substitute.For<IJsonTranslationService>());
                services.AddSingleton(Substitute.For<ICaseTemplateService>());
                services.AddSingleton(Substitute.For<ICasePdfService>());
                services.AddSingleton(workflowManager);
                services.AddSingleton(new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));
                services.AddTransient<IMyCaseService, MyCaseService>();
                services.AddFiles(builder => builder.AddFilesInMemory(CasesCoreConstants.FileServiceKey));
            });
            builder.Configure(app => {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapMyCases());
            });
        }).StartAsync();

        DbAttachment mine, staff, used, spare;
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            var fileService = scope.ServiceProvider.GetRequiredKeyedService<IFileService>(CasesCoreConstants.FileServiceKey);
            var caseType = new DbCaseType { Id = Guid.NewGuid(), Code = "T", Title = "Test", DataSchema = JsonNode.Parse("{}")! };
            AuditMeta CreatedBy(string id) => new() { Id = id, Name = id, Email = $"{id}@example.test", When = DateTimeOffset.UtcNow };
            var submitted = new DbCase { Id = submittedId, CaseTypeId = caseType.Id, Channel = "web", Draft = false, CreatedBy = CreatedBy("owner"), Owner = new ContactMeta { UserId = "owner" } };
            db.CaseTypes.Add(caseType);
            db.Cases.AddRange(
                new DbCase { Id = draftId, CaseTypeId = caseType.Id, Channel = "web", Draft = true, CreatedBy = CreatedBy("owner"), Owner = new ContactMeta { UserId = "owner" } },
                submitted);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            async Task<DbAttachment> Upload(Guid caseId, string fileName, bool isCustomer) {
                var attachment = new DbAttachment(caseId);
                using var stream = new MemoryStream([1, 2, 3, 4]);
                attachment.PopulateFrom(fileName, stream);
                await fileService.SaveAsync(attachment.GetPath(), stream, attachment.ContentType);
                db.Attachments.Add(attachment);
                db.Comments.Add(new DbComment { CaseId = caseId, AttachmentId = attachment.Id, IsCustomer = isCustomer, Private = !isCustomer, CreatedBy = CreatedBy(isCustomer ? "owner" : "staff"), Text = fileName });
                return attachment;
            }
            mine = await Upload(draftId, "mine.txt", isCustomer: true);
            staff = await Upload(draftId, "staff.txt", isCustomer: false);
            used = await Upload(submittedId, "used.txt", isCustomer: true);
            spare = await Upload(submittedId, "spare.txt", isCustomer: true);
            // The published data name the file in a field of the form. The casing of the id is the client's.
            var published = new DbCaseData { CaseId = submittedId, CreatedBy = CreatedBy("owner"), Data = JsonNode.Parse($"{{\"document\":\"{used.Id.ToString().ToUpperInvariant()}\"}}") };
            db.CaseData.Add(published);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            submitted.DataId = published.Id;
            submitted.PublicDataId = published.Id;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var client = host.GetTestClient();
        async Task<HttpStatusCode> Delete(string user, Guid caseId, Guid attachmentId) {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/my/cases/{caseId}/attachments/{attachmentId}");
            request.Headers.Add("X-Test-User", user);
            return (await client.SendAsync(request, TestContext.Current.CancellationToken)).StatusCode;
        }

        // A draft: only the case's own customer uploads are removed.
        Assert.Equal(HttpStatusCode.Forbidden, await Delete("other", draftId, mine.Id));
        Assert.Equal(HttpStatusCode.BadRequest, await Delete("owner", draftId, staff.Id));
        Assert.Equal(HttpStatusCode.NotFound, await Delete("owner", draftId, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, await Delete("owner", draftId, spare.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Delete("owner", draftId, mine.Id));
        Assert.Equal(HttpStatusCode.NotFound, await Delete("owner", draftId, mine.Id));

        // A submitted case: refused until the workflow gives the edit to the owner.
        workflowManager.GetActionsByCaseId(submittedId).Returns(new AvailableActions());
        Assert.Equal(HttpStatusCode.BadRequest, await Delete("owner", submittedId, spare.Id));
        workflowManager.GetActionsByCaseId(submittedId).Returns(new AvailableActions {
            EditBookmarks = [new AwaitEditBookmark { CaseId = submittedId.ToString(), AllowOwner = true }]
        });
        Assert.Equal(HttpStatusCode.BadRequest, await Delete("owner", submittedId, used.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Delete("owner", submittedId, spare.Id));

        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            var fileService = scope.ServiceProvider.GetRequiredKeyedService<IFileService>(CasesCoreConstants.FileServiceKey);
            foreach (var removed in new[] { mine, spare }) {
                Assert.False(await db.Attachments.AnyAsync(x => x.Id == removed.Id, TestContext.Current.CancellationToken));
                Assert.False(await db.Comments.AnyAsync(x => x.AttachmentId == removed.Id, TestContext.Current.CancellationToken));
                var missingFile = await Assert.ThrowsAsync<Exception>(() => fileService.GetAsync(removed.GetPath()));
                Assert.Contains("not found", missingFile.Message, StringComparison.OrdinalIgnoreCase);
            }
            foreach (var kept in new[] { staff, used }) {
                Assert.True(await db.Attachments.AnyAsync(x => x.Id == kept.Id, TestContext.Current.CancellationToken));
                Assert.True(await db.Comments.AnyAsync(x => x.AttachmentId == kept.Id, TestContext.Current.CancellationToken));
                Assert.NotNull(await fileService.GetAsync(kept.GetPath()));
            }
        }
    }

    public async ValueTask DisposeAsync() {
        if (_sqlServerOptions is not null) {
            await using var db = new CasesDbContext(_sqlServerOptions);
            await db.Database.EnsureDeletedAsync();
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
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
