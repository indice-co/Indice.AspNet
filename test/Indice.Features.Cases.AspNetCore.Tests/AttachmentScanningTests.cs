using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using FluentValidation;
using Indice.Events;
using Indice.Features.Cases.Core;
using Indice.Features.Cases.Core.Data;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Events;
using Indice.Features.Cases.Core.Exceptions;
using Indice.Features.Cases.Core.Localization;
using Indice.Features.Cases.Core.Models;
using Indice.Features.Cases.Core.Services;
using Indice.Features.Cases.Core.Services.Abstractions;
using Indice.Features.Cases.Core.Services.CaseMessageService;
using Indice.Features.Cases.Server;
using Indice.Features.Cases.Server.Endpoints;
using Indice.Features.Cases.Server.Endpoints.Validators;
using Indice.Security;
using Microsoft.AspNetCore.Authentication;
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

public class AttachmentScanningTests
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("case document");
    private static readonly UserActor Owner = new() { Id = "owner", Name = "Owner", Email = "owner@example.test" };

    private static ServiceProvider BuildServices(Action<AttachmentScanningOptions> configure, ICaseAttachmentScanner? scanner = null) {
        var database = Guid.NewGuid().ToString();
        var services = new ServiceCollection()
            .AddDbContext<CasesDbContext>(builder => builder.UseInMemoryDatabase(database))
            .Configure<CasesOptions>(options => configure(options.AttachmentScanning));
        services.AddLogging();
        services.AddSingleton(Substitute.For<IPlatformEventService>());
        services.AddSingleton(Substitute.For<ISchemaValidator>());
        services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
        services.AddSingleton(Substitute.For<IJsonTranslationService>());
        services.AddSingleton(new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));
        // The in-process scanner is optional: a host that has none registers nothing.
        if (scanner is not null) {
            services.AddSingleton(scanner);
        }
        services.AddTransient<ICaseAttachmentScanService, CaseAttachmentScanService>();
        services.AddTransient<IAdminCaseMessageService, AdminCaseMessageService>();
        services.AddTransient<IMyCaseMessageService, MyCaseMessageService>();
        services.AddTransient<IAdminCaseService, AdminCaseService>();
        services.AddTransient<IMyCaseService, MyCaseService>();
        return services.BuildServiceProvider();
    }

    /// <summary>Adds a case with one attachment of the given status. The data of the case point to the attachment when <paramref name="referenced"/> is set.</summary>
    private static async Task<(Guid CaseId, Guid AttachmentId)> SeedCase(CasesDbContext db, bool draft, AttachmentScanStatus? status = null, bool referenced = true) {
        var caseId = Guid.NewGuid();
        var audit = new AuditMeta { Id = Owner.Id, Name = Owner.Name, Email = Owner.Email, When = DateTimeOffset.UtcNow };
        var type = new DbCaseType { Id = Guid.NewGuid(), Code = $"T{Guid.NewGuid():N}", Title = "Type", DataSchema = "{}" };
        var attachment = new DbAttachment(caseId) { Name = "document.txt", FileExtension = ".txt", ContentType = "text/plain", Data = Content, ScanStatus = status ?? AttachmentScanStatus.Safe };
        var data = new DbCaseData {
            CaseId = caseId,
            CreatedBy = audit.Clone(),
            Data = JsonNode.Parse(referenced ? $"{{\"document\":\"{attachment.Id}\"}}" : "{}")
        };
        db.CaseTypes.Add(type);
        db.Cases.Add(new DbCase {
            Id = caseId, CaseTypeId = type.Id, Channel = "External", Draft = draft, CreatedBy = audit,
            Owner = new ContactMeta { UserId = Owner.Id }, DataId = data.Id
        });
        db.CaseData.Add(data);
        if (status is not null) {
            db.Attachments.Add(attachment);
            db.Comments.Add(new DbComment { CaseId = caseId, Text = "See the attached", AttachmentId = attachment.Id, Private = false, CreatedBy = audit.Clone() });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (caseId, attachment.Id);
    }

    private static async Task<DbAttachment> Upload(IServiceProvider services, Guid caseId) {
        var attachmentId = await services.GetRequiredService<IAdminCaseMessageService>().Send(caseId, Owner, new Message {
            FileName = "document.txt",
            FileStreamAccessor = () => new MemoryStream(Content)
        });
        return await services.GetRequiredService<CasesDbContext>().Attachments.AsNoTracking().SingleAsync(x => x.Id == attachmentId, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Upload_is_pending_and_not_scanned_when_scanning_is_disabled() {
        var scanner = Substitute.For<ICaseAttachmentScanner>();
        await using var services = BuildServices(options => options.Enabled = false, scanner);
        var (caseId, _) = await SeedCase(services.GetRequiredService<CasesDbContext>(), draft: true);

        var attachment = await Upload(services, caseId);

        Assert.Equal(AttachmentScanStatus.Pending, attachment.ScanStatus);
        Assert.Null(attachment.ScannedAt);
        await scanner.DidNotReceive().Scan(Arg.Any<CaseAttachmentScanRequest>());
        var events = services.GetRequiredService<IPlatformEventService>();
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentAddedEvent &&
            ((CaseAttachmentAddedEvent)e).CaseId == caseId &&
            ((CaseAttachmentAddedEvent)e).AttachmentId == attachment.Id &&
            ((CaseAttachmentAddedEvent)e).FileName == "document.txt" &&
            ((CaseAttachmentAddedEvent)e).ContentType == "text/plain" &&
            ((CaseAttachmentAddedEvent)e).ContentLength == Content.Length &&
            ((CaseAttachmentAddedEvent)e).ScanStatus == AttachmentScanStatus.Pending));
        await events.DidNotReceive().Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentScannedEvent));
        // Nothing is gated while scanning is disabled: the pending attachment is served.
        var download = await services.GetRequiredService<IAdminCaseService>().GetAttachment(caseId, attachment.Id);
        Assert.Equal(Content, download!.Data);
    }

    [Fact]
    public async Task Upload_stays_pending_when_no_scanner_is_registered() {
        await using var services = BuildServices(options => options.Enabled = true);
        var (caseId, _) = await SeedCase(services.GetRequiredService<CasesDbContext>(), draft: true);

        var attachment = await Upload(services, caseId);

        Assert.Equal(AttachmentScanStatus.Pending, attachment.ScanStatus);
        Assert.Null(attachment.ScannedAt);
        var events = services.GetRequiredService<IPlatformEventService>();
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentAddedEvent &&
            ((CaseAttachmentAddedEvent)e).AttachmentId == attachment.Id &&
            ((CaseAttachmentAddedEvent)e).ScanStatus == AttachmentScanStatus.Pending));
        await events.DidNotReceive().Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentScannedEvent));
    }

    [Fact]
    public async Task Upload_takes_the_result_of_the_scanner() {
        var scanner = Substitute.For<ICaseAttachmentScanner>();
        CaseAttachmentScanRequest? request = null;
        scanner.Scan(Arg.Do<CaseAttachmentScanRequest>(x => request = x))
            .Returns(new CaseAttachmentScanResult { Status = AttachmentScanStatus.Unsafe, Description = "Eicar-Test-Signature" });
        await using var services = BuildServices(options => options.Enabled = true, scanner);
        var (caseId, _) = await SeedCase(services.GetRequiredService<CasesDbContext>(), draft: true);

        var attachment = await Upload(services, caseId);

        Assert.Equal(AttachmentScanStatus.Unsafe, attachment.ScanStatus);
        Assert.Equal("Eicar-Test-Signature", attachment.ScanDescription);
        Assert.NotNull(attachment.ScannedAt);
        Assert.NotNull(request);
        Assert.Equal(caseId, request.CaseId);
        Assert.Equal(attachment.Id, request.AttachmentId);
        Assert.Equal("document.txt", request.FileName);
        Assert.Equal("text/plain", request.ContentType);
        Assert.Equal(Content.Length, request.ContentLength);
        Assert.Null(request.Path);
        using var content = new MemoryStream();
        await request.Content().CopyToAsync(content, TestContext.Current.CancellationToken);
        Assert.Equal(Content, content.ToArray());
        var scannerId = scanner.GetType().Name;
        await services.GetRequiredService<IPlatformEventService>().Received(1).Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentScannedEvent &&
            ((CaseAttachmentScannedEvent)e).CaseId == caseId &&
            ((CaseAttachmentScannedEvent)e).AttachmentId == attachment.Id &&
            ((CaseAttachmentScannedEvent)e).PreviousStatus == AttachmentScanStatus.Pending &&
            ((CaseAttachmentScannedEvent)e).Status == AttachmentScanStatus.Unsafe &&
            ((CaseAttachmentScannedEvent)e).Description == "Eicar-Test-Signature" &&
            ((CaseAttachmentScannedEvent)e).ScannerId == scannerId));
    }

    [Fact]
    public async Task Upload_succeeds_and_is_marked_failed_when_the_scanner_throws() {
        var scanner = Substitute.For<ICaseAttachmentScanner>();
        scanner.Scan(Arg.Any<CaseAttachmentScanRequest>()).Returns<Task<CaseAttachmentScanResult>>(_ => throw new TimeoutException("The scanner did not answer."));
        await using var services = BuildServices(options => options.Enabled = true, scanner);
        var (caseId, _) = await SeedCase(services.GetRequiredService<CasesDbContext>(), draft: true);

        var attachment = await Upload(services, caseId);

        Assert.Equal(AttachmentScanStatus.ScanFailed, attachment.ScanStatus);
        Assert.Equal("The scanner did not answer.", attachment.ScanDescription);
        Assert.NotNull(attachment.ScannedAt);
        await services.GetRequiredService<IPlatformEventService>().Received(1).Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentScannedEvent &&
            ((CaseAttachmentScannedEvent)e).AttachmentId == attachment.Id &&
            ((CaseAttachmentScannedEvent)e).PreviousStatus == AttachmentScanStatus.Pending &&
            ((CaseAttachmentScannedEvent)e).Status == AttachmentScanStatus.ScanFailed &&
            ((CaseAttachmentScannedEvent)e).Description == "The scanner did not answer."));
    }

    [Theory]
    [InlineData(true, true, AttachmentScanStatus.Pending, true, true)]
    [InlineData(true, true, AttachmentScanStatus.Unsafe, true, true)]
    [InlineData(true, true, AttachmentScanStatus.ScanFailed, true, true)]
    [InlineData(true, true, AttachmentScanStatus.Safe, true, false)]
    // A file that was replaced on the form is still an attachment of the case, but the data no longer point to it.
    [InlineData(true, true, AttachmentScanStatus.Unsafe, false, false)]
    [InlineData(true, false, AttachmentScanStatus.Pending, true, false)]
    [InlineData(false, true, AttachmentScanStatus.Pending, true, false)]
    public async Task Submission_and_actions_are_blocked_by_the_attachments_the_data_reference(bool scanningEnabled, bool block, AttachmentScanStatus status, bool referenced, bool blocked) {
        await using var services = BuildServices(options => {
            options.Enabled = scanningEnabled;
            options.BlockSubmission = block;
            options.BlockActions = block;
        });
        var db = services.GetRequiredService<CasesDbContext>();
        var (myCaseId, _) = await SeedCase(db, draft: true, status, referenced);
        var (adminCaseId, _) = await SeedCase(db, draft: true, status, referenced);
        var (submittedCaseId, _) = await SeedCase(db, draft: false, status, referenced);
        var my = services.GetRequiredService<IMyCaseService>();
        var admin = services.GetRequiredService<IAdminCaseService>();

        if (blocked) {
            await Assert.ThrowsAsync<AttachmentNotSafeException>(() => my.Submit(Owner, myCaseId));
            await Assert.ThrowsAsync<AttachmentNotSafeException>(() => admin.Submit(Owner, adminCaseId));
            await Assert.ThrowsAsync<AttachmentNotSafeException>(() => admin.EnsureAttachmentsSafeForActions(submittedCaseId));
        } else {
            await my.Submit(Owner, myCaseId);
            await admin.Submit(Owner, adminCaseId);
            await admin.EnsureAttachmentsSafeForActions(submittedCaseId);
        }
        var drafts = await db.Cases.AsNoTracking().Where(x => x.Id == myCaseId || x.Id == adminCaseId).Select(x => x.Draft).ToListAsync(TestContext.Current.CancellationToken);
        Assert.All(drafts, draft => Assert.Equal(blocked, draft));
    }

    [Fact]
    public async Task Blocking_submission_does_not_block_actions_and_the_other_way_around() {
        await using var submissionOnly = BuildServices(options => { options.Enabled = true; options.BlockSubmission = true; });
        var (caseId, _) = await SeedCase(submissionOnly.GetRequiredService<CasesDbContext>(), draft: false, AttachmentScanStatus.Pending);
        await submissionOnly.GetRequiredService<IAdminCaseService>().EnsureAttachmentsSafeForActions(caseId);

        await using var actionsOnly = BuildServices(options => { options.Enabled = true; options.BlockActions = true; });
        (caseId, _) = await SeedCase(actionsOnly.GetRequiredService<CasesDbContext>(), draft: true, AttachmentScanStatus.Pending);
        await actionsOnly.GetRequiredService<IAdminCaseService>().Submit(Owner, caseId);
    }

    [Fact]
    public async Task Timelines_return_the_scan_status_of_the_attachments() {
        await using var services = BuildServices(options => options.Enabled = true);
        var (caseId, attachmentId) = await SeedCase(services.GetRequiredService<CasesDbContext>(), draft: false, AttachmentScanStatus.Pending);

        var adminTimeline = await services.GetRequiredService<IAdminCaseService>().GetTimeline(caseId);
        var myTimeline = await services.GetRequiredService<IMyCaseService>().GetTimeline(caseId, Owner);

        var adminLink = Assert.Single(adminTimeline, x => x.Comment?.Attachment is not null).Comment!.Attachment!;
        Assert.Equal(attachmentId, adminLink.Id);
        Assert.Equal(AttachmentScanStatus.Pending, adminLink.ScanStatus);
        var myLink = Assert.Single(myTimeline!, x => x.Comment?.Attachment is not null).Comment!.Attachment!;
        Assert.Equal(attachmentId, myLink.Id);
        Assert.Equal(AttachmentScanStatus.Pending, myLink.ScanStatus);
    }

    [Fact]
    public async Task Scan_status_endpoint_is_for_system_clients_with_the_scan_scope() {
        var events = Substitute.For<IPlatformEventService>();
        using var host = await CreateHost(events);
        Guid caseId, attachmentId;
        using (var scope = host.Services.CreateScope()) {
            (caseId, attachmentId) = await SeedCase(scope.ServiceProvider.GetRequiredService<CasesDbContext>(), draft: false, AttachmentScanStatus.Pending);
        }
        using var client = host.GetTestClient();
        var url = $"/manage/attachments/{attachmentId}/scan-status";
        var unsafeResult = new { status = "Unsafe", description = "Eicar-Test-Signature" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(client, url, unsafeResult, clientId: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, url, unsafeResult, scope: CasesCoreConstants.DefaultScopeName)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, url, unsafeResult, system: false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, url, new { status = 999 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, $"/manage/attachments/{Guid.NewGuid()}/scan-status", unsafeResult)).StatusCode);
        using (var scope = host.Services.CreateScope()) {
            var untouched = await scope.ServiceProvider.GetRequiredService<CasesDbContext>().Attachments.AsNoTracking().SingleAsync(x => x.Id == attachmentId, TestContext.Current.CancellationToken);
            Assert.Equal(AttachmentScanStatus.Pending, untouched.ScanStatus);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Put(client, url, unsafeResult)).StatusCode);

        using (var scope = host.Services.CreateScope()) {
            var scanned = await scope.ServiceProvider.GetRequiredService<CasesDbContext>().Attachments.AsNoTracking().SingleAsync(x => x.Id == attachmentId, TestContext.Current.CancellationToken);
            Assert.Equal(AttachmentScanStatus.Unsafe, scanned.ScanStatus);
            Assert.Equal("Eicar-Test-Signature", scanned.ScanDescription);
            Assert.NotNull(scanned.ScannedAt);
        }
        await events.Received(1).Publish(Arg.Is<IPlatformEvent>(e => e is CaseAttachmentScannedEvent &&
            ((CaseAttachmentScannedEvent)e).CaseId == caseId &&
            ((CaseAttachmentScannedEvent)e).AttachmentId == attachmentId &&
            ((CaseAttachmentScannedEvent)e).Status == AttachmentScanStatus.Unsafe &&
            ((CaseAttachmentScannedEvent)e).ScannerId == "scanner"));

        // The workflow integration answers every other exception with 400. An attachment that is not safe is a 409 there too.
        using var download = new HttpRequestMessage(HttpMethod.Get, $"/manage/workflow-integration/{caseId}/attachments/{attachmentId}");
        download.Headers.Add("X-Test-Client", "workflow");
        download.Headers.Add("X-Test-System", "true");
        var conflict = await client.SendAsync(download, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("application/problem+json", conflict.Content.Headers.ContentType!.MediaType);
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client, string url, object body, string? clientId = "scanner", string scope = CasesCoreConstants.DefaultScanScopeName, bool system = true) {
        using var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        if (clientId is not null) {
            request.Headers.Add("X-Test-Client", clientId);
            request.Headers.Add("X-Test-Scope", scope);
            request.Headers.Add("X-Test-System", system ? "true" : "false");
        }
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<IHost> CreateHost(IPlatformEventService events) {
        var database = Guid.NewGuid().ToString();
        return await new HostBuilder().ConfigureWebHost(builder => {
            builder.UseTestServer();
            builder.ConfigureServices(services => {
                services.AddRouting();
                services.Configure<CaseServerOptions>(_ => { });
                services.Configure<CasesOptions>(options => options.AttachmentScanning.Enabled = true);
                services.AddLogging();
                services.AddLimitUpload();
                services.AddEndpointParameterFluentValidation();
                services.AddValidatorsFromAssemblyContaining<CaseAttachmentScanResultValidator>();
                services.AddDbContext<CasesDbContext>(options => options.UseInMemoryDatabase(database));
                services.AddAuthentication("Bearer").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Bearer", _ => { });
                services.AddAuthorization();
                services.AddSingleton(events);
                services.AddSingleton(Substitute.For<ICaseAuthorizationProvider>());
                services.AddSingleton(Substitute.For<IAdminCaseMessageService>());
                // What the other workflow integration endpoints inject, so the group can be mapped.
                services.AddSingleton(Substitute.For<ICaseApprovalService>());
                services.AddSingleton(Substitute.For<ICaseTypeService>());
                services.AddSingleton(Substitute.For<INotificationSubscriptionService>());
                services.AddSingleton(new CaseSharedResourceService(Substitute.For<IStringLocalizerFactory>()));
                services.AddTransient<CasesMessageDescriber>();
                services.AddTransient<IAdminCaseService, AdminCaseService>();
                services.AddTransient<ICaseAttachmentScanService, CaseAttachmentScanService>();
            });
            builder.Configure(app => {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => {
                    endpoints.MapAdminAttachments();
                    endpoints.MapIntegration();
                });
            });
        }).StartAsync(TestContext.Current.CancellationToken);
    }

    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
            var clientId = Request.Headers["X-Test-Client"].ToString();
            if (string.IsNullOrEmpty(clientId)) {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var claims = new List<Claim> {
                new(BasicClaimTypes.ClientId, clientId),
                new(BasicClaimTypes.Scope, Request.Headers["X-Test-Scope"].ToString()),
                new($"client_{BasicClaimTypes.System}", Request.Headers["X-Test-System"].ToString())
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
