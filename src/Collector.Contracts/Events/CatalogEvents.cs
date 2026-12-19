namespace Collector.Contracts.Events;

/// <summary>
/// Conventions de publication des événements du service Catalog (contrat partagé avec les consommateurs).
/// La topologie (exchange, files, liaisons) est déclarée par l'infrastructure, pas par les services :
/// Messaging Topology Operator en Kubernetes, fichier de définitions en développement et en test.
/// </summary>
public static class CatalogEvents
{
    /// <summary>Exchange <c>topic</c> durable sur lequel le service Catalog publie.</summary>
    public const string Exchange = "catalog.events";

    /// <summary>Type MIME du corps des messages (JSON, conventions web : camelCase).</summary>
    public const string ContentType = "application/json";
}
