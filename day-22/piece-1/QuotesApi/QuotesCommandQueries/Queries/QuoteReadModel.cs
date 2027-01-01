namespace QuotesApi.QuotesCommandQueries.Queries;
    
//What a quote in the list looks like to API callers: only the three columns the response needs.
//OwnerId, IsDeleted and CreatedAt stay in the database.
public sealed record QuoteReadModel(int Id, string Author, string? Text);
