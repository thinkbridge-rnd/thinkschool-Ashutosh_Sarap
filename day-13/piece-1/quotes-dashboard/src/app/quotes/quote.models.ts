/**
 * These interfaces mirror the backend DTOs exactly (ASP.NET Core serializes
 * PascalCase C# properties as camelCase JSON).
 *
 * Backend: QuotesApi/QuotesCommandQueries/Queries/QuoteReadModel.cs
 *   public sealed record QuoteReadModel(int Id, string Author, string? Text);
 *
 * Note: the field is `text`, not `content`. The database column/entity property
 * is `Content`, but the read model renames it to `Text`.
 */
export interface QuoteReadModel {
  id: number;
  author: string;
  /** Nullable in the backend (string?), so the UI must handle null. */
  text: string | null;
}

/**
 * Backend: QuotesApi/Models/QuoteDtos.cs
 *   public sealed record PagedQuotesResponse(
 *       IReadOnlyList<QuoteReadModel> Items, int Page, int Size, int TotalCount);
 *
 * There is no `totalPages` field; the UI computes it from totalCount and size.
 */
export interface PagedQuotesResponse {
  items: QuoteReadModel[];
  page: number;
  size: number;
  totalCount: number;
}
