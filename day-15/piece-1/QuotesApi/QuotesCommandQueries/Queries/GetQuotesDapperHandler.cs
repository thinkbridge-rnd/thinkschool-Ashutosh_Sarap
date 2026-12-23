using Dapper;
using MediatR;
using Microsoft.Data.SqlClient;
using QuotesApi.Models;

namespace QuotesApi.QuotesCommandQueries.Queries;

//Dapper version of GetQuotesHandler: the same two SQL statements EF Core generates, written by hand.
//EF Core applies the soft-delete filter automatically; here it must be written out in both statements.
public sealed class GetQuotesDapperHandler(IConfiguration configuration)
    : IRequestHandler<GetQuotesDapperQuery, PagedQuotesResponse>
{
    private const string CountSql = """
        SELECT COUNT(*)
        FROM [Quotes]
        WHERE [IsDeleted] = CAST(0 AS bit)
        """;

    //Content AS Text so Dapper can map the row onto QuoteReadModel's constructor (Id, Author, Text)
    private const string PageSql = """
        SELECT [Id], [Author], [Content] AS [Text]
        FROM [Quotes]
        WHERE [IsDeleted] = CAST(0 AS bit)
        ORDER BY [Id]
        OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY
        """;

    public async Task<PagedQuotesResponse> Handle(
        GetQuotesDapperQuery query,
        CancellationToken cancellationToken)
    {
        //Dapper opens and closes the connection around each call; ADO.NET pooling reuses the physical connection
        await using var connection = new SqlConnection(
            configuration.GetConnectionString("DefaultConnection"));
        
        var totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(CountSql, cancellationToken: cancellationToken));

        var items = await connection.QueryAsync<QuoteReadModel>(
            new CommandDefinition(
                PageSql,
                new { Offset = checked((query.Page - 1) * query.Size), query.Size },
                cancellationToken: cancellationToken));

        return new PagedQuotesResponse(items.AsList(), query.Page, query.Size, totalCount);
    }
}
