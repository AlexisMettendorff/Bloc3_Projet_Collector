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
    [InlineData("")]
    [InlineData(null)]
    public void Does_not_flag_ordinary_descriptions(string? text) =>
        Assert.False(ContactInfoDetector.ContainsContactInfo(text));
}
