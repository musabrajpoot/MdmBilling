
using MdmBilling.Models;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace MdmBilling.Services.Udil;

public class UdilReader : IUdilReader
{
    private readonly UdilConnectionFactory _factory;
    private readonly UdilOptions _opt;
    private readonly ILogger<UdilReader> _log;

    public UdilReader(
        UdilConnectionFactory factory,
        IOptions<UdilOptions> options,
        ILogger<UdilReader> log)
    {
        _factory = factory;
        _opt = options.Value;
        _log = log;
    }

    // ---------------------------------------------------------
    // TEST CONNECTION
    // ---------------------------------------------------------

    public async Task<ConnectionTestResult> TestConnectionAsync(
        Server server,
        CancellationToken ct)
    {
        try
        {
            await using var con = _factory.Create(server);
            await con.OpenAsync(ct);

            await using var cmd = new MySqlCommand("SELECT 1", con)
            {
                CommandTimeout = _opt.CommandTimeoutSeconds
            };

            await cmd.ExecuteScalarAsync(ct);

            return new ConnectionTestResult(true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(
                ex,
                "Connection test failed for {Server}",
                server.Name);

            return new ConnectionTestResult(false, Explain(ex));
        }
    }

    // ---------------------------------------------------------
    // CHECK METERS
    // ---------------------------------------------------------

    public async Task<ServerCheckResult> CheckMetersAsync(
        Server server,
        IReadOnlyList<string> meterNumbers,
        DateTime billingDate,
        CancellationToken ct)
    {
        try
        {
            await using var con = _factory.Create(server);
            await con.OpenAsync(ct);

            var normalizedMeters = meterNumbers
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedMeters.Count == 0)
            {
                return new ServerCheckResult(
                    server.Id,
                    true,
                    null,
                    new List<MeterCheck>());
            }

            // 1. Find deployed meters.
            var found = await FindMetersAsync(
                con,
                normalizedMeters,
                ct);

            // 2. Check online heartbeat.
            var online = await ReadOnlineStatusAsync(
                con,
                found,
                ct);

            // 3. Check billing data for selected batch date.
            var data = await ReadDailyDataAsync(
                con,
                found,
                billingDate,
                ct);

            // 4. Build results.
            var list = new List<MeterCheck>(
                normalizedMeters.Count);

            foreach (var meter in normalizedMeters)
            {
                if (!found.Contains(meter))
                {
                    list.Add(new MeterCheck(
                        meter,
                        false,
                        OnlineStatus.NotChecked,
                        DataStatus.NotChecked,
                        "Meter not found in UDIL deployment records."));

                    continue;
                }

                var onlineStatus = online.TryGetValue(
                    meter,
                    out var status)
                    ? status
                    : OnlineStatus.Offline;

                var dataResult = data.TryGetValue(
                    meter,
                    out var dailyResult)
                    ? dailyResult
                    : (
                        DataStatus.Missing,
                        $"No billing record found for {billingDate:yyyy-MM-dd}."
                    );

                list.Add(new MeterCheck(
                    meter,
                    true,
                    onlineStatus,
                    dataResult.Item1,
                    dataResult.Item2));
            }

            return new ServerCheckResult(
                server.Id,
                true,
                null,
                list);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogError(
                ex,
                "Failed to check meters on server {Server}",
                server.Name);

            return new ServerCheckResult(
                server.Id,
                false,
                Explain(ex),
                Array.Empty<MeterCheck>());
        }
    }

    // ---------------------------------------------------------
    // 1. FIND DEPLOYED METERS
    // Table: udil31.a_equip_meter
    // Columns: METER_NO, ASSETNO
    // ---------------------------------------------------------

    private async Task<HashSet<string>> FindMetersAsync(
        MySqlConnection con,
        IReadOnlyList<string> meters,
        CancellationToken ct)
    {
        var found = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        if (meters.Count == 0)
            return found;

        var meterParams = BuildInClause(meters, "m");
        var assetParams = BuildInClause(meters, "a");

        var sql = $@"
            SELECT METER_NO, ASSETNO
            FROM udil31.a_equip_meter
            WHERE METER_NO IN ({meterParams.Placeholders})
               OR ASSETNO IN ({assetParams.Placeholders})";

        await using var cmd = new MySqlCommand(sql, con)
        {
            CommandTimeout = _opt.CommandTimeoutSeconds
        };

        cmd.Parameters.AddRange(meterParams.Parameters);
        cmd.Parameters.AddRange(assetParams.Parameters);

        await using var reader = await cmd.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            var meterNo = reader.IsDBNull(0)
                ? null
                : Convert.ToString(reader.GetValue(0))?.Trim();

            var assetNo = reader.IsDBNull(1)
                ? null
                : Convert.ToString(reader.GetValue(1))?.Trim();

            if (!string.IsNullOrWhiteSpace(meterNo) &&
                meters.Contains(meterNo, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(meterNo);
            }

            if (!string.IsNullOrWhiteSpace(assetNo) &&
                meters.Contains(assetNo, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(assetNo);
            }
        }

        return found;
    }

    // ---------------------------------------------------------
    // 2. READ ONLINE STATUS
    // Table: monitoring.meter_online_history
    // Columns: msn, online_at
    // Rule: Heartbeat within last 24 hours = Online
    // ---------------------------------------------------------

    private async Task<Dictionary<string, OnlineStatus>>
        ReadOnlineStatusAsync(
            MySqlConnection con,
            HashSet<string> found,
            CancellationToken ct)
    {
        var result = new Dictionary<string, OnlineStatus>(
            StringComparer.OrdinalIgnoreCase);

        if (found.Count == 0)
            return result;

        var meters = found.ToList();
        var clause = BuildInClause(meters, "o");

        var sql = $@"
            SELECT
                msn,
                MAX(online_at) AS LastOnlineAt,
                CASE
                    WHEN MAX(online_at) >=
                        DATE_SUB(NOW(), INTERVAL 24 HOUR)
                    THEN 1
                    ELSE 0
                END AS IsOnline
            FROM monitoring.meter_online_history
            WHERE msn IN ({clause.Placeholders})
            GROUP BY msn";

        await using var cmd = new MySqlCommand(sql, con)
        {
            CommandTimeout = _opt.CommandTimeoutSeconds
        };

        cmd.Parameters.AddRange(clause.Parameters);

        await using var reader = await cmd.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            var msn = Convert.ToString(reader.GetValue(0))?.Trim();

            if (string.IsNullOrWhiteSpace(msn))
                continue;

            var isOnline = Convert.ToInt32(reader.GetValue(2)) == 1;

            result[msn] = isOnline
                ? OnlineStatus.Online
                : OnlineStatus.Offline;
        }

        return result;
    }

    // ---------------------------------------------------------
    // 3. READ DAILY BILLING DATA
    // Table: udil31.billing_data
    // Columns: msn, meter_datetime
    // Rule: Check selected batch billing date
    // ---------------------------------------------------------

    private async Task<Dictionary<string,
        (DataStatus Status, string? Details)>>
        ReadDailyDataAsync(
            MySqlConnection con,
            HashSet<string> found,
            DateTime billingDate,
            CancellationToken ct)
    {
        var result = new Dictionary<string,
            (DataStatus Status, string? Details)>(
                StringComparer.OrdinalIgnoreCase);

        if (found.Count == 0)
            return result;

        var meters = found.ToList();
        var clause = BuildInClause(meters, "d");

        var startDate = billingDate.Date;
        var endDate = startDate.AddDays(1);

        var sql = $@"
            SELECT
                msn,
                COUNT(*) AS RecordCount,
                MAX(meter_datetime) AS LatestMeterDateTime
            FROM udil31.billing_data
            WHERE msn IN ({clause.Placeholders})
              AND meter_datetime >= @StartDate
              AND meter_datetime < @EndDate
            GROUP BY msn";

        await using var cmd = new MySqlCommand(sql, con)
        {
            CommandTimeout = _opt.CommandTimeoutSeconds
        };

        cmd.Parameters.AddRange(clause.Parameters);

        cmd.Parameters.Add("@StartDate", MySqlDbType.DateTime)
            .Value = startDate;

        cmd.Parameters.Add("@EndDate", MySqlDbType.DateTime)
            .Value = endDate;

        await using var reader = await cmd.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            var msn = Convert.ToString(reader.GetValue(0))?.Trim();

            if (string.IsNullOrWhiteSpace(msn))
                continue;

            var count = Convert.ToInt32(reader.GetValue(1));

            var latestDate = reader.IsDBNull(2)
                ? (DateTime?)null
                : Convert.ToDateTime(reader.GetValue(2));

            result[msn] = (
                DataStatus.Available,
                $"Found {count} billing record(s) for " +
                $"{billingDate:yyyy-MM-dd}. Latest meter datetime: " +
                $"{latestDate:yyyy-MM-dd HH:mm:ss}."
            );
        }

        return result;
    }

    // ---------------------------------------------------------
    // BUILD PARAMETERIZED IN CLAUSE
    // ---------------------------------------------------------

    private static (
        string Placeholders,
        MySqlParameter[] Parameters)
        BuildInClause(
            IReadOnlyList<string> meters,
            string prefix)
    {
        var parameters = meters
            .Select((meter, index) =>
                new MySqlParameter(
                    $"@{prefix}{index}",
                    MySqlDbType.VarChar)
                {
                    Value = meter
                })
            .ToArray();

        return (
            string.Join(
                ",",
                parameters.Select(p => p.ParameterName)),
            parameters);
    }

    // ---------------------------------------------------------
    // ERROR EXPLANATION
    // ---------------------------------------------------------

    private static string Explain(Exception ex)
    {
        if (ex is MySqlException me)
        {
            var hint = me.ErrorCode switch
            {
                MySqlErrorCode.AccessDenied =>
                    "Access denied: wrong username or password, " +
                    "or this user is not allowed to log in from this computer.",

                MySqlErrorCode.UnableToConnectToHost =>
                    "Cannot connect to the server. Check the IP address, " +
                    "the port and the firewall.",

                _ => ""
            };

            return string.IsNullOrEmpty(hint)
                ? me.Message
                : $"{hint} ({me.Message})";
        }

        return ex.Message;
    }
}
