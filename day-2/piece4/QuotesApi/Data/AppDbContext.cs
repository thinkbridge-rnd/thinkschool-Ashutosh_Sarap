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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        //Soft-deleted quotes are hidden from every query
        modelBuilder.Entity<Quote>().HasQueryFilter(q => !q.IsDeleted);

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
    }
}
