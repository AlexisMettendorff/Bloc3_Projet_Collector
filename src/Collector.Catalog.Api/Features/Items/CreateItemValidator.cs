using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.Api.Features.Items;

/// <summary>
/// Validation des données saisies (RG-01 à RG-05). L'existence de la catégorie (RG-06)
/// est vérifiée en base par l'endpoint. Les clés d'erreur correspondent aux noms des champs JSON.
/// </summary>
public static class CreateItemValidator
{
    public static Dictionary<string, string[]> Validate(CreateItemRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>();

        var title = request.Title?.Trim() ?? string.Empty;
        if (title.Length is < ItemRules.TitleMinLength or > ItemRules.TitleMaxLength)
        {
            errors["title"] = [$"Le titre doit contenir entre {ItemRules.TitleMinLength} et {ItemRules.TitleMaxLength} caractères."];
        }
        else if (!ItemRules.IsCleanText(title, allowLineBreaks: false))
        {
            errors["title"] = [ForbiddenCharacters];
        }

        var description = request.Description?.Trim() ?? string.Empty;
        if (description.Length is < ItemRules.DescriptionMinLength or > ItemRules.DescriptionMaxLength)
        {
            errors["description"] = [$"La description doit contenir entre {ItemRules.DescriptionMinLength} et {ItemRules.DescriptionMaxLength} caractères."];
        }
        else if (!ItemRules.IsCleanText(description, allowLineBreaks: true))
        {
            errors["description"] = [ForbiddenCharacters];
        }

        if (request.Price is not { } price || !ItemRules.IsValidPrice(price))
        {
            errors["price"] = [$"Le prix doit être supérieur à 0 et inférieur ou égal à {ItemRules.PriceMax} €, avec deux décimales au plus."];
        }

        if (request.ShippingCost is not { } shipping || !ItemRules.IsValidShippingCost(shipping))
        {
            errors["shippingCost"] = [$"Les frais de port doivent être compris entre 0 et {ItemRules.ShippingCostMax} €."];
        }

        if (string.IsNullOrWhiteSpace(request.CategorySlug))
        {
            errors["categorySlug"] = ["La catégorie est obligatoire."];
        }
        else if (!ItemRules.IsValidCategorySlug(request.CategorySlug))
        {
            errors["categorySlug"] = [InvalidCategory];
        }

        var photos = request.PhotoUrls ?? [];
        if (photos.Count is < ItemRules.PhotosMin or > ItemRules.PhotosMax)
        {
            errors["photoUrls"] = [$"L'article doit comporter entre {ItemRules.PhotosMin} et {ItemRules.PhotosMax} photos."];
        }
        else if (!photos.All(IsValidPhotoUrl))
        {
            errors["photoUrls"] = ["Chaque photo doit être une URL HTTPS valide."];
        }

        return errors;
    }

    internal const string ForbiddenCharacters = "Le texte contient des caractères de contrôle non autorisés.";
    internal const string InvalidCategory = "Identifiant de catégorie invalide (minuscules, chiffres et tirets).";

    private static bool IsValidPhotoUrl(string? url) =>
        url is { Length: > 0 and <= ItemRules.PhotoUrlMaxLength }
        && ItemRules.IsCleanText(url, allowLineBreaks: false)
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;
}
