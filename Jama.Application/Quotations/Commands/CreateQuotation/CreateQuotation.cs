using Jama.Application.Common.Interfaces;
using Jama.Application.Common.Models;
using Jama.Domain.Entities;
using Jama.Domain.Enums;
using MediatR;

namespace Jama.Application.Quotations.Commands.CreateQuotation;

public sealed record CreateQuotationCommand : QuotationFields, IRequest<ApiResult<QuotationDto>>;

public sealed class CreateQuotationCommandHandler(IApplicationDbContext context, TimeProvider timeProvider)
    : IRequestHandler<CreateQuotationCommand, ApiResult<QuotationDto>>
{
    public async Task<ApiResult<QuotationDto>> Handle(
        CreateQuotationCommand request,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var quotation = new Quotation
        {
            Id = Guid.CreateVersion7(),
            QuoteNumber = await QuoteNumbers.NextAsync(context, now.Year, cancellationToken),
            CreatedAt = now,
        };

        QuotationWriter.Apply(quotation, request, timeProvider);

        context.Quotations.Add(quotation);
        await context.SaveChangesAsync(cancellationToken);

        return ApiResult<QuotationDto>.Success(QuotationMappings.ToDto(quotation));
    }
}
