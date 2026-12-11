using Indice.Configuration;
using Indice.Features.Cases.Core.Data.Models;
using Indice.Features.Cases.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Indice.Features.Cases.Core.Data.Mappings;

internal class DbCaseCoOwnerConfiguration : IEntityTypeConfiguration<DbCaseCoOwner>
{
    /// <summary>
    /// Configures the entity type for <see cref="DbCaseCoOwner"/>.
    /// </summary>
    /// <param name="builder"></param>
    public void Configure(EntityTypeBuilder<DbCaseCoOwner> builder) {
        builder
            .ToTable("CaseCoOwner");
        builder
            .HasKey(x => new { x.UserId, x.CaseId });
        builder
            .HasOne<DbCase>()
            .WithMany(x => x.CoOwners)
            .HasForeignKey(x => x.CaseId)
            .OnDelete(DeleteBehavior.Cascade);
        ConfigureContactMeta(builder);
        builder
            .OwnsOneAudit(x => x.AddedBy, required: true);
    }

    private static void ConfigureContactMeta(EntityTypeBuilder<DbCaseCoOwner> builder, string prefix = "") {

        builder
            .Property(p => p.UserId)
            .HasColumnName($"{prefix}{nameof(ContactMeta.UserId)}")
            .HasMaxLength(TextSizePresets.S64);
        builder
            .Property(p => p.Reference)
            .HasColumnName($"{prefix}{nameof(ContactMeta.Reference)}")
            .HasMaxLength(TextSizePresets.M128);
        builder
            .Property(p => p.FirstName)
            .HasColumnName($"{prefix}{nameof(ContactMeta.FirstName)}")
            .HasMaxLength(TextSizePresets.M128);
        builder
            .Property(p => p.LastName)
            .HasColumnName($"{prefix}{nameof(ContactMeta.LastName)}")
            .HasMaxLength(TextSizePresets.M128);
        builder
            .Property(p => p.Tin)
            .HasColumnName($"{prefix}{nameof(ContactMeta.Tin)}")
            .HasMaxLength(TextSizePresets.S32);
        builder
            .Ignore(p => p.FullName);
    }
}
