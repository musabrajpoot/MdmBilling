
using MdmBilling.Models;

namespace MdmBilling.Services.Udil;

public record MeterCheck(
    string MeterNumber,
    bool Found,
    OnlineStatus Online,
    DataStatus Data,
    string? Remarks);

public record ServerCheckResult(
    int ServerId,
    bool Succeeded,
    string? Error,
    IReadOnlyList<MeterCheck> Meters);

public record ConnectionTestResult(
    bool Ok,
    string? Error);

// Reads one UDIL server. Read-only.
public interface IUdilReader
{
    Task<ConnectionTestResult> TestConnectionAsync(
        Server server,
        CancellationToken ct);

    Task<ServerCheckResult> CheckMetersAsync(
        Server server,
        IReadOnlyList<string> meterNumbers,
        DateTime billingDate,
        CancellationToken ct);
}
