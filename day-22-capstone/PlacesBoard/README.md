# PlacesBoard

A shared board where users add travel places with an average budget, shown in INR, USD and EUR.

## Structure

```
PlacesBoard/
  docs/
    design.md
  src/
    PlacesBoard.Api/
      Endpoints/
    PlacesBoard.Places/
      Domain/
      Application/
      Infrastructure/
    PlacesBoard.Currency/
      IExchangeRates.cs
      Application/
      Infrastructure/
    PlacesBoard.Users/
  tests/
    PlacesBoard.Places.Tests/
  .gitignore
  PlacesBoard.slnx
  README.md
```

## Rule

Domain never uses anything from Application or Infrastructure.
