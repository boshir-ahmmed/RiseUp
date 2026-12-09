namespace RiseUp.Entities.Abstractions;

public interface IPhoneVerification
{
    bool Enabled { get; }
    Task<string?> StartAsync(string number, CancellationToken ct);
    Task<bool> CheckAsync(string challenge, string code, CancellationToken ct);
}
