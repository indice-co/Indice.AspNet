using System.Buffers;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Primitives;

namespace Indice.Services;

/// <summary>Represents a webhook adapter that can parse incoming webhook requests and convert them into a list of <see cref="WebhookEvent"/>.</summary>
public interface IWebhookHttpHandler
{
    /// <summary>Parses the incoming webhook request and converts it into a list of <see cref="WebhookEvent"/>.</summary>
    Task<WebhookHttpResult> ParseAsync(
        IDictionary<string, StringValues> requestHeaders,
        IEnumerable<KeyValuePair<string, StringValues>> requestParameters,
        Stream requestBody,
        CancellationToken cancellationToken);
}

/// <summary>Helper methods for authenticating incoming webhook requests.</summary>
public static class WebhookAuthentication
{
    /// <summary>Validates a Basic authorization header value against the expected username and secret.</summary>
    /// <param name="authorizationHeader">The value of the Authorization header as extracted from the request.</param>
    /// <param name="username">The expected username.</param>
    /// <param name="secret">The expected secret (password).</param>
    /// <returns><see langword="true"/> if the header is a valid Basic authorization header and the credentials match; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="username"/> or <paramref name="secret"/> is null, empty or whitespace.</exception>
    public static bool IsValidBasicAuthentication(string? authorizationHeader, string username, string secret) {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        if (!AuthenticationHeaderValue.TryParse(authorizationHeader, out var headerValue) ||
            !string.Equals(headerValue.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(headerValue.Parameter)) {
            return false;
        }

        var buffer = ArrayPool<byte>.Shared.Rent((headerValue.Parameter.Length * 3 / 4) + 3);
        try {
            if (!Convert.TryFromBase64String(headerValue.Parameter, buffer, out var bytesWritten)) {
                return false;
            }

            var credentials = buffer.AsSpan(0, bytesWritten);
            var separator = credentials.IndexOf((byte)':');
            if (separator < 0) {
                return false;
            }

            var expectedUsernameHash = SHA256.HashData(Encoding.UTF8.GetBytes(username));
            var expectedSecretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
            var usernameHash = SHA256.HashData(credentials[..separator]);
            var secretHash = SHA256.HashData(credentials[(separator + 1)..]);

            var usernameMatches = CryptographicOperations.FixedTimeEquals(usernameHash, expectedUsernameHash);
            var secretMatches = CryptographicOperations.FixedTimeEquals(secretHash, expectedSecretHash);

            return usernameMatches & secretMatches;
        } finally {
            CryptographicOperations.ZeroMemory(buffer);
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>Represents a webhook event.</summary>
public sealed class WebhookEvent
{
    /// <summary>Gets or sets the name of the provider that sent the webhook event.</summary>
    public string Provider { get; set; } = null!;
    /// <summary>Gets or sets the type of the webhook event.</summary>
    public string EventType { get; set; } = null!;
    /// <summary>Gets or sets the provider-independent category of the webhook event.</summary>
    public WebhookEventKind Category { get; set; } = WebhookEventKind.Unknown;
    /// <summary>Gets or sets the unique identifier of the webhook event.</summary>
    public string MessageId { get; set; } = null!;
    /// <summary>Gets or sets the timestamp of the webhook event.</summary>
    public DateTimeOffset Timestamp { get; set; }
    /// <summary>Gets or sets the unique identifier of the event.</summary>
    public string EventId { get; set; } = null!;
    /// <summary>Gets or sets the recipient of the webhook event.</summary>
    public string? Recipient { get; set; } = null!;
    /// <summary>Gets or sets the subject of the webhook event.</summary>
    public string? Subject { get; set; }
    /// <summary>Gets or sets the payload of the webhook event.</summary>
    public JsonNode? Payload { get; set; }
    /// <summary>Gets or sets a value indicating whether the webhook event was processed successfully.</summary>
    public bool Succeeded { get; set; }
    /// <summary>Gets or sets the channel that the message was sent through.</summary>
    public WebhookChannel Channel { get; set; }
}

/// <summary>Provider-independent kind of a messaging event.</summary>
public enum WebhookEventKind : byte
{
    /// <summary>The event does not map to a known provider-independent kind.</summary>
    Unknown = 0,
    /// <summary>The provider accepted the message or handed it to the carrier or MTA.</summary>
    Sent = 1,
    /// <summary>The message reached the recipient's mailbox or handset.</summary>
    Delivered = 2,
    /// <summary>The recipient opened or saw the message.</summary>
    Opened = 3,
    /// <summary>The recipient clicked a link in the message.</summary>
    Clicked = 4
}

/// <summary>The channel that a webhook event's message was sent through.</summary>
public enum WebhookChannel
{
    /// <summary>The message was sent as SMS.</summary>
    Sms,
    /// <summary>The message was sent as email.</summary>
    Email
}

/// <summary>Represents the result of parsing a webhook request.</summary>
public sealed class WebhookHttpResult
{
    /// <summary>Creates a new instance of <see cref="WebhookHttpResult"/>.</summary>
    public WebhookHttpResult(List<WebhookEvent> events) {
        Events = events;
    }
    /// <summary>Gets the list of parsed webhook events.</summary>
    public List<WebhookEvent> Events { get; }
    /// <summary>Gets the list of errors that occurred during parsing.</summary>
    public List<string> Errors { get; } = new();
    /// <summary>Indicates whether the parsing was successful (no errors occurred).</summary>
    public bool Success => !Errors.Any();
    /// <summary>Gets or sets the HTTP status code to return to the webhook sender.</summary>
    public int Status { get; set; } = 204;
    /// <summary>Gets or sets an optional success response payload.</summary>
    public JsonNode? Result { get; set; }
    /// <summary>Creates a new <see cref="WebhookHttpResult"/> instance representing an error with the specified status code and error messages.</summary>
    public static WebhookHttpResult FromError(int statusCode, params string[] errors) {
        var result = new WebhookHttpResult(new List<WebhookEvent>());
        result.Status = statusCode;
        result.Errors.AddRange(errors);
        return result;
    }
    /// <summary>Creates a new <see cref="WebhookHttpResult"/> instance representing a forbidden request with the specified error messages.</summary>
    public static WebhookHttpResult ForbiddenRequest(params string[] errors) => FromError(403, errors);
    /// <summary>Creates a new <see cref="WebhookHttpResult"/> instance representing an unauthorized request with the specified error messages.</summary>
    public static WebhookHttpResult UnauthorizedRequest(params string[] errors) => FromError(401, errors);
    /// <summary>Creates a new <see cref="WebhookHttpResult"/> instance representing a bad request with the specified error messages.</summary>
    public static WebhookHttpResult BadRequest(params string[] errors) => FromError(400, errors);
    /// <summary>Creates a new <see cref="WebhookHttpResult"/> instance representing a successful request with the specified events.</summary>
    public static WebhookHttpResult Ok(List<WebhookEvent> events, int statusCode, JsonNode? successPayload = null) {
        var result = new WebhookHttpResult(events) {
            Status = statusCode,
            Result = successPayload
        };
        return result;
    }
}