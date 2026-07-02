using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CommentsApi;

public class CommentsDb(DbContextOptions<CommentsDb> options) : DbContext(options)
{
    public DbSet<Comment> Comments => Set<Comment>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // SQLite forgets these are UTC on the way back out. Without this fix the
        // timestamps leave the API without a trailing Z and browsers read them as local time.
        var utc = new ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var utcNullable = new ValueConverter<DateTime?, DateTime?>(
            v => v, v => v == null ? v : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc));

        b.Entity<Comment>(e =>
        {
            e.Property(c => c.AuthorName).HasMaxLength(CommentRules.MaxNameLength);
            e.Property(c => c.Content).HasMaxLength(CommentRules.MaxContentLength);
            e.Property(c => c.CreatedUtc).HasConversion(utc);
            e.Property(c => c.EditedUtc).HasConversion(utcNullable);
            e.HasOne<Comment>().WithMany().HasForeignKey(c => c.ParentId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.ParentId, c.CreatedUtc });
        });
    }
}
