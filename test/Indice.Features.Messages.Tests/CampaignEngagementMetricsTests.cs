using System.Text.Json;
using HandlebarsDotNet;
using Indice.Features.Messages.Core;
using Indice.Features.Messages.Core.Data;
using Indice.Features.Messages.Core.Data.Models;
using Indice.Features.Messages.Core.Events;
using Indice.Features.Messages.Core.Handlers;
using Indice.Features.Messages.Core.Models;
using Indice.Features.Messages.Core.Models.Requests;
using Indice.Features.Messages.Core.Rendering;
using Indice.Features.Messages.Core.Services;
using Indice.Features.Messages.Core.Services.Abstractions;
using Indice.Serialization;
using Indice.Services;
using Indice.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Indice.Features.Messages.Tests;

public sealed class CampaignEngagementMetricsTests : IAsyncLifetime
{
    private readonly ServiceProvider _serviceProvider;

    public CampaignEngagementMetricsTests() {
        var connectionString = $"Server=(localdb)\\MSSQLLocalDB;Database=MessagesDb.CampaignEngagementTest_{Environment.Version.Major}_{Guid.NewGuid():N};Trusted_Connection=True;MultipleActiveResultSets=true";
        _serviceProvider = new ServiceCollection()
            .AddLogging()
            .AddDbContext<CampaignsDbContext>(builder => builder.UseSqlServer(connectionString))
            .AddTransient(_ => new DatabaseSchemaNameResolver("cmp"))
            .AddTransient<IUserNameAccessor, UserNameAccessorNoOp>()
            .AddTransient<UserNameAccessorAggregate>()
            .BuildServiceProvider();
    }

    public async ValueTask InitializeAsync() => await _serviceProvider.GetRequiredService<CampaignsDbContext>().Database.EnsureCreatedAsync();

    public async ValueTask DisposeAsync() {
        await _serviceProvider.GetRequiredService<CampaignsDbContext>().Database.EnsureDeletedAsync();
        await _serviceProvider.DisposeAsync();
    }

    [Fact]
    public void NewMessageEvents_DefaultToUnknown() {
        Assert.Equal(WebhookEventKind.Unknown, new DbMessageEvent().Category);
        Assert.Equal(WebhookEventKind.Unknown, new MessageEvent().Category);
    }

    [Fact]
    public async Task GetRecipientMetrics_UsesProviderCategories_DeduplicatesContacts_AndExcludesOrphans() {
        var campaignA = Guid.NewGuid();
        var campaignB = Guid.NewGuid();
        var contactA = Guid.NewGuid();
        var contactB = Guid.NewGuid();
        var orphanContact = Guid.NewGuid();
        var emailA = Guid.NewGuid();
        var smsB = Guid.NewGuid();
        var inboxA = Guid.NewGuid();
        var providerOnly = Guid.NewGuid();
        var emailB = Guid.NewGuid();

        var events = new List<DbMessageEvent> {
            // Internal dispatch attempts: retry attempts count in TotalMessages but collapse by MessageId in Reach.
            Event(campaignA, emailA, contactA, "Sent", "Email", success: false, receiptId: "email-a-failed"),
            Event(campaignA, emailA, contactA, "Sent", "Email", success: true, receiptId: "email-a"),
            Event(campaignA, smsB, contactB, "Sent", "SMS", success: true, receiptId: "sms-b"),
            Event(campaignA, inboxA, contactA, "Created", "Inbox", success: true),

            // Provider Sent is not an internal dispatch attempt and must not affect TotalMessages or Reached.
            Event(campaignA, providerOnly, orphanContact, "SendGrid.processed", "Email", success: true, category: WebhookEventKind.Sent),

            // Repeated provider callbacks are retained but distinct messages/contacts are counted once where specified.
            Event(campaignA, emailA, contactA, "SendGrid.delivered", "Email", success: true, category: WebhookEventKind.Delivered),
            Event(campaignA, emailA, contactA, "SendGrid.delivered", "Email", success: true, category: WebhookEventKind.Delivered),
            Event(campaignA, smsB, contactB, "Twilio.delivered", "SMS", success: true, category: WebhookEventKind.Delivered),
            Event(campaignA, emailA, contactA, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened),
            Event(campaignA, emailA, contactA, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened),
            Event(campaignA, emailA, contactA, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened),
            Event(campaignA, emailA, contactA, "SendGrid.click", "Email", success: true, category: WebhookEventKind.Clicked),
            Event(campaignA, emailA, contactA, "SendGrid.click", "Email", success: true, category: WebhookEventKind.Clicked),
            Event(campaignA, smsB, contactB, "Twilio.click", "SMS", success: true, category: WebhookEventKind.Clicked),

            // Inbox engagement for the same contact as the email events must not double-count that contact.
            Event(campaignA, inboxA, contactA, "Read", "Inbox", success: true),

            // Unknown provider events and orphan events do not contribute to analytics.
            Event(campaignA, smsB, contactB, "SendGrid.bounce", "SMS", success: false),
            Event(campaignA, Guid.NewGuid(), orphanContact, "SendGrid.click", "Email", success: true, category: WebhookEventKind.Clicked, orphan: true),

            // The dashboard sums per-campaign distinct contacts: the same contact in another campaign counts again.
            Event(campaignB, emailB, contactA, "Sent", "Email", success: true, receiptId: "email-b"),
            Event(campaignB, emailB, contactA, "SendGrid.delivered", "Email", success: true, category: WebhookEventKind.Delivered),
            Event(campaignB, emailB, contactA, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened)
        };

        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        db.Campaigns.AddRange(Campaign(campaignA, 5), Campaign(campaignB, 2));
        db.MessageEvents.AddRange(events);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var service = CreateService();
        var campaignMetrics = await service.GetRecipientMetrics(campaignA);

        Assert.NotNull(campaignMetrics);
        Assert.Equal(1, campaignMetrics.TotalCampaigns);
        Assert.Equal(5, campaignMetrics.Total);
        Assert.Equal(4, campaignMetrics.TotalMessages);
        Assert.Equal(3, campaignMetrics.Reached);
        Assert.Equal(3, campaignMetrics.Delivered);
        Assert.Equal(2, campaignMetrics.Engaged);
        Assert.Equal(2, campaignMetrics.Acted);
        Assert.Equal(3, campaignMetrics.Clicks);
        Assert.Equal(3, campaignMetrics.AvgDelivered);
        Assert.Equal(2, campaignMetrics.AvgActed);

        var dashboardMetrics = await service.GetRecipientMetrics();

        Assert.NotNull(dashboardMetrics);
        Assert.Equal(2, dashboardMetrics.TotalCampaigns);
        Assert.Equal(7, dashboardMetrics.Total);
        Assert.Equal(5, dashboardMetrics.TotalMessages);
        Assert.Equal(4, dashboardMetrics.Reached);
        Assert.Equal(4, dashboardMetrics.Delivered);
        Assert.Equal(3, dashboardMetrics.Engaged);
        Assert.Equal(2, dashboardMetrics.Acted);
        Assert.Equal(3, dashboardMetrics.Clicks);
        Assert.Equal(2, dashboardMetrics.AvgDelivered);
        Assert.Equal(1, dashboardMetrics.AvgActed);
    }

    [Fact]
    public async Task GetChannelMetrics_CollapsesRetries_AndReturnsNullWhenProviderDoesNotReportMetric() {
        var campaignId = Guid.NewGuid();
        var contactA = Guid.NewGuid();
        var contactB = Guid.NewGuid();
        var emailA = Guid.NewGuid();
        var smsB = Guid.NewGuid();
        var inboxA = Guid.NewGuid();
        var providerOnly = Guid.NewGuid();

        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        db.Campaigns.Add(Campaign(campaignId, 3));
        db.MessageEvents.AddRange(new[] {
            Event(campaignId, emailA, contactA, "Sent", "Email", success: false, receiptId: "email-a-failed"),
            Event(campaignId, emailA, contactA, "Sent", "Email", success: true, receiptId: "email-a"),
            Event(campaignId, emailA, contactA, "SendGrid.delivered", "Email", success: true, category: WebhookEventKind.Delivered),
            Event(campaignId, emailA, contactA, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened),
            Event(campaignId, emailA, contactA, "SendGrid.click", "Email", success: true, category: WebhookEventKind.Clicked),
            Event(campaignId, smsB, contactB, "Sent", "SMS", success: true, receiptId: "sms-b"),
            Event(campaignId, smsB, contactB, "Twilio.delivered", "SMS", success: true, category: WebhookEventKind.Delivered),
            Event(campaignId, smsB, contactB, "Twilio.click", "SMS", success: true, category: WebhookEventKind.Clicked),
            Event(campaignId, inboxA, contactA, "Created", "Inbox", success: true),
            Event(campaignId, inboxA, contactA, "Read", "Inbox", success: true),
            // A provider callback alone does not establish a sent message for the channel breakdown.
            Event(campaignId, providerOnly, Guid.NewGuid(), "SendGrid.processed", "Email", success: true, category: WebhookEventKind.Sent),
            Event(campaignId, Guid.NewGuid(), Guid.NewGuid(), "SendGrid.click", "Email", success: true, category: WebhookEventKind.Clicked, orphan: true)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var metrics = await CreateService().GetChannelMetrics(campaignId);

        Assert.Equal(3, metrics.Count);
        var email = Assert.Single(metrics, x => x.Kind == MessageChannelKind.Email);
        Assert.Equal(1, email.Total);
        Assert.Equal(0, email.Failures);
        Assert.Equal<int?>(1, email.Delivered);
        Assert.Equal<int?>(1, email.Opened);
        Assert.Equal<int?>(1, email.Clicked);

        var sms = Assert.Single(metrics, x => x.Kind == MessageChannelKind.SMS);
        Assert.Equal(1, sms.Total);
        Assert.Equal(0, sms.Failures);
        Assert.Equal<int?>(1, sms.Delivered);
        Assert.Null(sms.Opened);
        Assert.Equal<int?>(1, sms.Clicked);

        var inbox = Assert.Single(metrics, x => x.Kind == MessageChannelKind.Inbox);
        Assert.Equal(1, inbox.Total);
        Assert.Equal(0, inbox.Failures);
        Assert.Equal<int?>(1, inbox.Delivered);
        Assert.Equal<int?>(1, inbox.Opened);
        Assert.Null(inbox.Clicked);
    }

    [Fact]
    public async Task GetRecipientMetrics_ContinuesCountingInboxEngagementWithoutProviderEvents() {
        var campaignId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        db.Campaigns.Add(Campaign(campaignId, 1));
        db.MessageEvents.AddRange(
            Event(campaignId, messageId, contactId, "Created", "Inbox", success: true),
            Event(campaignId, messageId, contactId, "Read", "Inbox", success: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var recipientMetrics = await CreateService().GetRecipientMetrics(campaignId);
        var channelMetrics = await CreateService().GetChannelMetrics(campaignId);

        Assert.NotNull(recipientMetrics);
        Assert.Equal(1, recipientMetrics.Reached);
        Assert.Equal(1, recipientMetrics.Delivered);
        Assert.Equal(1, recipientMetrics.Engaged);
        Assert.Equal(0, recipientMetrics.Acted);
        Assert.Equal(0, recipientMetrics.Clicks);

        var inbox = Assert.Single(channelMetrics);
        Assert.Equal(MessageChannelKind.Inbox, inbox.Kind);
        Assert.Equal<int?>(1, inbox.Delivered);
        Assert.Equal<int?>(1, inbox.Opened);
        Assert.Null(inbox.Clicked);
    }

    [Fact]
    public async Task MessagesWebhookHandler_PersistsCategoryForMatchedAndOrphanEvents() {
        var campaignId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        db.MessageEvents.Add(Event(campaignId, messageId, contactId, "Sent", "Email", success: true, receiptId: "provider-email-id"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var handler = new MessagesWebhookHandler(db, NullLogger<MessagesWebhookHandler>.Instance);
        await handler.HandleAsync([
            new WebhookEvent {
                Provider = "SendGrid",
                EventType = "open",
                Category = WebhookEventKind.Opened,
                MessageId = "provider-email-id",
                Recipient = "person@example.com",
                Channel = WebhookChannel.Email,
                Succeeded = true,
                Timestamp = DateTimeOffset.UtcNow
            },
            new WebhookEvent {
                Provider = "Twilio",
                EventType = "delivered",
                Category = WebhookEventKind.Delivered,
                MessageId = "unmatched-provider-id",
                Recipient = "+306900000000",
                Channel = WebhookChannel.Sms,
                Succeeded = true,
                Timestamp = DateTimeOffset.UtcNow
            },
            new WebhookEvent {
                Provider = "SendGrid",
                EventType = "bounce",
                MessageId = "provider-email-id",
                Recipient = "person@example.com",
                Channel = WebhookChannel.Email,
                Succeeded = false,
                Timestamp = DateTimeOffset.UtcNow
            }
        ], TestContext.Current.CancellationToken);

        var matched = await db.MessageEvents.SingleAsync(x => x.Type == "SendGrid.open", TestContext.Current.CancellationToken);
        Assert.Equal(campaignId, matched.CampaignId);
        Assert.Equal(messageId, matched.MessageId);
        Assert.Equal(contactId, matched.ContactId);
        Assert.False(matched.Orphan);
        Assert.Equal(WebhookEventKind.Opened, matched.Category);

        var orphan = await db.MessageEvents.SingleAsync(x => x.Type == "Twilio.delivered", TestContext.Current.CancellationToken);
        Assert.Equal(Guid.Empty, orphan.CampaignId);
        Assert.Equal(Guid.Empty, orphan.ContactId);
        Assert.Null(orphan.MessageId);
        Assert.True(orphan.Orphan);
        Assert.Equal(WebhookEventKind.Delivered, orphan.Category);

        var uncategorized = await db.MessageEvents.SingleAsync(x => x.Type == "SendGrid.bounce", TestContext.Current.CancellationToken);
        Assert.False(uncategorized.Orphan);
        Assert.Equal(WebhookEventKind.Unknown, uncategorized.Category);
    }

    [Fact]
    public async Task MessageEventList_NormalizesLegacyNullKindsToUnknown() {
        var campaignId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        var legacyEvent = Event(campaignId, messageId, contactId, "SendGrid.bounce", "Email", success: false, category: null);
        db.MessageEvents.Add(legacyEvent);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await SetLegacyCategoryNullAsync(db, legacyEvent.Id, TestContext.Current.CancellationToken);

        var result = await new MessageEventService(db).GetListAsync(new ListOptions<MessageEventListFilter>());

        Assert.Equal(WebhookEventKind.Unknown, Assert.Single(result.Items).Category);
    }

    [Fact]
    public async Task RecipientDetails_ExposeCategoryAndSerializeItsName() {
        var campaignId = Guid.NewGuid();
        var contactId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var db = _serviceProvider.GetRequiredService<CampaignsDbContext>();
        db.Campaigns.Add(Campaign(campaignId, 1));
        db.Contacts.Add(new DbContact { Id = contactId, RecipientId = "recipient-1", Email = "person@example.com" });
        db.Messages.Add(new DbMessage {
            Id = messageId,
            CampaignId = campaignId,
            ContactId = contactId,
            RecipientId = "recipient-1",
            Content = []
        });
        var legacyEvent = Event(campaignId, messageId, contactId, "SendGrid.bounce", "Email", success: false, category: null);
        db.MessageEvents.AddRange(
            Event(campaignId, messageId, contactId, "SendGrid.open", "Email", success: true, category: WebhookEventKind.Opened),
            legacyEvent);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await SetLegacyCategoryNullAsync(db, legacyEvent.Id, TestContext.Current.CancellationToken);

        var details = await CreateService().GetCampaignRecipientDetails(campaignId, contactId);
        var openedEvent = Assert.Single(details.Events, x => x.Type == "SendGrid.open");
        var legacyUncategorizedEvent = Assert.Single(details.Events, x => x.Type == "SendGrid.bounce");

        Assert.Equal(WebhookEventKind.Opened, openedEvent.Category);
        Assert.Equal(WebhookEventKind.Unknown, legacyUncategorizedEvent.Category);
        var json = JsonSerializer.Serialize(legacyUncategorizedEvent, JsonSerializerOptionDefaults.GetDefaultSettings());
        using var document = JsonDocument.Parse(json);
        Assert.Equal("Unknown", document.RootElement.GetProperty("category").GetString());
    }

    private CampaignService CreateService() => new(
        _serviceProvider.GetRequiredService<CampaignsDbContext>(),
        Options.Create(new MessageManagementOptions()),
        new NoPartialTemplateResolverFactory());

    private static DbCampaign Campaign(Guid id, int recipientCount) => new() {
        Id = id,
        Title = $"Campaign {id}",
        RecipientCount = recipientCount,
        CreatedBy = "test",
        CreatedAt = DateTimeOffset.UtcNow,
        Content = []
    };

    private static Task<int> SetLegacyCategoryNullAsync(CampaignsDbContext db, Guid eventId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [cmp].[MessageEvent] SET [Category] = NULL WHERE [Id] = {eventId}",
            cancellationToken);

    private static DbMessageEvent Event(
        Guid campaignId,
        Guid? messageId,
        Guid contactId,
        string type,
        string channel,
        bool success,
        WebhookEventKind? category = WebhookEventKind.Unknown,
        bool orphan = false,
        string? receiptId = null) => new() {
            CampaignId = campaignId,
            MessageId = messageId,
            ContactId = contactId,
            Type = type,
            Channel = channel,
            Recipient = "recipient",
            Success = success,
            Category = category,
            Orphan = orphan,
            ReceiptId = receiptId
        };

    private sealed class NoPartialTemplateResolverFactory : IPartialTemplateResolverFactory
    {
        public IPartialTemplateResolver Create(string channel) => throw new NotSupportedException();
    }
}
