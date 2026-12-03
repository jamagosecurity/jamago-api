using Jama.Application.Common.Interfaces;
using Jama.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Boqs;

internal static class BoqNumbers
{
    internal const string Prefix = "JMG-";

    /// <summary>Non-MOI and Villa quotations run their own sequence, so the two books never mix.</summary>
    internal const string ProjectsPrefix = "JMP-";

    internal static string PrefixFor(BoqKind kind) => QuoteBooks.IsProjects(kind) ? ProjectsPrefix : Prefix;

    /// <summary>
    /// Next quote reference, e.g. "JMG-00007".
    ///
    /// One unbroken sequence, not restarted each year: a quote is referred to by
    /// its number alone, so the number has to be unique on its own.
    ///
    /// Derived from the highest already issued rather than from a count, so
    /// deleting one does not cause the next to reuse a reference that has
    /// already been circulated. A unique index backs it up for concurrent writes.
    /// </summary>
    internal static Task<string> NextAsync(
        IApplicationDbContext context,
        CancellationToken cancellationToken) => NextAsync(context, BoqKind.Moi, cancellationToken);

    internal static async Task<string> NextAsync(
        IApplicationDbContext context,
        BoqKind kind,
        CancellationToken cancellationToken)
    {
        var prefix = PrefixFor(kind);
        var used = await context.Boqs
            .AsNoTracking()
            // Deleted quotations still hold their numbers.
            .IgnoreQueryFilters()
            .Where(x => x.BoqNumber.StartsWith(prefix))
            .Select(x => x.BoqNumber)
            .ToListAsync(cancellationToken);

        var highest = used
            .Select(number => int.TryParse(number[prefix.Length..], out var value) ? value : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{highest + 1:D5}";
    }
}
