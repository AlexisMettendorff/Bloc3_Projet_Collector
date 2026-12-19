using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.UnitTests.Domain;

// RG-09 : montant net vendeur = prix - 5 %, arrondi au centime
public sealed class CommissionTests
{
    [Theory]
    [InlineData("120.00", "114.00")]
    [InlineData("100.00", "95.00")]
    [InlineData("0.99", "0.94")]    // 0,9405 -> 0,94
    [InlineData("0.10", "0.10")]    // 0,095 -> 0,10 (arrondi commercial, pas bancaire)
    [InlineData("50000.00", "47500.00")]
    public void SellerNetAmount_deducts_5_percent_rounded_to_the_cent(string price, string expected)
    {
        var result = Commission.SellerNetAmount(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), result);
    }
}
