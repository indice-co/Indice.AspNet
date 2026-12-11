using Indice.Types;

namespace Indice.Features.Cases.Core.Models;

/// <summary>
/// Options used to filter the list of cases.
/// 
/// Will be used internally to filter cases further, based on authentication parameters
/// </summary>
public class GetCasesListFilter
{
    /// <summary>The Id of the customer to filter.</summary>
    public FilterClause[]? OwnerIds { get; set; } = [];

    /// <summary>The name of the customer to filter.</summary>
    public FilterClause[]? OwnerNames { get; set; } = [];


    /// <summary>The Tax Identification Number of the customer to filter.</summary>
    public FilterClause[]? OwnerTins { get; set; } = [];

    /// <summary>The created date of the case, starting from, to filter.</summary>
    public DateTimeOffset? From { get; set; }

    /// <summary>The creation date of the case, ending to, to filter.</summary>
    public DateTimeOffset? To { get; set; }

    /// <summary>Show all cases or fetch only mine.</summary>
    /// <remarks>The flag is only used for system clients and admins </remarks>
    public bool? ShowAll { get; set; }

    /// <summary>The list of case type codes to filter.</summary>
    public FilterClause[]? CaseTypeCodes { get; set; } = [];

    /// <summary>The list of checkpoint type Ids to filter.</summary>
    internal FilterClause[]? CheckpointTypeIds { get; set; } = [];

    /// <summary>The list of checkpoint type codes to filter.</summary>
    public FilterClause[]? CheckpointTypeCodes { get; set; } = [];

    /// <summary>The list of groupIds to filter.</summary>
    public FilterClause[]? GroupIds { get; set; } = [];

    /// <summary>Construct filter clauses based on the metadata you are adding to the cases in your installation.</summary>
    /// <remarks>Clauses on <c>metadata.ExternalCorrelationKey</c> are answered like <see cref="RelationKeys"/>.</remarks>
    public FilterClause[]? Metadata { get; set; } = [];

    /// <summary>The reference number of the case to filter.</summary>
    public FilterClause[]? ReferenceNumbers { get; set; } = [];

    /// <summary>The relation key of the case to filter.</summary>
    public FilterClause[]? RelationKeys { get; set; } = [];

    /// <summary>Construct filter clauses based on case data.</summary>
    public FilterClause[]? Data { get; set; } = [];
    /// <summary>Determines whether case data should be included in result.</summary>
    public bool? IncludeData { get; set; }

    /// <summary>The user Id assigned to case.</summary>
    public string? AssignedTo { get; set; }

    /// <summary>The list of case statuses to filter, matched against the status of each case's current checkpoint type (e.g. <c>statuses::eq::InProgress</c>).</summary>
    /// <remarks>
    /// Equals clauses are combined with OR and not-equals clauses with AND; values that are not a <see cref="CaseStatus"/> are ignored.
    /// Unlike <see cref="CheckpointTypeCodes"/> this does not depend on checkpoint type codes, which may map to different statuses across case types.
    /// </remarks>
    public FilterClause[]? Statuses { get; set; } = [];

    /// <summary>When <see langword="true"/> only the cases assigned to nobody, when <see langword="false"/> only the cases assigned to someone.</summary>
    public bool? Unassigned { get; set; }
}
