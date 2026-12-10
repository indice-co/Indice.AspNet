using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Indice.Services.Tests;

public sealed class SparkPostWebhookCategoryTests
{
    [Theory]
    [InlineData("injection", WebhookEventCategory.Sent)]
    [InlineData("relay_injection", WebhookEventCategory.Sent)]
    [InlineData("delivery", WebhookEventCategory.Delivered)]
    [InlineData("relay_delivery", WebhookEventCategory.Delivered)]
    [InlineData("open", WebhookEventCategory.Opened)]
    [InlineData("initial_open", WebhookEventCategory.Opened)]
    [InlineData("amp_open", WebhookEventCategory.Opened)]
    [InlineData("amp_initial_open", WebhookEventCategory.Opened)]
    [InlineData("click", WebhookEventCategory.Clicked)]
    [InlineData("amp_click", WebhookEventCategory.Clicked)]
    [InlineData("OPEN", WebhookEventCategory.Opened)]
    [InlineData("bounce", null)]
    public async Task ParsesProviderCategory_WithoutChangingEventType(string eventType, WebhookEventCategory? expectedCategory) {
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
