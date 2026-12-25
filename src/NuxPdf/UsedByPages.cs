using System.Runtime.CompilerServices;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// What pages with one content use of one list of resources, found once for all of them: a small file can have thousands
/// of pages that share both, and thousands of names in each. It is kept only for a document that is as it was opened
/// (<see cref="PdfDocument.AsOpened"/>): in any other the program can have changed the content, or what it draws.
/// </summary>
internal sealed class UsedByPages
{
    // What takes less to look up is found again sooner than it is kept.
    private const int Least = 200;

    private readonly Dictionary<Key, UsedNames> _known = new();

    /// <summary>For the tests: how often what pages use was found out.</summary>
    internal int Found;

    /// <summary>What a page uses of its resources.</summary>
    /// <param name="page">The page.</param>
    /// <param name="resources">Its list of resources.</param>
    /// <param name="annotations">Whether what its annotations look like counts too.</param>
    /// <param name="find">Finds it.</param>
    public UsedNames Of(PdfDictionary page, PdfDictionary resources, bool annotations, Func<UsedResources.Users> find)
    {
        var parts = new List<PdfObject> { resources, PdfBool.Of(annotations) };
        // Pages can also have a list of their own that names the same few streams.
        if (page.Get("Contents") is PdfArray { Count: <= 8 } few) foreach (var item in few.Items) parts.Add(item.Resolve());
        else if (page.Get("Contents") is { } content) parts.Add(content);
        if (annotations && page.Get("Annots") is { } list) { parts.Add(PdfNull.Instance); parts.Add(list); }
        var key = new Key([.. parts]);
        if (_known.TryGetValue(key, out var known)) return known;
        Found++;
        var users = find();
        var used = new UsedNames(users);
        // Where annotations count, for an import, a doubt can come from what else the call has read.
        if (used.Doubt is null ? users.Steps >= Least : !annotations) _known[key] = used;
        return used;
    }

    private readonly struct Key(PdfObject[] parts) : IEquatable<Key>
    {
        private readonly PdfObject[] _parts = parts;
        public bool Equals(Key other) => _parts.AsSpan().SequenceEqual(other._parts, ReferenceEqualityComparer.Instance);
        public override bool Equals(object? other) => other is Key key && Equals(key);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var part in _parts) hash.Add(RuntimeHelpers.GetHashCode(part));
            return hash.ToHashCode();
        }
    }
}

/// <summary>The names that are used of a list of resources, and what is left of each kind in it with these alone.</summary>
internal sealed class UsedNames(UsedResources.Users users)
{
    private readonly Dictionary<PdfDictionary, PdfDictionary?> _only = new(ReferenceEqualityComparer.Instance);

    public IReadOnlyList<string> Names { get; } = users.Doubt is null ? users.Names : [];
    /// <summary>See <see cref="UsedResources.Users.Doubt"/>.</summary>
    public string? Doubt { get; } = users.Doubt;

    /// <summary>The entries that are used, the same list each time, or null when all are.</summary>
    public PdfDictionary? Only(PdfDictionary entries)
    {
        if (!_only.TryGetValue(entries, out var some)) _only[entries] = some = UsedResources.Only(entries, Names);
        return some;
    }
}
