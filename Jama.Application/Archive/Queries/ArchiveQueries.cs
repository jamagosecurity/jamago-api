using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Archive.Queries;

// The EyeOnTask archive, read-only. Lists are bound with [AsParameters], so every optional parameter is nullable.

/// <summary>Old invoices. Search matches the number, client, phone, email, location, quote no., P.O. or any line's
/// item, brand or model. Newest first unless <see cref="Oldest"/>.</summary>
public sealed record GetArchivedInvoicesQuery : IRequest<ApiResult<ArchivePage<ArchivedInvoiceListItemDto>>>
{
    public int? PageNumber { get; init; }
    public int? PageSize { get; init; }
    public string? Search { get; init; }
    /// <summary>"Paid", "Partially paid", "Unpaid" or "No amount".</summary>
    public string? PaymentStatus { get; init; }
    public int? Year { get; init; }
    public bool? Oldest { get; init; }
}

public sealed record GetArchivedInvoiceQuery(Guid Id) : IRequest<ApiResult<ArchivedInvoiceDto>>;

/// <summary>Old quotations. Search matches the number, customer, phone, email, site, address, who made it or any
/// line's item, brand or model. Newest first unless <see cref="Oldest"/>.</summary>
public sealed record GetArchivedQuotationsQuery : IRequest<ApiResult<ArchivePage<ArchivedQuotationListItemDto>>>
{
    public int? PageNumber { get; init; }
    public int? PageSize { get; init; }
    public string? Search { get; init; }
    public QuotationStatus? Status { get; init; }
    public int? Year { get; init; }
    public bool? Oldest { get; init; }
}

public sealed record GetArchivedQuotationQuery(Guid Id) : IRequest<ApiResult<ArchivedQuotationDto>>;

public sealed class ArchiveQueryHandlers(IApplicationDbContext context) :
    IRequestHandler<GetArchivedInvoicesQuery, ApiResult<ArchivePage<ArchivedInvoiceListItemDto>>>,
    IRequestHandler<GetArchivedInvoiceQuery, ApiResult<ArchivedInvoiceDto>>,
    IRequestHandler<GetArchivedQuotationsQuery, ApiResult<ArchivePage<ArchivedQuotationListItemDto>>>,
    IRequestHandler<GetArchivedQuotationQuery, ApiResult<ArchivedQuotationDto>>
{
    private static (int Page, int Size) Paging(int? page, int? size) => (Math.Max(1, page ?? 1), Math.Clamp(size ?? 25, 1, 100));

    public async Task<ApiResult<ArchivePage<ArchivedInvoiceListItemDto>>> Handle(GetArchivedInvoicesQuery request, CancellationToken ct)
    {
        var (page, size) = Paging(request.PageNumber, request.PageSize);
        var query = context.ArchivedInvoices.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.PaymentStatus))
            query = query.Where(x => x.PaymentStatus == request.PaymentStatus.Trim());
        if (request.Year is { } year)
            query = query.Where(x => x.InvoiceDate.Year == year);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(x => x.Number.ToLower().Contains(s)
                || x.ClientName.ToLower().Contains(s)
                || (x.ContactNumber != null && x.ContactNumber.Replace(" ", "").Contains(s.Replace(" ", "")))
                || (x.Email != null && x.Email.ToLower().Contains(s))
                || (x.Location != null && x.Location.ToLower().Contains(s))
                || (x.QuoteNumber != null && x.QuoteNumber.ToLower().Contains(s))
                || (x.PoNumber != null && x.PoNumber.ToLower().Contains(s))
                || x.Lines.Any(l => (l.ItemName != null && l.ItemName.ToLower().Contains(s))
                    || (l.Brand != null && l.Brand.ToLower().Contains(s))
                    || (l.Model != null && l.Model.ToLower().Contains(s))));
        }

        var total = await query.CountAsync(ct);
        var sums = await query
            .GroupBy(_ => 1)
            .Select(g => new ArchiveTotals(g.Sum(x => x.NetTotal), g.Sum(x => x.Paid), g.Sum(x => x.BalanceDue)))
            .FirstOrDefaultAsync(ct) ?? new ArchiveTotals(0, 0, 0);

        var ordered = request.Oldest == true ? query.OrderBy(x => x.Sequence) : query.OrderByDescending(x => x.Sequence);
        var items = await ordered
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new ArchivedInvoiceListItemDto(x.Id, x.Sequence, x.Number, x.InvoiceDate, x.DueDate, x.ClientName,
                x.ContactNumber, x.Location, x.QuoteNumber, x.Lines.Count, x.NetTotal, x.Paid, x.BalanceDue, x.PaymentStatus))
            .ToListAsync(ct);

        return ApiResult<ArchivePage<ArchivedInvoiceListItemDto>>.Success(
            new ArchivePage<ArchivedInvoiceListItemDto>(items, total, page, size, (int)Math.Ceiling(total / (double)size), sums));
    }

    public async Task<ApiResult<ArchivedInvoiceDto>> Handle(GetArchivedInvoiceQuery request, CancellationToken ct)
    {
        var x = await context.ArchivedInvoices.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == request.Id, ct);
        if (x is null)
            return ApiResult<ArchivedInvoiceDto>.Failure("That invoice is not in the archive.");

        return ApiResult<ArchivedInvoiceDto>.Success(new ArchivedInvoiceDto(
            x.Id, x.Source, x.SourceId, x.Sequence, x.Number, x.InvoiceDate, x.DueDate, x.ClientName, x.ContactPerson,
            x.ContactNumber, x.Email, x.Location, x.BillTo, x.QuoteNumber, x.PoNumber, x.Subtotal, x.Discount, x.Tax,
            x.RoundOff, x.NetTotal, x.Paid, x.BalanceDue, x.PaymentStatus, x.Notes, x.Contract, x.IssuedByName,
            x.UpdatedByName, x.SourceCreatedAt, x.SourceUpdatedAt, x.MailSentAt,
            x.Lines.OrderBy(l => l.Number)
                .Select(l => new ArchivedInvoiceLineDto(l.Number, l.Description, l.ItemName, l.Brand, l.Model, l.Unit,
                    l.Quantity, l.UnitPrice, l.DiscountPercent, l.Total, l.Picture))
                .ToList()));
    }

    public async Task<ApiResult<ArchivePage<ArchivedQuotationListItemDto>>> Handle(GetArchivedQuotationsQuery request, CancellationToken ct)
    {
        var (page, size) = Paging(request.PageNumber, request.PageSize);
        var query = context.ArchivedQuotations.AsNoTracking();

        if (request.Status is { } status)
            query = query.Where(x => x.Status == status);
        if (request.Year is { } year)
            query = query.Where(x => x.IssueDate.Year == year);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(x => x.QuoteNumber.ToLower().Contains(s)
                || x.CustomerName.ToLower().Contains(s)
                || (x.CustomerPhone != null && x.CustomerPhone.Replace(" ", "").Contains(s.Replace(" ", "")))
                || (x.CustomerEmail != null && x.CustomerEmail.ToLower().Contains(s))
                || (x.SiteLocation != null && x.SiteLocation.ToLower().Contains(s))
                || (x.CustomerAddress != null && x.CustomerAddress.ToLower().Contains(s))
                || (x.PreparedByName != null && x.PreparedByName.ToLower().Contains(s))
                || x.Lines.Any(l => l.ItemName.ToLower().Contains(s)
                    || (l.Brand != null && l.Brand.ToLower().Contains(s))
                    || (l.ModelNo != null && l.ModelNo.ToLower().Contains(s))));
        }

        var total = await query.CountAsync(ct);
        var sum = await query.SumAsync(x => (decimal?)x.GrandTotal, ct) ?? 0;

        var ordered = request.Oldest == true ? query.OrderBy(x => x.Sequence) : query.OrderByDescending(x => x.Sequence);
        var items = await ordered
            .Skip((page - 1) * size)
            .Take(size)
            .Select(x => new ArchivedQuotationListItemDto(x.Id, x.Sequence, x.QuoteNumber, x.IssueDate, x.Status, x.SourceStatus,
                x.CustomerName, x.CustomerPhone, x.SiteLocation, x.Lines.Count, x.GrandTotal, x.PreparedByName))
            .ToListAsync(ct);

        return ApiResult<ArchivePage<ArchivedQuotationListItemDto>>.Success(
            new ArchivePage<ArchivedQuotationListItemDto>(items, total, page, size, (int)Math.Ceiling(total / (double)size),
                new ArchiveTotals(sum, 0, 0)));
    }

    public async Task<ApiResult<ArchivedQuotationDto>> Handle(GetArchivedQuotationQuery request, CancellationToken ct)
    {
        var x = await context.ArchivedQuotations.AsNoTracking()
            .Include(q => q.Lines)
            .Include(q => q.History)
            .FirstOrDefaultAsync(q => q.Id == request.Id, ct);
        if (x is null)
            return ApiResult<ArchivedQuotationDto>.Failure("That quotation is not in the archive.");

        // The invoices the old system made from this quotation (matched by its number, so the shared number
        // JMQ002082 shows the invoices of both).
        var invoices = await context.ArchivedInvoices.AsNoTracking()
            .Where(i => i.QuoteNumber == x.QuoteNumber)
            .OrderBy(i => i.Sequence)
            .Select(i => new ArchivedInvoiceListItemDto(i.Id, i.Sequence, i.Number, i.InvoiceDate, i.DueDate, i.ClientName,
                i.ContactNumber, i.Location, i.QuoteNumber, i.Lines.Count, i.NetTotal, i.Paid, i.BalanceDue, i.PaymentStatus))
            .ToListAsync(ct);

        return ApiResult<ArchivedQuotationDto>.Success(new ArchivedQuotationDto(
            x.Id, x.Source, x.SourceId, x.Sequence, x.QuoteNumber, x.IssueDate, x.ValidUntil, x.Status, x.SourceStatus,
            x.CustomerName, x.ContactPerson, x.SiteLocation, x.CustomerPhone, x.CustomerPhone2, x.CustomerEmail,
            x.CustomerAddress, x.Subtotal, x.DiscountTotal, x.TaxTotal, x.TotalBeforeDiscount, x.SpecialDiscount,
            x.GrandTotal, x.AdvancePaid, x.AdvancePercent, x.PoNumber, x.Description, x.Instruction, x.Notes, x.Terms,
            x.Comments, x.AttachmentCount, x.PreparedByName, x.UpdatedByName, x.SourceCreatedAt, x.SourceUpdatedAt,
            x.Lines.OrderBy(l => l.SortOrder)
                .Select(l => new ArchivedQuotationLineDto(l.SortOrder, l.ItemName, l.ModelNo, l.Brand, l.Description,
                    l.Quantity, l.Unit, l.UnitRate, l.DiscountPercent, l.LineTotal, l.IsOptional, l.Picture))
                .ToList(),
            x.History.OrderBy(h => h.SortOrder)
                .Select(h => new ArchivedQuotationEventDto(h.At, h.Status, h.ByName, h.Comment))
                .ToList(),
            invoices));
    }
}
