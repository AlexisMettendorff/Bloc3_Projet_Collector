using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.UnitTests.Domain;

// RG-07 : pas d'email, de téléphone ni de lien externe dans le titre ou la description
public sealed class ContactInfoDetectorTests
{
    [Theory]
    [InlineData("contact: jean@mail.fr")]
    [InlineData("Écrivez-moi à Jean.Dupont+collec@exemple.com")]
    [InlineData("appelez le 06 12 34 56 78")]
    [InlineData("tel 06.12.34.56.78")]
    [InlineData("0612345678 après 18h")]
    [InlineData("+33 6 12 34 56 78")]
    [InlineData("+33612345678")]
    [InlineData("0033 6 12 34 56 78")]
    [InlineData("voir sur www.autre-site.fr")]
    [InlineData("https://leboncoin.fr/annonce/123")]
    [InlineData("dispo sur monsite.com aussi")]
    public void Detects_contact_information(string text) =>
        Assert.True(ContactInfoDetector.ContainsContactInfo(text));

    [Theory]
    [InlineData("Figurine Star Wars originale de 1978, boîte d'origine")]
    [InlineData("Baskets taille 42.5, édition limitée 2019 numérotée 0457/1000")]
    [InlineData("Poster 60 x 80 cm dédicacé, version 2.0 de l'affiche")]
    [InlineData("Lot de 12 cassettes V2000, années 1980 à 1985")]
    [InlineData("Référence 12 34 56")]
    // Garde-fous ajoutés avec la normalisation (R-02) : textes ordinaires proches des motifs masqués
    [InlineData("Bande dessinée, ISBN 978-2-07-036822-8, première édition")]
    [InlineData("Code-barres 3 760123 456789 sur la boîte")]
    [InlineData("Disponible à partir du 12/05/2026, envoi soigné")]
    [InlineData("Dimensions : 30 x 40 x 50 cm, poids 1,2 kg")]
    [InlineData("Lot de deux figurines et trois posters, neuf, jamais servi")]
    [InlineData("Comics Marvel n° 1 à 12 (1963-1964), point de retrait possible")]
    [InlineData("Montre de 1965, réf. 1675.12, révisée en 2024")]
    [InlineData("Numéro de série 0012 3456 7890")]
    [InlineData("")]
    [InlineData(null)]
    public void Does_not_flag_ordinary_descriptions(string? text) =>
        Assert.False(ContactInfoDetector.ContainsContactInfo(text));

    [Theory]
    [InlineData("contact: jean@mail.fr", ContactInfoRisk.Explicit)]
    [InlineData("appelez le 06 12 34 56 78", ContactInfoRisk.Explicit)]
    [InlineData("jean.dupont arobase gmail point com", ContactInfoRisk.Suspected)]
    [InlineData("appelez le 0 6 1 2 3 4 5 6 7 8", ContactInfoRisk.Suspected)]
    [InlineData("Figurine Star Wars originale de 1978", ContactInfoRisk.None)]
    public void Explicit_contact_is_distinguished_from_obfuscated_contact(string text, ContactInfoRisk expected) =>
        Assert.Equal(expected, ContactInfoDetector.Assess(text));

    // Contournements trouvés par l'audit (docs/08, constat A-02) : 11 sur 12 passaient le détecteur initial.
    // Critères d'acceptation de l'action de remédiation R-02 (normalisation du texte, voir le plan).
    [Theory]
    [InlineData("jean.dupont arobase gmail point com")]
    [InlineData("jean.dupont [at] gmail [dot] com")]
    [InlineData("jean.dupont @ gmail . com")]
    [InlineData("appelez le 0 6 1 2 3 4 5 6 7 8")]
    [InlineData("tel 06/12/34/56/78")]
    [InlineData("zéro six douze trente-quatre cinquante-six soixante-dix-huit")]
    [InlineData("appelez le +32 470 12 34 56")]
    [InlineData("appelez le ０６１２３４５６７８")]
    [InlineData("retrouvez-moi sur insta : @jean_collec")]
    [InlineData("voir boutique-jean.de")]
    [InlineData("voir bit.ly/3xYz")]
    public void Detects_obfuscated_contact_information(string text) =>
        Assert.True(ContactInfoDetector.ContainsContactInfo(text));
}
