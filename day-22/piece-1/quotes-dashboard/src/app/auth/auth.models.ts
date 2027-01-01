/**
 * Body of POST /api/auth/login.
 * Backend: QuotesApi/Models/AuthDtos.cs, LoginRequest.
 */
export interface LoginRequest {
  email: string;
  password: string;
}

/**
 * Backend: QuotesApi/Models/AuthDtos.cs, LoginResponse. The names are snake_case because
 * the C# record sets them with [JsonPropertyName]. Both lifetimes are in seconds.
 */
export interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
  refresh_token_expires_in: number;
}
