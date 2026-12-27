using System.Diagnostics.CodeAnalysis;

namespace OrcusSolarSystemWallpaperMachine.Core;

/// <summary>실패 사유. <paramref name="Code"/>는 로그·감사용 고정 식별자다.</summary>
public record Error(string Code, string Message);

/// <summary>예외 없는 성공/실패 결과.</summary>
public readonly struct Result<T>
{
    private readonly T? _value;

    private Result(T? value, Error? error)
    {
        _value = value;
        Error = error;
    }

    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsOk => Error is null;

    public T Value => Error is null
        ? _value!
        : throw new InvalidOperationException($"실패한 결과에는 값이 없습니다: {Error.Code} ({Error.Message})");

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(Error error) => new(default, error);
}
