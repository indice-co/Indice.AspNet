using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentValidation;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Core.Services.CaseMessageService;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Authorization;
using Indice.Features.Cases.Server.Endpoints.Validators;
using Indice.Features.Cases.Server.Integration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Indice.Features.Cases.Tests;

public class MyCaseCommentAttachmentTests
{
    [Fact]
    public async Task Comment_text_is_required_and_limited_by_the_configured_length() {
        var caseId = Guid.NewGuid();
        var events = Substitute.For<IPlatformEventService>();
        using var host = await CreateHost(Guid.NewGuid().ToString(), events, options => options.CustomerCommentMaxLength = 5);
        await SeedCase(host, caseId);

        using var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "owner");
        foreach (var comment in new[] { "", "   ", "123456" }) {
            var invalid = await client.PostAsJsonAsync($"/my/cases/{caseId}/comments", new { comment }, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
            Assert.True(problem.GetProperty("errors").TryGetProperty(nameof(CustomerCommentRequest.Comment), out _));
        }
        await events.DidNotReceive().Publish(Arg.Any<CaseMessageCreatedEvent>());

        // a comment is text only: it needs no file and creates no attachment
        var valid = await client.PostAsJsonAsync($"/my/cases/{caseId}/comments", new { comment = "12345" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            var comment = Assert.Single(await db.Comments.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal("12345", comment.Text);
            Assert.Null(comment.AttachmentId);
            Assert.Empty(await db.Attachments.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task What_a_customer_sends_is_public_and_what_the_back_office_sends_is_private_unless_it_says_otherwise() {
        var caseId = Guid.NewGuid();
        var events = Substitute.For<IPlatformEventService>();
        using var host = await CreateHost(Guid.NewGuid().ToString(), events, _ => { });
        await SeedCase(host, caseId);
        var staff = new UserActor { Id = "staff", Name = "Staff" };

        using var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "owner");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/my/cases/{caseId}/comments", new { comment = "customer comment" }, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/my/cases/{caseId}/attachments", FileForm("customer.png"), TestContext.Current.CancellationToken)).StatusCode);

        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            var backOffice = new AdminCaseMessageService(db, events, Substitute.For<ISchemaValidator>(), Options.Create(new CasesOptions()), Substitute.For<ICaseAttachmentScanService>());
            await backOffice.Send(caseId, staff, new Message { Comment = "private by default" }, AuditMeta.Create(staff));
            await backOffice.Send(caseId, staff, new Message { Comment = "public on request", PrivateComment = false }, AuditMeta.Create(staff));
            await backOffice.Send(caseId, staff, new Message { FileName = "staff.png", FileStreamAccessor = () => new MemoryStream([1, 2, 3]) }, AuditMeta.Create(staff));
        }

        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            var comments = await db.Comments.AsNoTracking().Include(x => x.Attachment).ToListAsync(TestContext.Current.CancellationToken);
            Assert.Equal(5, comments.Count);

            var customerComment = Assert.Single(comments, x => x.Text == "customer comment");
            Assert.True(customerComment.IsCustomer);
            Assert.False(customerComment.Private);
            var customerUpload = Assert.Single(comments, x => x.Attachment?.Name == "customer.png");
            Assert.True(customerUpload.IsCustomer);
            Assert.False(customerUpload.Private);

            var staffComment = Assert.Single(comments, x => x.Text == "private by default");
            Assert.False(staffComment.IsCustomer);
            Assert.True(staffComment.Private);
            var staffPublicComment = Assert.Single(comments, x => x.Text == "public on request");
            Assert.False(staffPublicComment.IsCustomer);
            Assert.False(staffPublicComment.Private);
            var staffUpload = Assert.Single(comments, x => x.Attachment?.Name == "staff.png");
            Assert.False(staffUpload.IsCustomer);
            Assert.True(staffUpload.Private);
        }
    }

    private static MultipartFormDataContent FileForm(string fileName) => new() {
        { new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } }, "file", fileName }
    };

    private static async Task SeedCase(IHost host, Guid caseId) {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
        var type = new DbCaseType { Id = Guid.NewGuid(), Code = "T", Title = "Test", DataSchema = "{}" };
        var checkpointType = new DbCheckpointType { Id = Guid.NewGuid(), CaseTypeId = type.Id, Code = "OPEN" };
        var audit = new AuditMeta { Id = "owner", Name = "Owner", Email = "owner@example.test", When = DateTimeOffset.UtcNow };
        var checkpoint = new DbCheckpoint { Id = Guid.NewGuid(), CaseId = caseId, CheckpointTypeId = checkpointType.Id, CreatedBy = audit.Clone() };
        db.CaseTypes.Add(type);
        db.CheckpointTypes.Add(checkpointType);
        db.Cases.Add(new DbCase { Id = caseId, CaseTypeId = type.Id, Channel = "External", Draft = false, CreatedBy = audit, Owner = new ContactMeta { UserId = "owner" }, CheckpointId = checkpoint.Id });
        db.Checkpoints.Add(checkpoint);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static Task<IHost> CreateHost(string database, IPlatformEventService events, Action<CasesOptions> configure) =>
        new HostBuilder().ConfigureWebHost(builder => {
            builder.UseTestServer();
            builder.ConfigureServices(services => {
                services.AddRouting();
                services.Configure(configure);
                services.AddLogging();
                services.AddHttpContextAccessor();
                services.AddDistributedMemoryCache();
                services.AddEndpointParameterFluentValidation();
                services.AddValidatorsFromAssemblyContaining<CustomerCommentRequestValidator>();
                services.AddDbContext<CasesDbContext>(options => options.UseInMemoryDatabase(database));
                services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Bearer", _ => { });
                services.AddAuthorization();
                services.AddTransient<IAuthorizationHandler, CasesAccessOwnerHandler>();
                services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
                services.AddSingleton(events);
                services.AddSingleton(Substitute.For<ISchemaValidator>());
                services.AddSingleton(Substitute.For<IMyCaseService>());
                services.AddSingleton(Substitute.For<ICaseTemplateService>());
                services.AddSingleton(Substitute.For<ICasePdfService>());
                // the workflow gives the edit to the owner: a submitted case takes the files of the customer only then
                var workflowManager = Substitute.For<ICasesWorkflowManager>();
                workflowManager.GetActionsByCaseId(Arg.Any<Guid>()).Returns(new AvailableActions { EditBookmarks = [new AwaitEditBookmark { AllowOwner = true }] });
                services.AddSingleton(workflowManager);
                services.AddSingleton(Substitute.For<ICaseAttachmentScanService>());
                services.AddTransient<IMyCaseMessageService, MyCaseMessageService>();
            });
            builder.Configure(app => {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapMyCases());
            });
        }).StartAsync();

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
            var user = Request.Headers["X-Test-User"].ToString();
            if (string.IsNullOrEmpty(user)) {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user), new Claim("email", $"{user}@example.test"), new Claim("name", user)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
