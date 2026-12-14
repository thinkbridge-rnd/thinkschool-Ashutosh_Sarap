using FluentAssertions;
using QuotesApi.InterfaceImplementation;
using QuotesApi.Models;

namespace Tests.Domain;

public sealed class CollectionTests
{
    [Fact]
    public void EmptyName_Throws()
    {
        Action act = () => new Collection(string.Empty, "owner-1");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void NameLongerThan80Characters_Throws()
    {
        Action act = () => new Collection(new string('a', 81), "owner-1");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Adding51stItem_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");
        var clock = new SystemClock();
        for (var quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
            collection.AddItem(quoteId, clock);
        Action act = () => collection.AddItem(51, clock);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void AddingDuplicateQuoteId_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");
        var clock = new SystemClock();
        collection.AddItem(1, clock);
        Action act = () => collection.AddItem(1, clock);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void RemovingNonexistentItem_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");
        Action act = () => collection.RemoveItem(1);

        act.Should().Throw<DomainNotFoundException>();
    }

    [Fact]
    public void AddingThenRemovingItem_LeavesCollectionEmpty()
    {
        var collection = new Collection("Favourites", "owner-1");
        collection.AddItem(1, new SystemClock());

        collection.RemoveItem(1);

        collection.Items.Should().BeEmpty();
    }
}
