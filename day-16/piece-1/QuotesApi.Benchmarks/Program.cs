using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.QuotesCommandQueries.Queries;

//Run with: dotnet run -c Release --project QuotesApi.Benchmarks
//1. Not measured: prove both handlers return the same data and print the SQL EF Core sends
await QuoteReadBenchmarks.VerifyAsync();

//2. Measured: BenchmarkDotNet does warm-up, many iterations and statistics in a separate process
BenchmarkRunner.Run<QuoteReadBenchmarks>(args: args);

//Calls the two handlers directly (no HTTP, no MediatR) so only data access is compared
[MemoryDiagnoser]
public class QuoteReadBenchmarks
{
    //Same database as QuotesApi/appsettings.json (DefaultConnection)
    private const string ConnectionString =
        "Server=(localdb)\\MSSQLLocalDB;Database=QuotesApi;Trusted_Connection=True;TrustServerCertificate=True;";

    private const int Page = 1;

    private DbContextOptions<AppDbContext> efOptions = null!;
    private GetQuotesDapperHandler dapperHandler = null!;

    [Params(10, 100)]
    public int Size { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        efOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        dapperHandler = new GetQuotesDapperHandler(CreateConfiguration());
    }

    [Benchmark(Baseline = true)]
    public async Task<PagedQuotesResponse> EfCore()
    {
        //A new DbContext per call, like the API's scoped DbContext per HTTP request
        await using var dbContext = new AppDbContext(efOptions);
        return await new GetQuotesHandler(dbContext)
            .Handle(new GetQuotesQuery(Page, Size), CancellationToken.None);
    }

    [Benchmark]
    public Task<PagedQuotesResponse> Dapper() =>
        dapperHandler.Handle(new GetQuotesDapperQuery(Page, Size), CancellationToken.None);

    public static async Task VerifyAsync()
    {
        //Log only the SQL commands EF Core executes
        var loggingOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString)
            .LogTo(Console.WriteLine, [DbLoggerCategory.Database.Command.Name], LogLevel.Information)
            .Options;
        var dapper = new GetQuotesDapperHandler(CreateConfiguration());

        //A first page, a full page, and a page past the end
        foreach (var (page, size) in new[] { (1, 10), (1, 100), (2, 100), (99, 100) })
        {
            await using var dbContext = new AppDbContext(loggingOptions);
            var ef = await new GetQuotesHandler(dbContext)
                .Handle(new GetQuotesQuery(page, size), CancellationToken.None);
            var dp = await dapper.Handle(new GetQuotesDapperQuery(page, size), CancellationToken.None);

            //Records compare by value; the item lists are compared element by element
            var same = ef.TotalCount == dp.TotalCount
                && ef.Page == dp.Page
                && ef.Size == dp.Size
                && ef.Items.SequenceEqual(dp.Items);

            Console.WriteLine(
                $"page={page} size={size}: EF {ef.Items.Count} items / total {ef.TotalCount}, " +
                $"Dapper {dp.Items.Count} items / total {dp.TotalCount} -> {(same ? "IDENTICAL" : "DIFFERENT")}");

            if (!same)
            {
                throw new InvalidOperationException("EF Core and Dapper returned different results.");
            }
        }
    }

    private static IConfiguration CreateConfiguration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString
            })
            .Build();
}
