using MHE.Domain.Common;

namespace MHE.Application.Common;

public sealed class AppDomainException : Exception
{
    public DomainError Error { get; }

    public AppDomainException(DomainError error) : base(error.Message)
    {
        Error = error;
    }

    public AppDomainException(string code, string message, int httpStatusCode = 400)
        : this(new DomainError(code, message, httpStatusCode))
    {
    }
}
