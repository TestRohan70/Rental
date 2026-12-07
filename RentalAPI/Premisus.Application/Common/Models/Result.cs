namespace Premisus.Application.Common.Models;

public class Result
{
    protected Result(bool isSuccess, string? error, string? errorCode = null)
    {
        IsSuccess = isSuccess;
        Error = error;
        ErrorCode = errorCode;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public string? Error { get; }
    public string? ErrorCode { get; }

    public static Result Success() => new(true, null);
    public static Result Failure(string error, string errorCode = "ERROR") => new(false, error, errorCode);
    public static Result<T> Success<T>(T value) => new(value, true, null);
    public static Result<T> Failure<T>(string error, string errorCode = "ERROR") => new(default, false, error, errorCode);
}

public sealed class Result<T> : Result
{
    public Result(T? value, bool isSuccess, string? error, string? errorCode = null)
        : base(isSuccess, error, errorCode)
    {
        Value = value;
    }

    public T? Value { get; }
}
