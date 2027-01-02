using QuotesApi.Models;
using QuotesApi.Tests.Fakes;

namespace QuotesApi.Tests.Domain;

public class CollectionTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2001, 2, 3, 4, 5, 6, TimeSpan.Zero);

        private static readonly DateTimeOffset FixedNow1 =
        new(2006, 2, 5, 4, 5, 7, TimeSpan.Zero);

    private readonly FakeClock _clock = new(FixedNow);

    private static Collection NewCollection() => new("Favourites", "owner-1");

    [Theory]
    [InlineData("abc")]
    [InlineData("My favourite quotes")]
    [InlineData("  Trimmed name  ")]
    public void Constructor_WithValidName_CreatesEmptyCollection(string name)
    {
        var collection = new Collection(name, "owner-1");

        Assert.Equal(name.Trim(), collection.Name);
        Assert.Equal("owner-1", collection.OwnerId);
        Assert.Empty(collection.Items);
    }

    [Fact]
    public void Constructor_WithNameOfExactlyMaxLength_Succeeds()
    {
        var name = new string('a', Collection.NameMaxLength);

        var collection = new Collection(name, "owner-1");

        Assert.Equal(name, collection.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("  ab  ")]
    public void Constructor_WithNameTooShortOrEmpty_Throws(string? name)
    {
        Assert.Throws<DomainException>(() => new Collection(name!, "owner-1"));
    }

    [Fact]
    public void Constructor_WithNameTooLong_Throws()
    {
        var name = new string('a', Collection.NameMaxLength + 1);

        Assert.Throws<DomainException>(() => new Collection(name, "owner-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithoutOwner_Throws(string ownerId)
    {
        Assert.Throws<DomainException>(() => new Collection("Favourites", ownerId));
    }

    [Fact]
    public void AddItem_StampsItemWithInjectedClockTime()
    {
        var collection = NewCollection();

        collection.AddItem(42, _clock);

        //A date in 2001 can only come from the fake clock, never from the system time
        var item = Assert.Single(collection.Items);
        Assert.Equal(42, item.QuoteId);
        Assert.Equal(FixedNow.UtcDateTime, item.AddedAt);
        Assert.Equal(DateTimeKind.Utc, item.AddedAt.Kind);
    }

    [Fact]
    public void AddItem_UsesClockTimeAtMomentOfEachAdd()
    {
        var collection = NewCollection();

        collection.AddItem(1, _clock);
        _clock.Advance(TimeSpan.FromMinutes(5));
        collection.AddItem(2, _clock);

        Assert.Equal(FixedNow.UtcDateTime,
            collection.Items.Single(i => i.QuoteId == 1).AddedAt);
        Assert.Equal(FixedNow.AddMinutes(5).UtcDateTime,
            collection.Items.Single(i => i.QuoteId == 2).AddedAt);
    }

    [Fact]
    public void AddItem_WithDuplicateQuoteId_Throws()
    {
        var collection = NewCollection();
        collection.AddItem(7, _clock);

        var ex = Assert.Throws<DomainException>(() => collection.AddItem(7, _clock));

        Assert.Contains("already", ex.Message);
        Assert.Single(collection.Items);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AddItem_WithNonPositiveQuoteId_Throws(int quoteId)
    {
        var collection = NewCollection();

        Assert.Throws<DomainException>(() => collection.AddItem(quoteId, _clock));
    }

    [Fact]
    public void AddItem_AllowsExactlyFiftyItems()
    {
        var collection = NewCollection();

        for (var quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
        {
            collection.AddItem(quoteId, _clock);
        }

        Assert.Equal(50, collection.Items.Count);
    }

    [Fact]
    public void AddItem_BeyondFiftyItems_Throws()
    {
        var collection = NewCollection();
        for (var quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
        {
            collection.AddItem(quoteId, _clock);
        }

        Assert.Throws<DomainException>(() => collection.AddItem(51, _clock));
        Assert.Equal(50, collection.Items.Count);
    }

    [Fact]
    public void RemoveItem_RemovesExistingItem()
    {
        var collection = NewCollection();
        collection.AddItem(1, _clock);
        collection.AddItem(2, _clock);

        collection.RemoveItem(1);

        var remaining = Assert.Single(collection.Items);
        Assert.Equal(2, remaining.QuoteId);
    }

    [Fact]
    public void RemoveItem_FreesCapacityAtLimit()
    {
        var collection = NewCollection();
        for (var quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
        {
            collection.AddItem(quoteId, _clock);
        }

        collection.RemoveItem(10);
        collection.AddItem(100, _clock);

        Assert.Equal(50, collection.Items.Count);
    }

    [Fact]
    public void RemoveItem_WhenQuoteNotInCollection_ThrowsNotFound()
    {
        var collection = NewCollection();
        collection.AddItem(1, _clock);

        Assert.Throws<DomainNotFoundException>(() => collection.RemoveItem(99));
        Assert.Single(collection.Items);
    }

    [Fact]
    public void Items_CannotBeModifiedFromOutside()
    {
        var collection = NewCollection();
        collection.AddItem(1, _clock);

        Assert.False(collection.Items is List<CollectionItem>);
        var asCollection = Assert.IsAssignableFrom<ICollection<CollectionItem>>(collection.Items);
        Assert.True(asCollection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => asCollection.Clear());
    }
}
