using System.Net;

namespace MiniWallet.API.Exceptions;

public class AppException : Exception
{
    public HttpStatusCode StatusCode { get; }

    protected AppException(string message, HttpStatusCode statusCode)
        : base(message)
    {
        StatusCode = statusCode;
    }
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string message)
        : base(message, HttpStatusCode.NotFound) { }
}

public sealed class ValidationAppException : AppException
{
    public ValidationAppException(string message)
        : base(message, HttpStatusCode.BadRequest) { }
}

public sealed class ConflictAppException : AppException
{
    public ConflictAppException(string message)
        : base(message, HttpStatusCode.Conflict) { }
}

public sealed class InsufficientBalanceException : AppException
{
    public InsufficientBalanceException(string message)
        : base(message, HttpStatusCode.UnprocessableEntity) { }
}
