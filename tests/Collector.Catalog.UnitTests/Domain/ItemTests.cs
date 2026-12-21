using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.UnitTests.Domain;

public sealed class ItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly Category Posters = new(Guid.NewGuid(), "posters", "Posters", reviewPriceCeiling: 2_000m);

    private static Item Submit(
        decimal price = 120m,
        string title = "Poster Star Wars dédicacé",
        string description = "Poster original de 1977 dédicacé par l'acteur, très bon état général.") =>
        Item.Submit("seller-1", "alice", Posters, title, description, price, 8.50m, ["https://img.test/1.jpg"], Now);

    // --- US-03 : contrôle automatique ---

    [Fact]
    public void Compliant_item_is_published_automatically()
    {
        var item = Submit();

        Assert.Equal(ItemStatus.Published, item.Status);
        Assert.Equal(Now, item.PublishedAt);
        Assert.Null(item.RejectionReason);
    }

    [Fact]
    public void Item_with_contact_information_is_rejected()
    {
        var item = Submit(description: "Poster en très bon état, contactez-moi au 06 12 34 56 78 pour négocier.");

        Assert.Equal(ItemStatus.Rejected, item.Status);
        Assert.Equal(ItemRules.RejectionContactInfo, item.RejectionReason);
        Assert.Null(item.PublishedAt);
    }

    [Fact]
    public void Contact_information_in_title_is_also_rejected()
    {
        var item = Submit(title: "Poster - jean@mail.fr");

        Assert.Equal(ItemStatus.Rejected, item.Status);
    }

    [Fact]
    public void Obfuscated_contact_information_requires_manual_review_instead_of_rejection()
    {
        // Heuristique (R-02) : un humain tranche, un faux positif ne bloque pas le vendeur
        var item = Submit(description: "Poster en très bon état, écrivez à jean.dupont arobase gmail point com");

        Assert.Equal(ItemStatus.ManualReview, item.Status);
        Assert.Null(item.RejectionReason);
        Assert.Null(item.PublishedAt);
    }

    [Fact]
    public void Price_above_category_ceiling_requires_manual_review()
    {
        var item = Submit(price: 15_000m);

        Assert.Equal(ItemStatus.ManualReview, item.Status);
        Assert.Null(item.PublishedAt);
    }

    [Fact]
    public void Price_equal_to_ceiling_is_published()
    {
        Assert.Equal(ItemStatus.Published, Submit(price: 2_000m).Status);
    }

    [Fact]
    public void Seller_net_amount_is_exposed_on_the_item()
    {
        Assert.Equal(114.00m, Submit(price: 120m).SellerNetAmount);
    }

    // --- US-04 : changement de prix ---

    [Fact]
    public void Changing_the_price_records_history_and_produces_an_event()
    {
        var item = Submit(price: 120m);
        var later = Now.AddHours(1);

        var result = item.ChangePrice(95m, Posters, later);

        Assert.Equal(PriceChangeOutcome.Changed, result.Outcome);
        Assert.Equal(95m, item.Price);
        var change = Assert.Single(item.PriceHistory);
        Assert.Equal((120m, 95m, later), (change.OldPrice, change.NewPrice, change.ChangedAt));
        Assert.NotNull(result.Event);
        Assert.Equal((item.Id, "seller-1", item.Title, 120m, 95m, "EUR", later),
            (result.Event.ItemId, result.Event.SellerId, result.Event.Title, result.Event.OldPrice, result.Event.NewPrice,
             result.Event.Currency, result.Event.ChangedAt));
    }

    [Fact]
    public void Same_price_is_not_a_change()
    {
        var item = Submit(price: 120m);

        var result = item.ChangePrice(120m, Posters, Now);

        Assert.Equal(PriceChangeOutcome.Unchanged, result.Outcome);
        Assert.Null(result.Event);
        Assert.Empty(item.PriceHistory);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("50000.01")]
    [InlineData("12.345")]
    public void Invalid_new_price_is_refused(string newPrice)
    {
        var item = Submit(price: 120m);

        var result = item.ChangePrice(decimal.Parse(newPrice, System.Globalization.CultureInfo.InvariantCulture), Posters, Now);

        Assert.Equal(PriceChangeOutcome.InvalidPrice, result.Outcome);
        Assert.Equal(120m, item.Price);
    }

    [Fact]
    public void Price_of_a_rejected_item_cannot_be_changed()
    {
        var item = Submit(description: "Poster en très bon état, écrivez-moi : jean@mail.fr pour plus d'infos.");

        var result = item.ChangePrice(95m, Posters, Now);

        Assert.Equal(PriceChangeOutcome.InvalidStatus, result.Outcome);
        Assert.Empty(item.PriceHistory);
    }

    [Fact]
    public void Price_of_an_item_in_manual_review_can_be_changed()
    {
        var item = Submit(price: 15_000m);

        var result = item.ChangePrice(14_000m, Posters, Now);

        Assert.Equal(PriceChangeOutcome.Changed, result.Outcome);
        Assert.Equal(ItemStatus.ManualReview, item.Status);
    }

    [Fact]
    public void Raising_the_price_above_the_ceiling_sends_a_published_item_back_to_manual_review()
    {
        // Contournement du contrôle : publier à bas prix puis augmenter fortement
        var item = Submit(price: 120m);

        var result = item.ChangePrice(15_000m, Posters, Now);

        Assert.Equal(PriceChangeOutcome.Changed, result.Outcome);
        Assert.Equal(ItemStatus.ManualReview, item.Status);
    }

    [Fact]
    public void Ownership_is_checked_on_the_seller_identifier()
    {
        var item = Submit();

        Assert.True(item.IsOwnedBy("seller-1"));
        Assert.False(item.IsOwnedBy("seller-2"));
        Assert.False(item.IsOwnedBy(null));
    }
}
