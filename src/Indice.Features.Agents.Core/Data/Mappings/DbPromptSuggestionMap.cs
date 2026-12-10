using Indice.Features.Agents.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Indice.Features.Agents.Core.Data.Mappings;

/// <summary>EF Core configuration for <see cref="DbPromptSuggestion"/>.</summary>
public class DbPromptSuggestionMap : IEntityTypeConfiguration<DbPromptSuggestion>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DbPromptSuggestion> builder) {
        builder.ToTable("PromptSuggestion", "dex");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).HasMaxLength(PromptSuggestion.TextMaxLength).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(CategoryPath.MaxLength);
        builder.Property(x => x.Language).HasMaxLength(LanguageCode.MaxLength);
        builder.Property(x => x.Order).HasDefaultValue(0);
        builder.HasIndex(x => new { x.Category, x.Language });
    }
}
