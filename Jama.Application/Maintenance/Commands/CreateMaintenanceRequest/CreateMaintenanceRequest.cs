using FluentValidation;
using Jama.Application.Common;
using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Jama.Application.Maintenance.Commands.CreateMaintenanceRequest;

/// <summary>
/// Files a maintenance ticket. Open to any authenticated account — a client
/// reporting their own issues, or staff logging a phone-in report on someone
/// else's behalf — see the endpoint, which requires only authentication,
/// not a specific role or grant.
/// </summary>
public sealed record CreateMaintenanceRequestCommand : IRequest<ApiResult<MaintenanceRequestDto>>, IMaintenanceTicketFields
{
    public IReadOnlyList<MaintenanceLineInput> Lines { get; init; } = [];
    public string? Description { get; init; }
    public string? SiteLocation { get; init; }
    public string? ClientName { get; init; }
    public string? ClientEmail { get; init; }
    public string? ContactNumber { get; init; }

    /// <summary>Lump sum off the total, in QAR. maintenance.manage only —
    /// anyone else's is dropped, see MaintenanceLines.ApplyTotals.</summary>
    public decimal? Discount { get; init; }
}

public sealed class CreateMaintenanceRequestCommandValidator : AbstractValidator<CreateMaintenanceRequestCommand>
{
    public CreateMaintenanceRequestCommandValidator() => MaintenanceLines.AddFieldRules(this, "Add at least one issue.");
}

public sealed class CreateMaintenanceRequestCommandHandler(
    IApplicationDbContext context, ICurrentUser currentUser)
    : IRequestHandler<CreateMaintenanceRequestCommand, ApiResult<MaintenanceRequestDto>>
{
    public async Task<ApiResult<MaintenanceRequestDto>> Handle(
        CreateMaintenanceRequestCommand request, CancellationToken cancellationToken)
    {
        // The permission check runs here, server-side: a client's request can
        // carry a UnitFee or Discount only by being edited by hand, and both are
        // still ignored.
        var canSetFee = currentUser.Has(Permissions.MaintenanceManage);
        var catalogue = await context.MaintenanceCatalogueItems.AsNoTracking().ToListAsync(cancellationToken);
        var lines = MaintenanceLines.Build(request.Lines, canSetFee, catalogue);

        var ticket = new MaintenanceRequest
        {
            Id = Guid.CreateVersion7(),
            Lines = lines,
            Description = Clean(request.Description),
            SiteLocation = Clean(request.SiteLocation),
            ClientName = Clean(request.ClientName),
            ClientEmail = request.ClientEmail?.Trim() ?? string.Empty,
            ContactNumber = Clean(request.ContactNumber),
            Status = MaintenanceStatus.Open,
            ReportedById = currentUser.UserId,
            ReportedByName = currentUser.DisplayName,
        };

        if (MaintenanceLines.ApplyTotals(ticket, lines, request.Discount, canSetFee) is { } error)
            return ApiResult<MaintenanceRequestDto>.Failure(error);

        ticket.RequestNumber = await MaintenanceNumbers.NextAsync(context, cancellationToken);
        context.MaintenanceRequests.Add(ticket);
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<MaintenanceRequestDto>.Success(MaintenanceMappings.ToDto(ticket));
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
