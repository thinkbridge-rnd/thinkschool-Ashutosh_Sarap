using Microsoft.EntityFrameworkCore;
using EFCorePerformance.Data;
using EFCorePerformance.Models;
using System.Diagnostics;

namespace EFCorePerformance.Queries;

public class QueryTranslationProjection
{
    private readonly AppDbContext db;

    public QueryTranslationProjection(AppDbContext db)
    {
        this.db = db;
    }

    public  IQueryable<Student> GetAllStudents()
    {
        return db.Students;
    }

    public IQueryable<StudentDto> GetStudentsNameAndAge()
    {
        return db.Students
            .Select(s => new StudentDto
            {
                Name = s.Name,
                Age = s.Age,
            }); 
    }

// Demonstrates the difference between client-side and server-side evaluation

//Here the query is executed on the client side, which means that all the data is loaded into memory and then filtered. 
// This can be inefficient if there are a lot of records in the database.
    public async Task<List<Student>> GetStudentsClientSide()
    {

        var query = db.Students;
        Console.WriteLine("CLIENT-SIDE SQL:");
        Console.WriteLine(query.ToQueryString());

        var students = await query.ToListAsync();

        return students
            .Where(s => s.Age >= 18)
            .ToList();
    }

//Fix : Use server-side evaluation
//Here the query is executed on the server side, which means that only the filtered data is loaded into memory.
    public async Task<List<Student>> GetStudentsServerSide()
    {
        var query = db.Students
        .Where(s => s.Age >= 18);

        Console.WriteLine("SERVER-SIDE SQL:");
        Console.WriteLine(query.ToQueryString());

        return await query.ToListAsync();
    }
}