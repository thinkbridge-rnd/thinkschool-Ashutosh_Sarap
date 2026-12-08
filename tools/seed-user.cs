#:package BCrypt.Net-Next@4.2.0
#:package Microsoft.Data.Sqlite@10.0.0

// Usage: dotnet run seed-user.cs -- <path-to-quotes.db> <email> <password>
using Microsoft.Data.Sqlite;

var (dbPath, email, password) = (args[0], args[1], args[2]);

using var connection = new SqliteConnection($"Data Source={dbPath}");
connection.Open();

var command = connection.CreateCommand();
command.CommandText = "INSERT INTO Users (Email, PasswordHash) VALUES ($email, $hash)";
command.Parameters.AddWithValue("$email", email);
command.Parameters.AddWithValue("$hash", BCrypt.Net.BCrypt.HashPassword(password));
command.ExecuteNonQuery();

Console.WriteLine($"Seeded user {email}");
