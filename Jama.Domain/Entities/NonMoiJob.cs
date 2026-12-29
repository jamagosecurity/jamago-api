namespace Jama.Domain.Entities;

/// <summary>A Non-MOI job admin hands to one technician (see <see cref="JobBase"/>), priced from the Non-MOI price list.</summary>
public class NonMoiJob : JobBase<NonMoiJobLine, NonMoiJobEvent, NonMoiJobPayment>;

/// <summary>One issue fixed on a Non-MOI job, priced from the Non-MOI price list.</summary>
public class NonMoiJobLine : JobLineBase<NonMoiJob>;

/// <summary>One step in a Non-MOI job's bill history.</summary>
public class NonMoiJobEvent : JobEventBase<NonMoiJob>;

/// <summary>One payment received for a Non-MOI job, recorded by the Non-MOI admin.</summary>
public class NonMoiJobPayment : JobPaymentBase<NonMoiJob>;
