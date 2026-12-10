namespace Indice.Features.Agents.Core.Models;

/// <summary>Conversation starters offered on a new conversation, from the knowledge base it is grounded on.</summary>
public class ChatSuggestions
{
    /// <summary>The prompts offered, in display order; picking one sends it verbatim as the first question.</summary>
    public List<string> Prompts { get; set; } = [];
}
