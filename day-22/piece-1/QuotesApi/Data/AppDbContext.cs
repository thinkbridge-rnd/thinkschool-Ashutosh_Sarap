using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

namespace QuotesApi.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes { get; set; }

    public DbSet<Collection> Collections { get; set; }

    public DbSet<User> Users { get; set; }

    public DbSet<RefreshToken> RefreshTokens { get; set; }

    public DbSet<ProcessedMessage> ProcessedMessages { get; set; }

    public DbSet<OutboxMessage> OutboxMessages { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefreshToken>(token =>
        {
            token.HasKey(t => t.Id);

            //Hex SHA-256 is always 64 characters
            token.Property(t => t.Token)
                .IsRequired()
                .HasMaxLength(64);
            token.HasIndex(t => t.Token).IsUnique();

            token.Property(t => t.ReplacedByToken).HasMaxLength(64);
            token.HasIndex(t => t.FamilyId);

            //UPDATE ... WHERE RevokedAt IS NULL: if a concurrent request already rotated
            //the token, the save fails instead of creating a second replacement
            token.Property(t => t.RevokedAt).IsConcurrencyToken();

            token.HasOne<User>()
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        //Soft-deleted quotes are hidden from every query
        modelBuilder.Entity<Quote>().HasQueryFilter(q => !q.IsDeleted);
        modelBuilder.Entity<Quote>().Property(q => q.OwnerId)
            .IsRequired()
            .HasMaxLength(100);

        modelBuilder.Entity<Quote>(q =>
        {
            q.Property(q => q.Author)
                .HasMaxLength(100)
                .IsRequired();
                
        });

        modelBuilder.Entity<Collection>(collection =>
        {
            collection.HasKey(c => c.Id);

            collection.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(Collection.NameMaxLength);

            collection.Property(c => c.OwnerId)
                .IsRequired()
                .HasMaxLength(100);

            collection.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("CollectionItems");
                item.WithOwner().HasForeignKey("CollectionId");
                item.HasKey("CollectionId", nameof(CollectionItem.QuoteId));
                item.Property(i => i.QuoteId).ValueGeneratedNever();
                item.Property(i => i.AddedAt).IsRequired();
            });

            //EF Core reads and writes the private _items field; callers only see a read-only view
            collection.Navigation(c => c.Items)
                .UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<ProcessedMessage>(message =>
        {
            message.HasKey(m => m.Id);

            message.Property(m => m.SubscriptionName)
                .IsRequired()
                .HasMaxLength(ProcessedMessage.SubscriptionNameMaxLength);

            //The guard against concurrent duplicates (see MessageDeduplicationService)
            message.HasIndex(m => new { m.SubscriptionName, m.MessageId }).IsUnique();
        });

        modelBuilder.Entity<OutboxMessage>(message =>
        {
            message.HasKey(m => m.Id);
            message.Property(m => m.Id).ValueGeneratedNever();

            message.Property(m => m.EventType)
                .IsRequired()
                .HasMaxLength(OutboxMessage.EventTypeMaxLength);

            message.Property(m => m.Payload).IsRequired();

            //Only pending rows are in the index, so it stays small as processed rows pile up
            message.HasIndex(m => m.CreatedAt)
                .HasFilter("[ProcessedAt] IS NULL");
        });

        modelBuilder.Entity<User>().HasData(
            new User
            {
                Id = 3,
                Email = "usera@example.com",
                PasswordHash = "$2a$11$2NIwJaYRxUvNyxqTSgIFPOvw8fx4TzGaOD96saRzwqGlst8q3Z0s6"
            },
            new User
            {
                Id = 4,
                Email = "userb@example.com",
                PasswordHash = "$2a$11$2NIwJaYRxUvNyxqTSgIFPOvw8fx4TzGaOD96saRzwqGlst8q3Z0s6"
            }
        );

        
    }
}
