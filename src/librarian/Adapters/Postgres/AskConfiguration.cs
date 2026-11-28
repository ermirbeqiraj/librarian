using Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Adapters.Postgres;

public sealed class AskConfiguration : IEntityTypeConfiguration<Ask>
{
    public void Configure(EntityTypeBuilder<Ask> builder)
    {
        builder.ToTable("asks");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id");
        builder.Property(a => a.Question).HasColumnName("question");
        builder.Property(a => a.RefinedJson).HasColumnName("refined_queries").HasColumnType("jsonb");
        builder.Property(a => a.Status).HasColumnName("status");
        builder.Property(a => a.ResultJson).HasColumnName("result").HasColumnType("jsonb");
        builder.Property(a => a.Error).HasColumnName("error");
        builder.Property(a => a.CreatedAt).HasColumnName("created_at");
        builder.Property(a => a.CompletedAt).HasColumnName("completed_at");
    }
}

