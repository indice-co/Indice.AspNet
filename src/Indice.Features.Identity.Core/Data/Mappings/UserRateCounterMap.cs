using Indice.Configuration;
using Indice.Features.Identity.Core.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Indice.Features.Identity.Core.Data.Mappings;

/// <summary>Entity Framework mapping for type <see cref="UserRateCounter"/>.</summary>
/// <typeparam name="TUser">The type of user.</typeparam>
internal class UserRateCounterMap<TUser> : IEntityTypeConfiguration<UserRateCounter> where TUser : User
{
    /// <summary>Configure Entity Framework mapping for type <see cref="UserRateCounter"/>.</summary>
    /// <param name="builder"></param>
    public void Configure(EntityTypeBuilder<UserRateCounter> builder) {
        builder.ToTable(nameof(UserRateCounter), "auth");

        // UserId is nullable, so it cannot be part of the primary key. The clustered index stays on (UserId, ActionName), which is how counters are looked up.
        builder.HasKey(x => x.Id)
               .HasAnnotation("SqlServer:Clustered", false);

        builder.Property(x => x.Id)
               .ValueGeneratedOnAdd();

        builder.Property(x => x.UserId)
               .IsRequired(false);

        builder.Property(x => x.ActionName)
               .IsRequired()
               .HasMaxLength(TextSizePresets.M256);

        builder.Property(x => x.Count)
               .IsRequired();

        builder.Property(x => x.ResetDate)
               .IsRequired();

        builder.Property(x => x.LastUpdate)
               .IsRequired();

        builder.Property<byte[]>("RowVersion")
               .IsRowVersion();

        // Null user ids must be treated as equal, so anonymous counters stay unique per action name.
        // SQL Server: no "[UserId] IS NOT NULL" filter. PostgreSQL 15+: NULLS NOT DISTINCT.
        builder.HasIndex(x => new { x.UserId, x.ActionName })
               .IsUnique()
               .HasFilter(null)
               .HasAnnotation("SqlServer:Clustered", true)
               .HasAnnotation("Npgsql:NullsDistinct", false);

        builder.HasIndex(x => x.ResetDate);

        builder.HasOne<TUser>()
               .WithMany()
               .HasForeignKey(x => x.UserId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Cascade);
    }
}
