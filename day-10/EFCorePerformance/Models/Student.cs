namespace EFCorePerformance.Models;

public class Student
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Age { get; set; }

    public string Email { get; set; } = string.Empty;

    // Foreign key to Department
    public int DepartmentId { get; set; }

    // Navigation property: each Student belongs to one Department.
    // "null!" tells the compiler that EF Core fills this in when the department is loaded.
    public Department Department { get; set; } = null!;
}
