using Jama.Domain.Enums;

namespace Jama.Application.Archive;

/// <summary>A page of archived documents plus what the whole filtered set adds up to (not just this page).</summary>
public sealed record ArchivePage<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int PageNumber,
    int PageSize,
    int TotalPages,
    ArchiveTotals Totals);

public sealed record ArchiveTotals(decimal Total, decimal Paid, decimal BalanceDue);

public sealed record ArchivedInvoiceListItemDto(
    Guid Id,
    int Sequence,
    string Number,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string ClientName,
    string? ContactNumber,
    string? Location,
    string? QuoteNumber,
    int LineCount,
    decimal NetTotal,
    decimal Paid,
    decimal BalanceDue,
    string PaymentStatus);

public sealed record ArchivedInvoiceLineDto(
    int Number,
    string Description,
    string? ItemName,
    string? Brand,
    string? Model,
    string? Unit,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal Total,
    string? Picture);

public sealed record ArchivedInvoiceDto(
    Guid Id,
    string Source,
    string SourceId,
    int Sequence,
    string Number,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string ClientName,
    string? ContactPerson,
    string? ContactNumber,
    string? Email,
    string? Location,
    string? BillTo,
    string? QuoteNumber,
    string? PoNumber,
    decimal Subtotal,
    decimal Discount,
    decimal Tax,
    decimal RoundOff,
    decimal NetTotal,
    decimal Paid,
    decimal BalanceDue,
    string PaymentStatus,
    string? Notes,
    string? Contract,
    string? IssuedByName,
    string? UpdatedByName,
    DateTime? SourceCreatedAt,
    DateTime? SourceUpdatedAt,
    DateTime? MailSentAt,
    IReadOnlyList<ArchivedInvoiceLineDto> Lines);

public sealed record ArchivedQuotationListItemDto(
    Guid Id,
    int Sequence,
    string QuoteNumber,
    DateOnly IssueDate,
    QuotationStatus Status,
    string? SourceStatus,
    string CustomerName,
    string? CustomerPhone,
    string? SiteLocation,
    int LineCount,
    decimal GrandTotal,
    string? PreparedByName);

public sealed record ArchivedQuotationLineDto(
    int SortOrder,
    string ItemName,
    string? ModelNo,
    string? Brand,
    string? Description,
    decimal Quantity,
    string? Unit,
    decimal UnitRate,
    decimal DiscountPercent,
    decimal LineTotal,
    bool IsOptional,
    string? Picture);

public sealed record ArchivedQuotationEventDto(DateTime? At, string? Status, string? ByName, string? Comment);

public sealed record ArchivedQuotationDto(
    Guid Id,
    string Source,
    string SourceId,
    int Sequence,
    string QuoteNumber,
    DateOnly IssueDate,
    DateOnly? ValidUntil,
    QuotationStatus Status,
    string? SourceStatus,
    string CustomerName,
    string? ContactPerson,
    string? SiteLocation,
    string? CustomerPhone,
    string? CustomerPhone2,
    string? CustomerEmail,
    string? CustomerAddress,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal TotalBeforeDiscount,
    decimal SpecialDiscount,
    decimal GrandTotal,
    decimal AdvancePaid,
    decimal AdvancePercent,
    string? PoNumber,
    string? Description,
    string? Instruction,
    string? Notes,
    string? Terms,
    string? Comments,
    int AttachmentCount,
    string? PreparedByName,
    string? UpdatedByName,
    DateTime? SourceCreatedAt,
    DateTime? SourceUpdatedAt,
    IReadOnlyList<ArchivedQuotationLineDto> Lines,
    IReadOnlyList<ArchivedQuotationEventDto> History,
    IReadOnlyList<ArchivedInvoiceListItemDto> Invoices);
