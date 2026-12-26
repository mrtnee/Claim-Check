namespace ClaimCheck.Application.Claims;

public enum ClaimAnalysisFailure
{
  // Claude was overloaded, rate limited, timed out or unreachable: trying again later may work
  Unavailable,

  Refused,

  // The request was rejected or the reply was cut off or malformed
  Failed
}

// The message is for logs, not for users.
public sealed class ClaimAnalysisException(
    ClaimAnalysisFailure failure,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
  public ClaimAnalysisFailure Failure { get; } = failure;
}
