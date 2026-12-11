using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Services.Tests;

public sealed class SparkPostWebhookCategoryTests
{
    [Theory]
    [InlineData("injection", WebhookEventKind.Sent)]
    [InlineData("relay_injection", WebhookEventKind.Sent)]
    [InlineData("delivery", WebhookEventKind.Delivered)]
    [InlineData("relay_delivery", WebhookEventKind.Delivered)]
    [InlineData("open", WebhookEventKind.Opened)]
    [InlineData("initial_open", WebhookEventKind.Opened)]
    [InlineData("amp_open", WebhookEventKind.Opened)]
    [InlineData("amp_initial_open", WebhookEventKind.Opened)]
    [InlineData("click", WebhookEventKind.Clicked)]
    [InlineData("amp_click", WebhookEventKind.Clicked)]
    [InlineData("OPEN", WebhookEventKind.Opened)]
    [InlineData("bounce", WebhookEventKind.Unknown)]
    public async Task ParsesProviderCategory_WithoutChangingEventType(string eventType, WebhookEventKind expectedCategory) {
        var payload = $$$$"""
            [{"msys":{"test":{"event_id":"event-1","transmission_id":"message-1","type":"{{{{eventType}}}}"}}}]
            """;
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        var handler = new SparkPostWebhookHttpHandler(Options.Create(new EmailServiceSparkPostSettings()));

        var result = await handler.ParseAsync(
            new Dictionary<string, StringValues>(),
            [],
            body,
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        var webhookEvent = Assert.Single(result.Events);
        Assert.Equal(eventType, webhookEvent.EventType);
        Assert.Equal(expectedCategory, webhookEvent.Category);
    }
}
