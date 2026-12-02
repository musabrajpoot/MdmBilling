using MdmBilling.Models;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace MdmBilling.Services.Udil;

public class UdilConnectionFactory
{
    private readonly CredentialProtector _protector;
    private readonly UdilOptions _opt;

    public UdilConnectionFactory(CredentialProtector protector, IOptions<UdilOptions> options)
    {
        _protector = protector;
        _opt = options.Value;
    }

    // The server must be loaded with its Connections.
    public MySqlConnection Create(Server server)
    {
        var c = server.Connections.FirstOrDefault(x => x.IsActive)
            ?? throw new InvalidOperationException($"Server {server.Name} has no active connection.");

        var sb = new MySqlConnectionStringBuilder
        {
            Server = server.IpAddress,                       // the IP address from the server form
            Port = (uint)(c.Port > 0 ? c.Port : 3306),
            UserID = c.Username,
            Password = _protector.Unprotect(c.EncryptedPassword),
            ConnectionTimeout = (uint)_opt.ConnectTimeoutSeconds,
            DefaultCommandTimeout = (uint)_opt.CommandTimeoutSeconds,
            UseCompression = _opt.UseCompression,
            AllowPublicKeyRetrieval = _opt.AllowPublicKeyRetrieval,
            ApplicationName = "MdmBillingMonitor",
            Pooling = true
        };

        // The database is optional (SQLyog can connect without one).
        if (!string.IsNullOrWhiteSpace(c.DatabaseName))
            sb.Database = c.DatabaseName;

        sb.SslMode = Enum.TryParse<MySqlSslMode>(_opt.SslMode, true, out var ssl)
            ? ssl : MySqlSslMode.Preferred;

        return new MySqlConnection(sb.ConnectionString);
    }
}