namespace Combat.Application.Exceptions;

public sealed class ConsumableRejectedException(string message, Exception innerException)
    : Exception(message, innerException);
