namespace QuotesApi.Models;

//Raised when an operation would violate a domain invariant
public class DomainException(string message) : Exception(message);

//Raised when an aggregate is asked to act on a member it does not contain
public sealed class DomainNotFoundException(string message) : DomainException(message);
