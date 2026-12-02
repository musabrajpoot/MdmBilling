
using MdmBilling.Models;

namespace MdmBilling.Services.Udil;

// TEST DATA ONLY. Never use this for real reports.
internal static class FakeHash
{
    // The same text always gives the same number.
    public static uint Of(string text)
    {
        uint h = 17;

        foreach (var ch in text)
            h = unchecked(h * 31 + ch);

        return h;
    }
}

public class FakeUdilReader : IUdilReader
{
    public async Task<ConnectionTestResult> TestConnectionAsync(
        Server server,
        CancellationToken ct)
    {
        await Task.Delay(200, ct);

        return new ConnectionTestResult(true, null);
    }

    public async Task<ServerCheckResult> CheckMetersAsync(
        Server server,
        IReadOnlyList<string> meterNumbers,
        DateTime billingDate,
        CancellationToken ct)
    {
        await Task.Delay(300, ct);

        // To test the failure path, name a test server "FAIL-1".
        if (server.Name.StartsWith(
            "FAIL",
            StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Test failure (fake).");
        }

        var list = new List<MeterCheck>(meterNumbers.Count);

        foreach (var meter in meterNumbers)
        {
            if (FakeHash.Of(meter) % 13 != (uint)(server.Id % 13))
            {
                list.Add(new MeterCheck(
                    meter,
                    false,
                    OnlineStatus.NotChecked,
                    DataStatus.NotChecked,
                    null));

                continue;
            }

            var n = (int)(FakeHash.Of(meter + "#") % 100);

            list.Add(new MeterCheck(
                meter,
                true,
                n < 60
                    ? OnlineStatus.Online
                    : OnlineStatus.Offline,
                n < 40
                    ? DataStatus.Available
                    : DataStatus.Missing,
                null));
        }

        return new ServerCheckResult(
            server.Id,
            true,
            null,
            list);
    }
}
