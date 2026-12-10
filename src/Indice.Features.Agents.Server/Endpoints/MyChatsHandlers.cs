using System.Globalization;
using System.Net.ServerSentEvents;
using System.Security.Claims;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Services;
using Indice.Features.Agents.Server.Services;
using Indice.Security;
using Indice.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Indice.Features.Agents.Server.Endpoints;

/// <summary>Logic-free handlers (command and query invokers).</summary>
/// <remarks>Their shape will enforce open api documentation without the need to add explicit annotations and metadata. 
/// So Union types are used to represent multiple possible outcomes and <see cref="TypedResults"/> are always prefered over raw results.</remarks>
internal static class MyChatsHandlers
{
    /// <summary>POST /api/my/chats — creates a conversation with the first question.</summary>
    public static async Task<Results<CreatedAtRoute<DexChatResponse>, UnauthorizedHttpResult>> Create(ChatRequest request, ClaimsPrincipal user, IChatsService chats,
        IOptions<AgentsServerOptions> options, HttpContext httpContext, CancellationToken cancellationToken) {
        string userId;
        GuestAccessToken? guestToken = null;
        if (user.Identity?.IsAuthenticated == true) {
            userId = user.FindSubjectId()!;
            request.AuthorName ??= user.FindDisplayName();
        } else if (options.Value.AllowAnonymousChatCreation) {
            try { 
                guestToken = await httpContext.RequestServices.GetRequiredService<IGuestTokenService>().CreateTokenAsync(authorName: request.AuthorName, cancellationToken: cancellationToken);
            } catch (InvalidOperationException) {
                return TypedResults.Unauthorized();
            }
            userId = guestToken.Subject;
        } else {
            return TypedResults.Unauthorized();
        }
        var response = await chats.SendAsync(userId, conversationId: null, request, cancellationToken);
        if (guestToken is not null) {
            response!.GuestSession = new GuestSession {
                AccessToken = guestToken.AccessToken,
                TokenType = guestToken.TokenType,
                ExpiresIn = guestToken.ExpiresIn,
                Subject = guestToken.Subject,
                RefreshToken = guestToken.RefreshToken
            };
        }
        return TypedResults.CreatedAtRoute(response, nameof(GetChatSession), new { chatId = response!.ConversationId });
    }

    /// <summary>POST /api/my/chats/{chatId}/messages — posts a follow-up turn.</summary>
    public static async Task<Results<Ok<DexChatResponse>, NotFound>> SendMessage(Guid chatId, ChatRequest request, ClaimsPrincipal user,
        IChatsService chats, CancellationToken cancellationToken) {
        var userId = user.FindSubjectId()!;
        request.AuthorName ??= user.FindDisplayName();
        var response = await chats.SendAsync(userId, chatId, request, cancellationToken);
        return response is null ? TypedResults.NotFound() : TypedResults.Ok(response);
    }

    /// <summary>POST /api/my/chats/stream — creates a conversation and streams the first turn over SSE.</summary>
    public static async Task<Results<ServerSentEventsResult<DexChatResponseUpdate>, UnauthorizedHttpResult>> StreamCreate(ChatRequest request, ClaimsPrincipal user,
        IChatsService chats, IOptions<AgentsServerOptions> options, HttpContext httpContext, CancellationToken cancellationToken) {
        string userId;
        GuestAccessToken? guestToken = null;
        if (user.Identity?.IsAuthenticated == true) {
            userId = user.FindSubjectId()!;
            request.AuthorName ??= user.FindDisplayName();
        } else if (options.Value.AllowAnonymousChatCreation) {
            guestToken = await httpContext.RequestServices.GetRequiredService<IGuestTokenService>().CreateTokenAsync(authorName: request.AuthorName, cancellationToken: cancellationToken);
            userId = guestToken.Subject;
        } else {
            return TypedResults.Unauthorized();
        }
        // conversationId null ⇒ the conversation is created inline, so the stream is never null here.
        var stream = await chats.SendStreamAsync(userId, conversationId: null, request, cancellationToken);
        if (guestToken is not null) {
            stream = AttachGuestSession(stream!, guestToken);
        }
        return TypedResults.ServerSentEvents(stream!);
    }

    /// <summary>Decorates the stream by attaching the guest credentials to the <c>start</c> frame.</summary>
    private static async IAsyncEnumerable<SseItem<DexChatResponseUpdate>> AttachGuestSession(IAsyncEnumerable<SseItem<DexChatResponseUpdate>> stream, GuestAccessToken guestToken) {
        await foreach (var item in stream) {
            if (item.Data is DexChatStreamStart start) {
                start.GuestSession = new GuestSession {
                    AccessToken = guestToken.AccessToken,
                    TokenType = guestToken.TokenType,
                    ExpiresIn = guestToken.ExpiresIn,
                    Subject = guestToken.Subject,
                    RefreshToken = guestToken.RefreshToken
                };
            }
            yield return item;
        }
    }

    /// <summary>POST /api/my/chats/{chatId}/messages/stream — streams a follow-up turn over SSE.</summary>
    public static async Task<Results<ServerSentEventsResult<DexChatResponseUpdate>, NotFound>> StreamMessage(Guid chatId, ChatRequest request,
        ClaimsPrincipal user, IChatsService chats, CancellationToken cancellationToken) {
        var userId = user.FindSubjectId()!;
        request.AuthorName ??= user.FindDisplayName();
        var stream = await chats.SendStreamAsync(userId, chatId, request, cancellationToken);
        return stream is null ? TypedResults.NotFound() : TypedResults.ServerSentEvents(stream);
    }

    /// <summary>GET /api/my/chats — paged list of the caller's sessions.</summary>
    public static async Task<Ok<ResultSet<ConversationListItem>>> List([AsParameters] ListOptions options, ClaimsPrincipal user,
        IChatsService chats, CancellationToken cancellationToken)
        => TypedResults.Ok(await chats.ListAsync(user.FindSubjectId()!, options, cancellationToken));

    /// <summary>
    /// GET /api/my/chats/suggestions — conversation starters for a new conversation grounded on <paramref name="category"/>, in the
    /// language of the request's UI culture, as set by the host's request localization middleware.
    /// </summary>
    public static async Task<Results<Ok<ChatSuggestions>, ValidationProblem>> Suggestions(string? category, IKnowledgeDiscoveryService discovery,
        CancellationToken cancellationToken) {
        var scope = CategoryPath.Normalize(category);
        if (scope?.Length > CategoryPath.MaxLength) {
            return TypedResults.ValidationProblem(ValidationErrors.AddError(nameof(category), $"The category must be at most {CategoryPath.MaxLength} characters."));
        }
        var prompts = await discovery.GetSuggestionsAsync(scope, CultureInfo.CurrentUICulture.Name, cancellationToken: cancellationToken);
        return TypedResults.Ok(new ChatSuggestions { Prompts = [.. prompts] });
    }

    /// <summary>GET /api/my/chats/{chatId} — conversation detail with recent messages.</summary>
    public static async Task<Results<Ok<DexConversation>, NotFound>> GetChatSession(Guid chatId, ClaimsPrincipal user, IChatsService chats, CancellationToken cancellationToken) {
        var conversation = await chats.GetAsync(user.FindSubjectId()!, chatId, cancellationToken);
        return conversation is null ? TypedResults.NotFound() : TypedResults.Ok(conversation);
    }

    /// <summary>DELETE /api/my/chats/{chatId} — removes a conversation and its messages.</summary>
    public static async Task<Results<NoContent, NotFound>> Delete(Guid chatId, ClaimsPrincipal user, IChatsService chats, CancellationToken cancellationToken)
        => (await chats.DeleteAsync(user.FindSubjectId()!, chatId, cancellationToken))
            ? TypedResults.NoContent()
            : TypedResults.NotFound();

    /// <summary>POST /api/my/chats/{chatId}/messages/{messageId}/like — likes or dislikes a message.</summary>
    public static async Task<Results<NoContent, NotFound>> Like(Guid chatId, Guid messageId, LikeRequest request, ClaimsPrincipal user, IChatsService chats, CancellationToken cancellationToken)
        => (await chats.SetLikeAsync(user.FindSubjectId()!, chatId, messageId, request.Like, cancellationToken))
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
}
