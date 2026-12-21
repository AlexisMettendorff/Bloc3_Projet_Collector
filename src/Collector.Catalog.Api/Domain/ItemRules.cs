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
    public const int CategorySlugMaxLength = 50;
    public const string Currency = "EUR";
    public const string RejectionContactInfo = "coordonnées interdites";

    /// <summary>
    /// Texte enregistrable et affichable : aucun caractère de contrôle, sauf les sauts de ligne et tabulations dans
    /// les textes longs. PostgreSQL refuse le caractère NUL (erreur 500 révélée par le scan ZAP), et les caractères
    /// invisibles servent à contourner la détection de coordonnées (RG-08).
    /// </summary>
    public static bool IsCleanText(string text, bool allowLineBreaks)
    {
        ArgumentNullException.ThrowIfNull(text);
        return !text.Any(c => char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t'));
    }

    /// <summary>Identifiant de catégorie : minuscules, chiffres et tirets (ex. « cassettes-video »).</summary>
    public static bool IsValidCategorySlug(string? slug) =>
        slug is { Length: > 0 and <= CategorySlugMaxLength }
        && slug.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    public static bool IsValidPrice(decimal price) =>
        price > 0 && price <= PriceMax && HasAtMostTwoDecimals(price);

    public static bool IsValidShippingCost(decimal shippingCost) =>
        shippingCost >= 0 && shippingCost <= ShippingCostMax && HasAtMostTwoDecimals(shippingCost);

    public static bool HasAtMostTwoDecimals(decimal value) => decimal.Round(value, 2) == value;
}
