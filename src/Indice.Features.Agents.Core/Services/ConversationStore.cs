using System.Globalization;
using Indice.Features.Agents.Core.Data;
using Indice.Features.Agents.Core.Extensions;
using Indice.Features.Agents.Core.Models;
using Indice.Features.Agents.Core.Workflows;
using Indice.Security;
using Indice.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using static Indice.Features.Agents.Core.AgentsOptions;

namespace Indice.Features.Agents.Core.Services;

/// <inheritdoc/>
public class ConversationStore : IConversationStore
{
    private const string ReadOnlyConversationCode = "CONVERSATION_READ_ONLY";
    private const string ReadOnlyConversationMessage = "This conversation is read-only and cannot be continued.";
    private readonly AgentsDbContext _db;
    private readonly SessionOptions _sessionOptions;
    private readonly AgentsClaimsPrincipalSelector _claimsPrincipalSelector;

    /// <summary>Creates a new <see cref="ConversationStore"/>.</summary>
    public ConversationStore(AgentsDbContext db, IOptions<AgentsOptions> options, AgentsClaimsPrincipalSelector claimsPrincipalSelector) {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _sessionOptions = options.Value.Session;
        _claimsPrincipalSelector = claimsPrincipalSelector ?? throw new ArgumentNullException(nameof(claimsPrincipalSelector));
    }

    /// <inheritdoc/>
    public async Task<Conversation?> LoadOrCreateAsync(string userId, string? authorName, Guid? conversationId, ChatTopic? topic, CancellationToken cancellationToken) {
        if (conversationId is null) {
            var now = DateTimeOffset.UtcNow;
            var entity = new DbConversation {
                Id = Guid.NewGuid(),
                UserId = userId,
                Title = null,
                CreatedAt = now,
                LastActivityAt = now,
                InputTokenCount = 0,
                OutputTokenCount = 0,
                Topic = topic
            };
            _db.Add(entity);
            if (!await _db.Profiles.AsNoTracking().AnyAsync(p => p.UserId == userId, cancellationToken)) {
                var claimsPrincipal = _claimsPrincipalSelector();
                _db.Profiles.Add(new DbProfile {
                    UserId = userId,
                    Locale = claimsPrincipal?.FindFirst(BasicClaimTypes.Locale)?.Value ?? CultureInfo.CurrentCulture.TwoLetterISOLanguageName, 
                    DisplayName = authorName ?? claimsPrincipal?.FindDisplayName() ?? "Guest",
                    Email = claimsPrincipal?.FindFirst(BasicClaimTypes.Email)?.Value,
                    CreatedAt = now,
                    UpdatedAt = now,
                    LastSeenAt = now
                });
            }

            await _db.SaveChangesAsync(cancellationToken);
            return ToDto(entity, messages: []);
        }

        // Metadata only: the send paths need identity/ownership; history is loaded during the run by the
        // pipeline'c chat-history provider.
        return await _db.Conversations
            .AsNoTracking()
            .Where(s => s.Id == conversationId!.Value && s.UserId == userId && !s.Hidden)
            .Select(s => new Conversation {
                Id = s.Id,
                Title = s.Title,
                CreatedAt = s.CreatedAt,
                LastActivityAt = s.LastActivityAt,
                InputTokenCount = s.InputTokenCount,
                OutputTokenCount = s.OutputTokenCount,
                MessageCount = s.MessageCount,
                Pin = s.Pin,
                ReadOnly = s.ReadOnly,
                Topic = s.Topic
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<Conversation?> GetAsync(Guid conversationId, string userId, CancellationToken cancellationToken) {
        // HistoryWindow counts turns (user+assistant pairs); each turn is two persisted rows.
        var messageTake = _sessionOptions.HistoryWindow * 2;
        // Inlined (not SessionOptions.GetQuestionsUsed) because EF cannot translate the helper call.
        var questionsTotal = _sessionOptions.GetQuestionsTotal();
        var conversation = await _db.Conversations
            .AsNoTracking()
            .Where(s => s.Id == conversationId && s.UserId == userId && !s.Hidden)
            .Select(s => new Conversation {
                Id = s.Id,
                Title = s.Title,
                CreatedAt = s.CreatedAt,
                LastActivityAt = s.LastActivityAt,
                InputTokenCount = s.InputTokenCount,
                OutputTokenCount = s.OutputTokenCount,
                MessageCount = s.MessageCount,
                QuestionsUsedCount = questionsTotal == null ? null : ((s.MessageCount + 1) / 2 < questionsTotal ? (s.MessageCount + 1) / 2 : questionsTotal),
                QuestionsLimitCount = questionsTotal,
                Pin = s.Pin,
                ReadOnly = s.ReadOnly,
                Topic = s.Topic,
                Messages = s.Messages
                    .OrderByDescending(m => m.CreatedAt)
                    .Take(messageTake)
                    .OrderBy(m => m.CreatedAt)
                    .Select(m => new ChatMessage {
                        MessageId = m.Id.ToString(),
                        Role = m.Role,
                        Contents = m.Contents,
                        CreatedAt = m.CreatedAt,
                        AuthorName = m.AuthorName,
                        AdditionalProperties = GetMessageAdditionalProperties(m.Liked)
                    })
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return conversation;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ChatMessage>> GetHistoryAsync(Guid conversationId, CancellationToken cancellationToken) {
        // HistoryWindow counts turns (user+assistant pairs); each turn is two persisted rows.
        var messageTake = _sessionOptions.HistoryWindow * 2;
        var messages = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && _db.Conversations.Any(c => c.Id == conversationId && !c.Hidden))
            .OrderByDescending(m => m.CreatedAt)
            .Take(messageTake)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ChatMessage {
                MessageId = m.Id.ToString(),
                Role = m.Role,
                Contents = m.Contents,
                CreatedAt = m.CreatedAt,
                AuthorName = m.AuthorName,
                AdditionalProperties = GetMessageAdditionalProperties(m.Liked)
            })
            .ToListAsync(cancellationToken);
        return messages;
    }

    /// <inheritdoc/>
    public async Task<ResultSet<ConversationListItem>> ListAsync(string userId, ListOptions options, CancellationToken cancellationToken) {
        var query = _db.Conversations
            .AsNoTracking()
            .Where(c => c.UserId == userId && !c.Hidden)
            .OrderByDescending(c => c.Pin)
            .ThenByDescending(c => c.LastActivityAt)
            .Select(c => new ConversationListItem {
                Id = c.Id,
                Title = c.Title,
                CreatedAt = c.CreatedAt,
                LastActivityAt = c.LastActivityAt,
                TotalPromptTokens = c.InputTokenCount,
                TotalCompletionTokens = c.OutputTokenCount,
                Pin = c.Pin,
                ReadOnly = c.ReadOnly
            });
        return await query.ToResultSetAsync(options, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<ChatMessage> AppendTurnAsync(Guid conversationId, ChatMessage userMessage, ChatResponse response,
        CancellationToken cancellationToken) {
        
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureConversationWritableAsync(conversationId, cancellationToken);
        var conversation = await _db.Conversations.FirstAsync(s => s.Id == conversationId, cancellationToken);
        var userDisplayName = await _db.Profiles.Where(x => x.UserId == conversation.UserId).Select(x => x.DisplayName).FirstOrDefaultAsync(cancellationToken);
        userMessage.AuthorName ??= userDisplayName;
        var userRow = ToDb(conversationId, userMessage, responseId: null, prompt: null, completion: null, model: null);
        var assistantRow = ToDb(conversationId, 
                                response.Messages.First(), 
                                responseId: response.ResponseId, 
                                prompt: (int)(response.Usage?.InputTokenCount ?? 0), 
                                completion: (int)(response.Usage?.OutputTokenCount ?? 0), 
                                model: string.IsNullOrWhiteSpace(response.ModelId) ? null : response.ModelId);

        // An autostart turn (empty user message carrying only the topic) is not added to the database,
        // but the assistant message it produced still is.
        var isAutostart = IsAutostart(userMessage);
        if (!isAutostart) {
            _db.Add(userRow);
            conversation.MessageCount += 1;
        }
        _db.Add(assistantRow);
        conversation.MessageCount += 1;
        conversation.LastActivityAt = assistantRow.CreatedAt;
        conversation.InputTokenCount += response.Usage?.InputTokenCount ?? 0;
        conversation.OutputTokenCount += response.Usage?.OutputTokenCount ?? 0;
        // The title is left for the first real user message; an empty one would stick as "".
        if (!isAutostart && conversation.Title is null && _sessionOptions.TitleAutoGenerate) {
            conversation.Title = DeriveTitle(userMessage);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ChatMessage {
            MessageId = assistantRow.Id.ToString(),
            Role = assistantRow.Role,
            Contents = assistantRow.Contents,
            CreatedAt = assistantRow.CreatedAt,
            AuthorName = assistantRow.AuthorName,
        };
    }

    /// <inheritdoc/>
    public async Task AppendFailedTurnAsync(Guid conversationId, ChatMessage userMessage, CancellationToken cancellationToken) {
        if (IsAutostart(userMessage)) {
            // Nothing the user typed to salvage.
            return;
        }
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureConversationWritableAsync(conversationId, cancellationToken);
        var session = await _db.Conversations.FirstAsync(s => s.Id == conversationId, cancellationToken);
        var userRow = ToDb(conversationId, userMessage, responseId: null, prompt: null, completion: null, model: null);
        _db.Add(userRow);
        session.LastActivityAt = userRow.CreatedAt;
        session.MessageCount += 1;
        if (session.Title is null && _sessionOptions.TitleAutoGenerate) {
            session.Title = DeriveTitle(userMessage);
        }
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<int> DeleteAsync(Guid conversationId, string userId, CancellationToken cancellationToken) {
        var owned = await _db.Conversations
            .AsNoTracking()
            .AnyAsync(s => s.Id == conversationId && s.UserId == userId, cancellationToken);
        if (!owned) {
            return 0;
        }
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await _db.Messages
            .Where(m => m.ConversationId == conversationId)
            .ExecuteDeleteAsync(cancellationToken);
        string sessionId = new AgentSessionId(conversationId, null);
        await _db.Checkpoints
            .Where(c => c.SessionId.StartsWith(sessionId))
            .ExecuteDeleteAsync(cancellationToken);
        var deleted = await _db.Conversations
            .Where(s => s.Id == conversationId && s.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return deleted;
    }

    /// <inheritdoc/>
    public Task<int> CountSessionsAsync(string userId, CancellationToken cancellationToken)
        => _db.Conversations
            .AsNoTracking()
            .CountAsync(s => s.UserId == userId, cancellationToken);

    /// <inheritdoc/>
    public async Task<long> GetUsageTokensAsync(string userId, DateTimeOffset since, CancellationToken cancellationToken) {
        // Per-turn reasoning tokens live on the assistant message rows; sum them across the user'c sessions
        // within the window. Nullable sum so an empty window materializes as 0 rather than throwing.
        var userConversationIds = _db.Conversations.Where(s => s.UserId == userId).Select(s => s.Id);
        return await _db.Messages
            .AsNoTracking()
            .Where(m => m.CreatedAt >= since && userConversationIds.Contains(m.ConversationId))
            .Select(m => (long?)((m.PromptTokens ?? 0) + (m.CompletionTokens ?? 0)))
            .SumAsync(cancellationToken) ?? 0;
    }

    /// <inheritdoc/>
    public async Task<bool> SetLikeAsync(string userId, Guid conversationId, Guid messageId, bool? liked, CancellationToken cancellationToken) {
        var owned = await _db.Conversations
            .AsNoTracking()
            .AnyAsync(s => s.Id == conversationId && s.UserId == userId, cancellationToken);
        if (!owned) {
            return false;
        }
        var affectedRows = await _db.Messages
            .Where(m => m.ConversationId == conversationId && m.Id == messageId && m.Role == ChatRole.Assistant)
            .ExecuteUpdateAsync(m => m.SetProperty(msg => msg.Liked, liked), cancellationToken);
        return affectedRows > 0;
    }

    /// <inheritdoc/>
    public async Task<bool> SetReadOnlyAsync(string userId, Guid conversationId, bool isReadOnly, CancellationToken cancellationToken) {
        var affectedRows = await _db.Conversations
            .Where(s => s.Id == conversationId && s.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReadOnly, isReadOnly), cancellationToken);
        return affectedRows > 0;
    }

    /// <inheritdoc/>
    public async Task<bool> SetVisibilityAsync(string userId, Guid conversationId, bool hidden, CancellationToken cancellationToken) {
        var affectedRows = await _db.Conversations
            .Where(s => s.Id == conversationId && s.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Hidden, hidden), cancellationToken);
        return affectedRows > 0;
    }

    private static DbMessage ToDb(Guid conversationId, ChatMessage m, string? responseId, int? prompt, int? completion, string? model) => new() {
        Id = string.IsNullOrWhiteSpace(m.MessageId) || !Guid.TryParse(m.MessageId, out var parsedId) ? Guid.NewGuid() : parsedId,
        ConversationId = conversationId,
        ResponseId = responseId,
        Role = m.Role,
        Contents = m.Contents.ToList(),
        CreatedAt = m.CreatedAt ?? DateTimeOffset.UtcNow,
        PromptTokens = prompt,
        CompletionTokens = completion,
        ModelUsed = model,
        AuthorName = m.AuthorName,
        MetadataJson = null
    };

    private Conversation ToDto(DbConversation s, IReadOnlyList<ChatMessage> messages) => new() {
        Id = s.Id,
        Title = s.Title,
        CreatedAt = s.CreatedAt,
        LastActivityAt = s.LastActivityAt,
        InputTokenCount = s.InputTokenCount,
        OutputTokenCount = s.OutputTokenCount,
        MessageCount = s.MessageCount,
        QuestionsUsedCount = _sessionOptions.GetQuestionsUsed(s.MessageCount),
        QuestionsLimitCount = _sessionOptions.GetQuestionsTotal(),
        ReadOnly = s.ReadOnly,
        Pin = s.Pin,
        Topic = s.Topic,
        Messages = messages,
    };

    /// <summary>Whether the user message is an autostart turn: it carries a <see cref="ChatTopic"/> with a reference and no content other than blank text.</summary>
    private static bool IsAutostart(ChatMessage userMessage) =>
        userMessage.TryGetAdditionalProperty<ChatTopic>(nameof(ChatTopic), out var topic) && !string.IsNullOrWhiteSpace(topic.ReferenceId) &&
        userMessage.Contents.All(content => content is TextContent text && string.IsNullOrWhiteSpace(text.Text));

    private static string DeriveTitle(ChatMessage firstUserMessage) {
        var normalized = firstUserMessage.Text.Replace('\r', ' ').Replace('\n', ' ').Trim() ?? string.Empty;
        return normalized.Length <= 80 ? normalized : normalized[..80];
    }

    private static AdditionalPropertiesDictionary GetMessageAdditionalProperties(bool? liked) { 
        return new AdditionalPropertiesDictionary() {
            [nameof(DbMessage.Liked)] = liked
        };
    }

    private async Task EnsureConversationWritableAsync(Guid conversationId, CancellationToken cancellationToken) {
        var affectedRows = await _db.Conversations
            .Where(s => s.Id == conversationId && !s.ReadOnly)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastActivityAt, c => c.LastActivityAt), cancellationToken);
        if (affectedRows == 0) {
            throw new BusinessException(ReadOnlyConversationMessage, ReadOnlyConversationCode);
        }
    }
}
