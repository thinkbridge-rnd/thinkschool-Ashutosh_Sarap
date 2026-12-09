using System;
using System.Collections.Generic;

Console.WriteLine("Hello, World!");
string password = "ChangeMe123!";
string passwordHash = BCrypt.Net.BCrypt.HashPassword(password);
Console.WriteLine($"PasswordHash: {passwordHash}");