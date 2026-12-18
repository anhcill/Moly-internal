namespace InternalManagement.Application.Common.Exceptions;

public sealed class QuotaExceededException : Exception
{
    public string Resource { get; }
    public int CurrentUsage { get; }
    public int Limit { get; }

    public QuotaExceededException(string message, string resource, int currentUsage, int limit)
        : base(message)
    {
        Resource = resource;
        CurrentUsage = currentUsage;
        Limit = limit;
    }
}
