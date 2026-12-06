using System;

namespace UnderMine.Core.Network;

/// <summary>An error returned by the UnderMine API with a human-readable message.</summary>
public sealed class ApiException : Exception
{
    public int StatusCode { get; }
    public string? ErrorCode { get; }

    public ApiException(int statusCode, string message, string? errorCode = null)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}
