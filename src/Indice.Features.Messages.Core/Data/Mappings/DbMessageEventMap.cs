using Indice.Configuration;
using Indice.Features.Messages.Core.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Indice.Features.Messages.Core.Data.Mappings;

/// <summary>Configuration for <see cref="DbMessageEvent"/> entity.</summary>
public class DbMessageEventMap : IEntityTypeConfiguration<DbMessageEvent>
{
    /// <summary>Creates a new instance of <see cref="DbMessageEventMap"/>.</summary>
    /// <param name="schemaName">The schema name.</param>
    /// <exception cref="ArgumentNullException"></exception>
    public DbMessageEventMap(string schemaName) {
        SchemaName = schemaName ?? throw new ArgumentNullException(nameof(schemaName));
    }

    private string SchemaName { get; }

    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<DbMessageEvent> builder) {
        builder.ToTable("MessageEvent", SchemaName);
        // Configure primary key.
        builder.HasKey(x => x.Id);
        // Configure properties.
        builder.Property(x => x.Type).HasMaxLength(TextSizePresets.S64);
        builder.Property(x => x.Channel).HasMaxLength(TextSizePresets.S64);
        builder.Property(x => x.Recipient).HasMaxLength(TextSizePresets.M128);
        builder.Property(x => x.Title).HasMaxLength(TextSizePresets.M128);
        builder.Property(x => x.ReceiptId).HasMaxLength(TextSizePresets.M128);

        // indexes
        builder.HasIndex(x => x.Type);
        builder.HasIndex(x => x.Channel);
        builder.HasIndex(x => x.Recipient);
        // receipt lookups filtered by event type (e.g. sent)
        builder.HasIndex(x => new { x.ReceiptId, x.Type });
        // events list (newest first) and date ranged analytics
        builder.HasIndex(x => x.CreatedOn);
        // Category is nullable: provider events outside the four supported categories remain stored but are ignored by campaign metrics.
        builder.Property(x => x.Category);
        // campaign reports and the per campaign analytics, covering so they do not read the whole row
        var campaignIndex = builder.HasIndex(x => new { x.CampaignId, x.Type });
        SqlServerIndexBuilderExtensions.IncludeProperties(campaignIndex, x => new { x.Channel, x.MessageId, x.ContactId, x.Success, x.Orphan });
        NpgsqlIndexBuilderExtensions.IncludeProperties(campaignIndex, x => new { x.Channel, x.MessageId, x.ContactId, x.Success, x.Orphan });
        var categoryIndex = builder.HasIndex(x => new { x.CampaignId, x.Category });
        SqlServerIndexBuilderExtensions.IncludeProperties(categoryIndex, x => new { x.Channel, x.MessageId, x.ContactId, x.Orphan });
        NpgsqlIndexBuilderExtensions.IncludeProperties(categoryIndex, x => new { x.Channel, x.MessageId, x.ContactId, x.Orphan });
    }
}