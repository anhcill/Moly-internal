namespace InternalManagement.Application.Common.Exceptions;

/// <summary>Posting rejected by a business rule. Messages must be safe to show to the operator.</summary>
public sealed class FinancePostingException(string message) : InvalidOperationException(message);
