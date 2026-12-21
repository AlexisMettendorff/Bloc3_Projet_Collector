using System.Collections.Frozen;
using System.Text;
using System.Text.RegularExpressions;

namespace Collector.Catalog.Api.Domain;

/// <summary>Niveau de risque de désintermédiation d'un texte libre (RG-07).</summary>
public enum ContactInfoRisk
{
    /// <summary>Aucune coordonnée détectée.</summary>
    None = 0,

    /// <summary>Coordonnée probablement masquée (« arobase », chiffres espacés, nombres en lettres…) : revue manuelle.</summary>
    Suspected = 1,

    /// <summary>Coordonnée en clair (email, téléphone, lien) : refus automatique.</summary>
    Explicit = 2,
}

/// <summary>
/// Détecte les coordonnées (email, téléphone, lien externe) dans un texte libre (RG-07).
/// Objectif : empêcher les transactions hors plateforme, qui privent Collector de sa commission et les acheteurs
/// de la protection du paiement sur le site.
/// <para>
/// Deux niveaux (audit docs/08, constat A-02) : une coordonnée en clair est refusée ; une coordonnée masquée
/// n'est repérée qu'après normalisation du texte et relève d'une heuristique, donc d'une revue humaine plutôt
/// que d'un refus (un faux positif ne bloque pas un vendeur de bonne foi).
/// </para>
/// Les expressions régulières ont un délai maximal d'exécution (protection contre le ReDoS).
/// </summary>
public static partial class ContactInfoDetector
{
    private const int RegexTimeoutMs = 100;

    /// <summary>Nombre de nombres écrits en lettres consécutifs à partir duquel on suspecte un numéro dicté.</summary>
    private const int SpelledOutNumberRunThreshold = 5;

    // ---------- Coordonnées en clair (texte brut) ----------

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

    // ---------- Coordonnées masquées (texte normalisé : NFKC, minuscules) ----------

    // Séparateurs entre deux chiffres (espaces, points, barres, tirets, parenthèses) : « 0 6 / 12 » -> « 0612 »
    [GeneratedRegex(@"(?<=\d)[\s./\-_()]+(?=\d)", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex DigitSeparatorRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+33|0033|0)[1-9]\d{8}(?!\d)", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex CollapsedFrenchPhoneRegex();

    // Numéro international explicite (+32…) ; « 00… » n'est pas retenu, trop proche des numéros de série
    [GeneratedRegex(@"(?<![\d+])\+[1-9]\d{7,13}(?!\d)", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex InternationalPhoneRegex();

    // jean arobase gmail point com, jean [at] gmail [dot] com, jean @ gmail . com
    [GeneratedRegex(
        @"[a-z0-9._%+\-]+\s*(?:@|[(\[{]\s*at\s*[)\]}]|\barobase\b)\s*[a-z0-9\-]+" +
        @"(?:\s*(?:\.|[(\[{]\s*(?:dot|point)\s*[)\]}]|\bpoint\b|\bdot\b)\s*[a-z0-9\-]+)+",
        RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ObfuscatedEmailRegex();

    // Pseudonyme de réseau social : @jean_collec (un email en clair est déjà détecté avant)
    [GeneratedRegex(@"(?<![\w@.])@[a-z0-9_][a-z0-9_.]{2,29}", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex SocialHandleRegex();

    // Domaine suivi d'un chemin, quelle que soit l'extension (bit.ly/3xYz), ou extension courante hors liste RG-07
    [GeneratedRegex(
        @"\b[a-z0-9\-]+\.[a-z]{2,24}/\S+" +
        @"|\b[a-z0-9\-]+\.(?:de|it|es|nl|pt|pl|uk|us|ca|me|ly|gl|co|tv|gg|to|ws|app|dev|xyz|link|site|online|top|biz|club|art|page)\b",
        RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex ExtendedLinkRegex();

    [GeneratedRegex(@"[\p{L}\-]+", RegexOptions.CultureInvariant, RegexTimeoutMs)]
    private static partial Regex WordRegex();

    private static readonly FrozenSet<string> NumberWords = FrozenSet.ToFrozenSet(
    [
        "zero", "zéro", "un", "une", "deux", "trois", "quatre", "cinq", "six", "sept", "huit", "neuf",
        "dix", "onze", "douze", "treize", "quatorze", "quinze", "seize", "vingt", "vingts", "trente",
        "quarante", "cinquante", "soixante", "septante", "octante", "huitante", "nonante", "cent", "cents", "et",
        "one", "two", "three", "four", "five", "seven", "eight", "nine",
    ], StringComparer.Ordinal);

    public static bool ContainsContactInfo(string? text) => Assess(text) != ContactInfoRisk.None;

    public static ContactInfoRisk Assess(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ContactInfoRisk.None;
        }

        try
        {
            if (EmailRegex().IsMatch(text) || PhoneRegex().IsMatch(text) || LinkRegex().IsMatch(text))
            {
                return ContactInfoRisk.Explicit;
            }

            return IsSuspected(Normalize(text)) ? ContactInfoRisk.Suspected : ContactInfoRisk.None;
        }
        catch (RegexMatchTimeoutException)
        {
            // Texte pathologique : on ne publie pas sans contrôle humain
            return ContactInfoRisk.Suspected;
        }
    }

    /// <summary>NFKC (chiffres pleine chasse, ligatures -> forme courante) puis minuscules.</summary>
    private static string Normalize(string text) =>
        text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    private static bool IsSuspected(string normalized)
    {
        var collapsed = DigitSeparatorRegex().Replace(normalized, string.Empty);

        return CollapsedFrenchPhoneRegex().IsMatch(collapsed)
            || InternationalPhoneRegex().IsMatch(collapsed)
            || ObfuscatedEmailRegex().IsMatch(normalized)
            || SocialHandleRegex().IsMatch(normalized)
            || ExtendedLinkRegex().IsMatch(normalized)
            || HasSpelledOutNumberRun(normalized);
    }

    /// <summary>« zéro six douze trente-quatre cinquante-six… » : suite de nombres écrits en lettres.</summary>
    private static bool HasSpelledOutNumberRun(string normalized)
    {
        var run = 0;
        foreach (Match word in WordRegex().Matches(normalized))
        {
            if (word.Value == "et")
            {
                continue; // « vingt et un » : ni compté ni interrompu
            }

            run = IsNumberWord(word.Value) ? run + 1 : 0;
            if (run >= SpelledOutNumberRunThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNumberWord(string word)
    {
        var parts = word.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && parts.All(NumberWords.Contains);
    }
}
