namespace ClaimCheck.Domain.Claims;

public sealed class ClaimValidationException(string message) : Exception(message);
