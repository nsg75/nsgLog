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
            e.HasIndex(l => l.FileSha256);
            e.HasIndex(l => new { l.Status, l.RecordedAt });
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
            e.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.ComparisonId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ComparisonItem>(e =>
        {
            // A log that is deleted leaves the comparisons it was in.
            e.HasOne(i => i.Log).WithMany().HasForeignKey(i => i.LogId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
