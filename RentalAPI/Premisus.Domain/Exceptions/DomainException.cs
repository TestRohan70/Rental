using System;

namespace Premisus.Domain.Exceptions;

public class DomainException : Exception
{
    public string Code { get; }

    public DomainException(string message, string code = "DOMAIN_ERROR")
        : base(message)
    {
        Code = code;
    }
}

public sealed class NotFoundDomainException : DomainException
{
    public NotFoundDomainException(string message)
        : base(message, "NOT_FOUND")
    {
    }
}

public sealed class ForbiddenDomainException : DomainException
{
    public ForbiddenDomainException(string message)
        : base(message, "FORBIDDEN")
    {
    }
}

public sealed class ConflictDomainException : DomainException
{
    public ConflictDomainException(string message)
        : base(message, "CONFLICT")
    {
    }
}

public sealed class ValidationDomainException : DomainException
{
    public ValidationDomainException(string message)
        : base(message, "VALIDATION_ERROR")
    {
    }
}

public sealed class TooManyAttemptsDomainException : DomainException
{
    public TooManyAttemptsDomainException(string message)
        : base(message, "TOO_MANY_ATTEMPTS")
    {
    }
}
