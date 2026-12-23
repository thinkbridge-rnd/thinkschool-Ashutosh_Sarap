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

/**
 * Body of GET /api/quotes/{id}: a bare object, not wrapped like the list.
 * Backend: QuotesApi/Models/QuoteDtos.cs
 *   public sealed record QuoteResponse(int Id, string Author, string? Text);
 *
 * It is a different C# record from QuoteReadModel but has the same three
 * fields today, so it reuses that shape. If the backend records ever
 * diverge, turn this alias into its own interface.
 */
export type QuoteResponse = QuoteReadModel;

/**
 * Body of POST /api/quotes. The owner is not sent: the backend reads it from the token.
 * Backend: QuotesApi/Models/QuoteDtos.cs, CreateQuoteRequest.
 */
export interface CreateQuoteRequest {
  author: string;
  text: string;
}

/** What the create page tells the list page when it navigates there after a 201. */
export interface CreatedQuoteInfo {
  createdQuoteId: number;
}

/** Backend: Quote.AuthorMaxLength and Quote.TextMaxLength in QuotesApi/Models/Quote.cs. */
export const AUTHOR_MAX_LENGTH = 100;
export const TEXT_MAX_LENGTH = 1000;
