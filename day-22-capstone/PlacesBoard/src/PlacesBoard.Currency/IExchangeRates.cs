namespace PlacesBoard.Currency;

public interface IExchangeRates
{
    Task<decimal?> GetRateFromInrAsync(string currency, CancellationToken ct);
}
