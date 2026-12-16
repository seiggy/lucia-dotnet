namespace lucia.Agents.Abstractions;

/// <summary>Members' saved items, by collection. Writes and deletes only ever touch the owner's own items.</summary>
public interface IMemberDocumentStore
{
    /// <summary>Creates or replaces the item. An item another member owns is left unchanged.</summary>
    Task SaveAsync(MemberDocument document, CancellationToken cancellationToken = default);

    Task<MemberDocument?> GetAsync(string collection, string id, CancellationToken cancellationToken = default);

    /// <summary>The owner's items plus, when <paramref name="includeShared"/>, everyone's shared ones. A null owner lists the whole collection.</summary>
    Task<IReadOnlyList<MemberDocument>> ListAsync(string collection, string? ownerId, bool includeShared, CancellationToken cancellationToken = default);

    /// <summary>Deletes the owner's item; false when there's none.</summary>
    Task<bool> DeleteAsync(string collection, string ownerId, string id, CancellationToken cancellationToken = default);
}
