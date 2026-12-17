using System.Diagnostics;
using EFCorePerformance.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using EFCorePerformance.Queries;
using EFCorePerformance.Models;


// The host loads appsettings.json automatically and sets up dependency injection.
// ContentRootPath points to the build output folder, where appsettings.json is copied.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

var config = (IConfigurationRoot)builder.Configuration;

var connectionString = 
    "Data Source=LAPTOP-G66F3GBR;" +
    "Initial Catalog=EFCorePerformanceDb;" +
    "Integrated Security=True;" +
    "Encrypt=True;" +
    "TrustServerCertificate=True;"+
    "Connect Timeout=60;";
Console.WriteLine($"Connection String: {connectionString}");

builder.Services.AddDbContext<AppDbContext>(options => {
    options.UseSqlServer(connectionString);
    options.LogTo(Console.WriteLine, Microsoft.Extensions.Logging.LogLevel.Information);
});

builder.Services.AddScoped<TrackingQueryExperiment>();
builder.Services.AddScoped<QueryTranslationProjection>();

using var host = builder.Build();

// DbContext is a scoped service, so create a scope before requesting it.
using var scope = host.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();


Console.WriteLine($"Can connect to database: {await db.Database.CanConnectAsync()}");


//Day 10 task 1 demonstrating the difference between tracking and no tracking queries
// var experiment = scope.ServiceProvider.GetRequiredService<TrackingQueryExperiment>();
// await experiment.Run();

//Day 10 task 2 demonstrating projection and the difference between client-side and server-side evaluation

var studentQueries = scope.ServiceProvider.GetRequiredService<QueryTranslationProjection>();

//Projection
// var query = studentQueries.GetAllStudents();
// Console.WriteLine(query.ToQueryString());
// var students = await query.ToListAsync();

// var nameAndageQuery = studentQueries.GetStudentsNameAndAge();
// Console.WriteLine(nameAndageQuery.ToQueryString());
// var studentsNameAndAge = await nameAndageQuery.ToListAsync();

//Client-side evaluation and server-side evaluation
var studentsClientSide = await studentQueries.GetStudentsClientSide();
var studentsServerSide = await studentQueries.GetStudentsServerSide();
