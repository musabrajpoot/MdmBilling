using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace MdmBilling.Services;

public static class ResultQueries
{
    public static IQueryable<MeterResultRow> MeterRows(this AppDbContext db, int runId) =>
        from map in db.MeterServerMappings.AsNoTracking()
        where map.RunId == runId
        join st in db.MeterStatusResults.AsNoTracking()
            on new { map.RunId, map.BatchMeterId } equals new { st.RunId, st.BatchMeterId }
        join da in db.DailyDataAvailabilities.AsNoTracking()
            on new { map.RunId, map.BatchMeterId } equals new { da.RunId, da.BatchMeterId }
        join bm in db.BatchMeters.AsNoTracking() on map.BatchMeterId equals bm.Id
        join srv in db.Servers.AsNoTracking() on map.ServerId equals srv.Id into srvGrp
        from srv in srvGrp.DefaultIfEmpty()
        join grp in db.ServerGroups.AsNoTracking() on srv.GroupId equals grp.Id into grpGrp
        from grp in grpGrp.DefaultIfEmpty()
        select new MeterResultRow
        {
            BatchId = bm.BatchId,
            BatchNumber = bm.Batch!.BatchNumber,
            MeterNumber = bm.MeterNumber,
            ServerName = srv != null ? srv.Name : null,
            GroupName = srv != null && grp != null ? grp.Name : null,
            Found = map.Found,
            Online = st.OnlineStatus,
            Data = da.DataStatus,
            MissingDetails = da.MissingDetails,
            Remarks = st.Remarks
        };

    public static IQueryable<MeterResultRow> ApplyFilter(
        this IQueryable<MeterResultRow> query, string? filter) =>
        filter switch
        {
            "online" => query.Where(r => r.Online == OnlineStatus.Online),
            "offline" => query.Where(r => r.Online == OnlineStatus.Offline),
            "dataAvailable" => query.Where(r => r.Data == DataStatus.Available),
            "dataMissing" => query.Where(r => r.Data == DataStatus.Missing),
            "notFound" => query.Where(r => !r.Found && r.Online == OnlineStatus.Unknown),
            "notChecked" => query.Where(r => r.Online == OnlineStatus.NotChecked),
            "attention" => query.Where(r => !(r.Found && r.Online == OnlineStatus.Online && r.Data == DataStatus.Available)),
            _ => query
        };
}