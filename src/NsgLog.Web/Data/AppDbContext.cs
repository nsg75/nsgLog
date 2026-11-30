using Microsoft.EntityFrameworkCore;

namespace NsgLog.Web.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<LogEntry> Logs => Set<LogEntry>();
    public DbSet<LogChannel> Channels => Set<LogChannel>();
    public DbSet<Comparison> Comparisons => Set<Comparison>();
    public DbSet<ComparisonItem> ComparisonItems => Set<ComparisonItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.UserName).IsUnique();
            e.HasIndex(u => u.ExternalSubject);
        });
        b.Entity<UserSession>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.IdentitySessionId);
            e.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LogEntry>(e =>
        {
            e.ToTable("Logs");
            e.HasIndex(l => l.PublicId).IsUnique();
            e.HasIndex(l => new { l.OwnerId, l.FileSha256 });
            e.HasIndex(l => new { l.OwnerId, l.Status, l.RecordedAt });
            e.HasIndex(l => new { l.Visibility, l.Status });
            e.HasOne(l => l.Owner).WithMany().HasForeignKey(l => l.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(l => l.Channels).WithOne().HasForeignKey(c => c.LogId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LogChannel>(e =>
        {
            e.ToTable("Channels");
            e.HasIndex(c => new { c.LogId, c.Index }).IsUnique();
        });
        b.Entity<Comparison>(e =>
        {
            e.HasIndex(c => c.PublicId).IsUnique();
            e.HasIndex(c => c.OwnerId);
            e.HasOne(c => c.Owner).WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.ComparisonId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ComparisonItem>(e =>
        {
            // A log that is deleted leaves the comparisons it was in.
            e.HasOne(i => i.Log).WithMany().HasForeignKey(i => i.LogId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>Keeps the column IsPublic of version 0.x in step with the visibility (older databases still have it, as NOT NULL).</summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            if (entry.Entity is LogEntry log) log.IsPublic = log.Visibility == Visibility.Public;
            if (entry.Entity is Comparison comparison) comparison.IsPublic = comparison.Visibility == Visibility.Public;
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
