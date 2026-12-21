using Collector.Catalog.Api.Features.Items;

namespace Collector.Catalog.UnitTests.Features;

// RG-01 à RG-05
public sealed class CreateItemValidatorTests
{
    private static CreateItemRequest Valid() => new(
        "Figurine Boba Fett 1979",
        "Figurine originale de 1979, en très bon état, avec sa boîte d'origine.",
        120m,
        8.50m,
        "figurines",
        ["https://img.test/1.jpg"]);

    [Fact]
    public void Valid_request_has_no_error() => Assert.Empty(CreateItemValidator.Validate(Valid()));

    public static TheoryData<CreateItemRequest, string> InvalidRequests => new()
    {
        { Valid() with { Title = "Abc" }, "title" },
        { Valid() with { Title = new string('a', 101) }, "title" },
        { Valid() with { Title = "    Abc     " }, "title" },
        { Valid() with { Title = null }, "title" },
        { Valid() with { Description = "Trop courte" }, "description" },
        { Valid() with { Description = new string('a', 2001) }, "description" },
        { Valid() with { Price = 0m }, "price" },
        { Valid() with { Price = -5m }, "price" },
        { Valid() with { Price = 50_000.01m }, "price" },
        { Valid() with { Price = 10.999m }, "price" },
        { Valid() with { Price = null }, "price" },
        { Valid() with { ShippingCost = -1m }, "shippingCost" },
        { Valid() with { ShippingCost = 100.01m }, "shippingCost" },
        { Valid() with { CategorySlug = " " }, "categorySlug" },
        { Valid() with { PhotoUrls = [] }, "photoUrls" },
        { Valid() with { PhotoUrls = null }, "photoUrls" },
        { Valid() with { PhotoUrls = [.. Enumerable.Range(1, 11).Select(i => $"https://img.test/{i}.jpg")] }, "photoUrls" },
        { Valid() with { PhotoUrls = ["http://img.test/1.jpg"] }, "photoUrls" },
        { Valid() with { PhotoUrls = ["javascript:alert(1)"] }, "photoUrls" },
        { Valid() with { PhotoUrls = ["pas une url"] }, "photoUrls" },
        // Caractères de contrôle (NUL refusé par PostgreSQL : erreur 500 trouvée par le scan ZAP)
        { Valid() with { Title = "Figurine\0 Boba Fett" }, "title" },
        { Valid() with { Title = "Figurine\u0007Boba Fett" }, "title" },
        { Valid() with { Description = Valid().Description + "\0" }, "description" },
        { Valid() with { CategorySlug = "figurines\0" }, "categorySlug" },
        { Valid() with { CategorySlug = "Figurines" }, "categorySlug" },
        { Valid() with { CategorySlug = "figurines'; --" }, "categorySlug" },
        { Valid() with { PhotoUrls = ["https://img.test/1.jpg\0"] }, "photoUrls" },
    };

    [Fact]
    public void Line_breaks_and_tabs_are_allowed_in_description()
    {
        var request = Valid() with { Description = "Figurine originale de 1979.\r\nTrès bon état,\tavec sa boîte d'origine." };

        Assert.Empty(CreateItemValidator.Validate(request));
    }

    [Theory]
    // CreateItemRequest n'est pas sérialisable par xUnit : les cas sont énumérés à l'exécution (xUnit1044)
    [MemberData(nameof(InvalidRequests), DisableDiscoveryEnumeration = true)]
    public void Invalid_field_is_reported(CreateItemRequest request, string expectedField)
    {
        var errors = CreateItemValidator.Validate(request);

        Assert.Contains(expectedField, errors.Keys);
        Assert.Single(errors);
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("50000")]
    public void Price_bounds_are_inclusive(string price) =>
        Assert.Empty(CreateItemValidator.Validate(Valid() with { Price = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture) }));

    [Fact]
    public void Free_shipping_is_allowed() =>
        Assert.Empty(CreateItemValidator.Validate(Valid() with { ShippingCost = 0m }));
}
