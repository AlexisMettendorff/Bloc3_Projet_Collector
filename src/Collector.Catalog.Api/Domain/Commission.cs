namespace Collector.Catalog.Api.Domain;

/// <summary>Commission prélevée par Collector sur chaque transaction (RG-09).</summary>
public static class Commission
{
    public const decimal Rate = 0.05m;

    /// <summary>Montant reversé au vendeur : prix moins 5 %, arrondi au centime (arrondi commercial).</summary>
    public static decimal SellerNetAmount(decimal price) =>
        decimal.Round(price * (1 - Rate), 2, MidpointRounding.AwayFromZero);
}
