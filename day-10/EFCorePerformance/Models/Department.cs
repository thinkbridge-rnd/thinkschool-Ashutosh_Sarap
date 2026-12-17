namespace EFCorePerformance.Models;

public class Department
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    // Navigation property: one Department has many Students
    public ICollection<Student> Students { get; set; } = new List<Student>();
}
