namespace Collector.Catalog.Api.Domain;

/// <summary>Cycle de vie d'un article (voir docs/04-exigences-backlog.md, §4.3).</summary>
public enum ItemStatus
{
    /// <summary>Soumis, en attente du contrôle automatique.</summary>
    PendingReview = 0,

    /// <summary>Visible dans le catalogue public.</summary>
    Published = 1,

    /// <summary>Contrôle automatique non concluant : validation par un administrateur requise.</summary>
    ManualReview = 2,

    /// <summary>Refusé par une règle bloquante.</summary>
    Rejected = 3,
}
