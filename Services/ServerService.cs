using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.Services.Udil;
using MdmBilling.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace MdmBilling.Services;

public class ServerService
{
    private readonly AppDbContext _db;
    private readonly CredentialProtector _protector;
    private readonly AuditService _audit;
    private readonly IUdilReader _udil;

    public ServerService(AppDbContext db, CredentialProtector protector, AuditService audit, IUdilReader udil)
    {
        _db = db;
        _protector = protector;
        _audit = audit;
        _udil = udil;
    }

    public Task<List<Server>> GetAllAsync() =>
        _db.Servers.AsNoTracking()
            .Include(s => s.Group)
            .Include(s => s.Connections)
            .OrderBy(s => s.Name)
            .ToListAsync();

    public Task<List<ServerGroup>> GetGroupsAsync() =>
        _db.ServerGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync();

    public async Task<ServerFormModel?> GetFormAsync(int id)
    {
        var s = await _db.Servers.AsNoTracking().Include(x => x.Connections)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (s is null) return null;

        var c = s.Connections.FirstOrDefault();
        return new ServerFormModel
        {
            Id = s.Id,
            Name = s.Name,
            IpAddress = s.IpAddress,
            Port = c?.Port > 0 ? c.Port : 3306,
            Username = c?.Username ?? "",
            DatabaseName = string.IsNullOrWhiteSpace(c?.DatabaseName) ? null : c.DatabaseName
        };
    }

    public async Task<ServiceResult> SaveAsync(ServerFormModel m)
    {
        var name = m.Name.Trim();
        if (await _db.Servers.AnyAsync(s => s.Name == name && s.Id != m.Id))
            return ServiceResult.Fail("A server with this name already exists.");

        Server server;
        if (m.Id == 0)
        {
            if (string.IsNullOrWhiteSpace(m.Password))
                return ServiceResult.Fail("Password is required for a new server.");

            // GroupId must be nullable (int?) in Models/Entities.cs. There are no groups.
            server = new Server { IsActive = true, GroupId = null };
            _db.Servers.Add(server);
        }
        else
        {
            var existing = await _db.Servers.Include(s => s.Connections).FirstOrDefaultAsync(s => s.Id == m.Id);
            if (existing is null) return ServiceResult.Fail("Server not found.");
            server = existing;
        }

        var conn = server.Connections.FirstOrDefault();
        if (conn is null)
        {
            conn = new DatabaseConnection();
            server.Connections.Add(conn);
        }

        server.Name = name;
        server.IpAddress = m.IpAddress.Trim();

        conn.DbEngine = "MySQL";
        conn.Host = server.IpAddress;               // the IP address is the host
        conn.Port = m.Port;
        conn.Username = m.Username.Trim();
        conn.DatabaseName = m.DatabaseName?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(m.Password))
            conn.EncryptedPassword = _protector.Protect(m.Password);

        await _db.SaveChangesAsync();
        await _audit.LogAsync(m.Id == 0 ? "ServerCreated" : "ServerUpdated", "Server", server.Id.ToString());
        return ServiceResult.Success();
    }

    public async Task<ServiceResult> SetActiveAsync(int id, bool active)
    {
        var server = await _db.Servers.FirstOrDefaultAsync(s => s.Id == id);
        if (server is null) return ServiceResult.Fail("Server not found.");

        server.IsActive = active;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(active ? "ServerActivated" : "ServerDeactivated", "Server", id.ToString());
        return ServiceResult.Success();
    }

    // Shows the exact reason when the connection fails.
    public async Task<ServiceResult> TestConnectionAsync(int id, CancellationToken ct = default)
    {
        var server = await _db.Servers.AsNoTracking().Include(s => s.Connections)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
        if (server is null) return ServiceResult.Fail("Server not found.");

        var r = await _udil.TestConnectionAsync(server, ct);
        await _audit.LogAsync(r.Ok ? "ServerTestOk" : "ServerTestFailed", "Server", id.ToString());

        return r.Ok
            ? ServiceResult.Success($"{server.Name}: connection OK.")
            : ServiceResult.Fail($"{server.Name}: connection failed. {r.Error}");
    }
}