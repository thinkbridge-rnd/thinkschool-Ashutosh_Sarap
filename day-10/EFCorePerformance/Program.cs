using System.Diagnostics;
using EFCorePerformance.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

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

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));

using var host = builder.Build();

// DbContext is a scoped service, so create a scope before requesting it.
using var scope = host.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();


Console.WriteLine($"Can connect to database: {await db.Database.CanConnectAsync()}");

// 1. Normal tracking
long trackingMemoryBefore = GC.GetTotalAllocatedBytes();

var trackingWatch = Stopwatch.StartNew();

var trackingStudents = await db.Students.ToListAsync();

trackingWatch.Stop();

long trackingMemoryAfter = GC.GetTotalAllocatedBytes();

Console.WriteLine("NORMAL TRACKING");
Console.WriteLine($"Students Count: {trackingStudents.Count}");
Console.WriteLine($"Time: {trackingWatch.ElapsedMilliseconds} ms");
Console.WriteLine($"Memory: {(trackingMemoryAfter - trackingMemoryBefore)} bytes");
Console.WriteLine($"Tracked entities: {db.ChangeTracker.Entries().Count()}");


// 2. No tracking
db.ChangeTracker.Clear();

long noTrackingMemoryBefore = GC.GetTotalAllocatedBytes();

var noTrackingWatch = Stopwatch.StartNew();

var noTrackingStudents = await db.Students
    .AsNoTracking()
    .ToListAsync();

noTrackingWatch.Stop();

long noTrackingMemoryAfter = GC.GetTotalAllocatedBytes();

Console.WriteLine("\nNO TRACKING");
Console.WriteLine($"Students Count: {noTrackingStudents.Count}");
Console.WriteLine($"Time: {noTrackingWatch.ElapsedMilliseconds} ms");
Console.WriteLine($"Memory: {(noTrackingMemoryAfter - noTrackingMemoryBefore)} bytes");
Console.WriteLine($"Tracked entities: {db.ChangeTracker.Entries().Count()}");


//Performance comparison

Console.WriteLine("\n========== PERFORMANCE DIFFERENCE ==========");

Console.WriteLine(
    $"Time saved: {trackingWatch.ElapsedMilliseconds - noTrackingWatch.ElapsedMilliseconds} ms");

Console.WriteLine(
    $"Time improvement: {(trackingWatch.ElapsedMilliseconds - noTrackingWatch.ElapsedMilliseconds) * 100.0 / trackingWatch.ElapsedMilliseconds:F2}%");

double trackingMemory = (trackingMemoryAfter - trackingMemoryBefore);
double noTrackingMemory = (noTrackingMemoryAfter - noTrackingMemoryBefore);

Console.WriteLine($"Memory saved: {trackingMemory - noTrackingMemory:F2} bytes");

Console.WriteLine(
    $"Memory improvement: {(trackingMemory - noTrackingMemory) * 100.0 / trackingMemory}%");


//IDENTITY RESOLUTION DEMO


//Normal tracking — identity resolution ON
db.ChangeTracker.Clear();

var trackingStudentsIRdemo = await db.Students
    .Include(s => s.Department)
    .ToListAsync();

var department1 = trackingStudentsIRdemo[0].Department;
var department2 = trackingStudentsIRdemo[4].Department;

Console.WriteLine("\nTRACKING IDENTITY RESOLUTION");

Console.WriteLine(
    $"Same object instance: {ReferenceEquals(department1, department2)}");


//No tracking — identity resolution OFF
db.ChangeTracker.Clear();

var noTrackingStudentsIRdemo = await db.Students
    .AsNoTracking()
    .Include(s => s.Department)
    .ToListAsync();

var department3 = noTrackingStudentsIRdemo[0].Department;
var department4 = noTrackingStudentsIRdemo[4].Department;

Console.WriteLine("\nNO TRACKING IDENTITY RESOLUTION");

Console.WriteLine(
    $"Same object instance: {ReferenceEquals(department3, department4)}");


//No tracking — identity resolution ON
db.ChangeTracker.Clear();

var students = await db.Students
    .AsNoTrackingWithIdentityResolution()
    .Include(s => s.Department)
    .ToListAsync();

Console.WriteLine(
    $"Same object instance: {ReferenceEquals(students[0].Department, students[4].Department)}");
