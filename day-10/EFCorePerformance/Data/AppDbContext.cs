using EFCorePerformance.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCorePerformance.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Student> Students { get; set; }

    public DbSet<Department> Departments { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // An int property named "Id" becomes an identity primary key by convention.

        modelBuilder.Entity<Department>(department =>
        {
            department.Property(d => d.Name).IsRequired().HasMaxLength(100);
        });

        modelBuilder.Entity<Student>(student =>
        {
            student.Property(s => s.Name).IsRequired().HasMaxLength(100);
            student.Property(s => s.Email).IsRequired().HasMaxLength(150);

            // One Department has many Students
            student.HasOne(s => s.Department)
                .WithMany(d => d.Students)
                .HasForeignKey(s => s.DepartmentId);
        });
    }
}
