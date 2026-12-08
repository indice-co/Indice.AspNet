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

        using (var scope = host.Services.CreateScope()) {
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

        using var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "owner");
        foreach (var comment in new[] { "", "   ", "123456" }) {
            var invalid = await client.PostAsync($"/my/cases/{caseId}/comments", CommentForm(comment), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
            Assert.True(problem.GetProperty("errors").TryGetProperty(nameof(CustomerCommentRequest.Comment), out _));
        }
        await events.DidNotReceive().Publish(Arg.Any<CaseMessageCreatedEvent>());

        var valid = await client.PostAsync($"/my/cases/{caseId}/comments", CommentForm("12345"), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
        using (var scope = host.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<CasesDbContext>();
            var comment = Assert.Single(await db.Comments.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal("12345", comment.Text);
            Assert.False(comment.Private);
            var attachment = Assert.Single(await db.Attachments.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(attachment.Id, comment.AttachmentId);
            Assert.Equal("note.png", attachment.Name);
        }
    }

    private static MultipartFormDataContent CommentForm(string comment) => new() {
        { new StringContent(comment), "comment" },
        { new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } }, "file", "note.png" }
    };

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
