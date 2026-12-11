using System.Text.Json.Nodes;

namespace Indice.Features.Cases.Core.Models;

/// <summary>The request payload with the edited data.</summary>
public class EditCaseRequest
{
    /// <summary>The data as json.</summary>
    public JsonNode Data { get; set; } = null!;
}