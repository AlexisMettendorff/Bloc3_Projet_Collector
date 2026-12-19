namespace Collector.Catalog.Api.Domain;

/// <summary>Règles de gestion RG-01 à RG-05 (docs/04-exigences-backlog.md).</summary>
public static class ItemRules
{
    public const int TitleMinLength = 5;
    public const int TitleMaxLength = 100;
    public const int DescriptionMinLength = 30;
    public const int DescriptionMaxLength = 2000;
    public const decimal PriceMax = 50_000m;
    public const decimal ShippingCostMax = 100m;
    public const int PhotosMin = 1;
    public const int PhotosMax = 10;
    public const int PhotoUrlMaxLength = 500;
    public const string Currency = "EUR";
    public const string RejectionContactInfo = "coordonnées interdites";

    public static bool IsValidPrice(decimal price) =>
        price > 0 && price <= PriceMax && HasAtMostTwoDecimals(price);

    public static bool IsValidShippingCost(decimal shippingCost) =>
        shippingCost >= 0 && shippingCost <= ShippingCostMax && HasAtMostTwoDecimals(shippingCost);

    public static bool HasAtMostTwoDecimals(decimal value) => decimal.Round(value, 2) == value;
}
