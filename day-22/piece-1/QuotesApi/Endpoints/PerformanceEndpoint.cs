using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Diagnostics;

namespace QuotesApi.Endpoints;

public static class PerformanceEndpoint
{
    public static WebApplication MapPerformanceEndpoints(this WebApplication app)
    {
        var performanceGroup = app.MapGroup("/api/performance");

        performanceGroup.MapGet("/slow-authors", GetSlowAuthorsAsync);
        performanceGroup.MapGet("/slow-authors-fix", GetSlowAuthorsAsyncFix);

        //Created once, so it counts from startup
        var cacheStats = new CacheStatsListener();
        performanceGroup.MapGet("/cache-stats", () => cacheStats.GetStats());

        return app;
    }

    //Fetch all authors and their auotes in a way that causes N+1 queries
    private static async Task<IResult> GetSlowAuthorsAsync(AppDbContext db)
    {
        // Query 1: Fetch all authors
        var authorsQuery = db.Quotes
                            .Select(q => q.Author)
                            .Distinct();

                        Console.WriteLine("=== AUTHORS QUERY ===");
                        Console.WriteLine(authorsQuery.ToQueryString());

                        var authors = await authorsQuery.ToListAsync();

        // Query N: For each author, fetch their quotes
        var result = new List<object>();

        foreach (var author in authors)
        {
            var quotesQuery = db.Quotes
                .Where(q => q.Author == author)
                .Select(q => q.Content);

            Console.WriteLine($"=== QUOTES QUERY FOR {author} ===");
            Console.WriteLine(quotesQuery.ToQueryString());

            var quotes = await quotesQuery.ToListAsync();

            result.Add(new { Author = author, Quotes = quotes });
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> GetSlowAuthorsAsyncFix(AppDbContext db)
    {
        // Query 1: Fetch all authors
        var authorsAndQuotes = db.Quotes
            .GroupBy(q => q.Author)
            .Select(g => new { Author = g.Key, Quotes = g.Select(q => q.Content).ToList() });

        Console.WriteLine("=== AUTHORS AND QUOTES QUERY ===");
        Console.WriteLine(authorsAndQuotes.ToQueryString());
        var result = await authorsAndQuotes.ToListAsync();


        return Results.Ok(result);
    }
    
}