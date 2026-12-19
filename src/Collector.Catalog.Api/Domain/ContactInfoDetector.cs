using System.Text.RegularExpressions;

namespace Collector.Catalog.Api.Domain;

/// <summary>
/// Détecte les coordonnées (email, téléphone, lien externe) dans un texte libre (RG-07).
/// Objectif : empêcher les transactions hors plateforme.
/// Les expressions régulières ont un délai maximal d'exécution (protection contre le ReDoS).
/// </summary>
public static partial class ContactInfoDetector
{
    private const int RegexTimeoutMs = 100;

    [GeneratedRegex(@"[a-z0-9._%+\-]+@[a-z0-9.\-]+\.[a-z]{2,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex EmailRegex();

    // Numéros français : 06 12 34 56 78, 06.12.34.56.78, 0612345678, +33 6 12 34 56 78, 0033612345678
    [GeneratedRegex(@"(?<!\d)(?:\+33|0033|0)\s*[1-9](?:[\s.\-]*\d{2}){4}(?!\d)",
        RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex PhoneRegex();

    // Liens : http(s)://..., www.... ou nom de domaine avec une extension courante
    [GeneratedRegex(@"(?:https?://|www\.)\S+|\b[a-z0-9\-]+\.(?:fr|com|net|org|io|eu|be|ch|info|shop|store)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex LinkRegex();

    public static bool ContainsContactInfo(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            return EmailRegex().IsMatch(text) || PhoneRegex().IsMatch(text) || LinkRegex().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            // Texte pathologique : on ne publie pas sans contrôle humain
            return true;
        }
    }
}
