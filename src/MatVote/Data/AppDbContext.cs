using MatVote.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MatVote.Data;

/// <summary>
/// The database (PostgreSQL). Tables are PascalCase and singular, the key is always <c>Id</c> (BIGINT), every record has CreateDate, CreateUserId, UpdateDate and UpdateUserId
/// (filled in <see cref="SaveChangesAsync(bool, CancellationToken)"/>), and a record with an <c>UpdateState</c> is deleted softly (0 = deleted, 1 = created, 2 = updated).
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, CurrentUser? current = null) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    public DbSet<Poll> Polls => Set<Poll>();

    public DbSet<Question> Questions => Set<Question>();

    public DbSet<QuestionOption> Options => Set<QuestionOption>();

    public DbSet<Ballot> Ballots => Set<Ballot>();

    public DbSet<Answer> Answers => Set<Answer>();

    public DbSet<Draw> Draws => Set<Draw>();

    public DbSet<DrawWinner> DrawWinners => Set<DrawWinner>();

    public DbSet<VoterRoll> VoterRolls => Set<VoterRoll>();

    public DbSet<PollImage> PollImages => Set<PollImage>();

    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("User");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.Property(x => x.Language).HasMaxLength(5);
            e.Property(x => x.Theme).HasMaxLength(10);
            e.Property(x => x.Scheme).HasMaxLength(10);
            e.Property(x => x.ExternalSubject).HasMaxLength(200);
            e.HasIndex(x => x.ExternalSubject).IsUnique().HasFilter("\"ExternalSubject\" IS NOT NULL");
            e.HasQueryFilter(x => x.UpdateState != SoftEntity.Deleted);
        });

        b.Entity<UserSession>(e =>
        {
            e.ToTable("UserSession");
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.UserAgent).HasMaxLength(300);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.IdentitySessionId).HasMaxLength(200);
            e.HasIndex(x => x.IdentitySessionId);
        });

        b.Entity<Poll>(e =>
        {
            e.ToTable("Poll");
            e.HasIndex(x => x.OwnerId);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.HasQueryFilter(x => x.UpdateState != SoftEntity.Deleted);
        });

        b.Entity<Question>(e =>
        {
            e.ToTable("Question");
            e.HasIndex(x => new { x.PollId, x.Position });
            e.HasOne(x => x.Poll).WithMany(x => x.Questions).HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Text).HasMaxLength(300);
            e.Property(x => x.Description).HasMaxLength(1000);
        });

        b.Entity<QuestionOption>(e =>
        {
            e.ToTable("QuestionOption");
            e.HasIndex(x => new { x.QuestionId, x.Position });
            e.HasOne(x => x.Question).WithMany(x => x.Options).HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Text).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(500);
        });

        b.Entity<Ballot>(e =>
        {
            e.ToTable("Ballot");
            e.HasIndex(x => x.PollId);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.VoterName).HasMaxLength(120);
            e.HasQueryFilter(x => x.UpdateState != SoftEntity.Deleted);
        });

        b.Entity<Answer>(e =>
        {
            e.ToTable("Answer");
            e.HasIndex(x => x.BallotId);
            e.HasIndex(x => new { x.QuestionId, x.OptionId });
            e.HasOne(x => x.Ballot).WithMany(x => x.Answers).HasForeignKey(x => x.BallotId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Option).WithMany().HasForeignKey(x => x.OptionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Text).HasMaxLength(2000);
        });

        b.Entity<Draw>(e =>
        {
            e.ToTable("Draw");
            e.HasIndex(x => x.QuestionId);
            e.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DrawWinner>(e =>
        {
            e.ToTable("DrawWinner");
            e.HasIndex(x => x.DrawId);
            e.HasOne(x => x.Draw).WithMany(x => x.Winners).HasForeignKey(x => x.DrawId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Label).HasMaxLength(200);
        });

        b.Entity<PollImage>(e =>
        {
            e.ToTable("PollImage");
            e.HasIndex(x => x.PollId).IsUnique();
            e.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.ContentType).HasMaxLength(32);
        });

        b.Entity<VoterRoll>(e =>
        {
            e.ToTable("VoterRoll");
            e.HasIndex(x => x.PollId).IsUnique();
            e.HasOne(x => x.Poll).WithMany().HasForeignKey(x => x.PollId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Names).HasColumnType("text[]");
        });

        b.Entity<SystemSetting>(e =>
        {
            e.ToTable("SystemSetting");
            e.Property(x => x.PublicUrl).HasMaxLength(300);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Fills the audit columns, and turns the delete of a soft record into UpdateState 0.</summary>
    private void Stamp()
    {
        var now = DateTime.UtcNow;
        var user = current?.Id;
        foreach (var entry in ChangeTracker.Entries<Entity>().ToList())
        {
            var entity = entry.Entity;
            if (entry.State == EntityState.Deleted && entity is SoftEntity soft)
            {
                entry.State = EntityState.Modified;
                soft.UpdateState = SoftEntity.Deleted;
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    if (entity.CreateDate == default)
                    {
                        entity.CreateDate = now;
                    }

                    entity.CreateUserId ??= user;
                    entity.UpdateDate = now;
                    entity.UpdateUserId = user ?? entity.CreateUserId;
                    break;
                case EntityState.Modified:
                    entity.UpdateDate = now;
                    entity.UpdateUserId = user ?? entity.UpdateUserId;
                    if (entity is SoftEntity { UpdateState: not SoftEntity.Deleted } updated)
                    {
                        updated.UpdateState = SoftEntity.Updated;
                    }

                    break;
            }
        }
    }
}

/// <summary>For <c>dotnet ef migrations add</c>: no database is needed to create a migration.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=matvote;Username=matvote;Password=matvote").Options);
}
